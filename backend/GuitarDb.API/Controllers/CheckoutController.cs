using GuitarDb.API.DTOs;
using GuitarDb.API.Models;
using GuitarDb.API.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Stripe;
using Stripe.Checkout;
using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

namespace GuitarDb.API.Controllers;

[ApiController]
[Route("api/checkout")]
public class CheckoutController : ControllerBase
{
    private readonly MongoDbService _mongoDbService;
    private readonly IConfiguration _configuration;
    private readonly ILogger<CheckoutController> _logger;
    private readonly EmailService _emailService;
    private readonly ReservationService _reservationService;
    private readonly DepositService _depositService;
    private readonly InPersonCheckoutService _inPersonCheckout;
    private readonly StripePayoutService _stripePayout;
    private readonly MerchOrderService _merchOrders;
    private readonly IWebHostEnvironment _environment;

    private readonly OwnerAlertService _alerts;

    public CheckoutController(
        MongoDbService mongoDbService,
        IConfiguration configuration,
        ILogger<CheckoutController> logger,
        EmailService emailService,
        ReservationService reservationService,
        DepositService depositService,
        InPersonCheckoutService inPersonCheckout,
        StripePayoutService stripePayout,
        MerchOrderService merchOrders,
        IWebHostEnvironment environment,
        OwnerAlertService alerts)
    {
        _alerts = alerts;
        _stripePayout = stripePayout;
        _merchOrders = merchOrders;
        _environment = environment;
        _mongoDbService = mongoDbService;
        _configuration = configuration;
        _logger = logger;
        _emailService = emailService;
        _reservationService = reservationService;
        _depositService = depositService;
        _inPersonCheckout = inPersonCheckout;
    }

    private string FrontendUrl() =>
        (_configuration["FrontendUrl"] ?? "http://localhost:3000").TrimEnd('/');

    /// <summary>
    /// Reservation gate. Called at ALL THREE enforcement points — cart/session creation,
    /// payment-order creation, and again immediately before the order is written at
    /// capture. Re-checking at capture is what stops a stale session or a copied cart
    /// from buying a guitar that is promised to someone else.
    ///
    /// Returns null when the purchase may proceed, or the IActionResult to return.
    /// </summary>
    private async Task<IActionResult?> EnforceReservationsAsync(List<string> listingIds, string? userId)
    {
        var eligibility = await _reservationService.CheckPurchaseEligibilityAsync(listingIds, userId);
        if (eligibility.Allowed) return null;

        _logger.LogWarning(
            "Blocked checkout for user {UserId}: {Reason}",
            userId ?? "(anonymous)", eligibility.Reason);

        // 403 for "not yours"; the message never identifies the holder.
        return new ObjectResult(new
        {
            error = eligibility.Message ?? ReservationService.GenericHoldMessage,
            reason = eligibility.Reason.ToString()
        })
        {
            StatusCode = StatusCodes.Status403Forbidden
        };
    }

    /// <summary>
    /// Resolves what each listing costs this user, using the reservation's locked terms
    /// when they hold it. Never trusts a price from the browser.
    /// </summary>
    private async Task<Dictionary<string, decimal>> ResolveChargeAmountsAsync(
        List<MyListing> listings, string? userId)
    {
        var reservations = await _mongoDbService.GetActiveReservationsByListingIdsAsync(
            listings.Select(l => l.Id!));

        var result = new Dictionary<string, decimal>();
        foreach (var listing in listings)
        {
            reservations.TryGetValue(listing.Id!, out var reservation);
            result[listing.Id!] = ReservationService.ResolveChargeAmount(listing, reservation, userId);
        }

        return result;
    }

    /// <summary>
    /// Runs once an order has been written, for every way an order gets written (the
    /// success page, the Stripe webhook, PayPal capture). Spends the store credit the
    /// checkout was priced with, and compares what was actually paid against what the
    /// order is worth. The money is already taken by now, so nothing is refused: an order
    /// that does not add up is held as "pending" with a note for the shop to look at
    /// before anything ships.
    /// </summary>
    private async Task SettleCreditAndReviewAsync(
        Order order, List<MyListing> listingsBeforeSale, decimal expectedCharge, decimal actualCharge, string creditReference)
    {
        var problems = new List<string>();

        if (order.StoreCreditApplied > 0)
        {
            // The debit only succeeds while the balance covers it, so credit that was
            // priced into several open checkouts is spent by the first and missed here.
            var debited = order.UserId != null && await _mongoDbService.DebitUserStoreCreditAsync(
                order.UserId, order.StoreCreditApplied, creditReference, null);
            if (!debited)
            {
                problems.Add($"${order.StoreCreditApplied:N2} of store credit was taken off the price but could not be debited (the balance no longer covered it).");
            }
        }

        expectedCharge = Math.Max(0m, expectedCharge);
        if (actualCharge < expectedCharge - 0.01m)
        {
            problems.Add($"The buyer paid ${actualCharge:N2} but ${expectedCharge:N2} was due at the time the order was recorded.");
        }

        foreach (var sold in listingsBeforeSale.Where(l => l.Disabled))
        {
            problems.Add($"\"{sold.ListingTitle}\" was already marked sold when this payment arrived.");
        }

        if (problems.Count == 0 || order.Id == null) return;

        var note = "NEEDS REVIEW before shipping: " + string.Join(" ", problems);
        _logger.LogError("Order {OrderId} held for review: {Note}", order.Id, note);
        await _mongoDbService.HoldOrderForReviewAsync(order.Id, note);
        order.Status = "pending";
        order.AdminNotes = note;
    }

    private record AppliedDiscount(string Code, decimal PercentOff, decimal? MaxAmountOff, decimal Amount);

    /// <summary>
    /// Works out what a typed discount code takes off this cart. Returns neither a
    /// discount nor an error when no code was typed. A guitar the buyer has a deal on
    /// (accepted offer, lower agreed price, deposit) already has agreed terms, so the
    /// code only counts the guitars being bought at their listing price, which includes
    /// one simply held for them at that price.
    /// </summary>
    private async Task<(AppliedDiscount? Discount, string? Error)> ResolveDiscountAsync(
        string? typedCode, List<MyListing> listings, Dictionary<string, decimal> chargeAmounts, string? userId)
    {
        var normalized = DiscountRules.Normalize(typedCode);
        if (normalized.Length == 0) return (null, null);

        var code = await _mongoDbService.GetDiscountCodeAsync(normalized);
        var usesByUser = code != null && userId != null
            ? await _mongoDbService.CountDiscountRedemptionsByUserAsync(normalized, userId)
            : 0;

        var isNewCustomer = code is not { NewCustomersOnly: true } || userId == null
            || !await _mongoDbService.HasBoughtGuitarAsync(userId);

        var check = DiscountRules.Evaluate(code, DateTime.UtcNow, userId, usesByUser, isNewCustomer);
        if (!check.Valid) return (null, check.Error);

        var reservations = await _mongoDbService.GetActiveReservationsByListingIdsAsync(
            listings.Select(l => l.Id!));

        var eligiblePrices = listings
            .Where(l =>
            {
                reservations.TryGetValue(l.Id!, out var reservation);
                return ReservationService.AllowsDiscountCode(l, reservation, userId);
            })
            .Select(l => chargeAmounts.GetValueOrDefault(l.Id!, l.Price));

        var amount = DiscountRules.ComputeDiscount(eligiblePrices, code!.PercentOff, code.MaxAmountOff);
        if (amount <= 0m) return (null, DiscountRules.NoEligibleItems);

        return (new AppliedDiscount(normalized, code.PercentOff, code.MaxAmountOff, amount), null);
    }

    /// <summary>Copies the discount a Stripe session was created with onto the order.</summary>
    private static void ReadDiscountFromMetadata(IDictionary<string, string>? metadata, Order order)
    {
        if (metadata == null) return;
        if (!metadata.TryGetValue("discount_code", out var code) || string.IsNullOrEmpty(code)) return;
        metadata.TryGetValue("discount_amount", out var amountText);
        if (!decimal.TryParse(amountText, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)
            || amount <= 0m)
        {
            return;
        }

        order.DiscountCode = code;
        order.DiscountAmount = amount;
    }

