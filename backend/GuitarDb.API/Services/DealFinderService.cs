using GuitarDb.API.Models;
using GuitarDb.API.Models.Reverb;

namespace GuitarDb.API.Services;

public class DealFinderService
{
    private readonly ReverbDealFinderClient _apiClient;
    private readonly SoldPriceService _soldPriceService;
    private readonly SellerCache _sellerCache;
    private readonly MongoDbService _mongoDbService;
    private readonly IConfiguration _configuration;
    private readonly ILogger<DealFinderService> _logger;
    private static bool _isRunning = false;
    private static readonly object _lock = new();

    // Only one run of either kind touches Reverb and the potential_buys collection at a
    // time. A full sweep waits for a quick check (seconds) to finish; a quick check skips
    // its turn while a full sweep is running, since the sweep covers it.
    private static readonly SemaphoreSlim _runGate = new(1, 1);
    private static DateTime? _lastQuickCheckAt;

    public DealFinderService(
        ReverbDealFinderClient apiClient,
        SoldPriceService soldPriceService,
        SellerCache sellerCache,
        MongoDbService mongoDbService,
        IConfiguration configuration,
        ILogger<DealFinderService> logger)
    {
        _apiClient = apiClient;
        _soldPriceService = soldPriceService;
        _sellerCache = sellerCache;
        _mongoDbService = mongoDbService;
        _configuration = configuration;
        _logger = logger;
    }

    public bool IsRunning => _isRunning;

    public DateTime? LastQuickCheckAt => _lastQuickCheckAt;

    public async Task<DealFinderResult> RunAsync(CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            if (_isRunning)
            {
                return new DealFinderResult
                {
                    Success = false,
                    Message = "Deal finder is already running"
                };
            }
            _isRunning = true;
        }

        try
        {
            await _runGate.WaitAsync(cancellationToken);
        }
        catch
        {
            lock (_lock) { _isRunning = false; }
            throw;
        }

        var startTime = DateTime.UtcNow;
        var result = new DealFinderResult();

