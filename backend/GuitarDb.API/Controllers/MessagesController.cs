using GuitarDb.API.Models;
using GuitarDb.API.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using GuitarDb.API.Helpers;
using System.Security.Claims;

namespace GuitarDb.API.Controllers;

[ApiController]
[Route("api/messages")]
[Authorize]
public class MessagesController : ControllerBase
{
    // Every message also becomes an email to the shop, so its size is bounded.
    private const int MaxMessageLength = 5000;
    private const int MaxOfferNoteLength = 1000;

    private readonly MongoDbService _mongoDbService;
    private readonly EmailService _emailService;
    private readonly ILogger<MessagesController> _logger;
    private readonly IFileStorageService _fileStorage;
    private readonly ReservationService _reservationService;
    private static readonly TimeSpan OfferExpiration = TimeSpan.FromHours(48);

    private readonly OwnerAlertService _alerts;

    public MessagesController(
        MongoDbService mongoDbService,
        EmailService emailService,
        ILogger<MessagesController> logger,
        IFileStorageService fileStorage,
        ReservationService reservationService,
        OwnerAlertService alerts)
    {
        _alerts = alerts;
        _mongoDbService = mongoDbService;
        _emailService = emailService;
        _logger = logger;
        _fileStorage = fileStorage;
        _reservationService = reservationService;
    }

    /// <summary>
    /// Get all conversations for current user
    /// </summary>
    [HttpGet("conversations")]
    public async Task<IActionResult> GetConversations()
    {
        var userId = GetUserId();
        if (userId == null) return Unauthorized(new { error = "Invalid token" });

        var conversations = await _mongoDbService.GetConversationsByUserAsync(userId);

        // Three batched lookups for the whole inbox. This used to be three queries per
        // conversation (the other person, the listing, and up to 100 messages read back
        // just to count the unread ones), which made a busy inbox take seconds to open.
        string? OtherParticipant(Conversation c) => c.ParticipantIds.FirstOrDefault(p => p != userId);
        var usersTask = _mongoDbService.GetUsersByIdsAsync(conversations.Select(OtherParticipant));
        var listingsTask = _mongoDbService.GetListingCardsByIdsAsync(conversations.Select(c => c.ListingId));
        var unreadTask = _mongoDbService.GetUnreadCountsByConversationAsync(userId);
        await Task.WhenAll(usersTask, listingsTask, unreadTask);
        var users = usersTask.Result.ToDictionary(u => u.Id!, u => u);
        var listingCards = listingsTask.Result;
        var unreadCounts = unreadTask.Result;

        var result = new List<ConversationDto>();
        foreach (var conv in conversations)
        {
            var otherUserId = OtherParticipant(conv);
            var otherUser = otherUserId != null ? users.GetValueOrDefault(otherUserId) : null;
            var listing = conv.ListingId != null ? listingCards.GetValueOrDefault(conv.ListingId) : null;
            var unreadCount = unreadCounts.GetValueOrDefault(conv.Id!);

            result.Add(new ConversationDto
            {
                Id = conv.Id!,
                OtherUserId = otherUserId,
                OtherUserName = otherUser?.FullName ?? "Unknown",
                ListingId = conv.ListingId,
                ListingTitle = listing?.ListingTitle,
                ListingImage = listing?.Images?.FirstOrDefault(),
                LastMessage = conv.LastMessage,
                LastMessageAt = conv.LastMessageAt,
                CreatedAt = conv.CreatedAt,
                UnreadCount = unreadCount,
                // Offer fields
                ActiveOfferAmount = conv.ActiveOfferAmount,
                ActiveOfferBy = conv.ActiveOfferBy,
                PendingActionBy = conv.PendingActionBy,
                OfferExpiresAt = conv.OfferExpiresAt,
                OfferStatus = conv.OfferStatus,
                AcceptedAmount = conv.AcceptedAmount
            });
        }

        return Ok(result);
    }

    /// <summary>
    /// Get messages in a conversation
    /// </summary>
    [HttpGet("conversation/{conversationId}")]
    public async Task<IActionResult> GetConversationMessages(string conversationId, [FromQuery] int limit = 50)
    {
        var userId = GetUserId();
        if (userId == null) return Unauthorized(new { error = "Invalid token" });

        var conversation = await _mongoDbService.GetConversationByIdAsync(conversationId);
        if (conversation == null)
        {
            return NotFound(new { error = "Conversation not found" });
        }

        // Authorization: user must be a participant
        if (!conversation.ParticipantIds.Contains(userId))
        {
            return Forbid();
        }

        // Mark messages as read
        await _mongoDbService.MarkConversationMessagesAsReadAsync(conversationId, userId);

        var messages = await _mongoDbService.GetMessagesByConversationAsync(conversationId, limit);

        // Return in chronological order (oldest first)
        messages.Reverse();

        // A guest seller can reply in threads about their own guitars without being a
        // participant. The customer sees those as coming from the shop; the owner is told
        // who actually wrote them.
        var outsideSenderIds = messages
            .Select(m => m.SenderId)
            .Where(id => !conversation.ParticipantIds.Contains(id))
            .Distinct()
            .ToList();
        var outsideSenders = new Dictionary<string, User>();
        if (outsideSenderIds.Count > 0 && (await _mongoDbService.GetUserByIdAsync(userId))?.IsAdmin == true)
        {
            outsideSenders = (await _mongoDbService.GetUsersByIdsAsync(outsideSenderIds)).ToDictionary(u => u.Id!);
        }

        var result = messages.Select(m => new MessageDto
        {
            SenderLabel = outsideSenders.TryGetValue(m.SenderId, out var outside) ? $"Seller: {outside.FullName}" : null,
            Id = m.Id!,
            ConversationId = m.ConversationId,
            SenderId = m.SenderId,
            RecipientId = m.RecipientId,
            ListingId = m.ListingId,
            MessageText = m.MessageText,
            ImageUrls = m.ImageUrls,
            CreatedAt = m.CreatedAt,
            IsRead = m.IsRead,
            IsMine = m.SenderId == userId,
            Type = m.Type,
            OfferAmount = m.OfferAmount
        }).ToList();

        return Ok(result);
    }

