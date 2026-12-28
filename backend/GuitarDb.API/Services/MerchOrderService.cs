using System.Globalization;
using GuitarDb.API.Models;
using MongoDB.Driver;
using Stripe.Checkout;

namespace GuitarDb.API.Services;

/// <summary>What a merch cart costs delivered to one address.</summary>
public record MerchQuote(
    decimal Subtotal,
    decimal Shipping,
    string ShippingMethod,
    string ShippingName,
    int? MinDeliveryDays,
    int? MaxDeliveryDays,
    string Currency)
{
    public decimal Total => Subtotal + Shipping;
}

public record MerchSyncResult(int Products, int Added, long Hidden, int Variants, int SkippedVariants);

/// <summary>
/// Selling print-on-demand merch. A shopper pays the site through Stripe exactly as for a
/// guitar; the paid order is then handed to Printful, which prints it, ships it and
/// reports the tracking number back.
///
/// Merch has its own checkout rather than sharing the guitar one: it has sizes and
/// quantities, it is never "sold out", it charges shipping, and it ships from somewhere
/// else. Settlement lives here so the success page and the Stripe webhook record a merch
/// order identically. Whichever gets there first writes it; the other returns it.
/// </summary>
public class MerchOrderService
{
    private const string ItemsMetadata = "merch_items";
    private const string ShippingMetadata = "merch_shipping";
    private const string ShippingMethodMetadata = "merch_shipping_method";

    /// <summary>How long to keep asking Printful about an order it has not finished.</summary>
    public const int OpenOrderMaxAgeDays = 60;

    private readonly MongoDbService _mongoDbService;
    private readonly PrintfulClient _printful;
    private readonly EmailService _emailService;
    private readonly IConfiguration _configuration;
    private readonly ILogger<MerchOrderService> _logger;

    private readonly OwnerAlertService _alerts;

    public MerchOrderService(
        MongoDbService mongoDbService,
        PrintfulClient printful,
        EmailService emailService,
        IConfiguration configuration,
        ILogger<MerchOrderService> logger,
        OwnerAlertService alerts)
    {
        _alerts = alerts;
        _mongoDbService = mongoDbService;
        _printful = printful;
        _emailService = emailService;
        _configuration = configuration;
        _logger = logger;
    }

    private string FrontendUrl() =>
        (_configuration["FrontendUrl"] ?? "http://localhost:3000").TrimEnd('/');

    /// <summary>
    /// True (the default) sends a paid order straight to production. False leaves it in
    /// Printful as a draft for the shop to confirm by hand, which is how to try the whole
    /// flow without being charged for a print.
    /// </summary>
    private bool AutoConfirm => _configuration.GetValue<bool?>("Printful:AutoConfirm") ?? true;

    /// <summary>
    /// Countries whose buyers are not charged shipping; the shop pays Printful's shipping
    /// out of the sale. The US by default, matching the site's free shipping on guitars.
    /// </summary>
    private string FreeShippingCountries => _configuration["Merch:FreeShippingCountries"] ?? "US";

    /// <summary>True when this Stripe session was created by the merch checkout.</summary>
    public static bool IsMerchSession(Session session) =>
        session.Metadata != null
        && session.Metadata.TryGetValue("order_type", out var type)
        && type == OrderType.Merch;

    // ---------------------------------------------------------------------------------
    // Catalogue
    // ---------------------------------------------------------------------------------