        try
        {
            _logger.LogInformation("===== Starting Deal Finder =====");

            // Get cleanup configuration
            var removeStaleListings = _configuration.GetValue<bool>("DealFinder:Cleanup:RemoveStaleListings", true);
            var keepResolvedDays = _configuration.GetValue<int>("DealFinder:Cleanup:KeepResolvedDays", 30);

            var filterSets = GetFilterSets();

            var dealThresholdPercent = _configuration.GetValue<decimal>("DealFinder:DealThresholdPercent", 110);
            var noOfferThresholdPercent = NoOfferThresholdPercent;
            int totalWithPriceGuide = 0, totalWithoutPriceGuide = 0, totalDealsFound = 0, totalErrors = 0, totalLookupErrors = 0;

            // Process each filter set
            foreach (var filterSet in filterSets)
            {
                _logger.LogInformation("----- Processing: {Name} -----", filterSet.Name);

                var listings = await _apiClient.FetchPublicListingsAsync(
                    filterSet.Makes,
                    filterSet.PriceMax,
                    filterSet.PerPage,
                    filterSet.MaxListings,
                    filterSet.Category,
                    filterSet.ProductType,
                    filterSet.ShipFromCountryCode,
                    cancellationToken);

                result.ListingsChecked += listings.Count;
                _logger.LogInformation("Fetched {Count} listings for {Name}", listings.Count, filterSet.Name);

                int withPriceGuide = 0, withoutPriceGuide = 0, dealsFound = 0, errors = 0, lookupErrors = 0, partsSkipped = 0, noOfferSkipped = 0;

                foreach (var listing in listings)
                {
                    // A neck or a set of pickups isn't a guitar; never priced, never stored
                    if (PartsListingDetector.IsPartOnly(listing.Title, listing.Description))
                    {
                        partsSkipped++;
                        continue;
                    }

                    try
                    {
                        var (potentialBuy, priceResult) = await ProcessListingAsync(listing, dealThresholdPercent, cancellationToken);
                        if (priceResult.LookupError) lookupErrors++;

                        // No offers and not cheap enough at asking: not stored, so one stored
                        // earlier (price raised, offers turned off) goes with the stale cleanup
                        if (!SoldPriceService.KeepsListing(potentialBuy, listing.OffersEnabled, noOfferThresholdPercent))
                        {
                            noOfferSkipped++;
                            await Task.Delay(200, cancellationToken); // Rate limiting
                            continue;
                        }

                        await _mongoDbService.UpsertPotentialBuyAsync(potentialBuy, cancellationToken);

                        if (potentialBuy.HasPriceGuide)
                        {
                            withPriceGuide++;
                            if (potentialBuy.IsDeal) dealsFound++;
                        }
                        else
                        {
                            withoutPriceGuide++;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to process listing {Id}", listing.Id);
                        errors++;
                    }

                    await Task.Delay(200, cancellationToken); // Rate limiting
                }

                if (partsSkipped > 0)
                    _logger.LogInformation("{Name}: left out {Count} parts listings (necks, pickups)", filterSet.Name, partsSkipped);
                if (noOfferSkipped > 0)
                    _logger.LogInformation("{Name}: left out {Count} no-offer listings not delivered at or under {Percent}% of a trusted sold median",
                        filterSet.Name, noOfferSkipped, noOfferThresholdPercent);

                _logger.LogInformation("{Name}: {Deals} deals, {WithGuide} with price data, {WithoutGuide} without, {Errors} errors, {LookupErrors} lookup errors",
                    filterSet.Name, dealsFound, withPriceGuide, withoutPriceGuide, errors, lookupErrors);

                totalWithPriceGuide += withPriceGuide;
                totalWithoutPriceGuide += withoutPriceGuide;
                totalDealsFound += dealsFound;
                totalErrors += errors;
                totalLookupErrors += lookupErrors;
            }

            // Cleanup
            await RemoveStoredPartsListingsAsync(cancellationToken);
            long staleRemoved = 0, oldResolvedRemoved = 0;
            if (removeStaleListings)
            {
                staleRemoved = await _mongoDbService.DeleteStalePotentialBuysAsync(startTime, cancellationToken);
                if (staleRemoved > 0)
                    _logger.LogInformation("Removed {Count} stale listings", staleRemoved);
            }
            if (keepResolvedDays > 0)
            {
                oldResolvedRemoved = await _mongoDbService.DeleteOldResolvedPotentialBuysAsync(keepResolvedDays, cancellationToken);
                if (oldResolvedRemoved > 0)
                    _logger.LogInformation("Removed {Count} old resolved records", oldResolvedRemoved);
            }
            var keepMissedDays = _configuration.GetValue<int>("DealFinder:MissedDeals:KeepDays", 180);
            if (keepMissedDays > 0)
                await _mongoDbService.DeleteOldMissedDealsAsync(keepMissedDays, cancellationToken);

            var totalInDb = await _mongoDbService.GetPotentialBuysTotalCountAsync(cancellationToken);

            result.DealsFound = totalDealsFound;
            result.WithPriceData = totalWithPriceGuide;
            result.LookupErrors = totalLookupErrors;
            result.Duration = DateTime.UtcNow - startTime;

            // Fail loudly if the price data source is systematically broken (e.g. Reverb
            // retires the CSP API like it did the priceguide API) instead of silently
            // reporting a successful run with zero deals.
            if (result.ListingsChecked >= 20 && totalWithPriceGuide == 0 && totalLookupErrors > result.ListingsChecked / 2)
            {
                result.Success = false;
                result.Message = $"Price data lookups are failing ({totalLookupErrors}/{result.ListingsChecked} errors) — Reverb's product or sold-history (gql.reverb.com priceRecordsSearch) API may have changed";
                result.Error = result.Message;
                _logger.LogError("{Message}", result.Message);
                return result;
            }

            result.Success = true;
            result.Message = "Deal finder completed successfully";

            _logger.LogInformation("===== DEAL FINDER SUMMARY =====");
            _logger.LogInformation("Filter Sets Processed: {Count}", filterSets.Count);
            _logger.LogInformation("Listings Checked: {Count}", result.ListingsChecked);
            _logger.LogInformation("With Price Guide: {Count}", totalWithPriceGuide);
            _logger.LogInformation("Without Price Guide: {Count}", totalWithoutPriceGuide);
            _logger.LogInformation("Deals Found: {Count}", totalDealsFound);
            _logger.LogInformation("Errors: {Count}", totalErrors);
            _logger.LogInformation("Total in Database: {Count}", totalInDb);
            _logger.LogInformation("Duration: {Duration}", result.Duration);
            _logger.LogInformation("===============================");

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Deal finder failed with exception");
            result.Success = false;
            result.Message = "Deal finder failed";
            result.Error = ex.Message;
            result.Duration = DateTime.UtcNow - startTime;
            return result;
        }
        finally
        {
            _runGate.Release();
            lock (_lock)
            {
                _isRunning = false;
            }
        }
    }