    /// <summary>
    /// Send a new message (creates conversation if needed)
    /// Regular users can only message the admin; admin can message anyone
    /// </summary>
    [HttpPost]
    [EnableRateLimiting("public-write")]
    public async Task<IActionResult> SendMessage([FromBody] SendMessageRequest request)
    {
        var userId = GetUserId();
        if (userId == null) return Unauthorized(new { error = "Invalid token" });
        if (request.MessageText != null && request.MessageText.Length > MaxMessageLength)
            return BadRequest(new { error = $"Messages can be up to {MaxMessageLength} characters" });

        if (string.IsNullOrWhiteSpace(request.MessageText))
        {
            return BadRequest(new { error = "Message text is required" });
        }

        if (string.IsNullOrWhiteSpace(request.RecipientId))
        {
            return BadRequest(new { error = "Recipient is required" });
        }

        if (request.RecipientId == userId)
        {
            return BadRequest(new { error = "Cannot send message to yourself" });
        }

        // Verify recipient exists
        var recipient = await _mongoDbService.GetUserByIdAsync(request.RecipientId);
        if (recipient == null)
        {
            return BadRequest(new { error = "Recipient not found" });
        }

        // Check if sender is admin
        var sender = await _mongoDbService.GetUserByIdAsync(userId);
        var isAdminSender = sender?.IsAdmin ?? false;

        // Regular users can only message the admin
        if (!isAdminSender && !recipient.IsAdmin)
        {
            return BadRequest(new { error = "You can only message the shop owner" });
        }

        // Find or create conversation
        var conversation = await _mongoDbService.GetConversationByParticipantsAsync(
            userId, request.RecipientId, request.ListingId);

        if (conversation == null)
        {
            conversation = await _mongoDbService.CreateConversationAsync(new Conversation
            {
                ParticipantIds = new List<string> { userId, request.RecipientId },
                ListingId = request.ListingId
            });
        }

        // Create message
        var message = await _mongoDbService.CreateMessageAsync(new Message
        {
            ConversationId = conversation.Id!,
            SenderId = userId,
            RecipientId = request.RecipientId,
            ListingId = request.ListingId,
            MessageText = request.MessageText.Trim()
        });

        // Update conversation with last message
        var preview = request.MessageText.Length > 50
            ? request.MessageText.Substring(0, 47) + "..."
            : request.MessageText;
        await _mongoDbService.UpdateConversationLastMessageAsync(conversation.Id!, preview);

        // Send email notification to recipient
        MyListing? listing = null;
        if (request.ListingId != null)
        {
            listing = await _mongoDbService.GetMyListingByIdAsync(request.ListingId);
        }
        if (recipient.Email != null)
        {
            _ = _emailService.SendNewMessageNotificationAsync(
                recipient.Email,
                sender?.FullName ?? "Someone",
                preview,
                listing?.ListingTitle,
                conversation.Id);
        }

        if (!isAdminSender)
        {
            await LogMessageSentAsync(userId, listing, request.ListingId);
            await NotifyGuestSellerAsync(listing, userId, sender?.FullName, preview, conversation.Id!);
            _ = _alerts.RaiseAsync(OwnerAlertType.Message, $"message:{message.Id}",
                $"Message from {sender?.FullName ?? "a customer"}",
                listing != null ? $"{preview} (about {listing.ListingTitle})" : preview,
                $"/messages/{conversation.Id}", tag: $"conversation:{conversation.Id}");
        }

        return Ok(new MessageDto
        {
            Id = message.Id!,
            ConversationId = message.ConversationId,
            SenderId = message.SenderId,
            RecipientId = message.RecipientId,
            ListingId = message.ListingId,
            MessageText = message.MessageText,
            ImageUrls = message.ImageUrls,
            CreatedAt = message.CreatedAt,
            IsRead = message.IsRead,
            IsMine = true
        });
    }

