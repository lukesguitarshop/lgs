using System.Net;
using System.Net.Mail;
using System.Text.RegularExpressions;
using GuitarDb.API.Models;

namespace GuitarDb.API.Services;

public class EmailService
{
    private readonly IConfiguration _configuration;
    private readonly ILogger<EmailService> _logger;
    private readonly string? _smtpHost;
    private readonly int _smtpPort;
    private readonly string? _smtpUsername;
    private readonly string? _smtpPassword;
    private readonly string? _fromEmail;
    private readonly string _fromName;
    private readonly string? _sellerEmail;
    private readonly string? _frontendUrl;
    private readonly bool _isEnabled;

    // Brand palette and type, mirrored from frontend/app/globals.css. Mail clients can't
    // read CSS variables and many strip <style>, so every value is inlined as a literal.
    private const string Oxblood = "#6E0114";
    private const string Cream = "#FFFFF3";
    private const string Ink = "#020E1C";
    private const string Paper = "#f2f0e3";
    private const string Rule = "#E4E4D7";
    private const string MutedColor = "#5A5F66";
    // Web fonts load in Apple Mail/iOS; Gmail and Outlook fall back to the stack.
    private const string HeadingFont = "Anton, Impact, 'Arial Narrow Bold', sans-serif";
    private const string BodyFont = "Archivo, Arial, Helvetica, sans-serif";
    private const string MonoFont = "'JetBrains Mono', Consolas, 'Courier New', monospace";

    // Square oxblood button in the site's .btn-mono style.
    private const string ButtonStyle = $"display: inline-block; background-color: {Oxblood}; color: {Cream}; padding: 14px 26px; text-decoration: none; font-family: {MonoFont}; font-size: 13px; letter-spacing: 0.14em; text-transform: uppercase;";
    private const string QuoteStyle = $"background-color: {Paper}; border-left: 3px solid {Oxblood}; padding: 15px;";

    // Templates are written as bare tags; the layout inlines the brand styles onto them.
    private static readonly (string Tag, string Styled)[] TagStyles =
    {
        ("<h2>", $"<h2 style=\"margin: 0 0 16px; font-family: {HeadingFont}; font-weight: 400; font-size: 30px; line-height: 1.05; text-transform: uppercase; color: {Ink};\">"),
        ("<h3>", $"<h3 style=\"margin: 24px 0 8px; font-family: {MonoFont}; font-weight: 500; font-size: 12px; letter-spacing: 0.14em; text-transform: uppercase; color: {Oxblood};\">"),
        ("<p>", "<p style=\"margin: 0 0 16px;\">"),
        ("<ul>", "<ul style=\"margin: 0 0 16px; padding-left: 20px;\">"),
        ("<ol>", "<ol style=\"margin: 0 0 16px; padding-left: 20px;\">"),
        ("<li>", "<li style=\"margin: 0 0 6px;\">"),
    };
    private static readonly Regex PlainLink = new("<a href=\"([^\"]*)\">", RegexOptions.Compiled);

    // HTML-encodes a caller-supplied value before it goes into an email body.
    private static string E(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);

    public EmailService(IConfiguration configuration, ILogger<EmailService> logger)
    {
        _configuration = configuration;
        _logger = logger;

        _smtpHost = _configuration["Email:SmtpHost"];
        _smtpPort = int.TryParse(_configuration["Email:SmtpPort"], out var port) ? port : 587;
        _smtpUsername = _configuration["Email:SmtpUsername"];
        _smtpPassword = _configuration["Email:SmtpPassword"];
        _fromEmail = _configuration["Email:FromEmail"] ?? _smtpUsername;
        _fromName = _configuration["Email:FromName"] ?? "Luke's Guitar Shop";
        _sellerEmail = _configuration["Seller:Email"];
        _frontendUrl = _configuration["FrontendUrl"];

        // Email is enabled if SMTP credentials are configured
        _isEnabled = !string.IsNullOrEmpty(_smtpHost) &&
                     !string.IsNullOrEmpty(_smtpUsername) &&
                     !string.IsNullOrEmpty(_smtpPassword);

        if (!_isEnabled)
        {
            _logger.LogWarning("Email service is disabled - SMTP credentials not configured");
        }
    }

    /// <summary>
    /// Deep link to a conversation thread. Offers live inside conversations, so
    /// offer emails point here too. The frontend route is /messages/{id} -- there
    /// is no /conversations route (it was folded into messages).
    /// </summary>
    private string ConversationUrl(string conversationId) => $"{_frontendUrl}/messages/{conversationId}";