    /// <summary>
    /// Counts the order against its discount code. Called once the order exists; the
    /// money is already taken by then, so this never refuses anything.
    /// </summary>
    private async Task RecordDiscountRedemptionAsync(Order order)
    {
        if (string.IsNullOrEmpty(order.DiscountCode) || order.UserId == null || order.Id == null) return;

        await _mongoDbService.RecordDiscountRedemptionAsync(
            order.DiscountCode, order.UserId, order.Id, order.DiscountAmount);
    }

    /// <summary>
    /// Tells the checkout page what a code is worth on this cart before any payment is
    /// started. The same check runs again when the payment is created.
    /// </summary>
    [HttpPost("discount/quote")]
    [EnableRateLimiting("public-write")]
    public async Task<IActionResult> QuoteDiscount([FromBody] DiscountQuoteRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Code))
        {
            return BadRequest(new { error = "Enter a discount code." });
        }

        var listingIds = (request.Items ?? new List<CartItem>()).Select(i => i.ListingId).Distinct().ToList();
        var listings = listingIds.Count > 0
            ? await _mongoDbService.GetListingsByIdsAsync(listingIds)
            : new List<MyListing>();
        if (listings.Count == 0)
        {
            return BadRequest(new { error = "Cart is empty" });
        }

        var userId = GetUserIdIfAuthenticated();
        var chargeAmounts = await ResolveChargeAmountsAsync(listings, userId);

        var (discount, error) = await ResolveDiscountAsync(request.Code, listings, chargeAmounts, userId);
        if (discount == null)
        {
            return BadRequest(new { error = error ?? DiscountRules.NotValid });
        }

        // The checkout page re-quotes whenever the cart changes, so once a day per code.
        if (userId != null)
        {
            await _mongoDbService.LogActivityOncePerDayAsync(userId, "discount_applied",
                $"Applied discount code {discount.Code} ({discount.PercentOff:0.##}% off)");
        }

        return Ok(new
        {
            code = discount.Code,
            percentOff = discount.PercentOff,
            maxAmountOff = discount.MaxAmountOff,
            discountAmount = discount.Amount
        });
    }

    /// <summary>
    /// Gathers the deposit already paid on these listings by this user, plus the ids
    /// needed to tie the final order back to the deposit order and the reservation.
    /// </summary>
    private async Task<(decimal DepositApplied, List<string>? DepositOrderIds, List<string>? ReservationIds)>
        CollectReservationOrderLinksAsync(List<string> listingIds, string? userId)
    {
        if (userId == null) return (0m, null, null);

        decimal depositApplied = 0m;
        var depositOrderIds = new List<string>();
        var reservationIds = new List<string>();

        foreach (var listingId in listingIds)
        {
            var reservation = await _mongoDbService.GetActiveReservationByListingAsync(listingId);
            if (reservation == null || reservation.UserId != userId) continue;

            reservationIds.Add(reservation.Id!);
            depositApplied += reservation.DepositPaidAmount;

            if (!string.IsNullOrEmpty(reservation.DepositOrderId))
            {
                depositOrderIds.Add(reservation.DepositOrderId);
            }
        }

        return (
            depositApplied,
            depositOrderIds.Count > 0 ? depositOrderIds : null,
            reservationIds.Count > 0 ? reservationIds : null);
    }

    /// <summary>
    /// Marks reservations completed after a successful full purchase and links the order,
    /// so the deposit order and the balance order are tied together.
    /// </summary>
    private async Task CompleteReservationsForOrderAsync(List<string> listingIds, string? userId, string? orderId)
    {
        if (userId == null) return;

        foreach (var listingId in listingIds)
        {
            var reservation = await _mongoDbService.GetActiveReservationByListingAsync(listingId);
            if (reservation == null || reservation.UserId != userId) continue;

            await _reservationService.CompleteReservationAsync(reservation, orderId);
        }
    }

    /// <summary>
    /// The address the buyer typed at checkout. Read from the session, where it is always
    /// written; sessions created before that only have it on the payment, so fall back to
    /// that. A $0 store-credit checkout has no payment at all.
    /// </summary>
    private static OrderShippingAddress ReadShippingAddress(Session session)
    {
        var metadata = session.Metadata != null && session.Metadata.ContainsKey("shipping_line1")
            ? session.Metadata
            : session.PaymentIntent?.Metadata;

        if (metadata == null) return new OrderShippingAddress();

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

    [HttpPost]
    public async Task<IActionResult> CreateCheckoutSession([FromBody] CheckoutRequest request)
    {
        if (request.Items == null || request.Items.Count == 0)
        {
            return BadRequest(new { error = "Cart is empty" });
        }

        if (request.ShippingAddress == null)
        {
            return BadRequest(new { error = "Shipping address is required" });
        }

        var shipping = request.ShippingAddress;
        if (string.IsNullOrWhiteSpace(shipping.FullName) ||
            string.IsNullOrWhiteSpace(shipping.Line1) ||
            string.IsNullOrWhiteSpace(shipping.City) ||
            string.IsNullOrWhiteSpace(shipping.State) ||
            string.IsNullOrWhiteSpace(shipping.PostalCode) ||
            string.IsNullOrWhiteSpace(shipping.Country))
        {
            return BadRequest(new { error = "Please fill in all required shipping fields" });
        }

        var listingIds = request.Items.Select(i => i.ListingId).Distinct().ToList();
        var listings = await _mongoDbService.GetListingsByIdsAsync(listingIds);

        if (listings.Count == 0)
        {
            return BadRequest(new { error = "No valid listings found" });
        }

        // A sold or hidden guitar still exists as a record, so its id alone must not be
        // enough to open a payment for it.
        if (listings.Any(l => l.Disabled))
        {
            return BadRequest(new { error = "One of the guitars in your cart has already sold. Please remove it and try again." });
        }

        // Every listing is one guitar; a quantity from the browser is never used.
        foreach (var item in request.Items)
        {
            item.Quantity = 1;
        }

        var listingMap = listings.ToDictionary(l => l.Id!, l => l);

        var userId = GetUserIdIfAuthenticated();

        // Enforcement point 2 of 3: refuse to even create a payment session for a
        // guitar reserved for somebody else.
        var blocked = await EnforceReservationsAsync(listingIds, userId);
        if (blocked != null) return blocked;

        // Server-side pricing. Reserved items are charged their balance due
        // (agreed price - deposit paid - trade-in credit).
        var chargeAmounts = await ResolveChargeAmountsAsync(listings, userId);

        var lineItems = new List<SessionLineItemOptions>();
        var processedListingIds = new HashSet<string>();
        foreach (var item in request.Items)
        {
            // Skip duplicate listing IDs
            if (!processedListingIds.Add(item.ListingId))
            {
                continue;
            }

            if (!listingMap.TryGetValue(item.ListingId, out var listing))
            {
                _logger.LogWarning("Listing not found: {ListingId}", item.ListingId);
                continue;
            }

            var itemPrice = chargeAmounts.GetValueOrDefault(item.ListingId, listing.Price);

            lineItems.Add(new SessionLineItemOptions
            {
                PriceData = new SessionLineItemPriceDataOptions
                {
                    Currency = listing.Currency.ToLower(),
                    UnitAmount = (long)(itemPrice * 100),
                    ProductData = new SessionLineItemPriceDataProductDataOptions
                    {
                        Name = listing.ListingTitle,
                        Description = listing.Condition,
                        Images = listing.Images.Take(1).ToList()
                    }
                },
                Quantity = item.Quantity
            });
        }

        if (lineItems.Count == 0)
        {
            return BadRequest(new { error = "No valid items to checkout" });
        }

        var subtotal = lineItems.Sum(li => (li.PriceData?.UnitAmount ?? 0) * (li.Quantity ?? 1)) / 100m;

        // Discount code first, then store credit on what is left.
        var (discount, discountError) = await ResolveDiscountAsync(
            request.DiscountCode, listings, chargeAmounts, userId);
        if (discountError != null)
        {
            return BadRequest(new { error = discountError });
        }

        decimal storeCreditBalance = 0;
        string? storeCreditId = null;
        if (request.ApplyStoreCredit && userId != null)
        {
            var sc = await _mongoDbService.GetStoreCreditByUserAsync(userId);
            if (sc != null && sc.Balance > 0)
            {
                storeCreditBalance = sc.Balance;
                storeCreditId = sc.Id;
            }
        }

        var totals = CheckoutTotals.Compute(subtotal, discount?.Amount ?? 0m, storeCreditBalance, payPal: false);
        var storeCreditApplied = totals.StoreCreditApplied;

        if (storeCreditApplied > 0 && lineItems.Count > 0)
        {
            // Taken off the first guitar, spilling onto the next when the credit is larger
            // than one guitar's price, so the amount charged always matches the credit debited.
            var creditCentsLeft = (long)Math.Round(storeCreditApplied * 100m);
            foreach (var line in lineItems)
            {
                if (creditCentsLeft <= 0) break;
                var unitAmount = line.PriceData!.UnitAmount ?? 0;
                var taken = Math.Min(unitAmount, creditCentsLeft);
                if (taken <= 0) continue;

                line.PriceData.UnitAmount = unitAmount - taken;
                creditCentsLeft -= taken;
                // Reflect the credit in the description so the user sees it on Stripe's checkout
                line.PriceData.ProductData.Description =
                    $"{line.PriceData.ProductData.Description} (store credit -${taken / 100m:N2})";
            }
        }

        // On the session as well as the payment: a checkout paid entirely by store credit
        // is $0, Stripe creates no payment for it, and the address would be lost.
        var shippingMetadata = new Dictionary<string, string>
        {
            { "shipping_name", shipping.FullName },
            { "shipping_line1", shipping.Line1 },
            { "shipping_line2", shipping.Line2 ?? "" },
            { "shipping_city", shipping.City },
            { "shipping_state", shipping.State },
            { "shipping_postal_code", shipping.PostalCode },
            { "shipping_country", shipping.Country }
        };

        StripeConfiguration.ApiKey = _configuration["Stripe:SecretKey"];

        // Stripe has no negative line items, so the discount goes on as a single-use
        // coupon for the exact amount. That is what gives it its own line on the Stripe page.
        List<SessionDiscountOptions>? stripeDiscounts = null;
        if (discount != null)
        {
            var couponName = $"Code {discount.Code}";
            var coupon = await new CouponService().CreateAsync(new CouponCreateOptions
            {
                AmountOff = (long)Math.Round(discount.Amount * 100m),
                Currency = lineItems.First().PriceData.Currency,
                Duration = "once",
                MaxRedemptions = 1,
                Name = couponName.Length > 40 ? couponName[..40] : couponName
            });
            stripeDiscounts = new List<SessionDiscountOptions>
            {
                new SessionDiscountOptions { Coupon = coupon.Id }
            };
        }

        var options = new SessionCreateOptions
        {
            PaymentMethodTypes = new List<string> { "card" },
            LineItems = lineItems,
            Discounts = stripeDiscounts,
            Mode = "payment",
            // Same origin the buyer signed in on: the JWT lives in that origin's localStorage,
            // so sending Stripe back anywhere else looks like a logout.
            SuccessUrl = $"{FrontendUrl()}/checkout/success?session_id={{CHECKOUT_SESSION_ID}}",
            CancelUrl = $"{FrontendUrl()}/checkout/cancel",
            ShippingOptions = new List<SessionShippingOptionOptions>
            {
                new SessionShippingOptionOptions
                {
                    ShippingRateData = new SessionShippingOptionShippingRateDataOptions
                    {
                        Type = "fixed_amount",
                        FixedAmount = new SessionShippingOptionShippingRateDataFixedAmountOptions
                        {
                            Amount = 0,
                            Currency = lineItems.First().PriceData.Currency
                        },
                        DisplayName = "Free Shipping"
                    }
                }
            },
            PaymentIntentData = new SessionPaymentIntentDataOptions
            {
                Metadata = new Dictionary<string, string>(shippingMetadata)
            },
            Metadata = new Dictionary<string, string>(shippingMetadata)
            {
                { "listing_ids", string.Join(",", listingIds) },
                { "user_id", userId ?? "" },
                { "store_credit_applied", storeCreditApplied.ToString("F2") },
                { "store_credit_id", storeCreditId ?? "" },
                { "discount_code", discount?.Code ?? "" },
                { "discount_amount", (discount?.Amount ?? 0m).ToString("F2", CultureInfo.InvariantCulture) }
            }
        };

        var service = new SessionService();
        var session = await service.CreateAsync(options);

        _logger.LogInformation("Created Stripe checkout session: {SessionId}", session.Id);

        return Ok(new CheckoutResponse
        {
            SessionUrl = session.Url,
            SessionId = session.Id
        });
    }

    [HttpPost("complete")]
    public async Task<IActionResult> CompleteCheckout([FromBody] CompleteCheckoutRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.SessionId))
        {
            return BadRequest(new { error = "Session ID is required" });
        }

        try
        {
            var existingOrder = await _mongoDbService.GetOrderBySessionIdAsync(request.SessionId);
            if (existingOrder != null)
            {
                _logger.LogInformation("Order already exists for session: {SessionId}", request.SessionId);
                return Ok(new { success = true, message = "Order already processed", orderId = existingOrder.Id });
            }

            StripeConfiguration.ApiKey = _configuration["Stripe:SecretKey"];

            var sessionService = new SessionService();
            var session = await sessionService.GetAsync(request.SessionId, new SessionGetOptions
            {
                Expand = new List<string> { "payment_intent", "customer_details" }
            });

            if (session.PaymentStatus != "paid" && session.PaymentStatus != "no_payment_required")
            {
                return BadRequest(new { error = "Payment not completed" });
            }

            // An in-person sale has its own settlement: no account, no cart, its own
            // status rules. Handled here too so the admin's success page is not the only
            // thing standing between a captured payment and a recorded order.
            if (InPersonCheckoutService.IsInPersonSession(session))
            {
                var inPersonOrder = await _inPersonCheckout.SettleSessionAsync(session);
                return inPersonOrder == null
                    ? BadRequest(new { error = "Could not record this sale." })
                    : Ok(new { success = true, message = "In-person sale recorded", orderId = inPersonOrder.Id });
            }

            // Merch is not a guitar: nothing to mark sold, and the order goes to Printful
            // to be printed. Its own service records it.
            if (MerchOrderService.IsMerchSession(session))
            {
                var merchOrder = await _merchOrders.SettleSessionAsync(session);
                return merchOrder == null
                    ? BadRequest(new { error = "Could not record this order. Please contact us." })
                    : Ok(new { success = true, message = "Merch order recorded", orderId = merchOrder.Id });
            }

            // A deposit session also carries listing_ids, but it paid for the deposit
            // only. It is settled as a deposit and never as the sale of the guitar.
            if (session.Metadata.TryGetValue("order_type", out var completeOrderType)
                && completeOrderType == OrderType.Deposit)
            {
                session.Metadata.TryGetValue("reservation_id", out var depositReservationId);
                var depositOrder = string.IsNullOrEmpty(depositReservationId)
                    ? null
                    : await _depositService.SettleStripeDepositSessionAsync(session, depositReservationId);
                return depositOrder == null
                    ? BadRequest(new { error = "Could not record this deposit. Please contact us." })
                    : Ok(new { success = true, message = "Deposit recorded", orderId = depositOrder.Id });
            }

            if (!session.Metadata.TryGetValue("listing_ids", out var listingIdsString))
            {
                return BadRequest(new { error = "Invalid session data" });
            }

            var listingIds = listingIdsString.Split(',', StringSplitOptions.RemoveEmptyEntries).Distinct().ToList();
            if (listingIds.Count == 0)
            {
                return BadRequest(new { error = "No items found in session" });
            }

            var listings = await _mongoDbService.GetListingsByIdsAsync(listingIds);
            var listingMap = listings.ToDictionary(l => l.Id!, l => l);

            // Get user_id from session metadata (stored during checkout creation)
            // This is more reliable than JWT since token may not be present after Stripe redirect
            session.Metadata.TryGetValue("user_id", out var userId);
            if (string.IsNullOrEmpty(userId)) userId = null;

            // Enforcement point 3 of 3: re-validate immediately before the order is written.
            // A session created minutes ago may now be for a guitar that got reserved,
            // or the hold may have expired in the meantime.
            var blockedAtCapture = await EnforceReservationsAsync(listingIds, userId);
            if (blockedAtCapture != null) return blockedAtCapture;

            // Recompute prices server-side rather than trusting the session.
            var chargeAmounts = await ResolveChargeAmountsAsync(listings, userId);

            var paymentIntent = session.PaymentIntent;
            var shippingAddress = ReadShippingAddress(session);

            var orderItems = new List<OrderItem>();
            decimal totalAmount = 0;
            string currency = "USD";

            foreach (var listingId in listingIds)
            {
                if (listingMap.TryGetValue(listingId, out var listing))
                {
                    var itemPrice = chargeAmounts.GetValueOrDefault(listingId, listing.Price);

                    orderItems.Add(new OrderItem
                    {
                        ListingId = listing.Id!,
                        ListingTitle = listing.ListingTitle,
                        Price = itemPrice,
                        Currency = listing.Currency,
                        Quantity = 1
                    });
                    totalAmount += itemPrice;
                    currency = listing.Currency;
                }
            }

            // Link any deposit already paid on these listings so the paper trail is complete.
            var (depositApplied, depositOrderIds, reservationIds) =
                await CollectReservationOrderLinksAsync(listingIds, userId);

            var order = new Order
            {
                StripeSessionId = session.Id,
                StripePaymentIntentId = paymentIntent?.Id,
                Items = orderItems,
                ShippingAddress = shippingAddress,
                TotalAmount = totalAmount,
                Currency = currency,
                Status = "completed",
                UserId = userId,
                DepositApplied = depositApplied,
                DepositOrderIds = depositOrderIds,
                ReservationIds = reservationIds
            };

            // Apply store credit debit if metadata indicates credit was used
            session.Metadata.TryGetValue("store_credit_applied", out var creditAppliedStr);
            session.Metadata.TryGetValue("store_credit_id", out var creditIdStr);
            decimal.TryParse(creditAppliedStr, NumberStyles.Number, CultureInfo.InvariantCulture, out var creditApplied);
            order.StoreCreditApplied = creditApplied;
            order.StoreCreditId = string.IsNullOrEmpty(creditIdStr) ? null : creditIdStr;

            ReadDiscountFromMetadata(session.Metadata, order);

            await _mongoDbService.CreateOrderAsync(order);
            _logger.LogInformation("Created order {OrderId} for session {SessionId}", order.Id, session.Id);

            await SettleCreditAndReviewAsync(
                order, listings,
                expectedCharge: totalAmount - order.DiscountAmount - creditApplied,
                actualCharge: (session.AmountTotal ?? 0) / 100m,
                creditReference: $"order {order.StripeSessionId}");

            await RecordDiscountRedemptionAsync(order);

            if (userId != null)
            {
                await _mongoDbService.LogActivityAsync(userId, "order_placed",
                    $"Placed an order — ${order.TotalAmount:N2} ({order.Items.Count} item{(order.Items.Count == 1 ? "" : "s")}, card)");
            }

            await _mongoDbService.DisableListingsByIdsAsync(listingIds);
            await _mongoDbService.MarkListingsSoldInTransactionsAsync(listingIds, DateTime.UtcNow);
            await _stripePayout.FillRevenueForOrderAsync(order);
            _logger.LogInformation("Disabled {Count} listings after successful checkout", listingIds.Count);

            // Reservation fulfilled: status -> Completed, linked to this order.
            await CompleteReservationsForOrderAsync(listingIds, userId, order.Id);

            // Remove pending cart items for purchased listings (from accepted offers)
            foreach (var item in order.Items)
            {
                await _mongoDbService.DeletePendingCartItemByListingAsync(item.ListingId);
            }
            _logger.LogInformation("Cleaned up pending cart items for {Count} listings", order.Items.Count);

            // Auto-reject all active offers on the purchased listings (legacy offers collection)
            var rejectedOffers = await _mongoDbService.RejectAllOffersOnListingsAsync(listingIds);
            if (rejectedOffers.Count > 0)
            {
                _logger.LogInformation("Auto-rejected {Count} offers due to checkout purchase", rejectedOffers.Count);

                // Send rejection emails to all affected buyers
                foreach (var rejectedOffer in rejectedOffers)
                {
                    var buyer = await _mongoDbService.GetUserByIdAsync(rejectedOffer.BuyerId);
                    var listing = listingMap.GetValueOrDefault(rejectedOffer.ListingId);
                    if (buyer?.Email != null && listing != null)
                    {
                        _ = _emailService.SendOfferRejectedNotificationAsync(
                            buyer.Email,
                            listing.ListingTitle,
                            rejectedOffer.CurrentOfferAmount,
                            "This item was purchased by another buyer.");
                    }
                }
            }

            // Auto-reject all active conversation-based offers on the purchased listings
            var rejectedConversations = await _mongoDbService.RejectAllConversationOffersOnListingsAsync(listingIds);
            if (rejectedConversations.Count > 0)
            {
                _logger.LogInformation("Auto-rejected {Count} conversation offers due to checkout purchase", rejectedConversations.Count);

                // Send rejection emails to all affected buyers
                foreach (var conversation in rejectedConversations)
                {
                    if (conversation.ActiveOfferBy != null && conversation.ListingId != null)
                    {
                        var buyer = await _mongoDbService.GetUserByIdAsync(conversation.ActiveOfferBy);
                        var listing = listingMap.GetValueOrDefault(conversation.ListingId);
                        if (buyer?.Email != null && listing != null && conversation.ActiveOfferAmount.HasValue)
                        {
                            _ = _emailService.SendOfferRejectedNotificationAsync(
                                buyer.Email,
                                listing.ListingTitle,
                                conversation.ActiveOfferAmount.Value,
                                "This item was purchased by another buyer.");
                        }
                    }
                }
            }

            // Send order confirmation emails
            var orderUser = userId != null ? await _mongoDbService.GetUserByIdAsync(userId) : null;
            var itemsForEmail = orderItems.Select(i => (i.ListingTitle, i.Price, i.Currency)).ToList();
            var shippingAddressFormatted = $"{shippingAddress.Line1}\n{(string.IsNullOrEmpty(shippingAddress.Line2) ? "" : shippingAddress.Line2 + "\n")}{shippingAddress.City}, {shippingAddress.State} {shippingAddress.PostalCode}\n{shippingAddress.Country}";

            // Send confirmation to buyer
            if (orderUser?.Email != null)
            {
                _ = _emailService.SendOrderConfirmationToBuyerAsync(
                    orderUser.Email,
                    order.Id!,
                    itemsForEmail,
                    totalAmount,
                    shippingAddress.FullName,
                    shippingAddressFormatted,
                    order.StoreCreditApplied,
                    order.DepositApplied,
                    order.DiscountAmount,
                    order.DiscountCode);
            }

            // Send notification to seller
            _ = _alerts.OrderAsync(order, shippingAddress.FullName);
            _ = _emailService.SendNewOrderNotificationToSellerAsync(
                order.Id!,
                itemsForEmail,
                totalAmount,
                shippingAddress.FullName,
                shippingAddressFormatted,
                "Stripe",
                order.StoreCreditApplied,
                order.DepositApplied,
                order.DiscountAmount,
                order.DiscountCode);

            return Ok(new { success = true, message = "Checkout completed successfully", orderId = order.Id });
        }
        catch (StripeException ex)
        {
            _logger.LogError(ex, "Stripe error while completing checkout");
            return BadRequest(new { error = "Failed to verify payment" });
        }
    }

    [HttpPost("paypal/create")]
    public async Task<IActionResult> CreatePayPalOrder([FromBody] CheckoutRequest request)
    {
        if (request.Items == null || request.Items.Count == 0)
        {
            return BadRequest(new { error = "Cart is empty" });
        }

        if (request.ShippingAddress == null)
        {
            return BadRequest(new { error = "Shipping address is required" });
        }

        var shipping = request.ShippingAddress;
        if (string.IsNullOrWhiteSpace(shipping.FullName) ||
            string.IsNullOrWhiteSpace(shipping.Line1) ||
            string.IsNullOrWhiteSpace(shipping.City) ||
            string.IsNullOrWhiteSpace(shipping.State) ||
            string.IsNullOrWhiteSpace(shipping.PostalCode) ||
            string.IsNullOrWhiteSpace(shipping.Country))
        {
            return BadRequest(new { error = "Please fill in all required shipping fields" });
        }

        // PayPal takes an ISO country code; guessing one would ship the order to the wrong country.
        if (!CountryCodes.TryResolve(shipping.Country, out var shippingCountryCode))
        {
            return BadRequest(new { error = "Please choose your country from the list in your shipping address" });
        }

        var listingIds = request.Items.Select(i => i.ListingId).Distinct().ToList();
        var listings = await _mongoDbService.GetListingsByIdsAsync(listingIds);

        if (listings.Count == 0)
        {
            return BadRequest(new { error = "No valid listings found" });
        }

        // A sold or hidden guitar still exists as a record, so its id alone must not be
        // enough to open a payment for it.
        if (listings.Any(l => l.Disabled))
        {
            return BadRequest(new { error = "One of the guitars in your cart has already sold. Please remove it and try again." });
        }

        // Every listing is one guitar; a quantity from the browser is never used.
        foreach (var item in request.Items)
        {
            item.Quantity = 1;
        }

        var listingMap = listings.ToDictionary(l => l.Id!, l => l);

        var userId = GetUserIdIfAuthenticated();

        // Enforcement point 2 of 3, PayPal path.
        var blocked = await EnforceReservationsAsync(listingIds, userId);
        if (blocked != null) return blocked;

        var chargeAmounts = await ResolveChargeAmountsAsync(listings, userId);

        decimal totalAmount = 0;
        string currency = "USD";
        var items = new List<object>();
        var processedListingIds = new HashSet<string>();

        foreach (var item in request.Items)
        {
            // Skip duplicate listing IDs
            if (!processedListingIds.Add(item.ListingId))
            {
                continue;
            }

            if (!listingMap.TryGetValue(item.ListingId, out var listing))
            {
                _logger.LogWarning("Listing not found: {ListingId}", item.ListingId);
                continue;
            }

            var itemPrice = chargeAmounts.GetValueOrDefault(item.ListingId, listing.Price);

            totalAmount += itemPrice * item.Quantity;
            currency = listing.Currency.ToUpper();

            items.Add(new
            {
                name = listing.ListingTitle.Length > 127 ? listing.ListingTitle.Substring(0, 127) : listing.ListingTitle,
                quantity = item.Quantity.ToString(),
                unit_amount = new
                {
                    currency_code = listing.Currency.ToUpper(),
                    value = itemPrice.ToString("F2")
                }
            });
        }

        if (items.Count == 0)
        {
            return BadRequest(new { error = "No valid items to checkout" });
        }

        // Discount code first, then store credit, then the fee on what is left to pay.
        var (discount, discountError) = await ResolveDiscountAsync(
            request.DiscountCode, listings, chargeAmounts, userId);
        if (discountError != null)
        {
            return BadRequest(new { error = discountError });
        }

        decimal storeCreditBalance = 0m;
        if (request.ApplyStoreCredit && userId != null)
        {
            var sc = await _mongoDbService.GetStoreCreditByUserAsync(userId);
            if (sc != null && sc.Balance > 0)
            {
                storeCreditBalance = sc.Balance;
            }
        }

        var totals = CheckoutTotals.Compute(totalAmount, discount?.Amount ?? 0m, storeCreditBalance, payPal: true);
        var discountAmount = totals.Discount;
        var storeCreditApplied = totals.StoreCreditApplied;
        var transactionFee = totals.Fee;

        // "userId|listingIds|storeCredit|discountAmount|discountCode". This is the only
        // thing PayPal hands back at capture, and it caps the field at 127 characters.
        var customId = string.Join("|",
            userId ?? "",
            string.Join(",", listingIds),
            storeCreditApplied.ToString("F2", CultureInfo.InvariantCulture),
            discountAmount.ToString("F2", CultureInfo.InvariantCulture),
            discount?.Code ?? "");
        if (customId.Length > 127)
        {
            return BadRequest(new { error = "That is too many guitars for one PayPal payment. Please pay by card, or split the order." });
        }
        items.Add(new
        {
            name = "PayPal Fee (3.5%)",
            quantity = "1",
            unit_amount = new
            {
                currency_code = currency,
                value = transactionFee.ToString("F2")
            }
        });
        var grandTotal = totals.AmountDue;

        try
        {
            var accessToken = await GetPayPalAccessToken();

            var itemTotal = totalAmount + transactionFee;
            // PayPal has one "discount" figure, so the code and store credit share it.
            var reductions = discountAmount + storeCreditApplied;
            object breakdown = reductions > 0
                ? (object)new
                {
                    item_total = new { currency_code = currency, value = itemTotal.ToString("F2") },
                    discount = new { currency_code = currency, value = reductions.ToString("F2") }
                }
                : new
                {
                    item_total = new { currency_code = currency, value = itemTotal.ToString("F2") }
                };

            var orderPayload = new
            {
                intent = "CAPTURE",
                purchase_units = new[]
                {
                    new
                    {
                        amount = new
                        {
                            currency_code = currency,
                            value = grandTotal.ToString("F2"),
                            breakdown
                        },
                        items = items,
                        custom_id = customId,
                        shipping = new
                        {
                            name = new { full_name = shipping.FullName },
                            address = new
                            {
                                address_line_1 = shipping.Line1,
                                address_line_2 = shipping.Line2 ?? "",
                                admin_area_2 = shipping.City,
                                admin_area_1 = shipping.State,
                                postal_code = shipping.PostalCode,
                                country_code = shippingCountryCode
                            }
                        }
                    }
                }
            };

            using var client = new HttpClient();
            var paypalMode = _configuration["PayPal:Mode"] ?? "sandbox";
            var baseUrl = paypalMode == "live"
                ? "https://api-m.paypal.com"
                : "https://api-m.sandbox.paypal.com";

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

            var content = new StringContent(
                JsonSerializer.Serialize(orderPayload),
                Encoding.UTF8,
                "application/json"
            );

            var response = await client.PostAsync($"{baseUrl}/v2/checkout/orders", content);
            var responseBody = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("PayPal order creation failed: {Response}", responseBody);
                return BadRequest(new { error = "Failed to create PayPal order" });
            }

            var orderResponse = JsonSerializer.Deserialize<JsonElement>(responseBody);
            var orderId = orderResponse.GetProperty("id").GetString();

            _logger.LogInformation("Created PayPal order: {OrderId}", orderId);

            return Ok(new { orderId });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating PayPal order");
            return BadRequest(new { error = "Failed to create PayPal order" });
        }
    }

    [HttpPost("paypal/capture")]
    public async Task<IActionResult> CapturePayPalOrder([FromBody] PayPalCaptureRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.OrderId))
        {
            return BadRequest(new { error = "Order ID is required" });
        }

        try
        {
            var existingOrder = await _mongoDbService.GetOrderByPayPalOrderIdAsync(request.OrderId);
            if (existingOrder != null)
            {
                _logger.LogInformation("Order already exists for PayPal order: {OrderId}", request.OrderId);
                return Ok(new { success = true, message = "Order already processed", orderId = existingOrder.Id });
            }

            var accessToken = await GetPayPalAccessToken();

            using var client = new HttpClient();
            var paypalMode = _configuration["PayPal:Mode"] ?? "sandbox";
            var baseUrl = paypalMode == "live"
                ? "https://api-m.paypal.com"
                : "https://api-m.sandbox.paypal.com";

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

            // Looked at before any money moves: a PayPal order opened for a deposit is not
            // a purchase and is turned away here, uncaptured.
            var lookup = await client.GetAsync($"{baseUrl}/v2/checkout/orders/{Uri.EscapeDataString(request.OrderId)}");
            if (!lookup.IsSuccessStatusCode)
            {
                return BadRequest(new { error = "Failed to capture PayPal payment" });
            }
            var lookedUp = JsonSerializer.Deserialize<JsonElement>(await lookup.Content.ReadAsStringAsync());
            var lookedUpCustomId = lookedUp.TryGetProperty("purchase_units", out var lookedUpUnits)
                    && lookedUpUnits.GetArrayLength() > 0
                    && lookedUpUnits[0].TryGetProperty("custom_id", out var lookedUpCustom)
                ? lookedUpCustom.GetString() ?? ""
                : "";
            if (lookedUpCustomId.StartsWith("deposit|", StringComparison.Ordinal))
            {
                return BadRequest(new { error = "This payment is a deposit. Please finish it from the deposit page." });
            }

            var content = new StringContent("{}", Encoding.UTF8, "application/json");
            var response = await client.PostAsync($"{baseUrl}/v2/checkout/orders/{Uri.EscapeDataString(request.OrderId)}/capture", content);
            var responseBody = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("PayPal capture failed: {Response}", responseBody);
                return BadRequest(new { error = "Failed to capture PayPal payment" });
            }

            var captureResponse = JsonSerializer.Deserialize<JsonElement>(responseBody);
            var status = captureResponse.GetProperty("status").GetString();

            if (status != "COMPLETED")
            {
                return BadRequest(new { error = "Payment not completed" });
            }

            var purchaseUnit = captureResponse.GetProperty("purchase_units")[0];
            var customId = purchaseUnit.GetProperty("payments")
                .GetProperty("captures")[0]
                .GetProperty("custom_id").GetString() ?? "";
            var captureId = purchaseUnit.GetProperty("payments")
                .GetProperty("captures")[0]
                .GetProperty("id").GetString();

            // Parse custom_id format:
            // "userId|listingId1,listingId2|storeCreditApplied|discountAmount|discountCode"
            // (orders created before discount codes existed stop after the third part).
            string? userId = null;
            string listingIdsString = customId;
            decimal storeCreditApplied = 0m;
            decimal discountAmount = 0m;
            string? discountCode = null;
            var parts = customId.Split('|');
            if (parts.Length >= 1) { userId = string.IsNullOrEmpty(parts[0]) ? null : parts[0]; }
            if (parts.Length >= 2) { listingIdsString = parts[1]; }
            if (parts.Length >= 3) { decimal.TryParse(parts[2], NumberStyles.Number, CultureInfo.InvariantCulture, out storeCreditApplied); }
            if (parts.Length >= 5 && !string.IsNullOrEmpty(parts[4])
                && decimal.TryParse(parts[3], NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedDiscount)
                && parsedDiscount > 0m)
            {
                discountAmount = parsedDiscount;
                discountCode = parts[4];
            }

            var listingIds = listingIdsString.Split(',', StringSplitOptions.RemoveEmptyEntries).Distinct().ToList();
            if (listingIds.Count == 0)
            {
                return BadRequest(new { error = "No items found in order" });
            }

            var listings = await _mongoDbService.GetListingsByIdsAsync(listingIds);
            var listingMap = listings.ToDictionary(l => l.Id!, l => l);

            // Enforcement point 3 of 3, PayPal path: re-validate right before writing the order.
            var blockedAtCapture = await EnforceReservationsAsync(listingIds, userId);
            if (blockedAtCapture != null) return blockedAtCapture;

            var chargeAmounts = await ResolveChargeAmountsAsync(listings, userId);

            // The money is captured by now, so nothing about the address may stop the order
            // being written. PayPal omits fields a country does not use (no state, no
            // postal code), and the buyer may have picked a different address at PayPal.
            var shippingAddress = ReadPayPalShippingAddress(purchaseUnit);
            if (string.IsNullOrWhiteSpace(shippingAddress.Line1))
            {
                var saved = userId != null
                    ? (await _mongoDbService.GetUserByIdAsync(userId))?.ShippingAddress
                    : null;

                if (saved != null && !string.IsNullOrWhiteSpace(saved.Line1))
                {
                    _logger.LogWarning(
                        "PayPal order {PayPalOrderId} came back without a shipping address; using the buyer's saved address",
                        request.OrderId);
                    shippingAddress = new OrderShippingAddress
                    {
                        FullName = string.IsNullOrWhiteSpace(saved.FullName) ? shippingAddress.FullName : saved.FullName,
                        Line1 = saved.Line1,
                        Line2 = saved.Line2,
                        City = saved.City,
                        State = saved.State,
                        PostalCode = saved.PostalCode,
                        Country = saved.Country
                    };
                }
                else
                {
                    _logger.LogError(
                        "PayPal order {PayPalOrderId} was captured with no shipping address; ask the buyer for it",
                        request.OrderId);
                }
            }

            var orderItems = new List<OrderItem>();
            decimal totalAmount = 0;
            string currency = "USD";

            foreach (var listingId in listingIds)
            {
                if (listingMap.TryGetValue(listingId, out var listing))
                {
                    var itemPrice = chargeAmounts.GetValueOrDefault(listingId, listing.Price);

                    orderItems.Add(new OrderItem
                    {
                        ListingId = listing.Id!,
                        ListingTitle = listing.ListingTitle,
                        Price = itemPrice,
                        Currency = listing.Currency,
                        Quantity = 1
                    });
                    totalAmount += itemPrice;
                    currency = listing.Currency;
                }
            }

            // The 3.5% PayPal fee, worked out exactly as it was when the payment was
            // created: on what was left after the discount code and store credit.
            var transactionFee = CheckoutTotals.Compute(
                totalAmount, discountAmount, storeCreditApplied, payPal: true).Fee;
            var grandTotal = totalAmount + transactionFee;

            // Link any deposit already paid so the paper trail is complete.
            var (depositApplied, depositOrderIds, reservationIds) =
                await CollectReservationOrderLinksAsync(listingIds, userId);

            var order = new Order
            {
                PaymentMethod = "paypal",
                PayPalOrderId = request.OrderId,
                PayPalCaptureId = captureId,
                Items = orderItems,
                ShippingAddress = shippingAddress,
                TotalAmount = grandTotal,
                Currency = currency,
                Status = "completed",
                UserId = userId,
                StoreCreditApplied = storeCreditApplied,
                DiscountCode = discountCode,
                DiscountAmount = discountAmount,
                DepositApplied = depositApplied,
                DepositOrderIds = depositOrderIds,
                ReservationIds = reservationIds
            };

            await _mongoDbService.CreateOrderAsync(order);
            _logger.LogInformation("Created order {OrderId} for PayPal order {PayPalOrderId}", order.Id, request.OrderId);

            decimal capturedAmount = 0m;
            if (purchaseUnit.GetProperty("payments").GetProperty("captures")[0].TryGetProperty("amount", out var capturedAmountJson)
                && capturedAmountJson.TryGetProperty("value", out var capturedValueJson))
            {
                decimal.TryParse(capturedValueJson.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out capturedAmount);
            }

            await SettleCreditAndReviewAsync(
                order, listings,
                expectedCharge: CheckoutTotals.Compute(totalAmount, discountAmount, storeCreditApplied, payPal: true).AmountDue,
                actualCharge: capturedAmount,
                creditReference: $"order {request.OrderId}");

            await RecordDiscountRedemptionAsync(order);

            if (userId != null)
            {
                await _mongoDbService.LogActivityAsync(userId, "order_placed",
                    $"Placed an order — ${order.TotalAmount:N2} ({order.Items.Count} item{(order.Items.Count == 1 ? "" : "s")}, PayPal)");
            }

            await _mongoDbService.DisableListingsByIdsAsync(listingIds);
            await _mongoDbService.MarkListingsSoldInTransactionsAsync(listingIds, DateTime.UtcNow);
            _logger.LogInformation("Disabled {Count} listings after successful PayPal checkout", listingIds.Count);

            // Reservation fulfilled: status -> Completed, linked to this order.
            await CompleteReservationsForOrderAsync(listingIds, userId, order.Id);

            // Remove pending cart items for purchased listings (from accepted offers)
            foreach (var item in order.Items)
            {
                await _mongoDbService.DeletePendingCartItemByListingAsync(item.ListingId);
            }
            _logger.LogInformation("Cleaned up pending cart items for {Count} listings", order.Items.Count);

            // Auto-reject all active offers on the purchased listings (legacy offers collection)
            var rejectedOffers = await _mongoDbService.RejectAllOffersOnListingsAsync(listingIds);
            if (rejectedOffers.Count > 0)
            {
                _logger.LogInformation("Auto-rejected {Count} offers due to PayPal checkout purchase", rejectedOffers.Count);

                // Send rejection emails to all affected buyers
                foreach (var rejectedOffer in rejectedOffers)
                {
                    var buyer = await _mongoDbService.GetUserByIdAsync(rejectedOffer.BuyerId);
                    var listing = listingMap.GetValueOrDefault(rejectedOffer.ListingId);
                    if (buyer?.Email != null && listing != null)
                    {
                        _ = _emailService.SendOfferRejectedNotificationAsync(
                            buyer.Email,
                            listing.ListingTitle,
                            rejectedOffer.CurrentOfferAmount,
                            "This item was purchased by another buyer.");
                    }
                }
            }

            // Auto-reject all active conversation-based offers on the purchased listings
            var rejectedConversations = await _mongoDbService.RejectAllConversationOffersOnListingsAsync(listingIds);
            if (rejectedConversations.Count > 0)
            {
                _logger.LogInformation("Auto-rejected {Count} conversation offers due to PayPal checkout purchase", rejectedConversations.Count);

                // Send rejection emails to all affected buyers
                foreach (var conversation in rejectedConversations)
                {
                    if (conversation.ActiveOfferBy != null && conversation.ListingId != null)
                    {
                        var buyer = await _mongoDbService.GetUserByIdAsync(conversation.ActiveOfferBy);
                        var listing = listingMap.GetValueOrDefault(conversation.ListingId);
                        if (buyer?.Email != null && listing != null && conversation.ActiveOfferAmount.HasValue)
                        {
                            _ = _emailService.SendOfferRejectedNotificationAsync(
                                buyer.Email,
                                listing.ListingTitle,
                                conversation.ActiveOfferAmount.Value,
                                "This item was purchased by another buyer.");
                        }
                    }
                }
            }

            // Send order confirmation emails
            var orderUser = userId != null ? await _mongoDbService.GetUserByIdAsync(userId) : null;
            var itemsForEmail = orderItems.Select(i => (i.ListingTitle, i.Price, i.Currency)).ToList();
            var shippingAddressFormatted = $"{shippingAddress.Line1}\n{(string.IsNullOrEmpty(shippingAddress.Line2) ? "" : shippingAddress.Line2 + "\n")}{shippingAddress.City}, {shippingAddress.State} {shippingAddress.PostalCode}\n{shippingAddress.Country}";

            // Send confirmation to buyer
            if (orderUser?.Email != null)
            {
                _ = _emailService.SendOrderConfirmationToBuyerAsync(
                    orderUser.Email,
                    order.Id!,
                    itemsForEmail,
                    totalAmount,
                    shippingAddress.FullName,
                    shippingAddressFormatted,
                    order.StoreCreditApplied,
                    order.DepositApplied,
                    order.DiscountAmount,
                    order.DiscountCode);
            }

            // Send notification to seller
            _ = _alerts.OrderAsync(order, shippingAddress.FullName);
            _ = _emailService.SendNewOrderNotificationToSellerAsync(
                order.Id!,
                itemsForEmail,
                totalAmount,
                shippingAddress.FullName,
                shippingAddressFormatted,
                "PayPal",
                order.StoreCreditApplied,
                order.DepositApplied,
                order.DiscountAmount,
                order.DiscountCode);

            return Ok(new { success = true, message = "Payment captured successfully", orderId = order.Id });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error capturing PayPal payment");
            return BadRequest(new { error = "Failed to capture payment" });
        }
    }

    /// <summary>
    /// The shipping address on a captured PayPal order. Every field is optional in PayPal's
    /// response, so a missing one reads as empty rather than throwing.
    /// </summary>
    private static OrderShippingAddress ReadPayPalShippingAddress(JsonElement purchaseUnit)
    {
        static string Text(JsonElement parent, string name) =>
            parent.ValueKind == JsonValueKind.Object
            && parent.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? ""
                : "";

        static JsonElement Child(JsonElement parent, string name) =>
            parent.ValueKind == JsonValueKind.Object
            && parent.TryGetProperty(name, out var value)
                ? value
                : default;

        var shipping = Child(purchaseUnit, "shipping");
        var address = Child(shipping, "address");

        return new OrderShippingAddress
        {
            FullName = Text(Child(shipping, "name"), "full_name"),
            Line1 = Text(address, "address_line_1"),
            Line2 = Text(address, "address_line_2"),
            City = Text(address, "admin_area_2"),
            State = Text(address, "admin_area_1"),
            PostalCode = Text(address, "postal_code"),
            Country = Text(address, "country_code")
        };
    }

    private async Task<string> GetPayPalAccessToken()
    {
        var clientId = _configuration["PayPal:ClientId"];
        var clientSecret = _configuration["PayPal:ClientSecret"];
        var paypalMode = _configuration["PayPal:Mode"] ?? "sandbox";
        var baseUrl = paypalMode == "live"
            ? "https://api-m.paypal.com"
            : "https://api-m.sandbox.paypal.com";

        using var client = new HttpClient();
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{clientId}:{clientSecret}"));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", credentials);

        var content = new FormUrlEncodedContent(new[]
        {
            new KeyValuePair<string, string>("grant_type", "client_credentials")
        });

        var response = await client.PostAsync($"{baseUrl}/v1/oauth2/token", content);
        var responseBody = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError("Failed to get PayPal access token: {Response}", responseBody);
            throw new Exception("Failed to authenticate with PayPal");
        }

        var tokenResponse = JsonSerializer.Deserialize<JsonElement>(responseBody);
        return tokenResponse.GetProperty("access_token").GetString()!;
    }

    /// <summary>
    /// Gets the user ID from the JWT token if authenticated, otherwise null
    /// </summary>
    private string? GetUserIdIfAuthenticated()
    {
        return User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
    }

    /// <summary>
    /// Stripe webhook endpoint - creates order if frontend call failed
    /// </summary>
    [HttpPost("webhook")]
    public async Task<IActionResult> StripeWebhook()
    {
        var json = await new StreamReader(HttpContext.Request.Body).ReadToEndAsync();
        var webhookSecret = _configuration["Stripe:WebhookSecret"];

        // Unsigned events are only accepted on a developer's own machine. Anywhere else a
        // missing secret is a misconfiguration, and the endpoint refuses instead of
        // believing whatever is posted to it.
        if (string.IsNullOrEmpty(webhookSecret) && !_environment.IsDevelopment())
        {
            _logger.LogError("Stripe webhook secret is not configured; refusing the webhook");
            return StatusCode(StatusCodes.Status500InternalServerError);
        }

        Event stripeEvent;
        if (!string.IsNullOrEmpty(webhookSecret))
        {
            try
            {
                stripeEvent = EventUtility.ConstructEvent(
                    json,
                    Request.Headers["Stripe-Signature"],
                    webhookSecret
                );
            }
            catch (StripeException ex)
            {
                _logger.LogError(ex, "Stripe webhook signature verification failed");
                return BadRequest(new { error = "Webhook signature verification failed" });
            }
        }
        else
        {
            stripeEvent = EventUtility.ParseEvent(json);
            _logger.LogWarning("Stripe webhook secret not configured - skipping signature verification");
        }

        if (stripeEvent.Type == "checkout.session.completed")
        {
            var session = stripeEvent.Data.Object as Session;
            if (session == null)
            {
                _logger.LogWarning("Webhook: Could not parse session from event");
                return Ok();
            }

            _logger.LogInformation("Webhook: Processing checkout.session.completed for session {SessionId}", session.Id);

            // Check if order already exists (created by frontend)
            var existingOrder = await _mongoDbService.GetOrderBySessionIdAsync(session.Id);
            if (existingOrder != null)
            {
                _logger.LogInformation("Webhook: Order already exists for session {SessionId}, skipping", session.Id);
                return Ok();
            }

            // Need to expand session to get payment intent metadata
            StripeConfiguration.ApiKey = _configuration["Stripe:SecretKey"];
            var sessionService = new SessionService();
            var expandedSession = await sessionService.GetAsync(session.Id, new SessionGetOptions
            {
                Expand = new List<string> { "payment_intent" }
            });

            if (expandedSession.PaymentStatus != "paid" && expandedSession.PaymentStatus != "no_payment_required")
            {
                _logger.LogWarning("Webhook: Payment not completed for session {SessionId}", session.Id);
                return Ok();
            }

            // In-person sales settle through their own service (idempotent, so racing the
            // admin's success page is harmless).
            if (InPersonCheckoutService.IsInPersonSession(expandedSession))
            {
                await _inPersonCheckout.SettleSessionAsync(expandedSession);
                return Ok();
            }

            // Merch settles through its own service too, for the same reason.
            if (MerchOrderService.IsMerchSession(expandedSession))
            {
                await _merchOrders.SettleSessionAsync(expandedSession);
                return Ok();
            }

            if (!expandedSession.Metadata.TryGetValue("listing_ids", out var listingIdsString))
            {
                _logger.LogWarning("Webhook: No listing_ids in session metadata for {SessionId}", session.Id);
                return Ok();
            }

            var listingIds = listingIdsString.Split(',', StringSplitOptions.RemoveEmptyEntries).Distinct().ToList();
            if (listingIds.Count == 0)
            {
                _logger.LogWarning("Webhook: Empty listing_ids for session {SessionId}", session.Id);
                return Ok();
            }

            var listings = await _mongoDbService.GetListingsByIdsAsync(listingIds);
            var listingMap = listings.ToDictionary(l => l.Id!, l => l);

            expandedSession.Metadata.TryGetValue("user_id", out var userId);
            if (string.IsNullOrEmpty(userId)) userId = null;

            // Deposit sessions are settled by the dedicated deposit handler, which knows
            // how to record the payment against the reservation.
            if (expandedSession.Metadata.TryGetValue("order_type", out var webhookOrderType)
                && webhookOrderType == OrderType.Deposit)
            {
                expandedSession.Metadata.TryGetValue("reservation_id", out var webhookReservationId);
                if (!string.IsNullOrEmpty(webhookReservationId))
                {
                    await _depositService.SettleStripeDepositSessionAsync(expandedSession, webhookReservationId);
                }
                return Ok();
            }

            // The money is already captured by the time a webhook arrives, so we never
            // refuse here — we record the order and flag any reservation conflict for review.
            if (userId != null)
            {
                var eligibility = await _reservationService.CheckPurchaseEligibilityAsync(listingIds, userId);
                if (!eligibility.Allowed && eligibility.Reservation?.Id != null)
                {
                    await _mongoDbService.FlagReservationForReviewAsync(
                        eligibility.Reservation.Id,
                        $"Payment captured via webhook for session {expandedSession.Id} by user {userId}, " +
                        $"but the reservation check said: {eligibility.Reason}. Verify who this guitar belongs to.");
                }
            }

            var chargeAmounts = await ResolveChargeAmountsAsync(listings, userId);

            var paymentIntent = expandedSession.PaymentIntent;
            var shippingAddress = ReadShippingAddress(expandedSession);

            var orderItems = new List<OrderItem>();
            decimal totalAmount = 0;
            string currency = "USD";

            foreach (var listingId in listingIds)
            {
                if (listingMap.TryGetValue(listingId, out var listing))
                {
                    var itemPrice = chargeAmounts.GetValueOrDefault(listingId, listing.Price);

                    orderItems.Add(new OrderItem
                    {
                        ListingId = listing.Id!,
                        ListingTitle = listing.ListingTitle,
                        Price = itemPrice,
                        Currency = listing.Currency,
                        Quantity = 1
                    });
                    totalAmount += itemPrice;
                    currency = listing.Currency;
                }
            }

            var (webhookDepositApplied, webhookDepositOrderIds, webhookReservationIds) =
                await CollectReservationOrderLinksAsync(listingIds, userId);

            var order = new Order
            {
                StripeSessionId = expandedSession.Id,
                StripePaymentIntentId = paymentIntent?.Id,
                Items = orderItems,
                ShippingAddress = shippingAddress,
                TotalAmount = totalAmount,
                Currency = currency,
                Status = "completed",
                UserId = userId,
                DepositApplied = webhookDepositApplied,
                DepositOrderIds = webhookDepositOrderIds,
                ReservationIds = webhookReservationIds
            };

            // Same settlement as the success page, so store credit is spent whichever of
            // the two records the order.
            expandedSession.Metadata.TryGetValue("store_credit_applied", out var webhookCreditText);
            expandedSession.Metadata.TryGetValue("store_credit_id", out var webhookCreditId);
            decimal.TryParse(webhookCreditText, NumberStyles.Number, CultureInfo.InvariantCulture, out var webhookCredit);
            order.StoreCreditApplied = webhookCredit;
            order.StoreCreditId = string.IsNullOrEmpty(webhookCreditId) ? null : webhookCreditId;

            ReadDiscountFromMetadata(expandedSession.Metadata, order);

            await _mongoDbService.CreateOrderAsync(order);
            _logger.LogInformation("Webhook: Created order {OrderId} for session {SessionId}", order.Id, session.Id);

            await SettleCreditAndReviewAsync(
                order, listings,
                expectedCharge: totalAmount - order.DiscountAmount - webhookCredit,
                actualCharge: (expandedSession.AmountTotal ?? 0) / 100m,
                creditReference: $"order {order.StripeSessionId}");

            await RecordDiscountRedemptionAsync(order);

            await _mongoDbService.DisableListingsByIdsAsync(listingIds);
            await _mongoDbService.MarkListingsSoldInTransactionsAsync(listingIds, DateTime.UtcNow);
            await _stripePayout.FillRevenueForOrderAsync(order);
            _logger.LogInformation("Webhook: Disabled {Count} listings", listingIds.Count);

            await CompleteReservationsForOrderAsync(listingIds, userId, order.Id);

            // Remove pending cart items
            foreach (var item in order.Items)
            {
                await _mongoDbService.DeletePendingCartItemByListingAsync(item.ListingId);
            }

            // Auto-reject all active offers on the purchased listings (legacy offers collection)
            var rejectedOffers = await _mongoDbService.RejectAllOffersOnListingsAsync(listingIds);
            if (rejectedOffers.Count > 0)
            {
                _logger.LogInformation("Webhook: Auto-rejected {Count} offers", rejectedOffers.Count);

                foreach (var rejectedOffer in rejectedOffers)
                {
                    var buyer = await _mongoDbService.GetUserByIdAsync(rejectedOffer.BuyerId);
                    var listing = listingMap.GetValueOrDefault(rejectedOffer.ListingId);
                    if (buyer?.Email != null && listing != null)
                    {
                        _ = _emailService.SendOfferRejectedNotificationAsync(
                            buyer.Email,
                            listing.ListingTitle,
                            rejectedOffer.CurrentOfferAmount,
                            "This item was purchased by another buyer.");
                    }
                }
            }

            // Auto-reject all active conversation-based offers on the purchased listings
            var rejectedConversations = await _mongoDbService.RejectAllConversationOffersOnListingsAsync(listingIds);
            if (rejectedConversations.Count > 0)
            {
                _logger.LogInformation("Webhook: Auto-rejected {Count} conversation offers", rejectedConversations.Count);

                foreach (var conversation in rejectedConversations)
                {
                    if (conversation.ActiveOfferBy != null && conversation.ListingId != null)
                    {
                        var buyer = await _mongoDbService.GetUserByIdAsync(conversation.ActiveOfferBy);
                        var listing = listingMap.GetValueOrDefault(conversation.ListingId);
                        if (buyer?.Email != null && listing != null && conversation.ActiveOfferAmount.HasValue)
                        {
                            _ = _emailService.SendOfferRejectedNotificationAsync(
                                buyer.Email,
                                listing.ListingTitle,
                                conversation.ActiveOfferAmount.Value,
                                "This item was purchased by another buyer.");
                        }
                    }
                }
            }

            // Send order confirmation emails
            var orderUser = userId != null ? await _mongoDbService.GetUserByIdAsync(userId) : null;
            var itemsForEmail = orderItems.Select(i => (i.ListingTitle, i.Price, i.Currency)).ToList();
            var shippingAddressFormatted = $"{shippingAddress.Line1}\n{(string.IsNullOrEmpty(shippingAddress.Line2) ? "" : shippingAddress.Line2 + "\n")}{shippingAddress.City}, {shippingAddress.State} {shippingAddress.PostalCode}\n{shippingAddress.Country}";

            // Send confirmation to buyer
            if (orderUser?.Email != null)
            {
                _ = _emailService.SendOrderConfirmationToBuyerAsync(
                    orderUser.Email,
                    order.Id!,
                    itemsForEmail,
                    totalAmount,
                    shippingAddress.FullName,
                    shippingAddressFormatted,
                    order.StoreCreditApplied,
                    order.DepositApplied,
                    order.DiscountAmount,
                    order.DiscountCode);
            }

            // Send notification to seller
            _ = _alerts.OrderAsync(order, shippingAddress.FullName);
            _ = _emailService.SendNewOrderNotificationToSellerAsync(
                order.Id!,
                itemsForEmail,
                totalAmount,
                shippingAddress.FullName,
                shippingAddressFormatted,
                "Stripe",
                order.StoreCreditApplied,
                order.DepositApplied,
                order.DiscountAmount,
                order.DiscountCode);
        }

        return Ok();
    }
}
