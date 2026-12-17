using GuitarDb.API.Models;
using GuitarDb.API.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MongoDB.Bson;
using System.Security.Claims;

namespace GuitarDb.API.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly MongoDbService _mongoDbService;
    private readonly AuthService _authService;
    private readonly EmailService _emailService;
    private readonly PromoService _promoService;
    private readonly IConfiguration _configuration;
    private readonly ILogger<AuthController> _logger;

    public AuthController(
        MongoDbService mongoDbService,
        AuthService authService,
        EmailService emailService,
        PromoService promoService,
        IConfiguration configuration,
        ILogger<AuthController> logger)
    {
        _mongoDbService = mongoDbService;
        _authService = authService;
        _emailService = emailService;
        _promoService = promoService;
        _configuration = configuration;
        _logger = logger;
    }

    /// <summary>
    /// Register a new user account
    /// </summary>
    [HttpPost("register")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Email) ||
            string.IsNullOrWhiteSpace(request.Password) ||
            string.IsNullOrWhiteSpace(request.FullName))
        {
            return BadRequest(new { error = "Email, password, and full name are required" });
        }

        if (request.Password.Length < 8)
        {
            return BadRequest(new { error = "Password must be at least 8 characters" });
        }

        if (request.FullName.Trim().Length > 40)
        {
            return BadRequest(new { error = "Full name must be 40 characters or less" });
        }

        var email = request.Email.ToLowerInvariant().Trim();

        var existingUser = await _mongoDbService.GetUserByEmailAsync(email);
        if (existingUser != null)
        {
            // If user exists but is not verified, resend verification email
            if (!existingUser.EmailVerified)
            {
                // Nobody has proved they own this address yet, so the latest sign-up wins.
                // Otherwise a stranger could register someone else's email with a password
                // of their own choosing, wait for the real owner to sign up and click the
                // verification link, and then sign in to the owner's account.
                existingUser.PasswordHash = _authService.HashPassword(request.Password);
                existingUser.FullName = CleanName(request.FullName);
                await _mongoDbService.UpdateUserAsync(existingUser.Id!, existingUser);
                if (existingUser.SignupSource == null)
                {
                    await RecordSignupSourceAsync(existingUser.Id!, request.VisitorId);
                }

                var newVerificationToken = await _mongoDbService.CreateEmailVerificationTokenAsync(existingUser.Id!);
                var frontendUrl = _configuration["FrontendUrl"] ?? "http://localhost:3000";
                var newVerificationLink = $"{frontendUrl}/verify-email?token={newVerificationToken.Token}";
                var resent = await _emailService.SendEmailVerificationAsync(
                    email, newVerificationLink, await _promoService.GetUsableCodeAsync(existingUser.Id!));
                if (!resent)
                {
                    _logger.LogWarning("VERIFICATION EMAIL FAILED to send to {Email} (existing unverified user)", email);
                }

                return Ok(new { message = "A verification email has been sent. Please check your inbox." });
            }
            return BadRequest(new { error = "Email already registered" });
        }

        var user = new User
        {
            Email = email,
            PasswordHash = _authService.HashPassword(request.Password),
            FullName = CleanName(request.FullName),
            IsGuest = false,
            EmailVerified = false
        };

        await _mongoDbService.CreateUserAsync(user);
        _logger.LogInformation("User registered: {Email}", email);
        await _mongoDbService.LogActivityAsync(user.Id!, "registered", "Created an account");
        await RecordSignupSourceAsync(user.Id!, request.VisitorId);

        // Link any guest orders to the new user account
        var linkedCount = 0;

        // Try linking by guest session ID first
        if (!string.IsNullOrEmpty(request.GuestSessionId))
        {
            linkedCount += await _mongoDbService.LinkGuestOrdersToUserAsync(request.GuestSessionId, user.Id!);
        }

        // Also link any orders with matching guest email
        linkedCount += await _mongoDbService.LinkGuestOrdersByEmailToUserAsync(email, user.Id!);

        if (linkedCount > 0)
        {
            _logger.LogInformation("Linked {Count} guest orders to new user {UserId}", linkedCount, user.Id);
        }

        // Create verification token and send email
        var verificationToken = await _mongoDbService.CreateEmailVerificationTokenAsync(user.Id!);
        var frontendBaseUrl = _configuration["FrontendUrl"] ?? "http://localhost:3000";
        var verificationLink = $"{frontendBaseUrl}/verify-email?token={verificationToken.Token}";
        var verificationSent = await _emailService.SendEmailVerificationAsync(
            email, verificationLink, await _promoService.GetUsableCodeAsync(user.Id!));
        if (verificationSent)
        {
            _logger.LogInformation("Verification email sent to: {Email}", email);
        }
        else
        {
            _logger.LogWarning("VERIFICATION EMAIL FAILED to send to {Email} (new registration)", email);
        }

        return Ok(new { message = "Registration successful! Please check your email to verify your account." });
    }

    /// <summary>
    /// Notes where a new account's owner arrived from (their browser's latest tagged
    /// arrival), and ties that browser's arrivals to the account. Best-effort.
    /// </summary>
    private async Task RecordSignupSourceAsync(string userId, string? rawVisitorId)
    {
        try
        {
            var visitorId = TrafficSources.CleanVisitorId(rawVisitorId);
            if (visitorId == null) return;

            var source = await _mongoDbService.GetSourceForVisitorAsync(visitorId, DateTime.UtcNow);
            if (source != null) await _mongoDbService.SetUserSignupSourceAsync(userId, source);
            await _mongoDbService.LinkSiteVisitorToUserAsync(visitorId, userId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not record the signup source for user {UserId}", userId);
        }
    }

    /// <summary>
    /// Login with email and password
    /// </summary>
    [HttpPost("login")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
        {
            return BadRequest(new { error = "Email and password are required" });
        }

        var email = request.Email.ToLowerInvariant().Trim();
        var user = await _mongoDbService.GetUserByEmailAsync(email);

        if (user == null || string.IsNullOrEmpty(user.PasswordHash))
        {
            return Unauthorized(new { error = "Invalid email or password" });
        }

        if (!_authService.VerifyPassword(request.Password, user.PasswordHash))
        {
            return Unauthorized(new { error = "Invalid email or password" });
        }

        // Check if email is verified
        if (!user.EmailVerified)
        {
            return Unauthorized(new { error = "Please verify your email before signing in. Check your inbox for the verification link.", code = "EMAIL_NOT_VERIFIED" });
        }

        _logger.LogInformation("User logged in: {Email}", email);
        await _mongoDbService.LogActivityAsync(user.Id!, "login", "Logged in");

        var token = _authService.GenerateJwtToken(user);

        return Ok(new AuthResponse
        {
            Token = token,
            User = MapToUserDto(user)
        });
    }

    /// <summary>
    /// Trade a still-valid token for a fresh one with the full lifetime again. The site
    /// calls this about once a day while someone is using it, so a sign-in only ends
    /// after the full lifetime of not visiting at all, rather than a fixed time after the
    /// password was typed. The user is re-read, so the new token carries current roles.
    /// </summary>
    [HttpPost("refresh")]
    [Authorize]
    public async Task<IActionResult> RefreshToken()
    {
        // An impersonation token is deliberately short-lived; it must never be renewable
        // into a long-lived session as the customer.
        if (User.FindFirst("impersonated_by") != null)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "Impersonation sessions cannot be renewed" });
        }

        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized(new { error = "Invalid token" });
        }

        var user = await _mongoDbService.GetUserByIdAsync(userId);
        if (user == null)
        {
            return Unauthorized(new { error = "User not found" });
        }

        return Ok(new AuthResponse
        {
            Token = _authService.GenerateJwtToken(user),
            User = MapToUserDto(user)
        });
    }

    /// <summary>
    /// Get current user profile
    /// </summary>
    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> GetCurrentUser()
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized(new { error = "Invalid token" });
        }

        var user = await _mongoDbService.GetUserByIdAsync(userId);
        if (user == null)
        {
            return NotFound(new { error = "User not found" });
        }

        return Ok(MapToUserDto(user));
    }

    /// <summary>
    /// Update user profile
    /// </summary>
    [HttpPut("profile")]
    [Authorize]
    public async Task<IActionResult> UpdateProfile([FromBody] UpdateProfileRequest request)
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized(new { error = "Invalid token" });
        }

        var user = await _mongoDbService.GetUserByIdAsync(userId);
        if (user == null)
        {
            return NotFound(new { error = "User not found" });
        }

        if (!string.IsNullOrWhiteSpace(request.FullName))
        {
            if (request.FullName.Trim().Length > 40)
            {
                return BadRequest(new { error = "Full name must be 40 characters or less" });
            }
            user.FullName = CleanName(request.FullName);
        }

        if (request.RemoveShippingAddress)
        {
            user.ShippingAddress = null;
        }
        else if (request.ShippingAddress != null)
        {
            user.ShippingAddress = new UserShippingAddress
            {
                FullName = request.ShippingAddress.FullName,
                Line1 = request.ShippingAddress.Line1,
                Line2 = request.ShippingAddress.Line2,
                City = request.ShippingAddress.City,
                State = request.ShippingAddress.State,
                PostalCode = request.ShippingAddress.PostalCode,
                Country = request.ShippingAddress.Country
            };
        }

        if (!string.IsNullOrWhiteSpace(request.NewPassword))
        {
            if (request.NewPassword.Length < 8)
            {
                return BadRequest(new { error = "Password must be at least 8 characters" });
            }

            if (!user.IsGuest && string.IsNullOrWhiteSpace(request.CurrentPassword))
            {
                return BadRequest(new { error = "Current password is required to change password" });
            }

            if (!user.IsGuest && !string.IsNullOrEmpty(user.PasswordHash))
            {
                if (!_authService.VerifyPassword(request.CurrentPassword!, user.PasswordHash))
                {
                    return BadRequest(new { error = "Current password is incorrect" });
                }
            }

            user.PasswordHash = _authService.HashPassword(request.NewPassword);
            // Every token issued before now stops working, on every device.
            user.PasswordChangedAt = DateTime.UtcNow;
        }

        await _mongoDbService.UpdateUserAsync(userId, user);
        _logger.LogInformation("Profile updated for user: {UserId}", userId);

        if (!string.IsNullOrWhiteSpace(request.NewPassword))
        {
            await _mongoDbService.LogActivityAsync(userId, "password_changed", "Changed their password");
        }
        if (request.RemoveShippingAddress)
        {
            await _mongoDbService.LogActivityAsync(userId, "profile_updated", "Removed their saved shipping address");
        }
        else if (request.ShippingAddress != null)
        {
            await _mongoDbService.LogActivityAsync(userId, "profile_updated", "Updated their shipping address");
        }
        else if (!string.IsNullOrWhiteSpace(request.FullName) && string.IsNullOrWhiteSpace(request.NewPassword))
        {
            await _mongoDbService.LogActivityAsync(userId, "profile_updated", "Updated their name");
        }

        var dto = MapToUserDto(user);
        if (!string.IsNullOrWhiteSpace(request.NewPassword) && User.FindFirst("impersonated_by") == null)
        {
            // The token this request came in on has just been invalidated along with all
            // the others; hand back a fresh one so this device stays signed in.
            dto.Token = _authService.GenerateJwtToken(user);
        }

        return Ok(dto);
    }

    /// <summary>
    /// Trims a display name and drops control characters. A line break in a name would
    /// otherwise end up in email subjects, where it makes the send fail silently.
    /// </summary>
    private static string CleanName(string name) =>
        new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();

    /// <summary>
    /// Get user's order history
    /// </summary>
    [HttpGet("orders")]
    [Authorize]
    public async Task<IActionResult> GetUserOrders()
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized(new { error = "Invalid token" });
        }

        var orders = await _mongoDbService.GetOrdersByUserIdAsync(userId);
        return Ok(orders.Select(o => new OrderSummaryDto
        {
            Id = o.Id!,
            TotalAmount = o.TotalAmount,
            Currency = o.Currency,
            Status = o.Status,
            CreatedAt = o.CreatedAt,
            ItemCount = o.Items?.Count ?? 0,
            Items = o.Items?.Select(i => new OrderItemDto
            {
                ListingTitle = i.ListingTitle,
                Price = i.Price,
                Quantity = i.Quantity
            }).ToList() ?? new List<OrderItemDto>(),
            TrackingCarrier = o.TrackingCarrier,
            TrackingNumber = o.TrackingNumber
        }));
    }

    /// <summary>
    /// One order in full, for the customer who placed it. Everything the buyer needs to
    /// see about a purchase — items, where it shipped, what was paid, where it is now.
    /// </summary>
    [HttpGet("orders/{id}")]
    [Authorize]
    public async Task<IActionResult> GetUserOrder(string id)
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized(new { error = "Invalid token" });
        }

        // An id that isn't a real ObjectId would throw inside the driver and surface as a
        // 500, so it is turned away exactly like one belonging to somebody else.
        if (!ObjectId.TryParse(id, out _))
        {
            return NotFound(new { error = "That order isn't on your account." });
        }

        var order = await _mongoDbService.GetOrderByIdAsync(id);
        if (order == null || order.UserId != userId)
        {
            return NotFound(new { error = "That order isn't on your account." });
        }

        var items = order.Items ?? new List<Models.OrderItem>();

        // Photos come from the listings themselves; sold guitars stay in the collection, so
        // an order placed long ago still shows the guitar the customer actually bought.
        var listingIds = items
            .Select(i => i.ListingId)
            .Where(lid => !string.IsNullOrEmpty(lid) && ObjectId.TryParse(lid, out _))
            .Distinct()
            .ToList();
        var listings = listingIds.Count > 0
            ? await _mongoDbService.GetListingsByIdsAsync(listingIds)
            : new List<MyListing>();
        var listingMap = listings.Where(l => l.Id != null).ToDictionary(l => l.Id!, l => l);

        var user = await _mongoDbService.GetUserByIdAsync(userId);

        // Only ever one review per order, and it drives whether the page offers to write
        // one or to edit what was already said.
        var reviews = await _mongoDbService.GetSiteReviewsByUserAsync(userId);
        var review = reviews.FirstOrDefault(r => r.OrderId == order.Id);

        var subtotal = items.Sum(i => i.Price * i.Quantity);

        return Ok(new OrderDetailDto
        {
            Id = order.Id!,
            PaymentMethod = order.PaymentMethod,
            OrderType = order.OrderType,
            Status = order.Status,
            CreatedAt = order.CreatedAt,
            Items = items.Select(i =>
            {
                listingMap.TryGetValue(i.ListingId, out var listing);
                return new OrderDetailItemDto
                {
                    ListingId = i.ListingId,
                    ListingTitle = i.ListingTitle,
                    Price = i.Price,
                    Currency = i.Currency,
                    Quantity = i.Quantity,
                    // A merch line carries its own picture; it has no listing to borrow one from.
                    Image = listing?.Images.FirstOrDefault(img => !string.IsNullOrWhiteSpace(img)) ?? i.ImageUrl,
                    // The listing page still serves sold guitars, so a link is fine as long as
                    // the record survives; only a deleted one would land on a 404.
                    ListingAvailable = listing != null
                };
            }).ToList(),
            ShippingAddress = order.ShippingAddress == null ? null : new ShippingAddressDto
            {
                FullName = order.ShippingAddress.FullName,
                Line1 = order.ShippingAddress.Line1,
                Line2 = order.ShippingAddress.Line2,
                City = order.ShippingAddress.City,
                State = order.ShippingAddress.State,
                PostalCode = order.ShippingAddress.PostalCode,
                Country = order.ShippingAddress.Country
            },
            ItemsSubtotal = subtotal,
            // PayPal orders bake a 3.5% fee into the stored total; showing the gap keeps
            // the summary adding up instead of leaving an unexplained jump.
            ProcessingFee = Math.Max(0m, order.TotalAmount - subtotal - order.ShippingAmount),
            ShippingAmount = order.ShippingAmount,
            DiscountCode = order.DiscountCode,
            DiscountAmount = order.DiscountAmount,
            StoreCreditApplied = order.StoreCreditApplied,
            DepositApplied = order.DepositApplied,
            // Store credit and any deposit already paid come off the card charge, so this is
            // what actually left the customer's account at checkout.
            AmountPaid = Math.Max(0m, order.TotalAmount - order.DiscountAmount - order.StoreCreditApplied - order.DepositApplied),
            TotalAmount = order.TotalAmount,
            Currency = order.Currency,
            TrackingCarrier = order.TrackingCarrier,
            TrackingNumber = order.TrackingNumber,
            ShippedAt = order.ShippedAt,
            DeliveredAt = order.DeliveredAt,
            BuyerEmail = user?.Email ?? order.GuestEmail,
            ReviewId = review?.Id,
            ReviewRating = review?.Rating
        });
    }

    /// <summary>
    /// Request password reset email
    /// </summary>
    [HttpPost("forgot-password")]
    [EnableRateLimiting("email")]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Email))
        {
            return BadRequest(new { error = "Email is required" });
        }

        var email = request.Email.ToLowerInvariant().Trim();
        var user = await _mongoDbService.GetUserByEmailAsync(email);

        // Always return success to prevent email enumeration
        if (user == null || user.IsGuest)
        {
            _logger.LogInformation("Password reset requested for non-existent email: {Email}", email);
            return Ok(new { message = "If an account exists with this email, a password reset link has been sent." });
        }

        var resetToken = await _mongoDbService.CreatePasswordResetTokenAsync(user.Id!);

        // Build reset link
        var frontendUrl = _configuration["FrontendUrl"] ?? "http://localhost:3000";
        var resetLink = $"{frontendUrl}/reset-password?token={resetToken.Token}";

        await _emailService.SendPasswordResetEmailAsync(email, resetLink);
        _logger.LogInformation("Password reset email sent to: {Email}", email);
        await _mongoDbService.LogActivityAsync(user.Id!, "password_reset_requested", "Requested a password reset");

        return Ok(new { message = "If an account exists with this email, a password reset link has been sent." });
    }

    /// <summary>
    /// Reset password with token
    /// </summary>
    [HttpPost("reset-password")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Token))
        {
            return BadRequest(new { error = "Reset token is required" });
        }

        if (string.IsNullOrWhiteSpace(request.NewPassword))
        {
            return BadRequest(new { error = "New password is required" });
        }

        if (request.NewPassword.Length < 8)
        {
            return BadRequest(new { error = "Password must be at least 8 characters" });
        }

        var resetToken = await _mongoDbService.GetPasswordResetTokenAsync(request.Token);
        if (resetToken == null)
        {
            return BadRequest(new { error = "Invalid or expired reset token" });
        }

        var user = await _mongoDbService.GetUserByIdAsync(resetToken.UserId);
        if (user == null)
        {
            return BadRequest(new { error = "User not found" });
        }

        // Update password
        var passwordHash = _authService.HashPassword(request.NewPassword);
        await _mongoDbService.UpdateUserPasswordAsync(user.Id!, passwordHash);

        // Mark token as used
        await _mongoDbService.MarkPasswordResetTokenUsedAsync(request.Token);

        _logger.LogInformation("Password reset successfully for user: {UserId}", user.Id);
        await _mongoDbService.LogActivityAsync(user.Id!, "password_changed", "Reset their password from an emailed link");

        return Ok(new { message = "Password has been reset successfully. You can now sign in with your new password." });
    }

    /// <summary>
    /// Verify email with token
    /// </summary>
    [HttpPost("verify-email")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> VerifyEmail([FromBody] VerifyEmailRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Token))
        {
            return BadRequest(new { error = "Verification token is required" });
        }

        var verificationToken = await _mongoDbService.GetEmailVerificationTokenAsync(request.Token);
        if (verificationToken == null)
        {
            return BadRequest(new { error = "Invalid or expired verification token" });
        }

        var user = await _mongoDbService.GetUserByIdAsync(verificationToken.UserId);
        if (user == null)
        {
            return BadRequest(new { error = "User not found" });
        }

        if (user.EmailVerified)
        {
            return Ok(new { message = "Email already verified. You can sign in." });
        }

        // Mark email as verified
        await _mongoDbService.SetUserEmailVerifiedAsync(user.Id!);

        // Mark token as used
        await _mongoDbService.MarkEmailVerificationTokenUsedAsync(request.Token);

        _logger.LogInformation("Email verified for user: {UserId}", user.Id);
        await _mongoDbService.LogActivityAsync(user.Id!, "email_verified", "Verified their email address");

        return Ok(new { message = "Email verified successfully! You can now sign in." });
    }

    /// <summary>
    /// Resend verification email
    /// </summary>
    [HttpPost("resend-verification")]
    [EnableRateLimiting("email")]
    public async Task<IActionResult> ResendVerification([FromBody] ResendVerificationRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Email))
        {
            return BadRequest(new { error = "Email is required" });
        }

        var email = request.Email.ToLowerInvariant().Trim();
        var user = await _mongoDbService.GetUserByEmailAsync(email);

        // Always return success to prevent email enumeration
        if (user == null || user.IsGuest)
        {
            _logger.LogInformation("Resend verification requested for non-existent email: {Email}", email);
            return Ok(new { message = "If an account exists with this email, a verification link has been sent." });
        }

        if (user.EmailVerified)
        {
            return Ok(new { message = "Email is already verified. You can sign in." });
        }

        var verificationToken = await _mongoDbService.CreateEmailVerificationTokenAsync(user.Id!);
        var frontendUrl = _configuration["FrontendUrl"] ?? "http://localhost:3000";
        var verificationLink = $"{frontendUrl}/verify-email?token={verificationToken.Token}";
        var resent = await _emailService.SendEmailVerificationAsync(
            email, verificationLink, await _promoService.GetUsableCodeAsync(user.Id!));
        if (resent)
        {
            _logger.LogInformation("Resent verification email to: {Email}", email);
        }
        else
        {
            _logger.LogWarning("VERIFICATION EMAIL FAILED to resend to {Email}", email);
        }

        return Ok(new { message = "If an account exists with this email, a verification link has been sent." });
    }

    private static UserDto MapToUserDto(User user)
    {
        return new UserDto
        {
            Id = user.Id!,
            Email = user.Email,
            FullName = user.FullName,
            CreatedAt = user.CreatedAt,
            IsGuest = user.IsGuest,
            IsAdmin = user.IsAdmin,
            IsSeller = user.IsSeller,
            EmailVerified = user.EmailVerified,
            ShippingAddress = user.ShippingAddress != null ? new ShippingAddressDto
            {
                FullName = user.ShippingAddress.FullName,
                Line1 = user.ShippingAddress.Line1,
                Line2 = user.ShippingAddress.Line2,
                City = user.ShippingAddress.City,
                State = user.ShippingAddress.State,
                PostalCode = user.ShippingAddress.PostalCode,
                Country = user.ShippingAddress.Country
            } : null
        };
    }
}