    /// <summary>
    /// Send email notification to seller when a new offer is received
    /// </summary>
    public async Task SendNewOfferNotificationAsync(
        string listingTitle,
        decimal offerAmount,
        string buyerName,
        string? buyerMessage = null)
    {
        if (!_isEnabled || string.IsNullOrEmpty(_sellerEmail))
        {
            _logger.LogDebug("Skipping new offer notification - email not configured");
            return;
        }

        var subject = $"New Offer: ${offerAmount:N2} for {listingTitle}";
        var body = $@"
<h2>New Offer Received</h2>
<p>You have received a new offer on your listing.</p>

<h3>Offer Details</h3>
<ul>
    <li><strong>Listing:</strong> {E(listingTitle)}</li>
    <li><strong>Offer Amount:</strong> ${offerAmount:N2}</li>
    <li><strong>Buyer:</strong> {E(buyerName)}</li>
</ul>

{(string.IsNullOrEmpty(buyerMessage) ? "" : $@"
<h3>Message from Buyer</h3>
<p>{E(buyerMessage)}</p>
")}

<p>Log in to your admin panel to respond to this offer.</p>

";

        await SendEmailAsync(_sellerEmail, subject, body);
    }

    /// <summary>
    /// Send email notification to buyer when seller makes a counter-offer
    /// </summary>
    public async Task SendCounterOfferNotificationAsync(
        string buyerEmail,
        string listingTitle,
        decimal originalOffer,
        decimal counterOffer,
        string? sellerMessage = null)
    {
        if (!_isEnabled || string.IsNullOrEmpty(buyerEmail))
        {
            _logger.LogDebug("Skipping counter offer notification - email not configured or buyer email missing");
            return;
        }

        var subject = $"Counter Offer: ${counterOffer:N2} for {listingTitle}";
        var body = $@"
<h2>Counter Offer Received</h2>
<p>The seller has made a counter offer on your offer.</p>

<h3>Offer Details</h3>
<ul>
    <li><strong>Listing:</strong> {E(listingTitle)}</li>
    <li><strong>Your Offer:</strong> ${originalOffer:N2}</li>
    <li><strong>Counter Offer:</strong> ${counterOffer:N2}</li>
</ul>

{(string.IsNullOrEmpty(sellerMessage) ? "" : $@"
<h3>Message from Seller</h3>
<p>{E(sellerMessage)}</p>
")}

<p>Log in to your account to accept or decline this counter offer.</p>

";

        await SendEmailAsync(buyerEmail, subject, body);
    }

    /// <summary>
    /// Send email notification when an offer is accepted
    /// </summary>
    public async Task SendOfferAcceptedNotificationAsync(
        string recipientEmail,
        string listingTitle,
        decimal acceptedAmount,
        bool isBuyer)
    {
        if (!_isEnabled || string.IsNullOrEmpty(recipientEmail))
        {
            _logger.LogDebug("Skipping offer accepted notification - email not configured");
            return;
        }

        var subject = $"Offer Accepted: {listingTitle}";
        var body = isBuyer
            ? $@"
<h2>Congratulations! Your Offer Was Accepted</h2>
<p>The seller has accepted your offer.</p>

<h3>Order Details</h3>
<ul>
    <li><strong>Listing:</strong> {E(listingTitle)}</li>
    <li><strong>Accepted Price:</strong> ${acceptedAmount:N2}</li>
</ul>

<p>Please proceed to checkout to complete your purchase.</p>

"
            : $@"
<h2>Offer Accepted</h2>
<p>You have accepted an offer on your listing.</p>

<h3>Sale Details</h3>
<ul>
    <li><strong>Listing:</strong> {E(listingTitle)}</li>
    <li><strong>Sale Price:</strong> ${acceptedAmount:N2}</li>
</ul>

<p>The buyer has been notified to complete their purchase.</p>

";

        await SendEmailAsync(recipientEmail, subject, body);
    }

    /// <summary>
    /// Send email notification to seller when an offer is accepted by the buyer
    /// </summary>
    public async Task SendOfferAcceptedToSellerAsync(
        string listingTitle,
        decimal acceptedAmount,
        string buyerName)
    {
        if (!_isEnabled || string.IsNullOrEmpty(_sellerEmail))
        {
            _logger.LogDebug("Skipping seller notification - email not configured");
            return;
        }

        var subject = $"Offer Accepted: {listingTitle}";
        var body = $@"
<h2>Offer Accepted</h2>
<p>A buyer has accepted an offer on your listing.</p>

<h3>Sale Details</h3>
<ul>
    <li><strong>Listing:</strong> {E(listingTitle)}</li>
    <li><strong>Sale Price:</strong> ${acceptedAmount:N2}</li>
    <li><strong>Buyer:</strong> {E(buyerName)}</li>
</ul>

<p>The buyer should proceed to checkout shortly.</p>

";

        await SendEmailAsync(_sellerEmail, subject, body);
    }

    /// <summary>
    /// Send email notification when an offer is rejected
    /// </summary>
    public async Task SendOfferRejectedNotificationAsync(
        string buyerEmail,
        string listingTitle,
        decimal offerAmount,
        string? reason = null)
    {
        if (!_isEnabled || string.IsNullOrEmpty(buyerEmail))
        {
            _logger.LogDebug("Skipping offer rejected notification - email not configured");
            return;
        }

        var subject = $"Offer Update: {listingTitle}";
        var body = $@"
<h2>Offer Not Accepted</h2>
<p>Unfortunately, your offer was not accepted.</p>

<h3>Offer Details</h3>
<ul>
    <li><strong>Listing:</strong> {E(listingTitle)}</li>
    <li><strong>Your Offer:</strong> ${offerAmount:N2}</li>
</ul>

{(string.IsNullOrEmpty(reason) ? "" : $@"
<h3>Seller's Response</h3>
<p>{E(reason)}</p>
")}

<p>You may submit a new offer if you're still interested.</p>

";

        await SendEmailAsync(buyerEmail, subject, body);
    }

    /// <summary>
    /// Ask a customer to leave a review of the shop.
    /// </summary>
    public async Task SendReviewRequestAsync(
        string recipientEmail,
        string customerName,
        string? personalNote = null)
    {
        if (!_isEnabled || string.IsNullOrEmpty(recipientEmail))
        {
            _logger.LogDebug("Skipping review request - email not configured");
            return;
        }

        var reviewLink = string.IsNullOrEmpty(_frontendUrl) ? null : $"{_frontendUrl}/review";
        var button = reviewLink == null
            ? ""
            : $@"<p><a href=""{reviewLink}"" style=""{ButtonStyle}"">Leave a Review</a></p>

<p>Or copy and paste this link into your browser:</p>
<p style=""word-break: break-all; color: {MutedColor};"">{reviewLink}</p>";

        var subject = "How did we do? Leave a review - Luke's Guitar Shop";
        var body = $@"
<h2>How did we do?</h2>
<p>Hi {E(customerName)},</p>
<p>Thanks again for your order. If you have a minute, I'd really appreciate a short review — it's the main thing that helps other players decide to buy from a one-person shop.</p>

{(string.IsNullOrEmpty(personalNote) ? "" : $@"
<h3>A note from Luke</h3>
<p style=""{QuoteStyle}"">{E(personalNote)}</p>
")}

<p>It's a star rating and a comment — takes less than a minute.</p>

{button}

<p>Thanks,<br>Luke</p>

";

        await SendEmailAsync(recipientEmail, subject, body);
    }

    /// <summary>
    /// Send password reset email
    /// </summary>
    public async Task SendPasswordResetEmailAsync(
        string recipientEmail,
        string resetLink)
    {
        if (!_isEnabled || string.IsNullOrEmpty(recipientEmail))
        {
            _logger.LogDebug("Skipping password reset email - email not configured");
            return;
        }

        var subject = "Reset Your Password - Luke's Guitar Shop";
        var body = $@"
<h2>Password Reset Request</h2>
<p>We received a request to reset your password. Click the link below to create a new password:</p>

<p><a href=""{E(resetLink)}"" style=""{ButtonStyle}"">Reset Password</a></p>

<p>Or copy and paste this link into your browser:</p>
<p style=""word-break: break-all; color: {MutedColor};"">{E(resetLink)}</p>

<p><strong>This link will expire in 1 hour.</strong></p>

<p>If you didn't request a password reset, you can safely ignore this email. Your password will not be changed.</p>

";

        await SendEmailAsync(recipientEmail, subject, body);
    }

    /// <summary>
    /// Send email verification email
    /// </summary>
    /// <param name="promo">The signup offer to include, when one is running for this account.</param>
    public async Task<bool> SendEmailVerificationAsync(
        string recipientEmail,
        string verificationLink,
        DiscountCode? promo = null)
    {
        if (!_isEnabled || string.IsNullOrEmpty(recipientEmail))
        {
            _logger.LogDebug("Skipping email verification - email not configured");
            return false;
        }

        var (subject, body) = BuildEmailVerification(verificationLink, promo);
        return await SendEmailAsync(recipientEmail, subject, body);
    }

    /// <summary>
    /// The verification email's subject and body. With a promo, the code goes above the
    /// button, so one email carries both the code and the click that lets them use it.
    /// </summary>
    public static (string Subject, string Body) BuildEmailVerification(string verificationLink, DiscountCode? promo)
    {
        var subject = promo == null
            ? "Verify Your Email - Luke's Guitar Shop"
            : $"Your {promo.PercentOff:0.##}% off code - Luke's Guitar Shop";

        var offer = promo == null ? "" : $@"
<div style=""{QuoteStyle} margin: 0 0 20px;"">
<h3 style=""margin: 0 0 8px; font-family: {MonoFont}; font-weight: 500; font-size: 12px; letter-spacing: 0.14em; text-transform: uppercase; color: {Oxblood};"">Your code</h3>
<div style=""margin: 0 0 10px; font-family: {HeadingFont}; font-size: 34px; line-height: 1.1; color: {Ink};"">{E(promo.Code)}</div>
<p style=""margin: 0;""><strong>{E(PromoService.Describe(promo))}</strong> Good through {PromoService.LastDay(promo):MMMM d}. Sign in and we'll apply it at checkout for you.</p>
</div>
";

        var fineprint = promo == null ? "" : $@"
<p style=""font-size: 12px; color: {MutedColor};"">One use per account, for customers who haven't bought a guitar from us before. Doesn't apply to merch, accepted offers, holds or deposits.</p>
";

        var body = $@"
<h2>Welcome to Luke's Guitar Shop!</h2>
{offer}
<p>Thank you for creating an account. Please verify your email address by clicking the link below:</p>

<p><a href=""{E(verificationLink)}"" style=""{ButtonStyle}"">Verify Email</a></p>

<p>Or copy and paste this link into your browser:</p>
<p style=""word-break: break-all; color: {MutedColor};"">{E(verificationLink)}</p>

<p><strong>This link will expire in 24 hours.</strong></p>

<p>If you didn't create an account, you can safely ignore this email.</p>
{fineprint}
";

        return (subject, body);
    }

    /// <summary>
    /// Send email notification for new message
    /// </summary>
    public async Task SendNewMessageNotificationAsync(
        string recipientEmail,
        string senderName,
        string messagePreview,
        string? listingTitle = null,
        string? conversationId = null,
        string? conversationPath = null)
    {
        if (!_isEnabled || string.IsNullOrEmpty(recipientEmail))
        {
            _logger.LogDebug("Skipping message notification - email not configured");
            return;
        }

        var subject = listingTitle != null
            ? $"New Message from {senderName} about {listingTitle}"
            : $"New Message from {senderName}";

        var conversationLink = !string.IsNullOrEmpty(conversationId) && !string.IsNullOrEmpty(_frontendUrl)
            ? $@"<p><a href=""{E(conversationPath != null ? _frontendUrl + conversationPath : ConversationUrl(conversationId))}"" style=""{ButtonStyle}"">View Conversation</a></p>"
            : "";

        var body = $@"
<h2>New Message</h2>
<p>You have received a new message from {E(senderName)}.</p>

{(string.IsNullOrEmpty(listingTitle) ? "" : $@"
<p><strong>Regarding:</strong> {E(listingTitle)}</p>
")}

<h3>Message Preview</h3>
<p style=""{QuoteStyle}"">{E(messagePreview)}</p>

{conversationLink}

<p>Log in to your account to view the full conversation and reply.</p>

";

        await SendEmailAsync(recipientEmail, subject, body);
    }

    /// <summary>
    /// Send email notification when an offer is made (new or counter)
    /// </summary>
    public async Task SendOfferNotificationAsync(
        string recipientEmail,
        string listingTitle,
        decimal offerAmount,
        string conversationId,
        bool isCounter)
    {
        if (!_isEnabled || string.IsNullOrEmpty(recipientEmail))
        {
            _logger.LogDebug("Skipping offer notification - email not configured");
            return;
        }

        var subject = isCounter
            ? $"Counter Offer: ${offerAmount:N2} for {listingTitle}"
            : $"New Offer: ${offerAmount:N2} for {listingTitle}";

        var conversationUrl = ConversationUrl(conversationId);

        var body = $@"
<h2>{(isCounter ? "Counter Offer Received" : "New Offer Received")}</h2>
<p>You have received {(isCounter ? "a counter offer" : "a new offer")} on <strong>{E(listingTitle)}</strong>.</p>

<h3>Offer Details</h3>
<ul>
    <li><strong>Amount:</strong> ${offerAmount:N2}</li>
</ul>

<p style=""margin: 24px 0;"">
    <a href=""{E(conversationUrl)}"" style=""{ButtonStyle}"">View Conversation</a>
</p>

<p>This offer expires in 48 hours. Please respond before it expires.</p>

";

        await SendEmailAsync(recipientEmail, subject, body);
    }

    /// <summary>
    /// Send email notification when an offer is declined
    /// </summary>
    public async Task SendOfferDeclinedNotificationAsync(
        string recipientEmail,
        string listingTitle,
        string conversationId,
        string? reason = null)
    {
        if (!_isEnabled || string.IsNullOrEmpty(recipientEmail))
        {
            _logger.LogDebug("Skipping offer declined notification - email not configured");
            return;
        }

        var subject = $"Offer Declined: {listingTitle}";
        var conversationUrl = ConversationUrl(conversationId);

        var body = $@"
<h2>Offer Declined</h2>
<p>An offer on <strong>{E(listingTitle)}</strong> has been declined.</p>

{(string.IsNullOrEmpty(reason) ? "" : $@"
<h3>Reason</h3>
<p>{E(reason)}</p>
")}

<p><a href=""{E(conversationUrl)}"">View Conversation</a></p>

";

        await SendEmailAsync(recipientEmail, subject, body);
    }

    /// <summary>
    /// Send email notification when an offer expires
    /// </summary>
    public async Task SendOfferExpiredNotificationAsync(
        string recipientEmail,
        string listingTitle,
        string conversationId)
    {
        if (!_isEnabled || string.IsNullOrEmpty(recipientEmail))
        {
            _logger.LogDebug("Skipping offer expired notification - email not configured");
            return;
        }

        var subject = $"Offer Expired: {listingTitle}";
        var conversationUrl = ConversationUrl(conversationId);

        var body = $@"
<h2>Offer Expired</h2>
<p>An offer on <strong>{E(listingTitle)}</strong> has expired due to no response within 48 hours.</p>

<p><a href=""{E(conversationUrl)}"">View Conversation</a></p>

";

        await SendEmailAsync(recipientEmail, subject, body);
    }

    /// <summary>
    /// Send email notification when an offer is accepted (with conversation link)
    /// </summary>
    public async Task SendOfferAcceptedWithLinkAsync(
        string recipientEmail,
        string listingTitle,
        decimal acceptedAmount,
        string conversationId,
        bool isBuyer)
    {
        if (!_isEnabled || string.IsNullOrEmpty(recipientEmail))
        {
            _logger.LogDebug("Skipping offer accepted notification - email not configured");
            return;
        }

        var subject = $"Offer Accepted: {listingTitle}";
        var conversationUrl = ConversationUrl(conversationId);
        var cartUrl = $"{_frontendUrl}/cart";

        var body = isBuyer
            ? $@"
<h2>Congratulations! Your Offer Was Accepted</h2>
<p>The seller has accepted your offer on <strong>{E(listingTitle)}</strong>.</p>

<h3>Order Details</h3>
<ul>
    <li><strong>Item:</strong> {E(listingTitle)}</li>
    <li><strong>Accepted Price:</strong> ${acceptedAmount:N2}</li>
</ul>

<p style=""margin: 24px 0;"">
    <a href=""{cartUrl}"" style=""{ButtonStyle}"">Complete Purchase</a>
</p>

<p><strong>Important:</strong> Please complete your purchase within 72 hours to secure this item at the agreed price.</p>

<p><a href=""{E(conversationUrl)}"">View Conversation</a></p>

"
            : $@"
<h2>You Accepted an Offer</h2>
<p>You have accepted an offer on <strong>{E(listingTitle)}</strong>.</p>

<h3>Sale Details</h3>
<ul>
    <li><strong>Item:</strong> {E(listingTitle)}</li>
    <li><strong>Accepted Price:</strong> ${acceptedAmount:N2}</li>
</ul>

<p>The buyer has been notified and has 72 hours to complete the purchase.</p>

<p><a href=""{E(conversationUrl)}"">View Conversation</a></p>

";

        await SendEmailAsync(recipientEmail, subject, body);
    }

    /// <summary>
    /// Send email notification when an order has shipped with tracking info
    /// </summary>
    public async Task SendOrderShippedNotificationAsync(
        string recipientEmail,
        string orderId,
        string trackingCarrier,
        string trackingNumber,
        List<string> itemTitles,
        string? carrierTrackingUrl = null)
    {
        if (!_isEnabled || string.IsNullOrEmpty(recipientEmail))
        {
            _logger.LogDebug("Skipping order shipped notification - email not configured");
            return;
        }

        // A link the carrier's own system gave us beats one built from the number, and is
        // the only one there is for carriers this site has no link pattern for.
        var trackingUrl = IsHttpsUrl(carrierTrackingUrl)
            ? carrierTrackingUrl
            : GetTrackingUrl(trackingCarrier, trackingNumber);
        var subject = "Your Order Has Shipped!";

        var itemsList = string.Join("", itemTitles.Select(t => $"<li>{E(t)}</li>"));

        var trackingLink = !string.IsNullOrEmpty(trackingUrl)
            ? $@"<p style=""margin: 24px 0;"">
                <a href=""{E(trackingUrl)}"" style=""{ButtonStyle}"">Track Your Package</a>
            </p>"
            : "";

        var body = $@"
<h2>Great News! Your Order Has Shipped</h2>
<p>Your order from Luke's Guitar Shop is on its way!</p>

<h3>Tracking Information</h3>
<ul>
    <li><strong>Carrier:</strong> {E(trackingCarrier)}</li>
    <li><strong>Tracking Number:</strong> {E(trackingNumber)}</li>
</ul>

{trackingLink}

<h3>Items in Your Order</h3>
<ul>
{itemsList}
</ul>

<p>Order Reference: #{E(orderId[^8..].ToUpper())}</p>

";

        await SendEmailAsync(recipientEmail, subject, body);
    }

    /// <summary>
    /// The money lines of an order email. With store credit or a deposit on the order, the
    /// total alone overstates what was charged, so those come off and the charge is shown.
    /// </summary>
    private static string PaymentSummaryHtml(
        decimal totalAmount, decimal storeCreditApplied, decimal depositApplied,
        decimal discountAmount = 0m, string? discountCode = null)
    {
        if (storeCreditApplied <= 0 && depositApplied <= 0 && discountAmount <= 0)
            return $"<p><strong>Total:</strong> ${totalAmount:N2}</p>";

        var charged = Math.Max(0m, totalAmount - discountAmount - storeCreditApplied - depositApplied);
        var lines = $"<li>Total: ${totalAmount:N2}</li>";
        if (discountAmount > 0)
        {
            var label = string.IsNullOrEmpty(discountCode)
                ? "Discount"
                : $"Discount ({E(discountCode)})";
            lines += $"<li>{label}: -${discountAmount:N2}</li>";
        }
        if (depositApplied > 0) lines += $"<li>Deposit already paid: -${depositApplied:N2}</li>";
        if (storeCreditApplied > 0) lines += $"<li>Store credit: -${storeCreditApplied:N2}</li>";
        lines += $"<li><strong>Charged: ${charged:N2}</strong></li>";
        return $"<ul style=\"list-style: none; padding-left: 0;\">{lines}</ul>";
    }

    /// <summary>
    /// Send order confirmation email to buyer
    /// </summary>
    public async Task SendOrderConfirmationToBuyerAsync(
        string buyerEmail,
        string orderId,
        List<(string Title, decimal Price, string Currency)> items,
        decimal totalAmount,
        string shippingName,
        string shippingAddress,
        decimal storeCreditApplied = 0m,
        decimal depositApplied = 0m,
        decimal discountAmount = 0m,
        string? discountCode = null)
    {
        if (!_isEnabled || string.IsNullOrEmpty(buyerEmail))
        {
            _logger.LogDebug("Skipping order confirmation to buyer - email not configured");
            return;
        }

        var subject = "Order Confirmed - Luke's Guitar Shop";

        var itemsList = string.Join("", items.Select(i =>
            $"<li><strong>{E(i.Title)}</strong> - ${i.Price:N2} {E(i.Currency)}</li>"));

        var body = $@"
<h2>Thank You for Your Order!</h2>
<p>Your order has been received and is being processed.</p>

<h3>Order Details</h3>
<p><strong>Order Reference:</strong> #{E(orderId[^8..].ToUpper())}</p>

<h3>Items Ordered</h3>
<ul>
{itemsList}
</ul>

{PaymentSummaryHtml(totalAmount, storeCreditApplied, depositApplied, discountAmount, discountCode)}

<h3>Shipping To</h3>
<p>
{E(shippingName)}<br>
{E(shippingAddress).Replace("\n", "<br>")}
</p>

<p>We'll send you another email with tracking information once your order ships.</p>

<p>If you have any questions about your order, please don't hesitate to contact us.</p>

";

        await SendEmailAsync(buyerEmail, subject, body);
    }

    /// <summary>
    /// Receipt for a guitar bought in person through the admin's phone. The buyer has no
    /// account, so this is the only record they get from us. The closing line depends on
    /// whether they walked out with the guitar or it is being shipped.
    /// </summary>
    public async Task SendInPersonReceiptToBuyerAsync(
        string buyerEmail,
        string orderId,
        List<(string Title, decimal Price, string Currency)> items,
        decimal totalAmount,
        bool handedOver,
        string buyerName,
        string shippingAddress)
    {
        if (!_isEnabled || string.IsNullOrEmpty(buyerEmail))
        {
            _logger.LogDebug("Skipping in-person receipt - email not configured");
            return;
        }

        var subject = "Your Receipt - Luke's Guitar Shop";

        var itemsList = string.Join("", items.Select(i =>
            $"<li><strong>{E(i.Title)}</strong> - ${i.Price:N2} {E(i.Currency)}</li>"));

        var fulfillmentSection = handedOver
            ? @"
<h3>Delivery</h3>
<p>You took the guitar with you today, so there is nothing left to ship. Enjoy it.</p>
"
            : $@"
<h3>Shipping To</h3>
<p>
{E(buyerName)}<br>
{E(shippingAddress).Replace("\n", "<br>")}
</p>

<p>We'll send you another email with tracking information once your guitar ships.</p>
";

        var body = $@"
<h2>Thanks for Your Purchase!</h2>
<p>{(string.IsNullOrWhiteSpace(buyerName) ? "Here is" : $"{E(buyerName)}, here is")} your receipt for today's purchase at Luke's Guitar Shop.</p>

<h3>Order Details</h3>
<p><strong>Order Reference:</strong> #{E(orderId[^8..].ToUpper())}</p>

<h3>Items</h3>
<ul>
{itemsList}
</ul>

<p><strong>Total paid:</strong> ${totalAmount:N2}</p>
{fulfillmentSection}
<p>If you have any questions about your purchase, just reply to this email.</p>

";

        await SendEmailAsync(buyerEmail, subject, body);
    }

    /// <summary>
    /// Send cancellation email to buyer
    /// </summary>
    public async Task SendOrderCancellationEmailAsync(
        string buyerEmail,
        string orderId,
        List<(string Title, decimal Price, string Currency)> items,
        decimal totalAmount)
    {
        if (!_isEnabled || string.IsNullOrEmpty(buyerEmail))
        {
            _logger.LogDebug("Skipping order cancellation email - email not configured");
            return;
        }

        var subject = "Your Order Has Been Cancelled - Luke's Guitar Shop";

        var itemsList = string.Join("", items.Select(i =>
            $"<li><strong>{E(i.Title)}</strong> - ${i.Price:N2} {E(i.Currency)}</li>"));

        var body = $@"
<h2>Your Order Has Been Cancelled</h2>
<p>We're sorry to let you know that your order has been cancelled.</p>

<h3>Order Details</h3>
<p><strong>Order Reference:</strong> #{E(orderId[^8..].ToUpper())}</p>

<h3>Items</h3>
<ul>
{itemsList}
</ul>

<p><strong>Total:</strong> ${totalAmount:N2}</p>

<h3>Refund</h3>
<p>Your refund is being processed and should appear within 5–10 business days depending on your payment method and bank.</p>

<p>If you have any questions, please don't hesitate to contact us.</p>

";

        await SendEmailAsync(buyerEmail, subject, body);
    }

    /// <summary>
    /// Send new order notification to seller
    /// </summary>
    public async Task SendNewOrderNotificationToSellerAsync(
        string orderId,
        List<(string Title, decimal Price, string Currency)> items,
        decimal totalAmount,
        string buyerName,
        string shippingAddress,
        string paymentMethod,
        decimal storeCreditApplied = 0m,
        decimal depositApplied = 0m,
        decimal discountAmount = 0m,
        string? discountCode = null)
    {
        if (!_isEnabled || string.IsNullOrEmpty(_sellerEmail))
        {
            _logger.LogDebug("Skipping new order notification to seller - email not configured");
            return;
        }

        var subject = $"New Order Received - ${totalAmount:N2}";

        var itemsList = string.Join("", items.Select(i =>
            $"<li><strong>{E(i.Title)}</strong> - ${i.Price:N2} {E(i.Currency)}</li>"));

        var body = $@"
<h2>New Order Received!</h2>
<p>You have received a new order.</p>

<h3>Order Details</h3>
<ul>
    <li><strong>Order Reference:</strong> #{E(orderId[^8..].ToUpper())}</li>
    <li><strong>Payment Method:</strong> {E(paymentMethod)}</li>
</ul>

{PaymentSummaryHtml(totalAmount, storeCreditApplied, depositApplied, discountAmount, discountCode)}

<h3>Items Sold</h3>
<ul>
{itemsList}
</ul>

<h3>Ship To</h3>
<p>
{E(buyerName)}<br>
{E(shippingAddress).Replace("\n", "<br>")}
</p>

<p style=""margin: 24px 0;"">
    <a href=""{_frontendUrl}/admin"" style=""{ButtonStyle}"">View in Admin Portal</a>
</p>

";

        await SendEmailAsync(_sellerEmail, subject, body);
    }

    /// <summary>
    /// Tells the owner about an event that has no email of its own (a Reverb sale, say), so
    /// the inbox holds every alert and the daily brief can read them there.
    /// </summary>
    public async Task SendOwnerAlertAsync(string title, string text, string path)
    {
        if (!_isEnabled || string.IsNullOrEmpty(_sellerEmail)) return;
        var body = $@"
<h2>{E(title)}</h2>
<p>{E(text)}</p>
<p><a href=""{E($"{_frontendUrl}{path}")}"" style=""{ButtonStyle}"">Open in admin</a></p>";
        await SendEmailAsync(_sellerEmail, title, body);
    }

    public async Task SendTradeInSubmittedAsync(string toEmail, string requestId, string brand, string model)
    {
        if (!_isEnabled || string.IsNullOrEmpty(toEmail)) return;
        var subject = "We received your trade-in request";
        var body = $@"
<h2>Thanks for submitting!</h2>
<p>We received your trade-in request for your <strong>{E(brand)} {E(model)}</strong>.</p>
<p>We'll review your photos and get back to you within 24 hours with two offers — a cash offer and a higher store-credit offer.</p>
<p><a href=""{E($"{_frontendUrl}/trade-in/{requestId}")}"" style=""{ButtonStyle}"">View your request</a></p>";
        await SendEmailAsync(toEmail, subject, body);
    }

    /// <summary>
    /// Tells the shop a paid merch order is stuck: Printful refused it, could not be
    /// reached, or failed it later. The buyer has paid, so this needs a person.
    /// </summary>
    public async Task SendMerchFulfillmentProblemAsync(string orderId, string buyerName, string reason)
    {
        if (!_isEnabled || string.IsNullOrEmpty(_sellerEmail)) return;
        var subject = $"Merch order #{orderId[^8..].ToUpper()} needs attention";
        var body = $@"
<h2>A merch order is stuck</h2>
<p>Order <strong>#{E(orderId[^8..].ToUpper())}</strong> for <strong>{E(buyerName)}</strong> has been paid for, but Printful is not making it.</p>
<p style=""{QuoteStyle}"">{E(reason)}</p>
<p>Open the Merch tab to send it again once the cause is fixed, or refund the buyer.</p>
<p><a href=""{E($"{_frontendUrl}/admin/other-tools?tab=merch")}"" style=""{ButtonStyle}"">Open merch orders</a></p>";
        await SendEmailAsync(_sellerEmail, subject, body);
    }

    private static bool IsHttpsUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

    public async Task SendTradeInSubmittedAdminAsync(string requestId, string brand, string model, string condition, int photoCount, string userEmail)
    {
        if (!_isEnabled || string.IsNullOrEmpty(_sellerEmail)) return;
        var guitar = E($"{brand} {model}");
        var subject = $"New trade-in: {brand} {model}";
        var body = $@"
<h2>New trade-in request</h2>
<p><strong>{guitar}</strong> ({E(condition)}), {photoCount} photo{(photoCount == 1 ? "" : "s")}.</p>
<p>From <strong>{E(userEmail)}</strong>. They've been told to expect an offer within 24 hours.</p>
<p><a href=""{E($"{_frontendUrl}/admin/trade-ins/{requestId}")}"" style=""{ButtonStyle}"">Review and send an offer</a></p>";
        await SendEmailAsync(_sellerEmail, subject, body);
    }

    public async Task SendTradeInInspectedAsync(string toEmail, string requestId, string brand, string model)
    {
        if (!_isEnabled || string.IsNullOrEmpty(toEmail)) return;
        var guitar = E($"{brand} {model}");
        var subject = "Your guitar passed inspection";
        var body = $@"
<h2>Inspection complete</h2>
<p>We've finished inspecting your <strong>{guitar}</strong>. Your payout is being processed now, and you'll get one more email when it's sent.</p>
<p><a href=""{E($"{_frontendUrl}/trade-in/{requestId}")}"" style=""{ButtonStyle}"">View your trade-in</a></p>";
        await SendEmailAsync(toEmail, subject, body);
    }

    public async Task SendTradeInOfferReadyAsync(string toEmail, string requestId, string brand, string model, decimal cashOffer, decimal creditOffer, DateTime expiresAt)
    {
        if (!_isEnabled || string.IsNullOrEmpty(toEmail)) return;
        var subject = $"Your trade-in offer for the {brand} {model} is ready";
        var body = $@"
<h2>Your offer is ready</h2>
<p>We've reviewed your <strong>{E(brand)} {E(model)}</strong> and put together two offers:</p>
<ul>
    <li><strong>Cash:</strong> ${cashOffer:N2}</li>
    <li><strong>Store credit:</strong> ${creditOffer:N2} (higher value!)</li>
</ul>
<p>This offer expires on <strong>{expiresAt:MMMM d, yyyy}</strong>.</p>
<p><a href=""{E($"{_frontendUrl}/trade-in/{requestId}")}"" style=""{ButtonStyle}"">Review your offer</a></p>
<p style=""color: {MutedColor}; font-size: 12px;"">Final offer subject to inspection. If condition differs, offer may be adjusted.</p>";
        await SendEmailAsync(toEmail, subject, body);
    }

    public async Task SendTradeInAcceptedShippingInstructionsAsync(string toEmail, string requestId, string brand, string model)
    {
        if (!_isEnabled || string.IsNullOrEmpty(toEmail)) return;
        var subject = "Next steps: shipping your guitar";
        var body = $@"
<h2>Thanks for accepting!</h2>
<p>Here's what happens next:</p>
<ol>
    <li>Tell us your return address on the trade-in page. It's where the guitar ships from, and where it comes back if anything falls through.</li>
    <li>We'll upload your prepaid shipping label within 1 business day of getting it.</li>
    <li>Pack your <strong>{E(brand)} {E(model)}</strong> securely (case + box, plenty of padding).</li>
    <li>Drop it off at the carrier indicated on the label.</li>
</ol>
<p><a href=""{E($"{_frontendUrl}/trade-in/{requestId}")}"" style=""{ButtonStyle}"">Add your return address</a></p>";
        await SendEmailAsync(toEmail, subject, body);
    }

    public async Task SendTradeInLabelReadyAsync(string toEmail, string requestId, string brand, string model, bool hasCustomsForms = false)
    {
        if (!_isEnabled || string.IsNullOrEmpty(toEmail)) return;
        var guitar = E($"{brand} {model}");
        var subject = "Your prepaid shipping label is ready";
        var intro = hasCustomsForms
            ? $"The prepaid shipping label and customs forms for your <strong>{guitar}</strong> are on your trade-in page. Download both there, along with the packing checklist."
            : $"The prepaid shipping label for your <strong>{guitar}</strong> is on your trade-in page. Download it there, along with the packing checklist.";
        var print = hasCustomsForms ? "Print the label and the customs forms, and pack" : "Print the label and pack";
        var attach = hasCustomsForms
            ? "Tape the label to the box, hand the customs forms to the carrier with it, and drop it off at the carrier shown on the label."
            : "Tape the label to the box and drop it off at the carrier shown on it.";
        var body = $@"
<h2>Your label is ready</h2>
<p>{intro}</p>
<ol>
    <li>{print} the guitar securely (case + box, plenty of padding).</li>
    <li>{attach}</li>
    <li>We'll email you when it arrives.</li>
</ol>
<p><a href=""{E($"{_frontendUrl}/trade-in/{requestId}")}"" style=""{ButtonStyle}"">Get your label</a></p>";
        await SendEmailAsync(toEmail, subject, body);
    }

    public async Task SendTradeInReturnAddressAdminAsync(string requestId, string brand, string model, string userEmail, GuitarDb.API.Models.UserShippingAddress address, bool changed)
    {
        if (!_isEnabled || string.IsNullOrEmpty(_sellerEmail)) return;
        var guitar = E($"{brand} {model}");
        var subject = changed
            ? $"Trade-in return address changed: {brand} {model}"
            : $"Trade-in accepted, label needed: {brand} {model}";
        var line2 = string.IsNullOrEmpty(address.Line2) ? "" : E(address.Line2) + "<br>";
        var body = $@"
<h2>{(changed ? "Return address changed" : "Offer accepted")}</h2>
<p><strong>{E(userEmail)}</strong> {(changed ? "changed the return address" : "accepted the offer and gave a return address")} for their <strong>{guitar}</strong>.</p>
<p>{E(address.FullName)}<br>{E(address.Line1)}<br>{line2}{E(address.City)}, {E(address.State)} {E(address.PostalCode)}<br>{E(address.Country)}</p>
<p><a href=""{E($"{_frontendUrl}/admin/trade-ins/{requestId}")}"" style=""{ButtonStyle}"">Upload the prepaid label</a></p>";
        await SendEmailAsync(_sellerEmail, subject, body);
    }

    public async Task SendTradeInDeclinedAdminAsync(string brand, string model, string userEmail)
    {
        if (!_isEnabled || string.IsNullOrEmpty(_sellerEmail)) return;
        var subject = $"Trade-in offer declined: {brand} {model}";
        var body = $@"
<h2>Offer Declined</h2>
<p>The user <strong>{E(userEmail)}</strong> declined the offer for their <strong>{E(brand)} {E(model)}</strong>.</p>
<p>You can send a new offer if you want to try again.</p>";
        await SendEmailAsync(_sellerEmail, subject, body);
    }

    public async Task SendTradeInRejectedByAdminAsync(string toEmail, string brand, string model, string? reason)
    {
        if (!_isEnabled || string.IsNullOrEmpty(toEmail)) return;
        var subject = $"Update on your trade-in: {brand} {model}";
        var reasonBlock = string.IsNullOrWhiteSpace(reason)
            ? string.Empty
            : $"<p><strong>Reason:</strong> {E(reason)}</p>";
        var body = $@"
<h2>We're unable to make an offer</h2>
<p>Thanks for submitting your <strong>{E(brand)} {E(model)}</strong> for trade-in. After reviewing the details, we're not able to make an offer at this time.</p>
{reasonBlock}
<p>You're welcome to submit other guitars in the future. Thanks for thinking of us!</p>";
        await SendEmailAsync(toEmail, subject, body);
    }

    public async Task SendTradeInReceivedAsync(string toEmail, string requestId, string brand, string model)
    {
        if (!_isEnabled || string.IsNullOrEmpty(toEmail)) return;
        var subject = "We got your guitar";
        var body = $@"
<h2>Your guitar arrived</h2>
<p>We received your <strong>{E(brand)} {E(model)}</strong> and are inspecting it now. We'll send you another update within 1–2 business days.</p>
<p><a href=""{E($"{_frontendUrl}/trade-in/{requestId}")}"">View your trade-in</a></p>";
        await SendEmailAsync(toEmail, subject, body);
    }

    public async Task SendTradeInPaymentSentAsync(string toEmail, string brand, string model, decimal amount, string? paypalTransactionId)
    {
        if (!_isEnabled || string.IsNullOrEmpty(toEmail)) return;
        var subject = "Your trade-in payment is on the way";
        var txnLine = string.IsNullOrEmpty(paypalTransactionId)
            ? string.Empty
            : $"<p>PayPal transaction ID: <code>{E(paypalTransactionId)}</code></p>";
        var body = $@"
<h2>Payment Sent</h2>
<p>We've sent <strong>${amount:N2}</strong> via PayPal for your <strong>{E(brand)} {E(model)}</strong>.</p>
{txnLine}
<p>Thanks for trading with us!</p>";
        await SendEmailAsync(toEmail, subject, body);
    }

    public async Task SendTradeInCreditIssuedAsync(string toEmail, string brand, string model, decimal amount, decimal newBalance)
    {
        if (!_isEnabled || string.IsNullOrEmpty(toEmail)) return;
        var subject = "Your store credit is ready to spend";
        var body = $@"
<h2>Store Credit Available</h2>
<p>We've added <strong>${amount:N2}</strong> in store credit for your <strong>{E(brand)} {E(model)}</strong>. Your new balance is <strong>${newBalance:N2}</strong>.</p>
<p>Apply it at checkout next time you shop.</p>
<p><a href=""{_frontendUrl}/account/credit"" style=""{ButtonStyle}"">View credit balance</a></p>";
        await SendEmailAsync(toEmail, subject, body);
    }

    // ---------------- Reservations / holds / deposits ----------------

    private static string ExpiryLine(DateTime? expiresAt)
    {
        if (!expiresAt.HasValue) return "This hold has no expiration date.";

        var days = (int)Math.Ceiling((expiresAt.Value - DateTime.UtcNow).TotalDays);
        var when = expiresAt.Value.ToString("MMMM d, yyyy");
        return days <= 0
            ? $"This hold expires today ({when})."
            : $"This hold expires {when} (in {days} day{(days == 1 ? "" : "s")}).";
    }

    /// <summary>Hold created — what's held, price, deposit (with pay link), expiry.</summary>
    public async Task SendReservationCreatedAsync(
        string toEmail,
        string listingTitle,
        string listingId,
        string reservationId,
        decimal agreedPrice,
        decimal tradeInCredit,
        bool depositRequired,
        decimal depositAmount,
        bool depositRefundable,
        DateTime? expiresAt)
    {
        if (!_isEnabled || string.IsNullOrEmpty(toEmail)) return;

        var subject = $"On hold for you: {listingTitle}";
        var payButton = depositRequired
            ? $@"<p><a href=""{E($"{_frontendUrl}/deposit/{reservationId}")}"" style=""{ButtonStyle}"">Pay deposit — ${depositAmount:N2}</a></p>
<p style=""color: {MutedColor}; font-size: 13px;"">This deposit is <strong>{(depositRefundable ? "refundable" : "non-refundable")}</strong>.</p>"
            : $@"<p><a href=""{E($"{_frontendUrl}/listing/{listingId}")}"" style=""{ButtonStyle}"">View your hold</a></p>";

        var body = $@"
<h2>We're holding this for you</h2>
<p><strong>{E(listingTitle)}</strong> is now reserved for you.</p>

<h3>Details</h3>
<ul>
    <li><strong>Agreed price:</strong> ${agreedPrice:N2}</li>
    {(tradeInCredit > 0 ? $"<li><strong>Trade-in credit:</strong> -${tradeInCredit:N2}</li>" : "")}
    {(depositRequired ? $"<li><strong>Deposit to secure it:</strong> ${depositAmount:N2}</li>" : "")}
    <li><strong>Balance due:</strong> ${Math.Max(0m, agreedPrice - tradeInCredit):N2}</li>
</ul>

<p>{ExpiryLine(expiresAt)}</p>

{payButton}
";

        await SendEmailAsync(toEmail, subject, body);
    }

    /// <summary>Deposit received — receipt with amount paid, balance due, time remaining.</summary>
    public async Task SendDepositReceivedAsync(
        string toEmail,
        string listingTitle,
        decimal depositPaid,
        decimal balanceDue,
        bool depositRefundable,
        DateTime? expiresAt)
    {
        if (!_isEnabled || string.IsNullOrEmpty(toEmail)) return;

        var subject = $"Deposit received — {listingTitle}";
        var body = $@"
<h2>Deposit received</h2>
<p>Thanks — your deposit is in and <strong>{E(listingTitle)}</strong> is locked in for you.</p>

<h3>Receipt</h3>
<ul>
    <li><strong>Deposit paid:</strong> ${depositPaid:N2}</li>
    <li><strong>Balance due:</strong> ${balanceDue:N2}</li>
</ul>

<p>{ExpiryLine(expiresAt)}</p>
<p style=""color: {MutedColor}; font-size: 13px;"">This deposit is <strong>{(depositRefundable ? "refundable" : "non-refundable")}</strong>.</p>

<p><a href=""{_frontendUrl}/cart"" style=""{ButtonStyle}"">Complete your purchase</a></p>
";

        await SendEmailAsync(toEmail, subject, body);
    }

    /// <summary>Sent 48 hours before expiry, only when not yet purchased.</summary>
    public async Task SendReservationExpiringSoonAsync(
        string toEmail,
        string listingTitle,
        string reservationId,
        decimal balanceDue,
        bool depositUnpaid,
        decimal depositAmount,
        DateTime expiresAt)
    {
        if (!_isEnabled || string.IsNullOrEmpty(toEmail)) return;

        var subject = $"Your hold expires soon — {listingTitle}";
        var cta = depositUnpaid
            ? $@"<p><a href=""{E($"{_frontendUrl}/deposit/{reservationId}")}"" style=""{ButtonStyle}"">Pay deposit — ${depositAmount:N2}</a></p>"
            : $@"<p><a href=""{_frontendUrl}/cart"" style=""{ButtonStyle}"">Complete purchase — ${balanceDue:N2}</a></p>";

        var body = $@"
<h2>Your hold expires soon</h2>
<p><strong>{E(listingTitle)}</strong> is still reserved for you, but not for much longer.</p>
<p>{ExpiryLine(expiresAt)}</p>
{cta}
<p>If you need more time, just reply to this email and we'll sort it out.</p>";

        await SendEmailAsync(toEmail, subject, body);
    }

    /// <summary>Hold expired — the guitar has been released.</summary>
    public async Task SendReservationExpiredAsync(string toEmail, string listingTitle)
    {
        if (!_isEnabled || string.IsNullOrEmpty(toEmail)) return;

        var subject = $"Your hold has expired — {listingTitle}";
        var body = $@"
<h2>Your hold has expired</h2>
<p>The hold on <strong>{E(listingTitle)}</strong> has run out, and it's back available to everyone.</p>
<p>If you're still interested, get in touch and we'll see what we can do.</p>
<p><a href=""{_frontendUrl}"" style=""{ButtonStyle}"">Browse the shop</a></p>";

        await SendEmailAsync(toEmail, subject, body);
    }

    /// <summary>Hold cancelled by the shop. Plain by design — no reason details.</summary>
    public async Task SendReservationCancelledAsync(string toEmail, string listingTitle)
    {
        if (!_isEnabled || string.IsNullOrEmpty(toEmail)) return;

        var subject = $"Your hold has been cancelled — {listingTitle}";
        var body = $@"
<h2>Your hold has been cancelled</h2>
<p>The hold on <strong>{E(listingTitle)}</strong> has been cancelled.</p>
<p>If you have questions, just reply to this email and we'll help.</p>";

        await SendEmailAsync(toEmail, subject, body);
    }

    /// <summary>Immediate admin notification when a deposit lands.</summary>
    public async Task SendDepositPaidAdminNotificationAsync(
        string listingTitle,
        string customerName,
        string customerEmail,
        decimal depositPaid,
        decimal balanceDue,
        string paymentMethod)
    {
        if (!_isEnabled || string.IsNullOrEmpty(_sellerEmail)) return;

        var subject = $"Deposit received: ${depositPaid:N2} — {listingTitle}";
        var body = $@"
<h2>Deposit received</h2>
<ul>
    <li><strong>Listing:</strong> {E(listingTitle)}</li>
    <li><strong>Customer:</strong> {E(customerName)} ({E(customerEmail)})</li>
    <li><strong>Deposit:</strong> ${depositPaid:N2} via {E(paymentMethod)}</li>
    <li><strong>Balance due:</strong> ${balanceDue:N2}</li>
</ul>
<p><a href=""{_frontendUrl}/admin/reservations"">Open reservations</a></p>";

        await SendEmailAsync(_sellerEmail, subject, body);
    }

    /// <summary>Daily digest of holds expiring within 48 hours.</summary>
    public async Task SendExpiringHoldsDigestAsync(List<(string Title, string Customer, DateTime? ExpiresAt, decimal BalanceDue)> rows)
    {
        if (!_isEnabled || string.IsNullOrEmpty(_sellerEmail) || rows.Count == 0) return;

        var subject = $"{rows.Count} hold{(rows.Count == 1 ? "" : "s")} expiring within 48 hours";
        var listItems = string.Join("", rows.Select(r =>
            $"<li><strong>{E(r.Title)}</strong> — {E(r.Customer)} — expires {(r.ExpiresAt.HasValue ? r.ExpiresAt.Value.ToString("MMM d, yyyy HH:mm") + " UTC" : "n/a")} — balance ${r.BalanceDue:N2}</li>"));

        var body = $@"
<h2>Holds expiring within 48 hours</h2>
<ul>{listItems}</ul>
<p><a href=""{_frontendUrl}/admin/reservations"">Open reservations</a></p>";

        await SendEmailAsync(_sellerEmail, subject, body);
    }

    /// <summary>A deposit-paid hold ran past expiry. Needs a human decision — never auto-released.</summary>
    public async Task SendReservationNeedsReviewAdminAsync(
        string listingTitle, string customerName, decimal depositPaid, string reason)
    {
        if (!_isEnabled || string.IsNullOrEmpty(_sellerEmail)) return;

        var subject = $"Needs review: {listingTitle}";
        var body = $@"
<h2>Reservation needs review</h2>
<p>A reservation with money attached needs your decision. It has <strong>not</strong> been released automatically.</p>
<ul>
    <li><strong>Listing:</strong> {E(listingTitle)}</li>
    <li><strong>Customer:</strong> {E(customerName)}</li>
    <li><strong>Deposit paid:</strong> ${depositPaid:N2}</li>
    <li><strong>Reason:</strong> {E(reason)}</li>
</ul>
<p>Extend it, refund the deposit, or keep it — your call.</p>
<p><a href=""{_frontendUrl}/admin/reservations"">Open reservations</a></p>";

        await SendEmailAsync(_sellerEmail, subject, body);
    }

    private static string? GetTrackingUrl(string carrier, string trackingNumber)
    {
        return carrier.ToUpper() switch
        {
            "UPS" => $"https://www.ups.com/track?tracknum={Uri.EscapeDataString(trackingNumber)}",
            "USPS" => $"https://tools.usps.com/go/TrackConfirmAction?tLabels={Uri.EscapeDataString(trackingNumber)}",
            "FEDEX" => $"https://www.fedex.com/fedextrack/?trknbr={Uri.EscapeDataString(trackingNumber)}",
            _ => null
        };
    }

    /// <summary>
    /// Wraps a template body in the branded shell: logo header, cream card, oxblood top
    /// rule, and the shared footer. Table layout because Outlook ignores div widths.
    /// </summary>
    private string Layout(string subject, string content)
    {
        foreach (var (tag, styled) in TagStyles)
            content = content.Replace(tag, styled);
        content = PlainLink.Replace(content, $"<a href=\"$1\" style=\"color: {Oxblood}; font-weight: 600;\">");

        var header = string.IsNullOrEmpty(_frontendUrl)
            ? $@"<span style=""font-family: {HeadingFont}; font-size: 24px; text-transform: uppercase; color: {Oxblood};"">Luke's Guitar Shop</span>"
            : $@"<a href=""{_frontendUrl}"" style=""text-decoration: none;""><img src=""{_frontendUrl}/images/logo-transparent.png"" width=""180"" alt=""Luke's Guitar Shop"" style=""display: block; width: 180px; max-width: 100%; height: auto; border: 0; font-family: {HeadingFont}; font-size: 24px; text-transform: uppercase; color: {Oxblood};""></a>";

        return $@"<!DOCTYPE html>
<html>
<head>
<meta charset=""utf-8"">
<meta name=""viewport"" content=""width=device-width, initial-scale=1"">
<title>{WebUtility.HtmlEncode(subject)}</title>
<link href=""https://fonts.googleapis.com/css2?family=Anton&family=Archivo:wght@400;600;700&family=JetBrains+Mono:wght@500&display=swap"" rel=""stylesheet"">
</head>
<body style=""margin: 0; padding: 0; background-color: {Paper};"">
<table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" border=""0"" style=""background-color: {Paper};"">
<tr><td align=""center"" style=""padding: 24px 12px;"">
<table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" border=""0"" style=""max-width: 600px; background-color: {Cream}; border: 1px solid {Rule}; border-top: 4px solid {Oxblood};"">
<tr><td style=""padding: 24px 32px; border-bottom: 1px solid {Rule};"">{header}</td></tr>
<tr><td style=""padding: 32px; font-family: {BodyFont}; font-size: 15px; line-height: 1.55; color: {Ink};"">
{content}
</td></tr>
<tr><td style=""padding: 20px 32px; border-top: 1px solid {Rule}; font-family: {BodyFont}; font-size: 12px; line-height: 1.5; color: {MutedColor};"">
<span style=""font-family: {MonoFont}; font-size: 11px; letter-spacing: 0.14em; text-transform: uppercase;"">Luke's Guitar Shop</span><br>
This is an automated message from Luke's Guitar Shop.
</td></tr>
</table>
</td></tr>
</table>
</body>
</html>";
    }

    /// <summary>
    /// Sends an email. Returns true on success, false if disabled or the send failed.
    /// Never throws - email failures shouldn't break the main functionality.
    /// </summary>
    private async Task<bool> SendEmailAsync(string toEmail, string subject, string htmlBody)
    {
        if (!_isEnabled)
        {
            _logger.LogDebug("Email service disabled, not sending: {Subject} to {Email}", subject, toEmail);
            return false;
        }

        try
        {
            using var client = new SmtpClient(_smtpHost!, _smtpPort);
            client.EnableSsl = true;
            client.Credentials = new NetworkCredential(_smtpUsername, _smtpPassword);

            var message = new MailMessage
            {
                From = new MailAddress(_fromEmail!, _fromName),
                Subject = subject,
                Body = Layout(subject, htmlBody),
                IsBodyHtml = true
            };
            message.To.Add(toEmail);

            await client.SendMailAsync(message);
            _logger.LogInformation("Email sent successfully: {Subject} to {Email}", subject, toEmail);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send email: {Subject} to {Email}", subject, toEmail);
            // Don't throw - email failures shouldn't break the main functionality
            return false;
        }
    }
}