    /// <summary>
    /// A small, frequent check for listings published since the newest one already
    /// stored. Reads only the first few newest-first pages per filter set, prices only
    /// listings not seen before, and never removes anything - stale cleanup and
    /// re-pricing stay with the full sweep in <see cref="RunAsync"/>.
    /// </summary>
    /// <param name="waitForQuickCheck">
    /// If another quick check holds the gate, wait for it (they take seconds) instead of
    /// skipping, so a caller that opened the deals page still gets fresh results.
    /// Never waits behind a full sweep.
    /// </param>
    public async Task<DealFinderResult> RunIncrementalAsync(CancellationToken cancellationToken = default, bool waitForQuickCheck = false)
    {
        var acquired = await _runGate.WaitAsync(0, cancellationToken);
        if (!acquired && waitForQuickCheck && !_isRunning)
            acquired = await _runGate.WaitAsync(TimeSpan.FromSeconds(90), cancellationToken);

        if (!acquired)
        {
            return new DealFinderResult
            {
                Success = false,
                Message = "Deal finder is already running"
            };
        }

        var startTime = DateTime.UtcNow;
        var result = new DealFinderResult();

        try
        {
            var maxPages = _configuration.GetValue<int>("DealFinder:Incremental:MaxPagesPerSet", 3);
            var overlapMinutes = _configuration.GetValue<int>("DealFinder:Incremental:OverlapMinutes", 10);
            var dealThresholdPercent = _configuration.GetValue<decimal>("DealFinder:DealThresholdPercent", 110);
            var noOfferThresholdPercent = NoOfferThresholdPercent;

            // Overlap re-reads a few minutes of already-seen listings so clock skew or a
            // listing published mid-run can't slip between two checks. Already-seen
            // listings are skipped below, so the overlap costs one page read at most.
            var latestPublished = await _mongoDbService.GetLatestPotentialBuyPublishedAtAsync(cancellationToken);
            DateTime? cutoff = latestPublished?.AddMinutes(-overlapMinutes);

            int newListings = 0, withPriceData = 0, lookupErrors = 0;

            foreach (var filterSet in GetFilterSets())
            {
                var listings = await _apiClient.FetchPublicListingsAsync(
                    filterSet.Makes,
                    filterSet.PriceMax,
                    filterSet.PerPage,
                    filterSet.MaxListings,
                    filterSet.Category,
                    filterSet.ProductType,
                    filterSet.ShipFromCountryCode,
                    cancellationToken,
                    stopAtPublishedBefore: cutoff,
                    maxPages: maxPages);

                result.ListingsChecked += listings.Count;

                var known = await _mongoDbService.GetExistingReverbListingIdsAsync(listings.Select(l => l.Id), cancellationToken);

                foreach (var listing in listings.Where(l => !known.Contains(l.Id)))
                {
                    if (PartsListingDetector.IsPartOnly(listing.Title, listing.Description))
                        continue;

                    try
                    {
                        var (potentialBuy, priceResult) = await ProcessListingAsync(listing, dealThresholdPercent, cancellationToken);
                        if (priceResult.LookupError) lookupErrors++;

                        if (SoldPriceService.KeepsListing(potentialBuy, listing.OffersEnabled, noOfferThresholdPercent))
                        {
                            await _mongoDbService.UpsertPotentialBuyAsync(potentialBuy, cancellationToken);

                            newListings++;
                            if (potentialBuy.HasPriceGuide) withPriceData++;
                            if (potentialBuy.IsDeal) result.DealsFound++;
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogWarning(ex, "Quick check failed to process listing {Id}", listing.Id);
                    }

                    await Task.Delay(200, cancellationToken); // Rate limiting
                }
            }

            // Once per start-up, so parts stored before the filter existed go without
            // waiting for the next full sweep
            if (!_storedPartsRemoved)
            {
                await RemoveStoredPartsListingsAsync(cancellationToken);
                _storedPartsRemoved = true;
            }

            result.MissedDeals = await CheckForQuickSalesAsync(startTime, cancellationToken);

            _lastQuickCheckAt = startTime;

            result.NewListings = newListings;
            result.WithPriceData = withPriceData;
            result.LookupErrors = lookupErrors;
            result.Duration = DateTime.UtcNow - startTime;
            result.Success = true;
            result.Message = $"Quick check: {newListings} new listings, {result.DealsFound} deals, {result.MissedDeals} missed";

            _logger.LogInformation(
                "Deal finder quick check: {Checked} recent listings read, {New} new, {Deals} deals, since {Cutoff:u}, took {Duration}",
                result.ListingsChecked, newListings, result.DealsFound, cutoff, result.Duration);

            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Deal finder quick check failed");
            result.Success = false;
            result.Message = "Deal finder quick check failed";
            result.Error = ex.Message;
            result.Duration = DateTime.UtcNow - startTime;
            return result;
        }
        finally
        {
            _runGate.Release();
        }
    }

    /// <summary>
    /// Re-reads listings found in the last two quick checks and records the ones Reverb
    /// now says sold - a guitar that goes that fast was a deal someone else got to first.
    /// Only a real "sold" counts; ended or deleted listings were pulled by the seller.
    /// Only listings found while new are watched: one a full sweep first saw weeks after
    /// it was listed selling soon after says nothing about how fast deals go.
    /// </summary>
    private async Task<int> CheckForQuickSalesAsync(DateTime runStartedAt, CancellationToken ct)
    {
        var window = TimeSpan.FromMinutes(_configuration.GetValue<int>("DealFinder:MissedDeals:WindowMinutes", 30));
        // Checks land every ~15 minutes but not to the second; the grace keeps the
        // second check after a find inside the window.
        var grace = TimeSpan.FromMinutes(5);

        var watched = await _mongoDbService.GetPotentialBuysToWatchForSaleAsync(DateTime.UtcNow - window - grace, ct);
        var missed = 0;

        foreach (var buy in watched)
        {
            if (buy.FirstSeenAt >= runStartedAt)
                continue; // found by this run - nothing to compare against yet
            if (buy.ListingCreatedAt is null || buy.FirstSeenAt - buy.ListingCreatedAt.Value > window)
                continue; // already old when we found it

            var state = await _apiClient.GetListingStateAsync(buy.ReverbListingId, ct);
            if (string.Equals(state, "sold", StringComparison.OrdinalIgnoreCase))
            {
                var soldAt = DateTime.UtcNow;
                var isMissed = soldAt - buy.FirstSeenAt <= window + grace;
                var wasInDeals = (buy.IsDeal || !buy.HasPriceGuide) && !buy.Dismissed;
                await _mongoDbService.MarkPotentialBuySoldAsync(buy.Id!, soldAt, isMissed, wasInDeals, ct);

                if (isMissed)
                {
                    missed++;
                    _logger.LogInformation("MISSED {Title}: ${Total} delivered, sold {Minutes:0} min after we found it",
                        buy.ListingTitle, buy.TotalPrice ?? buy.Price, (soldAt - buy.FirstSeenAt).TotalMinutes);
                }
            }

            await Task.Delay(200, ct); // Rate limiting
        }

        return missed;
    }

    private decimal NoOfferThresholdPercent =>
        _configuration.GetValue<decimal>("DealFinder:NoOfferThresholdPercent", SoldPriceService.DefaultNoOfferThresholdPercent);

    private List<SearchFilterSet> GetFilterSets()
    {
        // Search filter sets (supports multiple categories like electric + acoustic)
        var filterSets = _configuration.GetSection("DealFinder:SearchFilterSets").Get<List<SearchFilterSet>>();

        // Fallback to legacy single SearchFilters config if SearchFilterSets not defined
        if (filterSets == null || filterSets.Count == 0)
        {
            filterSets = new List<SearchFilterSet>
            {
                new SearchFilterSet
                {
                    Name = "Default",
                    Makes = _configuration.GetSection("DealFinder:SearchFilters:Makes").Get<List<string>>() ?? new List<string> { "Fender", "Gibson", "PRS", "Schecter" },
                    PriceMax = _configuration.GetValue<decimal>("DealFinder:SearchFilters:PriceMax", 3500),
                    PerPage = _configuration.GetValue<int>("DealFinder:SearchFilters:PerPage", 50),
                    MaxListings = _configuration.GetValue<int>("DealFinder:SearchFilters:MaxListings", 500),
                    Category = _configuration["DealFinder:SearchFilters:Category"] ?? "solid-body",
                    ProductType = _configuration["DealFinder:SearchFilters:ProductType"] ?? "electric-guitars",
                    ShipFromCountryCode = _configuration["DealFinder:SearchFilters:ShipFromCountryCode"] ?? "US"
                }
            };
        }

        return filterSets;
    }

    private bool _storedPartsRemoved;

    /// <summary>
    /// Deletes stored listings that sell a part, not a guitar. Purchased records stay,
    /// as a record of what was bought.
    /// </summary>
    private async Task RemoveStoredPartsListingsAsync(CancellationToken ct)
    {
        var stored = await _mongoDbService.GetPotentialBuyTextsAsync(ct);
        var parts = stored
            .Where(x => PartsListingDetector.IsPartOnly(x.Title, x.Description))
            .Select(x => x.Id)
            .ToList();
        if (parts.Count == 0) return;

        var removed = await _mongoDbService.DeletePotentialBuysByIdsAsync(parts, ct);
        _logger.LogInformation("Removed {Count} stored parts listings (necks, pickups)", removed);
    }

    private async Task<(PotentialBuy Buy, SoldPriceResult PriceResult)> ProcessListingAsync(
        ReverbListing listing, decimal dealThresholdPercent, CancellationToken ct)
    {
        var potentialBuy = new PotentialBuy
        {
            ListingTitle = listing.Title,
            Description = listing.Description,
            Images = listing.AllImageUrls,
            ReverbLink = listing.ListingUrl,
            Condition = listing.Condition?.DisplayName,
            Price = listing.Price?.Amount ?? 0,
            Currency = listing.Price?.Currency ?? "USD",
            ReverbListingId = listing.Id,
            PriceGuideId = listing.ComparisonShoppingPageId ?? listing.PriceGuideId,
            LastCheckedAt = DateTime.UtcNow,
            ListingCreatedAt = listing.PublishedAt,
            SellerName = listing.ShopName?.Trim(),
            SellerSlug = listing.Shop?.Slug,
            SellerPreferred = listing.Shop?.PreferredSeller ?? false,
            Make = listing.Make,
            Model = listing.Model,
            RepairNote = RepairDetector.Find(listing.Title, listing.Description),
            NoOffers = !listing.OffersEnabled
        };

        // Shipping to our ZIP. Reverb's public API prices by region, not ZIP, so a
        // carrier-calculated or regional rate is its estimate for the region (flagged).
        var shipToPostalCode = _configuration["DealFinder:ShipTo:PostalCode"] ?? "43082";
        var shipToRegion = _configuration["DealFinder:ShipTo:RegionCode"] ?? "US_CON";
        var shipping = listing.IsLocalPickupOnly ? null : listing.Shipping?.CostTo(shipToRegion);

        potentialBuy.ShipToPostalCode = shipToPostalCode;
        potentialBuy.ShippingPrice = shipping?.Cost;
        potentialBuy.ShippingEstimated = shipping?.Estimated ?? false;
        potentialBuy.TotalPrice = potentialBuy.Price + (shipping?.Cost ?? 0);

        if (!string.IsNullOrEmpty(potentialBuy.SellerSlug))
        {
            var shop = await _sellerCache.GetAsync(potentialBuy.SellerSlug, ct);
            if (shop != null)
            {
                potentialBuy.SellerName = string.IsNullOrWhiteSpace(shop.Name) ? potentialBuy.SellerName : shop.Name.Trim();
                potentialBuy.SellerFeedbackCount = shop.FeedbackCount;
                potentialBuy.SellerRating = shop.RatingPercentage;
                potentialBuy.SellerLocation = shop.Address?.DisplayLocation;
                potentialBuy.SellerPreferred = shop.PreferredSeller;
            }
        }

        // Reuse the product link an earlier sweep read, so the single-listing endpoint is hit once per listing
        var existing = await _mongoDbService.GetPotentialBuyByReverbListingIdAsync(listing.Id, ct);
        // The year decides between products split by year range; undated listings get it from
        // the title, a serial number or the description
        var (years, yearSource) = ListingFacts.FindYears(listing.Make, listing.Model, listing.Year, listing.Title, listing.Description);
        potentialBuy.DetectedYear = years?.ToString();
        potentialBuy.YearSource = yearSource;

        var priceResult = await _soldPriceService.ResolveAsync(new SoldPriceQuery
        {
            Make = listing.Make,
            Model = listing.Model,
            Title = listing.Title,
            Description = listing.Description,
            Years = years,
            ReverbListingId = listing.Id,
            KnownListingProductId = existing?.ListingProductId,
            ListingLinkChecked = existing?.ListingLinkChecked ?? false,
        }, ct);

        potentialBuy.ListingProductId = priceResult.ListingProductId;
        potentialBuy.ListingLinkChecked = priceResult.ListingLinkChecked;
        SoldPriceService.Apply(potentialBuy, priceResult, canShip: shipping != null, dealThresholdPercent);
        potentialBuy.PriceGuideId = potentialBuy.ProductId ?? potentialBuy.PriceGuideId;

        if (potentialBuy.SoldMedian.HasValue)
        {
            var matchLabel = potentialBuy.IsDeal ? "DEAL!" : (potentialBuy.PriceReliable ? "     " : "SKIP ");
            _logger.LogInformation(
                "{Deal} {Title}: ${Price} delivered vs sold median ${Median} ({Sales} sales, {Window} mo) [{Source}: {Product}] {Reason}",
                matchLabel,
                listing.Title.Length > 50 ? listing.Title[..50] + "..." : listing.Title,
                potentialBuy.TotalPrice,
                potentialBuy.SoldMedian,
                potentialBuy.SoldSaleCount,
                potentialBuy.SoldWindowMonths,
                potentialBuy.MatchSource,
                potentialBuy.ProductTitle,
                potentialBuy.UnreliableReason);
        }

        return (potentialBuy, priceResult);
    }
}

public class DealFinderResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? Error { get; set; }
    public int ListingsChecked { get; set; }
    public int DealsFound { get; set; }
    public int NewListings { get; set; }
    public int MissedDeals { get; set; }
    public int WithPriceData { get; set; }
    public int LookupErrors { get; set; }
    public TimeSpan Duration { get; set; }
}

public class SearchFilterSet
{
    public string Name { get; set; } = "Default";
    public List<string> Makes { get; set; } = new();
    public decimal PriceMax { get; set; } = 3500;
    public int PerPage { get; set; } = 50;
    public int MaxListings { get; set; } = 500;
    public string Category { get; set; } = "solid-body";
    public string ProductType { get; set; } = "electric-guitars";
    public string ShipFromCountryCode { get; set; } = "US";
}
