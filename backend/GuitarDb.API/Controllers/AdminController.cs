using System.Globalization;
using System.Text.RegularExpressions;
using GuitarDb.API.Attributes;
using GuitarDb.API.Models;
using GuitarDb.API.Services;
using Microsoft.AspNetCore.Mvc;

namespace GuitarDb.API.Controllers;

[ApiController]
[Route("api/admin")]
[AdminAuthorize]
public class AdminController : ControllerBase
{
    private readonly ILogger<AdminController> _logger;
    private readonly IConfiguration _configuration;
    private readonly MongoDbService _mongoDbService;
    private readonly ScraperService _scraperService;
    private readonly ReviewScraperService _reviewScraperService;
    private readonly EmailService _emailService;
    private readonly DealFinderService _dealFinderService;
    private readonly SweetwaterDealFinderService _sweetwaterDealFinderService;
    private readonly AuthService _authService;
    private readonly SoldPriceService _soldPriceService;
    private readonly StripePayoutService _stripePayout;

    public AdminController(
        ILogger<AdminController> logger,
        IConfiguration configuration,
        MongoDbService mongoDbService,
        ScraperService scraperService,
        ReviewScraperService reviewScraperService,
        EmailService emailService,
        DealFinderService dealFinderService,
        SweetwaterDealFinderService sweetwaterDealFinderService,
        AuthService authService,
        SoldPriceService soldPriceService,
        StripePayoutService stripePayout)
    {
        _stripePayout = stripePayout;
        _authService = authService;
        _soldPriceService = soldPriceService;
        _logger = logger;
        _configuration = configuration;
        _mongoDbService = mongoDbService;
        _scraperService = scraperService;
        _reviewScraperService = reviewScraperService;
        _emailService = emailService;
        _dealFinderService = dealFinderService;
        _sweetwaterDealFinderService = sweetwaterDealFinderService;
    }

    /// <summary>Site root, used to build the review link sent to customers.</summary>
    private string? _frontendUrl => _configuration["FrontendUrl"];

