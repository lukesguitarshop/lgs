using GuitarDb.API.Models;

namespace GuitarDb.API.Services;

/// <summary>
/// Tells the owner something happened: the bell in the admin, a pop-up on their devices,
/// and an email when the event does not already send one of its own.
/// </summary>
public class OwnerAlertService
{
    private const int MaxTitle = 120;
    private const int MaxBody = 240;

    private readonly OwnerDeskStore _store;
    private readonly WebPushSender _push;
    private readonly EmailService _email;
    private readonly ILogger<OwnerAlertService> _logger;

    public OwnerAlertService(OwnerDeskStore store, WebPushSender push, EmailService email, ILogger<OwnerAlertService> logger)
    {
        _store = store;
        _push = push;
        _email = email;
        _logger = logger;
    }

    /// <summary>
    /// Never throws, so a sale or a message cannot fail because an alert did. Callers need
    /// not wait for it.
    /// </summary>
    /// <param name="key">Names the event. A second alert with the same key is dropped.</param>
    /// <param name="email">True for events with no email of their own.</param>
    /// <param name="tag">Pop-ups with the same tag replace each other on the device. Defaults to the key.</param>
    public async Task RaiseAsync(string type, string key, string title, string body, string path,
        bool email = false, string? tag = null)
    {
        try
        {
            var alert = new OwnerAlert
            {
                Key = key,
                Type = type,
                Title = Clip(title, MaxTitle),
                Body = Clip(body, MaxBody),
                Path = path
            };
            if (!await _store.AddAlertAsync(alert)) return;

            if (email) await _email.SendOwnerAlertAsync(alert.Title, alert.Body, alert.Path);
            await PushAsync(alert, tag ?? key);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not raise owner alert {Key}", key);
        }
    }

    public Task OrderAsync(Order order, string buyerName) => RaiseAsync(
        OwnerAlertType.Order, $"order:{order.Id}",
        $"New order: ${order.TotalAmount:N2}",
        $"{string.Join(", ", order.Items.Select(i => i.ListingTitle))} — {buyerName}",
        $"/order/{order.Id}");

    /// <summary>How many devices the pop-up went to.</summary>
    public async Task<int> PushAsync(OwnerAlert alert, string tag)
    {
        if (!_push.Enabled) return 0;
        var sent = 0;
        foreach (var device in await _store.GetDevicesAsync())
        {
            try
            {
                if (await _push.SendAsync(device, new { title = alert.Title, body = alert.Body, path = alert.Path, tag })) sent++;
                else await _store.RemoveDeviceAsync(device.Endpoint);
            }
            catch (Exception ex)
            {
                // One unreachable push service must not keep the other devices quiet.
                _logger.LogWarning(ex, "Could not send a pop-up to one device");
            }
        }
        return sent;
    }

    private static string Clip(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}