    /// <summary>
    /// Send a message with image attachments
    /// </summary>
    [HttpPost("with-images")]
    [EnableRateLimiting("public-write")]
    [RequestSizeLimit(25 * 1024 * 1024)] // 25MB total limit
    [RequestFormLimits(MultipartBodyLengthLimit = 25 * 1024 * 1024)]
    public async Task<IActionResult> SendMessageWithImages([FromForm] SendMessageWithImagesRequest request)
    {
        var userId = GetUserId();
        if (userId == null) return Unauthorized(new { error = "Invalid token" });
        if (request.MessageText != null && request.MessageText.Length > MaxMessageLength)
            return BadRequest(new { error = $"Messages can be up to {MaxMessageLength} characters" });

        if (string.IsNullOrWhiteSpace(request.RecipientId))
        {
            return BadRequest(new { error = "Recipient is required" });
        }

        if (request.RecipientId == userId)
        {
            return BadRequest(new { error = "Cannot send message to yourself" });
        }

        // Verify recipient exists
        var recipient = await _mongoDbService.GetUserByIdAsync(request.RecipientId);
        if (recipient == null)
        {
            return BadRequest(new { error = "Recipient not found" });
        }

        // Check if sender is admin
        var sender = await _mongoDbService.GetUserByIdAsync(userId);
        var isAdminSender = sender?.IsAdmin ?? false;

        // Regular users can only message the admin
        if (!isAdminSender && !recipient.IsAdmin)
        {
            return BadRequest(new { error = "You can only message the shop owner" });
        }

        // Process images
        var imageUrls = new List<string>();
        if (request.Images != null && request.Images.Count > 0)
        {
            // Limit to 4 images
            var imagesToProcess = request.Images.Take(4).ToList();

            foreach (var image in imagesToProcess)
            {
                if (image.Length > 5 * 1024 * 1024) // 5MB limit per image
                {
                    return BadRequest(new { error = "Image size must be less than 5MB" });
                }

                // Judged by the file's own bytes, not by the type or name the sender gave it.
                var sniffed = await ImageSniffer.SniffAsync(image);
                if (sniffed == null)
                {
                    return BadRequest(new { error = "Invalid image type. Allowed: JPEG, PNG, GIF, WebP" });
                }

                try
                {
                    var fileName = $"{Guid.NewGuid()}{sniffed.Value.Extension}";
                    var key = $"messages/{fileName}";

                    using var msStream = image.OpenReadStream();
                    var imageUrl = await _fileStorage.UploadAsync(key, msStream, sniffed.Value.ContentType);
                    imageUrls.Add(imageUrl);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to save image");
                    return StatusCode(500, new { error = "Failed to upload image" });
                }
            }
        }

        // Find or create conversation
        var conversation = await _mongoDbService.GetConversationByParticipantsAsync(
            userId, request.RecipientId, request.ListingId);

        if (conversation == null)
        {
            conversation = await _mongoDbService.CreateConversationAsync(new Conversation
            {
                ParticipantIds = new List<string> { userId, request.RecipientId },
                ListingId = request.ListingId
            });
        }

        // Create message
        var message = await _mongoDbService.CreateMessageAsync(new Message
        {
            ConversationId = conversation.Id!,
            SenderId = userId,
            RecipientId = request.RecipientId,
            ListingId = request.ListingId,
            MessageText = request.MessageText?.Trim() ?? string.Empty,
            ImageUrls = imageUrls.Count > 0 ? imageUrls : null
        });

        // Update conversation with last message
        var preview = !string.IsNullOrEmpty(request.MessageText)
            ? (request.MessageText.Length > 50 ? request.MessageText.Substring(0, 47) + "..." : request.MessageText)
            : (imageUrls.Count > 0 ? $"[{imageUrls.Count} image(s)]" : "");
        await _mongoDbService.UpdateConversationLastMessageAsync(conversation.Id!, preview);

        // Send email notification to recipient
        MyListing? listing = null;
        if (request.ListingId != null)
        {
            listing = await _mongoDbService.GetMyListingByIdAsync(request.ListingId);
        }
        if (recipient.Email != null)
        {
            _ = _emailService.SendNewMessageNotificationAsync(
                recipient.Email,
                sender?.FullName ?? "Someone",
                preview,
                listing?.ListingTitle,
                conversation.Id);
        }

        if (!isAdminSender)
        {
            await LogMessageSentAsync(userId, listing, request.ListingId);
            await NotifyGuestSellerAsync(listing, userId, sender?.FullName, preview, conversation.Id!);
            _ = _alerts.RaiseAsync(OwnerAlertType.Message, $"message:{message.Id}",
                $"Message from {sender?.FullName ?? "a customer"}",
                listing != null ? $"{preview} (about {listing.ListingTitle})" : preview,
                $"/messages/{conversation.Id}", tag: $"conversation:{conversation.Id}");
        }

        return Ok(new MessageDto
        {
            Id = message.Id!,
            ConversationId = message.ConversationId,
            SenderId = message.SenderId,
            RecipientId = message.RecipientId,
            ListingId = message.ListingId,
            MessageText = message.MessageText,
            ImageUrls = message.ImageUrls,
            CreatedAt = message.CreatedAt,
            IsRead = message.IsRead,
            IsMine = true
        });
    }

    /// <summary>
    /// Mark a message as read
    /// </summary>
    [HttpPut("{messageId}/read")]
    public async Task<IActionResult> MarkAsRead(string messageId)
    {
        var userId = GetUserId();
        if (userId == null) return Unauthorized(new { error = "Invalid token" });

        var message = await _mongoDbService.GetMessageByIdAsync(messageId);
        if (message == null)
        {
            return NotFound(new { error = "Message not found" });
        }

        // Only recipient can mark as read
        if (message.RecipientId != userId)
        {
            return Forbid();
        }

        await _mongoDbService.MarkMessageAsReadAsync(messageId);

        return Ok(new { message = "Message marked as read" });
    }