    /// <summary>
    /// Copies the Printful store's products here. Prices, names and pictures follow
    /// Printful; whether a product is on sale, and its description, stay as the shop set
    /// them. Products removed from Printful are taken off sale.
    /// </summary>
    public async Task<MerchSyncResult> SyncCatalogAsync(CancellationToken ct = default)
    {
        var summaries = (await _printful.ListProductsAsync(ct)).Where(p => !p.IsIgnored).ToList();
        int added = 0, variantCount = 0, skipped = 0;

        foreach (var summary in summaries)
        {
            var detail = await _printful.GetProductAsync(summary.Id, ct);
            if (detail == null) continue;

            var name = (detail.Product?.Name ?? summary.Name ?? "").Trim();
            var variants = new List<MerchVariant>();

            foreach (var v in detail.Variants)
            {
                var price = v.ParsedRetailPrice();
                // A variant with no price, or one Printful cannot make yet, must not be
                // buyable: it would take the shopper's money for something that never ships.
                if (v.IsIgnored || !v.Synced || price <= 0m || v.VariantId <= 0)
                {
                    skipped++;
                    continue;
                }

                var (color, size) = MerchRules.ColorAndSize(v.Color, v.Size, v.Name, name);
                variants.Add(new MerchVariant
                {
                    PrintfulSyncVariantId = v.Id,
                    PrintfulCatalogVariantId = v.VariantId,
                    Name = (v.Name ?? "").Trim(),
                    Size = size,
                    Color = color,
                    RetailPrice = price,
                    Currency = string.IsNullOrWhiteSpace(v.Currency) ? "USD" : v.Currency.Trim().ToUpperInvariant(),
                    ImageUrl = v.BestImage(),
                    Sku = string.IsNullOrWhiteSpace(v.Sku) ? null : v.Sku.Trim()
                });
            }

            variants = variants
                .OrderBy(v => v.Color, StringComparer.OrdinalIgnoreCase)
                .ThenBy(v => MerchRules.SizeRank(v.Size))
                .ThenBy(v => v.Size, StringComparer.OrdinalIgnoreCase)
                .ToList();
            variantCount += variants.Count;

            var thumbnail = detail.Product?.ThumbnailUrl ?? summary.ThumbnailUrl ?? variants.FirstOrDefault()?.ImageUrl;
            if (await _mongoDbService.UpsertMerchProductFromPrintfulAsync(summary.Id, name, thumbnail, variants))
            {
                added++;
            }
        }

        var hidden = await _mongoDbService.DeactivateMerchProductsNotInAsync(summaries.Select(s => s.Id));

        _logger.LogInformation(
            "Merch sync: {Products} products ({Added} new, {Hidden} hidden), {Variants} variants, {Skipped} skipped",
            summaries.Count, added, hidden, variantCount, skipped);

        return new MerchSyncResult(summaries.Count, added, hidden, variantCount, skipped);
    }

    // ---------------------------------------------------------------------------------
    // Pricing and checkout
    // ---------------------------------------------------------------------------------

