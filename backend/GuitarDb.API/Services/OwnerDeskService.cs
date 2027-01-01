using System.Text.Json;
using System.Text.Json.Serialization;
using GuitarDb.API.Models;
using GuitarDb.API.Models.Reverb;

namespace GuitarDb.API.Services;

/// <summary>A purchase Claude read in an email.</summary>
/// <param name="Email">The email's Gmail link.</param>
public record BriefPurchase(string? Source, string? Reference, string? Title, DateTime? BoughtAt = null, decimal? Total = null,
    string? Carrier = null, string? Tracking = null, bool Arrived = false, bool Cancelled = false, string? Email = null);

/// <param name="Key">A short name Claude keeps using for this job, so it is not added twice.</param>
/// <param name="Reference">The order number it is about, if any.</param>
/// <param name="Email">The Gmail link of the email it came from.</param>
public record BriefTask(string? Key, string? Title, string? Notes = null, string? DueDate = null, string? Reference = null, string? Email = null);

/// <summary>One line of the brief: plain text, or {"text", "email"} when an email is behind it.</summary>
[JsonConverter(typeof(BriefItemConverter))]
public record BriefItem(string? Text, string? Email = null);

public class BriefItemConverter : JsonConverter<BriefItem>
{
    public override BriefItem Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var json = JsonDocument.ParseValue(ref reader);
        var root = json.RootElement;
        return root.ValueKind == JsonValueKind.Object ? new(Text(root, "text"), Text(root, "email")) : new(AsText(root));
    }

    public override void Write(Utf8JsonWriter writer, BriefItem value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("text", value.Text);
        writer.WriteString("email", value.Email);
        writer.WriteEndObject();
    }

    private static string? Text(JsonElement item, string name) => item.TryGetProperty(name, out var value) ? AsText(value) : null;

    private static string? AsText(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}

public record BriefReportSection(string? Title, List<BriefItem>? Items);

/// <summary>One of the owner's own tasks that Claude found done. It needs proof: an email, or a guitar the shop now lists.</summary>
/// <param name="Why">What showed it, in a few words.</param>
/// <param name="Email">The Gmail link of the email.</param>
/// <param name="Listing">The id of the shop listing.</param>
public record BriefDone(string? Id, string? Why, string? Email = null, string? Listing = null);

/// <summary>A sale Claude read in a marketplace's email.</summary>
/// <param name="Reference">The order number, which tells two sales apart.</param>
/// <param name="Email">The email's Gmail link. Without it nothing is marked sold.</param>
public record BriefSale(string? Source, string? Reference, string? Title, DateTime? SoldAt = null, decimal? Price = null, string? Email = null,
    string? BuyerState = null, string? Carrier = null, string? Tracking = null);

/// <param name="Finish">Keys of the brief's own tasks that turned out to be done.</param>
/// <param name="Done">The owner's own tasks that turned out to be done.</param>
public record BriefReport(string? Headline, List<BriefReportSection>? Sections, List<BriefPurchase>? Purchases,
    List<BriefTask>? Tasks, List<string>? Finish, List<BriefDone>? Done = null,
    List<BriefSale>? Sales = null);

/// <summary>
/// Keeps the owner's task board in step with the shop, and trades with the daily brief:
/// it hands Claude the state of the shop, and files what Claude found in the inbox.
/// <para>
/// Purchases come from Reverb's API and from emails. Each is followed until its guitar is
/// listed, and fills the blanks on that guitar's finance transaction.
/// </para>
/// </summary>
public class OwnerDeskService
{
    private const int MaxPages = 4;
    private const int MaxItems = 40;
    private static readonly TimeSpan FollowPurchasesFor = TimeSpan.FromDays(60);
    private static readonly TimeSpan CheckParcelEvery = TimeSpan.FromHours(2);

    /// <summary>Jobs the owner asked to have on the board from the start. Added once; the brief can tick them off.</summary>
    private static readonly OwnerTask[] FirstTasks =
    {
        new()
        {
            Key = "brief:ein", Title = "Get the EIN for Luke's Guitar Shop LLC", DueDate = "2027-01-04",
            Notes = "Needs Ohio to approve the LLC first (filed December 28). Free at irs.gov. The IRS online form is down from 2 p.m. ET December 29 until 6 a.m. ET January 4."
        },
        new()
        {
            Key = "brief:ohio-vendors-license", Title = "Set up the Ohio vendor's license",
            Notes = "Do this after the EIN, so the license is in the LLC's name."
        }
    };