    /// <summary>
    /// Admin only: rewrite the text of one of the admin's own text messages.
    /// Silent by design - no "edited" marker is stored or shown.
    /// </summary>
    [HttpPut("{messageId}")]
    public async Task<IActionResult> EditMessage(string messageId, [FromBody] EditMessageRequest request)
    {
        var userId = GetUserId();
        if (userId == null) return Unauthorized(new { error = "Invalid token" });

        var user = await _mongoDbService.GetUserByIdAsync(userId);
        if (user == null || !user.IsAdmin) return Forbid();

        var text = request.MessageText?.Trim();
        if (string.IsNullOrEmpty(text))
            return BadRequest(new { error = "Message text is required" });

        var message = await _mongoDbService.GetMessageByIdAsync(messageId);
        if (message == null)
            return NotFound(new { error = "Message not found" });

        if (message.SenderId != userId)
            return Forbid();

        if (message.Type != "text")
            return BadRequest(new { error = "Only text messages can be edited" });

        await _mongoDbService.UpdateMessageTextAsync(message, text);

        return Ok(new { success = true, messageText = text });
    }

    /// <summary>
    /// Admin only: remove one of the admin's own text messages for good.
    /// Silent by design - nothing is left in the thread for either side, and the
    /// inbox preview falls back to the message before it.
    /// </summary>
    [HttpDelete("{messageId}")]
    public async Task<IActionResult> DeleteMessage(string messageId)
    {
        var userId = GetUserId();
        if (userId == null) return Unauthorized(new { error = "Invalid token" });

        var user = await _mongoDbService.GetUserByIdAsync(userId);
        if (user == null || !user.IsAdmin) return Forbid();

        // Anything that isn't a real id would throw inside the driver.
        if (!MongoDB.Bson.ObjectId.TryParse(messageId, out _))
            return NotFound(new { error = "Message not found" });

        var message = await _mongoDbService.GetMessageByIdAsync(messageId);
        if (message == null)
            return NotFound(new { error = "Message not found" });

        if (message.SenderId != userId)
            return Forbid();

        // Offers and their accept / decline / expire notes carry the state of the deal.
        if (message.Type != "text")
            return BadRequest(new { error = "Only text messages can be deleted" });

        await _mongoDbService.DeleteMessageAsync(message);

        // The pictures go too. A failure here leaves a file nobody links to, so it is
        // logged rather than reported.
        foreach (var url in message.ImageUrls ?? new List<string>())
        {
            try
            {
                var fileName = Path.GetFileName(new Uri(url).AbsolutePath);
                if (!string.IsNullOrEmpty(fileName))
                    await _fileStorage.DeleteAsync($"messages/{fileName}");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to delete an image of deleted message {MessageId}", messageId);
            }
        }

        return Ok(new { success = true });
    }

    /// <summary>
    /// Get unread message count
    /// </summary>
    [HttpGet("unread-count")]
    public async Task<IActionResult> GetUnreadCount()
    {
        var userId = GetUserId();
        if (userId == null) return Unauthorized(new { error = "Invalid token" });

        var count = await _mongoDbService.GetUnreadMessageCountAsync(userId);

        return Ok(new { unreadCount = count });
    }

    /// <summary>
    /// Start a conversation with the admin (shop owner) about a listing
    /// </summary>
    [HttpPost("contact-seller")]
    [EnableRateLimiting("public-write")]
    public async Task<IActionResult> ContactSeller([FromBody] ContactSellerRequest request)
    {
        var userId = GetUserId();
        if (userId == null) return Unauthorized(new { error = "Invalid token" });

        if (string.IsNullOrWhiteSpace(request.ListingId))
        {
            return BadRequest(new { error = "Listing ID is required" });
        }

        // Verify listing exists
        var listing = await _mongoDbService.GetMyListingByIdAsync(request.ListingId);
        if (listing == null)
        {
            return NotFound(new { error = "Listing not found" });
        }

        // Find admin user (shop owner)
        var admin = await _mongoDbService.GetAdminUserAsync();
        if (admin == null)
        {
            _logger.LogError("No admin user found in database");
            return StatusCode(500, new { error = "Shop owner not configured" });
        }

        if (admin.Id == userId)
        {
            return BadRequest(new { error = "Cannot message yourself" });
        }

        // Find or create conversation
        var conversation = await _mongoDbService.GetConversationByParticipantsAsync(
            userId, admin.Id!, request.ListingId);

        if (conversation == null)
        {
            conversation = await _mongoDbService.CreateConversationAsync(new Conversation
            {
                ParticipantIds = new List<string> { userId, admin.Id! },
                ListingId = request.ListingId
            });
            _logger.LogInformation("Created new conversation {ConversationId} for listing {ListingId}",
                conversation.Id, request.ListingId);
        }

        return Ok(new ContactSellerResponse
        {
            ConversationId = conversation.Id!,
            SellerId = admin.Id!,
            SellerName = admin.FullName,
            ListingId = request.ListingId,
            ListingTitle = listing.ListingTitle
        });
    }