    /// <summary>
    /// Manually trigger the Reverb scraper to refresh listings
    /// </summary>
    [HttpPost("run-scraper")]
    public async Task<IActionResult> RunScraper()
    {
        _logger.LogInformation("Manual scraper trigger requested");

        try
        {
            var result = await _scraperService.RunAsync();

            _logger.LogInformation("Scraper completed successfully: {ListingsScraped} listings, {TotalPhotos} photos, {ListingsDisabled} disabled",
                result.ListingsScraped, result.TotalPhotos, result.ListingsDisabled);

            return Ok(new
            {
                success = true,
                message = "Scraper completed successfully",
                listingsScraped = result.ListingsScraped,
                totalPhotos = result.TotalPhotos,
                listingsDisabled = result.ListingsDisabled,
                duration = result.Duration.ToString(),
                output = result.OutputLines
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to run scraper");
            return StatusCode(500, new
            {
                success = false,
                message = "Failed to run scraper",
                error = ex.Message
            });
        }
    }

    /// <summary>
    /// ONE-OFF DIAGNOSTIC: probes the candidate Reverb endpoints for sold history and reports
    /// what this account returns. Read-only — writes nothing. Remove once the backfill is done.
    /// </summary>
    [HttpPost("probe-reverb-sold-sources")]
    public async Task<IActionResult> ProbeReverbSoldSources()
    {
        _logger.LogInformation("Reverb sold-source probe requested");

        try
        {
            var probes = await _scraperService.ProbeSoldSourcesAsync();
            return Ok(new { success = true, message = "Probe complete", probes });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Reverb sold-source probe failed");
            return StatusCode(500, new { success = false, message = "Probe failed", error = ex.Message });
        }
    }

    /// <summary>
    /// ONE-OFF MAINTENANCE: import Reverb listings that sold before this site existed so they
    /// appear in the /sold gallery. Writes only to my_listings — never to transactions.
    /// Call without confirm to preview; call with confirm=true to write. Remove once run.
    /// </summary>
    [HttpPost("backfill-sold-listings")]
    public async Task<IActionResult> BackfillSoldListings(
        [FromQuery] bool confirm = false,
        [FromQuery] int maxPerRun = 40,
        [FromQuery] bool includeEnded = false)
    {
        _logger.LogInformation(
            "Sold-listing backfill requested (confirm={Confirm}, maxPerRun={Max}, includeEnded={Ended})",
            confirm, maxPerRun, includeEnded);

        try
        {
            var result = await _scraperService.BackfillSoldListingsAsync(confirm, maxPerRun, includeEnded);

            return Ok(new
            {
                success = true,
                confirmed = result.Confirmed,
                message = result.Confirmed
                    ? $"Imported {result.Imported} sold listings"
                    : $"Preview only — {result.Items.Count} sold listings would be imported",
                totalReverbListings = result.TotalReverbListings,
                soldOnReverb = result.SoldOnReverb,
                endedOnReverb = result.EndedOnReverb,
                endedSkippedDuplicateTitle = result.EndedSkippedDuplicateTitle,
                alreadyOnSite = result.AlreadyOnSite,
                duplicatesInFeed = result.DuplicatesInFeed,
                skippedNoLink = result.SkippedNoLink,
                imported = result.Imported,
                pendingTotal = result.PendingTotal,
                remaining = result.Remaining,
                totalPhotos = result.TotalPhotos,
                stateTally = result.StateTally,
                duration = result.Duration.ToString(),
                items = result.Items,
                output = result.OutputLines
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Sold-listing backfill failed");
            return StatusCode(500, new
            {
                success = false,
                message = "Sold-listing backfill failed",
                error = ex.Message
            });
        }
    }

    /// <summary>
    /// Manually trigger the review scraper to fetch reviews from Reverb
    /// </summary>
    [HttpPost("run-review-scraper")]
    public async Task<IActionResult> RunReviewScraper()
    {
        _logger.LogInformation("Manual review scraper trigger requested");

        try
        {
            var result = await _reviewScraperService.RunAsync();

            _logger.LogInformation("Review scraper completed successfully: {ReviewsImported} reviews imported",
                result.ReviewsImported);

            return Ok(new
            {
                success = true,
                message = "Review scraper completed successfully",
                reviewsImported = result.ReviewsImported,
                duration = result.Duration.ToString(),
                output = result.OutputLines
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to run review scraper");
            return StatusCode(500, new
            {
                success = false,
                message = "Failed to run review scraper",
                error = ex.Message
            });
        }
    }

    /// <summary>
    /// Initialize original_price for all listings that don't have it set
    /// </summary>
    [HttpPost("initialize-original-prices")]
    public async Task<IActionResult> InitializeOriginalPrices()
    {
        _logger.LogInformation("Initialize original prices requested");

        try
        {
            var updatedCount = await _mongoDbService.InitializeOriginalPricesAsync();

            return Ok(new
            {
                success = true,
                message = $"Initialized original_price for {updatedCount} listing(s)",
                updatedCount
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initialize original prices");
            return StatusCode(500, new
            {
                success = false,
                message = "Failed to initialize original prices",
                error = ex.Message
            });
        }
    }

    /// <summary>
    /// Delete manually entered reviews (those without a Reverb order ID)
    /// </summary>
    [HttpDelete("reviews/manual")]
    public async Task<IActionResult> DeleteManualReviews()
    {
        _logger.LogInformation("Delete manual reviews requested");

        try
        {
            var deletedCount = await _mongoDbService.DeleteManualReviewsAsync();

            return Ok(new
            {
                success = true,
                message = $"Deleted {deletedCount} manually entered reviews",
                deletedCount
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete manual reviews");
            return StatusCode(500, new
            {
                success = false,
                message = "Failed to delete manual reviews",
                error = ex.Message
            });
        }
    }

    /// <summary>
    /// Get all listings including disabled ones for admin view
    /// </summary>
    /// <remarks>
    /// <c>slim=true</c> leaves out each description and all but the first photo, which is
    /// all a list needs and a small fraction of the data. <c>ids</c> (comma separated)
    /// returns just those listings in full, for the exports that do need everything.
    /// </remarks>
    [HttpGet("listings")]
    public async Task<IActionResult> GetAllListingsForAdmin([FromQuery] bool slim = false, [FromQuery] string? ids = null)
    {
        List<MyListing> listings;
        if (!string.IsNullOrWhiteSpace(ids))
        {
            var wanted = ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(id => MongoDB.Bson.ObjectId.TryParse(id, out _))
                .Distinct()
                .ToList();
            listings = wanted.Count > 0
                ? (await _mongoDbService.GetListingsByIdsAsync(wanted)).OrderByDescending(l => l.ScrapedAt).ToList()
                : new List<MyListing>();
        }
        else
        {
            listings = slim
                ? await _mongoDbService.GetAllListingCardsForAdminAsync()
                : await _mongoDbService.GetAllListingsForAdminAsync();

            // Active listings go newest listed first. scraped_at moves every time the
            // scraper touches a listing, so it says nothing about when a guitar went up.
            // Sold listings keep the order the database gave them.
            listings = listings
                .Where(l => !l.Disabled)
                .OrderByDescending(l => l.ListedAt ?? l.ScrapedAt)
                .Concat(listings.Where(l => l.Disabled))
                .ToList();
        }

        // Reservation state so listing rows can show a badge with type + holder at a glance.
        var reservations = await _mongoDbService.GetActiveReservationsByListingIdsAsync(
            listings.Select(l => l.Id!));

        var holderIds = reservations.Values
            .Where(r => !r.IsUnassigned)
            .Select(r => r.UserId!)
            .Distinct()
            .ToList();
        var holders = holderIds.Count > 0
            ? (await _mongoDbService.GetUsersByIdsAsync(holderIds)).ToDictionary(u => u.Id!, u => u)
            : new Dictionary<string, Models.User>();

        var viewCounts = await _mongoDbService.GetListingViewCountsAsync();
        var watcherCounts = await _mongoDbService.GetWatcherCountsAsync();

        // Guest sellers' guitars sell through the shop's checkout, so the row says whose it is.
        var sellerIds = listings
            .Where(l => !string.IsNullOrEmpty(l.SellerId))
            .Select(l => l.SellerId!)
            .Distinct()
            .ToList();
        var sellers = sellerIds.Count > 0
            ? (await _mongoDbService.GetUsersByIdsAsync(sellerIds)).ToDictionary(u => u.Id!, u => u)
            : new Dictionary<string, Models.User>();

        return Ok(listings.Select(l =>
        {
            reservations.TryGetValue(l.Id!, out var reservation);
            var isReserved = reservation != null && reservation.IsActive;

            Models.User? holder = null;
            if (isReserved && !reservation!.IsUnassigned)
            {
                holders.TryGetValue(reservation.UserId!, out holder);
            }

            return new
            {
                id = l.Id,
                listing_title = l.ListingTitle,
                description = l.Description,
                condition = l.Condition,
                images = l.Images,
                price = l.Price,
                currency = l.Currency,
                disabled = l.Disabled,
                featured = l.Featured,
                seller_id = l.SellerId,
                seller_name = l.SellerId == null
                    ? null
                    : sellers.TryGetValue(l.SellerId, out var seller) ? seller.FullName : "Removed seller",
                view_count = viewCounts.GetValueOrDefault(l.Id!),
                watcher_count = watcherCounts.GetValueOrDefault(l.Id!),
                is_reserved = isReserved,
                reservation_id = isReserved ? reservation!.Id : null,
                reservation_type = isReserved ? reservation!.Type : null,
                reservation_type_label = isReserved ? ReservationType.Label(reservation!.Type) : null,
                reservation_status = isReserved ? reservation!.Status : null,
                reservation_user_name = holder?.FullName,
                reservation_unassigned = isReserved && reservation!.IsUnassigned
            };
        }));
    }

    /// <summary>
    /// Choose the guitar shown in the homepage hero. Exactly one listing is featured at
    /// a time, so this clears any previous pick.
    /// </summary>
    [HttpPut("listings/{id}/featured")]
    public async Task<IActionResult> SetFeaturedListing(string id)
    {
        var listing = await _mongoDbService.GetMyListingByIdAsync(id);
        if (listing == null)
        {
            return NotFound(new { error = "Listing not found" });
        }

        // Featuring something nobody can buy sends the homepage's most prominent slot to
        // a dead end, so refuse it here rather than let the hero silently drop the card.
        if (listing.Disabled || listing.Pending)
        {
            return Conflict(new
            {
                error = "listing_unavailable",
                message = "This guitar isn't live on the site, so it can't be featured. Re-enable it first."
            });
        }

        await _mongoDbService.SetFeaturedListingAsync(id);
        return Ok(new { id, featured = true });
    }

    /// <summary>
    /// Clear the featured guitar, leaving the hero without a featured slot.
    /// </summary>
    [HttpDelete("listings/featured")]
    public async Task<IActionResult> ClearFeaturedListing()
    {
        await _mongoDbService.ClearFeaturedListingAsync();
        return Ok(new { featured = (string?)null });
    }

    /// <summary>
    /// Toggle the disabled status of a listing
    /// </summary>
    [HttpPatch("listings/{id}/toggle-disabled")]
    public async Task<IActionResult> ToggleListingDisabled(string id)
    {
        var listing = await _mongoDbService.GetMyListingByIdAsync(id);
        if (listing == null)
        {
            return NotFound(new { error = "Listing not found" });
        }

        var newDisabledStatus = !listing.Disabled;

        // Taking a reserved guitar out of inventory would strand its reservation and
        // leave the customer's locked cart item orphaned. Make the admin resolve the
        // reservation first — "Convert to sale" if this customer bought it, "Cancel"
        // if it went elsewhere — so the record says what actually happened.
        if (newDisabledStatus)
        {
            var reservation = await _mongoDbService.GetActiveReservationByListingAsync(id);
            if (reservation != null)
            {
                var holder = reservation.IsUnassigned
                    ? null
                    : await _mongoDbService.GetUserByIdAsync(reservation.UserId!);

                return Conflict(new
                {
                    error = "reservation_active",
                    message = holder != null
                        ? $"This guitar is on hold for {holder.FullName}. Resolve the reservation first — " +
                          "\"Convert to sale\" if they bought it, or \"Cancel\" if it sold elsewhere."
                        : "This guitar has an active reservation. Resolve it first — " +
                          "\"Convert to sale\" or \"Cancel\" on the Reservations tab.",
                    reservationId = reservation.Id,
                    depositPaid = reservation.DepositPaidAmount
                });
            }
        }

        var success = await _mongoDbService.SetListingDisabledAsync(id, newDisabledStatus);

        if (!success)
        {
            return StatusCode(500, new { error = "Failed to update listing" });
        }

        return Ok(new { id, disabled = newDisabledStatus });
    }

    /// <summary>
    /// Update the price of a listing
    /// </summary>
    [HttpPatch("listings/{id}/price")]
    public async Task<IActionResult> UpdateListingPrice(string id, [FromBody] UpdatePriceRequest request)
    {
        if (request.Price <= 0)
        {
            return BadRequest(new { error = "Price must be a positive number" });
        }

        var listing = await _mongoDbService.GetMyListingByIdAsync(id);
        if (listing == null)
        {
            return NotFound(new { error = "Listing not found" });
        }

        var success = await _mongoDbService.UpdateListingPriceAsync(id, request.Price);

        if (!success)
        {
            return StatusCode(500, new { error = "Failed to update price" });
        }

        return Ok(new { id, price = request.Price });
    }

    public class UpdatePriceRequest
    {
        public decimal Price { get; set; }
    }

    /// <summary>
    /// Delete a listing permanently
    /// </summary>
    [HttpDelete("listings/{id}")]
    public async Task<IActionResult> DeleteListing(string id)
    {
        var listing = await _mongoDbService.GetMyListingByIdAsync(id);
        if (listing == null)
        {
            return NotFound(new { error = "Listing not found" });
        }

        var success = await _mongoDbService.DeleteMyListingAsync(id);

        if (!success)
        {
            return StatusCode(500, new { error = "Failed to delete listing" });
        }

        _logger.LogInformation("Deleted listing {Id}: {Title}", id, listing.ListingTitle);

        return Ok(new { success = true, message = "Listing deleted successfully" });
    }

    /// <summary>
    /// Clean up duplicate listings (keeps most recent by ScrapedAt, deletes others)
    /// </summary>
    [HttpPost("cleanup-duplicates")]
    public async Task<IActionResult> CleanupDuplicates()
    {
        _logger.LogInformation("Duplicate cleanup requested");

        try
        {
            var (duplicatesFound, deleted) = await _mongoDbService.CleanupDuplicateListingsAsync();

            return Ok(new
            {
                success = true,
                message = $"Cleanup complete: found {duplicatesFound} duplicates, deleted {deleted}",
                duplicatesFound,
                deleted
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to clean up duplicates");
            return StatusCode(500, new
            {
                success = false,
                message = "Failed to clean up duplicates",
                error = ex.Message
            });
        }
    }

    /// <summary>
    /// Normalize existing ReverbLink URLs (enforce https, remove trailing slashes)
    /// </summary>
    [HttpPost("normalize-reverb-links")]
    public async Task<IActionResult> NormalizeReverbLinks()
    {
        _logger.LogInformation("ReverbLink normalization requested");

        try
        {
            var (processed, updated) = await _mongoDbService.NormalizeExistingReverbLinksAsync();

            return Ok(new
            {
                success = true,
                message = $"Normalization complete: processed {processed} listings, updated {updated}",
                processed,
                updated
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to normalize ReverbLink URLs");
            return StatusCode(500, new
            {
                success = false,
                message = "Failed to normalize ReverbLink URLs",
                error = ex.Message
            });
        }
    }

    /// <summary>
    /// Seed reviews from markdown text format
    /// Format: Guitar Name\nReviewer N. – Month Day, Year\nReview text
    /// </summary>
    [HttpPost("seed-reviews")]
    public async Task<IActionResult> SeedReviews([FromBody] SeedReviewsRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.ReviewsText))
        {
            return BadRequest(new { error = "Reviews text is required" });
        }

        _logger.LogInformation("Seeding reviews from provided text");

        try
        {
            var reviews = ParseReviewsFromMarkdown(request.ReviewsText);

            if (reviews.Count == 0)
            {
                return BadRequest(new { error = "No valid reviews found in the provided text" });
            }

            long deletedCount = 0;
            if (request.ClearExisting)
            {
                deletedCount = await _mongoDbService.DeleteAllReviewsAsync();
                _logger.LogInformation("Cleared {Count} existing reviews", deletedCount);
            }

            await _mongoDbService.InsertManyReviewsAsync(reviews);

            _logger.LogInformation("Seeded {Count} reviews successfully", reviews.Count);

            return Ok(new
            {
                success = true,
                message = $"Successfully seeded {reviews.Count} reviews" + (request.ClearExisting ? $" (cleared {deletedCount} existing)" : ""),
                count = reviews.Count,
                deleted = deletedCount
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to seed reviews");
            return StatusCode(500, new
            {
                success = false,
                message = "Failed to seed reviews",
                error = ex.Message
            });
        }
    }

    private List<Review> ParseReviewsFromMarkdown(string text)
    {
        var reviews = new List<Review>();
        var lines = text.Split('\n').Select(l => l.Trim()).ToList();

        // Pattern for reviewer line: "Name L. – Month Day, Year" or "Name L. – Month Dayth, Year"
        var reviewerPattern = new Regex(@"^(.+?)\s+[–-]\s+(\w+)\s+(\d+)(?:st|nd|rd|th)?,?\s+(\d{4})$", RegexOptions.Compiled);

        string? currentGuitarName = null;
        string? currentReviewerName = null;
        DateTime? currentReviewDate = null;
        var currentReviewText = new List<string>();

        void SavePendingReview()
        {
            if (currentGuitarName != null && currentReviewerName != null && currentReviewDate.HasValue)
            {
                reviews.Add(new Review
                {
                    GuitarName = currentGuitarName,
                    ReviewerName = currentReviewerName,
                    ReviewDate = currentReviewDate.Value,
                    Rating = 5,
                    ReviewText = string.Join(" ", currentReviewText).Trim()
                });
            }
            currentGuitarName = null;
            currentReviewerName = null;
            currentReviewDate = null;
            currentReviewText.Clear();
        }

        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];

            // Skip header line
            if (line.StartsWith("5 stars reviews", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(line))
            {
                SavePendingReview();
                continue;
            }

            // Check if this is a reviewer line
            var reviewerMatch = reviewerPattern.Match(line);
            if (reviewerMatch.Success)
            {
                // Save any pending review before starting a new one
                SavePendingReview();

                // The previous line should be the guitar name
                if (i > 0 && !string.IsNullOrEmpty(lines[i - 1]))
                {
                    var prevLine = lines[i - 1];
                    // Make sure the previous line isn't also a reviewer line or the header
                    if (!reviewerPattern.IsMatch(prevLine) &&
                        !prevLine.StartsWith("5 stars reviews", StringComparison.OrdinalIgnoreCase))
                    {
                        currentGuitarName = prevLine;
                    }
                }

                currentReviewerName = reviewerMatch.Groups[1].Value.Trim();
                var month = reviewerMatch.Groups[2].Value;
                var day = int.Parse(reviewerMatch.Groups[3].Value);
                var year = int.Parse(reviewerMatch.Groups[4].Value);

                if (DateTime.TryParseExact($"{month} {day}, {year}", "MMMM d, yyyy",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                {
                    currentReviewDate = DateTime.SpecifyKind(date, DateTimeKind.Utc);
                }
                else if (DateTime.TryParseExact($"{month} {day}, {year}", "MMM d, yyyy",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var date2))
                {
                    currentReviewDate = DateTime.SpecifyKind(date2, DateTimeKind.Utc);
                }
            }
            else if (currentReviewerName != null)
            {
                // Check if this line is actually the next guitar name (next line is a reviewer)
                if (i + 1 < lines.Count && reviewerPattern.IsMatch(lines[i + 1]))
                {
                    // This line is the next guitar name, save current review
                    SavePendingReview();
                    // Don't add this to review text, it will be picked up as guitar name
                }
                else
                {
                    // This is review text
                    currentReviewText.Add(line);
                }
            }
        }

        // Don't forget the last review
        SavePendingReview();

        return reviews;
    }

    public class SeedReviewsRequest
    {
        public string ReviewsText { get; set; } = string.Empty;
        public bool ClearExisting { get; set; } = false;
    }

    /// <summary>
    /// Get all conversations with offers
    /// </summary>
    [HttpGet("conversation-offers")]
    public async Task<IActionResult> GetConversationOffers([FromQuery] string? status = null)
    {
        var conversationsTask = _mongoDbService.GetConversationsWithOffersAsync(status);
        var adminTask = _mongoDbService.GetAdminUserAsync();
        await Task.WhenAll(conversationsTask, adminTask);
        var conversations = conversationsTask.Result;
        var adminUser = adminTask.Result;

        // Two batched lookups for the whole list, not two per conversation.
        string? BuyerOf(Conversation c) => c.ParticipantIds.FirstOrDefault(p => p != adminUser?.Id);
        var buyersTask = _mongoDbService.GetUsersByIdsAsync(conversations.Select(BuyerOf));
        var listingsTask = _mongoDbService.GetListingCardsByIdsAsync(conversations.Select(c => c.ListingId));
        await Task.WhenAll(buyersTask, listingsTask);
        var buyers = buyersTask.Result.ToDictionary(u => u.Id!, u => u);
        var listingCards = listingsTask.Result;

        var result = new List<object>();
        foreach (var conv in conversations)
        {
            var buyerId = BuyerOf(conv);
            var buyer = buyerId != null ? buyers.GetValueOrDefault(buyerId) : null;
            var listing = conv.ListingId != null ? listingCards.GetValueOrDefault(conv.ListingId) : null;

            result.Add(new
            {
                Id = conv.Id,
                BuyerId = buyerId,
                BuyerName = buyer?.FullName ?? "Unknown",
                BuyerEmail = buyer?.Email,
                ListingId = conv.ListingId,
                ListingTitle = listing?.ListingTitle,
                ListingImage = listing?.Images?.FirstOrDefault(),
                ListingPrice = listing?.Price,
                ActiveOfferAmount = conv.ActiveOfferAmount,
                ActiveOfferBy = conv.ActiveOfferBy,
                PendingActionBy = conv.PendingActionBy,
                OfferExpiresAt = conv.OfferExpiresAt,
                OfferStatus = conv.OfferStatus,
                AcceptedAmount = conv.AcceptedAmount,
                LastMessage = conv.LastMessage,
                LastMessageAt = conv.LastMessageAt,
                CreatedAt = conv.CreatedAt
            });
        }

        return Ok(result);
    }

    /// <summary>
    /// The two counts the admin navigation shows: unread messages and offers awaiting an
    /// answer. Counted in the database so the nav does not have to download both lists.
    /// </summary>
    [HttpGet("badges")]
    public async Task<IActionResult> GetBadges()
    {
        var adminId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(adminId))
        {
            return Unauthorized(new { error = "Invalid token" });
        }

        var messagesTask = _mongoDbService.GetUnreadMessageCountAsync(adminId);
        var offersTask = _mongoDbService.CountActiveOffersAsync();
        await Task.WhenAll(messagesTask, offersTask);

        return Ok(new { messages = messagesTask.Result, offers = offersTask.Result });
    }

    /// <summary>How many orders exist, for the new-order check that runs every 30 seconds.</summary>
    [HttpGet("orders/count")]
    public async Task<IActionResult> GetOrderCount()
    {
        return Ok(new { count = await _mongoDbService.CountOrdersAsync() });
    }

    /// <summary>
    /// Get all orders for admin management
    /// </summary>
    [HttpGet("orders")]
    public async Task<IActionResult> GetAllOrdersForAdmin()
    {
        var orders = await _mongoDbService.GetAllOrdersAsync();

        // One batched lookup for every buyer rather than a query per order.
        var buyers = (await _mongoDbService.GetUsersByIdsAsync(orders.Select(o => o.UserId)))
            .ToDictionary(u => u.Id!, u => u);

        var result = new List<AdminOrderDto>();
        foreach (var order in orders)
        {
            string buyerName = "";
            string buyerEmail = "";

            // Look up buyer info
            if (!string.IsNullOrEmpty(order.UserId))
            {
                var user = buyers.GetValueOrDefault(order.UserId);
                buyerName = user?.FullName ?? "";
                buyerEmail = user?.Email ?? "";
            }
            else
            {
                // No account behind the order (guest checkout, in-person sale): the order
                // itself is the only record of who bought it.
                buyerEmail = order.GuestEmail ?? "";
                buyerName = order.BuyerName ?? order.ShippingAddress.FullName;
            }

            result.Add(new AdminOrderDto
            {
                Id = order.Id!,
                PaymentMethod = order.PaymentMethod,
                OrderType = order.OrderType,
                Source = order.Source,
                Fulfillment = order.Fulfillment,
                NeedsDetails = order.NeedsDetails,
                HasAccount = !string.IsNullOrEmpty(order.UserId),
                BuyerPhone = order.BuyerPhone,
                AdminNotes = order.AdminNotes,
                DeliveredAt = order.DeliveredAt,
                Items = order.Items.Select(i => new AdminOrderItemDto
                {
                    ListingId = i.ListingId,
                    ListingTitle = i.ListingTitle,
                    Price = i.Price,
                    Currency = i.Currency,
                    Quantity = i.Quantity
                }).ToList(),
                ShippingAddress = new AdminOrderShippingAddressDto
                {
                    FullName = order.ShippingAddress.FullName,
                    Line1 = order.ShippingAddress.Line1,
                    Line2 = order.ShippingAddress.Line2,
                    City = order.ShippingAddress.City,
                    State = order.ShippingAddress.State,
                    PostalCode = order.ShippingAddress.PostalCode,
                    Country = order.ShippingAddress.Country
                },
                TotalAmount = order.TotalAmount,
                DiscountCode = order.DiscountCode,
                DiscountAmount = order.DiscountAmount,
                StoreCreditApplied = order.StoreCreditApplied,
                DepositApplied = order.DepositApplied,
                AmountPaid = Math.Max(0m, order.TotalAmount - order.DiscountAmount - order.StoreCreditApplied - order.DepositApplied),
                Currency = order.Currency,
                Status = order.Status,
                CreatedAt = order.CreatedAt,
                BuyerName = buyerName,
                BuyerEmail = buyerEmail,
                TrackingCarrier = order.TrackingCarrier,
                TrackingNumber = order.TrackingNumber,
                ShippingAmount = order.ShippingAmount,
                PrintfulStatus = order.Printful?.Status
            });
        }

        // Return newest orders first
        return Ok(result.OrderByDescending(o => o.CreatedAt));
    }

    /// <summary>
    /// Update order tracking information
    /// </summary>
    [HttpPatch("orders/{id}/tracking")]
    public async Task<IActionResult> UpdateOrderTracking(string id, [FromBody] UpdateOrderTrackingRequest request)
    {
        // Get the order first to retrieve buyer email
        var order = await _mongoDbService.GetOrderByIdAsync(id);
        if (order == null)
        {
            return NotFound(new { error = "Order not found" });
        }

        // Update tracking
        var success = await _mongoDbService.UpdateOrderTrackingAsync(id, request.TrackingCarrier, request.TrackingNumber);
        if (!success)
        {
            return NotFound(new { error = "Failed to update order" });
        }

        // Sync the same tracking onto each item's linked finance transaction. Merch has
        // no such transaction: its items are not guitars from the books.
        foreach (var item in order.OrderType == OrderType.Merch ? new List<OrderItem>() : order.Items)
        {
            await _mongoDbService.SetTransactionTrackingByListingAsync(
                item.ListingId, item.ListingTitle, request.TrackingCarrier, request.TrackingNumber);
        }

        // Send shipping notification email if tracking is being added
        if (!string.IsNullOrEmpty(request.TrackingCarrier) && !string.IsNullOrEmpty(request.TrackingNumber))
        {
            string? buyerEmail = null;

            // Get buyer email from user account or guest email
            if (!string.IsNullOrEmpty(order.UserId))
            {
                var user = await _mongoDbService.GetUserByIdAsync(order.UserId);
                buyerEmail = user?.Email;
            }
            else if (!string.IsNullOrEmpty(order.GuestEmail))
            {
                buyerEmail = order.GuestEmail;
            }

            if (!string.IsNullOrEmpty(buyerEmail))
            {
                var itemTitles = order.Items.Select(i => i.ListingTitle).ToList();
                _ = _emailService.SendOrderShippedNotificationAsync(
                    buyerEmail,
                    order.Id!,
                    request.TrackingCarrier,
                    request.TrackingNumber,
                    itemTitles
                );
            }
        }

        return Ok(new { success = true });
    }

    /// <summary>
    /// Update order status (e.g., mark as delivered)
    /// </summary>
    [HttpPatch("orders/{id}/status")]
    public async Task<IActionResult> UpdateOrderStatus(string id, [FromBody] UpdateOrderStatusRequest request)
    {
        var validStatuses = new[] { "completed", "shipped", "delivered", "pending", "cancelled" };
        if (string.IsNullOrEmpty(request.Status) || !validStatuses.Contains(request.Status.ToLower()))
        {
            return BadRequest(new { error = "Invalid status. Valid values: completed, shipped, delivered, pending, cancelled" });
        }

        var newStatus = request.Status.ToLower();

        // Fetch order before updating (needed for cancellation email)
        var order = await _mongoDbService.GetOrderByIdAsync(id);
        if (order == null)
        {
            return NotFound(new { error = "Order not found" });
        }

        var success = await _mongoDbService.UpdateOrderStatusAsync(id, newStatus);
        if (!success)
        {
            return NotFound(new { error = "Order not found" });
        }

        // Send cancellation email when order is cancelled
        if (newStatus == "cancelled")
        {
            string? buyerEmail = null;

            if (!string.IsNullOrEmpty(order.UserId))
            {
                var user = await _mongoDbService.GetUserByIdAsync(order.UserId);
                buyerEmail = user?.Email;
            }
            else if (!string.IsNullOrEmpty(order.GuestEmail))
            {
                buyerEmail = order.GuestEmail;
            }

            if (!string.IsNullOrEmpty(buyerEmail))
            {
                var items = order.Items.Select(i => (i.ListingTitle, i.Price, order.Currency)).ToList();
                _ = _emailService.SendOrderCancellationEmailAsync(
                    buyerEmail,
                    order.Id!,
                    items,
                    order.TotalAmount
                );
            }
        }

        return Ok(new { success = true });
    }

    /// <summary>
    /// Fills in who bought an account-less order (guest or in-person). Account-backed
    /// orders refuse name and email changes — the account is the source of truth there —
    /// but accept notes. Saving clears the "needs details" flag.
    /// </summary>
    [HttpPatch("orders/{id}/details")]
    public async Task<IActionResult> UpdateOrderDetails(string id, [FromBody] UpdateOrderDetailsRequest request)
    {
        var order = await _mongoDbService.GetOrderByIdAsync(id);
        if (order == null)
        {
            return NotFound(new { error = "Order not found" });
        }

        var hasAccount = !string.IsNullOrEmpty(order.UserId);
        var wantsIdentityChange =
            request.BuyerName != null || request.BuyerEmail != null || request.BuyerPhone != null;
        if (hasAccount && wantsIdentityChange)
        {
            return BadRequest(new { error = "This order belongs to an account; edit the buyer from their profile instead." });
        }

        var email = Trim(request.BuyerEmail);
        if (email != null && !Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))
        {
            return BadRequest(new { error = "That email address doesn't look right." });
        }

        OrderShippingAddress? address = null;
        if (request.ShippingAddress != null)
        {
            var a = request.ShippingAddress;
            address = new OrderShippingAddress
            {
                FullName = Trim(a.FullName) ?? Trim(request.BuyerName) ?? order.BuyerName ?? "",
                Line1 = Trim(a.Line1) ?? "",
                Line2 = Trim(a.Line2),
                City = Trim(a.City) ?? "",
                State = Trim(a.State) ?? "",
                PostalCode = Trim(a.PostalCode) ?? "",
                Country = Trim(a.Country) ?? ""
            };
        }

        var updated = await _mongoDbService.UpdateOrderDetailsAsync(
            id,
            buyerName: hasAccount ? null : Trim(request.BuyerName),
            buyerEmail: hasAccount ? null : email,
            buyerPhone: hasAccount ? null : Trim(request.BuyerPhone),
            adminNotes: request.AdminNotes == null ? null : request.AdminNotes.Trim(),
            shippingAddress: address,
            clearNeedsDetails: true);

        if (!updated)
        {
            return NotFound(new { error = "Order not found" });
        }

        return Ok(new { success = true });
    }

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public class UpdateOrderDetailsRequest
    {
        public string? BuyerName { get; set; }
        public string? BuyerEmail { get; set; }
        public string? BuyerPhone { get; set; }
        public string? AdminNotes { get; set; }
        public AdminOrderShippingAddressDto? ShippingAddress { get; set; }
    }

    public class UpdateOrderStatusRequest
    {
        public string Status { get; set; } = string.Empty;
    }

    public class AdminOrderDto
    {
        public string Id { get; set; } = string.Empty;
        public string PaymentMethod { get; set; } = string.Empty;
        public string OrderType { get; set; } = Models.OrderType.Sale;
        /// <summary>"web" or "in_person".</summary>
        public string Source { get; set; } = OrderSource.Web;
        /// <summary>"ship" or "handed_over".</summary>
        public string Fulfillment { get; set; } = OrderFulfillment.Ship;
        /// <summary>True while an account-less order is still missing the buyer's details.</summary>
        public bool NeedsDetails { get; set; }
        /// <summary>False for guest and in-person orders, whose buyer lives on the order itself.</summary>
        public bool HasAccount { get; set; }
        public string? BuyerPhone { get; set; }
        public string? AdminNotes { get; set; }
        public DateTime? DeliveredAt { get; set; }
        public List<AdminOrderItemDto> Items { get; set; } = new();
        public AdminOrderShippingAddressDto ShippingAddress { get; set; } = new();
        public decimal TotalAmount { get; set; }
        public string? DiscountCode { get; set; }
        public decimal DiscountAmount { get; set; }
        public decimal StoreCreditApplied { get; set; }
        public decimal DepositApplied { get; set; }
        /// <summary>What was actually charged after any discount, store credit and deposit came off.</summary>
        public decimal AmountPaid { get; set; }
        public string Currency { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public string BuyerName { get; set; } = string.Empty;
        public string BuyerEmail { get; set; } = string.Empty;
        public string? TrackingCarrier { get; set; }
        public string? TrackingNumber { get; set; }
        /// <summary>Shipping the buyer paid, included in TotalAmount. Merch orders only.</summary>
        public decimal ShippingAmount { get; set; }
        /// <summary>Where a merch order stands with Printful; null on every other order.</summary>
        public string? PrintfulStatus { get; set; }
    }

    public class UpdateOrderTrackingRequest
    {
        public string? TrackingCarrier { get; set; }
        public string? TrackingNumber { get; set; }
    }

    public class AdminOrderItemDto
    {
        public string ListingId { get; set; } = string.Empty;
        public string ListingTitle { get; set; } = string.Empty;
        public decimal Price { get; set; }
        public string Currency { get; set; } = string.Empty;
        public int Quantity { get; set; }
    }

    public class AdminOrderShippingAddressDto
    {
        public string FullName { get; set; } = string.Empty;
        public string Line1 { get; set; } = string.Empty;
        public string? Line2 { get; set; }
        public string City { get; set; } = string.Empty;
        public string State { get; set; } = string.Empty;
        public string PostalCode { get; set; } = string.Empty;
        public string Country { get; set; } = string.Empty;
    }

    /// <summary>
    /// Get all pending cart items for admin management
    /// </summary>
    [HttpGet("pending-cart-items")]
    public async Task<IActionResult> GetAllPendingCartItemsForAdmin()
    {
        var items = await _mongoDbService.GetAllPendingCartItemsAsync();

        var result = new List<AdminPendingCartItemDto>();
        foreach (var item in items)
        {
            var buyer = await _mongoDbService.GetUserByIdAsync(item.UserId);

            result.Add(new AdminPendingCartItemDto
            {
                Id = item.Id!,
                UserId = item.UserId,
                ListingId = item.ListingId,
                OfferId = item.OfferId,
                Price = item.Price,
                Currency = item.Currency,
                ListingTitle = item.ListingTitle,
                ListingImage = item.ListingImage,
                CreatedAt = item.CreatedAt,
                ExpiresAt = item.ExpiresAt,
                BuyerName = buyer?.FullName ?? "Unknown",
                BuyerEmail = buyer?.Email ?? ""
            });
        }

        return Ok(result);
    }

    /// <summary>
    /// Cancel a pending cart item and re-enable the listing
    /// </summary>
    [HttpDelete("pending-cart-items/{id}")]
    public async Task<IActionResult> CancelPendingCartItem(string id)
    {
        var item = await _mongoDbService.GetPendingCartItemByIdAsync(id);
        if (item == null)
        {
            return NotFound(new { error = "Pending cart item not found" });
        }

        // Re-enable the listing
        await _mongoDbService.SetListingDisabledAsync(item.ListingId, false);

        // Delete the pending cart item
        var deleted = await _mongoDbService.DeletePendingCartItemAsync(id);
        if (!deleted)
        {
            return StatusCode(500, new { error = "Failed to delete pending cart item" });
        }

        _logger.LogInformation("Admin cancelled pending cart item {Id} for listing {ListingId}", id, item.ListingId);

        return Ok(new { success = true, id, listingId = item.ListingId });
    }

    public class AdminPendingCartItemDto
    {
        public string Id { get; set; } = string.Empty;
        public string UserId { get; set; } = string.Empty;
        public string ListingId { get; set; } = string.Empty;
        public string OfferId { get; set; } = string.Empty;
        public decimal Price { get; set; }
        public string Currency { get; set; } = string.Empty;
        public string ListingTitle { get; set; } = string.Empty;
        public string ListingImage { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }

        /// <summary>Null means the lock never expires (deposit-backed).</summary>
        public DateTime? ExpiresAt { get; set; }
        public string BuyerName { get; set; } = string.Empty;
        public string BuyerEmail { get; set; } = string.Empty;
    }

    // Deal Finder endpoints

    /// <summary>
    /// Get potential buys with filtering and sorting
    /// </summary>
    [HttpGet("potential-buys")]
    public async Task<IActionResult> GetPotentialBuys(
        [FromQuery] string? status,
        [FromQuery] string? sort,
        [FromQuery] int page = 1,
        [FromQuery] int perPage = 20,
        [FromQuery] string? search = null,
        [FromQuery] decimal? minPrice = null,
        [FromQuery] decimal? maxPrice = null,
        [FromQuery] int? maxSellerReviews = null,
        [FromQuery] bool atOrBelowMedian = false,
        CancellationToken ct = default)
    {
        try
        {
            var (potentialBuys, totalCount) = await _mongoDbService.GetPotentialBuysAsync(status, sort, page, perPage, search, minPrice, maxPrice, maxSellerReviews, atOrBelowMedian, ct);
            return Ok(new
            {
                items = potentialBuys,
                total = totalCount,
                page,
                perPage,
                totalPages = (int)Math.Ceiling((double)totalCount / perPage)
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get potential buys");
            return StatusCode(500, new { error = "Failed to load deals", details = ex.Message });
        }
    }

    /// <summary>
    /// Get deal finder statistics
    /// </summary>
    [HttpGet("potential-buys/stats")]
    public async Task<IActionResult> GetPotentialBuyStats(CancellationToken ct = default)
    {
        try
        {
            var stats = await _mongoDbService.GetPotentialBuyStatsAsync(ct);
            return Ok(stats);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get potential buy stats");
            return StatusCode(500, new { error = "Failed to load stats", details = ex.Message });
        }
    }

    /// <summary>
    /// Dismiss a potential buy
    /// </summary>
    [HttpPatch("potential-buys/{id}/dismiss")]
    public async Task<IActionResult> DismissPotentialBuy(string id, CancellationToken ct = default)
    {
        var success = await _mongoDbService.UpdatePotentialBuyDismissedAsync(id, true, ct);
        if (!success) return NotFound();
        return Ok(new { message = "Dismissed" });
    }

    /// <summary>
    /// Dismiss multiple potential buys by IDs
    /// </summary>
    [HttpPost("potential-buys/dismiss-bulk")]
    public async Task<IActionResult> DismissPotentialBuysBulk([FromBody] DismissBulkRequest request, CancellationToken ct = default)
    {
        if (request.Ids == null || request.Ids.Count == 0)
        {
            return BadRequest(new { error = "No IDs provided" });
        }

        var count = await _mongoDbService.DismissPotentialBuysByIdsAsync(request.Ids, ct);
        return Ok(new { message = $"Dismissed {count} deals", dismissed = count });
    }

    /// <summary>
    /// Dismiss all active deals, or all active no-price-guide listings with ?status=no-price-guide
    /// </summary>
    [HttpPost("potential-buys/dismiss-all")]
    public async Task<IActionResult> DismissAllPotentialBuys([FromQuery] string? status = null, CancellationToken ct = default)
    {
        var noPriceGuide = string.Equals(status, "no-price-guide", StringComparison.OrdinalIgnoreCase);
        var count = await _mongoDbService.DismissAllActiveDealsAsync(noPriceGuide, ct);
        return Ok(new { message = $"Dismissed {count} deals", dismissed = count });
    }

    public class DismissBulkRequest
    {
        public List<string> Ids { get; set; } = new();
    }

    /// <summary>
    /// Mark a potential buy as purchased
    /// </summary>
    [HttpPatch("potential-buys/{id}/purchased")]
    public async Task<IActionResult> MarkPotentialBuyPurchased(string id, CancellationToken ct = default)
    {
        var success = await _mongoDbService.UpdatePotentialBuyPurchasedAsync(id, true, ct);
        if (!success) return NotFound();
        return Ok(new { message = "Marked as purchased" });
    }

    /// <summary>
    /// Delete a potential buy
    /// </summary>
    [HttpDelete("potential-buys/{id}")]
    public async Task<IActionResult> DeletePotentialBuy(string id, CancellationToken ct = default)
    {
        var success = await _mongoDbService.DeletePotentialBuyAsync(id, ct);
        if (!success) return NotFound();
        return Ok(new { message = "Deleted" });
    }

    /// <summary>
    /// A Reverb product's cached sold history for the deal finders' sold-history panel.
    /// Fetched from Reverb when it isn't cached yet.
    /// </summary>
    [HttpGet("product-prices/{productId}")]
    public async Task<IActionResult> GetProductPrice(string productId, CancellationToken ct = default)
    {
        if (!Regex.IsMatch(productId, @"^\d+$")) return BadRequest(new { error = "Invalid product ID" });

        var (product, stale, _) = await _soldPriceService.GetProductAsync(productId, ct);
        if (product == null) return NotFound(new { error = "Couldn't load sold history for this product from Reverb" });
        return Ok(new { product, stale });
    }

    /// <summary>
    /// A Reverb listing's details for the sold-history panel - sold listings included, since
    /// reverb.com hides them behind a "That listing sold" page.
    /// </summary>
    [HttpGet("reverb-listings/{listingId:long}")]
    public async Task<IActionResult> GetReverbListing(long listingId, [FromServices] ReverbDealFinderClient reverb, CancellationToken ct = default)
    {
        var listing = await reverb.GetListingAsync(listingId, ct);
        if (listing == null) return NotFound(new { error = "Reverb no longer has this listing" });

        return Ok(new
        {
            id = listing.Id,
            title = listing.Title,
            state = listing.State.Slug,
            condition = listing.Condition?.DisplayName,
            listedPrice = listing.Price?.Amount,
            currency = listing.Price?.Currency ?? "USD",
            year = listing.Year,
            finish = listing.Finish,
            sellerName = listing.ShopName?.Trim(),
            publishedAt = listing.PublishedAt,
            description = listing.Description,
            repairNote = RepairDetector.Find(listing.Title, listing.Description),
            photos = listing.Photos
                .Select(p => new { thumb = p.Links?.Small?.Href ?? p.Links?.Large?.Href ?? p.Links?.Full?.Href, full = p.Links?.Full?.Href ?? p.Links?.Large?.Href })
                .Where(p => !string.IsNullOrEmpty(p.thumb))
                .ToList(),
        });
    }

    public class SetProductRequest
    {
        /// <summary>A pasted reverb.com/p/... product page.</summary>
        public string? Url { get; set; }

        /// <summary>Set instead of Url to confirm the listing's current match ("Right product").</summary>
        public string? ProductId { get; set; }
    }

    /// <summary>
    /// Tie a Reverb deal-finder listing (and every future listing with the same make + model
    /// text) to a pasted reverb.com/p/... product, then re-price it.
    /// </summary>
    [HttpPost("potential-buys/{id}/product")]
    public async Task<IActionResult> SetPotentialBuyProduct(string id, [FromBody] SetProductRequest request, CancellationToken ct = default)
    {
        var buy = await _mongoDbService.GetPotentialBuyByIdAsync(id, ct);
        if (buy == null) return NotFound();

        var result = await _soldPriceService.SetManualProductAsync(buy.Make, buy.Model, request.Url, ct, request.ProductId);
        if (result == null) return BadRequest(new { error = "That isn't a Reverb product link - paste a reverb.com/p/... page" });
        if (result.Product == null) return StatusCode(422, new { error = "Couldn't find that product on Reverb - check the link" });

        SoldPriceService.Apply(buy, result, canShip: buy.ShippingPrice != null, DealThresholdPercent);
        buy.PriceGuideId = buy.ProductId;
        await _mongoDbService.ReplacePotentialBuyAsync(buy, ct);
        return Ok(buy);
    }

    public class SendOfferRequest
    {
        /// <summary>The offer for the guitar, before shipping and tax, in the listing's currency.</summary>
        public decimal Price { get; set; }
    }

    /// <summary>
    /// Send an offer on a Reverb deal-finder listing from the shop's Reverb account. A real
    /// offer: the seller can accept it, and that commits the shop to buying.
    /// </summary>
    [HttpPost("potential-buys/{id}/offer")]
    public async Task<IActionResult> SendPotentialBuyOffer(string id, [FromBody] SendOfferRequest request, [FromServices] ReverbDealFinderClient reverb, CancellationToken ct = default)
    {
        var buy = await _mongoDbService.GetPotentialBuyByIdAsync(id, ct);
        if (buy == null) return NotFound();

        if (buy.NoOffers) return BadRequest(new { error = "This seller doesn't take offers" });
        if (buy.SoldAt != null) return BadRequest(new { error = "This listing has sold" });
        if (request.Price <= 0) return BadRequest(new { error = "Enter an offer above $0" });
        if (request.Price >= buy.Price) return BadRequest(new { error = "The offer has to be under the asking price" });

        var price = Math.Round(request.Price, 2);
        var settings = await _mongoDbService.GetDealFinderSettingsAsync(ct);
        var (sent, status, error) = await reverb.MakeOfferAsync(buy.ReverbListingId, price, buy.Currency, settings.OfferMessage, ct);
        if (!sent)
        {
            var message = status is 401 or 403
                ? $"Reverb refused the shop's API key ({error ?? $"HTTP {status}"}). The key needs the write_offers scope."
                : error != null ? $"Reverb turned the offer down: {error}" : "Couldn't reach Reverb - the offer was not sent";
            return StatusCode(502, new { error = message });
        }

        var now = DateTime.UtcNow;
        await _mongoDbService.SetPotentialBuyOfferAsync(id, price, now, ct);
        await _mongoDbService.LogDealOfferAsync(DealOffer.From(buy, price, now), ct);
        _logger.LogInformation("Sent a {Price} {Currency} offer on Reverb listing {ListingId}", price, buy.Currency, buy.ReverbListingId);
        return Ok(new { offeredPrice = price, offeredAt = now });
    }

    public class DealFinderSettingsRequest
    {
        /// <summary>Sent with every Reverb offer; blank sends offers without a message.</summary>
        public string? OfferMessage { get; set; }
    }

    [HttpGet("deal-finder/settings")]
    public async Task<IActionResult> GetDealFinderSettings(CancellationToken ct = default)
    {
        var settings = await _mongoDbService.GetDealFinderSettingsAsync(ct);
        return Ok(new { offerMessage = settings.OfferMessage });
    }

    [HttpPut("deal-finder/settings")]
    public async Task<IActionResult> SaveDealFinderSettings([FromBody] DealFinderSettingsRequest request, CancellationToken ct = default)
    {
        // Missing is a malformed request, not a request to clear the message.
        if (request.OfferMessage == null) return BadRequest(new { error = "offerMessage is required" });

        var message = request.OfferMessage.Trim();
        if (message.Length > DealFinderSettings.MaxOfferMessageLength)
            return BadRequest(new { error = $"Keep the message under {DealFinderSettings.MaxOfferMessageLength} characters" });

        await _mongoDbService.SaveDealFinderSettingsAsync(new DealFinderSettings { OfferMessage = message }, ct);
        return Ok(new { offerMessage = message });
    }

    /// <summary>
    /// The raw material for the offer stats page: every offer sent from the deal finder and
    /// the date each of the shop's guitars was listed. The page does the counting, so days
    /// and weeks fall on the viewer's clock rather than UTC.
    /// </summary>
    [HttpGet("potential-buys/offer-stats")]
    public async Task<IActionResult> GetDealOfferStats(CancellationToken ct = default)
    {
        var offers = await _mongoDbService.GetDealOffersAsync(ct);
        var listed = await _mongoDbService.GetShopListingDatesAsync(ct);
        return Ok(new
        {
            offers = offers.Select(o => new
            {
                at = o.OfferedAt,
                title = o.ListingTitle,
                make = o.Make,
                link = o.ReverbLink,
                asking = o.AskingPrice,
                offered = o.OfferedPrice,
                currency = o.Currency,
                median = o.SoldMedian,
            }),
            bought = listed.Select(l => new { at = l.At, title = l.Title }),
        });
    }

    /// <summary>Same as <see cref="SetPotentialBuyProduct"/> for a Sweetwater listing.</summary>
    [HttpPost("sweetwater-potential-buys/{id}/product")]
    public async Task<IActionResult> SetSweetwaterPotentialBuyProduct(string id, [FromBody] SetProductRequest request, CancellationToken ct = default)
    {
        var buy = await _mongoDbService.GetSweetwaterPotentialBuyByIdAsync(id, ct);
        if (buy == null) return NotFound();

        var result = await _soldPriceService.SetManualProductAsync(buy.Make, buy.Model, request.Url, ct, request.ProductId);
        if (result == null) return BadRequest(new { error = "That isn't a Reverb product link - paste a reverb.com/p/... page" });
        if (result.Product == null) return StatusCode(422, new { error = "Couldn't find that product on Reverb - check the link" });

        SoldPriceService.Apply(buy, result, canShip: true, DealThresholdPercent);
        await _mongoDbService.ReplaceSweetwaterPotentialBuyAsync(buy, ct);
        return Ok(buy);
    }

    private decimal DealThresholdPercent => _configuration.GetValue<decimal>("DealFinder:DealThresholdPercent", 110);

    /// <summary>
    /// Run the deal finder scraper
    /// </summary>
    [HttpPost("run-deal-finder")]
    public async Task<IActionResult> RunDealFinder(CancellationToken ct = default)
    {
        _logger.LogInformation("Deal finder scraper requested");

        if (_dealFinderService.IsRunning)
        {
            return Conflict(new
            {
                success = false,
                message = "Deal finder is already running"
            });
        }

        try
        {
            var result = await _dealFinderService.RunAsync(ct);

            if (result.Success)
            {
                return Ok(new
                {
                    success = true,
                    message = result.Message,
                    listingsChecked = result.ListingsChecked,
                    dealsFound = result.DealsFound,
                    withPriceData = result.WithPriceData,
                    lookupErrors = result.LookupErrors,
                    duration = result.Duration.ToString()
                });
            }
            else
            {
                return StatusCode(500, new
                {
                    success = false,
                    message = result.Message,
                    error = result.Error
                });
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to run deal finder");
            return StatusCode(500, new
            {
                success = false,
                message = "Failed to run deal finder",
                error = ex.Message
            });
        }
    }

    /// <summary>
    /// Check if deal finder is currently running
    /// </summary>
    [HttpGet("deal-finder/status")]
    public IActionResult GetDealFinderStatus()
    {
        return Ok(new
        {
            isRunning = _dealFinderService.IsRunning,
            lastQuickCheckAt = _dealFinderService.LastQuickCheckAt
        });
    }

    /// <summary>
    /// Quick check for newly published Reverb listings, called when the deals page opens.
    /// Does nothing if a quick check ran within DealFinder:Incremental:OnOpenMaxAgeMinutes,
    /// so reopening the page doesn't hit Reverb again.
    /// </summary>
    [HttpPost("deal-finder/quick-check")]
    public async Task<IActionResult> QuickCheckDealFinder(CancellationToken ct = default)
    {
        var maxAge = TimeSpan.FromMinutes(_configuration.GetValue<int>("DealFinder:Incremental:OnOpenMaxAgeMinutes", 5));
        var last = _dealFinderService.LastQuickCheckAt;
        if (!_configuration.GetValue("ReverbApi:BackgroundChecks", true))
            return Ok(new { ran = false, lastQuickCheckAt = last });

        if (last is not null && DateTime.UtcNow - last.Value < maxAge)
            return Ok(new { ran = false, lastQuickCheckAt = last });

        var result = await _dealFinderService.RunIncrementalAsync(ct, waitForQuickCheck: true);

        return Ok(new
        {
            ran = result.Success,
            message = result.Message,
            newListings = result.NewListings,
            dealsFound = result.DealsFound,
            lastQuickCheckAt = _dealFinderService.LastQuickCheckAt
        });
    }

    /// <summary>
    /// Clean up old dismissed/purchased potential buys
    /// </summary>
    [HttpPost("potential-buys/cleanup")]
    public async Task<IActionResult> CleanupPotentialBuys(
        [FromQuery] int? olderThanDays,
        [FromQuery] bool deleteDismissed = false,
        [FromQuery] bool deletePurchased = false,
        [FromQuery] bool deleteAll = false,
        CancellationToken ct = default)
    {
        try
        {
            long deletedCount = 0;

            if (deleteAll)
            {
                deletedCount = await _mongoDbService.DeleteAllPotentialBuysAsync(ct);
                _logger.LogInformation("Deleted all {Count} potential buys", deletedCount);
                return Ok(new { success = true, message = $"Deleted all {deletedCount} potential buys", deleted = deletedCount });
            }

            if (deleteDismissed)
            {
                var count = await _mongoDbService.DeleteAllDismissedPotentialBuysAsync(ct);
                deletedCount += count;
                _logger.LogInformation("Deleted {Count} dismissed potential buys", count);
            }

            if (deletePurchased)
            {
                var count = await _mongoDbService.DeleteAllPurchasedPotentialBuysAsync(ct);
                deletedCount += count;
                _logger.LogInformation("Deleted {Count} purchased potential buys", count);
            }

            if (olderThanDays.HasValue && olderThanDays > 0)
            {
                var count = await _mongoDbService.DeleteOldResolvedPotentialBuysAsync(olderThanDays.Value, ct);
                deletedCount += count;
                _logger.LogInformation("Deleted {Count} potential buys older than {Days} days", count, olderThanDays);
            }

            return Ok(new { success = true, message = $"Cleanup complete", deleted = deletedCount });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to cleanup potential buys");
            return StatusCode(500, new { error = "Failed to cleanup", details = ex.Message });
        }
    }

    // Sweetwater Deal Finder endpoints

    [HttpGet("sweetwater-potential-buys")]
    public async Task<IActionResult> GetSweetwaterPotentialBuys(
        [FromQuery] string? status,
        [FromQuery] string? sort,
        [FromQuery] int page = 1,
        [FromQuery] int perPage = 20,
        [FromQuery] string? search = null,
        [FromQuery] decimal? minPrice = null,
        [FromQuery] decimal? maxPrice = null,
        [FromQuery] int? maxSellerListings = null,
        [FromQuery] bool atOrBelowMedian = false,
        CancellationToken ct = default)
    {
        try
        {
            var (potentialBuys, totalCount) = await _mongoDbService.GetSweetwaterPotentialBuysAsync(status, sort, page, perPage, search, minPrice, maxPrice, maxSellerListings, atOrBelowMedian, ct);
            return Ok(new
            {
                items = potentialBuys,
                total = totalCount,
                page,
                perPage,
                totalPages = (int)Math.Ceiling((double)totalCount / perPage)
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get Sweetwater potential buys");
            return StatusCode(500, new { error = "Failed to load Sweetwater deals", details = ex.Message });
        }
    }

    [HttpGet("sweetwater-potential-buys/stats")]
    public async Task<IActionResult> GetSweetwaterPotentialBuyStats(CancellationToken ct = default)
    {
        try
        {
            var stats = await _mongoDbService.GetSweetwaterPotentialBuyStatsAsync(ct);
            return Ok(stats);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get Sweetwater potential buy stats");
            return StatusCode(500, new { error = "Failed to load stats", details = ex.Message });
        }
    }

    [HttpPatch("sweetwater-potential-buys/{id}/dismiss")]
    public async Task<IActionResult> DismissSweetwaterPotentialBuy(string id, CancellationToken ct = default)
    {
        var success = await _mongoDbService.UpdateSweetwaterPotentialBuyDismissedAsync(id, true, ct);
        if (!success) return NotFound();
        return Ok(new { message = "Dismissed" });
    }

    [HttpPost("sweetwater-potential-buys/dismiss-bulk")]
    public async Task<IActionResult> DismissSweetwaterPotentialBuysBulk([FromBody] DismissBulkRequest request, CancellationToken ct = default)
    {
        if (request.Ids == null || request.Ids.Count == 0)
            return BadRequest(new { error = "No IDs provided" });

        var count = await _mongoDbService.DismissSweetwaterPotentialBuysByIdsAsync(request.Ids, ct);
        return Ok(new { message = $"Dismissed {count} deals", dismissed = count });
    }

    [HttpPost("sweetwater-potential-buys/dismiss-all")]
    public async Task<IActionResult> DismissAllSweetwaterPotentialBuys([FromQuery] string? status = null, CancellationToken ct = default)
    {
        var noPriceGuide = string.Equals(status, "no-price-guide", StringComparison.OrdinalIgnoreCase);
        var count = await _mongoDbService.DismissAllActiveSweetwaterDealsAsync(noPriceGuide, ct);
        return Ok(new { message = $"Dismissed {count} deals", dismissed = count });
    }

    [HttpPatch("sweetwater-potential-buys/{id}/purchased")]
    public async Task<IActionResult> MarkSweetwaterPotentialBuyPurchased(string id, CancellationToken ct = default)
    {
        var success = await _mongoDbService.UpdateSweetwaterPotentialBuyPurchasedAsync(id, true, ct);
        if (!success) return NotFound();
        return Ok(new { message = "Marked as purchased" });
    }

    [HttpPost("run-sweetwater-deal-finder")]
    public async Task<IActionResult> RunSweetwaterDealFinder(CancellationToken ct = default)
    {
        _logger.LogInformation("Sweetwater deal finder requested");

        if (_sweetwaterDealFinderService.IsRunning)
        {
            return Conflict(new
            {
                success = false,
                message = "Sweetwater deal finder is already running"
            });
        }

        try
        {
            var result = await _sweetwaterDealFinderService.RunAsync(ct);

            if (result.Success)
            {
                return Ok(new
                {
                    success = true,
                    message = result.Message,
                    listingsChecked = result.ListingsChecked,
                    dealsFound = result.DealsFound,
                    withPriceData = result.WithPriceData,
                    lookupErrors = result.LookupErrors,
                    duration = result.Duration.ToString()
                });
            }
            else
            {
                return StatusCode(500, new
                {
                    success = false,
                    message = result.Message,
                    error = result.Error
                });
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to run Sweetwater deal finder");
            return StatusCode(500, new
            {
                success = false,
                message = "Failed to run Sweetwater deal finder",
                error = ex.Message
            });
        }
    }

    [HttpGet("sweetwater-deal-finder/status")]
    public IActionResult GetSweetwaterDealFinderStatus()
    {
        return Ok(new { isRunning = _sweetwaterDealFinderService.IsRunning });
    }

    [HttpPost("sweetwater-potential-buys/cleanup")]
    public async Task<IActionResult> CleanupSweetwaterPotentialBuys(
        [FromQuery] bool deleteAll = false,
        CancellationToken ct = default)
    {
        try
        {
            if (deleteAll)
            {
                var deletedCount = await _mongoDbService.DeleteAllSweetwaterPotentialBuysAsync(ct);
                return Ok(new { success = true, message = $"Deleted all {deletedCount} Sweetwater potential buys", deleted = deletedCount });
            }

            return Ok(new { success = true, message = "No action taken", deleted = 0 });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to cleanup Sweetwater potential buys");
            return StatusCode(500, new { error = "Failed to cleanup", details = ex.Message });
        }
    }

    // User Management endpoints

    /// <summary>
    /// Get all users with optional search and filters for admin management
    /// </summary>
    [HttpGet("users")]
    public async Task<IActionResult> GetAllUsersForAdmin(
        [FromQuery] string? search = null,
        [FromQuery] bool? isAdmin = null,
        [FromQuery] bool? isGuest = null,
        [FromQuery] bool? emailVerified = null,
        [FromQuery] int page = 1,
        [FromQuery] int perPage = 20)
    {
        try
        {
            var (users, totalCount) = await _mongoDbService.GetUsersAsync(search, isAdmin, isGuest, emailVerified, page, perPage);

            var result = users.Select(u => new AdminUserDto
            {
                Id = u.Id!,
                Email = u.Email,
                FullName = u.FullName,
                CreatedAt = u.CreatedAt,
                IsGuest = u.IsGuest,
                GuestSessionId = u.GuestSessionId,
                ShippingAddress = u.ShippingAddress != null ? new AdminUserShippingAddressDto
                {
                    FullName = u.ShippingAddress.FullName,
                    Line1 = u.ShippingAddress.Line1,
                    Line2 = u.ShippingAddress.Line2,
                    City = u.ShippingAddress.City,
                    State = u.ShippingAddress.State,
                    PostalCode = u.ShippingAddress.PostalCode,
                    Country = u.ShippingAddress.Country
                } : null,
                IsAdmin = u.IsAdmin,
                IsSeller = u.IsSeller,
                EmailVerified = u.EmailVerified
            }).ToList();

            return Ok(new PaginatedUsersResponse
            {
                Items = result,
                Total = (int)totalCount,
                Page = page,
                PerPage = perPage,
                TotalPages = (int)Math.Ceiling((double)totalCount / perPage)
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get users");
            return StatusCode(500, new { error = "Failed to load users", details = ex.Message });
        }
    }

    /// <summary>
    /// Get a single user by ID (admin only)
    /// </summary>
    [HttpGet("users/{id}")]
    public async Task<IActionResult> GetUserById(string id)
    {
        var user = await _mongoDbService.GetUserByIdAsync(id);
        if (user == null)
        {
            return NotFound(new { error = "User not found" });
        }

        return Ok(new
        {
            id = user.Id,
            email = user.Email,
            fullName = user.FullName,
            isAdmin = user.IsAdmin,
            isSeller = user.IsSeller,
            isGuest = user.IsGuest,
            emailVerified = user.EmailVerified,
            createdAt = user.CreatedAt,
            guestSessionId = user.GuestSessionId,
            shippingAddress = user.ShippingAddress != null ? new
            {
                fullName = user.ShippingAddress.FullName,
                line1 = user.ShippingAddress.Line1,
                line2 = user.ShippingAddress.Line2,
                city = user.ShippingAddress.City,
                state = user.ShippingAddress.State,
                postalCode = user.ShippingAddress.PostalCode,
                country = user.ShippingAddress.Country
            } : null
        });
    }

    /// <summary>
    /// Issue a short-lived token that authenticates as the given user, so an admin can
    /// see the site exactly as that customer sees it. Admin only.
    /// </summary>
    [HttpPost("users/{id}/impersonate")]
    public async Task<IActionResult> ImpersonateUser(string id)
    {
        var adminId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(adminId))
        {
            return Unauthorized(new { error = "Invalid token" });
        }

        var user = await _mongoDbService.GetUserByIdAsync(id);
        if (user == null)
        {
            return NotFound(new { error = "User not found" });
        }

        if (user.Id == adminId)
        {
            return BadRequest(new { error = "You are already signed in as this user" });
        }

        var admin = await _mongoDbService.GetUserByIdAsync(adminId);
        var lifetime = TimeSpan.FromHours(1);
        var token = _authService.GenerateJwtToken(user, lifetime, adminId);

        _logger.LogWarning("IMPERSONATION: admin {AdminId} ({AdminEmail}) is now acting as user {UserId} ({UserEmail})",
            adminId, admin?.Email, user.Id, user.Email);

        // Audit trail on the customer's own activity feed, visible on their admin detail page
        await _mongoDbService.LogActivityAsync(
            user.Id!,
            "admin_impersonation",
            $"Admin ({admin?.Email ?? adminId}) signed in as this user");

        return Ok(new
        {
            token,
            expiresAt = DateTime.UtcNow.Add(lifetime),
            user = new
            {
                id = user.Id,
                email = user.Email,
                fullName = user.FullName,
                isGuest = user.IsGuest,
                isAdmin = user.IsAdmin,
                emailVerified = user.EmailVerified,
                createdAt = user.CreatedAt
            }
        });
    }

    /// <summary>
    /// Get orders for a specific user (admin only)
    /// </summary>
    [HttpGet("users/{id}/orders")]
    public async Task<IActionResult> GetUserOrders(string id)
    {
        var userTask = _mongoDbService.GetUserByIdAsync(id);
        var ordersTask = _mongoDbService.GetOrdersByUserIdAsync(id);
        await Task.WhenAll(userTask, ordersTask);
        if (userTask.Result == null)
        {
            return NotFound(new { error = "User not found" });
        }

        var orders = ordersTask.Result;

        return Ok(orders.Select(o => new
        {
            id = o.Id,
            paymentMethod = o.PaymentMethod,
            items = o.Items.Select(i => new
            {
                listingId = i.ListingId,
                listingTitle = i.ListingTitle,
                price = i.Price,
                currency = i.Currency,
                quantity = i.Quantity
            }),
            shippingAddress = new
            {
                fullName = o.ShippingAddress.FullName,
                line1 = o.ShippingAddress.Line1,
                line2 = o.ShippingAddress.Line2,
                city = o.ShippingAddress.City,
                state = o.ShippingAddress.State,
                postalCode = o.ShippingAddress.PostalCode,
                country = o.ShippingAddress.Country
            },
            totalAmount = o.TotalAmount,
            currency = o.Currency,
            status = o.Status,
            createdAt = o.CreatedAt,
            trackingCarrier = o.TrackingCarrier,
            trackingNumber = o.TrackingNumber
        }));
    }

    /// <summary>
    /// Global activity feed across all users (admin only).
    /// Supports filtering by type and user, sorting, and pagination.
    /// </summary>
    [HttpGet("activity")]
    public async Task<IActionResult> GetActivityFeed(
        [FromQuery] string? type = null,
        [FromQuery] string? userId = null,
        [FromQuery] string sort = "newest",
        [FromQuery] int page = 1,
        [FromQuery] int perPage = 50,
        [FromQuery] bool includeAdmin = false)
    {
        if (perPage > 200) perPage = 200;
        var descending = !string.Equals(sort, "oldest", StringComparison.OrdinalIgnoreCase);

        var (items, total) = await _mongoDbService.GetActivityFeedAsync(type, userId, descending, page, perPage, includeAdmin);

        var users = await _mongoDbService.GetUsersByIdsAsync(items.Select(a => a.UserId));
        var userMap = users.ToDictionary(u => u.Id!, u => u);

        var result = items.Select(a =>
        {
            userMap.TryGetValue(a.UserId, out var u);
            return new
            {
                id = a.Id,
                userId = a.UserId,
                userName = u?.FullName ?? "Unknown user",
                userEmail = u?.Email,
                type = a.Type,
                description = a.Description,
                listingId = a.ListingId,
                createdAt = a.CreatedAt
            };
        });

        return Ok(new
        {
            items = result,
            total,
            page,
            perPage
        });
    }

    /// <summary>
    /// Get recent activity log for a specific user (admin only)
    /// </summary>
    [HttpGet("users/{id}/activity")]
    public async Task<IActionResult> GetUserActivity(string id)
    {
        var userTask = _mongoDbService.GetUserByIdAsync(id);
        var activityTask = _mongoDbService.GetUserActivityAsync(id, 100);
        await Task.WhenAll(userTask, activityTask);
        if (userTask.Result == null)
        {
            return NotFound(new { error = "User not found" });
        }

        var activity = activityTask.Result;

        return Ok(activity.Select(a => new
        {
            id = a.Id,
            type = a.Type,
            description = a.Description,
            listingId = a.ListingId,
            createdAt = a.CreatedAt
        }));
    }

    /// <summary>
    /// Get store credit for a specific user (admin only)
    /// </summary>
    [HttpGet("users/{id}/store-credit")]
    public async Task<IActionResult> GetUserStoreCredit(string id)
    {
        var sc = await _mongoDbService.GetStoreCreditByUserAsync(id);
        return Ok(new
        {
            balance = sc?.Balance ?? 0m,
            history = sc?.History
                .OrderByDescending(h => h.CreatedAt)
                .Select(h => new { h.Type, h.Amount, h.Reason, h.CreatedAt })
                ?? []
        });
    }

    /// <summary>
    /// Admin adjustment: set a user's store credit balance (creates history entry)
    /// </summary>
    [HttpPost("users/{id}/store-credit")]
    public async Task<IActionResult> AdjustUserStoreCredit(string id, [FromBody] AdminStoreCreditRequest request)
    {
        if (request.NewBalance < 0)
            return BadRequest(new { error = "Balance cannot be negative" });

        var sc = await _mongoDbService.GetStoreCreditByUserAsync(id);
        var currentBalance = sc?.Balance ?? 0m;
        var diff = Math.Round(request.NewBalance - currentBalance, 2);

        if (diff == 0)
            return Ok(new { balance = currentBalance });

        if (diff > 0)
            await _mongoDbService.CreateOrCreditUserAsync(id, diff, $"Admin balance adjustment");
        else
            await _mongoDbService.DebitUserStoreCreditAsync(id, Math.Abs(diff), $"Admin balance adjustment");

        var updated = await _mongoDbService.GetStoreCreditByUserAsync(id);
        return Ok(new
        {
            balance = updated?.Balance ?? request.NewBalance,
            history = updated?.History
                .OrderByDescending(h => h.CreatedAt)
                .Select(h => new { h.Type, h.Amount, h.Reason, h.CreatedAt })
                ?? []
        });
    }

    /// <summary>
    /// Ask a customer for a review: an in-app message plus an email, so it reaches them
    /// whichever they actually check.
    /// </summary>
    [HttpPost("users/{id}/request-review")]
    public async Task<IActionResult> RequestReview(string id, [FromBody] RequestReviewRequest? request = null)
    {
        var user = await _mongoDbService.GetUserByIdAsync(id);
        if (user == null)
        {
            return NotFound(new { error = "User not found" });
        }

        // A guest has no account to sign into and no inbox to receive this.
        if (user.IsGuest)
        {
            return Conflict(new
            {
                error = "guest_account",
                message = "This is a guest checkout with no account, so there's nowhere to send a review request."
            });
        }

        var adminId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (adminId == null) return Unauthorized(new { error = "Invalid token" });
        if (adminId == id)
        {
            return BadRequest(new { error = "You can't request a review from yourself." });
        }

        var note = (request?.Note ?? string.Empty).Trim();
        var customerName = string.IsNullOrWhiteSpace(user.FullName) ? "there" : user.FullName.Split(' ')[0];

        var messageText = string.IsNullOrEmpty(note)
            ? $"Hi {customerName} — thanks again for your order! If you have a minute, I'd really appreciate a quick review: {_frontendUrl}/review. It's a star rating and a comment, takes under a minute, and it genuinely helps a one-person shop. Thanks! — Luke"
            : $"Hi {customerName} — {note} If you have a minute, I'd really appreciate a quick review: {_frontendUrl}/review — Luke";

        // Reuse the existing thread with this customer when there is one, so the request
        // lands in the conversation they already know rather than starting a stray one.
        var conversation = await _mongoDbService.GetConversationByParticipantsAsync(adminId, id, null);
        if (conversation == null)
        {
            conversation = await _mongoDbService.CreateConversationAsync(new Conversation
            {
                ParticipantIds = new List<string> { adminId, id }
            });
        }

        await _mongoDbService.CreateMessageAsync(new Message
        {
            ConversationId = conversation.Id!,
            SenderId = adminId,
            RecipientId = id,
            MessageText = messageText
        });

        var preview = messageText.Length > 50 ? messageText.Substring(0, 47) + "..." : messageText;
        await _mongoDbService.UpdateConversationLastMessageAsync(conversation.Id!, preview);

        // The message is the part that must not fail; email is best-effort, exactly as the
        // rest of the app treats it.
        var emailed = false;
        if (!string.IsNullOrEmpty(user.Email))
        {
            try
            {
                await _emailService.SendReviewRequestAsync(user.Email, customerName, note);
                emailed = true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Review request email failed for user {UserId}", id);
            }
        }

        return Ok(new
        {
            success = true,
            conversation_id = conversation.Id,
            messaged = true,
            emailed,
            message = emailed
                ? "Review request sent by message and email."
                : "Review request sent by message. No email went out — check the customer has an email address and that SMTP is configured."
        });
    }

    /// <summary>
    /// Create an account on someone's behalf (admin only). The admin chooses the password
    /// and passes it on; the address is trusted, so no verification email is sent.
    /// </summary>
    [HttpPost("users")]
    public async Task<IActionResult> CreateUser([FromBody] CreateUserRequest request)
    {
        var fullName = request.FullName?.Trim() ?? string.Empty;
        var email = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        var password = request.Password ?? string.Empty;
        var accountType = string.IsNullOrWhiteSpace(request.AccountType)
            ? "customer"
            : request.AccountType.Trim().ToLowerInvariant();

        if (fullName.Length == 0 || email.Length == 0)
        {
            return BadRequest(new { error = "Name and email are required" });
        }

        if (fullName.Length > 40)
        {
            return BadRequest(new { error = "Full name must be 40 characters or less" });
        }

        if (!System.Net.Mail.MailAddress.TryCreate(email, out var parsed) || parsed.Address != email)
        {
            return BadRequest(new { error = "Enter a valid email address" });
        }

        if (password.Length < 8)
        {
            return BadRequest(new { error = "Password must be at least 8 characters" });
        }

        // Admin rights are deliberately not grantable here; that stays an explicit edit.
        if (accountType != "customer" && accountType != "seller")
        {
            return BadRequest(new { error = "Account type must be customer or seller" });
        }

        if (await _mongoDbService.GetUserByEmailAsync(email) != null)
        {
            return BadRequest(new { error = "Email is already in use by another user" });
        }

        var user = new Models.User
        {
            Email = email,
            PasswordHash = _authService.HashPassword(password),
            FullName = fullName,
            IsGuest = false,
            EmailVerified = true,
            IsSeller = accountType == "seller"
        };

        await _mongoDbService.CreateUserAsync(user);

        // Same as self-registration: earlier guest orders under this email follow the account.
        await _mongoDbService.LinkGuestOrdersByEmailToUserAsync(email, user.Id!);
        await _mongoDbService.LogActivityAsync(user.Id!, "registered", "Account created by the shop");

        _logger.LogInformation("Admin created user {UserId} as {AccountType}", user.Id, accountType);

        return Ok(new AdminUserDto
        {
            Id = user.Id!,
            Email = user.Email,
            FullName = user.FullName,
            CreatedAt = user.CreatedAt,
            IsGuest = user.IsGuest,
            IsAdmin = user.IsAdmin,
            IsSeller = user.IsSeller,
            EmailVerified = user.EmailVerified
        });
    }

    public class CreateUserRequest
    {
        public string? Email { get; set; }
        public string? FullName { get; set; }
        public string? Password { get; set; }
        /// <summary>"customer" (default) or "seller".</summary>
        public string? AccountType { get; set; }
    }

    /// <summary>
    /// Update a user's details (admin only)
    /// </summary>
    [HttpPut("users/{id}")]
    public async Task<IActionResult> UpdateUser(string id, [FromBody] UpdateUserRequest request)
    {
        var user = await _mongoDbService.GetUserByIdAsync(id);
        if (user == null)
        {
            return NotFound(new { error = "User not found" });
        }

        // Get current admin's ID from JWT claims
        var currentUserId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

        // Prevent admin from removing their own admin status
        if (id == currentUserId && request.IsAdmin == false && user.IsAdmin)
        {
            return BadRequest(new { error = "Cannot remove your own admin status" });
        }

        // Check for email uniqueness if email is being changed
        if (!string.IsNullOrEmpty(request.Email) && request.Email.ToLowerInvariant() != user.Email?.ToLowerInvariant())
        {
            var existingUser = await _mongoDbService.GetUserByEmailAsync(request.Email);
            if (existingUser != null)
            {
                return BadRequest(new { error = "Email is already in use by another user" });
            }
            user.Email = request.Email.ToLowerInvariant();
        }

        // Update fields if provided
        if (!string.IsNullOrEmpty(request.FullName))
        {
            user.FullName = request.FullName;
        }

        if (request.IsAdmin.HasValue)
        {
            user.IsAdmin = request.IsAdmin.Value;
        }

        if (request.IsSeller.HasValue)
        {
            user.IsSeller = request.IsSeller.Value;
            if (!user.IsSeller)
            {
                // Revoking seller access also forgets their Reverb token.
                user.ReverbApiTokenEncrypted = null;
            }
        }

        if (request.EmailVerified.HasValue)
        {
            user.EmailVerified = request.EmailVerified.Value;
        }

        if (request.IsGuest.HasValue)
        {
            user.IsGuest = request.IsGuest.Value;
        }

        if (request.ShippingAddress != null)
        {
            user.ShippingAddress = new Models.UserShippingAddress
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
        else if (request.ClearShippingAddress == true)
        {
            user.ShippingAddress = null;
        }

        var success = await _mongoDbService.UpdateUserAsync(id, user);
        if (!success)
        {
            return StatusCode(500, new { error = "Failed to update user" });
        }

        _logger.LogInformation("Admin updated user: {UserId}", id);

        return Ok(new AdminUserDto
        {
            Id = user.Id!,
            Email = user.Email,
            FullName = user.FullName,
            CreatedAt = user.CreatedAt,
            IsGuest = user.IsGuest,
            GuestSessionId = user.GuestSessionId,
            ShippingAddress = user.ShippingAddress != null ? new AdminUserShippingAddressDto
            {
                FullName = user.ShippingAddress.FullName,
                Line1 = user.ShippingAddress.Line1,
                Line2 = user.ShippingAddress.Line2,
                City = user.ShippingAddress.City,
                State = user.ShippingAddress.State,
                PostalCode = user.ShippingAddress.PostalCode,
                Country = user.ShippingAddress.Country
            } : null,
            IsAdmin = user.IsAdmin,
            IsSeller = user.IsSeller,
            EmailVerified = user.EmailVerified
        });
    }

    /// <summary>
    /// Delete a user and all associated data (admin only)
    /// </summary>
    [HttpDelete("users/{id}")]
    public async Task<IActionResult> DeleteUser(string id)
    {
        var user = await _mongoDbService.GetUserByIdAsync(id);
        if (user == null)
        {
            return NotFound(new { error = "User not found" });
        }

        // Get current admin's ID from JWT claims
        var currentUserId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

        // Prevent admin from deleting themselves
        if (id == currentUserId)
        {
            return BadRequest(new { error = "Cannot delete your own account" });
        }

        // Delete all related data first
        await _mongoDbService.DeleteUserRelatedDataAsync(id);

        // Delete the user
        var success = await _mongoDbService.DeleteUserAsync(id);
        if (!success)
        {
            return StatusCode(500, new { error = "Failed to delete user" });
        }

        _logger.LogInformation("Admin deleted user: {UserId} ({Email})", id, user.Email ?? user.GuestSessionId);

        return Ok(new { success = true, message = "User deleted successfully" });
    }

    // User Management DTOs
    public class AdminUserDto
    {
        public string Id { get; set; } = string.Empty;
        public string? Email { get; set; }
        public string FullName { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public bool IsGuest { get; set; }
        public string? GuestSessionId { get; set; }
        public AdminUserShippingAddressDto? ShippingAddress { get; set; }
        public bool IsAdmin { get; set; }
        public bool IsSeller { get; set; }
        public bool EmailVerified { get; set; }
    }

    public class AdminUserShippingAddressDto
    {
        public string FullName { get; set; } = string.Empty;
        public string Line1 { get; set; } = string.Empty;
        public string? Line2 { get; set; }
        public string City { get; set; } = string.Empty;
        public string State { get; set; } = string.Empty;
        public string PostalCode { get; set; } = string.Empty;
        public string Country { get; set; } = string.Empty;
    }

    public class PaginatedUsersResponse
    {
        public List<AdminUserDto> Items { get; set; } = new();
        public int Total { get; set; }
        public int Page { get; set; }
        public int PerPage { get; set; }
        public int TotalPages { get; set; }
    }

    public class AdminStoreCreditRequest
    {
        public decimal NewBalance { get; set; }
    }

    public class RequestReviewRequest
    {
        /// <summary>Optional line from Luke, shown in both the message and the email.</summary>
        public string? Note { get; set; }
    }

    public class UpdateUserRequest
    {
        public string? Email { get; set; }
        public string? FullName { get; set; }
        public bool? IsAdmin { get; set; }
        public bool? IsSeller { get; set; }
        public bool? EmailVerified { get; set; }
        public bool? IsGuest { get; set; }
        public AdminUserShippingAddressDto? ShippingAddress { get; set; }
        public bool? ClearShippingAddress { get; set; }
    }

    // === Transactions ===

    [HttpGet("transactions")]
    public async Task<IActionResult> GetTransactions([FromQuery] int? year, [FromQuery] int? month)
    {
        try
        {
            // Catch up any website sale whose Stripe payout was not filled when it sold.
            // Never throws; a failure just leaves the revenue blank for the next load.
            await _stripePayout.FillMissingRevenueAsync();

            var transactions = await _mongoDbService.GetTransactionsAsync(year, month);
            var receiptCounts = await _mongoDbService.GetReceiptCountsAsync();
            return Ok(transactions.Select(t => new
            {
                id = t.Id,
                date = t.Date,
                guitarName = t.GuitarName,
                listingId = t.ListingId,
                purchasePrice = t.PurchasePrice,
                transactionType = t.TransactionType,
                soldVia = t.SoldVia,
                tradeFor = t.TradeFor,
                revenue = t.Revenue,
                shippingCost = t.ShippingCost,
                profit = t.Profit,
                trackingCarrier = t.TrackingCarrier,
                trackingNumber = t.TrackingNumber,
                purchaseDate = t.PurchaseDate,
                purchaseSource = t.PurchaseSource,
                purchaseReference = t.PurchaseReference,
                costNotes = t.CostNotes,
                salePrice = t.SalePrice,
                saleFees = t.SaleFees,
                salesTaxCollected = t.SalesTaxCollected,
                buyerState = t.BuyerState,
                receiptCount = receiptCounts.GetValueOrDefault(t.Id!),
                needsReview = t.NeedsReview,
                createdAt = t.CreatedAt,
                updatedAt = t.UpdatedAt
            }));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to fetch transactions");
            return StatusCode(500, new { error = "Failed to fetch transactions" });
        }
    }

    [HttpGet("transactions/by-listing/{listingId}")]
    public async Task<IActionResult> GetTransactionByListing(string listingId)
    {
        try
        {
            var listing = await _mongoDbService.GetMyListingByIdAsync(listingId);
            var txn = await _mongoDbService.GetTransactionByListingIdAsync(listingId, listing?.ListingTitle);
            if (txn == null) return NotFound(new { error = "No transaction found for this listing" });

            return Ok(new
            {
                id = txn.Id,
                listingId = txn.ListingId,
                guitarName = txn.GuitarName,
                transactionType = txn.TransactionType,
                needsReview = txn.NeedsReview
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to fetch transaction for listing {ListingId}", listingId);
            return StatusCode(500, new { error = "Failed to fetch transaction" });
        }
    }

    [HttpPost("transactions")]
    public async Task<IActionResult> CreateTransaction([FromBody] CreateTransactionRequest request)
    {
        try
        {
            var transaction = new Transaction
            {
                Date = request.Date.ToUniversalTime(),
                GuitarName = request.GuitarName,
                PurchasePrice = request.PurchasePrice,
                TransactionType = request.TransactionType,
                SoldVia = request.SoldVia,
                TradeFor = request.TradeFor,
                Revenue = request.Revenue,
                ShippingCost = request.ShippingCost,
                Profit = request.Profit,
                TrackingCarrier = request.TrackingCarrier,
                TrackingNumber = request.TrackingNumber,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            request.ApplyRecordsTo(transaction);
            await _mongoDbService.CreateTransactionAsync(transaction);
            return Ok(new { id = transaction.Id, message = "Transaction created" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create transaction");
            return StatusCode(500, new { error = "Failed to create transaction" });
        }
    }

    [HttpPut("transactions/{id}")]
    public async Task<IActionResult> UpdateTransaction(string id, [FromBody] CreateTransactionRequest request)
    {
        try
        {
            var existing = await _mongoDbService.GetTransactionByIdAsync(id);
            if (existing == null) return NotFound(new { error = "Transaction not found" });

            existing.Date = request.Date.ToUniversalTime();
            existing.GuitarName = request.GuitarName;
            existing.PurchasePrice = request.PurchasePrice;
            existing.TransactionType = request.TransactionType;
            existing.SoldVia = request.SoldVia;
            existing.TradeFor = request.TradeFor;
            existing.Revenue = request.Revenue;
            existing.ShippingCost = request.ShippingCost;
            existing.Profit = request.Profit;
            existing.TrackingCarrier = request.TrackingCarrier;
            existing.TrackingNumber = request.TrackingNumber;
            request.ApplyRecordsTo(existing);
            // Saving resolves the "action needed" flag set by an auto order update.
            existing.NeedsReview = false;

            await _mongoDbService.UpdateTransactionAsync(id, existing);
            return Ok(new { message = "Transaction updated" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to update transaction");
            return StatusCode(500, new { error = "Failed to update transaction" });
        }
    }

    [HttpDelete("transactions/{id}")]
    public async Task<IActionResult> DeleteTransaction(string id)
    {
        try
        {
            var existing = await _mongoDbService.GetTransactionByIdAsync(id);
            if (existing == null) return NotFound(new { error = "Transaction not found" });

            await _mongoDbService.DeleteTransactionAsync(id);
            return Ok(new { message = "Transaction deleted" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete transaction");
            return StatusCode(500, new { error = "Failed to delete transaction" });
        }
    }

    [HttpPost("transactions/import")]
    public async Task<IActionResult> ImportTransactions([FromBody] List<CreateTransactionRequest> requests)
    {
        try
        {
            var transactions = requests.Select(r => new Transaction
            {
                Date = r.Date.ToUniversalTime(),
                GuitarName = r.GuitarName,
                PurchasePrice = r.PurchasePrice,
                TransactionType = r.TransactionType,
                SoldVia = r.SoldVia,
                TradeFor = r.TradeFor,
                Revenue = r.Revenue,
                ShippingCost = r.ShippingCost,
                Profit = r.Profit,
                TrackingCarrier = r.TrackingCarrier,
                TrackingNumber = r.TrackingNumber,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            }).ToList();

            await _mongoDbService.CreateTransactionsManyAsync(transactions);
            return Ok(new { message = $"Imported {transactions.Count} transactions" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to import transactions");
            return StatusCode(500, new { error = "Failed to import transactions" });
        }
    }

    // === Extra Expenses ===

    [HttpGet("extra-expenses")]
    public async Task<IActionResult> GetExtraExpenses()
    {
        try
        {
            var expenses = await _mongoDbService.GetExtraExpensesAsync();
            var receiptCounts = await _mongoDbService.GetReceiptCountsAsync();
            return Ok(expenses.Select(e => new
            {
                id = e.Id,
                date = e.Date,
                category = e.Category,
                description = e.Description,
                cost = e.Cost,
                receiptCount = receiptCounts.GetValueOrDefault(e.Id!),
                createdAt = e.CreatedAt
            }));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to fetch extra expenses");
            return StatusCode(500, new { error = "Failed to fetch extra expenses" });
        }
    }

    [HttpPost("extra-expenses")]
    public async Task<IActionResult> CreateExtraExpense([FromBody] CreateExtraExpenseRequest request)
    {
        try
        {
            var expense = new ExtraExpense
            {
                Date = request.Date.ToUniversalTime(),
                Category = request.Category,
                Description = request.CleanDescription,
                Cost = request.Cost,
                CreatedAt = DateTime.UtcNow
            };
            await _mongoDbService.CreateExtraExpenseAsync(expense);
            return Ok(new { id = expense.Id, message = "Expense created" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create extra expense");
            return StatusCode(500, new { error = "Failed to create extra expense" });
        }
    }

    [HttpPut("extra-expenses/{id}")]
    public async Task<IActionResult> UpdateExtraExpense(string id, [FromBody] CreateExtraExpenseRequest request)
    {
        try
        {
            var existing = await _mongoDbService.GetExtraExpenseByIdAsync(id);
            if (existing == null) return NotFound(new { error = "Expense not found" });

            existing.Date = request.Date.ToUniversalTime();
            existing.Category = request.Category;
            existing.Description = request.CleanDescription;
            existing.Cost = request.Cost;

            await _mongoDbService.UpdateExtraExpenseAsync(id, existing);
            return Ok(new { message = "Expense updated" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to update extra expense");
            return StatusCode(500, new { error = "Failed to update extra expense" });
        }
    }

    [HttpDelete("extra-expenses/{id}")]
    public async Task<IActionResult> DeleteExtraExpense(string id)
    {
        try
        {
            var existing = await _mongoDbService.GetExtraExpenseByIdAsync(id);
            if (existing == null) return NotFound(new { error = "Expense not found" });

            await _mongoDbService.DeleteExtraExpenseAsync(id);
            return Ok(new { message = "Expense deleted" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete extra expense");
            return StatusCode(500, new { error = "Failed to delete extra expense" });
        }
    }

    // === Monthly Snapshots ===

    [HttpGet("monthly-snapshots")]
    public async Task<IActionResult> GetMonthlySnapshots()
    {
        try
        {
            var snapshots = await _mongoDbService.GetMonthlySnapshotsAsync();
            return Ok(snapshots.Select(s => new
            {
                id = s.Id,
                year = s.Year,
                month = s.Month,
                cumulativeProfit = s.CumulativeProfit
            }));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to fetch monthly snapshots");
            return StatusCode(500, new { error = "Failed to fetch monthly snapshots" });
        }
    }

    [HttpPost("monthly-snapshots/import")]
    public async Task<IActionResult> ImportMonthlySnapshots([FromBody] List<MonthlySnapshotRequest> requests)
    {
        try
        {
            var snapshots = requests.Select(r => new MonthlySnapshot
            {
                Year = r.Year,
                Month = r.Month,
                CumulativeProfit = r.CumulativeProfit,
                CreatedAt = DateTime.UtcNow
            }).ToList();

            await _mongoDbService.ImportMonthlySnapshotsAsync(snapshots);
            return Ok(new { message = $"Imported {snapshots.Count} monthly snapshots" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to import monthly snapshots");
            return StatusCode(500, new { error = "Failed to import monthly snapshots" });
        }
    }

    // === Finance Summary ===

    [HttpGet("finance-summary")]
    public async Task<IActionResult> GetFinanceSummary()
    {
        try
        {
            // The summary already reads every transaction, so the monthly breakdown reuses
            // that list instead of fetching it a second time.
            var summaryTask = _mongoDbService.GetFinanceSummaryAsync();
            var snapshotsTask = _mongoDbService.GetMonthlySnapshotsAsync();
            await Task.WhenAll(summaryTask, snapshotsTask);
            var (totalRevenue, totalExpenses, totalProfit, platformStats, allExpenses, transactions) = summaryTask.Result;
            var snapshots = snapshotsTask.Result;

            // Monthly breakdown
            var monthlyData = transactions
                .Where(t => t.Profit.HasValue)
                .GroupBy(t => new { t.Date.Year, t.Date.Month })
                .Select(g => new
                {
                    year = g.Key.Year,
                    month = g.Key.Month,
                    profit = g.Sum(t => t.Profit!.Value),
                    revenue = g.Where(t => t.Revenue.HasValue).Sum(t => t.Revenue!.Value),
                    count = g.Count()
                })
                .OrderBy(m => m.year).ThenBy(m => m.month)
                .ToList();

            // Group expenses by year/month
            var expensesByMonth = allExpenses
                .GroupBy(e => new { e.Date.Year, e.Date.Month })
                .ToDictionary(g => (g.Key.Year, g.Key.Month), g => g.Sum(e => e.Cost));

            return Ok(new
            {
                totalRevenue,
                totalExpenses,
                totalProfit = totalProfit - totalExpenses,
                grossProfit = totalProfit,
                platformStats = platformStats.Select(p => new
                {
                    platform = p.Platform,
                    count = p.Count,
                    totalProfit = p.TotalProfit,
                    totalRevenue = p.TotalRevenue
                }),
                monthlyBreakdown = monthlyData.Select(m => new
                {
                    m.year,
                    m.month,
                    m.profit,
                    m.revenue,
                    m.count,
                    expenses = expensesByMonth.TryGetValue((m.year, m.month), out var exp) ? exp : 0m
                }),
                monthlySnapshots = snapshots.Select(s => new
                {
                    year = s.Year,
                    month = s.Month,
                    cumulativeProfit = s.CumulativeProfit
                })
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get finance summary");
            return StatusCode(500, new { error = "Failed to get finance summary" });
        }
    }
}

public class CreateTransactionRequest
{
    public DateTime Date { get; set; }
    public string GuitarName { get; set; } = string.Empty;
    public decimal? PurchasePrice { get; set; }
    public string TransactionType { get; set; } = string.Empty;
    public string? SoldVia { get; set; }
    public List<string>? TradeFor { get; set; }
    public decimal? Revenue { get; set; }
    public decimal? ShippingCost { get; set; }
    public decimal? Profit { get; set; }
    public string? TrackingCarrier { get; set; }
    public string? TrackingNumber { get; set; }
    public DateTime? PurchaseDate { get; set; }
    public string? PurchaseSource { get; set; }
    public string? PurchaseReference { get; set; }
    public string? CostNotes { get; set; }
    public decimal? SalePrice { get; set; }
    public decimal? SaleFees { get; set; }
    public decimal? SalesTaxCollected { get; set; }
    public string? BuyerState { get; set; }

    /// <summary>Copies the record-keeping fields, which never affect Revenue or Profit.</summary>
    public void ApplyRecordsTo(Transaction transaction)
    {
        // A calendar day, so it is stored as that day whatever zone the server runs in.
        transaction.PurchaseDate = PurchaseDate is { } day ? DateTime.SpecifyKind(day.Date, DateTimeKind.Utc) : null;
        transaction.PurchaseSource = Clean(PurchaseSource);
        transaction.PurchaseReference = Clean(PurchaseReference);
        transaction.CostNotes = Clean(CostNotes);
        transaction.SalePrice = SalePrice;
        transaction.SaleFees = SaleFees;
        transaction.SalesTaxCollected = SalesTaxCollected;
        transaction.BuyerState = Clean(BuyerState)?.ToUpperInvariant();
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public class CreateExtraExpenseRequest
{
    public DateTime Date { get; set; }
    public string Category { get; set; } = string.Empty;
    [System.ComponentModel.DataAnnotations.MaxLength(500)]
    public string? Description { get; set; }
    public decimal Cost { get; set; }

    /// <summary>The description trimmed, or null when it is blank.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? CleanDescription => string.IsNullOrWhiteSpace(Description) ? null : Description.Trim();
}

public class MonthlySnapshotRequest
{
    public int Year { get; set; }
    public int Month { get; set; }
    public decimal CumulativeProfit { get; set; }
}
