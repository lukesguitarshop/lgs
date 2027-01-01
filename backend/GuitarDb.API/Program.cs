using GuitarDb.API.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Bson;
using System.Globalization;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new()
    {
        Version = "v1",
        Title = "Guitar Price Database API",
        Description = "A comprehensive API for tracking Gibson guitar prices and market data from Reverb",
        Contact = new() { Name = "Luke's Guitar Shop", Email = "lukesguitarshop@gmail.com" }
    });

    // Include XML comments for better documentation
    var xmlFilename = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
    var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFilename);
    options.IncludeXmlComments(xmlPath);
});

// Register MongoDB service as singleton
builder.Services.AddSingleton<MongoDbService>();

// Register S3-compatible file storage (Tigris on Fly.io). Lazy-init: it does not
// hit env vars until first use, so the API still boots locally without S3 creds.
builder.Services.AddSingleton<IFileStorageService, S3FileStorageService>();

// Register ScraperService with HttpClient for Reverb API
builder.Services.AddHttpClient<ScraperService>(client =>
{
    client.Timeout = TimeSpan.FromMinutes(5); // Scraper may take a while
});

// Register ReviewScraperService with HttpClient for Reverb API
builder.Services.AddHttpClient<ReviewScraperService>(client =>
{
    client.Timeout = TimeSpan.FromMinutes(5);
});

// Register AuthService
builder.Services.AddSingleton<AuthService>();

// The seasonal signup offer: whether it is running, and who can still use it.
builder.Services.AddSingleton<PromoService>();

// Register EmailService
builder.Services.AddSingleton<EmailService>();

// The owner's alerts (bell, pop-ups), task board and daily brief.
builder.Services.AddSingleton<OwnerDeskStore>();
builder.Services.AddHttpClient<WebPushSender>(client => client.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddSingleton<OwnerAlertService>();
builder.Services.AddSingleton<OwnerDeskService>();
builder.Services.AddHttpClient(nameof(BriefRunner), client => client.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddSingleton<BriefRunner>();
builder.Services.AddHostedService<OwnerDeskSyncService>();

// The shop's eBay orders, from sale emails and the reports the owner drops in.
builder.Services.AddSingleton<EbayOrderService>();

// Register ReservationService — shared enforcement + balance calculation for holds,
// trade-ins and accepted offers. Single source of truth for "who is this promised to".
builder.Services.AddSingleton<ReservationService>();

// Records deposit payments against reservations. Shared by the deposit checkout
// controller and the Stripe webhook fallback so both settle a deposit identically.
builder.Services.AddSingleton<DepositService>();

// In-person sales rung up from the admin's phone. Shared by the admin controller, the
// public complete endpoint and the Stripe webhook so every path records the sale alike.
builder.Services.AddSingleton<InPersonCheckoutService>();

// Print-on-demand merch: Printful's API, and the service that takes a paid merch order
// from Stripe to Printful. Shared by the merch checkout, the public complete endpoint,
// the Stripe webhook and the admin.
builder.Services.AddHttpClient<PrintfulClient>();
builder.Services.AddSingleton<MerchOrderService>();
builder.Services.AddHostedService<MerchFulfillmentSyncService>();

// Reads the net payout (after Stripe fees) of a card sale into its finance transaction.
builder.Services.AddSingleton<StripePayoutService>();

// The shop's own Reverb orders, and the service that settles those sales on the site.
builder.Services.AddHttpClient<ReverbOrdersClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddSingleton<ReverbSalesService>();
builder.Services.AddHostedService<ReverbSalesSyncService>();

// Register Deal Finder services
builder.Services.AddHttpClient<ReverbDealFinderClient>(client =>
{
    client.Timeout = TimeSpan.FromMinutes(10);
});
builder.Services.AddHttpClient<ReverbSoldHistoryClient>(client =>
{
    client.Timeout = TimeSpan.FromMinutes(2);
});
builder.Services.AddSingleton<SoldPriceService>();
builder.Services.AddSingleton<SellerCache>();
builder.Services.AddSingleton<DealFinderService>();

// Register Sweetwater Deal Finder services
builder.Services.AddSingleton(sp =>
{
    var httpClientFactory = sp.GetRequiredService<IHttpClientFactory>();
    var httpClient = httpClientFactory.CreateClient("SweetwaterScraper");
    httpClient.Timeout = TimeSpan.FromMinutes(10);
    return new SweetwaterScraperClient(
        httpClient,
        sp.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>(),
        sp.GetRequiredService<ILogger<SweetwaterScraperClient>>());
});
builder.Services.AddHttpClient("SweetwaterScraper");
builder.Services.AddSingleton<SweetwaterDealFinderService>();

// Register UPS tracking service
builder.Services.AddHttpClient<UpsTrackingService>();
builder.Services.AddSingleton<UpsTrackingService>();

// Register background services
builder.Services.AddHostedService<OfferExpirationService>();
builder.Services.AddHostedService<ReservationExpirationService>();
builder.Services.AddHostedService<DeliveryTrackingService>();
builder.Services.AddHostedService<ScheduledDealFinderService>();
builder.Services.AddHostedService<IncrementalDealFinderService>();
builder.Services.AddHostedService<SweetwaterIntervalScanService>();
builder.Services.AddHostedService<DealRuleRefreshService>();

// Configure JWT Authentication
var jwtSecretKey = builder.Configuration["Jwt:SecretKey"]
    ?? throw new InvalidOperationException("JWT secret key is not configured");

// The key in appsettings.json is a placeholder that anyone can read in the repository. A
// server signing tokens with it (or with a key short enough to guess) lets anybody mint
// an admin token, so outside local development the API refuses to start instead.
if (!builder.Environment.IsDevelopment()
    && (jwtSecretKey.Length < 32 || jwtSecretKey.StartsWith("your-", StringComparison.OrdinalIgnoreCase)))
{
    throw new InvalidOperationException(
        "Jwt:SecretKey is missing, a placeholder, or shorter than 32 characters. Set a long random Jwt__SecretKey secret.");
}

var jwtIssuer = builder.Configuration["Jwt:Issuer"] ?? "LukesGuitarShop";
var jwtAudience = builder.Configuration["Jwt:Audience"] ?? "LukesGuitarShopUsers";

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = jwtIssuer,
        ValidAudience = jwtAudience,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecretKey)),
        ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 },
        ClockSkew = TimeSpan.FromMinutes(1)
    };

    // A signed token says who somebody was when it was issued, and it lives for months.
    // Each request therefore re-reads the account: a deleted user is turned away, a token
    // issued before the last password change is dead (so changing a password signs out
    // every other device), and admin rights come from the database, not from the token.
    options.Events = new JwtBearerEvents
    {
        OnTokenValidated = async context =>
        {
            var principal = context.Principal;
            var userId = principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userId) || !ObjectId.TryParse(userId, out _))
            {
                context.Fail("Invalid token");
                return;
            }

            var mongo = context.HttpContext.RequestServices.GetRequiredService<MongoDbService>();
            var user = await mongo.GetUserByIdAsync(userId);
            if (user == null)
            {
                context.Fail("Account no longer exists");
                return;
            }

            if (user.PasswordChangedAt.HasValue)
            {
                // "iat" is whole seconds, so both sides are compared as whole seconds.
                // Tokens from before "iat" was recorded count as older than any change.
                var issuedAt = long.TryParse(principal!.FindFirst("iat")?.Value,
                    NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds) ? seconds : long.MinValue;
                var changedAt = new DateTimeOffset(
                    DateTime.SpecifyKind(user.PasswordChangedAt.Value, DateTimeKind.Utc)).ToUnixTimeSeconds();
                if (issuedAt < changedAt)
                {
                    context.Fail("Token was issued before the password last changed");
                    return;
                }
            }

            if (principal!.Identity is ClaimsIdentity identity)
            {
                foreach (var stale in identity.FindAll("is_admin").ToList())
                {
                    identity.RemoveClaim(stale);
                }
                identity.AddClaim(new Claim("is_admin", user.IsAdmin ? "true" : "false"));
            }
        }
    };
});