    /// <summary>
    /// Make an offer in a conversation (must have listingId)
    /// </summary>
    [HttpPost("conversations/{conversationId}/offer")]
    [EnableRateLimiting("public-write")]
    public async Task<IActionResult> MakeOffer(string conversationId, [FromBody] MakeOfferRequest request)
    {
        var userId = GetUserId();
        if (userId == null) return Unauthorized(new { error = "Invalid token" });
        if (request.Message != null && request.Message.Length > MaxOfferNoteLength)
            return BadRequest(new { error = $"The note can be up to {MaxOfferNoteLength} characters" });

        if (request.OfferAmount <= 0)
            return BadRequest(new { error = "Offer amount must be positive" });

        if (request.OfferAmount > 99999)
            return BadRequest(new { error = "Offer amount cannot exceed $99,999" });

        // Offers are shown everywhere as whole dollars, so a fractional amount would be
        // displayed as one price and charged as another.
        if (request.OfferAmount != decimal.Truncate(request.OfferAmount))
            return BadRequest(new { error = "Offer amount must be a whole dollar amount" });

        var conversation = await _mongoDbService.GetConversationByIdAsync(conversationId);
        if (conversation == null)
            return NotFound(new { error = "Conversation not found" });

        if (!conversation.ParticipantIds.Contains(userId))
            return Forbid();

        if (conversation.ListingId == null)
            return BadRequest(new { error = "Cannot make offer - conversation not linked to a listing" });

        if (conversation.OfferStatus == "active")
            return BadRequest(new { error = "There is already an active offer in this conversation" });

        // Determine buyer/seller
        var admin = await _mongoDbService.GetAdminUserAsync();
        var isBuyer = userId != admin?.Id;
        var otherUserId = conversation.ParticipantIds.First(p => p != userId);
        var pendingActionBy = isBuyer ? "seller" : "buyer";

        // A reserved guitar stops taking offers. The admin can still counter inside an
        // existing thread (e.g. the accepted-offer thread that created the reservation),
        // so this only blocks buyers.
        if (isBuyer && !await _reservationService.CanAcceptOffersAsync(conversation.ListingId))
        {
            return BadRequest(new { error = ReservationService.GenericOfferMessage });
        }

        // Create offer message
        var message = await _mongoDbService.CreateMessageAsync(new Message
        {
            ConversationId = conversationId,
            SenderId = userId,
            RecipientId = otherUserId,
            ListingId = conversation.ListingId,
            MessageText = request.Message ?? $"Offer: ${request.OfferAmount:N0}",
            Type = "offer",
            OfferAmount = request.OfferAmount
        });

        // Update conversation state
        await _mongoDbService.UpdateConversationOfferStateAsync(
            conversationId,
            activeOfferAmount: request.OfferAmount,
            activeOfferBy: userId,
            pendingActionBy: pendingActionBy,
            offerExpiresAt: DateTime.UtcNow.Add(OfferExpiration),
            offerStatus: "active"
        );

        await _mongoDbService.UpdateConversationLastMessageAsync(conversationId, $"Offer: ${request.OfferAmount:N0}");

        // Send email notification
        var recipient = await _mongoDbService.GetUserByIdAsync(otherUserId);
        var sender = await _mongoDbService.GetUserByIdAsync(userId);
        var listing = await _mongoDbService.GetMyListingByIdAsync(conversation.ListingId);

        if (recipient?.Email != null)
        {
            await _emailService.SendOfferNotificationAsync(
                recipient.Email,
                listing?.ListingTitle ?? "a listing",
                request.OfferAmount,
                conversationId,
                isCounter: false
            );
        }

        if (isBuyer)
        {
            RaiseOfferAlert(message.Id!, $"New offer: ${request.OfferAmount:N0}", listing, conversationId);
            await _mongoDbService.LogActivityAsync(userId, "offer_made",
                $"Offered ${request.OfferAmount:N0} on {listing?.ListingTitle ?? "a listing"}", conversation.ListingId);
        }

        return Ok(new { success = true, messageId = message.Id });
    }