public class RegisterRequest
{
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? GuestSessionId { get; set; }

    /// <summary>The browser's random visitor id (see VisitsController), to trace the sign-up to a source.</summary>
    public string? VisitorId { get; set; }
}

public class LoginRequest
{
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public class UpdateProfileRequest
{
    public string? FullName { get; set; }
    public string? CurrentPassword { get; set; }
    public string? NewPassword { get; set; }
    public ShippingAddressDto? ShippingAddress { get; set; }
    public bool RemoveShippingAddress { get; set; }
}

public class ForgotPasswordRequest
{
    public string Email { get; set; } = string.Empty;
}

public class ResetPasswordRequest
{
    public string Token { get; set; } = string.Empty;
    public string NewPassword { get; set; } = string.Empty;
}

public class VerifyEmailRequest
{
    public string Token { get; set; } = string.Empty;
}

public class ResendVerificationRequest
{
    public string Email { get; set; } = string.Empty;
}

public class AuthResponse
{
    public string Token { get; set; } = string.Empty;
    public UserDto User { get; set; } = new();
}

public class UserDto
{
    /// <summary>Only set right after a password change: the replacement sign-in token.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Token { get; set; }
    public string Id { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string FullName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public bool IsGuest { get; set; }
    public bool IsAdmin { get; set; }
    public bool IsSeller { get; set; }
    public bool EmailVerified { get; set; }
    public ShippingAddressDto? ShippingAddress { get; set; }
}

public class ShippingAddressDto
{
    public string FullName { get; set; } = string.Empty;
    public string Line1 { get; set; } = string.Empty;
    public string? Line2 { get; set; }
    public string City { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string PostalCode { get; set; } = string.Empty;
    public string Country { get; set; } = string.Empty;
}

public class OrderSummaryDto
{
    public string Id { get; set; } = string.Empty;
    public decimal TotalAmount { get; set; }
    public string Currency { get; set; } = "USD";
    public string Status { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public int ItemCount { get; set; }
    public List<OrderItemDto> Items { get; set; } = new();
    public string? TrackingCarrier { get; set; }
    public string? TrackingNumber { get; set; }
}

public class OrderItemDto
{
    public string ListingTitle { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public int Quantity { get; set; }
}

/// <summary>
/// A single order as the customer who placed it sees it: what they bought, where it
/// went, what it cost, and where the package is.
/// </summary>
public class OrderDetailDto
{
    public string Id { get; set; } = string.Empty;
    public string PaymentMethod { get; set; } = string.Empty;
    /// <summary>"sale" for a purchase, "deposit" for a reservation deposit payment.</summary>
    public string OrderType { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public List<OrderDetailItemDto> Items { get; set; } = new();
    public ShippingAddressDto? ShippingAddress { get; set; }
    public decimal ItemsSubtotal { get; set; }
    /// <summary>The PayPal surcharge folded into the total, zero on card orders.</summary>
    public decimal ProcessingFee { get; set; }
    /// <summary>Shipping the buyer paid. Only merch charges any; guitars ship free.</summary>
    public decimal ShippingAmount { get; set; }
    /// <summary>The discount code used, and what it took off. Null and zero when none.</summary>
    public string? DiscountCode { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal StoreCreditApplied { get; set; }
    public decimal DepositApplied { get; set; }
    /// <summary>What was actually charged after credit and any deposit came off.</summary>
    public decimal AmountPaid { get; set; }
    public decimal TotalAmount { get; set; }
    public string Currency { get; set; } = "USD";
    public string? TrackingCarrier { get; set; }
    public string? TrackingNumber { get; set; }
    /// <summary>When tracking landed, and when the carrier says it arrived.</summary>
    public DateTime? ShippedAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public string? BuyerEmail { get; set; }
    /// <summary>Set once this order has been reviewed, so the page offers an edit instead.</summary>
    public string? ReviewId { get; set; }
    public int? ReviewRating { get; set; }
}

public class OrderDetailItemDto
{
    public string ListingId { get; set; } = string.Empty;
    public string ListingTitle { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public string Currency { get; set; } = "USD";
    public int Quantity { get; set; }
    public string? Image { get; set; }
    /// <summary>False once the listing is gone, so the page doesn't link into a 404.</summary>
    public bool ListingAvailable { get; set; }
}

