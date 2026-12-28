using GuitarDb.API.Models;
using Stripe.Checkout;

namespace GuitarDb.API.Services;

/// <summary>
/// Records deposit payments against reservations.
///
/// Shared by the deposit checkout controller (the normal redirect path) and by the
/// Stripe webhook fallback, so a deposit is settled exactly the same way regardless of
/// which one gets there first. Every entry point is idempotent.
/// </summary>
public class DepositService
{
    private readonly MongoDbService _mongoDbService;
    private readonly ReservationService _reservationService;
    private readonly EmailService _emailService;
    private readonly ILogger<DepositService> _logger;

    private readonly OwnerAlertService _alerts;

    public DepositService(
        MongoDbService mongoDbService,
        ReservationService reservationService,
        EmailService emailService,
        ILogger<DepositService> logger,
        OwnerAlertService alerts)
    {
        _alerts = alerts;
        _mongoDbService = mongoDbService;
        _reservationService = reservationService;
        _emailService = emailService;
        _logger = logger;
    }

    /// <summary>
    /// Records a paid Stripe deposit session. Safe to call twice — the second call
    /// returns the order the first one wrote rather than charging or recording again.
    /// </summary>
    public async Task<Order?> SettleStripeDepositSessionAsync(Session session, string reservationId)
    {
        var existing = await _mongoDbService.GetOrderBySessionIdAsync(session.Id);
        if (existing != null)
        {
            _logger.LogInformation(
                "Deposit session {SessionId} already recorded as order {OrderId}", session.Id, existing.Id);
            return existing;
        }

        // The session has to be the one opened for this hold's deposit. Any other paid
        // session (a cheaper guitar, a smaller deposit on another hold) proves nothing here.
        session.Metadata.TryGetValue("order_type", out var orderType);
        session.Metadata.TryGetValue("reservation_id", out var sessionReservationId);
        if (orderType != OrderType.Deposit || sessionReservationId != reservationId)
        {
            _logger.LogError(
                "Session {SessionId} is not the deposit session for reservation {ReservationId}; refusing to record it",
                session.Id, reservationId);
            return null;
        }

        var reservation = await _mongoDbService.GetReservationByIdAsync(reservationId);
        if (reservation == null)
        {
            _logger.LogError(
                "Deposit session {SessionId} references unknown reservation {ReservationId}",
                session.Id, reservationId);
            return null;
        }

        var listing = await _mongoDbService.GetMyListingByIdAsync(reservation.ListingId);
        if (listing == null)
        {
            _logger.LogError(
                "Deposit session {SessionId} references unknown listing {ListingId}",
                session.Id, reservation.ListingId);
            return null;
        }

        // The money is taken by now, so a mismatch is not thrown away: the hold is flagged
        // for the shop to sort out (apply by hand or refund) and nothing is applied.
        var paid = (session.AmountTotal ?? 0) / 100m;
        if (!reservation.IsActive || reservation.Status == ReservationStatus.DepositPaid)
        {
            await _mongoDbService.FlagReservationForReviewAsync(reservation.Id!,
                $"Stripe session {session.Id} paid ${paid:N2} as a deposit, but this hold was " +
                $"{(reservation.IsActive ? "already marked deposit-paid" : "no longer active")}. Refund or apply it by hand.");
            return null;
        }

        if (Math.Abs(paid - reservation.DepositAmount) > 0.01m)
        {
            await _mongoDbService.FlagReservationForReviewAsync(reservation.Id!,
                $"Stripe session {session.Id} paid ${paid:N2}, but the deposit on this hold is " +
                $"${reservation.DepositAmount:N2}. Refund or apply it by hand.");
            return null;
        }

        var order = await CreateDepositOrderAsync(
            reservation, listing,
            paymentMethod: "stripe",
            stripeSessionId: session.Id,
            stripePaymentIntentId: session.PaymentIntentId,
            payPalOrderId: null,
            payPalCaptureId: null);

        await ApplyDepositAndNotifyAsync(reservation, listing, order, "card");

        return order;
    }

    /// <summary>
    /// Writes the deposit order. Tagged OrderType.Deposit and linked to the reservation
    /// so reporting can tell a partial payment apart from a sale.
    /// </summary>
    public async Task<Order> CreateDepositOrderAsync(
        Reservation reservation,
        MyListing listing,
        string paymentMethod,
        string? stripeSessionId,
        string? stripePaymentIntentId,
        string? payPalOrderId,
        string? payPalCaptureId)
    {
        var order = new Order
        {
            OrderType = OrderType.Deposit,
            PaymentMethod = paymentMethod,
            StripeSessionId = stripeSessionId,
            StripePaymentIntentId = stripePaymentIntentId,
            PayPalOrderId = payPalOrderId,
            PayPalCaptureId = payPalCaptureId,
            Items = new List<OrderItem>
            {
                new OrderItem
                {
                    ListingId = listing.Id!,
                    ListingTitle = $"Deposit — {listing.ListingTitle}",
                    Price = reservation.DepositAmount,
                    Currency = listing.Currency,
                    Quantity = 1
                }
            },
            // Deposits collect no address; an empty one satisfies the required field.
            ShippingAddress = new OrderShippingAddress(),
            TotalAmount = reservation.DepositAmount,
            Currency = listing.Currency,
            Status = "completed",
            UserId = reservation.UserId,
            ReservationIds = new List<string> { reservation.Id! }
        };

        await _mongoDbService.CreateOrderAsync(order);
        _logger.LogInformation(
            "Created deposit order {OrderId} ({Amount:C}) for reservation {ReservationId}",
            order.Id, order.TotalAmount, reservation.Id);

        return order;
    }

    /// <summary>
    /// Applies the deposit to the reservation — which locks the guitar into the
    /// customer's cart — and sends the customer receipt plus the admin notification.
    /// </summary>
    public async Task ApplyDepositAndNotifyAsync(
        Reservation reservation, MyListing listing, Order order, string methodLabel)
    {
        var recorded = await _reservationService.RecordDepositPaidAsync(
            reservation, order.TotalAmount, methodLabel, order.Id);

        if (!recorded)
        {
            // Duplicate deposit — already flagged for review inside RecordDepositPaidAsync.
            _logger.LogWarning(
                "Deposit order {OrderId} recorded but reservation {ReservationId} already had a deposit",
                order.Id, reservation.Id);
            return;
        }

        if (!string.IsNullOrEmpty(reservation.UserId))
        {
            await _mongoDbService.LogActivityAsync(
                reservation.UserId, "deposit_paid",
                $"Paid a ${order.TotalAmount:N2} deposit on {listing.ListingTitle}");
        }

        var user = reservation.IsUnassigned
            ? null
            : await _mongoDbService.GetUserByIdAsync(reservation.UserId!);

        if (user?.Email != null)
        {
            await _emailService.SendDepositReceivedAsync(
                user.Email, listing.ListingTitle, reservation.DepositPaidAmount,
                reservation.BalanceDue, reservation.DepositRefundable, reservation.ExpiresAt);
        }

        _ = _alerts.RaiseAsync(OwnerAlertType.Order, $"deposit:{order.Id}",
            $"Deposit received: ${order.TotalAmount:N2}",
            $"{listing.ListingTitle} — {user?.FullName ?? "Unknown"}", $"/admin/reservations/{reservation.Id}");
        await _emailService.SendDepositPaidAdminNotificationAsync(
            listing.ListingTitle,
            user?.FullName ?? "Unknown",
            user?.Email ?? "",
            reservation.DepositPaidAmount,
            reservation.BalanceDue,
            methodLabel);
    }
}