    /// <summary>
    /// Prices a cart from the catalogue. The browser only says which variants and how
    /// many; names and prices always come from the database.
    /// </summary>
    public async Task<(List<MerchLine> Lines, string? Error)> PriceCartAsync(
        IEnumerable<(long SyncVariantId, int Quantity)> requested)
    {
        var wanted = requested
            .Where(r => r.SyncVariantId > 0 && r.Quantity > 0)
            .GroupBy(r => r.SyncVariantId)
            .Select(g => (SyncVariantId: g.Key, Quantity: MerchRules.ClampQuantity(g.Sum(r => r.Quantity))))
            .ToList();

        if (wanted.Count == 0) return (new(), "Your cart is empty.");
        if (wanted.Count > MerchRules.MaxLines)
        {
            return (new(), $"That is more than {MerchRules.MaxLines} different items in one order. Please split it into two orders.");
        }

        var products = await _mongoDbService.GetMerchProductsByVariantIdsAsync(wanted.Select(w => w.SyncVariantId));
        var lines = new List<MerchLine>();

        foreach (var (variantId, quantity) in wanted)
        {
            var product = products.FirstOrDefault(p =>
                p.Active && p.Variants.Any(v => v.PrintfulSyncVariantId == variantId));
            var variant = product?.Variants.FirstOrDefault(v => v.PrintfulSyncVariantId == variantId);
            if (product == null || variant == null)
            {
                return (new(), "Something in your cart is no longer available. Please remove it and try again.");
            }

            lines.Add(new MerchLine(
                product.Id!, product.Name, variant.PrintfulSyncVariantId, variant.PrintfulCatalogVariantId,
                MerchRules.VariantLabel(variant.Color, variant.Size),
                variant.ImageUrl ?? product.ThumbnailUrl,
                variant.RetailPrice, variant.Currency, quantity));
        }

        if (lines.Select(l => l.Currency).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
        {
            return (new(), "These items are priced in different currencies and can't be bought together.");
        }

        return (lines, null);
    }

    /// <summary>
    /// Subtotal plus what the buyer pays for shipping to this address: nothing where
    /// shipping is free, otherwise Printful's own charge.
    /// </summary>
    public async Task<(MerchQuote? Quote, string? Error)> QuoteAsync(List<MerchLine> lines, OrderShippingAddress address)
    {
        var (recipient, addressError) = PrintfulAddress.ToRecipient(address, null);
        if (recipient == null) return (null, addressError);

        var currency = lines[0].Currency;
        List<PrintfulShippingRate> rates;
        try
        {
            rates = await _printful.GetShippingRatesAsync(
                recipient, lines.Select(l => (l.CatalogVariantId, l.Quantity)), currency);
        }
        catch (PrintfulException ex)
        {
            // A 4xx is Printful rejecting the address; its wording says what is wrong with it.
            return (null, ex.StatusCode is >= 400 and < 500 && ex.StatusCode != 401 && ex.StatusCode != 403
                ? $"We couldn't work out shipping to that address: {ex.Message}"
                : "We couldn't work out shipping right now. Please try again in a few minutes.");
        }

        var priced = rates.Where(r => r.ParsedRate().HasValue).ToList();
        var rate = priced.FirstOrDefault(r => r.Id.Equals("STANDARD", StringComparison.OrdinalIgnoreCase))
            ?? priced.OrderBy(r => r.ParsedRate()).FirstOrDefault();
        if (rate == null)
        {
            return (null, "We can't ship these items to that address.");
        }

        // Printful is still asked even when the buyer pays nothing: its answer is what
        // says the address can be delivered to, and how long it will take.
        var free = MerchRules.ShipsFree(recipient.CountryCode, FreeShippingCountries);

        return (new MerchQuote(
            lines.Sum(l => l.LineTotal), free ? 0m : rate.ParsedRate()!.Value, rate.Id,
            free ? "Free shipping" : "Standard shipping", rate.MinDeliveryDays, rate.MaxDeliveryDays, currency), null);
    }

    /// <summary>Builds the Stripe Checkout session for a priced, quoted cart.</summary>
    public async Task<Session> CreateSessionAsync(
        List<MerchLine> lines, MerchQuote quote, OrderShippingAddress address, string userId, string? email)
    {
        Stripe.StripeConfiguration.ApiKey = _configuration["Stripe:SecretKey"];
        var currency = quote.Currency.ToLowerInvariant();

        var shippingMetadata = new Dictionary<string, string>
        {
            { "shipping_name", address.FullName },
            { "shipping_line1", address.Line1 },
            { "shipping_line2", address.Line2 ?? "" },
            { "shipping_city", address.City },
            { "shipping_state", address.State },
            { "shipping_postal_code", address.PostalCode },
            { "shipping_country", address.Country }
        };

        var options = new SessionCreateOptions
        {
            PaymentMethodTypes = new List<string> { "card" },
            Mode = "payment",
            CustomerEmail = string.IsNullOrWhiteSpace(email) ? null : email,
            LineItems = lines.Select(l => new SessionLineItemOptions
            {
                PriceData = new SessionLineItemPriceDataOptions
                {
                    Currency = currency,
                    UnitAmount = MerchRules.ToCents(l.UnitPrice),
                    ProductData = new SessionLineItemPriceDataProductDataOptions
                    {
                        Name = l.ProductName,
                        Description = string.IsNullOrEmpty(l.VariantLabel) ? null : l.VariantLabel,
                        Images = string.IsNullOrEmpty(l.ImageUrl) ? null : new List<string> { l.ImageUrl }
                    }
                },
                Quantity = l.Quantity
            }).ToList(),
            // The merch flag tells the success page which cart to empty.
            SuccessUrl = $"{FrontendUrl()}/checkout/success?session_id={{CHECKOUT_SESSION_ID}}&kind=merch",
            CancelUrl = $"{FrontendUrl()}/merch/checkout",
            ShippingOptions = new List<SessionShippingOptionOptions>
            {
                new SessionShippingOptionOptions
                {
                    ShippingRateData = new SessionShippingOptionShippingRateDataOptions
                    {
                        Type = "fixed_amount",
                        FixedAmount = new SessionShippingOptionShippingRateDataFixedAmountOptions
                        {
                            Amount = MerchRules.ToCents(quote.Shipping),
                            Currency = currency
                        },
                        DisplayName = quote.ShippingName
                    }
                }
            },
            Metadata = new Dictionary<string, string>(shippingMetadata)
            {
                { "order_type", OrderType.Merch },
                { "user_id", userId },
                { ItemsMetadata, MerchRules.EncodeSessionItems(lines) },
                { ShippingMetadata, quote.Shipping.ToString("F2", CultureInfo.InvariantCulture) },
                { ShippingMethodMetadata, quote.ShippingMethod }
            }
        };

        var session = await new SessionService().CreateAsync(options);
        _logger.LogInformation(
            "Created merch checkout session {SessionId} for user {UserId}: {Lines} lines, {Total}",
            session.Id, userId, lines.Count, quote.Total);
        return session;
    }

    // ---------------------------------------------------------------------------------
    // Settlement
    // ---------------------------------------------------------------------------------

    /// <summary>
    /// Records a paid merch session as an order and hands it to Printful. Safe to call
    /// from more than one place: the first call writes, the rest return what was written.
    /// </summary>
    /// <returns>The order, or null when the session cannot be recorded.</returns>
    public async Task<Order?> SettleSessionAsync(Session session)
    {
        var existing = await _mongoDbService.GetOrderBySessionIdAsync(session.Id);
        if (existing != null) return existing;

        if (session.PaymentStatus != "paid")
        {
            _logger.LogWarning("Merch session {SessionId} is not paid ({Status})", session.Id, session.PaymentStatus);
            return null;
        }

        session.Metadata.TryGetValue(ItemsMetadata, out var encodedItems);
        var sessionItems = MerchRules.DecodeSessionItems(encodedItems);
        if (sessionItems.Count == 0)
        {
            _logger.LogError("Merch session {SessionId} carries no items", session.Id);
            return null;
        }

        var products = await _mongoDbService.GetMerchProductsByVariantIdsAsync(sessionItems.Select(i => i.SyncVariantId));
        var currency = (session.Currency ?? "usd").ToUpperInvariant();

        var orderItems = sessionItems.Select(item =>
        {
            var product = products.FirstOrDefault(p => p.Variants.Any(v => v.PrintfulSyncVariantId == item.SyncVariantId));
            var variant = product?.Variants.FirstOrDefault(v => v.PrintfulSyncVariantId == item.SyncVariantId);
            var label = variant == null ? "" : MerchRules.VariantLabel(variant.Color, variant.Size);
            var name = product?.Name ?? "Merch item";

            return new OrderItem
            {
                ListingId = product?.Id ?? "",
                ListingTitle = label.Length == 0 ? name : $"{name} — {label}",
                // What was charged per item, as fixed when the payment was created.
                Price = item.UnitPriceCents / 100m,
                Currency = currency,
                Quantity = item.Quantity,
                PrintfulSyncVariantId = item.SyncVariantId,
                ImageUrl = variant?.ImageUrl ?? product?.ThumbnailUrl
            };
        }).ToList();

        session.Metadata.TryGetValue(ShippingMetadata, out var shippingText);
        decimal.TryParse(shippingText, NumberStyles.Number, CultureInfo.InvariantCulture, out var shipping);
        session.Metadata.TryGetValue(ShippingMethodMetadata, out var shippingMethod);
        session.Metadata.TryGetValue("user_id", out var userId);
        if (string.IsNullOrEmpty(userId)) userId = null;

        var total = orderItems.Sum(i => i.Price * i.Quantity) + shipping;
        var charged = (session.AmountTotal ?? 0) / 100m;

        var order = new Order
        {
            OrderType = OrderType.Merch,
            PaymentMethod = "stripe",
            StripeSessionId = session.Id,
            StripePaymentIntentId = session.PaymentIntent?.Id ?? session.PaymentIntentId,
            Items = orderItems,
            ShippingAddress = ReadShippingAddress(session),
            TotalAmount = total,
            ShippingAmount = shipping,
            Currency = currency,
            Status = "completed",
            UserId = userId,
            GuestEmail = userId == null ? Blank(session.CustomerDetails?.Email) : null,
            Printful = new PrintfulFulfillment
            {
                Status = PrintfulStatus.NotSubmitted,
                ShippingMethod = string.IsNullOrEmpty(shippingMethod) ? "STANDARD" : shippingMethod
            }
        };

        try
        {
            await _mongoDbService.CreateOrderAsync(order);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            // The success page and the webhook arrived together; the other one wrote it.
            return await _mongoDbService.GetOrderBySessionIdAsync(session.Id);
        }

        _logger.LogInformation("Created merch order {OrderId} for session {SessionId} ({Total})", order.Id, session.Id, total);

        var buyer = userId != null ? await _mongoDbService.GetUserByIdAsync(userId) : null;
        var buyerEmail = buyer?.Email ?? order.GuestEmail;

        if (userId != null)
        {
            var count = order.Items.Sum(i => i.Quantity);
            await _mongoDbService.LogActivityAsync(userId, "order_placed",
                $"Placed a merch order — ${order.TotalAmount:N2} ({count} item{(count == 1 ? "" : "s")}, card)");
        }

        NotifyOrderPlaced(order, buyerEmail);

        if (charged < total - 0.01m)
        {
            // Cannot happen through the site's own checkout, so if it does, a person looks
            // at it before the shop pays Printful to print anything.
            var note = $"NEEDS REVIEW before printing: the buyer paid ${charged:N2} but the order comes to ${total:N2}. It has not been sent to Printful.";
            _logger.LogError("Merch order {OrderId} held for review: {Note}", order.Id, note);
            await _mongoDbService.HoldOrderForReviewAsync(order.Id!, note);
            order.Status = "pending";
            order.AdminNotes = note;
            TellOwnerOfProblem(order, "held", note);
            return order;
        }

        return await SubmitToPrintfulAsync(order, buyerEmail);
    }

    /// <summary>A paid order nobody is making. One alert per kind of trouble, however often it is retried.</summary>
    private void TellOwnerOfProblem(Order order, string kind, string reason)
    {
        _ = _emailService.SendMerchFulfillmentProblemAsync(order.Id!, order.ShippingAddress.FullName, reason);
        _ = _alerts.RaiseAsync(OwnerAlertType.Order, $"merch-problem:{order.Id}:{kind}",
            "A paid merch order is stuck", reason, "/admin/other-tools?tab=merch");
    }

    private void NotifyOrderPlaced(Order order, string? buyerEmail)
    {
        var rows = order.Items
            .Select(i => (
                Title: i.Quantity > 1 ? $"{i.ListingTitle} × {i.Quantity}" : i.ListingTitle,
                Price: i.Price * i.Quantity,
                i.Currency))
            .ToList();
        if (order.ShippingAmount > 0)
        {
            rows.Add((Title: "Shipping", Price: order.ShippingAmount, order.Currency));
        }

        var address = order.ShippingAddress;
        var addressFormatted =
            $"{address.Line1}\n{(string.IsNullOrEmpty(address.Line2) ? "" : address.Line2 + "\n")}{address.City}, {address.State} {address.PostalCode}\n{address.Country}";

        if (!string.IsNullOrEmpty(buyerEmail))
        {
            _ = _emailService.SendOrderConfirmationToBuyerAsync(
                buyerEmail, order.Id!, rows, order.TotalAmount, address.FullName, addressFormatted);
        }

        _ = _alerts.OrderAsync(order, address.FullName);
        _ = _emailService.SendNewOrderNotificationToSellerAsync(
            order.Id!, rows, order.TotalAmount, address.FullName, addressFormatted,
            "Stripe — merch, printed and shipped by Printful");
    }

    // ---------------------------------------------------------------------------------
    // Printful
    // ---------------------------------------------------------------------------------

    /// <summary>
    /// Sends a paid order to Printful, once. Never throws: a failure is written onto the
    /// order and emailed to the shop, and the order can be sent again from the admin.
    /// </summary>
    public async Task<Order> SubmitToPrintfulAsync(Order order, string? buyerEmail = null)
    {
        if (order.Id == null || order.OrderType != OrderType.Merch) return order;

        if (!await _mongoDbService.ClaimPrintfulSubmissionAsync(order.Id))
        {
            // Already sent, or another caller is sending it right now.
            return await _mongoDbService.GetOrderByIdAsync(order.Id) ?? order;
        }

        var printful = order.Printful ?? new PrintfulFulfillment();
        try
        {
            if (buyerEmail == null && order.UserId != null)
            {
                buyerEmail = (await _mongoDbService.GetUserByIdAsync(order.UserId))?.Email;
            }

            var (recipient, addressError) = PrintfulAddress.ToRecipient(order.ShippingAddress, buyerEmail ?? order.GuestEmail);
            if (recipient == null) throw new PrintfulException(addressError ?? "The shipping address could not be read.");

            var lines = order.Items
                .Where(i => i.PrintfulSyncVariantId.HasValue)
                .Select(i => new PrintfulOrderLine(i.PrintfulSyncVariantId!.Value, i.Quantity, i.Price))
                .ToList();
            if (lines.Count == 0) throw new PrintfulException("The order has no printable items.");

            // An earlier attempt may have reached Printful and lost the answer on the way
            // back. Picking that order up, rather than creating another, is what keeps a
            // retry from printing the shirt twice.
            var remote = await _printful.GetOrderByExternalIdAsync(order.Id)
                ?? await _printful.CreateDraftOrderAsync(order.Id, printful.ShippingMethod, recipient, lines)
                ?? throw new PrintfulException("Printful accepted the order but sent nothing back.");

            // Kept before confirming: if the confirm fails, the order still knows its draft.
            printful.OrderId = remote.Id;
            printful.Cost = remote.Costs?.ParsedTotal() ?? printful.Cost;

            if (AutoConfirm && remote.Status == PrintfulStatus.Draft)
            {
                remote = await _printful.ConfirmOrderAsync(remote.Id) ?? remote;
            }

            printful.Status = string.IsNullOrEmpty(remote.Status) ? PrintfulStatus.Pending : remote.Status;
            printful.Cost = remote.Costs?.ParsedTotal() ?? printful.Cost;
            printful.Error = null;
            printful.SubmittedAt = DateTime.UtcNow;

            _logger.LogInformation(
                "Merch order {OrderId} is with Printful as {PrintfulOrderId} ({Status})",
                order.Id, printful.OrderId, printful.Status);
        }
        catch (Exception ex)
        {
            // Anything at all going wrong here must leave the order marked as not sent,
            // never stuck half-way: the buyer has already paid.
            printful.Status = PrintfulStatus.SubmitFailed;
            printful.Error = ex is PrintfulException ? ex.Message : "Unexpected error while sending the order to Printful.";
            _logger.LogError(ex, "Merch order {OrderId} could not be sent to Printful", order.Id);
            TellOwnerOfProblem(order, printful.Status, printful.Error);
        }

        await _mongoDbService.SetOrderPrintfulAsync(order.Id, printful);
        order.Printful = printful;
        return order;
    }

    /// <summary>
    /// Asks Printful where an order stands and copies the answer here. When Printful has
    /// shipped it, the tracking number goes on the order and the buyer is told, once.
    /// </summary>
    public async Task<Order> RefreshFromPrintfulAsync(Order order)
    {
        if (order.Id == null || order.OrderType != OrderType.Merch || order.Printful == null) return order;
        if (PrintfulStatus.CanSubmit(order.Printful.Status) || order.Printful.Status == PrintfulStatus.Submitting) return order;

        var remote = await _printful.GetOrderByExternalIdAsync(order.Id);
        if (remote == null) return order;

        var printful = order.Printful;
        var previousStatus = printful.Status;
        printful.OrderId = remote.Id;
        printful.Status = string.IsNullOrEmpty(remote.Status) ? printful.Status : remote.Status;
        printful.Cost = remote.Costs?.ParsedTotal() ?? printful.Cost;

        var shipment = remote.Shipments.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.TrackingNumber));
        if (shipment != null)
        {
            printful.TrackingUrl = shipment.TrackingUrl ?? printful.TrackingUrl;
        }