    /// <summary>
    /// Accept the active offer
    /// </summary>
    [HttpPost("conversations/{conversationId}/accept")]
    [EnableRateLimiting("public-write")]
    public async Task<IActionResult> AcceptOffer(string conversationId)
    {
        var userId = GetUserId();
        if (userId == null) return Unauthorized(new { error = "Invalid token" });

        var conversation = await _mongoDbService.GetConversationByIdAsync(conversationId);
        if (conversation == null)
            return NotFound(new { error = "Conversation not found" });

        if (!conversation.ParticipantIds.Contains(userId))
            return Forbid();

        if (conversation.OfferStatus != "active")
            return BadRequest(new { error = "No active offer to accept" });

        // The expiry job only runs every 15 minutes; don't let a lapsed offer be accepted
        // in the gap.
        if (conversation.OfferExpiresAt.HasValue && conversation.OfferExpiresAt.Value <= DateTime.UtcNow)
            return BadRequest(new { error = "This offer has expired" });

        // Verify it's the recipient's turn
        var admin = await _mongoDbService.GetAdminUserAsync();
        var isBuyer = userId != admin?.Id;
        var expectedPendingBy = isBuyer ? "buyer" : "seller";

        if (conversation.PendingActionBy != expectedPendingBy)
            return BadRequest(new { error = "It's not your turn to respond to this offer" });

        var otherUserId = conversation.ParticipantIds.First(p => p != userId);
        var acceptedAmount = conversation.ActiveOfferAmount ?? 0;

        // Create accept message
        var accepted = await _mongoDbService.CreateMessageAsync(new Message
        {
            ConversationId = conversationId,
            SenderId = userId,
            RecipientId = otherUserId,
            ListingId = conversation.ListingId,
            MessageText = $"Accepted offer of ${acceptedAmount:N0}",
            Type = "accept",
            OfferAmount = acceptedAmount
        });

        // Update conversation state
        await _mongoDbService.UpdateConversationOfferStateAsync(
            conversationId,
            activeOfferAmount: null,
            activeOfferBy: null,
            pendingActionBy: null,
            offerExpiresAt: null,
            offerStatus: "accepted",
            acceptedAmount: acceptedAmount
        );

        await _mongoDbService.UpdateConversationLastMessageAsync(conversationId, $"Offer accepted: ${acceptedAmount:N0}");

        // Send email notification
        var recipient = await _mongoDbService.GetUserByIdAsync(otherUserId);
        var listing = await _mongoDbService.GetMyListingByIdAsync(conversation.ListingId);

        // The recipient of the acceptance email is the other user (the one who made the offer)
        var otherUserIsBuyer = conversation.ActiveOfferBy != admin?.Id;

        if (recipient?.Email != null)
        {
            await _emailService.SendOfferAcceptedWithLinkAsync(
                recipient.Email,
                listing?.ListingTitle ?? "a listing",
                acceptedAmount,
                conversationId,
                isBuyer: otherUserIsBuyer
            );
        }

        // An accepted offer IS a reservation. Creating one here means the offer flow and
        // the hold/trade-in flow share a single enforcement path and a single place the
        // admin looks to see what is spoken for.
        //
        // Note this no longer disables the listing: reserved guitars stay visible and
        // browsable with an "On Hold" badge, and the reservation is what blocks everyone
        // except the buyer from checking out.
        if (conversation.ListingId != null && listing != null)
        {
            // Determine who the buyer is (the non-admin participant)
            var buyerId = isBuyer ? userId : otherUserId;

            var existingReservation = await _mongoDbService.GetActiveReservationByListingAsync(conversation.ListingId);
            if (existingReservation != null)
            {
                // Someone already holds this guitar. Don't silently overwrite that.
                _logger.LogWarning(
                    "Offer accepted on listing {ListingId} which already has active reservation {ReservationId}",
                    conversation.ListingId, existingReservation.Id);

                await _mongoDbService.FlagReservationForReviewAsync(
                    existingReservation.Id!,
                    $"An offer of ${acceptedAmount:N2} was accepted in conversation {conversationId} " +
                    "while this reservation was active. Decide which buyer gets the guitar.");
            }
            else
            {
                var reservation = new Reservation
                {
                    ListingId = conversation.ListingId,
                    UserId = buyerId,
                    Type = ReservationType.OfferAccepted,
                    Status = ReservationStatus.Pending,
                    AgreedPrice = acceptedAmount,
                    TradeInCredit = 0m,
                    DepositRequired = false,
                    DepositAmount = 0m,
                    // Preserves the original 72-hour window on accepted offers.
                    ExpiresAt = DateTime.UtcNow.AddHours(72),
                    SourceConversationId = conversationId,
                    InternalNote = "Created automatically when this offer was accepted."
                };

                await _mongoDbService.CreateReservationAsync(reservation);

                // Same locked-cart behaviour as before, now driven by the reservation.
                await _reservationService.LockIntoCartAsync(reservation, listing);
            }

            // Auto-decline all other active offers on this listing
            var rejectedConversations = await _mongoDbService.RejectAllConversationOffersOnListingsAsync(
                new[] { conversation.ListingId },
                excludeConversationId: conversationId
            );

            if (rejectedConversations.Count > 0)
            {
                _logger.LogInformation("Auto-declined {Count} other offers on listing {ListingId}", rejectedConversations.Count, conversation.ListingId);

                // Send rejection emails to affected buyers
                foreach (var rejectedConv in rejectedConversations)
                {
                    if (rejectedConv.ActiveOfferBy != null)
                    {
                        var rejectedBuyer = await _mongoDbService.GetUserByIdAsync(rejectedConv.ActiveOfferBy);
                        if (rejectedBuyer?.Email != null && rejectedConv.ActiveOfferAmount.HasValue)
                        {
                            _ = _emailService.SendOfferRejectedNotificationAsync(
                                rejectedBuyer.Email,
                                listing?.ListingTitle ?? "a listing",
                                rejectedConv.ActiveOfferAmount.Value,
                                "Another offer was accepted for this item.");
                        }
                    }
                }
            }
        }

        if (isBuyer)
        {
            RaiseOfferAlert(accepted.Id!, $"Offer accepted: ${acceptedAmount:N0}", listing, conversationId);
            await _mongoDbService.LogActivityAsync(userId, "offer_accepted",
                $"Accepted the shop's ${acceptedAmount:N0} offer on {listing?.ListingTitle ?? "a listing"}", conversation.ListingId);
        }

        return Ok(new { success = true, acceptedAmount });
    }

