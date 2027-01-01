using GuitarDb.API.Helpers;
using GuitarDb.API.Models;
using MongoDB.Driver;
using MongoDB.Bson;

namespace GuitarDb.API.Services;

public class MongoDbService
{
    private readonly IMongoCollection<MyListing> _myListingsCollection;
    private readonly IMongoCollection<Order> _ordersCollection;
    private readonly IMongoCollection<Review> _reviewsCollection;
    private readonly IMongoCollection<User> _usersCollection;
    private readonly IMongoCollection<Favorite> _favoritesCollection;
    private readonly IMongoCollection<Offer> _offersCollection;
    private readonly IMongoCollection<Message> _messagesCollection;
    private readonly IMongoCollection<Conversation> _conversationsCollection;
    private readonly IMongoCollection<PendingCartItem> _pendingCartItemsCollection;
    private readonly IMongoCollection<Reservation> _reservationsCollection;
    private readonly IMongoCollection<PasswordResetToken> _passwordResetTokensCollection;
    private readonly IMongoCollection<EmailVerificationToken> _emailVerificationTokensCollection;
    private readonly IMongoCollection<PotentialBuy> _potentialBuysCollection;
    private readonly IMongoCollection<SweetwaterPotentialBuy> _sweetwaterPotentialBuysCollection;
    private readonly IMongoCollection<Transaction> _transactionsCollection;
    private readonly IMongoCollection<TransactionReceipt> _receiptsCollection;
    private readonly IMongoCollection<BsonDocument> _reverbSalesHandledCollection;
    private readonly IMongoCollection<ExtraExpense> _extraExpensesCollection;
    private readonly IMongoCollection<MonthlySnapshot> _monthlySnapshotsCollection;
    private readonly IMongoCollection<TradeInRequest> _tradeInRequestsCollection;
    private readonly IMongoCollection<StoreCredit> _storeCreditsCollection;
    private readonly IMongoCollection<UserActivity> _userActivitiesCollection;
    private readonly IMongoCollection<ListingViewMark> _listingViewMarksCollection;
    private readonly IMongoCollection<ListingViewCount> _listingViewCountsCollection;
    private readonly IMongoCollection<ListingViewDay> _listingViewDaysCollection;
    private readonly IMongoCollection<SiteVisitMark> _siteVisitMarksCollection;
    private readonly IMongoCollection<SiteVisitDay> _siteVisitDaysCollection;
    private readonly IMongoCollection<SiteVisitTouch> _siteVisitTouchesCollection;
    private readonly IMongoCollection<ScheduledJobRun> _scheduledJobRunsCollection;
    private readonly IMongoCollection<DiscountCode> _discountCodesCollection;
    private readonly IMongoCollection<DiscountRedemption> _discountRedemptionsCollection;
    private readonly IMongoCollection<ProductPrice> _productPricesCollection;
    private readonly IMongoCollection<ProductOverride> _productOverridesCollection;
    private readonly IMongoCollection<SavedGuitar> _savedGuitarsCollection;
    private readonly IMongoCollection<MerchProduct> _merchProductsCollection;
    private readonly ILogger<MongoDbService> _logger;

    public MongoDbService(IConfiguration configuration, ILogger<MongoDbService> logger)
    {
        _logger = logger;

        var connectionString = configuration["MongoDb:ConnectionString"]
            ?? throw new ArgumentNullException("MongoDb:ConnectionString", "MongoDB connection string is not configured");

        var databaseName = configuration["MongoDb:DatabaseName"]
            ?? throw new ArgumentNullException("MongoDb:DatabaseName", "MongoDB database name is not configured");

        var client = new MongoClient(connectionString);
        var database = client.GetDatabase(databaseName);
        _myListingsCollection = database.GetCollection<MyListing>("my_listings");
        _ordersCollection = database.GetCollection<Order>("orders");
        _reviewsCollection = database.GetCollection<Review>("reviews");
        _usersCollection = database.GetCollection<User>("users");
        _favoritesCollection = database.GetCollection<Favorite>("favorites");
        _offersCollection = database.GetCollection<Offer>("offers");
        _messagesCollection = database.GetCollection<Message>("messages");
        _conversationsCollection = database.GetCollection<Conversation>("conversations");
        _pendingCartItemsCollection = database.GetCollection<PendingCartItem>("pending_cart_items");
        _reservationsCollection = database.GetCollection<Reservation>("reservations");
        _passwordResetTokensCollection = database.GetCollection<PasswordResetToken>("password_reset_tokens");
        _emailVerificationTokensCollection = database.GetCollection<EmailVerificationToken>("email_verification_tokens");
        _potentialBuysCollection = database.GetCollection<PotentialBuy>("potential_buys");
        _sweetwaterPotentialBuysCollection = database.GetCollection<SweetwaterPotentialBuy>("sweetwater_potential_buys");
        _transactionsCollection = database.GetCollection<Transaction>("transactions");
        _receiptsCollection = database.GetCollection<TransactionReceipt>("transaction_receipts");
        _reverbSalesHandledCollection = database.GetCollection<BsonDocument>("reverb_sales_handled");
        _extraExpensesCollection = database.GetCollection<ExtraExpense>("extra_expenses");
        _monthlySnapshotsCollection = database.GetCollection<MonthlySnapshot>("monthly_snapshots");
        _tradeInRequestsCollection = database.GetCollection<TradeInRequest>("trade_in_requests");
        _storeCreditsCollection = database.GetCollection<StoreCredit>("store_credits");
        _userActivitiesCollection = database.GetCollection<UserActivity>("user_activities");
        _listingViewMarksCollection = database.GetCollection<ListingViewMark>("listing_view_marks");
        _listingViewCountsCollection = database.GetCollection<ListingViewCount>("listing_view_counts");
        _listingViewDaysCollection = database.GetCollection<ListingViewDay>("listing_view_days");
        _siteVisitMarksCollection = database.GetCollection<SiteVisitMark>("site_visit_marks");
        _siteVisitDaysCollection = database.GetCollection<SiteVisitDay>("site_visit_days");
        _siteVisitTouchesCollection = database.GetCollection<SiteVisitTouch>("site_visit_touches");
        _scheduledJobRunsCollection = database.GetCollection<ScheduledJobRun>("scheduled_job_runs");
        _discountCodesCollection = database.GetCollection<DiscountCode>("discount_codes");
        _discountRedemptionsCollection = database.GetCollection<DiscountRedemption>("discount_redemptions");
        _productPricesCollection = database.GetCollection<ProductPrice>("product_prices");
        _productOverridesCollection = database.GetCollection<ProductOverride>("product_overrides");
        _savedGuitarsCollection = database.GetCollection<SavedGuitar>("saved_guitars");
        _merchProductsCollection = database.GetCollection<MerchProduct>("merch_products");

        CreateIndexesAsync().GetAwaiter().GetResult();
    }

    private async Task CreateIndexesAsync()
    {
        try
        {
            var scrapedAtIndex = Builders<MyListing>.IndexKeys.Descending(l => l.ScrapedAt);
            await _myListingsCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<MyListing>(scrapedAtIndex, new CreateIndexOptions { Name = "scraped_at_idx" })
            );

            await _receiptsCollection.Indexes.CreateOneAsync(new CreateIndexModel<TransactionReceipt>(
                Builders<TransactionReceipt>.IndexKeys.Ascending(r => r.OwnerId),
                new CreateIndexOptions { Name = "transaction_id_idx" }));

            // The storefront and the admin lists both ask for "not sold, newest first".
            var listingDisabledIndex = Builders<MyListing>.IndexKeys.Ascending(l => l.Disabled).Descending(l => l.ScrapedAt);
            await _myListingsCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<MyListing>(listingDisabledIndex, new CreateIndexOptions { Name = "disabled_scraped_at_idx" })
            );