        await _mongoDbService.SetOrderPrintfulAsync(order.Id, printful);

        if (shipment != null && string.IsNullOrEmpty(order.TrackingNumber))
        {
            var carrier = MerchRules.NormalizeCarrier(shipment.Carrier);
            if (carrier.Length == 0) carrier = "Carrier";
            var tracking = shipment.TrackingNumber!.Trim();

            await _mongoDbService.UpdateOrderTrackingAsync(order.Id, carrier, tracking);
            order.TrackingCarrier = carrier;
            order.TrackingNumber = tracking;
            order.Status = "shipped";

            var email = order.UserId != null
                ? (await _mongoDbService.GetUserByIdAsync(order.UserId))?.Email
                : order.GuestEmail;
            if (!string.IsNullOrEmpty(email))
            {
                _ = _emailService.SendOrderShippedNotificationAsync(
                    email, order.Id, carrier, tracking,
                    order.Items.Select(i => i.Quantity > 1 ? $"{i.ListingTitle} × {i.Quantity}" : i.ListingTitle).ToList(),
                    shipment.TrackingUrl);
            }

            _logger.LogInformation("Merch order {OrderId} shipped: {Carrier} {Tracking}", order.Id, carrier, tracking);
        }

        // Printful giving up on an order after accepting it (artwork problem, address it
        // cannot deliver to, a cancellation) leaves a paid order nobody is making.
        if (printful.Status != previousStatus
            && printful.Status is PrintfulStatus.Failed or PrintfulStatus.Canceled or PrintfulStatus.OnHold)
        {
            TellOwnerOfProblem(order, printful.Status,
                $"Printful now reports this order as \"{printful.Status}\". Open it in Printful to see why.");
        }