    private readonly OwnerDeskStore _store;
    private readonly MongoDbService _mongoDbService;
    private readonly ReverbOrdersClient _reverb;
    private readonly ReverbSalesService _reverbSales;
    private readonly SoldListingEnder _ender;
    private readonly bool _paused;
    private readonly UpsTrackingService _ups;
    private readonly OwnerAlertService _alerts;
    private readonly ILogger<OwnerDeskService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, DateTime> _parcelsChecked = new();

    public OwnerDeskService(OwnerDeskStore store, MongoDbService mongoDbService, ReverbOrdersClient reverb,
        ReverbSalesService reverbSales, SoldListingEnder ender, UpsTrackingService ups, OwnerAlertService alerts, IConfiguration configuration, ILogger<OwnerDeskService> logger)
    {
        _store = store;
        _mongoDbService = mongoDbService;
        _reverb = reverb;
        _reverbSales = reverbSales;
        _ender = ender;
        _paused = !configuration.GetValue("ReverbApi:BackgroundChecks", true);
        _ups = ups;
        _alerts = alerts;
        _logger = logger;
    }

    /// <summary>Brings purchases, their finance rows and the shop's tasks up to date.</summary>
    public async Task SyncAsync(CancellationToken cancellationToken = default)
    {
        // The timer and the brief can overlap.
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var now = DateTime.UtcNow;
            // Nothing here can see whether a guitar is off every other platform, so that is never ticked off.
            var uncheckedKinds = new HashSet<string> { RemovalTaskRules.Kind };

            await ReadReverbPurchasesAsync(now, cancellationToken);
            List<ReverbOrder> toShip = new();
            try
            {
                // Paused counts as unchecked, so open "ship it" tasks are not ticked off.
                if (_paused) uncheckedKinds.Add("reverb-sale");
                else toShip = await ReadAllAsync(page => _reverb.GetOrdersAsync(true, page, 50, null, cancellationToken));
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Could not read Reverb orders awaiting shipment");
                uncheckedKinds.Add("reverb-sale");
            }

            var listings = await _mongoDbService.GetAllListingCardsForAdminAsync();
            var books = await _mongoDbService.GetTransactionsAsync();
            var purchases = await _store.GetPurchasesAsync(now - FollowPurchasesFor);
            await CheckParcelsAsync(purchases, now);
            // Trade-ins are matched alongside purchases, so two alike guitars are still not guessed at.
            var tradeIns = await _mongoDbService.GetAllTradeInRequestsAsync();
            purchases.AddRange(OwnerTaskRules.TradedIn(tradeIns, now - FollowPurchasesFor));
            await LinkPurchasesAsync(purchases, listings, books);

            var holds = (await _mongoDbService.GetReservationsNeedingReviewAsync()).Where(r => r.IsActive).ToList();
            var titles = listings.ToDictionary(l => l.Id!, l => l.ListingTitle);
            string GuitarOn(Reservation r) => titles.GetValueOrDefault(r.ListingId ?? "", "a guitar");

            var waiting = PurchaseRules.NotYetListed(purchases, listings, books);
            var seeds = OwnerTaskRules.FromPurchases(waiting)
                .Concat(OwnerTaskRules.FromOrders(await _mongoDbService.GetAllOrdersAsync(), now))
                .Concat(OwnerTaskRules.FromReverb(toShip))
                .Concat(OwnerTaskRules.FromTradeIns(tradeIns))
                .Concat(OwnerTaskRules.FromHolds(holds, GuitarOn))
                .Concat(RemovalTaskRules.FromWebsite(books, listings, await _store.GetRemovalStartAsync()))
                .ToList();

            await _store.HideOldStepCardsAsync();
            var plan = OwnerTaskRules.Plan(seeds, await _store.GetAutomaticTasksAsync(OwnerTaskSource.Shop), uncheckedKinds);
            foreach (var seed in plan.Add) await _store.AddTaskAsync(seed.ToTask());
            foreach (var task in plan.Finish) await _store.FinishAutomaticTaskAsync(task.Key!, OwnerTaskSource.Shop);
            foreach (var task in plan.Reopen) await _store.ReopenAutomaticTaskAsync(task.Key!);

            await _ender.RunAsync(cancellationToken);

            foreach (var task in FirstTasks)
            {
                await _store.AddTaskAsync(new OwnerTask
                {
                    Key = task.Key, Title = task.Title, Notes = task.Notes, DueDate = task.DueDate, Source = OwnerTaskSource.Brief
                });
            }
            foreach (var hold in holds)
            {
                await _alerts.RaiseAsync(OwnerAlertType.Hold, $"hold:{hold.Id}",
                    $"Hold needs a decision: {GuitarOn(hold)}", hold.NeedsReviewReason ?? "", $"/admin/reservations/{hold.Id}");
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task ReadReverbPurchasesAsync(DateTime now, CancellationToken cancellationToken)
    {
        // Off on the dev site, which has the real shop's key, and while background checks are paused.
        if (!_reverbSales.ChecksReverbInBackground) return;
        try
        {
            var orders = await ReadAllAsync(page =>
                _reverb.GetPurchasesAsync(page, 50, now - FollowPurchasesFor, cancellationToken));
            foreach (var order in orders)
            {
                if (PurchaseRules.FromReverb(order) is { } purchase) await _store.SavePurchaseAsync(purchase, fromApi: true);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Could not read Reverb purchases");
        }
    }

    private static async Task<List<ReverbOrder>> ReadAllAsync(Func<int, Task<ReverbOrdersResponse>> read)
    {
        var all = new List<ReverbOrder>();
        for (var page = 1; page <= MaxPages; page++)
        {
            var result = await read(page);
            all.AddRange(result.Orders ?? new List<ReverbOrder>());
            if (page >= result.TotalPages) break;
        }
        return all;
    }

    /// <summary>UPS knows a parcel has arrived before the marketplace marks it received.</summary>
    private async Task CheckParcelsAsync(List<ShopPurchase> purchases, DateTime now)
    {
        if (!_ups.IsEnabled) return;
        foreach (var p in purchases.Where(p => !p.Arrived && p.Tracking?.StartsWith("1Z", StringComparison.OrdinalIgnoreCase) == true))
        {
            if (_parcelsChecked.TryGetValue(p.Key, out var last) && now - last < CheckParcelEvery) continue;
            _parcelsChecked[p.Key] = now;
            if ((await _ups.GetTrackingStatusAsync(p.Tracking!))?.IsDelivered != true) continue;
            await _store.MarkPurchaseArrivedAsync(p.Key);
            p.Arrived = true;
        }
    }

    /// <summary>Connects purchases to their listings, then fills the blanks on those guitars' finance rows.</summary>
    private async Task LinkPurchasesAsync(List<ShopPurchase> purchases, List<MyListing> listings, List<Transaction> books)
    {
        var byId = listings.ToDictionary(l => l.Id!);
        foreach (var p in purchases.Where(p => p.ListingId == null))
        {
            var row = books.FirstOrDefault(t => t.ListingId != null && PurchaseRules.Mentions(t.PurchaseReference, p.Reference));
            if (row != null) await LinkAsync(p, row.ListingId!);
        }
        foreach (var (purchase, listing) in PurchaseRules.Match(purchases, listings)) await LinkAsync(purchase, listing.Id!);

        var rows = books.Where(t => t.ListingId != null).ToLookup(t => t.ListingId!);
        foreach (var p in purchases.Where(p => p.ListingId != null))
        {
            if (!byId.TryGetValue(p.ListingId!, out var listing) || rows[p.ListingId!].FirstOrDefault() is not { } row) continue;
            var fill = PurchaseRules.Plan(p, row, listing);
            if (!fill.IsEmpty && await _mongoDbService.ApplyPurchaseAsync(row, fill))
                _logger.LogInformation("Filled transaction {TransactionId} from purchase {Key}", row.Id, p.Key);
        }
    }

    /// <summary>A trade-in has no saved purchase to update; it is matched again on each sync.</summary>
    private async Task LinkAsync(ShopPurchase purchase, string listingId)
    {
        await _store.LinkPurchaseAsync(purchase.Key, listingId);
        purchase.ListingId = listingId;
    }

    /// <summary>What Claude needs to write the brief, freshly synced.</summary>
    public async Task<object> StartBriefAsync(CancellationToken cancellationToken)
    {
        await SyncAsync(cancellationToken);

        var now = DateTime.UtcNow;
        var today = ShopCalendar.Today();
        // A rerun replaces today's brief, so it has to cover everything that one did.
        var last = await _store.GetLatestBriefBeforeAsync(today.ToString("yyyy-MM-dd"));
        var since = last != null && last.CreatedAt > now.AddDays(-7) ? last.CreatedAt : now.AddDays(-1);
        var month = (await _mongoDbService.GetTransactionsAsync(today.Year, today.Month))
            .Where(t => t.TransactionType != "for_sale").ToList();
        var expenses = (await _mongoDbService.GetExtraExpensesAsync())
            .Where(e => e.Date.Year == today.Year && e.Date.Month == today.Month).Sum(e => e.Cost);
        var profit = month.Sum(t => t.Profit ?? 0m);
        var admin = await _mongoDbService.GetAdminUserAsync();
        var board = await _store.GetBoardAsync();
        var holds = await _mongoDbService.GetReservationsExpiringWithinAsync(TimeSpan.FromDays(3), onlyUnnotified: false);
        var held = await _mongoDbService.GetListingCardsByIdsAsync(holds.Select(h => h.ListingId));

        return new
        {
            day = today.ToString("yyyy-MM-dd"),
            since,
            happened = (await _store.GetAlertsSinceAsync(since)).Where(a => a.Type != OwnerAlertType.Brief)
                .Select(a => new { a.Type, a.Title, a.Body, at = a.CreatedAt }),
            waiting = new
            {
                unreadMessages = admin?.Id == null ? 0 : await _mongoDbService.GetUnreadMessageCountAsync(admin.Id),
                websiteOffers = await _mongoDbService.CountActiveOffersAsync(),
                holdsEndingSoon = holds.Select(h => new
                {
                    guitar = held.GetValueOrDefault(h.ListingId ?? "")?.ListingTitle, ends = h.ExpiresAt
                })
            },
            money = new { sales = month.Count, profit, expenses, net = profit - expenses },
            listed = (await _mongoDbService.GetAllListingCardsForAdminAsync()).Where(l => l.SellerId == null && FirstListed(l) >= since)
                .Select(l => new { l.Id, title = l.ListingTitle, at = FirstListed(l) }),
            purchases = (await _store.GetPurchasesAsync(now - FollowPurchasesFor)).Where(p => p.ListingId == null)
                .Select(p => new { p.Source, p.Reference, p.Title, p.BoughtAt, p.Arrived }),
            tasks = board.Where(t => t.Status != OwnerTaskStatus.Done)
                .Select(t => new
                {
                    // An id is what lets Claude tick off an owner's task, so only those it may have one.
                    id = t.Source == OwnerTaskSource.Owner && !t.KeepOpen ? t.Id : null,
                    t.Key, t.Source, t.Title, t.Notes, t.Status, t.DueDate, t.Urgent, t.Email, t.CreatedAt
                }),
            // Done or thrown away: not to be suggested again.
            closedKeys = (await _store.GetAutomaticTasksAsync(OwnerTaskSource.Brief))
                .Where(t => t.Dismissed || t.Status == OwnerTaskStatus.Done).Select(t => t.Key)
        };
    }

    /// <summary>
    /// Files Claude's report. Claude can add tasks and finish its own; every key it gives is
    /// put under "brief:", so no key can reach the shop's tasks or the owner's. The owner's it
    /// can only tick off, by id and with proof.
    /// </summary>
    public async Task<object> PublishBriefAsync(BriefReport report, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var purchases = 0;
        var purchaseEmails = new Dictionary<string, string>();
        foreach (var found in (report.Purchases ?? new()).Take(MaxItems))
        {
            if (PurchaseRules.FromEmail(found, now) is not { } purchase) continue;
            await _store.SavePurchaseAsync(purchase, fromApi: false);
            purchases++;
            if (GmailLink(found.Email) is { } email) purchaseEmails[purchase.Key] = email;
        }
        // Turns the purchases into tasks and finance details before the brief's own tasks are weighed.
        await SyncAsync(cancellationToken);
        foreach (var (key, email) in purchaseEmails) await _store.LinkTaskEmailAsync(OwnerTaskRules.ListKey(key), email);

        var sales = await RecordSalesAsync(report.Sales ?? new(), now, cancellationToken);

        var shopKeys = (await _store.GetAutomaticTasksAsync(OwnerTaskSource.Shop)).Select(t => t.Key!)
            .Concat((await _store.GetPurchasesAsync(now - FollowPurchasesFor)).Select(p => p.Key)).ToList();
        var added = 0;
        foreach (var task in (report.Tasks ?? new()).Take(MaxItems))
        {
            var title = Clip(task.Title, 200);
            if (title.Length == 0 || KeyFor(task.Key) is not { } key) continue;
            if (OwnerTaskRules.IsCovered(key, task.Reference, shopKeys)) continue;
            var email = GmailLink(task.Email);
            if (await _store.AddTaskAsync(new OwnerTask
                {
                    Key = key, Title = title, Notes = Clip(task.Notes, 1000), Source = OwnerTaskSource.Brief,
                    DueDate = OwnerTaskRules.IsDay(task.DueDate) ? task.DueDate : null, Email = email
                })) added++;
            else if (email != null) await _store.LinkTaskEmailAsync(key, email);
        }

        var finished = 0;
        foreach (var key in (report.Finish ?? new()).Take(MaxItems).Select(KeyFor).OfType<string>())
        {
            if (await _store.FinishAutomaticTaskAsync(key, OwnerTaskSource.Brief)) finished++;
        }

        var ticked = 0;
        foreach (var done in (report.Done ?? new()).Take(MaxItems))
        {
            if (await FinishOwnTaskAsync(done)) ticked++;
        }

        var brief = new DailyBrief
        {
            Day = ShopCalendar.Today().ToString("yyyy-MM-dd"),
            Headline = Clip(report.Headline, 200),
            Sections = (report.Sections ?? new()).Take(10).Select(SectionFor).Where(s => s.Items.Count > 0).ToList()
        };
        await _store.SaveBriefAsync(brief);
        await _alerts.RaiseAsync(OwnerAlertType.Brief, $"brief:{brief.Day}", "Your daily brief is ready", brief.Headline, "/admin/tasks");
        return new { brief.Day, purchases, added, finished, ticked, sales };
    }

    /// <summary>
    /// Marks guitars sold from the marketplaces' emails: off the site, sold in the books, and a task
    /// to remove them from the other platforms. Returns what came of each, for Claude to report.
    /// </summary>
    private async Task<List<object>> RecordSalesAsync(List<BriefSale> found, DateTime now, CancellationToken cancellationToken)
    {
        var results = new List<object>();
        if (found.Count == 0) return results;
        // Two runs of the brief must not both act on one email.
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var start = await _store.GetRemovalStartAsync();
            foreach (var item in found.Take(MaxItems))
            {
                var result = "not_usable";
                try
                {
                    // A later email, such as the tracking, need not repeat when it sold.
                    if (EmailedSaleRules.KeyOf(item) is { } key && await _store.GetSaleAsync(key) is { } known)
                    {
                        result = "already_recorded";
                        await FillFromEmailAsync(known, item);
                    }
                    else if (EmailedSaleRules.Read(item, now) is { } sale)
                    {
                        result = sale.SoldAt < start ? "too_old" : await RecordSaleAsync(sale, item);
                    }
                }
                catch (Exception ex)
                {
                    // The rest of the brief still counts. The next run sends the sale again.
                    _logger.LogError(ex, "Could not record a sale from an email");
                    result = "failed";
                }
                results.Add(new { item.Source, item.Reference, item.Title, result });
            }
            // Now rather than on the next sync, so it cannot sell on Reverb in between.
            await _ender.RunAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
        return results;
    }

    private async Task<string> RecordSaleAsync(ShopSale sale, BriefSale found)
    {
        // Read afresh, so the sale before this one counts.
        var (result, listing) = EmailedSaleRules.Match(sale,
            await _mongoDbService.GetAllListingCardsForAdminAsync(), await _mongoDbService.GetTransactionsAsync());
        sale.Result = result;
        sale.ListingId = listing?.Id;

        // The task goes first and the record last, so a run that dies halfway is picked up again.
        if (RemovalTaskRules.FromEmail(sale) is { } seed)
        {
            var task = seed.ToTask();
            task.Email = sale.Email;
            await _store.AddTaskAsync(task);
        }
        var writtenUp = false;
        if (listing != null)
        {
            // A row the owner has already written up keeps its figures.
            writtenUp = (await _mongoDbService.GetTransactionByListingIdAsync(listing.Id!, listing.ListingTitle))?.TransactionType == "sold";
            if (!writtenUp)
                await _mongoDbService.MarkListingsSoldInTransactionsAsync(new[] { listing.Id! }, sale.SoldAt, sale.Source, sale.Price);
            await FillFromEmailAsync(sale, found);
            if (result == ShopSaleResult.Marked) await _reverbSales.TakeOffShopAsync(listing, sale.Source, sale.Reference);
        }
        await _store.SaveSaleAsync(sale);
        // Disabled by hand but still for sale in the books is news too: the row needs finishing.
        if (result != ShopSaleResult.ByHand || (listing != null && !writtenUp))
        {
            await _alerts.RaiseAsync(OwnerAlertType.Order, sale.Key,
                $"Sold on {sale.Source}" + (sale.Price is { } price ? $": ${price:N0}" : ""), sale.Title, "/admin/tasks");
        }
        return result;
    }

    /// <summary>Puts what an email says about a sale on its finance row, where the row is blank.</summary>
    private async Task FillFromEmailAsync(ShopSale sale, BriefSale found)
    {
        if (sale.ListingId == null || GmailLink(found.Email) == null) return;
        var row = await _mongoDbService.GetTransactionByListingIdAsync(sale.ListingId);
        if (row != null && EmailedSaleRules.Plan(row, sale, found) is { } fill && await _mongoDbService.ApplyEmailedSaleAsync(row, fill))
            _logger.LogInformation("Filled transaction {TransactionId} from the emails about sale {Key}", row.Id, sale.Key);
    }

    private async Task<bool> FinishOwnTaskAsync(BriefDone done)
    {
        if (!MongoDB.Bson.ObjectId.TryParse(done.Id, out _)) return false;
        var note = Clip(done.Why, 200);
        if (note.Length == 0) return false;

        var email = GmailLink(done.Email);
        if (email == null)
        {
            var task = await _store.GetTaskAsync(done.Id!);
            var listing = (await _mongoDbService.GetAllListingCardsForAdminAsync()).FirstOrDefault(l => l.Id == done.Listing && l.SellerId == null);
            // A guitar that was up before the task was written is not the one it is about.
            if (task == null || listing == null || FirstListed(listing) < task.CreatedAt) return false;
        }
        return await _store.FinishOwnTaskAsync(done.Id!, note, email);
    }

    /// <summary>
    /// When the shop first had this listing up. Its Reverb date can be days older than the
    /// import that brought it here, and a hand-made one may have no date.
    /// </summary>
    public static DateTime FirstListed(MyListing listing)
    {
        var added = MongoDB.Bson.ObjectId.TryParse(listing.Id, out var id) ? id.CreationTime : DateTime.MinValue;
        return listing.ListedAt > added ? listing.ListedAt.Value : added;
    }

    private static BriefSection SectionFor(BriefReportSection section)
    {
        var items = (section.Items ?? new()).Take(20).Where(i => !string.IsNullOrWhiteSpace(i?.Text)).ToList();
        return new BriefSection
        {
            Title = Clip(section.Title, 80),
            Items = items.Select(i => Clip(i.Text, 400)).ToList(),
            Emails = items.Select(i => GmailLink(i.Email)).ToList()
        };
    }

    /// <summary>
    /// The link if it opens Gmail, else null. Claude writes it after reading strangers' emails,
    /// so a link to anywhere else must not reach the board.
    /// </summary>
    public static string? GmailLink(string? link) =>
        link?.Length <= 500 && Uri.TryCreate(link.Trim(), UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps && uri.Host == "mail.google.com" && uri.IsDefaultPort
        && uri.UserInfo.Length == 0 && uri.AbsolutePath.StartsWith("/mail/")
            // Gmail's own links to one message in a thread hold a plain "|".
            ? uri.AbsoluteUri.Replace("%7C", "|") : null;

    /// <summary>"brief:ein", whether Claude wrote "ein", "brief:ein" or "EIN!". Null when nothing usable is left.</summary>
    public static string? KeyFor(string? key)
    {
        key = (key ?? "").Trim().ToLowerInvariant();
        if (key.StartsWith("brief:")) key = key["brief:".Length..];
        key = System.Text.RegularExpressions.Regex.Replace(key, "[^a-z0-9]+", "-").Trim('-');
        return key.Length == 0 ? null : $"brief:{(key.Length > 80 ? key[..80] : key)}";
    }

    private static string Clip(string? text, int max)
    {
        text = (text ?? "").Trim();
        return text.Length <= max ? text : text[..(max - 1)] + "…";
    }
}

/// <summary>Keeps the board and the books current between briefs.</summary>
public class OwnerDeskSyncService : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(10);

    private readonly OwnerDeskService _desk;
    private readonly ILogger<OwnerDeskSyncService> _logger;

    public OwnerDeskSyncService(OwnerDeskService desk, ILogger<OwnerDeskSyncService> logger)
    {
        _desk = desk;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _desk.SyncAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Could not bring the task board up to date");
            }
            await Task.Delay(Every, stoppingToken);
        }
    }
}