// Rate limits on the endpoints that take a password, a one-time token, or send an email.
// Without them a script can guess passwords, or use the shop's mailbox to bury a stranger
// in reset emails, as fast as the server will answer. Limits are per visitor address.
static string ClientAddress(HttpContext http)
{
    // Fly's proxy overwrites this header with the real visitor address; the socket
    // address is only ever the proxy itself.
    var flyClientIp = http.Request.Headers["Fly-Client-IP"].ToString();
    return !string.IsNullOrWhiteSpace(flyClientIp)
        ? flyClientIp
        : http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.ContentType = "application/json";
        await context.HttpContext.Response.WriteAsync(
            "{\"error\":\"Too many attempts. Please wait a few minutes and try again.\"}", cancellationToken);
    };

    // Sign-in, sign-up, password reset and email verification.
    options.AddPolicy("auth", http => RateLimitPartition.GetFixedWindowLimiter(
        "auth:" + ClientAddress(http),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));

    // Anything that makes the shop send an email to an address the caller chose.
    options.AddPolicy("email", http => RateLimitPartition.GetFixedWindowLimiter(
        "email:" + ClientAddress(http),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(15), QueueLimit = 0 }));

    // Unauthenticated writes that are cheap to call in a loop (view counters and the like).
    options.AddPolicy("public-write", http => RateLimitPartition.GetFixedWindowLimiter(
        "write:" + ClientAddress(http),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

// Configure CORS
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? new[] { "http://localhost:3000" };

var vercelPreviewSuffix = builder.Configuration["Cors:VercelPreviewSuffix"]
    ?? "-lukes-projects-8d07d676.vercel.app";

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend",
        policy =>
        {
            policy.SetIsOriginAllowed(origin =>
                {
                    // Allow configured origins
                    if (allowedOrigins.Contains(origin)) return true;
                    // Preview deployments of this shop's own Vercel projects only. Anyone can
                    // host a page on some-name.vercel.app, so the whole domain is not trusted.
                    return Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                        && uri.Scheme == Uri.UriSchemeHttps
                        && uri.Host.EndsWith(vercelPreviewSuffix, StringComparison.OrdinalIgnoreCase);
                })
                  .AllowAnyHeader()
                  .AllowAnyMethod()
                  .AllowCredentials();
        });
});

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "Guitar Price Database API v1");
        options.RoutePrefix = "swagger";
        options.DocumentTitle = "Guitar Price Database API";
        options.DefaultModelsExpandDepth(2);
        options.DefaultModelExpandDepth(2);
    });
}
else
{
    app.UseHsts();
}

// Baseline response headers. The API only ever returns JSON, so nothing it sends should be
// sniffed as another type or framed by another site.
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["X-Frame-Options"] = "DENY";
    headers["Referrer-Policy"] = "no-referrer";
    if (!app.Environment.IsDevelopment())
    {
        // Left off locally so the Swagger page can load its own scripts.
        headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
    }
    await next();
});

app.UseHttpsRedirection();

// Uploaded files are now served directly from Tigris (S3) — no static-file middleware needed.
// wwwroot/ is intentionally not served because it only ever held /uploads/ which has been migrated.

app.UseCors("AllowFrontend");

app.UseAuthentication();
app.UseAuthorization();

app.UseRateLimiter();

app.MapControllers();

app.Run();