            var reverbLinkIndex = Builders<MyListing>.IndexKeys.Ascending(l => l.ReverbLink);
            await _myListingsCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<MyListing>(reverbLinkIndex, new CreateIndexOptions { Name = "reverb_link_idx", Unique = true, Sparse = true })
            );

            var orderSessionIndex = Builders<Order>.IndexKeys.Ascending(o => o.StripeSessionId);
            await _ordersCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<Order>(orderSessionIndex, new CreateIndexOptions { Name = "stripe_session_id_idx", Unique = true, Sparse = true })
            );

            var paypalOrderIndex = Builders<Order>.IndexKeys.Ascending(o => o.PayPalOrderId);
            await _ordersCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<Order>(paypalOrderIndex, new CreateIndexOptions { Name = "paypal_order_id_idx", Unique = true, Sparse = true })
            );

            await _merchProductsCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<MerchProduct>(
                    Builders<MerchProduct>.IndexKeys.Ascending(p => p.PrintfulProductId),
                    new CreateIndexOptions { Name = "printful_product_id_idx", Unique = true })
            );

            var orderCreatedAtIndex = Builders<Order>.IndexKeys.Descending(o => o.CreatedAt);
            await _ordersCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<Order>(orderCreatedAtIndex, new CreateIndexOptions { Name = "created_at_idx" })
            );

            var reviewDateIndex = Builders<Review>.IndexKeys.Descending(r => r.ReviewDate);
            await _reviewsCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<Review>(reviewDateIndex, new CreateIndexOptions { Name = "review_date_idx" })
            );

            var reviewOrderIdIndex = Builders<Review>.IndexKeys.Ascending(r => r.ReverbOrderId);
            await _reviewsCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<Review>(reviewOrderIdIndex, new CreateIndexOptions { Name = "reverb_order_id_idx", Sparse = true })
            );

            // User indexes
            var userEmailIndex = Builders<User>.IndexKeys.Ascending(u => u.Email);
            await _usersCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<User>(userEmailIndex, new CreateIndexOptions { Name = "email_idx", Unique = true, Sparse = true })
            );

            var guestSessionIndex = Builders<User>.IndexKeys.Ascending(u => u.GuestSessionId);
            await _usersCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<User>(guestSessionIndex, new CreateIndexOptions { Name = "guest_session_id_idx", Unique = true, Sparse = true })
            );

            // Favorites indexes
            var favoriteCompoundIndex = Builders<Favorite>.IndexKeys
                .Ascending(f => f.UserId)
                .Ascending(f => f.ListingId);
            await _favoritesCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<Favorite>(favoriteCompoundIndex, new CreateIndexOptions { Name = "user_listing_idx", Unique = true })
            );

            var favoriteUserIndex = Builders<Favorite>.IndexKeys.Ascending(f => f.UserId);
            await _favoritesCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<Favorite>(favoriteUserIndex, new CreateIndexOptions { Name = "user_id_idx" })
            );

            // User activity indexes
            var activityUserCreatedIndex = Builders<UserActivity>.IndexKeys
                .Ascending(a => a.UserId)
                .Descending(a => a.CreatedAt);
            await _userActivitiesCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<UserActivity>(activityUserCreatedIndex, new CreateIndexOptions { Name = "user_created_idx" })
            );

            // Auto-expire activity records after 180 days to keep the collection small
            var activityTtlIndex = Builders<UserActivity>.IndexKeys.Ascending(a => a.CreatedAt);
            await _userActivitiesCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<UserActivity>(activityTtlIndex, new CreateIndexOptions { Name = "activity_ttl_idx", ExpireAfter = TimeSpan.FromDays(180) })
            );

            // Listing views: one mark per visitor per listing per day (the day is inside
            // the visitor key), cleared once that day can no longer matter.
            await _listingViewMarksCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<ListingViewMark>(
                    Builders<ListingViewMark>.IndexKeys.Ascending(m => m.ListingId).Ascending(m => m.Visitor),
                    new CreateIndexOptions { Name = "listing_visitor_idx", Unique = true })
            );
            await _listingViewMarksCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<ListingViewMark>(
                    Builders<ListingViewMark>.IndexKeys.Ascending(m => m.CreatedAt),
                    new CreateIndexOptions { Name = "view_mark_ttl_idx", ExpireAfter = TimeSpan.FromDays(2) })
            );

            // One row per listing per day; the analytics page reads a range of days.
            await _listingViewDaysCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<ListingViewDay>(
                    Builders<ListingViewDay>.IndexKeys.Ascending(d => d.Day).Ascending(d => d.ListingId),
                    new CreateIndexOptions { Name = "day_listing_idx", Unique = true })
            );

            // Site visits by source: one mark per visitor per source per day (the day is
            // inside the visitor key), and one counter row per source per day.
            await _siteVisitMarksCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<SiteVisitMark>(
                    Builders<SiteVisitMark>.IndexKeys.Ascending(m => m.Visitor).Ascending(m => m.Source),
                    new CreateIndexOptions { Name = "visitor_source_idx", Unique = true })
            );
            await _siteVisitMarksCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<SiteVisitMark>(
                    Builders<SiteVisitMark>.IndexKeys.Ascending(m => m.CreatedAt),
                    new CreateIndexOptions { Name = "visit_mark_ttl_idx", ExpireAfter = TimeSpan.FromDays(2) })
            );
            await _siteVisitDaysCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<SiteVisitDay>(
                    Builders<SiteVisitDay>.IndexKeys.Ascending(d => d.Day).Ascending(d => d.Source),
                    new CreateIndexOptions { Name = "day_source_idx", Unique = true })
            );

            // Arrivals kept for tracing sign-ups and orders back to a source.
            await _siteVisitTouchesCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<SiteVisitTouch>(
                    Builders<SiteVisitTouch>.IndexKeys.Ascending(t => t.VisitorId),
                    new CreateIndexOptions { Name = "visitor_id_idx" })
            );
            await _siteVisitTouchesCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<SiteVisitTouch>(
                    Builders<SiteVisitTouch>.IndexKeys.Ascending(t => t.UserId),
                    new CreateIndexOptions { Name = "user_id_idx" })
            );
            await _siteVisitTouchesCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<SiteVisitTouch>(
                    Builders<SiteVisitTouch>.IndexKeys.Ascending(t => t.Source).Descending(t => t.CreatedAt),
                    new CreateIndexOptions { Name = "source_created_idx" })
            );
            await _siteVisitTouchesCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<SiteVisitTouch>(
                    Builders<SiteVisitTouch>.IndexKeys.Ascending(t => t.CreatedAt),
                    new CreateIndexOptions
                    {
                        Name = "visit_touch_ttl_idx",
                        ExpireAfter = TimeSpan.FromDays(SiteVisitTouch.RetentionDays)
                    })
            );

            // Watcher counts group favorites by listing.
            await _favoritesCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<Favorite>(
                    Builders<Favorite>.IndexKeys.Ascending(f => f.ListingId),
                    new CreateIndexOptions { Name = "listing_id_idx" })
            );

            // Offers indexes
            var offerListingIndex = Builders<Offer>.IndexKeys.Ascending(o => o.ListingId);
            await _offersCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<Offer>(offerListingIndex, new CreateIndexOptions { Name = "listing_id_idx" })
            );

            var offerBuyerIndex = Builders<Offer>.IndexKeys.Ascending(o => o.BuyerId);
            await _offersCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<Offer>(offerBuyerIndex, new CreateIndexOptions { Name = "buyer_id_idx" })
            );

            var offerStatusIndex = Builders<Offer>.IndexKeys.Ascending(o => o.Status);
            await _offersCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<Offer>(offerStatusIndex, new CreateIndexOptions { Name = "status_idx" })
            );

            // Messages indexes
            var messageConversationIndex = Builders<Message>.IndexKeys.Ascending(m => m.ConversationId);
            await _messagesCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<Message>(messageConversationIndex, new CreateIndexOptions { Name = "conversation_id_idx" })
            );

            var messageSenderIndex = Builders<Message>.IndexKeys.Ascending(m => m.SenderId);
            await _messagesCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<Message>(messageSenderIndex, new CreateIndexOptions { Name = "sender_id_idx" })
            );

            var messageRecipientIndex = Builders<Message>.IndexKeys.Ascending(m => m.RecipientId);
            await _messagesCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<Message>(messageRecipientIndex, new CreateIndexOptions { Name = "recipient_id_idx" })
            );

            // Unread counts (nav badge, inbox) filter on exactly this pair.
            var messageUnreadIndex = Builders<Message>.IndexKeys.Ascending(m => m.RecipientId).Ascending(m => m.IsRead);
            await _messagesCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<Message>(messageUnreadIndex, new CreateIndexOptions { Name = "recipient_unread_idx" })
            );

            var messageCreatedAtIndex = Builders<Message>.IndexKeys.Descending(m => m.CreatedAt);
            await _messagesCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<Message>(messageCreatedAtIndex, new CreateIndexOptions { Name = "created_at_idx" })
            );

            // Conversations indexes
            var conversationParticipantsIndex = Builders<Conversation>.IndexKeys.Ascending(c => c.ParticipantIds);
            await _conversationsCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<Conversation>(conversationParticipantsIndex, new CreateIndexOptions { Name = "participant_ids_idx" })
            );

            var conversationLastMessageAtIndex = Builders<Conversation>.IndexKeys.Descending(c => c.LastMessageAt);
            await _conversationsCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<Conversation>(conversationLastMessageAtIndex, new CreateIndexOptions { Name = "last_message_at_idx" })
            );

            // PendingCartItems indexes
            var pendingCartUserIndex = Builders<PendingCartItem>.IndexKeys.Ascending(p => p.UserId);
            await _pendingCartItemsCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<PendingCartItem>(pendingCartUserIndex, new CreateIndexOptions { Name = "user_id_idx" })
            );

            var pendingCartExpiresAtIndex = Builders<PendingCartItem>.IndexKeys.Ascending(p => p.ExpiresAt);
            await _pendingCartItemsCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<PendingCartItem>(pendingCartExpiresAtIndex, new CreateIndexOptions
                {
                    Name = "expires_at_idx",
                    ExpireAfter = TimeSpan.Zero // TTL index - documents expire at ExpiresAt time
                })
            );

            // Reservation indexes.
            // NOTE: deliberately no TTL index here. Reservations can carry deposit
            // payments and must never be auto-deleted -- expiry is handled by
            // ReservationExpirationService, which changes status instead of deleting.
            var reservationListingIndex = Builders<Reservation>.IndexKeys.Ascending(r => r.ListingId);
            await _reservationsCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<Reservation>(reservationListingIndex, new CreateIndexOptions { Name = "listing_id_idx" })
            );

            var reservationUserIndex = Builders<Reservation>.IndexKeys.Ascending(r => r.UserId);
            await _reservationsCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<Reservation>(reservationUserIndex, new CreateIndexOptions { Name = "user_id_idx" })
            );

            var reservationStatusIndex = Builders<Reservation>.IndexKeys
                .Ascending(r => r.Status)
                .Ascending(r => r.ExpiresAt);
            await _reservationsCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<Reservation>(reservationStatusIndex, new CreateIndexOptions { Name = "status_expires_idx" })
            );

            // Guarantees "one active reservation per listing" at the database level, so two
            // admins racing to reserve the same guitar cannot both win.
            var reservationActiveUniqueIndex = Builders<Reservation>.IndexKeys
                .Ascending(r => r.ListingId)
                .Ascending(r => r.Status);
            await _reservationsCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<Reservation>(reservationActiveUniqueIndex, new CreateIndexOptions<Reservation>
                {
                    Name = "listing_active_unique_idx",
                    Unique = true,
                    PartialFilterExpression = Builders<Reservation>.Filter.In(
                        r => r.Status, ReservationStatus.Active)
                })
            );

            // PasswordResetToken indexes
            var passwordResetTokenIndex = Builders<PasswordResetToken>.IndexKeys.Ascending(p => p.Token);
            await _passwordResetTokensCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<PasswordResetToken>(passwordResetTokenIndex, new CreateIndexOptions { Name = "token_idx", Unique = true })
            );

            var passwordResetExpiresAtIndex = Builders<PasswordResetToken>.IndexKeys.Ascending(p => p.ExpiresAt);
            await _passwordResetTokensCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<PasswordResetToken>(passwordResetExpiresAtIndex, new CreateIndexOptions
                {
                    Name = "expires_at_idx",
                    ExpireAfter = TimeSpan.Zero // TTL index - documents expire at ExpiresAt time
                })
            );

            // EmailVerificationToken indexes
            var emailVerificationTokenIndex = Builders<EmailVerificationToken>.IndexKeys.Ascending(e => e.Token);
            await _emailVerificationTokensCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<EmailVerificationToken>(emailVerificationTokenIndex, new CreateIndexOptions { Name = "token_idx", Unique = true })
            );

            var emailVerificationExpiresAtIndex = Builders<EmailVerificationToken>.IndexKeys.Ascending(e => e.ExpiresAt);
            await _emailVerificationTokensCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<EmailVerificationToken>(emailVerificationExpiresAtIndex, new CreateIndexOptions
                {
                    Name = "expires_at_idx",
                    ExpireAfter = TimeSpan.Zero // TTL index - documents expire at ExpiresAt time
                })
            );

            // Transaction indexes
            var transactionDateIndex = Builders<Transaction>.IndexKeys.Descending(t => t.Date);
            await _transactionsCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<Transaction>(transactionDateIndex, new CreateIndexOptions { Name = "date_desc" })
            );

            var transactionCreatedAtIndex = Builders<Transaction>.IndexKeys.Descending(t => t.CreatedAt);
            await _transactionsCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<Transaction>(transactionCreatedAtIndex, new CreateIndexOptions { Name = "created_at_desc" })
            );

            // ExtraExpense indexes
            var extraExpenseDateIndex = Builders<ExtraExpense>.IndexKeys.Descending(e => e.Date);
            await _extraExpensesCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<ExtraExpense>(extraExpenseDateIndex, new CreateIndexOptions { Name = "date_desc" })
            );

            _monthlySnapshotsCollection.Indexes.CreateMany(new[]
            {
                new CreateIndexModel<MonthlySnapshot>(
                    Builders<MonthlySnapshot>.IndexKeys.Ascending(s => s.Year).Ascending(s => s.Month),
                    new CreateIndexOptions { Name = "year_month_asc", Unique = true })
            });

            // Sweetwater potential buys indexes
            var swListingIdIndex = Builders<SweetwaterPotentialBuy>.IndexKeys.Ascending(x => x.SweetwaterListingId);
            await _sweetwaterPotentialBuysCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<SweetwaterPotentialBuy>(swListingIdIndex, new CreateIndexOptions { Name = "sweetwater_listing_id_idx", Unique = true })
            );

            // Sold-price product cache and make/model -> product overrides
            await _productPricesCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<ProductPrice>(Builders<ProductPrice>.IndexKeys.Ascending(x => x.ProductId),
                    new CreateIndexOptions { Name = "product_id_idx", Unique = true }));
            await _productOverridesCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<ProductOverride>(Builders<ProductOverride>.IndexKeys.Ascending(x => x.Key),
                    new CreateIndexOptions { Name = "key_idx", Unique = true }));

            // Trade-in indexes
            var tradeInUserIndex = Builders<TradeInRequest>.IndexKeys.Ascending(t => t.UserId);
            await _tradeInRequestsCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<TradeInRequest>(tradeInUserIndex, new CreateIndexOptions { Name = "user_id_idx" })
            );

            var tradeInStatusIndex = Builders<TradeInRequest>.IndexKeys.Ascending(t => t.Status);
            await _tradeInRequestsCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<TradeInRequest>(tradeInStatusIndex, new CreateIndexOptions { Name = "status_idx" })
            );

            var tradeInCreatedAtIndex = Builders<TradeInRequest>.IndexKeys.Descending(t => t.CreatedAt);
            await _tradeInRequestsCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<TradeInRequest>(tradeInCreatedAtIndex, new CreateIndexOptions { Name = "created_at_idx" })
            );

            // Store credit indexes
            var storeCreditUserIndex = Builders<StoreCredit>.IndexKeys.Ascending(s => s.UserId);
            await _storeCreditsCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<StoreCredit>(storeCreditUserIndex, new CreateIndexOptions { Name = "user_id_idx", Unique = true })
            );

            // Scheduled job run indexes
            // Migration: the first version of this index was unique on (job_name, run_date)
            // alone, which would block a second run later the same day. Drop it before
            // creating the slot-aware replacement. Guarded separately so the usual case -
            // no such index on a fresh database - doesn't abort the rest of this method.
            try
            {
                await _scheduledJobRunsCollection.Indexes.DropOneAsync("job_name_run_date_uniq");
                _logger.LogInformation("Dropped superseded index job_name_run_date_uniq");
            }
            catch (MongoCommandException)
            {
                // IndexNotFound - nothing to migrate.
            }

            // Unique on (job_name, run_date, slot) - this is what makes a scheduled job
            // idempotent. Two instances racing during a deploy both try to insert;
            // exactly one wins and the loser skips.
            var scheduledJobRunIndex = Builders<ScheduledJobRun>.IndexKeys
                .Ascending(r => r.JobName)
                .Ascending(r => r.RunDate)
                .Ascending(r => r.Slot);
            await _scheduledJobRunsCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<ScheduledJobRun>(scheduledJobRunIndex,
                    new CreateIndexOptions { Name = "job_name_run_date_slot_uniq", Unique = true })
            );

            // Discount codes: the code string is the lookup key and must be unique.
            await _discountCodesCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<DiscountCode>(
                    Builders<DiscountCode>.IndexKeys.Ascending(c => c.Code),
                    new CreateIndexOptions { Name = "code_uniq", Unique = true })
            );

            // One redemption per order, so recording the same order twice (success page
            // racing the webhook) cannot double-count a use.
            await _discountRedemptionsCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<DiscountRedemption>(
                    Builders<DiscountRedemption>.IndexKeys.Ascending(r => r.OrderId),
                    new CreateIndexOptions { Name = "order_id_uniq", Unique = true })
            );
            await _discountRedemptionsCollection.Indexes.CreateOneAsync(
                new CreateIndexModel<DiscountRedemption>(
                    Builders<DiscountRedemption>.IndexKeys.Ascending(r => r.Code).Ascending(r => r.UserId),
                    new CreateIndexOptions { Name = "code_user_idx" })
            );

            _logger.LogInformation("MongoDB indexes created successfully");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating MongoDB indexes");
        }
    }

    public async Task<MyListing> CreateMyListingAsync(MyListing listing)
    {
        listing.Id = null;
        listing.ScrapedAt = DateTime.UtcNow;

        await _myListingsCollection.InsertOneAsync(listing);
        return listing;
    }

    /// <summary>
    /// Inserts a listing made by hand in admin. Unlike <see cref="CreateMyListingAsync"/>
    /// it keeps the caller's Id, because the photos were already stored under it.
    /// </summary>
    public async Task<MyListing> CreateManualListingAsync(MyListing listing)
    {
        await _myListingsCollection.InsertOneAsync(listing);
        return listing;
    }

    public async Task<List<MyListing>> GetAllMyListingsAsync()
    {
        var filter = Builders<MyListing>.Filter.Ne(l => l.Disabled, true);
        return await _myListingsCollection.Find(filter)
            .SortByDescending(l => l.ScrapedAt)
            .ToListAsync();
    }

    public async Task<MyListing?> GetMyListingByIdAsync(string id)
    {
        var filter = Builders<MyListing>.Filter.Eq(l => l.Id, id);
        return await _myListingsCollection.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<List<MyListing>> GetListingsByIdsAsync(IEnumerable<string> ids)
    {
        var filter = Builders<MyListing>.Filter.In(l => l.Id, ids);
        return await _myListingsCollection.Find(filter).ToListAsync();
    }

    // A listing document is mostly its description and a dozen-plus photo URLs. Lists
    // that only show a title, a price and a thumbnail read this cut-down shape instead:
    // no description, and only the first photo. Across the whole archive that is the
    // difference between a few hundred kilobytes and several megabytes off the database.
    private static readonly ProjectionDefinition<MyListing> ListingCardProjection =
        Builders<MyListing>.Projection
            .Exclude(l => l.Description)
            .Slice(l => l.Images, 1);

    /// <summary>Listings by id in the cut-down card shape (no description, first photo only).</summary>
    public async Task<Dictionary<string, MyListing>> GetListingCardsByIdsAsync(IEnumerable<string?> ids)
    {
        var idList = ids.Where(IsValidObjectId).Select(id => id!).Distinct().ToList();
        if (idList.Count == 0) return new Dictionary<string, MyListing>();

        var filter = Builders<MyListing>.Filter.In(l => l.Id, idList);
        var listings = await _myListingsCollection.Find(filter)
            .Project<MyListing>(ListingCardProjection)
            .ToListAsync();
        return listings.ToDictionary(l => l.Id!, l => l);
    }

    /// <summary>Every listing, sold ones included, in the cut-down card shape.</summary>
    public async Task<List<MyListing>> GetAllListingCardsForAdminAsync()
    {
        return await _myListingsCollection.Find(_ => true)
            .SortByDescending(l => l.ScrapedAt)
            .Project<MyListing>(ListingCardProjection)
            .ToListAsync();
    }

    public async Task<List<MyListing>> SearchMyListingsAsync(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return await GetAllMyListingsAsync();
        }

        var filterBuilder = Builders<MyListing>.Filter;
        var searchFilter = filterBuilder.Or(
            filterBuilder.Regex(l => l.ListingTitle, new MongoDB.Bson.BsonRegularExpression(System.Text.RegularExpressions.Regex.Escape(query.Trim()), "i")),
            filterBuilder.Regex(l => l.Description, new MongoDB.Bson.BsonRegularExpression(System.Text.RegularExpressions.Regex.Escape(query.Trim()), "i"))
        );
        var notDisabledFilter = filterBuilder.Ne(l => l.Disabled, true);
        var filter = filterBuilder.And(searchFilter, notDisabledFilter);

        return await _myListingsCollection.Find(filter)
            .SortByDescending(l => l.ScrapedAt)
            .ToListAsync();
    }

    public async Task<bool> UpdateMyListingAsync(string id, MyListing listing)
    {
        var filter = Builders<MyListing>.Filter.Eq(l => l.Id, id);
        var result = await _myListingsCollection.ReplaceOneAsync(filter, listing);
        return result.MatchedCount > 0;
    }

    public async Task<bool> DeleteMyListingAsync(string id)
    {
        var filter = Builders<MyListing>.Filter.Eq(l => l.Id, id);
        var result = await _myListingsCollection.DeleteOneAsync(filter);
        return result.DeletedCount > 0;
    }

    public async Task<bool> SetListingDisabledAsync(string id, bool disabled)
    {
        var filter = Builders<MyListing>.Filter.Eq(l => l.Id, id);
        var update = Builders<MyListing>.Update.Set(l => l.Disabled, disabled);
        var result = await _myListingsCollection.UpdateOneAsync(filter, update);
        return result.MatchedCount > 0;
    }

    /// <summary>
    /// The homepage hero shows one guitar, so featuring a listing clears the flag
    /// everywhere else first. Doing it in this order means a failure between the two
    /// writes leaves nothing featured rather than two competing for one slot.
    /// </summary>
    public async Task<bool> SetFeaturedListingAsync(string id)
    {
        await ClearFeaturedListingAsync();

        var filter = Builders<MyListing>.Filter.Eq(l => l.Id, id);
        var update = Builders<MyListing>.Update.Set(l => l.Featured, true);
        var result = await _myListingsCollection.UpdateOneAsync(filter, update);
        return result.MatchedCount > 0;
    }

    public async Task ClearFeaturedListingAsync()
    {
        var filter = Builders<MyListing>.Filter.Eq(l => l.Featured, true);
        var update = Builders<MyListing>.Update.Set(l => l.Featured, false);
        await _myListingsCollection.UpdateManyAsync(filter, update);
    }

    /// <summary>
    /// The featured guitar, or null when nothing is featured or the featured listing is
    /// no longer buyable. Disabled and pending listings are excluded here rather than
    /// cleared, so re-enabling a guitar restores it to the hero without re-picking it.
    /// </summary>
    public async Task<MyListing?> GetFeaturedListingAsync()
    {
        var filterBuilder = Builders<MyListing>.Filter;
        var filter = filterBuilder.And(
            filterBuilder.Eq(l => l.Featured, true),
            filterBuilder.Ne(l => l.Disabled, true),
            filterBuilder.Ne(l => l.Pending, true)
        );
        return await _myListingsCollection.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<bool> SetListingPendingAsync(string id, bool pending)
    {
        var filter = Builders<MyListing>.Filter.Eq(l => l.Id, id);
        var update = Builders<MyListing>.Update.Set(l => l.Pending, pending);
        var result = await _myListingsCollection.UpdateOneAsync(filter, update);
        return result.MatchedCount > 0;
    }

    public async Task<bool> UpdateListingPriceAsync(string id, decimal price)
    {
        var filter = Builders<MyListing>.Filter.Eq(l => l.Id, id);
        var update = Builders<MyListing>.Update.Set(l => l.Price, price);
        var result = await _myListingsCollection.UpdateOneAsync(filter, update);
        return result.MatchedCount > 0;
    }

    public async Task<List<MyListing>> GetAllListingsForAdminAsync()
    {
        return await _myListingsCollection.Find(_ => true)
            .SortByDescending(l => l.ScrapedAt)
            .ToListAsync();
    }

    /// <summary>Every listing scraped from one guest seller's Reverb account, live or disabled.</summary>
    public async Task<List<MyListing>> GetListingsBySellerAsync(string sellerId)
    {
        var filter = Builders<MyListing>.Filter.Eq(l => l.SellerId, sellerId);
        return await _myListingsCollection.Find(filter)
            .SortByDescending(l => l.ScrapedAt)
            .ToListAsync();
    }

    public async Task<List<MyListing>> GetAllSoldListingsAsync()
    {
        var filter = Builders<MyListing>.Filter.Eq(l => l.Disabled, true);
        return await _myListingsCollection.Find(filter)
            .SortByDescending(l => l.ScrapedAt)
            .ToListAsync();
    }

    public async Task<List<MyListing>> GetRecentSoldListingsAsync(int limit = 8)
    {
        var filter = Builders<MyListing>.Filter.Eq(l => l.Disabled, true);
        return await _myListingsCollection.Find(filter)
            .SortByDescending(l => l.ScrapedAt)
            .Limit(limit)
            .ToListAsync();
    }

    public async Task<bool> DisableListingsByIdsAsync(IEnumerable<string> ids)
    {
        var filter = Builders<MyListing>.Filter.In(l => l.Id, ids);
        var update = Builders<MyListing>.Update.Set(l => l.Disabled, true);
        var result = await _myListingsCollection.UpdateManyAsync(filter, update);
        return result.MatchedCount > 0;
    }

    public async Task<MyListing?> GetMyListingByReverbLinkAsync(string? reverbLink)
    {
        var normalizedLink = UrlHelper.NormalizeReverbLink(reverbLink);
        if (string.IsNullOrEmpty(normalizedLink)) return null;

        var filter = Builders<MyListing>.Filter.Eq(l => l.ReverbLink, normalizedLink);
        return await _myListingsCollection.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<long> DisableByReverbLinksAsync(IEnumerable<string> reverbLinks)
    {
        var linksList = reverbLinks
            .Select(l => UrlHelper.NormalizeReverbLink(l))
            .Where(l => l != null)
            .Cast<string>()
            .ToList();
        if (linksList.Count == 0) return 0;

        var filter = Builders<MyListing>.Filter.In(l => l.ReverbLink, linksList);
        var update = Builders<MyListing>.Update.Set(l => l.Disabled, true);
        var result = await _myListingsCollection.UpdateManyAsync(filter, update);

        _logger.LogInformation("Disabled {Count} listings by Reverb link", result.ModifiedCount);
        return result.ModifiedCount;
    }

    public async Task<Order> CreateOrderAsync(Order order)
    {
        order.Id = null;
        order.CreatedAt = DateTime.UtcNow;

        try
        {
            order.TrafficSource ??= await GetSourceForUserAsync(order.UserId, order.CreatedAt);
        }
        catch (Exception ex)
        {
            // Knowing where a buyer came from is a nicety; it must never cost an order.
            _logger.LogWarning(ex, "Could not work out the traffic source for an order");
        }

        await _ordersCollection.InsertOneAsync(order);
        var orderId = order.PaymentMethod == "paypal" ? order.PayPalOrderId : order.StripeSessionId;
        _logger.LogInformation("Created order with {PaymentMethod} ID: {OrderId}", order.PaymentMethod, orderId);
        return order;
    }

    public async Task<Order?> GetOrderBySessionIdAsync(string sessionId)
    {
        var filter = Builders<Order>.Filter.Eq(o => o.StripeSessionId, sessionId);
        return await _ordersCollection.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<Order?> GetOrderByIdAsync(string orderId)
    {
        var filter = Builders<Order>.Filter.Eq(o => o.Id, orderId);
        return await _ordersCollection.Find(filter).FirstOrDefaultAsync();
    }

    /// <summary>The most recent sale (not a deposit payment) that included this listing.</summary>
    public async Task<Order?> GetLatestSaleOrderForListingAsync(string listingId)
    {
        var filter = Builders<Order>.Filter.ElemMatch(o => o.Items, i => i.ListingId == listingId)
            & Builders<Order>.Filter.Ne(o => o.OrderType, OrderType.Deposit);
        return await _ordersCollection.Find(filter)
            .SortByDescending(o => o.CreatedAt)
            .FirstOrDefaultAsync();
    }

    public async Task<Order?> GetOrderByPayPalOrderIdAsync(string paypalOrderId)
    {
        var filter = Builders<Order>.Filter.Eq(o => o.PayPalOrderId, paypalOrderId);
        return await _ordersCollection.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<List<Order>> GetAllOrdersAsync()
    {
        return await _ordersCollection.Find(_ => true)
            .SortByDescending(o => o.CreatedAt)
            .ToListAsync();
    }

    public async Task<List<Order>> GetOrdersByUserIdAsync(string userId)
    {
        var filter = Builders<Order>.Filter.Eq(o => o.UserId, userId);
        return await _ordersCollection.Find(filter)
            .SortByDescending(o => o.CreatedAt)
            .ToListAsync();
    }

    public async Task<bool> UpdateOrderTrackingAsync(string orderId, string? carrier, string? trackingNumber)
    {
        var filter = Builders<Order>.Filter.Eq(o => o.Id, orderId);
        var updateBuilder = Builders<Order>.Update
            .Set(o => o.TrackingCarrier, carrier)
            .Set(o => o.TrackingNumber, trackingNumber);

        // If tracking is being added, update status to "shipped"
        if (!string.IsNullOrEmpty(carrier) && !string.IsNullOrEmpty(trackingNumber))
        {
            updateBuilder = updateBuilder.Set(o => o.Status, "shipped");
        }

        var result = await _ordersCollection.UpdateOneAsync(filter, updateBuilder);

        // Stamp the ship date the first time tracking lands. Guarded on the field still
        // being empty so correcting a mistyped tracking number keeps the original date.
        if (!string.IsNullOrEmpty(carrier) && !string.IsNullOrEmpty(trackingNumber))
        {
            await StampShippedAtAsync(orderId);
        }

        return result.ModifiedCount > 0;
    }

    /// <param name="deliveredAt">
    /// The carrier's own delivery timestamp when we have one. It overwrites a date set by
    /// hand, because the carrier is the better source; without it a delivery is stamped now.
    /// </param>
    /// <summary>
    /// Parks an order that was paid for but does not add up (underpaid, guitar already
    /// sold, store credit missing) so the shop looks at it before shipping.
    /// </summary>
    public async Task HoldOrderForReviewAsync(string orderId, string note)
    {
        var filter = Builders<Order>.Filter.Eq(o => o.Id, orderId);
        var update = Builders<Order>.Update
            .Set(o => o.Status, "pending")
            .Set(o => o.AdminNotes, note);
        await _ordersCollection.UpdateOneAsync(filter, update);
    }

    public async Task<bool> UpdateOrderStatusAsync(string orderId, string status, DateTime? deliveredAt = null)
    {
        var filter = Builders<Order>.Filter.Eq(o => o.Id, orderId);
        var update = Builders<Order>.Update.Set(o => o.Status, status);

        if (status.Equals("delivered", StringComparison.OrdinalIgnoreCase))
        {
            update = update.Set(o => o.DeliveredAt, deliveredAt ?? DateTime.UtcNow);
        }

        var result = await _ordersCollection.UpdateOneAsync(filter, update);

        // A package cannot arrive without having shipped, and orders marked delivered
        // straight from "completed" would otherwise leave a hole in the timeline.
        if (status.Equals("shipped", StringComparison.OrdinalIgnoreCase) ||
            status.Equals("delivered", StringComparison.OrdinalIgnoreCase))
        {
            await StampShippedAtAsync(orderId);
        }

        return result.ModifiedCount > 0;
    }

    /// <summary>
    /// Writes whatever buyer details the admin supplied on an account-less order. Null
    /// arguments leave the existing value alone, so a partial edit never blanks a field.
    /// </summary>
    public async Task<bool> UpdateOrderDetailsAsync(
        string orderId,
        string? buyerName,
        string? buyerEmail,
        string? buyerPhone,
        string? adminNotes,
        OrderShippingAddress? shippingAddress,
        bool clearNeedsDetails)
    {
        var filter = Builders<Order>.Filter.Eq(o => o.Id, orderId);
        var updates = new List<UpdateDefinition<Order>>();

        if (buyerName != null) updates.Add(Builders<Order>.Update.Set(o => o.BuyerName, buyerName));
        if (buyerEmail != null) updates.Add(Builders<Order>.Update.Set(o => o.GuestEmail, buyerEmail));
        if (buyerPhone != null) updates.Add(Builders<Order>.Update.Set(o => o.BuyerPhone, buyerPhone));
        if (adminNotes != null)
        {
            // An emptied notes box means "remove the note", not "keep the old one".
            updates.Add(adminNotes.Length == 0
                ? Builders<Order>.Update.Unset(o => o.AdminNotes)
                : Builders<Order>.Update.Set(o => o.AdminNotes, adminNotes));
        }
        if (shippingAddress != null) updates.Add(Builders<Order>.Update.Set(o => o.ShippingAddress, shippingAddress));
        if (clearNeedsDetails) updates.Add(Builders<Order>.Update.Unset(o => o.NeedsDetails));

        if (updates.Count == 0) return await _ordersCollection.Find(filter).AnyAsync();

        var result = await _ordersCollection.UpdateOneAsync(filter, Builders<Order>.Update.Combine(updates));
        return result.MatchedCount > 0;
    }

    /// <summary>Sets shipped_at to now, but only on an order that has no ship date yet.</summary>
    private async Task StampShippedAtAsync(string orderId)
    {
        var unstamped = Builders<Order>.Filter.And(
            Builders<Order>.Filter.Eq(o => o.Id, orderId),
            Builders<Order>.Filter.Eq(o => o.ShippedAt, null)
        );
        await _ordersCollection.UpdateOneAsync(
            unstamped,
            Builders<Order>.Update.Set(o => o.ShippedAt, DateTime.UtcNow));
    }

    /// <summary>
    /// Orders the delivery poller should still be asking the carrier about: shipped, with a
    /// tracking number, on the given carrier, and recent enough to be worth a call. A package
    /// that never reports delivered ages out instead of being retried hourly forever.
    /// </summary>
    public async Task<List<Order>> GetShippedOrdersAsync(string carrier, int maxAgeDays)
    {
        var cutoff = DateTime.UtcNow.AddDays(-Math.Abs(maxAgeDays));
        var b = Builders<Order>.Filter;

        // Orders predating shipped_at fall back to when they were placed.
        var recentEnough = b.Or(
            b.Gte(o => o.ShippedAt, cutoff),
            b.And(b.Eq(o => o.ShippedAt, null), b.Gte(o => o.CreatedAt, cutoff))
        );

        var filter = b.And(
            b.Eq(o => o.Status, "shipped"),
            b.Ne(o => o.TrackingNumber, null),
            b.Regex(o => o.TrackingCarrier, new MongoDB.Bson.BsonRegularExpression(
                $"^{System.Text.RegularExpressions.Regex.Escape(carrier)}$", "i")),
            recentEnough
        );

        return await _ordersCollection.Find(filter).ToListAsync();
    }

    public async Task<int> LinkGuestOrdersToUserAsync(string guestSessionId, string userId)
    {
        var filter = Builders<Order>.Filter.Eq(o => o.GuestSessionId, guestSessionId);
        var update = Builders<Order>.Update
            .Set(o => o.UserId, userId)
            .Set(o => o.GuestSessionId, null);

        var result = await _ordersCollection.UpdateManyAsync(filter, update);
        return (int)result.ModifiedCount;
    }

    public async Task<int> LinkGuestOrdersByEmailToUserAsync(string email, string userId)
    {
        // Find orders with matching guest email that don't already have a user_id
        var filter = Builders<Order>.Filter.And(
            Builders<Order>.Filter.Eq(o => o.GuestEmail, email),
            Builders<Order>.Filter.Eq(o => o.UserId, null)
        );
        var update = Builders<Order>.Update
            .Set(o => o.UserId, userId)
            .Set(o => o.GuestEmail, null);

        var result = await _ordersCollection.UpdateManyAsync(filter, update);
        return (int)result.ModifiedCount;
    }

    public async Task<(int duplicatesFound, int deleted)> CleanupDuplicateListingsAsync()
    {
        // Find all listings grouped by ReverbLink
        var allListings = await _myListingsCollection.Find(_ => true).ToListAsync();

        var grouped = allListings
            .Where(l => !string.IsNullOrEmpty(l.ReverbLink))
            .GroupBy(l => l.ReverbLink)
            .Where(g => g.Count() > 1)
            .ToList();

        var duplicatesFound = grouped.Sum(g => g.Count() - 1);
        var deletedCount = 0;

        foreach (var group in grouped)
        {
            // Keep the most recent (by ScrapedAt), delete others
            var toDelete = group
                .OrderByDescending(l => l.ScrapedAt)
                .Skip(1)
                .Select(l => l.Id)
                .Where(id => id != null)
                .ToList();

            if (toDelete.Count > 0)
            {
                var filter = Builders<MyListing>.Filter.In(l => l.Id, toDelete!);
                var result = await _myListingsCollection.DeleteManyAsync(filter);
                deletedCount += (int)result.DeletedCount;
            }
        }

        _logger.LogInformation("Duplicate cleanup: found {DuplicatesFound} duplicates, deleted {Deleted}", duplicatesFound, deletedCount);

        return (duplicatesFound, deletedCount);
    }

    public async Task<(int processed, int updated)> NormalizeExistingReverbLinksAsync()
    {
        var allListings = await _myListingsCollection.Find(_ => true).ToListAsync();
        var processed = 0;
        var updated = 0;

        foreach (var listing in allListings)
        {
            if (string.IsNullOrEmpty(listing.ReverbLink))
            {
                continue;
            }

            processed++;
            var normalized = UrlHelper.NormalizeReverbLink(listing.ReverbLink);

            if (normalized != listing.ReverbLink)
            {
                var filter = Builders<MyListing>.Filter.Eq(l => l.Id, listing.Id);
                var update = Builders<MyListing>.Update.Set(l => l.ReverbLink, normalized);
                await _myListingsCollection.UpdateOneAsync(filter, update);
                updated++;
            }
        }

        _logger.LogInformation("ReverbLink normalization: processed {Processed}, updated {Updated}", processed, updated);

        return (processed, updated);
    }

    public async Task<(List<Review> reviews, long totalCount)> GetReviewsAsync(
        string? search = null,
        DateTime? fromDate = null,
        DateTime? toDate = null,
        int page = 1,
        int pageSize = 20)
    {
        var filterBuilder = Builders<Review>.Filter;
        var filters = new List<FilterDefinition<Review>>();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var searchFilter = filterBuilder.Or(
                filterBuilder.Regex(r => r.GuitarName, new MongoDB.Bson.BsonRegularExpression(System.Text.RegularExpressions.Regex.Escape(search.Trim()), "i")),
                filterBuilder.Regex(r => r.ReviewerName, new MongoDB.Bson.BsonRegularExpression(System.Text.RegularExpressions.Regex.Escape(search.Trim()), "i"))
            );
            filters.Add(searchFilter);
        }

        if (fromDate.HasValue)
        {
            filters.Add(filterBuilder.Gte(r => r.ReviewDate, fromDate.Value));
        }

        if (toDate.HasValue)
        {
            filters.Add(filterBuilder.Lte(r => r.ReviewDate, toDate.Value));
        }

        var combinedFilter = filters.Count > 0
            ? filterBuilder.And(filters)
            : filterBuilder.Empty;

        var totalCount = await _reviewsCollection.CountDocumentsAsync(combinedFilter);

        var reviews = await _reviewsCollection.Find(combinedFilter)
            .SortByDescending(r => r.ReviewDate)
            .Skip((page - 1) * pageSize)
            .Limit(pageSize)
            .ToListAsync();

        return (reviews, totalCount);
    }

    public async Task<(long totalCount, long recentCount, double averageRating)> GetReviewStatsAsync(int recentDays = 30)
    {
        var totalCount = await _reviewsCollection.CountDocumentsAsync(_ => true);

        var recentDate = DateTime.UtcNow.AddDays(-recentDays);
        var recentFilter = Builders<Review>.Filter.Gte(r => r.ReviewDate, recentDate);
        var recentCount = await _reviewsCollection.CountDocumentsAsync(recentFilter);

        double averageRating = 0;
        if (totalCount > 0)
        {
            var avgResult = await _reviewsCollection.Aggregate()
                .Group(r => 1, g => new { Average = g.Average(r => r.Rating) })
                .FirstOrDefaultAsync();
            averageRating = avgResult?.Average ?? 0;
        }

        return (totalCount, recentCount, averageRating);
    }

    public async Task InsertReviewAsync(Review review)
    {
        review.Id = null;
        await _reviewsCollection.InsertOneAsync(review);
    }

    /// <summary>
    /// Every site review this customer has written, newest first. The review form uses it
    /// to show what they already said about whichever order they pick.
    /// </summary>
    public async Task<List<Review>> GetSiteReviewsByUserAsync(string userId)
    {
        var filterBuilder = Builders<Review>.Filter;
        var filter = filterBuilder.And(
            filterBuilder.Eq(r => r.UserId, userId),
            filterBuilder.Eq(r => r.Source, "site")
        );
        return await _reviewsCollection
            .Find(filter)
            .SortByDescending(r => r.ReviewDate)
            .ToListAsync();
    }

    /// <summary>
    /// Write a customer's review of one order. One review per order, matching how Reverb
    /// reviews work: submitting again for the same order edits it rather than stacking
    /// duplicates in the public list, while a different order gets its own review. The date
    /// moves to the edit so the review sorts by when it was actually written.
    /// </summary>
    public async Task<Review> UpsertSiteReviewAsync(
        string userId,
        string orderId,
        string guitarName,
        string reviewerName,
        int rating,
        string reviewText)
    {
        var filterBuilder = Builders<Review>.Filter;
        var existing = await _reviewsCollection.Find(filterBuilder.And(
            filterBuilder.Eq(r => r.UserId, userId),
            filterBuilder.Eq(r => r.OrderId, orderId),
            filterBuilder.Eq(r => r.Source, "site")
        )).FirstOrDefaultAsync();

        if (existing != null)
        {
            var update = Builders<Review>.Update
                .Set(r => r.Rating, rating)
                .Set(r => r.ReviewText, reviewText)
                .Set(r => r.ReviewerName, reviewerName)
                .Set(r => r.GuitarName, guitarName)
                .Set(r => r.ReviewDate, DateTime.UtcNow);

            await _reviewsCollection.UpdateOneAsync(r => r.Id == existing.Id, update);

            existing.Rating = rating;
            existing.ReviewText = reviewText;
            existing.ReviewerName = reviewerName;
            existing.GuitarName = guitarName;
            existing.ReviewDate = DateTime.UtcNow;
            return existing;
        }

        var review = new Review
        {
            UserId = userId,
            OrderId = orderId,
            Source = "site",
            GuitarName = guitarName,
            ReviewerName = reviewerName,
            Rating = rating,
            ReviewText = reviewText,
            ReviewDate = DateTime.UtcNow
        };
        await _reviewsCollection.InsertOneAsync(review);
        return review;
    }

    public async Task InsertManyReviewsAsync(IEnumerable<Review> reviews)
    {
        var reviewsList = reviews.ToList();
        foreach (var review in reviewsList)
        {
            review.Id = null;
        }
        await _reviewsCollection.InsertManyAsync(reviewsList);
    }

    /// <summary>
    /// Clear the scraped reviews ahead of a full rebuild from Reverb.
    ///
    /// Reviews written on the site are deliberately spared: Reverb is the source of truth
    /// for its own reviews, not for ours, and a rebuild that took them out would silently
    /// destroy customer-written content that exists nowhere else.
    /// </summary>
    public async Task<long> DeleteAllReviewsAsync()
    {
        var filter = Builders<Review>.Filter.Ne(r => r.Source, "site");
        var result = await _reviewsCollection.DeleteManyAsync(filter);
        return result.DeletedCount;
    }

    public async Task<long> DeleteManualReviewsAsync()
    {
        // Delete reviews that don't have a reverb_order_id (manually entered).
        // Customer reviews written on the site also lack one, but they are not stray data
        // to be tidied away — they are excluded explicitly.
        var filterBuilder = Builders<Review>.Filter;
        var filter = filterBuilder.And(
            filterBuilder.Or(
                filterBuilder.Eq(r => r.ReverbOrderId, null),
                filterBuilder.Eq(r => r.ReverbOrderId, "")
            ),
            filterBuilder.Ne(r => r.Source, "site")
        );
        var result = await _reviewsCollection.DeleteManyAsync(filter);
        return result.DeletedCount;
    }

    public async Task<long> InitializeOriginalPricesAsync()
    {
        // Set original_price = price for all listings where original_price is null
        var filter = Builders<MyListing>.Filter.Eq(l => l.OriginalPrice, null);
        var listings = await _myListingsCollection.Find(filter).ToListAsync();
        long updatedCount = 0;

        foreach (var listing in listings)
        {
            var updateDef = Builders<MyListing>.Update.Set(l => l.OriginalPrice, listing.Price);
            var result = await _myListingsCollection.UpdateOneAsync(
                Builders<MyListing>.Filter.Eq(l => l.Id, listing.Id),
                updateDef
            );
            if (result.ModifiedCount > 0) updatedCount++;
        }

        return updatedCount;
    }

    // User operations
    public async Task<User> CreateUserAsync(User user)
    {
        user.Id = null;
        user.CreatedAt = DateTime.UtcNow;

        await _usersCollection.InsertOneAsync(user);
        _logger.LogInformation("Created user: {Email}, IsGuest: {IsGuest}", user.Email ?? user.GuestSessionId, user.IsGuest);
        return user;
    }

    public async Task<User?> GetUserByIdAsync(string id)
    {
        var filter = Builders<User>.Filter.Eq(u => u.Id, id);
        return await _usersCollection.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<User?> GetUserByEmailAsync(string email)
    {
        var filter = Builders<User>.Filter.Eq(u => u.Email, email.ToLowerInvariant());
        return await _usersCollection.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<User?> GetUserByGuestSessionIdAsync(string guestSessionId)
    {
        var filter = Builders<User>.Filter.Eq(u => u.GuestSessionId, guestSessionId);
        return await _usersCollection.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<User?> GetAdminUserAsync()
    {
        var filter = Builders<User>.Filter.Eq(u => u.IsAdmin, true);
        return await _usersCollection.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<bool> UpdateUserAsync(string id, User user)
    {
        var filter = Builders<User>.Filter.Eq(u => u.Id, id);
        var result = await _usersCollection.ReplaceOneAsync(filter, user);
        return result.MatchedCount > 0;
    }

    public async Task<bool> UpdateUserPasswordAsync(string id, string passwordHash)
    {
        var filter = Builders<User>.Filter.Eq(u => u.Id, id);
        var update = Builders<User>.Update
            .Set(u => u.PasswordHash, passwordHash)
            // Tokens issued before now stop working: a reset signs every device out.
            .Set(u => u.PasswordChangedAt, DateTime.UtcNow);
        var result = await _usersCollection.UpdateOneAsync(filter, update);
        return result.MatchedCount > 0;
    }

    public async Task<bool> ConvertGuestToRegisteredAsync(string id, string email, string passwordHash, string fullName)
    {
        var filter = Builders<User>.Filter.Eq(u => u.Id, id);
        var update = Builders<User>.Update
            .Set(u => u.Email, email.ToLowerInvariant())
            .Set(u => u.PasswordHash, passwordHash)
            .Set(u => u.FullName, fullName)
            .Set(u => u.IsGuest, false)
            .Unset(u => u.GuestSessionId);
        var result = await _usersCollection.UpdateOneAsync(filter, update);
        return result.MatchedCount > 0;
    }

    // Favorites operations
    public async Task<Favorite> AddFavoriteAsync(string userId, string listingId)
    {
        var favorite = new Favorite
        {
            UserId = userId,
            ListingId = listingId,
            CreatedAt = DateTime.UtcNow
        };

        await _favoritesCollection.InsertOneAsync(favorite);
        _logger.LogInformation("Added favorite: User {UserId}, Listing {ListingId}", userId, listingId);
        return favorite;
    }

    public async Task<bool> RemoveFavoriteAsync(string userId, string listingId)
    {
        var filter = Builders<Favorite>.Filter.And(
            Builders<Favorite>.Filter.Eq(f => f.UserId, userId),
            Builders<Favorite>.Filter.Eq(f => f.ListingId, listingId)
        );
        var result = await _favoritesCollection.DeleteOneAsync(filter);
        if (result.DeletedCount > 0)
        {
            _logger.LogInformation("Removed favorite: User {UserId}, Listing {ListingId}", userId, listingId);
        }
        return result.DeletedCount > 0;
    }

    public async Task<List<Favorite>> GetUserFavoritesAsync(string userId)
    {
        var filter = Builders<Favorite>.Filter.Eq(f => f.UserId, userId);
        return await _favoritesCollection.Find(filter)
            .SortByDescending(f => f.CreatedAt)
            .ToListAsync();
    }

    public async Task<bool> IsFavoriteAsync(string userId, string listingId)
    {
        var filter = Builders<Favorite>.Filter.And(
            Builders<Favorite>.Filter.Eq(f => f.UserId, userId),
            Builders<Favorite>.Filter.Eq(f => f.ListingId, listingId)
        );
        return await _favoritesCollection.Find(filter).AnyAsync();
    }

    public async Task<List<string>> GetUserFavoriteListingIdsAsync(string userId)
    {
        var filter = Builders<Favorite>.Filter.Eq(f => f.UserId, userId);
        var favorites = await _favoritesCollection.Find(filter).ToListAsync();
        return favorites.Select(f => f.ListingId).ToList();
    }

    // User activity operations
    public async Task LogActivityAsync(string userId, string type, string description, string? listingId = null)
    {
        if (string.IsNullOrEmpty(userId)) return;

        try
        {
            var activity = new UserActivity
            {
                UserId = userId,
                Type = type,
                Description = description,
                ListingId = listingId,
                CreatedAt = DateTime.UtcNow
            };
            await _userActivitiesCollection.InsertOneAsync(activity);
        }
        catch (Exception ex)
        {
            // Activity logging must never break the main request
            _logger.LogWarning(ex, "Failed to log activity '{Type}' for user {UserId}", type, userId);
        }
    }

    public async Task<List<UserActivity>> GetUserActivityAsync(string userId, int limit = 100)
    {
        var filter = Builders<UserActivity>.Filter.Eq(a => a.UserId, userId);
        return await _userActivitiesCollection.Find(filter)
            .SortByDescending(a => a.CreatedAt)
            .Limit(limit)
            .ToListAsync();
    }

    /// <summary>
    /// Global, paginated, filterable activity feed for the admin dashboard.
    /// </summary>
    public async Task<(List<UserActivity> Items, long Total)> GetActivityFeedAsync(
        string? type, string? userId, bool descending, int page, int perPage, bool includeAdmin = false)
    {
        var builder = Builders<UserActivity>.Filter;
        var filter = builder.Empty;
        if (!string.IsNullOrWhiteSpace(type))
            filter &= builder.Eq(a => a.Type, type);
        if (!string.IsNullOrWhiteSpace(userId))
            filter &= builder.Eq(a => a.UserId, userId);

        // By default, hide activity from admin accounts so the owner isn't
        // wading through their own logs.
        if (!includeAdmin)
        {
            var adminIds = await _usersCollection
                .Find(Builders<User>.Filter.Eq(u => u.IsAdmin, true))
                .Project(u => u.Id!)
                .ToListAsync();
            if (adminIds.Count > 0)
                filter &= builder.Nin(a => a.UserId, adminIds);
        }

        var total = await _userActivitiesCollection.CountDocumentsAsync(filter);

        var sort = descending
            ? Builders<UserActivity>.Sort.Descending(a => a.CreatedAt)
            : Builders<UserActivity>.Sort.Ascending(a => a.CreatedAt);

        if (page < 1) page = 1;
        if (perPage < 1) perPage = 50;

        var items = await _userActivitiesCollection.Find(filter)
            .Sort(sort)
            .Skip((page - 1) * perPage)
            .Limit(perPage)
            .ToListAsync();

        return (items, total);
    }

    /// <summary>
    /// Logs an event unless the same user already has an identical one (same type and
    /// wording) since the start of today, UTC. For things a page does on every load or
    /// retry, such as viewing a guitar or re-checking a discount code, so the feed shows
    /// that it happened without a line per reload.
    /// </summary>
    public async Task LogActivityOncePerDayAsync(string userId, string type, string description, string? listingId = null)
    {
        if (string.IsNullOrEmpty(userId)) return;

        try
        {
            var builder = Builders<UserActivity>.Filter;
            var filter = builder.Eq(a => a.UserId, userId)
                & builder.Eq(a => a.Type, type)
                & builder.Eq(a => a.Description, description)
                & builder.Gte(a => a.CreatedAt, DateTime.UtcNow.Date);
            if (await _userActivitiesCollection.Find(filter).AnyAsync()) return;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to check activity '{Type}' for user {UserId}", type, userId);
            return; // when unsure, don't add a possible duplicate
        }

        await LogActivityAsync(userId, type, description, listingId);
    }

    // Listing view operations

    /// <summary>
    /// Counts a view unless this visitor already counted for this listing today.
    /// The unique index is the referee, so two simultaneous requests can't both count.
    /// </summary>
    /// <returns>True when the view was new and the total went up.</returns>
    public async Task<bool> RecordListingViewAsync(string listingId, string visitorKey)
    {
        try
        {
            await _listingViewMarksCollection.InsertOneAsync(new ListingViewMark
            {
                ListingId = listingId,
                Visitor = visitorKey,
                CreatedAt = DateTime.UtcNow
            });
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }

        await _listingViewCountsCollection.UpdateOneAsync(
            Builders<ListingViewCount>.Filter.Eq(c => c.ListingId, listingId),
            Builders<ListingViewCount>.Update.Inc(c => c.Count, 1L),
            new UpdateOptions { IsUpsert = true });

        var day = ViewAnalytics.DayKey(DateTime.UtcNow);
        await _listingViewDaysCollection.UpdateOneAsync(
            Builders<ListingViewDay>.Filter.Eq(d => d.Day, day)
                & Builders<ListingViewDay>.Filter.Eq(d => d.ListingId, listingId),
            Builders<ListingViewDay>.Update.Inc(d => d.Count, 1L),
            new UpdateOptions { IsUpsert = true });
        return true;
    }

    /// <summary>Per-listing daily view rows from <paramref name="fromDay"/> (yyyy-MM-dd) onward.</summary>
    public async Task<List<ListingViewDay>> GetListingViewDaysAsync(string fromDay)
    {
        return await _listingViewDaysCollection
            .Find(Builders<ListingViewDay>.Filter.Gte(d => d.Day, fromDay))
            .ToListAsync();
    }

    // Site visit (traffic source) operations

    /// <summary>
    /// Counts a visit from <paramref name="source"/> unless this visitor already counted
    /// for it today. A visit with no known source is only counted for a visitor who has
    /// not been counted at all today, so someone who arrived from TikTok and later opens
    /// the site in a new tab is not also counted as direct.
    /// </summary>
    /// <returns>True when the visit was new and the total went up.</returns>
    public async Task<bool> RecordSiteVisitAsync(string source, string visitorKey)
    {
        if (source == TrafficSources.Direct)
        {
            var seen = await _siteVisitMarksCollection
                .Find(Builders<SiteVisitMark>.Filter.Eq(m => m.Visitor, visitorKey))
                .Limit(1)
                .AnyAsync();
            if (seen) return false;
        }

        try
        {
            await _siteVisitMarksCollection.InsertOneAsync(new SiteVisitMark
            {
                Visitor = visitorKey,
                Source = source,
                CreatedAt = DateTime.UtcNow
            });
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }

        var day = ViewAnalytics.DayKey(DateTime.UtcNow);
        await _siteVisitDaysCollection.UpdateOneAsync(
            Builders<SiteVisitDay>.Filter.Eq(d => d.Day, day)
                & Builders<SiteVisitDay>.Filter.Eq(d => d.Source, source),
            Builders<SiteVisitDay>.Update.Inc(d => d.Count, 1L),
            new UpdateOptions { IsUpsert = true });
        return true;
    }

    /// <summary>Keeps one arrival from a named source so later sign-ups and orders can be traced to it.</summary>
    public async Task RecordSiteVisitTouchAsync(string source, string? visitorId, string? userId)
    {
        if (source == TrafficSources.Direct) return;
        if (visitorId == null && !IsValidObjectId(userId)) return;

        await _siteVisitTouchesCollection.InsertOneAsync(new SiteVisitTouch
        {
            Source = source,
            VisitorId = visitorId,
            UserId = IsValidObjectId(userId) ? userId : null,
            CreatedAt = DateTime.UtcNow
        });
    }

    /// <summary>This browser's arrivals now belong to this account (it signed in or registered).</summary>
    public async Task LinkSiteVisitorToUserAsync(string visitorId, string userId)
    {
        if (!IsValidObjectId(userId)) return;
        var b = Builders<SiteVisitTouch>.Filter;
        await _siteVisitTouchesCollection.UpdateManyAsync(
            b.Eq(t => t.VisitorId, visitorId) & b.Eq(t => t.UserId, null),
            Builders<SiteVisitTouch>.Update.Set(t => t.UserId, userId));
    }

    /// <summary>The source of this browser's latest arrival inside the attribution window, if any.</summary>
    public async Task<string?> GetSourceForVisitorAsync(string visitorId, DateTime utcNow)
    {
        var b = Builders<SiteVisitTouch>.Filter;
        var touch = await _siteVisitTouchesCollection
            .Find(b.Eq(t => t.VisitorId, visitorId) & b.Gte(t => t.CreatedAt, TrafficSources.WindowStart(utcNow)))
            .SortByDescending(t => t.CreatedAt)
            .FirstOrDefaultAsync();
        return touch?.Source;
    }

    /// <summary>
    /// Where this customer came from, as of <paramref name="utcNow"/>: their latest
    /// arrival inside the attribution window, else the source their account was created from.
    /// </summary>
    public async Task<string?> GetSourceForUserAsync(string? userId, DateTime utcNow)
    {
        if (!IsValidObjectId(userId)) return null;

        var b = Builders<SiteVisitTouch>.Filter;
        var touch = await _siteVisitTouchesCollection
            .Find(b.Eq(t => t.UserId, userId) & b.Gte(t => t.CreatedAt, TrafficSources.WindowStart(utcNow)))
            .SortByDescending(t => t.CreatedAt)
            .FirstOrDefaultAsync();
        if (touch != null) return touch.Source;

        var user = await GetUserByIdAsync(userId!);
        return user?.SignupSource;
    }

    public async Task SetUserSignupSourceAsync(string userId, string source)
    {
        await _usersCollection.UpdateOneAsync(
            Builders<User>.Filter.Eq(u => u.Id, userId),
            Builders<User>.Update.Set(u => u.SignupSource, source));
    }

    /// <summary>Arrivals from <paramref name="source"/> since <paramref name="fromUtc"/>, newest first.</summary>
    public async Task<List<SiteVisitTouch>> GetSiteVisitTouchesAsync(string source, DateTime fromUtc, int limit)
    {
        var b = Builders<SiteVisitTouch>.Filter;
        return await _siteVisitTouchesCollection
            .Find(b.Eq(t => t.Source, source) & b.Gte(t => t.CreatedAt, fromUtc))
            .SortByDescending(t => t.CreatedAt)
            .Limit(limit)
            .ToListAsync();
    }

    /// <summary>Accounts created since <paramref name="fromUtc"/> whose source is known, newest first.</summary>
    public async Task<List<User>> GetUsersWithSignupSourceAsync(DateTime fromUtc)
    {
        var b = Builders<User>.Filter;
        return await _usersCollection
            .Find(b.Ne(u => u.SignupSource, null) & b.Gte(u => u.CreatedAt, fromUtc))
            .SortByDescending(u => u.CreatedAt)
            .ToListAsync();
    }

    /// <summary>Orders placed since <paramref name="fromUtc"/> whose buyer's source is known, newest first.</summary>
    public async Task<List<Order>> GetOrdersWithSourceAsync(DateTime fromUtc)
    {
        var b = Builders<Order>.Filter;
        return await _ordersCollection
            .Find(b.Ne(o => o.TrafficSource, null) & b.Gte(o => o.CreatedAt, fromUtc))
            .SortByDescending(o => o.CreatedAt)
            .ToListAsync();
    }

    /// <summary>Per-source daily visit rows from <paramref name="fromDay"/> (yyyy-MM-dd) onward.</summary>
    public async Task<List<SiteVisitDay>> GetSiteVisitDaysAsync(string fromDay)
    {
        return await _siteVisitDaysCollection
            .Find(Builders<SiteVisitDay>.Filter.Gte(d => d.Day, fromDay))
            .ToListAsync();
    }

    public async Task<Dictionary<string, long>> GetListingViewCountsAsync()
    {
        var counts = await _listingViewCountsCollection.Find(Builders<ListingViewCount>.Filter.Empty).ToListAsync();
        return counts.ToDictionary(c => c.ListingId, c => c.Count);
    }

    /// <summary>How many customers have each listing favorited, keyed by listing id.</summary>
    public async Task<Dictionary<string, int>> GetWatcherCountsAsync()
    {
        var groups = await _favoritesCollection.Aggregate()
            .Group(f => f.ListingId, g => new { ListingId = g.Key, Count = g.Count() })
            .ToListAsync();
        return groups.ToDictionary(g => g.ListingId, g => g.Count);
    }

    public async Task<List<User>> GetUsersByIdsAsync(IEnumerable<string?> ids)
    {
        var idList = ids.Where(IsValidObjectId).Select(id => id!).Distinct().ToList();
        if (idList.Count == 0) return new List<User>();
        var filter = Builders<User>.Filter.In(u => u.Id, idList);
        return await _usersCollection.Find(filter).ToListAsync();
    }

    // Offers operations
    public async Task<Offer> CreateOfferAsync(Offer offer)
    {
        offer.Id = null;
        offer.CreatedAt = DateTime.UtcNow;
        offer.UpdatedAt = DateTime.UtcNow;

        await _offersCollection.InsertOneAsync(offer);
        _logger.LogInformation("Created offer: Buyer {BuyerId}, Listing {ListingId}, Amount {Amount}",
            offer.BuyerId, offer.ListingId, offer.InitialOfferAmount);
        return offer;
    }

    public async Task<Offer?> GetOfferByIdAsync(string offerId)
    {
        var filter = Builders<Offer>.Filter.Eq(o => o.Id, offerId);
        return await _offersCollection.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<List<Offer>> GetOffersByBuyerAsync(string buyerId)
    {
        var filter = Builders<Offer>.Filter.Eq(o => o.BuyerId, buyerId);
        return await _offersCollection.Find(filter)
            .SortByDescending(o => o.UpdatedAt)
            .ToListAsync();
    }

    public async Task<List<Offer>> GetOffersByListingAsync(string listingId)
    {
        var filter = Builders<Offer>.Filter.Eq(o => o.ListingId, listingId);
        return await _offersCollection.Find(filter)
            .SortByDescending(o => o.UpdatedAt)
            .ToListAsync();
    }

    public async Task<List<Offer>> GetOffersByListingsAsync(IEnumerable<string> listingIds)
    {
        var filter = Builders<Offer>.Filter.In(o => o.ListingId, listingIds);
        return await _offersCollection.Find(filter)
            .SortByDescending(o => o.UpdatedAt)
            .ToListAsync();
    }

    public async Task<List<Offer>> GetOffersByStatusAsync(string status)
    {
        var filter = Builders<Offer>.Filter.Eq(o => o.Status, status);
        return await _offersCollection.Find(filter)
            .SortByDescending(o => o.UpdatedAt)
            .ToListAsync();
    }

    public async Task<bool> UpdateOfferStatusAsync(string offerId, string status)
    {
        var filter = Builders<Offer>.Filter.Eq(o => o.Id, offerId);
        var update = Builders<Offer>.Update
            .Set(o => o.Status, status)
            .Set(o => o.UpdatedAt, DateTime.UtcNow);
        var result = await _offersCollection.UpdateOneAsync(filter, update);
        return result.MatchedCount > 0;
    }

    public async Task<bool> UpdateOfferCounterAsync(string offerId, decimal counterAmount)
    {
        var filter = Builders<Offer>.Filter.Eq(o => o.Id, offerId);
        var update = Builders<Offer>.Update
            .Set(o => o.CounterOfferAmount, counterAmount)
            .Set(o => o.Status, OfferStatus.Countered)
            .Set(o => o.UpdatedAt, DateTime.UtcNow);
        var result = await _offersCollection.UpdateOneAsync(filter, update);
        return result.MatchedCount > 0;
    }

    public async Task<bool> AcceptCounterOfferAsync(string offerId)
    {
        var offer = await GetOfferByIdAsync(offerId);
        if (offer == null || offer.CounterOfferAmount == null) return false;

        var filter = Builders<Offer>.Filter.Eq(o => o.Id, offerId);
        var update = Builders<Offer>.Update
            .Set(o => o.CurrentOfferAmount, offer.CounterOfferAmount.Value)
            .Set(o => o.Status, OfferStatus.Accepted)
            .Set(o => o.UpdatedAt, DateTime.UtcNow);
        var result = await _offersCollection.UpdateOneAsync(filter, update);
        return result.MatchedCount > 0;
    }

    public async Task<bool> AddOfferMessageAsync(string offerId, OfferMessage message)
    {
        message.CreatedAt = DateTime.UtcNow;
        var filter = Builders<Offer>.Filter.Eq(o => o.Id, offerId);
        var update = Builders<Offer>.Update
            .Push(o => o.Messages, message)
            .Set(o => o.UpdatedAt, DateTime.UtcNow);
        var result = await _offersCollection.UpdateOneAsync(filter, update);
        return result.MatchedCount > 0;
    }

    /// <summary>
    /// Reject all other offers on a listing when one is accepted
    /// </summary>
    public async Task<List<Offer>> RejectOtherOffersOnListingAsync(string listingId, string acceptedOfferId)
    {
        // Find all pending or countered offers on this listing (excluding the accepted one)
        var filter = Builders<Offer>.Filter.And(
            Builders<Offer>.Filter.Eq(o => o.ListingId, listingId),
            Builders<Offer>.Filter.Ne(o => o.Id, acceptedOfferId),
            Builders<Offer>.Filter.In(o => o.Status, new[] { OfferStatus.Pending, OfferStatus.Countered })
        );

        var offersToReject = await _offersCollection.Find(filter).ToListAsync();

        foreach (var offer in offersToReject)
        {
            // Update status to rejected
            var updateFilter = Builders<Offer>.Filter.Eq(o => o.Id, offer.Id);
            var update = Builders<Offer>.Update
                .Set(o => o.Status, OfferStatus.Rejected)
                .Set(o => o.UpdatedAt, DateTime.UtcNow)
                .Push(o => o.Messages, new OfferMessage
                {
                    SenderId = null,
                    MessageText = "This offer was automatically rejected because another offer was accepted",
                    CreatedAt = DateTime.UtcNow,
                    IsSystemMessage = true
                });
            await _offersCollection.UpdateOneAsync(updateFilter, update);
            _logger.LogInformation("Auto-rejected offer {OfferId} because offer {AcceptedOfferId} was accepted", offer.Id, acceptedOfferId);
        }

        return offersToReject;
    }

    /// <summary>
    /// Reject all active offers on multiple listings when items are purchased via checkout
    /// </summary>
    public async Task<List<Offer>> RejectAllOffersOnListingsAsync(IEnumerable<string> listingIds)
    {
        var listingIdList = listingIds.ToList();
        _logger.LogInformation("RejectAllOffersOnListingsAsync called with listing IDs: {ListingIds}", string.Join(", ", listingIdList));

        if (listingIdList.Count == 0) return new List<Offer>();

        // Find all pending or countered offers on these listings
        var filter = Builders<Offer>.Filter.And(
            Builders<Offer>.Filter.In(o => o.ListingId, listingIdList),
            Builders<Offer>.Filter.In(o => o.Status, new[] { OfferStatus.Pending, OfferStatus.Countered })
        );

        var offersToReject = await _offersCollection.Find(filter).ToListAsync();
        _logger.LogInformation("Found {Count} offers to reject for listings: {ListingIds}", offersToReject.Count, string.Join(", ", listingIdList));

        foreach (var offer in offersToReject)
        {
            var updateFilter = Builders<Offer>.Filter.Eq(o => o.Id, offer.Id);
            var update = Builders<Offer>.Update
                .Set(o => o.Status, OfferStatus.Rejected)
                .Set(o => o.UpdatedAt, DateTime.UtcNow)
                .Push(o => o.Messages, new OfferMessage
                {
                    SenderId = null,
                    MessageText = "This offer was automatically declined because the item was purchased",
                    CreatedAt = DateTime.UtcNow,
                    IsSystemMessage = true
                });
            await _offersCollection.UpdateOneAsync(updateFilter, update);
            _logger.LogInformation("Auto-rejected offer {OfferId} on listing {ListingId} due to checkout purchase", offer.Id, offer.ListingId);
        }

        return offersToReject;
    }

    /// <summary>
    /// Reject all active conversation-based offers on multiple listings when items are purchased via checkout
    /// </summary>
    public async Task<List<Conversation>> RejectAllConversationOffersOnListingsAsync(IEnumerable<string> listingIds, string? excludeConversationId = null)
    {
        var listingIdList = listingIds.ToList();
        _logger.LogInformation("RejectAllConversationOffersOnListingsAsync called with listing IDs: {ListingIds}, excluding: {ExcludeId}", string.Join(", ", listingIdList), excludeConversationId ?? "none");

        if (listingIdList.Count == 0) return new List<Conversation>();

        // Find all conversations with active offers on these listings
        var filterBuilder = Builders<Conversation>.Filter;
        var filter = filterBuilder.And(
            filterBuilder.In(c => c.ListingId, listingIdList),
            filterBuilder.Eq(c => c.OfferStatus, "active")
        );

        // Exclude a specific conversation if provided (e.g., the one being accepted)
        if (!string.IsNullOrEmpty(excludeConversationId))
        {
            filter = filterBuilder.And(filter, filterBuilder.Ne(c => c.Id, excludeConversationId));
        }

        var conversationsToReject = await _conversationsCollection.Find(filter).ToListAsync();
        _logger.LogInformation("Found {Count} conversation offers to reject for listings: {ListingIds}", conversationsToReject.Count, string.Join(", ", listingIdList));

        foreach (var conversation in conversationsToReject)
        {
            var updateFilter = Builders<Conversation>.Filter.Eq(c => c.Id, conversation.Id);
            var update = Builders<Conversation>.Update
                .Set(c => c.OfferStatus, "declined")
                .Set(c => c.PendingActionBy, null)
                .Set(c => c.OfferExpiresAt, null);
            await _conversationsCollection.UpdateOneAsync(updateFilter, update);

            // Add a system message to the conversation
            var systemMessage = new Message
            {
                ConversationId = conversation.Id!,
                SenderId = null,
                RecipientId = conversation.ActiveOfferBy,
                ListingId = conversation.ListingId,
                MessageText = "This offer was automatically declined because the item was purchased.",
                Type = "decline",
                IsRead = false
            };
            await _messagesCollection.InsertOneAsync(systemMessage);

            _logger.LogInformation("Auto-rejected conversation offer {ConversationId} on listing {ListingId} due to checkout purchase", conversation.Id, conversation.ListingId);
        }

        return conversationsToReject;
    }

    public async Task<Offer?> GetActiveOfferByBuyerAndListingAsync(string buyerId, string listingId)
    {
        var filter = Builders<Offer>.Filter.And(
            Builders<Offer>.Filter.Eq(o => o.BuyerId, buyerId),
            Builders<Offer>.Filter.Eq(o => o.ListingId, listingId),
            Builders<Offer>.Filter.In(o => o.Status, new[] { OfferStatus.Pending, OfferStatus.Countered })
        );
        return await _offersCollection.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<List<Offer>> GetAllOffersAsync(string? status = null)
    {
        var filter = string.IsNullOrEmpty(status)
            ? Builders<Offer>.Filter.Empty
            : Builders<Offer>.Filter.Eq(o => o.Status, status);
        return await _offersCollection.Find(filter)
            .SortByDescending(o => o.UpdatedAt)
            .ToListAsync();
    }

    // Conversation operations
    public async Task<Conversation> CreateConversationAsync(Conversation conversation)
    {
        conversation.Id = null;
        conversation.CreatedAt = DateTime.UtcNow;

        await _conversationsCollection.InsertOneAsync(conversation);
        _logger.LogInformation("Created conversation between participants: {Participants}",
            string.Join(", ", conversation.ParticipantIds));
        return conversation;
    }

    public async Task<Conversation?> GetConversationByIdAsync(string conversationId)
    {
        var filter = Builders<Conversation>.Filter.Eq(c => c.Id, conversationId);
        return await _conversationsCollection.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<List<Conversation>> GetConversationsByUserAsync(string userId)
    {
        var filter = Builders<Conversation>.Filter.AnyEq(c => c.ParticipantIds, userId);
        return await _conversationsCollection.Find(filter)
            .SortByDescending(c => c.LastMessageAt)
            .ToListAsync();
    }

    /// <summary>Conversations about any of the given listings, newest activity first.</summary>
    public async Task<List<Conversation>> GetConversationsByListingIdsAsync(IEnumerable<string> listingIds)
    {
        var ids = listingIds.ToList();
        if (ids.Count == 0) return new List<Conversation>();

        var filter = Builders<Conversation>.Filter.In(c => c.ListingId, ids);
        return await _conversationsCollection.Find(filter)
            .SortByDescending(c => c.LastMessageAt)
            .ToListAsync();
    }

    public async Task MarkConversationReadBySellerAsync(string conversationId)
    {
        await _conversationsCollection.UpdateOneAsync(
            Builders<Conversation>.Filter.Eq(c => c.Id, conversationId),
            Builders<Conversation>.Update.Set(c => c.SellerLastReadAt, DateTime.UtcNow));
    }

    /// <summary>
    /// Messages in a conversation the guest seller has not seen: anything written by someone
    /// else since they last opened it.
    /// </summary>
    public async Task<int> CountUnreadForSellerAsync(Conversation conversation, string sellerId)
    {
        var filter = Builders<Message>.Filter.And(
            Builders<Message>.Filter.Eq(m => m.ConversationId, conversation.Id),
            Builders<Message>.Filter.Ne(m => m.SenderId, sellerId));
        if (conversation.SellerLastReadAt.HasValue)
        {
            filter &= Builders<Message>.Filter.Gt(m => m.CreatedAt, conversation.SellerLastReadAt.Value);
        }
        return (int)await _messagesCollection.CountDocumentsAsync(filter);
    }

    public async Task<Conversation?> GetConversationByParticipantsAsync(string userId1, string userId2, string? listingId = null)
    {
        var participantFilter = Builders<Conversation>.Filter.And(
            Builders<Conversation>.Filter.AnyEq(c => c.ParticipantIds, userId1),
            Builders<Conversation>.Filter.AnyEq(c => c.ParticipantIds, userId2)
        );

        if (listingId != null)
        {
            var listingFilter = Builders<Conversation>.Filter.Eq(c => c.ListingId, listingId);
            var combinedFilter = Builders<Conversation>.Filter.And(participantFilter, listingFilter);
            return await _conversationsCollection.Find(combinedFilter).FirstOrDefaultAsync();
        }

        // No listing given (a general message, or the owner writing to a customer). This
        // has always reused whatever conversation the two already have. Prefer one that is
        // not about a guitar, and never reuse one about a guest seller's guitar: that seller
        // can read the thread, and this message was not meant for them.
        var existing = await _conversationsCollection.Find(participantFilter).ToListAsync();
        var general = existing.FirstOrDefault(c => c.ListingId == null);
        if (general != null) return general;

        var aboutListings = existing.Where(c => c.ListingId != null).ToList();
        if (aboutListings.Count == 0) return null;

        var sellerListingIds = (await GetListingsByIdsAsync(aboutListings.Select(c => c.ListingId!)))
            .Where(l => !string.IsNullOrEmpty(l.SellerId))
            .Select(l => l.Id!)
            .ToHashSet();
        return aboutListings.FirstOrDefault(c => !sellerListingIds.Contains(c.ListingId!));
    }

    public async Task<bool> UpdateConversationLastMessageAsync(string conversationId, string lastMessage)
    {
        var filter = Builders<Conversation>.Filter.Eq(c => c.Id, conversationId);
        var update = Builders<Conversation>.Update
            .Set(c => c.LastMessage, lastMessage)
            .Set(c => c.LastMessageAt, DateTime.UtcNow);
        var result = await _conversationsCollection.UpdateOneAsync(filter, update);
        return result.MatchedCount > 0;
    }

    public async Task UpdateConversationOfferStateAsync(
        string conversationId,
        decimal? activeOfferAmount,
        string? activeOfferBy,
        string? pendingActionBy,
        DateTime? offerExpiresAt,
        string? offerStatus,
        decimal? acceptedAmount = null)
    {
        var update = Builders<Conversation>.Update
            .Set(c => c.ActiveOfferAmount, activeOfferAmount)
            .Set(c => c.ActiveOfferBy, activeOfferBy)
            .Set(c => c.PendingActionBy, pendingActionBy)
            .Set(c => c.OfferExpiresAt, offerExpiresAt)
            .Set(c => c.OfferStatus, offerStatus)
            .Set(c => c.AcceptedAmount, acceptedAmount);

        await _conversationsCollection.UpdateOneAsync(
            c => c.Id == conversationId,
            update);
    }

    public async Task<List<Conversation>> GetConversationsWithOffersAsync(string? status = null)
    {
        var filter = Builders<Conversation>.Filter.Ne(c => c.OfferStatus, null);
        if (status != null)
        {
            filter = Builders<Conversation>.Filter.Eq(c => c.OfferStatus, status);
        }
        return await _conversationsCollection
            .Find(filter)
            .SortByDescending(c => c.LastMessageAt)
            .ToListAsync();
    }

    public async Task<List<Conversation>> GetConversationsWithExpiredOffersAsync()
    {
        var filter = Builders<Conversation>.Filter.And(
            Builders<Conversation>.Filter.Eq(c => c.OfferStatus, "active"),
            Builders<Conversation>.Filter.Lt(c => c.OfferExpiresAt, DateTime.UtcNow)
        );
        return await _conversationsCollection.Find(filter).ToListAsync();
    }

    // Message operations
    public async Task<Message> CreateMessageAsync(Message message)
    {
        message.Id = null;
        message.CreatedAt = DateTime.UtcNow;
        message.IsRead = false;

        await _messagesCollection.InsertOneAsync(message);
        _logger.LogInformation("Created message from {SenderId} to {RecipientId}",
            message.SenderId, message.RecipientId);
        return message;
    }

    public async Task<Message?> GetMessageByIdAsync(string messageId)
    {
        var filter = Builders<Message>.Filter.Eq(m => m.Id, messageId);
        return await _messagesCollection.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<List<Message>> GetMessagesByConversationAsync(string conversationId, int limit = 50)
    {
        var filter = Builders<Message>.Filter.Eq(m => m.ConversationId, conversationId);
        // A counter writes two messages back to back ("countered" then the new offer) and
        // they can land in the same millisecond. Break the tie by id, which increases in
        // insert order, so the thread never shows them swapped.
        return await _messagesCollection.Find(filter)
            .SortByDescending(m => m.CreatedAt)
            .ThenByDescending(m => m.Id)
            .Limit(limit)
            .ToListAsync();
    }

    /// <summary>
    /// Rewrites a message's text in place. If it is the newest message in its
    /// conversation the inbox preview follows, without bumping LastMessageAt.
    /// </summary>
    public async Task UpdateMessageTextAsync(Message message, string newText)
    {
        await _messagesCollection.UpdateOneAsync(
            Builders<Message>.Filter.Eq(m => m.Id, message.Id),
            Builders<Message>.Update.Set(m => m.MessageText, newText));

        var newest = await _messagesCollection
            .Find(Builders<Message>.Filter.Eq(m => m.ConversationId, message.ConversationId))
            .SortByDescending(m => m.CreatedAt)
            .Limit(1)
            .FirstOrDefaultAsync();

        if (newest?.Id == message.Id)
        {
            var preview = newText.Length > 50 ? newText.Substring(0, 47) + "..." : newText;
            await _conversationsCollection.UpdateOneAsync(
                Builders<Conversation>.Filter.Eq(c => c.Id, message.ConversationId),
                Builders<Conversation>.Update.Set(c => c.LastMessage, preview));
        }
    }

    /// <summary>
    /// Removes a message for good. If it was the newest in its conversation, the inbox
    /// preview and its time fall back to the message before it, so the conversation
    /// sorts and reads as if the deleted one was never sent.
    /// </summary>
    public async Task DeleteMessageAsync(Message message)
    {
        var inConversation = Builders<Message>.Filter.Eq(m => m.ConversationId, message.ConversationId);

        var newestBefore = await _messagesCollection.Find(inConversation)
            .SortByDescending(m => m.CreatedAt)
            .ThenByDescending(m => m.Id)
            .Limit(1)
            .FirstOrDefaultAsync();

        await _messagesCollection.DeleteOneAsync(Builders<Message>.Filter.Eq(m => m.Id, message.Id));

        if (newestBefore?.Id != message.Id) return;

        var newest = await _messagesCollection.Find(inConversation)
            .SortByDescending(m => m.CreatedAt)
            .ThenByDescending(m => m.Id)
            .Limit(1)
            .FirstOrDefaultAsync();

        string? preview = null;
        if (newest != null)
        {
            preview = !string.IsNullOrEmpty(newest.MessageText)
                ? (newest.MessageText.Length > 50 ? newest.MessageText.Substring(0, 47) + "..." : newest.MessageText)
                : (newest.ImageUrls?.Count > 0 ? $"[{newest.ImageUrls.Count} image(s)]" : "");
        }

        await _conversationsCollection.UpdateOneAsync(
            Builders<Conversation>.Filter.Eq(c => c.Id, message.ConversationId),
            Builders<Conversation>.Update
                .Set(c => c.LastMessage, preview)
                .Set(c => c.LastMessageAt, newest?.CreatedAt));
    }

    public async Task<bool> MarkMessageAsReadAsync(string messageId)
    {
        var filter = Builders<Message>.Filter.Eq(m => m.Id, messageId);
        var update = Builders<Message>.Update.Set(m => m.IsRead, true);
        var result = await _messagesCollection.UpdateOneAsync(filter, update);
        return result.MatchedCount > 0;
    }

    public async Task<long> MarkConversationMessagesAsReadAsync(string conversationId, string userId)
    {
        var filter = Builders<Message>.Filter.And(
            Builders<Message>.Filter.Eq(m => m.ConversationId, conversationId),
            Builders<Message>.Filter.Eq(m => m.RecipientId, userId),
            Builders<Message>.Filter.Eq(m => m.IsRead, false)
        );
        var update = Builders<Message>.Update.Set(m => m.IsRead, true);
        var result = await _messagesCollection.UpdateManyAsync(filter, update);
        return result.ModifiedCount;
    }

    /// <summary>Unread messages addressed to the user, counted per conversation in one query.</summary>
    public async Task<Dictionary<string, int>> GetUnreadCountsByConversationAsync(string userId)
    {
        var filter = Builders<Message>.Filter.And(
            Builders<Message>.Filter.Eq(m => m.RecipientId, userId),
            Builders<Message>.Filter.Eq(m => m.IsRead, false)
        );
        var conversationIds = await _messagesCollection.Find(filter)
            .Project(m => m.ConversationId)
            .ToListAsync();
        return conversationIds.GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());
    }

    public async Task<long> GetUnreadMessageCountAsync(string userId)
    {
        var filter = Builders<Message>.Filter.And(
            Builders<Message>.Filter.Eq(m => m.RecipientId, userId),
            Builders<Message>.Filter.Eq(m => m.IsRead, false)
        );
        return await _messagesCollection.CountDocumentsAsync(filter);
    }

    /// <summary>Conversations whose offer is still waiting on an answer.</summary>
    public async Task<long> CountActiveOffersAsync()
    {
        var filter = Builders<Conversation>.Filter.Eq(c => c.OfferStatus, "active");
        return await _conversationsCollection.CountDocumentsAsync(filter);
    }

    // ---- Merch (print-on-demand, fulfilled by Printful) ----

    /// <summary>Products shoppers can buy, in the order they were first added.</summary>
    public async Task<List<MerchProduct>> GetActiveMerchProductsAsync() =>
        await _merchProductsCollection.Find(p => p.Active).SortBy(p => p.CreatedAt).ToListAsync();

    /// <summary>Every product, hidden ones included, for the admin.</summary>
    public async Task<List<MerchProduct>> GetAllMerchProductsAsync() =>
        await _merchProductsCollection.Find(_ => true).SortBy(p => p.CreatedAt).ToListAsync();

    public async Task<MerchProduct?> GetMerchProductByIdAsync(string id)
    {
        if (!ObjectId.TryParse(id, out _)) return null;
        return await _merchProductsCollection.Find(p => p.Id == id).FirstOrDefaultAsync();
    }

    /// <summary>The products that hold any of these Printful variants.</summary>
    public async Task<List<MerchProduct>> GetMerchProductsByVariantIdsAsync(IEnumerable<long> syncVariantIds)
    {
        var ids = syncVariantIds.Distinct().ToList();
        if (ids.Count == 0) return new List<MerchProduct>();

        var filter = Builders<MerchProduct>.Filter.ElemMatch(
            p => p.Variants, v => ids.Contains(v.PrintfulSyncVariantId));
        return await _merchProductsCollection.Find(filter).ToListAsync();
    }

    /// <summary>
    /// Writes what Printful says about a product: its name, picture and variants. A
    /// product seen for the first time is created hidden; one already here keeps its
    /// visibility and its description. Returns true when the product was new.
    /// </summary>
    public async Task<bool> UpsertMerchProductFromPrintfulAsync(
        long printfulProductId, string name, string? thumbnailUrl, List<MerchVariant> variants)
    {
        var now = DateTime.UtcNow;
        var update = Builders<MerchProduct>.Update
            .Set(p => p.Name, name)
            .Set(p => p.ThumbnailUrl, thumbnailUrl)
            .Set(p => p.Variants, variants)
            .Set(p => p.SyncedAt, now)
            .SetOnInsert(p => p.Active, false)
            .SetOnInsert(p => p.CreatedAt, now);

        var result = await _merchProductsCollection.UpdateOneAsync(
            p => p.PrintfulProductId == printfulProductId, update, new UpdateOptions { IsUpsert = true });
        return result.UpsertedId != null;
    }

    /// <summary>
    /// Hides products that are no longer in the Printful store, so nothing can be bought
    /// that Printful would refuse to make. Returns how many were hidden.
    /// </summary>
    public async Task<long> DeactivateMerchProductsNotInAsync(IEnumerable<long> printfulProductIds)
    {
        var keep = printfulProductIds.ToList();
        var filter = Builders<MerchProduct>.Filter.Nin(p => p.PrintfulProductId, keep)
            & Builders<MerchProduct>.Filter.Eq(p => p.Active, true);
        var result = await _merchProductsCollection.UpdateManyAsync(
            filter, Builders<MerchProduct>.Update.Set(p => p.Active, false));
        return result.ModifiedCount;
    }

    /// <summary>The admin's edits to a product. A null argument leaves that field alone.</summary>
    public async Task<bool> UpdateMerchProductAsync(
        string id, bool? active, string? description, decimal? compareAtPrice = null)
    {
        if (!ObjectId.TryParse(id, out _)) return false;

        var updates = new List<UpdateDefinition<MerchProduct>>();
        if (active.HasValue) updates.Add(Builders<MerchProduct>.Update.Set(p => p.Active, active.Value));
        if (description != null)
        {
            var trimmed = description.Trim();
            updates.Add(Builders<MerchProduct>.Update.Set(p => p.Description, trimmed.Length == 0 ? null : trimmed));
        }
        if (compareAtPrice.HasValue)
        {
            // Zero means "no regular price": the field is removed rather than stored as 0.
            updates.Add(compareAtPrice.Value > 0
                ? Builders<MerchProduct>.Update.Set(p => p.CompareAtPrice, compareAtPrice.Value)
                : Builders<MerchProduct>.Update.Unset(p => p.CompareAtPrice));
        }
        if (updates.Count == 0) return true;

        var result = await _merchProductsCollection.UpdateOneAsync(
            p => p.Id == id, Builders<MerchProduct>.Update.Combine(updates));
        return result.MatchedCount > 0;
    }

    /// <summary>Merch orders, newest first.</summary>
    public async Task<List<Order>> GetMerchOrdersAsync() =>
        await _ordersCollection.Find(o => o.OrderType == OrderType.Merch)
            .SortByDescending(o => o.CreatedAt)
            .ToListAsync();

    /// <summary>Merch orders Printful is still working on, recent enough to be worth asking about.</summary>
    public async Task<List<Order>> GetOpenPrintfulOrdersAsync(int maxAgeDays)
    {
        var cutoff = DateTime.UtcNow.AddDays(-Math.Abs(maxAgeDays));
        var open = new[]
        {
            PrintfulStatus.Draft, PrintfulStatus.Pending, PrintfulStatus.InProcess,
            PrintfulStatus.OnHold, PrintfulStatus.Partial
        };
        var b = Builders<Order>.Filter;
        var filter = b.Eq(o => o.OrderType, OrderType.Merch)
            & b.Gte(o => o.CreatedAt, cutoff)
            & b.In("printful.status", open);
        return await _ordersCollection.Find(filter).ToListAsync();
    }

    /// <summary>
    /// Takes the right to send an order to Printful. Only one caller wins while the order
    /// is waiting to be sent (or a previous attempt failed), so the success page, the
    /// Stripe webhook and an admin's retry cannot each send it.
    /// </summary>
    public async Task<bool> ClaimPrintfulSubmissionAsync(string orderId)
    {
        // An attempt that has sat "submitting" for minutes died part-way (a restart, a
        // crash); it may be taken over rather than leaving the order stuck for good.
        var stale = DateTime.UtcNow.AddMinutes(-5);
        var b = Builders<Order>.Filter;
        var filter = b.Eq(o => o.Id, orderId)
            & b.Or(
                b.In("printful.status", new[] { PrintfulStatus.NotSubmitted, PrintfulStatus.SubmitFailed }),
                b.Eq("printful.status", PrintfulStatus.Submitting) & b.Lt("printful.updated_at", stale));
        var update = Builders<Order>.Update
            .Set("printful.status", PrintfulStatus.Submitting)
            .Set("printful.updated_at", DateTime.UtcNow)
            .Unset("printful.error");
        var result = await _ordersCollection.UpdateOneAsync(filter, update);
        return result.ModifiedCount > 0;
    }

    /// <summary>Replaces what the order knows about its Printful side.</summary>
    public async Task SetOrderPrintfulAsync(string orderId, PrintfulFulfillment printful)
    {
        printful.UpdatedAt = DateTime.UtcNow;
        await _ordersCollection.UpdateOneAsync(
            o => o.Id == orderId, Builders<Order>.Update.Set(o => o.Printful, printful));
    }

    public async Task<long> CountOrdersAsync() =>
        await _ordersCollection.EstimatedDocumentCountAsync();

    // PendingCartItem operations
    public async Task<PendingCartItem> CreatePendingCartItemAsync(PendingCartItem item)
    {
        item.Id = null;
        item.CreatedAt = DateTime.UtcNow;

        await _pendingCartItemsCollection.InsertOneAsync(item);
        _logger.LogInformation("Created pending cart item: User {UserId}, Listing {ListingId}, Offer {OfferId}",
            item.UserId, item.ListingId, item.OfferId);
        return item;
    }

    public async Task<List<PendingCartItem>> GetPendingCartItemsByUserAsync(string userId)
    {
        var filter = Builders<PendingCartItem>.Filter.Eq(p => p.UserId, userId);
        return await _pendingCartItemsCollection.Find(filter)
            .SortByDescending(p => p.CreatedAt)
            .ToListAsync();
    }

    public async Task<PendingCartItem?> GetPendingCartItemByIdAsync(string id)
    {
        var filter = Builders<PendingCartItem>.Filter.Eq(p => p.Id, id);
        return await _pendingCartItemsCollection.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<bool> DeletePendingCartItemAsync(string id)
    {
        var filter = Builders<PendingCartItem>.Filter.Eq(p => p.Id, id);
        var result = await _pendingCartItemsCollection.DeleteOneAsync(filter);
        if (result.DeletedCount > 0)
        {
            _logger.LogInformation("Deleted pending cart item: {Id}", id);
        }
        return result.DeletedCount > 0;
    }

    public async Task<bool> DeletePendingCartItemByListingAsync(string listingId)
    {
        // Delete all pending cart items for this listing (item was purchased)
        var filter = Builders<PendingCartItem>.Filter.Eq(p => p.ListingId, listingId);
        var result = await _pendingCartItemsCollection.DeleteManyAsync(filter);
        if (result.DeletedCount > 0)
        {
            _logger.LogInformation("Deleted {Count} pending cart item(s) for listing: {ListingId}", result.DeletedCount, listingId);
        }
        return result.DeletedCount > 0;
    }

    public async Task<bool> DeletePendingCartItemByUserAndListingAsync(string userId, string listingId)
    {
        var filter = Builders<PendingCartItem>.Filter.And(
            Builders<PendingCartItem>.Filter.Eq(p => p.UserId, userId),
            Builders<PendingCartItem>.Filter.Eq(p => p.ListingId, listingId)
        );
        var result = await _pendingCartItemsCollection.DeleteManyAsync(filter);
        if (result.DeletedCount > 0)
        {
            _logger.LogInformation("Deleted {Count} pending cart item(s) for user {UserId}, listing: {ListingId}", result.DeletedCount, userId, listingId);
        }
        return result.DeletedCount > 0;
    }

    public async Task<List<PendingCartItem>> GetAllPendingCartItemsAsync()
    {
        return await _pendingCartItemsCollection.Find(_ => true)
            .SortByDescending(p => p.CreatedAt)
            .ToListAsync();
    }

    public async Task<List<PendingCartItem>> GetPendingCartItemsByListingIdsAsync(List<string> listingIds)
    {
        var filter = Builders<PendingCartItem>.Filter.In(p => p.ListingId, listingIds);
        return await _pendingCartItemsCollection.Find(filter).ToListAsync();
    }

    public async Task<List<PendingCartItem>> GetPendingCartItemsByUserAndListingIdsAsync(string userId, List<string> listingIds)
    {
        var filter = Builders<PendingCartItem>.Filter.And(
            Builders<PendingCartItem>.Filter.Eq(p => p.UserId, userId),
            Builders<PendingCartItem>.Filter.In(p => p.ListingId, listingIds)
        );
        return await _pendingCartItemsCollection.Find(filter).ToListAsync();
    }

    // ---------------- Reservation operations ----------------

    /// <summary>
    /// Inserts a reservation. The unique partial index on (listing_id, status) makes this
    /// throw on a duplicate active reservation, which is how the two-admins-at-once race
    /// is resolved -- the loser gets a clean failure rather than a second active hold.
    /// </summary>
    public async Task<Reservation> CreateReservationAsync(Reservation reservation)
    {
        reservation.Id = null;
        reservation.CreatedAt = DateTime.UtcNow;
        reservation.UpdatedAt = DateTime.UtcNow;

        await _reservationsCollection.InsertOneAsync(reservation);
        _logger.LogInformation(
            "Created reservation {Id}: listing {ListingId}, user {UserId}, type {Type}, agreed {Price:C}",
            reservation.Id, reservation.ListingId, reservation.UserId ?? "(unassigned)",
            reservation.Type, reservation.AgreedPrice);
        return reservation;
    }

    public async Task<Reservation?> GetReservationByIdAsync(string id)
    {
        if (!IsValidObjectId(id)) return null;
        var filter = Builders<Reservation>.Filter.Eq(r => r.Id, id);
        return await _reservationsCollection.Find(filter).FirstOrDefaultAsync();
    }

    /// <summary>The one reservation currently holding this listing, if any.</summary>
    public async Task<Reservation?> GetActiveReservationByListingAsync(string listingId)
    {
        if (!IsValidObjectId(listingId)) return null;
        var filter = Builders<Reservation>.Filter.And(
            Builders<Reservation>.Filter.Eq(r => r.ListingId, listingId),
            Builders<Reservation>.Filter.In(r => r.Status, ReservationStatus.Active)
        );
        return await _reservationsCollection.Find(filter).FirstOrDefaultAsync();
    }

    /// <summary>Batch lookup of active reservations, keyed by listing id. Used on checkout paths.</summary>
    public async Task<Dictionary<string, Reservation>> GetActiveReservationsByListingIdsAsync(IEnumerable<string> listingIds)
    {
        var ids = listingIds.Where(IsValidObjectId).Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<string, Reservation>();

        var filter = Builders<Reservation>.Filter.And(
            Builders<Reservation>.Filter.In(r => r.ListingId, ids),
            Builders<Reservation>.Filter.In(r => r.Status, ReservationStatus.Active)
        );
        var results = await _reservationsCollection.Find(filter).ToListAsync();
        return results
            .GroupBy(r => r.ListingId)
            .ToDictionary(g => g.Key, g => g.First());
    }

    public async Task<List<Reservation>> GetReservationsByUserAsync(string userId, bool activeOnly = true)
    {
        if (!IsValidObjectId(userId)) return new List<Reservation>();
        var builder = Builders<Reservation>.Filter;
        var filter = builder.Eq(r => r.UserId, userId);
        if (activeOnly)
        {
            filter = builder.And(filter, builder.In(r => r.Status, ReservationStatus.Active));
        }
        return await _reservationsCollection.Find(filter)
            .SortByDescending(r => r.CreatedAt)
            .ToListAsync();
    }

    /// <summary>
    /// Admin list. Sorted by expiration ascending so the ones about to lapse are on top;
    /// reservations with no expiry sort last.
    /// </summary>
    public async Task<List<Reservation>> GetReservationsForAdminAsync(
        string? status = null, string? type = null, bool activeOnly = true)
    {
        var builder = Builders<Reservation>.Filter;
        var filter = builder.Empty;

        if (!string.IsNullOrEmpty(status))
        {
            filter = builder.And(filter, builder.Eq(r => r.Status, status));
        }
        else if (activeOnly)
        {
            filter = builder.And(filter, builder.In(r => r.Status, ReservationStatus.Active));
        }

        if (!string.IsNullOrEmpty(type))
        {
            filter = builder.And(filter, builder.Eq(r => r.Type, type));
        }

        var results = await _reservationsCollection.Find(filter).ToListAsync();

        return results
            .OrderBy(r => r.ExpiresAt ?? DateTime.MaxValue)
            .ThenByDescending(r => r.CreatedAt)
            .ToList();
    }

    public async Task<bool> ReplaceReservationAsync(Reservation reservation)
    {
        if (string.IsNullOrEmpty(reservation.Id)) return false;
        reservation.UpdatedAt = DateTime.UtcNow;

        var filter = Builders<Reservation>.Filter.Eq(r => r.Id, reservation.Id);
        var result = await _reservationsCollection.ReplaceOneAsync(filter, reservation);
        return result.MatchedCount > 0;
    }

    /// <summary>
    /// Reservations that have run past their expiry and are still active. The expiration
    /// job treats Pending and DepositPaid very differently -- see ReservationExpirationService.
    /// </summary>
    public async Task<List<Reservation>> GetExpiredActiveReservationsAsync()
    {
        var now = DateTime.UtcNow;
        var filter = Builders<Reservation>.Filter.And(
            Builders<Reservation>.Filter.In(r => r.Status, ReservationStatus.Active),
            Builders<Reservation>.Filter.Ne(r => r.ExpiresAt, null),
            Builders<Reservation>.Filter.Lte(r => r.ExpiresAt, now)
        );
        return await _reservationsCollection.Find(filter).ToListAsync();
    }

    /// <summary>
    /// Active reservations expiring inside the given window that have not yet had a
    /// "expiring soon" warning sent. Used for both the customer warning and the admin digest.
    /// </summary>
    public async Task<List<Reservation>> GetReservationsExpiringWithinAsync(
        TimeSpan window, bool onlyUnnotified = true)
    {
        var now = DateTime.UtcNow;
        var cutoff = now.Add(window);

        var builder = Builders<Reservation>.Filter;
        var filter = builder.And(
            builder.In(r => r.Status, ReservationStatus.Active),
            builder.Ne(r => r.ExpiresAt, null),
            builder.Gt(r => r.ExpiresAt, now),
            builder.Lte(r => r.ExpiresAt, cutoff)
        );

        if (onlyUnnotified)
        {
            filter = builder.And(filter, builder.Eq(r => r.ExpiringSoonNotifiedAt, null));
        }

        return await _reservationsCollection.Find(filter)
            .SortBy(r => r.ExpiresAt)
            .ToListAsync();
    }

    /// <summary>Reservations flagged for admin attention (expired with a deposit, over-credited, orphaned user).</summary>
    public async Task<List<Reservation>> GetReservationsNeedingReviewAsync()
    {
        var filter = Builders<Reservation>.Filter.Eq(r => r.NeedsReview, true);
        return await _reservationsCollection.Find(filter)
            .SortByDescending(r => r.UpdatedAt)
            .ToListAsync();
    }

    public async Task<bool> FlagReservationForReviewAsync(string id, string reason)
    {
        var filter = Builders<Reservation>.Filter.Eq(r => r.Id, id);
        var update = Builders<Reservation>.Update
            .Set(r => r.NeedsReview, true)
            .Set(r => r.NeedsReviewReason, reason)
            .Set(r => r.UpdatedAt, DateTime.UtcNow);
        var result = await _reservationsCollection.UpdateOneAsync(filter, update);
        if (result.MatchedCount > 0)
        {
            _logger.LogWarning("Reservation {Id} flagged for review: {Reason}", id, reason);
        }
        return result.MatchedCount > 0;
    }

    public async Task<bool> MarkReservationExpiringSoonNotifiedAsync(string id)
    {
        var filter = Builders<Reservation>.Filter.Eq(r => r.Id, id);
        var update = Builders<Reservation>.Update
            .Set(r => r.ExpiringSoonNotifiedAt, DateTime.UtcNow)
            .Set(r => r.UpdatedAt, DateTime.UtcNow);
        var result = await _reservationsCollection.UpdateOneAsync(filter, update);
        return result.MatchedCount > 0;
    }

    public async Task<bool> SetReservationStatusAsync(string id, string status)
    {
        var filter = Builders<Reservation>.Filter.Eq(r => r.Id, id);
        var update = Builders<Reservation>.Update
            .Set(r => r.Status, status)
            .Set(r => r.UpdatedAt, DateTime.UtcNow);

        if (status == ReservationStatus.Completed)
        {
            update = update.Set(r => r.CompletedAt, DateTime.UtcNow);
        }

        var result = await _reservationsCollection.UpdateOneAsync(filter, update);
        if (result.MatchedCount > 0)
        {
            _logger.LogInformation("Reservation {Id} -> status {Status}", id, status);
        }
        return result.MatchedCount > 0;
    }

    /// <summary>
    /// Legacy listings flagged with the old MyListing.Pending boolean. Read only by the
    /// one-time migration that turns them into unassigned Trade-In reservations.
    /// </summary>
    public async Task<List<MyListing>> GetLegacyPendingListingsAsync()
    {
        var filter = Builders<MyListing>.Filter.Eq(l => l.Pending, true);
        return await _myListingsCollection.Find(filter).ToListAsync();
    }

    /// <summary>Clears the legacy pending flag once a listing has a real reservation.</summary>
    public async Task<bool> ClearLegacyPendingFlagAsync(string listingId)
    {
        var filter = Builders<MyListing>.Filter.Eq(l => l.Id, listingId);
        var update = Builders<MyListing>.Update.Set(l => l.Pending, false);
        var result = await _myListingsCollection.UpdateOneAsync(filter, update);
        return result.MatchedCount > 0;
    }

    /// <summary>Total money currently held as deposits across all active reservations.</summary>
    public async Task<decimal> GetTotalDepositsHeldAsync()
    {
        var filter = Builders<Reservation>.Filter.Eq(r => r.Status, ReservationStatus.DepositPaid);
        var held = await _reservationsCollection.Find(filter).ToListAsync();
        return held.Sum(r => r.DepositPaidAmount);
    }

    private static bool IsValidObjectId(string? id) =>
        !string.IsNullOrWhiteSpace(id) && MongoDB.Bson.ObjectId.TryParse(id, out _);

    // PasswordResetToken operations
    public async Task<PasswordResetToken> CreatePasswordResetTokenAsync(string userId)
    {
        // Invalidate any existing tokens for this user
        var existingFilter = Builders<PasswordResetToken>.Filter.And(
            Builders<PasswordResetToken>.Filter.Eq(p => p.UserId, userId),
            Builders<PasswordResetToken>.Filter.Eq(p => p.Used, false)
        );
        var updateExisting = Builders<PasswordResetToken>.Update.Set(p => p.Used, true);
        await _passwordResetTokensCollection.UpdateManyAsync(existingFilter, updateExisting);

        var token = new PasswordResetToken
        {
            UserId = userId,
            Token = Guid.NewGuid().ToString("N"),
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddHours(1), // Token valid for 1 hour
            Used = false
        };

        await _passwordResetTokensCollection.InsertOneAsync(token);
        _logger.LogInformation("Created password reset token for user: {UserId}", userId);
        return token;
    }

    public async Task<PasswordResetToken?> GetPasswordResetTokenAsync(string token)
    {
        var filter = Builders<PasswordResetToken>.Filter.And(
            Builders<PasswordResetToken>.Filter.Eq(p => p.Token, token),
            Builders<PasswordResetToken>.Filter.Eq(p => p.Used, false),
            Builders<PasswordResetToken>.Filter.Gt(p => p.ExpiresAt, DateTime.UtcNow)
        );
        return await _passwordResetTokensCollection.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<bool> MarkPasswordResetTokenUsedAsync(string token)
    {
        var filter = Builders<PasswordResetToken>.Filter.Eq(p => p.Token, token);
        var update = Builders<PasswordResetToken>.Update.Set(p => p.Used, true);
        var result = await _passwordResetTokensCollection.UpdateOneAsync(filter, update);
        return result.MatchedCount > 0;
    }

    // EmailVerificationToken operations
    public async Task<EmailVerificationToken> CreateEmailVerificationTokenAsync(string userId)
    {
        // Invalidate any existing tokens for this user
        var existingFilter = Builders<EmailVerificationToken>.Filter.And(
            Builders<EmailVerificationToken>.Filter.Eq(e => e.UserId, userId),
            Builders<EmailVerificationToken>.Filter.Eq(e => e.Used, false)
        );
        var updateExisting = Builders<EmailVerificationToken>.Update.Set(e => e.Used, true);
        await _emailVerificationTokensCollection.UpdateManyAsync(existingFilter, updateExisting);

        var token = new EmailVerificationToken
        {
            UserId = userId,
            Token = Guid.NewGuid().ToString("N"),
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddHours(24), // Token valid for 24 hours
            Used = false
        };

        await _emailVerificationTokensCollection.InsertOneAsync(token);
        _logger.LogInformation("Created email verification token for user: {UserId}", userId);
        return token;
    }

    public async Task<EmailVerificationToken?> GetEmailVerificationTokenAsync(string token)
    {
        var filter = Builders<EmailVerificationToken>.Filter.And(
            Builders<EmailVerificationToken>.Filter.Eq(e => e.Token, token),
            Builders<EmailVerificationToken>.Filter.Eq(e => e.Used, false),
            Builders<EmailVerificationToken>.Filter.Gt(e => e.ExpiresAt, DateTime.UtcNow)
        );
        return await _emailVerificationTokensCollection.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<bool> MarkEmailVerificationTokenUsedAsync(string token)
    {
        var filter = Builders<EmailVerificationToken>.Filter.Eq(e => e.Token, token);
        var update = Builders<EmailVerificationToken>.Update.Set(e => e.Used, true);
        var result = await _emailVerificationTokensCollection.UpdateOneAsync(filter, update);
        return result.MatchedCount > 0;
    }

    public async Task<bool> SetUserEmailVerifiedAsync(string userId)
    {
        var filter = Builders<User>.Filter.Eq(u => u.Id, userId);
        var update = Builders<User>.Update.Set(u => u.EmailVerified, true);
        var result = await _usersCollection.UpdateOneAsync(filter, update);
        return result.MatchedCount > 0;
    }

    // Potential Buys operations

    private IMongoCollection<DealOffer> DealOffers =>
        _potentialBuysCollection.Database.GetCollection<DealOffer>("deal_offers");

    /// <summary>Listings still on Reverb that nobody has dismissed or bought.</summary>
    private static FilterDefinition<PotentialBuy> ActivePotentialBuyFilter()
    {
        var b = Builders<PotentialBuy>.Filter;
        return b.And(
            b.Eq(x => x.Dismissed, false),
            b.Eq(x => x.Purchased, false),
            b.Eq(x => x.SoldAt, null));
    }

    /// <summary>What the Deals list shows: active listings priced below the market.</summary>
    private static FilterDefinition<PotentialBuy> ActivePotentialBuyDealsFilter() =>
        Builders<PotentialBuy>.Filter.And(
            ActivePotentialBuyFilter(),
            Builders<PotentialBuy>.Filter.Eq(x => x.IsDeal, true));

    /// <summary>
    /// What the No Price Guide list shows: active listings Reverb has no market price for,
    /// so guitars that can't be compared against the market still get looked at.
    /// </summary>
    private static FilterDefinition<PotentialBuy> ActiveNoPriceGuideFilter() =>
        Builders<PotentialBuy>.Filter.And(
            ActivePotentialBuyFilter(),
            Builders<PotentialBuy>.Filter.Eq(x => x.HasPriceGuide, false));

    /// <summary>What the Priced list shows: active listings with a trusted sold price that aren't deals.</summary>
    private static FilterDefinition<PotentialBuy> ActivePricedFilter() =>
        Builders<PotentialBuy>.Filter.And(
            ActivePotentialBuyFilter(),
            Builders<PotentialBuy>.Filter.Eq(x => x.HasPriceGuide, true),
            Builders<PotentialBuy>.Filter.Eq(x => x.IsDeal, false));

    /// <summary>
    /// Listings first seen recently and not yet seen sold - the quick check re-reads
    /// these from Reverb to catch the ones that sell before anyone looks.
    /// </summary>
    public async Task<List<PotentialBuy>> GetPotentialBuysToWatchForSaleAsync(DateTime firstSeenSince, CancellationToken ct = default)
    {
        return await _potentialBuysCollection
            .Find(x => x.FirstSeenAt >= firstSeenSince && x.SoldAt == null && !x.Purchased)
            .ToListAsync(ct);
    }

    public async Task MarkPotentialBuySoldAsync(string id, DateTime soldAt, bool missedDeal, bool wasInDeals, CancellationToken ct = default)
    {
        var update = Builders<PotentialBuy>.Update
            .Set(x => x.SoldAt, soldAt)
            .Set(x => x.MissedDeal, missedDeal)
            .Set(x => x.WasInDeals, wasInDeals);
        await _potentialBuysCollection.UpdateOneAsync(x => x.Id == id, update, cancellationToken: ct);
    }

    public async Task<long> DeleteOldMissedDealsAsync(int olderThanDays, CancellationToken ct = default)
    {
        var cutoff = DateTime.UtcNow.AddDays(-olderThanDays);
        var result = await _potentialBuysCollection.DeleteManyAsync(x => x.MissedDeal && x.SoldAt < cutoff, ct);
        return result.DeletedCount;
    }

    public async Task<(List<PotentialBuy> Items, long TotalCount)> GetPotentialBuysAsync(
        string? status = null,
        string? sort = null,
        int page = 1,
        int perPage = 20,
        string? search = null,
        decimal? minPrice = null,
        decimal? maxPrice = null,
        int? maxSellerReviews = null,
        bool atOrBelowMedian = false,
        CancellationToken ct = default)
    {
        var filter = Builders<PotentialBuy>.Filter.Empty;

        switch (status?.ToLower())
        {
            case "deals":
                filter = ActivePotentialBuyDealsFilter();
                break;
            case "no-price-guide":
                filter = ActiveNoPriceGuideFilter();
                break;
            case "priced":
                filter = ActivePricedFilter();
                break;
            case "missed":
                filter = Builders<PotentialBuy>.Filter.Eq(x => x.MissedDeal, true);
                break;
            case "dismissed":
                filter = Builders<PotentialBuy>.Filter.Eq(x => x.Dismissed, true);
                break;
            case "purchased":
                filter = Builders<PotentialBuy>.Filter.Eq(x => x.Purchased, true);
                break;
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var regex = new MongoDB.Bson.BsonRegularExpression(
                System.Text.RegularExpressions.Regex.Escape(search.Trim()), "i");
            filter = Builders<PotentialBuy>.Filter.And(filter,
                Builders<PotentialBuy>.Filter.Regex(x => x.ListingTitle, regex));
        }

        // Price filters and sorts use the delivered total. Records saved before shipping
        // was tracked have no total yet, so they fall back to the listing price until
        // the next full sweep re-saves them.
        var b = Builders<PotentialBuy>.Filter;
        var noTotal = b.Eq(x => x.TotalPrice, null);

        if (minPrice.HasValue)
        {
            filter = b.And(filter, b.Or(
                b.Gte(x => x.TotalPrice, minPrice.Value),
                b.And(noTotal, b.Gte(x => x.Price, minPrice.Value))));
        }

        if (maxPrice.HasValue)
        {
            filter = b.And(filter, b.Or(
                b.Lte(x => x.TotalPrice, maxPrice.Value),
                b.And(noTotal, b.Lte(x => x.Price, maxPrice.Value))));
        }

        // Hides established shops; listings with no seller data yet stay visible
        if (maxSellerReviews.HasValue)
        {
            filter = b.And(filter, b.Or(
                b.Lte(x => x.SellerFeedbackCount, maxSellerReviews.Value),
                b.Eq(x => x.SellerFeedbackCount, null)));
        }

        // At or below the sold median only. A listing with no trusted median can't be
        // placed on either side of it, so it goes too.
        if (atOrBelowMedian)
        {
            filter = b.And(filter,
                b.Eq(x => x.HasPriceGuide, true),
                b.Gte(x => x.DiscountPercent, 0m));
        }

        var sortDef = sort?.ToLower() switch
        {
            "best-deal" => Builders<PotentialBuy>.Sort.Descending(x => x.DiscountPercent),
            "price-low" => Builders<PotentialBuy>.Sort.Ascending(x => x.TotalPrice).Ascending(x => x.Price),
            "price-high" => Builders<PotentialBuy>.Sort.Descending(x => x.TotalPrice).Descending(x => x.Price),
            "listed-newest" => Builders<PotentialBuy>.Sort.Descending(x => x.ListingCreatedAt).Descending(x => x.FirstSeenAt),
            "sold-newest" => Builders<PotentialBuy>.Sort.Descending(x => x.SoldAt),
            "newest" => Builders<PotentialBuy>.Sort.Descending(x => x.FirstSeenAt),
            "oldest" => Builders<PotentialBuy>.Sort.Ascending(x => x.FirstSeenAt),
            _ => Builders<PotentialBuy>.Sort.Descending(x => x.FirstSeenAt)
        };

        var totalCount = await _potentialBuysCollection.CountDocumentsAsync(filter, cancellationToken: ct);

        var items = await _potentialBuysCollection
            .Find(filter)
            .Sort(sortDef)
            .Skip((page - 1) * perPage)
            .Limit(perPage)
            .ToListAsync(ct);

        return (items, totalCount);
    }

    public async Task<PotentialBuyStats> GetPotentialBuyStatsAsync(CancellationToken ct = default)
    {
        var total = await _potentialBuysCollection.CountDocumentsAsync(_ => true, cancellationToken: ct);
        var deals = await _potentialBuysCollection.CountDocumentsAsync(
            ActivePotentialBuyDealsFilter(), cancellationToken: ct);
        var noPriceGuide = await _potentialBuysCollection.CountDocumentsAsync(
            ActiveNoPriceGuideFilter(), cancellationToken: ct);
        var priced = await _potentialBuysCollection.CountDocumentsAsync(
            ActivePricedFilter(), cancellationToken: ct);
        var lastChecked = await _potentialBuysCollection
            .Find(_ => true)
            .SortByDescending(x => x.LastCheckedAt)
            .Limit(1)
            .FirstOrDefaultAsync(ct);

        var weekAgo = DateTime.UtcNow.AddDays(-7);
        var monthAgo = DateTime.UtcNow.AddDays(-30);
        var missed7 = await _potentialBuysCollection.CountDocumentsAsync(
            x => x.MissedDeal && x.SoldAt >= weekAgo, cancellationToken: ct);
        var missed30 = await _potentialBuysCollection.CountDocumentsAsync(
            x => x.MissedDeal && x.SoldAt >= monthAgo, cancellationToken: ct);
        var missedInDeals30 = await _potentialBuysCollection.CountDocumentsAsync(
            x => x.MissedDeal && x.WasInDeals && x.SoldAt >= monthAgo, cancellationToken: ct);

        return new PotentialBuyStats
        {
            Total = (int)total,
            Deals = (int)deals,
            NoPriceGuide = (int)noPriceGuide,
            Priced = (int)priced,
            LastRunAt = lastChecked?.LastCheckedAt,
            MissedLast7Days = (int)missed7,
            MissedLast30Days = (int)missed30,
            MissedInDealsLast30Days = (int)missedInDeals30
        };
    }

    public async Task<bool> UpdatePotentialBuyDismissedAsync(string id, bool dismissed, CancellationToken ct = default)
    {
        var update = Builders<PotentialBuy>.Update.Set(x => x.Dismissed, dismissed);
        var result = await _potentialBuysCollection.UpdateOneAsync(
            x => x.Id == id, update, cancellationToken: ct);
        return result.ModifiedCount > 0;
    }

    public async Task<bool> UpdatePotentialBuyPurchasedAsync(string id, bool purchased, CancellationToken ct = default)
    {
        var update = Builders<PotentialBuy>.Update.Set(x => x.Purchased, purchased);
        var result = await _potentialBuysCollection.UpdateOneAsync(
            x => x.Id == id, update, cancellationToken: ct);
        return result.ModifiedCount > 0;
    }

    /// <summary>Records the offer sent to the seller from the deal finder.</summary>
    public async Task SetPotentialBuyOfferAsync(string id, decimal price, DateTime at, CancellationToken ct = default)
    {
        var update = Builders<PotentialBuy>.Update
            .Set(x => x.OfferedPrice, price)
            .Set(x => x.OfferedAt, at);
        await _potentialBuysCollection.UpdateOneAsync(x => x.Id == id, update, cancellationToken: ct);
    }

    /// <summary>Adds an offer to the permanent offer log the stats page reads.</summary>
    public async Task LogDealOfferAsync(DealOffer offer, CancellationToken ct = default)
    {
        await DealOffers.InsertOneAsync(offer, cancellationToken: ct);
    }

    /// <summary>
    /// Every offer sent from the deal finder, oldest first. Offers sent before the log
    /// existed are copied in from the potential buys that still carry one, so the history
    /// starts with whatever had not been cleaned up yet.
    /// </summary>
    public async Task<List<DealOffer>> GetDealOffersAsync(CancellationToken ct = default)
    {
        var logged = (await DealOffers.Distinct(x => x.ReverbListingId, FilterDefinition<DealOffer>.Empty, cancellationToken: ct)
            .ToListAsync(ct)).ToHashSet();
        var unlogged = (await _potentialBuysCollection
            .Find(x => x.OfferedAt != null && x.OfferedPrice != null)
            .ToListAsync(ct))
            .Where(x => !logged.Contains(x.ReverbListingId))
            .Select(x => DealOffer.From(x, x.OfferedPrice!.Value, x.OfferedAt!.Value))
            .ToList();
        if (unlogged.Count > 0)
        {
            await DealOffers.InsertManyAsync(unlogged, cancellationToken: ct);
            _logger.LogInformation("Copied {Count} earlier deal finder offers into the offer log", unlogged.Count);
        }

        return await DealOffers.Find(_ => true).SortBy(x => x.OfferedAt).ToListAsync(ct);
    }

    /// <summary>
    /// When each of the shop's own guitars went up for sale, sold ones included: the offer
    /// stats count a guitar as bought once it has been listed.
    /// </summary>
    public async Task<List<(DateTime At, string Title)>> GetShopListingDatesAsync(CancellationToken ct = default)
    {
        var rows = await _myListingsCollection
            .Find(x => x.SellerId == null)
            .Project(x => new { x.ListingTitle, x.ListedAt, x.ScrapedAt })
            .ToListAsync(ct);
        return rows.Select(r => (r.ListedAt ?? r.ScrapedAt, r.ListingTitle)).OrderBy(r => r.Item1).ToList();
    }

    public async Task<bool> DeletePotentialBuyAsync(string id, CancellationToken ct = default)
    {
        var result = await _potentialBuysCollection.DeleteOneAsync(x => x.Id == id, ct);
        return result.DeletedCount > 0;
    }

    /// <summary>
    /// Dismiss multiple potential buys by IDs.
    /// </summary>
    public async Task<long> DismissPotentialBuysByIdsAsync(List<string> ids, CancellationToken ct = default)
    {
        var filter = Builders<PotentialBuy>.Filter.In(x => x.Id, ids);
        var update = Builders<PotentialBuy>.Update.Set(x => x.Dismissed, true);
        var result = await _potentialBuysCollection.UpdateManyAsync(filter, update, cancellationToken: ct);
        return result.ModifiedCount;
    }

    /// <summary>
    /// Dismiss everything in the Deals list, or in the No Price Guide list when
    /// <paramref name="noPriceGuide"/> is set.
    /// </summary>
    public async Task<long> DismissAllActiveDealsAsync(bool noPriceGuide = false, CancellationToken ct = default)
    {
        var filter = noPriceGuide ? ActiveNoPriceGuideFilter() : ActivePotentialBuyDealsFilter();
        var update = Builders<PotentialBuy>.Update.Set(x => x.Dismissed, true);
        var result = await _potentialBuysCollection.UpdateManyAsync(filter, update, cancellationToken: ct);
        return result.ModifiedCount;
    }

    /// <summary>
    /// Delete old dismissed/purchased records to keep database size manageable.
    /// </summary>
    public async Task<long> DeleteOldResolvedPotentialBuysAsync(int olderThanDays, CancellationToken ct = default)
    {
        var cutoffDate = DateTime.UtcNow.AddDays(-olderThanDays);

        var filter = Builders<PotentialBuy>.Filter.And(
            Builders<PotentialBuy>.Filter.Lt(x => x.LastCheckedAt, cutoffDate),
            Builders<PotentialBuy>.Filter.Or(
                Builders<PotentialBuy>.Filter.Eq(x => x.Dismissed, true),
                Builders<PotentialBuy>.Filter.Eq(x => x.Purchased, true)
            )
        );

        var result = await _potentialBuysCollection.DeleteManyAsync(filter, ct);
        return result.DeletedCount;
    }

    /// <summary>
    /// Delete all dismissed records.
    /// </summary>
    public async Task<long> DeleteAllDismissedPotentialBuysAsync(CancellationToken ct = default)
    {
        var filter = Builders<PotentialBuy>.Filter.Eq(x => x.Dismissed, true);
        var result = await _potentialBuysCollection.DeleteManyAsync(filter, ct);
        return result.DeletedCount;
    }

    /// <summary>
    /// Delete all purchased records.
    /// </summary>
    public async Task<long> DeleteAllPurchasedPotentialBuysAsync(CancellationToken ct = default)
    {
        var filter = Builders<PotentialBuy>.Filter.Eq(x => x.Purchased, true);
        var result = await _potentialBuysCollection.DeleteManyAsync(filter, ct);
        return result.DeletedCount;
    }

    /// <summary>
    /// Delete all potential buys (full reset).
    /// </summary>
    public async Task<long> DeleteAllPotentialBuysAsync(CancellationToken ct = default)
    {
        // Keeps the missed-deal history; that ages out on its own via DeleteOldMissedDealsAsync
        var result = await _potentialBuysCollection.DeleteManyAsync(x => !x.MissedDeal, ct);
        return result.DeletedCount;
    }

    /// <summary>
    /// Get potential buy by Reverb listing ID.
    /// </summary>
    public async Task<PotentialBuy?> GetPotentialBuyByReverbListingIdAsync(long reverbListingId, CancellationToken ct = default)
    {
        return await _potentialBuysCollection
            .Find(x => x.ReverbListingId == reverbListingId)
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>
    /// Upsert a potential buy (insert or update based on Reverb listing ID).
    /// </summary>
    public async Task UpsertPotentialBuyAsync(PotentialBuy potentialBuy, CancellationToken ct = default)
    {
        var existing = await GetPotentialBuyByReverbListingIdAsync(potentialBuy.ReverbListingId, ct);

        if (existing != null)
        {
            potentialBuy.Id = existing.Id;
            potentialBuy.FirstSeenAt = existing.FirstSeenAt;
            potentialBuy.Dismissed = existing.Dismissed;
            potentialBuy.Purchased = existing.Purchased;
            potentialBuy.OfferedPrice = existing.OfferedPrice;
            potentialBuy.OfferedAt = existing.OfferedAt;
            // Records saved here come from Reverb search results, which only list live
            // guitars - so one we marked sold is back for sale (the sale fell through:
            // canceled order, unpaid offer). Drop the sold/missed state rather than
            // carrying it forward; a missed deal that never sold isn't one.
            if (existing.SoldAt != null)
            {
                _logger.LogInformation("Listing {Id} ({Title}) is live again after being marked sold - clearing missed-deal state",
                    existing.ReverbListingId, existing.ListingTitle);
            }
        }

        var filter = Builders<PotentialBuy>.Filter.Eq(x => x.ReverbListingId, potentialBuy.ReverbListingId);
        var options = new ReplaceOptions { IsUpsert = true };
        await _potentialBuysCollection.ReplaceOneAsync(filter, potentialBuy, options, ct);
    }

    /// <summary>
    /// Newest Reverb publish time across all potential buys - the incremental deal
    /// finder's watermark. Null when the collection is empty.
    /// </summary>
    public async Task<DateTime?> GetLatestPotentialBuyPublishedAtAsync(CancellationToken ct = default)
    {
        var latest = await _potentialBuysCollection
            .Find(x => x.ListingCreatedAt != null)
            .SortByDescending(x => x.ListingCreatedAt)
            .Limit(1)
            .FirstOrDefaultAsync(ct);

        return latest?.ListingCreatedAt;
    }

    /// <summary>
    /// Which of the given Reverb listing IDs already have a potential buy record.
    /// </summary>
    public async Task<HashSet<long>> GetExistingReverbListingIdsAsync(IEnumerable<long> reverbListingIds, CancellationToken ct = default)
    {
        var ids = reverbListingIds.Distinct().ToList();
        if (ids.Count == 0)
            return new HashSet<long>();

        var existing = await _potentialBuysCollection
            .Find(Builders<PotentialBuy>.Filter.In(x => x.ReverbListingId, ids))
            .Project(x => x.ReverbListingId)
            .ToListAsync(ct);

        return existing.ToHashSet();
    }

    /// <summary>Id, title and description of every listing not yet purchased, for the parts check.</summary>
    public async Task<List<(string Id, string Title, string? Description)>> GetPotentialBuyTextsAsync(CancellationToken ct = default)
    {
        var rows = await _potentialBuysCollection
            .Find(x => !x.Purchased)
            .Project(x => new { x.Id, x.ListingTitle, x.Description })
            .ToListAsync(ct);
        return rows.Select(r => (r.Id!, r.ListingTitle, r.Description)).ToList();
    }

    public async Task<long> DeletePotentialBuysByIdsAsync(IEnumerable<string> ids, CancellationToken ct = default)
    {
        var filter = Builders<PotentialBuy>.Filter.In(x => x.Id, ids);
        var result = await _potentialBuysCollection.DeleteManyAsync(filter, ct);
        return result.DeletedCount;
    }

    /// <summary>
    /// Delete listings that weren't seen in the current scrape run (no longer on Reverb).
    /// </summary>
    public async Task<long> DeleteStalePotentialBuysAsync(DateTime scraperRunStartTime, CancellationToken ct = default)
    {
        var filter = Builders<PotentialBuy>.Filter.And(
            Builders<PotentialBuy>.Filter.Lt(x => x.LastCheckedAt, scraperRunStartTime),
            Builders<PotentialBuy>.Filter.Eq(x => x.Dismissed, false),
            Builders<PotentialBuy>.Filter.Eq(x => x.Purchased, false),
            // Missed deals are sold, so a sweep never refreshes them - they're history, not stale
            Builders<PotentialBuy>.Filter.Eq(x => x.MissedDeal, false)
        );

        var result = await _potentialBuysCollection.DeleteManyAsync(filter, ct);
        return result.DeletedCount;
    }

    /// <summary>
    /// Get total count of potential buys.
    /// </summary>
    public async Task<long> GetPotentialBuysTotalCountAsync(CancellationToken ct = default)
    {
        return await _potentialBuysCollection.CountDocumentsAsync(_ => true, cancellationToken: ct);
    }

    // Sweetwater Potential Buys operations

    public async Task<(List<SweetwaterPotentialBuy> Items, long TotalCount)> GetSweetwaterPotentialBuysAsync(
        string? status = null,
        string? sort = null,
        int page = 1,
        int perPage = 20,
        string? search = null,
        decimal? minPrice = null,
        decimal? maxPrice = null,
        int? maxSellerListings = null,
        bool atOrBelowMedian = false,
        CancellationToken ct = default)
    {
        var filter = Builders<SweetwaterPotentialBuy>.Filter.Empty;

        switch (status?.ToLower())
        {
            case "deals":
                filter = Builders<SweetwaterPotentialBuy>.Filter.And(
                    Builders<SweetwaterPotentialBuy>.Filter.Eq(x => x.IsDeal, true),
                    Builders<SweetwaterPotentialBuy>.Filter.Eq(x => x.Dismissed, false),
                    Builders<SweetwaterPotentialBuy>.Filter.Eq(x => x.Purchased, false));
                break;
            case "no-price-guide":
                filter = Builders<SweetwaterPotentialBuy>.Filter.And(
                    Builders<SweetwaterPotentialBuy>.Filter.Eq(x => x.HasPriceGuide, false),
                    Builders<SweetwaterPotentialBuy>.Filter.Eq(x => x.Dismissed, false),
                    Builders<SweetwaterPotentialBuy>.Filter.Eq(x => x.Purchased, false));
                break;
            case "priced":
                filter = Builders<SweetwaterPotentialBuy>.Filter.And(
                    Builders<SweetwaterPotentialBuy>.Filter.Eq(x => x.HasPriceGuide, true),
                    Builders<SweetwaterPotentialBuy>.Filter.Eq(x => x.IsDeal, false),
                    Builders<SweetwaterPotentialBuy>.Filter.Eq(x => x.Dismissed, false),
                    Builders<SweetwaterPotentialBuy>.Filter.Eq(x => x.Purchased, false));
                break;
            case "dismissed":
                filter = Builders<SweetwaterPotentialBuy>.Filter.Eq(x => x.Dismissed, true);
                break;
            case "purchased":
                filter = Builders<SweetwaterPotentialBuy>.Filter.Eq(x => x.Purchased, true);
                break;
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var regex = new MongoDB.Bson.BsonRegularExpression(
                System.Text.RegularExpressions.Regex.Escape(search.Trim()), "i");
            filter = Builders<SweetwaterPotentialBuy>.Filter.And(filter,
                Builders<SweetwaterPotentialBuy>.Filter.Regex(x => x.ListingTitle, regex));
        }

        // Price filters and sorts use the delivered total, falling back to the listing price
        // for records saved before shipping was tracked (or with no stated shipping)
        var b = Builders<SweetwaterPotentialBuy>.Filter;
        var noTotal = b.Eq(x => x.TotalPrice, null);

        if (minPrice.HasValue)
        {
            filter = b.And(filter, b.Or(
                b.Gte(x => x.TotalPrice, minPrice.Value),
                b.And(noTotal, b.Gte(x => x.Price, minPrice.Value))));
        }

        if (maxPrice.HasValue)
        {
            filter = b.And(filter, b.Or(
                b.Lte(x => x.TotalPrice, maxPrice.Value),
                b.And(noTotal, b.Lte(x => x.Price, maxPrice.Value))));
        }

        // Hides shops; listings with no seller data yet stay visible
        if (maxSellerListings.HasValue)
        {
            filter = b.And(filter, b.Or(
                b.Lte(x => x.SellerListingCount, maxSellerListings.Value),
                b.Eq(x => x.SellerListingCount, null)));
        }

        // At or below the sold median only. A listing with no trusted median can't be
        // placed on either side of it, so it goes too.
        if (atOrBelowMedian)
        {
            filter = b.And(filter,
                b.Eq(x => x.HasPriceGuide, true),
                b.Gte(x => x.DiscountPercent, 0m));
        }

        var sortDef = sort?.ToLower() switch
        {
            "best-deal" => Builders<SweetwaterPotentialBuy>.Sort.Descending(x => x.DiscountPercent),
            "price-low" => Builders<SweetwaterPotentialBuy>.Sort.Ascending(x => x.TotalPrice).Ascending(x => x.Price),
            "price-high" => Builders<SweetwaterPotentialBuy>.Sort.Descending(x => x.TotalPrice).Descending(x => x.Price),
            "listed-newest" => Builders<SweetwaterPotentialBuy>.Sort.Descending(x => x.ListingCreatedAt).Descending(x => x.FirstSeenAt),
            "newest" => Builders<SweetwaterPotentialBuy>.Sort.Descending(x => x.FirstSeenAt),
            "oldest" => Builders<SweetwaterPotentialBuy>.Sort.Ascending(x => x.FirstSeenAt),
            _ => Builders<SweetwaterPotentialBuy>.Sort.Descending(x => x.FirstSeenAt)
        };

        var totalCount = await _sweetwaterPotentialBuysCollection.CountDocumentsAsync(filter, cancellationToken: ct);

        var items = await _sweetwaterPotentialBuysCollection
            .Find(filter)
            .Sort(sortDef)
            .Skip((page - 1) * perPage)
            .Limit(perPage)
            .ToListAsync(ct);

        return (items, totalCount);
    }

    public async Task<SweetwaterPotentialBuyStats> GetSweetwaterPotentialBuyStatsAsync(CancellationToken ct = default)
    {
        var total = await _sweetwaterPotentialBuysCollection.CountDocumentsAsync(_ => true, cancellationToken: ct);
        var deals = await _sweetwaterPotentialBuysCollection.CountDocumentsAsync(
            x => x.IsDeal && !x.Dismissed && !x.Purchased, cancellationToken: ct);
        var noPriceGuide = await _sweetwaterPotentialBuysCollection.CountDocumentsAsync(
            x => !x.HasPriceGuide && !x.Dismissed && !x.Purchased, cancellationToken: ct);
        var priced = await _sweetwaterPotentialBuysCollection.CountDocumentsAsync(
            x => x.HasPriceGuide && !x.IsDeal && !x.Dismissed && !x.Purchased, cancellationToken: ct);
        var lastChecked = await _sweetwaterPotentialBuysCollection
            .Find(_ => true)
            .SortByDescending(x => x.LastCheckedAt)
            .Limit(1)
            .FirstOrDefaultAsync(ct);

        return new SweetwaterPotentialBuyStats
        {
            Total = (int)total,
            Deals = (int)deals,
            NoPriceGuide = (int)noPriceGuide,
            Priced = (int)priced,
            LastRunAt = lastChecked?.LastCheckedAt
        };
    }

    public async Task<bool> UpdateSweetwaterPotentialBuyDismissedAsync(string id, bool dismissed, CancellationToken ct = default)
    {
        var update = Builders<SweetwaterPotentialBuy>.Update.Set(x => x.Dismissed, dismissed);
        var result = await _sweetwaterPotentialBuysCollection.UpdateOneAsync(
            x => x.Id == id, update, cancellationToken: ct);
        return result.ModifiedCount > 0;
    }

    public async Task<bool> UpdateSweetwaterPotentialBuyPurchasedAsync(string id, bool purchased, CancellationToken ct = default)
    {
        var update = Builders<SweetwaterPotentialBuy>.Update.Set(x => x.Purchased, purchased);
        var result = await _sweetwaterPotentialBuysCollection.UpdateOneAsync(
            x => x.Id == id, update, cancellationToken: ct);
        return result.ModifiedCount > 0;
    }

    public async Task<long> DismissSweetwaterPotentialBuysByIdsAsync(List<string> ids, CancellationToken ct = default)
    {
        var filter = Builders<SweetwaterPotentialBuy>.Filter.In(x => x.Id, ids);
        var update = Builders<SweetwaterPotentialBuy>.Update.Set(x => x.Dismissed, true);
        var result = await _sweetwaterPotentialBuysCollection.UpdateManyAsync(filter, update, cancellationToken: ct);
        return result.ModifiedCount;
    }

    /// <summary>
    /// Dismiss everything in the Sweetwater Deals list, or in its No Price Guide list
    /// when <paramref name="noPriceGuide"/> is set.
    /// </summary>
    public async Task<long> DismissAllActiveSweetwaterDealsAsync(bool noPriceGuide = false, CancellationToken ct = default)
    {
        var filter = Builders<SweetwaterPotentialBuy>.Filter.And(
            noPriceGuide
                ? Builders<SweetwaterPotentialBuy>.Filter.Eq(x => x.HasPriceGuide, false)
                : Builders<SweetwaterPotentialBuy>.Filter.Eq(x => x.IsDeal, true),
            Builders<SweetwaterPotentialBuy>.Filter.Eq(x => x.Dismissed, false),
            Builders<SweetwaterPotentialBuy>.Filter.Eq(x => x.Purchased, false)
        );
        var update = Builders<SweetwaterPotentialBuy>.Update.Set(x => x.Dismissed, true);
        var result = await _sweetwaterPotentialBuysCollection.UpdateManyAsync(filter, update, cancellationToken: ct);
        return result.ModifiedCount;
    }

    public async Task<long> DeleteAllSweetwaterPotentialBuysAsync(CancellationToken ct = default)
    {
        var result = await _sweetwaterPotentialBuysCollection.DeleteManyAsync(_ => true, ct);
        return result.DeletedCount;
    }

    public async Task UpsertSweetwaterPotentialBuyAsync(SweetwaterPotentialBuy potentialBuy, CancellationToken ct = default)
    {
        var existing = await _sweetwaterPotentialBuysCollection
            .Find(x => x.SweetwaterListingId == potentialBuy.SweetwaterListingId)
            .FirstOrDefaultAsync(ct);

        if (existing != null)
        {
            potentialBuy.Id = existing.Id;
            potentialBuy.FirstSeenAt = existing.FirstSeenAt;
            potentialBuy.Dismissed = existing.Dismissed;
            potentialBuy.Purchased = existing.Purchased;
        }

        var filter = Builders<SweetwaterPotentialBuy>.Filter.Eq(x => x.SweetwaterListingId, potentialBuy.SweetwaterListingId);
        var options = new ReplaceOptions { IsUpsert = true };
        await _sweetwaterPotentialBuysCollection.ReplaceOneAsync(filter, potentialBuy, options, ct);
    }

    public async Task<SweetwaterPotentialBuy?> GetSweetwaterPotentialBuyByIdAsync(string id, CancellationToken ct = default)
    {
        if (!ObjectId.TryParse(id, out _)) return null;
        return await _sweetwaterPotentialBuysCollection.Find(x => x.Id == id).FirstOrDefaultAsync(ct);
    }

    public async Task ReplaceSweetwaterPotentialBuyAsync(SweetwaterPotentialBuy potentialBuy, CancellationToken ct = default)
    {
        await _sweetwaterPotentialBuysCollection.ReplaceOneAsync(x => x.Id == potentialBuy.Id, potentialBuy, cancellationToken: ct);
    }

    public async Task<PotentialBuy?> GetPotentialBuyByIdAsync(string id, CancellationToken ct = default)
    {
        if (!ObjectId.TryParse(id, out _)) return null;
        return await _potentialBuysCollection.Find(x => x.Id == id).FirstOrDefaultAsync(ct);
    }

    public async Task ReplacePotentialBuyAsync(PotentialBuy potentialBuy, CancellationToken ct = default)
    {
        await _potentialBuysCollection.ReplaceOneAsync(x => x.Id == potentialBuy.Id, potentialBuy, cancellationToken: ct);
    }

    // ===== Deal rule refresh =====

    /// <summary>Active Reverb listings priced from sold history (not dismissed, bought or sold).</summary>
    public async Task<List<PotentialBuy>> GetActiveSoldPricedPotentialBuysAsync(CancellationToken ct = default) =>
        await _potentialBuysCollection
            .Find(x => x.SoldMedian != null && !x.Dismissed && !x.Purchased && x.SoldAt == null)
            .ToListAsync(ct);

    public async Task SetPotentialBuyIsDealAsync(string id, bool isDeal, CancellationToken ct = default) =>
        await _potentialBuysCollection.UpdateOneAsync(x => x.Id == id,
            Builders<PotentialBuy>.Update.Set(x => x.IsDeal, isDeal), cancellationToken: ct);

    /// <summary>Active Sweetwater listings priced from sold history.</summary>
    public async Task<List<SweetwaterPotentialBuy>> GetActiveSoldPricedSweetwaterPotentialBuysAsync(CancellationToken ct = default) =>
        await _sweetwaterPotentialBuysCollection
            .Find(x => x.SoldMedian != null && !x.Dismissed && !x.Purchased)
            .ToListAsync(ct);

    public async Task SetSweetwaterPotentialBuyIsDealAsync(string id, bool isDeal, CancellationToken ct = default) =>
        await _sweetwaterPotentialBuysCollection.UpdateOneAsync(x => x.Id == id,
            Builders<SweetwaterPotentialBuy>.Update.Set(x => x.IsDeal, isDeal), cancellationToken: ct);

    // ===== Sold-price product cache =====

    public async Task<ProductPrice?> GetProductPriceAsync(string productId, CancellationToken ct = default) =>
        await _productPricesCollection.Find(x => x.ProductId == productId).FirstOrDefaultAsync(ct);

    public async Task UpsertProductPriceAsync(ProductPrice product, CancellationToken ct = default)
    {
        product.Id = null;
        var existing = await GetProductPriceAsync(product.ProductId, ct);
        if (existing != null) product.Id = existing.Id;
        await _productPricesCollection.ReplaceOneAsync(x => x.ProductId == product.ProductId, product,
            new ReplaceOptions { IsUpsert = true }, ct);
    }

    /// <summary>Cached sold medians by product ID, without the sales behind them.</summary>
    public async Task<Dictionary<string, decimal?>> GetProductMediansAsync(IEnumerable<string> productIds, CancellationToken ct = default)
    {
        var rows = await _productPricesCollection
            .Find(Builders<ProductPrice>.Filter.In(x => x.ProductId, productIds.Distinct()))
            .Project(x => new { x.ProductId, x.Median })
            .ToListAsync(ct);
        return rows.ToDictionary(r => r.ProductId, r => r.Median);
    }

    // ===== Guitar lookup: saved guitars =====

    public async Task<List<SavedGuitar>> GetSavedGuitarsAsync(CancellationToken ct = default) =>
        await _savedGuitarsCollection.Find(_ => true).SortByDescending(x => x.CreatedAt).ToListAsync(ct);

    public async Task CreateSavedGuitarAsync(SavedGuitar guitar, CancellationToken ct = default) =>
        await _savedGuitarsCollection.InsertOneAsync(guitar, cancellationToken: ct);

    /// <summary>Sets what a saved guitar was bought for and its list price; null when it no longer exists.</summary>
    public async Task<SavedGuitar?> UpdateSavedGuitarAsync(string id, decimal? boughtFor, decimal? listAt, CancellationToken ct = default) =>
        await _savedGuitarsCollection.FindOneAndUpdateAsync<SavedGuitar>(x => x.Id == id,
            Builders<SavedGuitar>.Update.Set(x => x.BoughtFor, boughtFor).Set(x => x.ListAt, listAt),
            new FindOneAndUpdateOptions<SavedGuitar> { ReturnDocument = ReturnDocument.After }, ct);

    public async Task<bool> DeleteSavedGuitarAsync(string id, CancellationToken ct = default) =>
        (await _savedGuitarsCollection.DeleteOneAsync(x => x.Id == id, ct)).DeletedCount > 0;

    public async Task<ProductOverride?> GetProductOverrideAsync(string key, CancellationToken ct = default) =>
        await _productOverridesCollection.Find(x => x.Key == key).FirstOrDefaultAsync(ct);

    public async Task UpsertProductOverrideAsync(ProductOverride productOverride, CancellationToken ct = default)
    {
        var existing = await GetProductOverrideAsync(productOverride.Key, ct);
        productOverride.Id = existing?.Id;
        productOverride.UpdatedAt = DateTime.UtcNow;
        await _productOverridesCollection.ReplaceOneAsync(x => x.Key == productOverride.Key, productOverride,
            new ReplaceOptions { IsUpsert = true }, ct);
    }

    /// <summary>Id and title of every Sweetwater listing not yet purchased, for the parts check.</summary>
    public async Task<List<(string Id, string Title)>> GetSweetwaterPotentialBuyTitlesAsync(CancellationToken ct = default)
    {
        var rows = await _sweetwaterPotentialBuysCollection
            .Find(x => !x.Purchased)
            .Project(x => new { x.Id, x.ListingTitle })
            .ToListAsync(ct);
        return rows.Select(r => (r.Id!, r.ListingTitle)).ToList();
    }

    public async Task<long> DeleteSweetwaterPotentialBuysByIdsAsync(IEnumerable<string> ids, CancellationToken ct = default)
    {
        var filter = Builders<SweetwaterPotentialBuy>.Filter.In(x => x.Id, ids);
        var result = await _sweetwaterPotentialBuysCollection.DeleteManyAsync(filter, ct);
        return result.DeletedCount;
    }

    public async Task<long> DeleteStaleSweetwaterPotentialBuysAsync(DateTime scraperRunStartTime, CancellationToken ct = default)
    {
        var filter = Builders<SweetwaterPotentialBuy>.Filter.And(
            Builders<SweetwaterPotentialBuy>.Filter.Lt(x => x.LastCheckedAt, scraperRunStartTime),
            Builders<SweetwaterPotentialBuy>.Filter.Eq(x => x.Dismissed, false),
            Builders<SweetwaterPotentialBuy>.Filter.Eq(x => x.Purchased, false)
        );

        var result = await _sweetwaterPotentialBuysCollection.DeleteManyAsync(filter, ct);
        return result.DeletedCount;
    }

    public async Task<long> DeleteOldResolvedSweetwaterPotentialBuysAsync(int olderThanDays, CancellationToken ct = default)
    {
        var cutoffDate = DateTime.UtcNow.AddDays(-olderThanDays);

        var filter = Builders<SweetwaterPotentialBuy>.Filter.And(
            Builders<SweetwaterPotentialBuy>.Filter.Lt(x => x.LastCheckedAt, cutoffDate),
            Builders<SweetwaterPotentialBuy>.Filter.Or(
                Builders<SweetwaterPotentialBuy>.Filter.Eq(x => x.Dismissed, true),
                Builders<SweetwaterPotentialBuy>.Filter.Eq(x => x.Purchased, true)
            )
        );

        var result = await _sweetwaterPotentialBuysCollection.DeleteManyAsync(filter, ct);
        return result.DeletedCount;
    }

    public async Task<long> GetSweetwaterPotentialBuysTotalCountAsync(CancellationToken ct = default)
    {
        return await _sweetwaterPotentialBuysCollection.CountDocumentsAsync(_ => true, cancellationToken: ct);
    }

    // Admin User Management operations

    /// <summary>
    /// Get paginated users with optional search and filters for admin management.
    /// </summary>
    public async Task<(List<User> Users, long TotalCount)> GetUsersAsync(
        string? search = null,
        bool? isAdmin = null,
        bool? isGuest = null,
        bool? emailVerified = null,
        int page = 1,
        int perPage = 20)
    {
        var filterBuilder = Builders<User>.Filter;
        var filters = new List<FilterDefinition<User>>();

        // Search by email or full name
        if (!string.IsNullOrWhiteSpace(search))
        {
            var searchFilter = filterBuilder.Or(
                filterBuilder.Regex(u => u.Email, new MongoDB.Bson.BsonRegularExpression(System.Text.RegularExpressions.Regex.Escape(search.Trim()), "i")),
                filterBuilder.Regex(u => u.FullName, new MongoDB.Bson.BsonRegularExpression(System.Text.RegularExpressions.Regex.Escape(search.Trim()), "i"))
            );
            filters.Add(searchFilter);
        }

        // Filter by admin status
        if (isAdmin.HasValue)
        {
            filters.Add(filterBuilder.Eq(u => u.IsAdmin, isAdmin.Value));
        }

        // Filter by guest status
        if (isGuest.HasValue)
        {
            filters.Add(filterBuilder.Eq(u => u.IsGuest, isGuest.Value));
        }

        // Filter by email verified status
        if (emailVerified.HasValue)
        {
            filters.Add(filterBuilder.Eq(u => u.EmailVerified, emailVerified.Value));
        }

        var combinedFilter = filters.Count > 0
            ? filterBuilder.And(filters)
            : filterBuilder.Empty;

        var totalCount = await _usersCollection.CountDocumentsAsync(combinedFilter);

        var users = await _usersCollection.Find(combinedFilter)
            .SortByDescending(u => u.CreatedAt)
            .Skip((page - 1) * perPage)
            .Limit(perPage)
            .ToListAsync();

        return (users, totalCount);
    }

    /// <summary>
    /// Delete a user by ID.
    /// </summary>
    public async Task<bool> DeleteUserAsync(string id)
    {
        var filter = Builders<User>.Filter.Eq(u => u.Id, id);
        var result = await _usersCollection.DeleteOneAsync(filter);
        if (result.DeletedCount > 0)
        {
            _logger.LogInformation("Deleted user: {UserId}", id);
        }
        return result.DeletedCount > 0;
    }

    /// <summary>
    /// Delete all data associated with a user (favorites, offers, pending cart items, etc.).
    /// </summary>
    public async Task DeleteUserRelatedDataAsync(string userId)
    {
        // Delete user's favorites
        var favoritesFilter = Builders<Favorite>.Filter.Eq(f => f.UserId, userId);
        var favoritesResult = await _favoritesCollection.DeleteManyAsync(favoritesFilter);

        // Delete user's offers
        var offersFilter = Builders<Offer>.Filter.Eq(o => o.BuyerId, userId);
        var offersResult = await _offersCollection.DeleteManyAsync(offersFilter);

        // Delete user's pending cart items
        var pendingCartFilter = Builders<PendingCartItem>.Filter.Eq(p => p.UserId, userId);
        var pendingCartResult = await _pendingCartItemsCollection.DeleteManyAsync(pendingCartFilter);

        // Delete user's messages
        var messagesFilter = Builders<Message>.Filter.Or(
            Builders<Message>.Filter.Eq(m => m.SenderId, userId),
            Builders<Message>.Filter.Eq(m => m.RecipientId, userId)
        );
        var messagesResult = await _messagesCollection.DeleteManyAsync(messagesFilter);

        // Delete conversations where user is a participant
        var conversationsFilter = Builders<Conversation>.Filter.AnyEq(c => c.ParticipantIds, userId);
        var conversationsResult = await _conversationsCollection.DeleteManyAsync(conversationsFilter);

        _logger.LogInformation(
            "Deleted related data for user {UserId}: {Favorites} favorites, {Offers} offers, {PendingCart} pending cart items, {Messages} messages, {Conversations} conversations",
            userId, favoritesResult.DeletedCount, offersResult.DeletedCount, pendingCartResult.DeletedCount,
            messagesResult.DeletedCount, conversationsResult.DeletedCount);
    }

    // === Transactions ===

    public async Task<List<Transaction>> GetTransactionsAsync(int? year = null, int? month = null)
    {
        var filter = Builders<Transaction>.Filter.Empty;
        if (year.HasValue)
        {
            var start = new DateTime(year.Value, month ?? 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var end = month.HasValue
                ? start.AddMonths(1)
                : start.AddYears(1);
            filter = Builders<Transaction>.Filter.And(
                Builders<Transaction>.Filter.Gte(t => t.Date, start),
                Builders<Transaction>.Filter.Lt(t => t.Date, end));
        }
        return await _transactionsCollection
            .Find(filter)
            .SortByDescending(t => t.Date)
            .ToListAsync();
    }

    public async Task<Transaction?> GetTransactionByIdAsync(string id) =>
        await _transactionsCollection.Find(t => t.Id == id).FirstOrDefaultAsync();

    /// <summary>
    /// Finds the transaction linked to a listing. Matches by listing_id first,
    /// then falls back to guitar_name == listing title for legacy rows that
    /// predate the listing_id link.
    /// </summary>
    public async Task<Transaction?> GetTransactionByListingIdAsync(string listingId, string? listingTitle = null)
    {
        var byId = await _transactionsCollection
            .Find(t => t.ListingId == listingId)
            .FirstOrDefaultAsync();
        if (byId != null) return byId;

        if (!string.IsNullOrWhiteSpace(listingTitle))
        {
            return await _transactionsCollection
                .Find(t => t.ListingId == null && t.GuitarName == listingTitle)
                .FirstOrDefaultAsync();
        }
        return null;
    }

    /// <summary>
    /// Syncs tracking (carrier + number) onto the transaction linked to a
    /// listing. Used when an admin adds/edits tracking on a website order so the
    /// finance transaction matches. No-op if no linked transaction is found.
    /// </summary>
    public async Task SetTransactionTrackingByListingAsync(string listingId, string? listingTitle, string? trackingCarrier, string? trackingNumber)
    {
        var txn = await GetTransactionByListingIdAsync(listingId, listingTitle);
        if (txn == null) return;

        var update = Builders<Transaction>.Update
            .Set(t => t.TrackingCarrier, trackingCarrier)
            .Set(t => t.TrackingNumber, trackingNumber)
            .Set(t => t.UpdatedAt, DateTime.UtcNow);
        await _transactionsCollection.UpdateOneAsync(t => t.Id == txn.Id, update);
    }

    /// <summary>
    /// Auto-updates the transaction for each sold listing after a website order:
    /// for_sale -> sold, sets the sale date and platform, and flags it for the
    /// admin to finish payout details. Creates a transaction if none is linked.
    /// </summary>
    /// <param name="soldVia">Where it sold, when a marketplace's email rather than the site says so.</param>
    public async Task MarkListingsSoldInTransactionsAsync(IEnumerable<string> listingIds, DateTime saleDate,
        string soldVia = RemovalTaskRules.Website, decimal? salePrice = null)
    {
        saleDate = ShopCalendar.DayOf(saleDate);
        DateTime? siteSaleAt = soldVia == RemovalTaskRules.Website ? DateTime.UtcNow : null;
        foreach (var listingId in listingIds)
        {
            var listing = await GetMyListingByIdAsync(listingId);
            var txn = await GetTransactionByListingIdAsync(listingId, listing?.ListingTitle);

            if (txn != null)
            {
                var update = Builders<Transaction>.Update
                    .Set(t => t.ListingId, listingId)
                    .Set(t => t.TransactionType, "sold")
                    .Set(t => t.Date, saleDate)
                    .Set(t => t.SoldVia, soldVia)
                    .Set(t => t.NeedsReview, true)
                    .Set(t => t.UpdatedAt, DateTime.UtcNow);
                // Recording one sale twice is not a second sale, but another day's is, even
                // when the row was never put back to for_sale in between.
                if (siteSaleAt != null && (txn.TransactionType != "sold" || txn.Date != saleDate))
                    update = update.Set(t => t.SiteSaleAt, siteSaleAt);
                if (salePrice != null && txn.SalePrice == null) update = update.Set(t => t.SalePrice, salePrice);
                await _transactionsCollection.UpdateOneAsync(t => t.Id == txn.Id, update);
            }
            else
            {
                var created = new Transaction
                {
                    Date = saleDate,
                    GuitarName = listing?.ListingTitle ?? "Unknown listing",
                    ListingId = listingId,
                    PurchasePrice = listing?.Price,
                    TransactionType = "sold",
                    SoldVia = soldVia,
                    SiteSaleAt = siteSaleAt,
                    SalePrice = salePrice,
                    NeedsReview = true,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };
                await _transactionsCollection.InsertOneAsync(created);
            }
        }
    }

    /// <summary>
    /// The first sale day the Stripe payout fill applies to. Transactions dated before
    /// it are never touched by the catch-up: their figures are the admin's own records.
    /// </summary>
    public static readonly DateTime StripePayoutFillStart = new(2026, 12, 3, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Website sales still flagged for the admin that have no revenue yet: the rows the
    /// Stripe payout catch-up tries to fill. Only sales from StripePayoutFillStart on.
    /// </summary>
    public async Task<List<Transaction>> GetSiteTransactionsMissingRevenueAsync() =>
        await _transactionsCollection
            .Find(t => t.NeedsReview
                && t.Revenue == null
                && t.Date >= StripePayoutFillStart
                && t.ListingId != null
                && t.TransactionType == "sold"
                && t.SoldVia == "lukesguitarshop.com")
            .ToListAsync();

    /// <summary>
    /// Sets revenue on the transaction linked to a listing, but only while it is empty,
    /// so a figure the admin entered is never overwritten. The row stays flagged for
    /// review: shipping cost and profit are still the admin's to finish.
    /// Returns true when a revenue was written.
    /// </summary>
    public async Task<bool> SetTransactionRevenueIfEmptyAsync(string listingId, string? listingTitle, decimal revenue)
    {
        var txn = await GetTransactionByListingIdAsync(listingId, listingTitle);
        if (txn == null) return false;

        var update = Builders<Transaction>.Update
            .Set(t => t.Revenue, revenue)
            .Set(t => t.UpdatedAt, DateTime.UtcNow);
        // Profit goes in with it, worked out the way the edit form does, unless one is
        // already there. It is before shipping until the admin enters the shipping cost.
        if (txn.Profit == null)
        {
            update = update.Set(t => t.Profit, ProfitOf(revenue, txn.PurchasePrice, txn.ShippingCost));
        }
        var result = await _transactionsCollection.UpdateOneAsync(
            t => t.Id == txn.Id && t.Revenue == null, update);
        return result.ModifiedCount > 0;
    }

    /// <summary>Revenue minus what the guitar cost and what it cost to ship; blanks count as zero.</summary>
    public static decimal ProfitOf(decimal revenue, decimal? purchasePrice, decimal? shippingCost) =>
        revenue - (purchasePrice ?? 0m) - (shippingCost ?? 0m);

    /// <summary>
    /// Fills profit on website sales that already have their revenue but no profit yet.
    /// Same limits as the revenue catch-up: still flagged for the admin, and dated from
    /// StripePayoutFillStart on. Returns how many were filled.
    /// </summary>
    public async Task<int> FillMissingProfitOnSiteSalesAsync()
    {
        var waiting = await _transactionsCollection
            .Find(t => t.NeedsReview
                && t.Revenue != null
                && t.Profit == null
                && t.Date >= StripePayoutFillStart
                && t.TransactionType == "sold"
                && t.SoldVia == "lukesguitarshop.com")
            .ToListAsync();

        var filled = 0;
        foreach (var txn in waiting)
        {
            var update = Builders<Transaction>.Update
                .Set(t => t.Profit, ProfitOf(txn.Revenue!.Value, txn.PurchasePrice, txn.ShippingCost))
                .Set(t => t.UpdatedAt, DateTime.UtcNow);
            var result = await _transactionsCollection.UpdateOneAsync(
                t => t.Id == txn.Id && t.Profit == null, update);
            if (result.ModifiedCount > 0) filled++;
        }
        return filled;
    }

    /// <summary>Listings whose Reverb link carries one of these item ids, whatever its slug says now.</summary>
    public async Task<List<MyListing>> GetMyListingsByReverbItemIdsAsync(IReadOnlyCollection<string> itemIds)
    {
        if (itemIds.Count == 0) return new List<MyListing>();
        var filter = Builders<MyListing>.Filter.Or(itemIds.Select(id =>
            Builders<MyListing>.Filter.Regex(l => l.ReverbLink, new BsonRegularExpression($"^https://reverb\\.com/item/{id}(-|$)"))));
        return await _myListingsCollection.Find(filter).ToListAsync();
    }

    public async Task<bool> IsReverbSaleHandledAsync(string orderNumber) =>
        await _reverbSalesHandledCollection.Find(Builders<BsonDocument>.Filter.Eq("_id", orderNumber)).AnyAsync();

    /// <summary>Remembers that this Reverb sale's guitar has been taken off the shop.</summary>
    public async Task MarkReverbSaleHandledAsync(string orderNumber, string listingId) =>
        await _reverbSalesHandledCollection.ReplaceOneAsync(
            Builders<BsonDocument>.Filter.Eq("_id", orderNumber),
            new BsonDocument { { "_id", orderNumber }, { "listing_id", listingId }, { "handled_at", DateTime.UtcNow } },
            new ReplaceOptions { IsUpsert = true });

    /// <summary>
    /// Writes a Reverb sale onto its transaction, provided nothing has touched the row since it
    /// was read. Newly sold or newly paid rows are flagged for the admin, who still has the
    /// cost to check and any label bought outside Reverb to enter. Returns true when it was written.
    /// </summary>
    public async Task<bool> ApplyReverbSaleAsync(Transaction txn, string listingId, ReverbSaleFill fill)
    {
        var update = Builders<Transaction>.Update
            .Set(t => t.ReverbOrderNumber, fill.OrderNumber)
            .Set(t => t.ListingId, listingId)
            .Set(t => t.UpdatedAt, DateTime.UtcNow);
        if (fill.SaleDate != null)
            update = update.Set(t => t.TransactionType, "sold").Set(t => t.SoldVia, "Reverb").Set(t => t.Date, fill.SaleDate.Value);
        if (fill.SaleDate != null || fill.Revenue != null)
            update = update.Set(t => t.NeedsReview, true);
        if (fill.Revenue != null) update = update.Set(t => t.Revenue, fill.Revenue);
        if (fill.Profit != null) update = update.Set(t => t.Profit, fill.Profit);
        if (fill.TrackingNumber != null)
            update = update.Set(t => t.TrackingCarrier, fill.TrackingCarrier).Set(t => t.TrackingNumber, fill.TrackingNumber);

        if (fill.ShippingCost != null) update = update.Set(t => t.ShippingCost, fill.ShippingCost);
        if (fill.SalePrice != null) update = update.Set(t => t.SalePrice, fill.SalePrice);
        if (fill.SaleFees != null) update = update.Set(t => t.SaleFees, fill.SaleFees);
        if (fill.SalesTaxCollected != null) update = update.Set(t => t.SalesTaxCollected, fill.SalesTaxCollected);
        if (fill.BuyerState != null) update = update.Set(t => t.BuyerState, fill.BuyerState);

        var result = await _transactionsCollection.UpdateOneAsync(
            t => t.Id == txn.Id && t.UpdatedAt == txn.UpdatedAt, update);
        return result.ModifiedCount > 0;
    }

    /// <summary>
    /// Writes what a marketplace's emails say about a sale onto its transaction, provided nothing
    /// has touched the row since it was read.
    /// </summary>
    public async Task<bool> ApplyEmailedSaleAsync(Transaction txn, EmailedSaleFill fill)
    {
        var update = Builders<Transaction>.Update.Set(t => t.UpdatedAt, DateTime.UtcNow);
        if (fill.SalePrice != null) update = update.Set(t => t.SalePrice, fill.SalePrice);
        if (fill.BuyerState != null) update = update.Set(t => t.BuyerState, fill.BuyerState);
        if (fill.Carrier != null) update = update.Set(t => t.TrackingCarrier, fill.Carrier);
        if (fill.Tracking != null) update = update.Set(t => t.TrackingNumber, fill.Tracking);

        var result = await _transactionsCollection.UpdateOneAsync(
            t => t.Id == txn.Id && t.UpdatedAt == txn.UpdatedAt, update);
        return result.ModifiedCount > 0;
    }

    /// <summary>Marks the sale record as attached. False when it already was.</summary>
    public async Task<bool> ClaimSaleRecordAsync(string transactionId) =>
        (await _transactionsCollection.UpdateOneAsync(t => t.Id == transactionId && t.SaleRecordAt == null,
            Builders<Transaction>.Update.Set(t => t.SaleRecordAt, DateTime.UtcNow))).ModifiedCount > 0;

    public async Task ReleaseSaleRecordAsync(string transactionId) =>
        await _transactionsCollection.UpdateOneAsync(t => t.Id == transactionId,
            Builders<Transaction>.Update.Unset(t => t.SaleRecordAt));

    /// <summary>
    /// Writes a purchase's details onto its transaction, provided nothing has touched the row
    /// since it was read. Revenue, profit and the sale date are never part of this.
    /// </summary>
    public async Task<bool> ApplyPurchaseAsync(Transaction txn, PurchaseFill fill)
    {
        var update = Builders<Transaction>.Update.Set(t => t.UpdatedAt, DateTime.UtcNow);
        if (fill.PurchaseDate != null) update = update.Set(t => t.PurchaseDate, fill.PurchaseDate);
        if (fill.Source != null) update = update.Set(t => t.PurchaseSource, fill.Source);
        if (fill.Reference != null) update = update.Set(t => t.PurchaseReference, fill.Reference);
        // A cost worked out from a matched title deserves a glance.
        if (fill.Cost != null) update = update.Set(t => t.PurchasePrice, fill.Cost).Set(t => t.NeedsReview, true);

        var result = await _transactionsCollection.UpdateOneAsync(
            t => t.Id == txn.Id && t.UpdatedAt == txn.UpdatedAt, update);
        return result.ModifiedCount > 0;
    }

    public async Task CreateTransactionAsync(Transaction transaction) =>
        await _transactionsCollection.InsertOneAsync(transaction);

    public async Task CreateTransactionsManyAsync(List<Transaction> transactions) =>
        await _transactionsCollection.InsertManyAsync(transactions);

    public async Task UpdateTransactionAsync(string id, Transaction transaction)
    {
        transaction.UpdatedAt = DateTime.UtcNow;
        await _transactionsCollection.ReplaceOneAsync(t => t.Id == id, transaction);
    }

    public async Task DeleteTransactionAsync(string id)
    {
        await _transactionsCollection.DeleteOneAsync(t => t.Id == id);
        await _receiptsCollection.DeleteManyAsync(r => r.OwnerId == id);
    }

    /// <summary>An entry's receipts, oldest first, without the files themselves.</summary>
    public async Task<List<TransactionReceipt>> GetReceiptsAsync(string ownerId) =>
        await _receiptsCollection.Find(r => r.OwnerId == ownerId)
            .SortBy(r => r.UploadedAt)
            .Project<TransactionReceipt>(Builders<TransactionReceipt>.Projection.Exclude(r => r.Data))
            .ToListAsync();

    /// <summary>How many receipts each transaction or expense has; entries with none are left out.</summary>
    public async Task<Dictionary<string, int>> GetReceiptCountsAsync() =>
        (await _receiptsCollection.Aggregate()
            .Group(r => r.OwnerId, g => new { OwnerId = g.Key, Count = g.Count() })
            .ToListAsync()).ToDictionary(g => g.OwnerId, g => g.Count);

    public async Task<TransactionReceipt?> GetReceiptAsync(string ownerId, string receiptId) =>
        await _receiptsCollection.Find(r => r.Id == receiptId && r.OwnerId == ownerId).FirstOrDefaultAsync();

    public async Task AddReceiptAsync(TransactionReceipt receipt) =>
        await _receiptsCollection.InsertOneAsync(receipt);

    public async Task<bool> DeleteReceiptAsync(string ownerId, string receiptId) =>
        (await _receiptsCollection.DeleteOneAsync(r => r.Id == receiptId && r.OwnerId == ownerId)).DeletedCount > 0;

    public async Task<(decimal totalRevenue, decimal totalExpenses, decimal totalProfit, List<PlatformStat> platformStats, List<ExtraExpense> expenses, List<Transaction> transactions)> GetFinanceSummaryAsync()
    {
        // Independent reads, so they go out together rather than one after the other.
        var transactionsTask = _transactionsCollection.Find(_ => true).ToListAsync();
        var expensesTask = _extraExpensesCollection.Find(_ => true).ToListAsync();
        await Task.WhenAll(transactionsTask, expensesTask);
        var transactions = transactionsTask.Result;
        var expenses = expensesTask.Result;

        var totalRevenue = transactions.Where(t => t.Revenue.HasValue).Sum(t => t.Revenue!.Value);
        var totalExpenses = expenses.Sum(e => e.Cost);
        var totalProfit = transactions.Where(t => t.Profit.HasValue).Sum(t => t.Profit!.Value);

        var platformStats = transactions
            .Where(t => t.TransactionType == "sold" && t.SoldVia != null)
            .GroupBy(t => t.SoldVia!)
            .Select(g => new PlatformStat
            {
                Platform = g.Key,
                Count = g.Count(),
                TotalProfit = g.Where(t => t.Profit.HasValue).Sum(t => t.Profit!.Value),
                TotalRevenue = g.Where(t => t.Revenue.HasValue).Sum(t => t.Revenue!.Value)
            })
            .OrderByDescending(p => p.TotalProfit)
            .ToList();

        return (totalRevenue, totalExpenses, totalProfit, platformStats, expenses, transactions);
    }

    // === Extra Expenses ===

    public async Task<List<ExtraExpense>> GetExtraExpensesAsync() =>
        await _extraExpensesCollection
            .Find(_ => true)
            .SortByDescending(e => e.Date)
            .ToListAsync();

    public async Task<ExtraExpense?> GetExtraExpenseByIdAsync(string id) =>
        await _extraExpensesCollection.Find(e => e.Id == id).FirstOrDefaultAsync();

    public async Task CreateExtraExpenseAsync(ExtraExpense expense) =>
        await _extraExpensesCollection.InsertOneAsync(expense);

    public async Task UpdateExtraExpenseAsync(string id, ExtraExpense expense) =>
        await _extraExpensesCollection.ReplaceOneAsync(e => e.Id == id, expense);

    public async Task DeleteExtraExpenseAsync(string id)
    {
        await _extraExpensesCollection.DeleteOneAsync(e => e.Id == id);
        await _receiptsCollection.DeleteManyAsync(r => r.OwnerId == id);
    }

    // === Monthly Snapshots ===

    public async Task<List<MonthlySnapshot>> GetMonthlySnapshotsAsync() =>
        await _monthlySnapshotsCollection
            .Find(_ => true)
            .SortBy(s => s.Year).ThenBy(s => s.Month)
            .ToListAsync();

    public async Task UpsertMonthlySnapshotAsync(MonthlySnapshot snapshot)
    {
        var filter = Builders<MonthlySnapshot>.Filter.And(
            Builders<MonthlySnapshot>.Filter.Eq(s => s.Year, snapshot.Year),
            Builders<MonthlySnapshot>.Filter.Eq(s => s.Month, snapshot.Month));
        var update = Builders<MonthlySnapshot>.Update
            .Set(s => s.Year, snapshot.Year)
            .Set(s => s.Month, snapshot.Month)
            .Set(s => s.CumulativeProfit, snapshot.CumulativeProfit)
            .Set(s => s.CreatedAt, snapshot.CreatedAt);
        var options = new UpdateOptions { IsUpsert = true };
        await _monthlySnapshotsCollection.UpdateOneAsync(filter, update, options);
    }

    public async Task ImportMonthlySnapshotsAsync(List<MonthlySnapshot> snapshots)
    {
        foreach (var snapshot in snapshots)
        {
            await UpsertMonthlySnapshotAsync(snapshot);
        }
    }

    // Trade-in helpers
    public async Task<TradeInRequest> CreateTradeInRequestAsync(TradeInRequest request)
    {
        request.CreatedAt = DateTime.UtcNow;
        request.UpdatedAt = DateTime.UtcNow;
        await _tradeInRequestsCollection.InsertOneAsync(request);
        return request;
    }

    /// <summary>
    /// A request this user already made for the same guitar since <paramref name="since"/>,
    /// so a double-tap or a retry after a slow upload doesn't create a second one.
    /// </summary>
    public async Task<TradeInRequest?> FindRecentDuplicateTradeInAsync(
        string userId, string brand, string model, string condition, DateTime since)
    {
        var recent = await _tradeInRequestsCollection
            .Find(t => t.UserId == userId && t.CreatedAt >= since)
            .SortByDescending(t => t.CreatedAt)
            .ToListAsync();
        return recent.FirstOrDefault(t =>
            string.Equals(t.Brand, brand, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(t.Model, model, StringComparison.OrdinalIgnoreCase) &&
            t.Condition == condition &&
            t.Status != TradeInStatus.Cancelled && t.Status != TradeInStatus.Rejected);
    }

    public async Task<TradeInRequest?> GetTradeInRequestByIdAsync(string id)
    {
        return await _tradeInRequestsCollection.Find(t => t.Id == id).FirstOrDefaultAsync();
    }

    public async Task<List<TradeInRequest>> GetTradeInRequestsByUserAsync(string userId)
    {
        return await _tradeInRequestsCollection
            .Find(t => t.UserId == userId)
            .SortByDescending(t => t.CreatedAt)
            .ToListAsync();
    }

    public async Task<List<TradeInRequest>> GetAllTradeInRequestsAsync(string? statusFilter = null)
    {
        var filter = string.IsNullOrEmpty(statusFilter)
            ? Builders<TradeInRequest>.Filter.Empty
            : Builders<TradeInRequest>.Filter.Eq(t => t.Status, statusFilter);
        return await _tradeInRequestsCollection
            .Find(filter)
            .SortByDescending(t => t.CreatedAt)
            .ToListAsync();
    }

    public async Task<bool> UpdateTradeInRequestAsync(TradeInRequest request)
    {
        request.UpdatedAt = DateTime.UtcNow;
        var result = await _tradeInRequestsCollection.ReplaceOneAsync(
            t => t.Id == request.Id, request);
        return result.ModifiedCount > 0;
    }

    public async Task<bool> DeleteTradeInRequestAsync(string id)
    {
        var result = await _tradeInRequestsCollection.DeleteOneAsync(t => t.Id == id);
        return result.DeletedCount > 0;
    }

    // Store credit helpers
    public async Task<StoreCredit?> GetStoreCreditByUserAsync(string userId)
    {
        return await _storeCreditsCollection.Find(s => s.UserId == userId).FirstOrDefaultAsync();
    }

    public async Task<StoreCredit> CreateOrCreditUserAsync(string userId, decimal amount, string reason, string? refId = null)
    {
        var existing = await GetStoreCreditByUserAsync(userId);
        var entry = new StoreCreditEntry
        {
            Type = StoreCreditEntryType.Credit,
            Amount = amount,
            Reason = reason,
            RefId = refId
        };

        if (existing == null)
        {
            var sc = new StoreCredit
            {
                UserId = userId,
                Balance = amount,
                History = new List<StoreCreditEntry> { entry }
            };
            await _storeCreditsCollection.InsertOneAsync(sc);
            return sc;
        }

        var update = Builders<StoreCredit>.Update
            .Inc(s => s.Balance, amount)
            .Push(s => s.History, entry)
            .Set(s => s.UpdatedAt, DateTime.UtcNow);
        await _storeCreditsCollection.UpdateOneAsync(s => s.Id == existing.Id, update);
        existing.Balance += amount;
        existing.History.Add(entry);
        return existing;
    }

    public async Task<bool> DebitUserStoreCreditAsync(string userId, decimal amount, string reason, string? refId = null)
    {
        var existing = await GetStoreCreditByUserAsync(userId);
        if (existing == null || existing.Balance < amount) return false;

        var entry = new StoreCreditEntry
        {
            Type = StoreCreditEntryType.Debit,
            Amount = amount,
            Reason = reason,
            RefId = refId
        };
        var update = Builders<StoreCredit>.Update
            .Inc(s => s.Balance, -amount)
            .Push(s => s.History, entry)
            .Set(s => s.UpdatedAt, DateTime.UtcNow);
        var filter = Builders<StoreCredit>.Filter.And(
            Builders<StoreCredit>.Filter.Eq(s => s.UserId, userId),
            Builders<StoreCredit>.Filter.Gte(s => s.Balance, amount));
        var result = await _storeCreditsCollection.UpdateOneAsync(filter, update);
        return result.ModifiedCount > 0;
    }

    // ==================== DISCOUNT CODES ====================

    /// <summary>Looks a code up by its normalized (trimmed, upper case) string.</summary>
    public async Task<DiscountCode?> GetDiscountCodeAsync(string normalizedCode)
    {
        if (string.IsNullOrEmpty(normalizedCode)) return null;
        return await _discountCodesCollection.Find(c => c.Code == normalizedCode).FirstOrDefaultAsync();
    }

    public async Task<List<DiscountCode>> GetDiscountCodesAsync()
    {
        return await _discountCodesCollection.Find(_ => true)
            .SortByDescending(c => c.CreatedAt)
            .ToListAsync();
    }

    /// <summary>False when a code with the same string already exists.</summary>
    public async Task<bool> TryCreateDiscountCodeAsync(DiscountCode code)
    {
        try
        {
            await _discountCodesCollection.InsertOneAsync(code);
            return true;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    public async Task<bool> SetDiscountCodeActiveAsync(string id, bool active)
    {
        var result = await _discountCodesCollection.UpdateOneAsync(
            c => c.Id == id, Builders<DiscountCode>.Update.Set(c => c.Active, active));
        return result.MatchedCount > 0;
    }

    public async Task<long> CountDiscountRedemptionsByUserAsync(string normalizedCode, string userId)
    {
        return await _discountRedemptionsCollection.CountDocumentsAsync(
            r => r.Code == normalizedCode && r.UserId == userId);
    }

    /// <summary>
    /// Whether this account has ever bought a guitar, or put a deposit on one, including
    /// as a guest under the same email. Cancelled orders don't count, and neither does
    /// merch: a shirt bought beside a guitar is its own order and is not a guitar sale.
    /// </summary>
    public async Task<bool> HasBoughtGuitarAsync(string userId)
    {
        var f = Builders<Order>.Filter;
        var user = await GetUserByIdAsync(userId);
        var theirs = string.IsNullOrEmpty(user?.Email)
            ? f.Eq(o => o.UserId, userId)
            : f.Or(f.Eq(o => o.UserId, userId), f.Eq(o => o.GuestEmail, user.Email));

        // Strength 2 ignores case: a guest can type their email any way they like.
        return await _ordersCollection
            .Find(
                f.And(theirs, f.Ne(o => o.Status, "cancelled"), f.Ne(o => o.OrderType, OrderType.Merch)),
                new FindOptions { Collation = new Collation("en", strength: CollationStrength.Secondary) })
            .AnyAsync();
    }

    /// <summary>
    /// Records that an order used a code and bumps the code's use count. Safe to call
    /// twice for the same order: the second call is a no-op.
    /// </summary>
    public async Task RecordDiscountRedemptionAsync(string normalizedCode, string userId, string orderId, decimal amount)
    {
        try
        {
            await _discountRedemptionsCollection.InsertOneAsync(new DiscountRedemption
            {
                Code = normalizedCode,
                UserId = userId,
                OrderId = orderId,
                Amount = amount
            });
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return;
        }

        await _discountCodesCollection.UpdateOneAsync(
            c => c.Code == normalizedCode, Builders<DiscountCode>.Update.Inc(c => c.UsedCount, 1));
    }

    // ==================== SCHEDULED JOB RUNS ====================

    /// <summary>
    /// True if a run has already been recorded for this job, date, and slot, whether it
    /// succeeded, failed, or is still in flight.
    /// </summary>
    public async Task<bool> HasScheduledJobRunAsync(string jobName, string runDate, string slot, CancellationToken ct = default)
    {
        var filter = ScheduledJobRunFilter(jobName, runDate, slot);

        return await _scheduledJobRunsCollection.Find(filter).AnyAsync(ct);
    }

    /// <summary>
    /// Attempts to claim this job/date/slot triple. Returns false if another instance
    /// already claimed it, which the unique index enforces via a duplicate key error.
    /// </summary>
    public async Task<bool> TryClaimScheduledJobRunAsync(string jobName, string runDate, string slot, CancellationToken ct = default)
    {
        try
        {
            await _scheduledJobRunsCollection.InsertOneAsync(new ScheduledJobRun
            {
                JobName = jobName,
                RunDate = runDate,
                Slot = slot,
                StartedAt = DateTime.UtcNow,
                Outcome = "running"
            }, cancellationToken: ct);

            return true;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    public async Task CompleteScheduledJobRunAsync(
        string jobName,
        string runDate,
        string slot,
        string outcome,
        string? details,
        CancellationToken ct = default)
    {
        var filter = ScheduledJobRunFilter(jobName, runDate, slot);

        var update = Builders<ScheduledJobRun>.Update
            .Set(r => r.CompletedAt, DateTime.UtcNow)
            .Set(r => r.Outcome, outcome)
            .Set(r => r.Details, details);

        await _scheduledJobRunsCollection.UpdateOneAsync(filter, update, cancellationToken: ct);
    }

    private static FilterDefinition<ScheduledJobRun> ScheduledJobRunFilter(string jobName, string runDate, string slot) =>
        Builders<ScheduledJobRun>.Filter.And(
            Builders<ScheduledJobRun>.Filter.Eq(r => r.JobName, jobName),
            Builders<ScheduledJobRun>.Filter.Eq(r => r.RunDate, runDate),
            Builders<ScheduledJobRun>.Filter.Eq(r => r.Slot, slot));
}

public class PlatformStat
{
    public string Platform { get; set; } = string.Empty;
    public int Count { get; set; }
    public decimal TotalProfit { get; set; }
    public decimal TotalRevenue { get; set; }
}
