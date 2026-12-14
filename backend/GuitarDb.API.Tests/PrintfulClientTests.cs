using System.Net;
using System.Text;
using System.Text.Json;
using GuitarDb.API.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace GuitarDb.API.Tests;

/// <summary>
/// Runs the Printful client against canned answers in the shape Printful's API
/// documents, so a mistake in a field name or a request body shows up here rather than
/// on a customer's order.
/// </summary>
public class PrintfulClientTests
{
    private class FakePrintful : HttpMessageHandler
    {
        public List<(HttpMethod Method, string PathAndQuery, string? Body, string? Auth, string? StoreId)> Requests { get; } = new();
        public Func<HttpRequestMessage, (HttpStatusCode Status, string Body)> Respond { get; set; } =
            _ => (HttpStatusCode.OK, "{\"code\":200,\"result\":null}");

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content == null ? null : await request.Content.ReadAsStringAsync(ct);
            Requests.Add((
                request.Method,
                request.RequestUri!.PathAndQuery,
                body,
                request.Headers.Authorization?.ToString(),
                request.Headers.TryGetValues("X-PF-Store-Id", out var store) ? store.First() : null));

            var (status, text) = Respond(request);
            return new HttpResponseMessage(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
        }
    }

    private static (PrintfulClient Client, FakePrintful Fake) Create(string? token = "test-token", string? storeId = null)
    {
        var fake = new FakePrintful();
        var settings = new Dictionary<string, string?>
        {
            ["Printful:ApiToken"] = token,
            ["Printful:StoreId"] = storeId
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return (new PrintfulClient(new HttpClient(fake), configuration, NullLogger<PrintfulClient>.Instance), fake);
    }

    private static readonly PrintfulRecipient Recipient = new()
    {
        Name = "Pat Example",
        Address1 = "123 Main Street",
        City = "Westerville",
        StateCode = "OH",
        CountryCode = "US",
        Zip = "43082",
        Email = "pat@example.com"
    };

    [Fact]
    public void Without_a_token_the_client_reports_itself_unconfigured()
    {
        Assert.False(Create(token: "").Client.IsConfigured);
        Assert.True(Create().Client.IsConfigured);
    }

    [Fact]
    public async Task Without_a_token_nothing_is_sent()
    {
        var (client, fake) = Create(token: null);

        await Assert.ThrowsAsync<PrintfulException>(() => client.ListProductsAsync());
        Assert.Empty(fake.Requests);
    }

    [Fact]
    public async Task Requests_carry_the_token_and_the_store_id()
    {
        var (client, fake) = Create(storeId: "998877");
        fake.Respond = _ => (HttpStatusCode.OK, "{\"code\":200,\"result\":[]}");

        await client.ListProductsAsync();

        var request = Assert.Single(fake.Requests);
        Assert.Equal("Bearer test-token", request.Auth);
        Assert.Equal("998877", request.StoreId);
        Assert.Equal("/store/products?limit=100&offset=0", request.PathAndQuery);
    }

    [Fact]
    public async Task Product_list_follows_pages_until_a_short_one()
    {
        var (client, fake) = Create();
        fake.Respond = request =>
        {
            var firstPage = request.RequestUri!.Query.Contains("offset=0");
            var items = Enumerable.Range(firstPage ? 0 : 100, firstPage ? 100 : 3)
                .Select(i => $"{{\"id\":{i},\"name\":\"P{i}\",\"is_ignored\":false}}");
            return (HttpStatusCode.OK, $"{{\"code\":200,\"result\":[{string.Join(",", items)}]}}");
        };

        var products = await client.ListProductsAsync();

        Assert.Equal(103, products.Count);
        Assert.Equal(2, fake.Requests.Count);
    }

    [Fact]
    public async Task A_product_reads_with_its_variants_prices_and_mockups()
    {
        var (client, fake) = Create();
        fake.Respond = _ => (HttpStatusCode.OK, """
            {"code":200,"result":{
              "sync_product":{"id":301,"external_id":"abc","name":"Logo Tee","variants":2,"synced":2,
                              "thumbnail_url":"https://files.cdn.printful.com/thumb.png","is_ignored":false},
              "sync_variants":[
                {"id":4011,"external_id":"v1","sync_product_id":301,"name":"Logo Tee - Black / M","synced":true,
                 "variant_id":4017,"retail_price":"29.00","currency":"USD","is_ignored":false,"sku":"TEE-BLK-M",
                 "size":"M","color":"Black",
                 "product":{"variant_id":4017,"product_id":71,"image":"https://files.cdn.printful.com/blank.jpg","name":"Bella + Canvas 3001 (Black / M)"},
                 "files":[{"type":"default","preview_url":"https://files.cdn.printful.com/art.png"},
                          {"type":"preview","preview_url":"https://files.cdn.printful.com/mockup.png"}]},
                {"id":4012,"name":"Logo Tee - Black / L","synced":false,"variant_id":4018,"retail_price":null,
                 "currency":"USD","is_ignored":false,"product":{"image":"https://files.cdn.printful.com/blank.jpg"},"files":[]}
              ]}}
            """);

        var detail = await client.GetProductAsync(301);

        Assert.Equal("/store/products/301", Assert.Single(fake.Requests).PathAndQuery);
        Assert.Equal("Logo Tee", detail!.Product!.Name);
        Assert.Equal(2, detail.Variants.Count);

        var medium = detail.Variants[0];
        Assert.Equal(4011, medium.Id);
        Assert.Equal(4017, medium.VariantId);
        Assert.Equal(29.00m, medium.ParsedRetailPrice());
        Assert.Equal("M", medium.Size);
        Assert.Equal("Black", medium.Color);
        Assert.True(medium.Synced);
        // The mock-up of the printed shirt, not the raw artwork file.
        Assert.Equal("https://files.cdn.printful.com/mockup.png", medium.BestImage());

        var large = detail.Variants[1];
        Assert.False(large.Synced);
        Assert.Equal(0m, large.ParsedRetailPrice());
        Assert.Equal("https://files.cdn.printful.com/blank.jpg", large.BestImage());
    }

    [Fact]
    public async Task Shipping_rates_are_asked_for_by_catalogue_variant_and_read_back()
    {
        var (client, fake) = Create();
        fake.Respond = _ => (HttpStatusCode.OK, """
            {"code":200,"result":[
              {"id":"STANDARD","name":"Flat Rate (Estimated delivery: Jan 2-5)","rate":"4.69","currency":"USD","minDeliveryDays":4,"maxDeliveryDays":7},
              {"id":"PRINTFUL_FAST","name":"Express","rate":13.6,"currency":"USD","minDeliveryDays":1,"maxDeliveryDays":3}
            ]}
            """);

        var rates = await client.GetShippingRatesAsync(Recipient, new[] { (4017L, 2), (4018L, 1) }, "USD");

        var request = Assert.Single(fake.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/shipping/rates", request.PathAndQuery);

        using var sent = JsonDocument.Parse(request.Body!);
        Assert.Equal("US", sent.RootElement.GetProperty("recipient").GetProperty("country_code").GetString());
        Assert.Equal("OH", sent.RootElement.GetProperty("recipient").GetProperty("state_code").GetString());
        Assert.Equal("43082", sent.RootElement.GetProperty("recipient").GetProperty("zip").GetString());
        Assert.Equal(4017, sent.RootElement.GetProperty("items")[0].GetProperty("variant_id").GetInt64());
        Assert.Equal(2, sent.RootElement.GetProperty("items")[0].GetProperty("quantity").GetInt32());
        Assert.Equal("USD", sent.RootElement.GetProperty("currency").GetString());

        Assert.Equal("STANDARD", rates[0].Id);
        Assert.Equal(4.69m, rates[0].ParsedRate());
        Assert.Equal(4, rates[0].MinDeliveryDays);
        // A rate sent as a bare number rather than text still reads.
        Assert.Equal(13.6m, rates[1].ParsedRate());
    }

    [Fact]
    public async Task An_order_is_created_as_a_draft_under_the_sites_own_order_id()
    {
        var (client, fake) = Create();
        fake.Respond = _ => (HttpStatusCode.OK, """
            {"code":200,"result":{"id":13579,"external_id":"64b000000000000000000001","status":"draft",
              "shipping":"STANDARD","costs":{"currency":"USD","subtotal":"25.90","shipping":"4.69","tax":"0.00","total":"30.59"},
              "shipments":[]}}
            """);

        var order = await client.CreateDraftOrderAsync(
            "64b000000000000000000001", "STANDARD", Recipient,
            new[] { new PrintfulOrderLine(4011, 2, 29m) });

        var request = Assert.Single(fake.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        // No confirm flag: a draft is free, and confirming is a separate, deliberate step.
        Assert.Equal("/orders", request.PathAndQuery);

        using var sent = JsonDocument.Parse(request.Body!);
        var root = sent.RootElement;
        Assert.Equal("64b000000000000000000001", root.GetProperty("external_id").GetString());
        Assert.Equal("STANDARD", root.GetProperty("shipping").GetString());
        Assert.Equal("Pat Example", root.GetProperty("recipient").GetProperty("name").GetString());
        Assert.Equal("123 Main Street", root.GetProperty("recipient").GetProperty("address1").GetString());
        Assert.Equal("OH", root.GetProperty("recipient").GetProperty("state_code").GetString());
        Assert.Equal("pat@example.com", root.GetProperty("recipient").GetProperty("email").GetString());
        // An empty second address line is left out rather than sent as null.
        Assert.False(root.GetProperty("recipient").TryGetProperty("address2", out _));
        Assert.Equal(4011, root.GetProperty("items")[0].GetProperty("sync_variant_id").GetInt64());
        Assert.Equal(2, root.GetProperty("items")[0].GetProperty("quantity").GetInt32());
        Assert.Equal("29.00", root.GetProperty("items")[0].GetProperty("retail_price").GetString());

        Assert.Equal(13579, order!.Id);
        Assert.Equal("draft", order.Status);
        Assert.Equal(30.59m, order.Costs!.ParsedTotal());
    }

    [Fact]
    public async Task Confirming_posts_to_the_orders_confirm_address()
    {
        var (client, fake) = Create();
        fake.Respond = _ => (HttpStatusCode.OK, "{\"code\":200,\"result\":{\"id\":13579,\"status\":\"pending\"}}");

        var order = await client.ConfirmOrderAsync(13579);

        var request = Assert.Single(fake.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/orders/13579/confirm", request.PathAndQuery);
        Assert.Equal("pending", order!.Status);
    }

    [Fact]
    public async Task An_order_is_looked_up_by_the_sites_id_and_its_shipments_read()
    {
        var (client, fake) = Create();
        fake.Respond = _ => (HttpStatusCode.OK, """
            {"code":200,"result":{"id":13579,"external_id":"64b000000000000000000001","status":"fulfilled",
              "costs":{"total":"30.59"},
              "shipments":[{"id":77,"carrier":"USPS","service":"USPS First Class Mail","tracking_number":"9400111899560000000000",
                            "tracking_url":"https://tools.usps.com/go/TrackConfirmAction?tLabels=9400111899560000000000",
                            "created":1700000000,"ship_date":"2026-12-16","reshipment":false,"items":[]}]}}
            """);

        var order = await client.GetOrderByExternalIdAsync("64b000000000000000000001");

        Assert.Equal("/orders/@64b000000000000000000001", Assert.Single(fake.Requests).PathAndQuery);
        Assert.Equal("fulfilled", order!.Status);
        var shipment = Assert.Single(order.Shipments);
        Assert.Equal("USPS", shipment.Carrier);
        Assert.Equal("9400111899560000000000", shipment.TrackingNumber);
        Assert.StartsWith("https://tools.usps.com/", shipment.TrackingUrl);
    }

    [Fact]
    public async Task An_order_Printful_has_never_seen_is_null_not_an_error()
    {
        var (client, fake) = Create();
        fake.Respond = _ => (HttpStatusCode.NotFound, "{\"code\":404,\"result\":\"Not Found\",\"error\":{\"reason\":\"NotFound\",\"message\":\"Not Found\"}}");

        Assert.Null(await client.GetOrderByExternalIdAsync("64b000000000000000000001"));
    }

    [Fact]
    public async Task A_refusal_surfaces_Printfuls_own_explanation()
    {
        var (client, fake) = Create();
        fake.Respond = _ => (HttpStatusCode.BadRequest,
            "{\"code\":400,\"result\":\"Invalid address\",\"error\":{\"reason\":\"BadRequest\",\"message\":\"The state code is invalid for the given country.\"}}");

        var ex = await Assert.ThrowsAsync<PrintfulException>(() =>
            client.CreateDraftOrderAsync("64b000000000000000000001", "STANDARD", Recipient, new[] { new PrintfulOrderLine(4011, 1, 29m) }));

        Assert.Equal(400, ex.StatusCode);
        Assert.Equal("The state code is invalid for the given country.", ex.Message);
    }

    [Fact]
    public async Task A_gateway_page_instead_of_JSON_still_becomes_a_clean_error()
    {
        var (client, fake) = Create();
        fake.Respond = _ => (HttpStatusCode.BadGateway, "<html>502 Bad Gateway</html>");

        var ex = await Assert.ThrowsAsync<PrintfulException>(() => client.ListProductsAsync());

        Assert.Equal(502, ex.StatusCode);
        Assert.Equal("HTTP 502", ex.Message);
    }

    [Fact]
    public async Task The_webhook_is_registered_for_the_events_the_site_acts_on()
    {
        var (client, fake) = Create();
        fake.Respond = _ => (HttpStatusCode.OK, "{\"code\":200,\"result\":{\"url\":\"https://example.test/hook\",\"types\":[\"package_shipped\"]}}");

        await client.SetWebhookAsync("https://example.test/api/merch/printful/webhook?key=abc");

        var request = Assert.Single(fake.Requests);
        Assert.Equal("/webhooks", request.PathAndQuery);
        using var sent = JsonDocument.Parse(request.Body!);
        Assert.Equal("https://example.test/api/merch/printful/webhook?key=abc", sent.RootElement.GetProperty("url").GetString());
        var types = sent.RootElement.GetProperty("types").EnumerateArray().Select(t => t.GetString()).ToList();
        Assert.Contains("package_shipped", types);
        Assert.Contains("order_failed", types);
        Assert.Contains("order_canceled", types);
    }
}
