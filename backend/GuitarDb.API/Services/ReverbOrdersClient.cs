using System.Globalization;
using System.Text;
using System.Text.Json;
using GuitarDb.API.Models.Reverb;

namespace GuitarDb.API.Services;

/// <summary>
/// The shop's own Reverb sales. The API key needs the read_orders scope, and write_orders
/// to add tracking.
/// </summary>
public class ReverbOrdersClient
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly ILogger<ReverbOrdersClient> _logger;

    public ReverbOrdersClient(HttpClient httpClient, IConfiguration configuration, ILogger<ReverbOrdersClient> logger)
    {
        _httpClient = httpClient;
        _configuration = configuration;
        _logger = logger;

        _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {_configuration["ReverbApi:ApiKey"] ?? ""}");
        _httpClient.DefaultRequestHeaders.Add("Accept", "application/hal+json");
        _httpClient.DefaultRequestHeaders.Add("Accept-Version", "3.0");
    }

    private string BaseUrl => _configuration["ReverbApi:BaseUrl"] ?? "https://api.reverb.com/api";

    /// <summary>One page of sales, newest first. Throws <see cref="ReverbOrdersException"/> when Reverb refuses.</summary>
    public Task<ReverbOrdersResponse> GetOrdersAsync(
        bool awaitingShipment, int page, int perPage, DateTime? updatedSince = null, CancellationToken cancellationToken = default) =>
        GetPageAsync(awaitingShipment ? "selling/awaiting_shipment" : "selling/all", page, perPage, updatedSince, cancellationToken);

    /// <summary>One page of what the shop bought on Reverb, in the same shape as its sales.</summary>
    public Task<ReverbOrdersResponse> GetPurchasesAsync(
        int page, int perPage, DateTime? updatedSince = null, CancellationToken cancellationToken = default) =>
        GetPageAsync("buying/all", page, perPage, updatedSince, cancellationToken);

    private async Task<ReverbOrdersResponse> GetPageAsync(
        string list, int page, int perPage, DateTime? updatedSince, CancellationToken cancellationToken)
    {
        var url = $"{BaseUrl}/my/orders/{list}?page={page}&per_page={perPage}";
        if (updatedSince.HasValue)
        {
            var since = updatedSince.Value.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            url += $"&updated_start_date={Uri.EscapeDataString(since)}";
        }

        using var response = await _httpClient.GetAsync(url, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode) throw Refused((int)response.StatusCode, content, "read_orders");

        return JsonSerializer.Deserialize<ReverbOrdersResponse>(content) ?? new ReverbOrdersResponse();
    }

    /// <summary>Marks an order shipped. Reverb emails the buyer the tracking number.</summary>
    public async Task ShipAsync(string orderNumber, string provider, string trackingNumber, CancellationToken cancellationToken = default)
    {
        var body = JsonSerializer.Serialize(new { provider, tracking_number = trackingNumber, send_notification = true });
        using var content = new StringContent(body, Encoding.UTF8, "application/hal+json");
        using var response = await _httpClient.PostAsync(
            $"{BaseUrl}/my/orders/selling/{Uri.EscapeDataString(orderNumber)}/ship", content, cancellationToken);
        if (response.IsSuccessStatusCode) return;

        throw Refused((int)response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken), "write_orders");
    }

    private ReverbOrdersException Refused(int status, string content, string scope)
    {
        _logger.LogWarning("Reverb orders request returned HTTP {Status}", status);
        var reason = ReverbDealFinderClient.ReadErrorMessage(content);
        return new ReverbOrdersException(status is 401 or 403
            ? $"Reverb refused the shop's API key ({reason ?? $"HTTP {status}"}). The key needs the {scope} scope."
            : reason != null ? $"Reverb said: {reason}" : $"Reverb returned an error (HTTP {status})");
    }
}

/// <summary>Reverb turned a request down; the message is fit to show the admin.</summary>
public class ReverbOrdersException(string message) : Exception(message);