    /// <summary>
    /// Decline the active offer
    /// </summary>
    [HttpPost("conversations/{conversationId}/decline")]
    [EnableRateLimiting("public-write")]
    public async Task<IActionResult> DeclineOffer(string conversationId, [FromBody] DeclineOfferRequest? request = null)
    {
        var userId = GetUserId();
        if (userId == null) return Unauthorized(new { error = "Invalid token" });
        if (request?.Reason != null && request.Reason.Length > MaxOfferNoteLength)
            return BadRequest(new { error = $"The reason can be up to {MaxOfferNoteLength} characters" });

        var conversation = await _mongoDbService.GetConversationByIdAsync(conversationId);
        if (conversation == null)
            return NotFound(new { error = "Conversation not found" });

        if (!conversation.ParticipantIds.Contains(userId))
            return Forbid();

        if (conversation.OfferStatus != "active")
            return BadRequest(new { error = "No active offer to decline" });

        // Verify it's the recipient's turn
        var admin = await _mongoDbService.GetAdminUserAsync();
        var isBuyer = userId != admin?.Id;
        var expectedPendingBy = isBuyer ? "buyer" : "seller";

        if (conversation.PendingActionBy != expectedPendingBy)
            return BadRequest(new { error = "It's not your turn to respond to this offer" });

        var otherUserId = conversation.ParticipantIds.First(p => p != userId);
        var declinedAmount = conversation.ActiveOfferAmount ?? 0;

        // Create decline message
        var messageText = string.IsNullOrWhiteSpace(request?.Reason)
            ? $"Declined offer of ${declinedAmount:N0}"
            : $"Declined offer of ${declinedAmount:N0}: {request.Reason}";

        var declined = await _mongoDbService.CreateMessageAsync(new Message
        {
            ConversationId = conversationId,
            SenderId = userId,
            RecipientId = otherUserId,
            ListingId = conversation.ListingId,
            MessageText = messageText,
            Type = "decline",
            OfferAmount = declinedAmount
        });

        // Update conversation state
        await _mongoDbService.UpdateConversationOfferStateAsync(
            conversationId,
            activeOfferAmount: null,
            activeOfferBy: null,
            pendingActionBy: null,
            offerExpiresAt: null,
            offerStatus: "declined"
        );

        await _mongoDbService.UpdateConversationLastMessageAsync(conversationId, "Offer declined");

        // Send email notification
        var recipient = await _mongoDbService.GetUserByIdAsync(otherUserId);
        var listing = await _mongoDbService.GetMyListingByIdAsync(conversation.ListingId);

        if (recipient?.Email != null)
        {
            await _emailService.SendOfferDeclinedNotificationAsync(
                recipient.Email,
                listing?.ListingTitle ?? "a listing",
                conversationId,
                request?.Reason
            );
        }

        if (isBuyer)
        {
            RaiseOfferAlert(declined.Id!, $"Your ${declinedAmount:N0} offer was declined", listing, conversationId);
            await _mongoDbService.LogActivityAsync(userId, "offer_declined",
                $"Declined the shop's ${declinedAmount:N0} offer on {listing?.ListingTitle ?? "a listing"}", conversation.ListingId);
        }

        return Ok(new { success = true });
    }

    /// <summary>
    /// Counter the active offer with a new amount
    /// </summary>
    [HttpPost("conversations/{conversationId}/counter")]
    [EnableRateLimiting("public-write")]
    public async Task<IActionResult> CounterOffer(string conversationId, [FromBody] MakeOfferRequest request)
    {
        var userId = GetUserId();
        if (userId == null) return Unauthorized(new { error = "Invalid token" });
        if (request.Message != null && request.Message.Length > MaxOfferNoteLength)
            return BadRequest(new { error = $"The note can be up to {MaxOfferNoteLength} characters" });

        if (request.OfferAmount <= 0)
            return BadRequest(new { error = "Offer amount must be positive" });

        if (request.OfferAmount > 99999)
            return BadRequest(new { error = "Offer amount cannot exceed $99,999" });

        // Offers are shown everywhere as whole dollars, so a fractional amount would be
        // displayed as one price and charged as another.
        if (request.OfferAmount != decimal.Truncate(request.OfferAmount))
            return BadRequest(new { error = "Offer amount must be a whole dollar amount" });

        var conversation = await _mongoDbService.GetConversationByIdAsync(conversationId);
        if (conversation == null)
            return NotFound(new { error = "Conversation not found" });

        if (!conversation.ParticipantIds.Contains(userId))
            return Forbid();

        if (conversation.OfferStatus != "active")
            return BadRequest(new { error = "No active offer to counter" });

        // Verify it's the recipient's turn
        var admin = await _mongoDbService.GetAdminUserAsync();
        var isBuyer = userId != admin?.Id;
        var expectedPendingBy = isBuyer ? "buyer" : "seller";

        if (conversation.PendingActionBy != expectedPendingBy)
            return BadRequest(new { error = "It's not your turn to respond to this offer" });

        var otherUserId = conversation.ParticipantIds.First(p => p != userId);
        var previousAmount = conversation.ActiveOfferAmount ?? 0;
        var newPendingActionBy = isBuyer ? "seller" : "buyer";

        // Create counter message (marks the old offer as countered)
        await _mongoDbService.CreateMessageAsync(new Message
        {
            ConversationId = conversationId,
            SenderId = userId,
            RecipientId = otherUserId,
            ListingId = conversation.ListingId,
            MessageText = $"Countered ${previousAmount:N0} with ${request.OfferAmount:N0}",
            Type = "counter",
            OfferAmount = previousAmount
        });

        // Create new offer message
        var counter = await _mongoDbService.CreateMessageAsync(new Message
        {
            ConversationId = conversationId,
            SenderId = userId,
            RecipientId = otherUserId,
            ListingId = conversation.ListingId,
            MessageText = $"Counter offer: ${request.OfferAmount:N0}",
            Type = "offer",
            OfferAmount = request.OfferAmount
        });

        // Update conversation state with new offer
        await _mongoDbService.UpdateConversationOfferStateAsync(
            conversationId,
            activeOfferAmount: request.OfferAmount,
            activeOfferBy: userId,
            pendingActionBy: newPendingActionBy,
            offerExpiresAt: DateTime.UtcNow.AddHours(48),
            offerStatus: "active"
        );

        await _mongoDbService.UpdateConversationLastMessageAsync(conversationId, $"Counter offer: ${request.OfferAmount:N0}");

        // Send email notification
        var recipient = await _mongoDbService.GetUserByIdAsync(otherUserId);
        var listing = await _mongoDbService.GetMyListingByIdAsync(conversation.ListingId);

        if (recipient?.Email != null)
        {
            await _emailService.SendOfferNotificationAsync(
                recipient.Email,
                listing?.ListingTitle ?? "a listing",
                request.OfferAmount,
                conversationId,
                isCounter: true
            );
        }

        if (isBuyer)
        {
            RaiseOfferAlert(counter.Id!, $"Counter offer: ${request.OfferAmount:N0}", listing, conversationId);
            await _mongoDbService.LogActivityAsync(userId, "offer_countered",
                $"Countered ${previousAmount:N0} with ${request.OfferAmount:N0} on {listing?.ListingTitle ?? "a listing"}",
                conversation.ListingId);
        }

        return Ok(new { success = true, newOfferAmount = request.OfferAmount });
    }