        return order;
    }

    private static OrderShippingAddress ReadShippingAddress(Session session)
    {
        var metadata = session.Metadata ?? new Dictionary<string, string>();
        return new OrderShippingAddress
        {
            FullName = metadata.GetValueOrDefault("shipping_name", ""),
            Line1 = metadata.GetValueOrDefault("shipping_line1", ""),
            Line2 = metadata.GetValueOrDefault("shipping_line2", ""),
            City = metadata.GetValueOrDefault("shipping_city", ""),
            State = metadata.GetValueOrDefault("shipping_state", ""),
            PostalCode = metadata.GetValueOrDefault("shipping_postal_code", ""),
            Country = metadata.GetValueOrDefault("shipping_country", "")
        };
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// Keeps merch orders up to date without relying on Printful's webhook alone: every half
/// hour it asks Printful about each order it has not finished. A missed webhook then
/// costs a short delay on the tracking email rather than the email itself.
/// </summary>
public class MerchFulfillmentSyncService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(30);

    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<MerchFulfillmentSyncService> _logger;

    public MerchFulfillmentSyncService(IServiceProvider serviceProvider, ILogger<MerchFulfillmentSyncService> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await RefreshOpenOrdersAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error refreshing merch orders from Printful");
                }

                await Task.Delay(Interval, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    private async Task RefreshOpenOrdersAsync(CancellationToken stoppingToken)
    {
        var printful = _serviceProvider.GetRequiredService<PrintfulClient>();
        if (!printful.IsConfigured) return;

        var mongo = _serviceProvider.GetRequiredService<MongoDbService>();
        var merch = _serviceProvider.GetRequiredService<MerchOrderService>();

        foreach (var order in await mongo.GetOpenPrintfulOrdersAsync(MerchOrderService.OpenOrderMaxAgeDays))
        {
            if (stoppingToken.IsCancellationRequested) return;
            try
            {
                await merch.RefreshFromPrintfulAsync(order);
            }
            catch (PrintfulException ex)
            {
                _logger.LogWarning("Could not refresh merch order {OrderId}: {Reason}", order.Id, ex.Message);
            }

            // Well inside Printful's rate limit however many orders are open.
            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
        }
    }
}