    private void RaiseOfferAlert(string messageId, string title, MyListing? listing, string conversationId) =>
        _ = _alerts.RaiseAsync(OwnerAlertType.Offer, $"offer:{messageId}", title,
            listing?.ListingTitle ?? "A listing", $"/messages/{conversationId}", tag: $"conversation:{conversationId}");

    private Task LogMessageSentAsync(string userId, MyListing? listing, string? listingId)
    {
        var description = listing != null
            ? $"Sent a message about {listing.ListingTitle}"
            : "Sent a message to the shop";
        return _mongoDbService.LogActivityAsync(userId, "message_sent", description, listingId);
    }

    /// <summary>
    /// A customer wrote about a guest seller's guitar: the shop owner is the recipient, but
    /// the seller can answer it from their portal, so they hear about it too.
    /// </summary>
    private async Task NotifyGuestSellerAsync(MyListing? listing, string senderId, string? senderName, string preview, string conversationId)
    {
        if (string.IsNullOrEmpty(listing?.SellerId) || listing.SellerId == senderId) return;

        var seller = await _mongoDbService.GetUserByIdAsync(listing.SellerId);
        if (seller == null || !seller.IsSeller || string.IsNullOrEmpty(seller.Email)) return;

        _ = _emailService.SendNewMessageNotificationAsync(
            seller.Email,
            senderName ?? "A customer",
            preview,
            listing.ListingTitle,
            conversationId,
            conversationPath: $"/seller/messages/{conversationId}");
    }

    private string? GetUserId()
    {
        return User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
    }
}

public class SendMessageRequest
{
    public string RecipientId { get; set; } = string.Empty;
    public string MessageText { get; set; } = string.Empty;
    public string? ListingId { get; set; }
}

public class EditMessageRequest
{
    public string? MessageText { get; set; }
}

public class ConversationDto
{
    public string Id { get; set; } = string.Empty;
    public string? OtherUserId { get; set; }
    public string OtherUserName { get; set; } = string.Empty;
    public string? ListingId { get; set; }
    public string? ListingTitle { get; set; }
    public string? ListingImage { get; set; }
    public string? LastMessage { get; set; }
    public DateTime? LastMessageAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public int UnreadCount { get; set; }
    // Offer fields
    public decimal? ActiveOfferAmount { get; set; }
    public string? ActiveOfferBy { get; set; }
    public string? PendingActionBy { get; set; }
    public DateTime? OfferExpiresAt { get; set; }
    public string? OfferStatus { get; set; }
    public decimal? AcceptedAmount { get; set; }
}

public class MessageDto
{
    public string Id { get; set; } = string.Empty;
    public string ConversationId { get; set; } = string.Empty;
    public string SenderId { get; set; } = string.Empty;
    public string RecipientId { get; set; } = string.Empty;
    public string? ListingId { get; set; }
    public string MessageText { get; set; } = string.Empty;
    public List<string>? ImageUrls { get; set; }
    public DateTime CreatedAt { get; set; }
    public bool IsRead { get; set; }
    public bool IsMine { get; set; }
    public string Type { get; set; } = "text";
    public decimal? OfferAmount { get; set; }
    /// <summary>Set only for the owner, on a message a guest seller wrote in this thread.</summary>
    public string? SenderLabel { get; set; }
}

public class ContactSellerRequest
{
    public string ListingId { get; set; } = string.Empty;
}

public class ContactSellerResponse
{
    public string ConversationId { get; set; } = string.Empty;
    public string SellerId { get; set; } = string.Empty;
    public string SellerName { get; set; } = string.Empty;
    public string ListingId { get; set; } = string.Empty;
    public string? ListingTitle { get; set; }
}

public class SendMessageWithImagesRequest
{
    public string RecipientId { get; set; } = string.Empty;
    public string? MessageText { get; set; }
    public string? ListingId { get; set; }
    public List<IFormFile>? Images { get; set; }
}

public class MakeOfferRequest
{
    public decimal OfferAmount { get; set; }
    public string? Message { get; set; }
}

public class DeclineOfferRequest
{
    public string? Reason { get; set; }
}
