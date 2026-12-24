using System.Net;
using GuitarDb.API.Models;
using GuitarDb.API.Models.Reverb;
using GuitarDb.API.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace GuitarDb.API.Tests;

public class ReverbSalesTests
{
    private sealed class RecordingHandler(HttpStatusCode status, string responseBody) : HttpMessageHandler
    {
        public string? Url { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Url = request.RequestUri!.ToString();
            Body = request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent(responseBody) };
        }
    }

    private static ReverbOrdersClient ClientWith(RecordingHandler handler) =>
        new(new HttpClient(handler), new ConfigurationBuilder().Build(), NullLogger<ReverbOrdersClient>.Instance);

    private static ReverbOrder Order(string status = "paid", string number = "77") => new()
    {
        OrderNumber = number,
        Status = status,
        CreatedAt = new DateTimeOffset(2026, 12, 20, 22, 30, 0, TimeSpan.FromHours(-5)),
        Payout = new ReverbMoney { AmountCents = 91250, Currency = "USD" },
    };

    private static Transaction ForSale() => new() { TransactionType = "for_sale", PurchasePrice = 600m };

    // Trimmed from the example in Reverb's docs.
    private const string Page = """
        {"total":1,"current_page":1,"total_pages":1,"orders":[{
          "total":{"amount":"103.00","amount_cents":10300,"currency":"USD"},
          "buyer_name":"Some Buyer","created_at":"2017-11-08T18:38:29-05:00","order_number":"2",
          "paid_at":"2017-11-08T18:38:31-05:00","quantity":1,
          "shipping_address":{"region":"IL","locality":"Chicago","country_code":"US","name":"Some Buyer",
            "street_address":"140 Main Street","extended_address":null,"postal_code":"62025","phone":"1234567890"},
          "shipping_provider":"USPS","shipping_code":"1234567890","local_pickup":false,"status":"shipped",
          "title":"EarthQuaker Devices Organizer",
          "direct_checkout_payout":{"amount":"84.48","amount_cents":8448,"currency":"USD"},
          "_links":{"listing":{"href":"https://reverb.com/api/listings/3"},
            "web_listing":{"href":"https://reverb.com/item/3-earthquaker-devices-organizer"},
            "web":{"href":"https://reverb.com/my/selling/orders/2"}}}],"_links":{}}
        """;

    [Fact]
    public async Task Orders_ReadTheDocumentedShape()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, Page);

        var order = (await ClientWith(handler).GetOrdersAsync(true, 1, 25)).Orders!.Single();

        Assert.Equal("https://api.reverb.com/api/my/orders/selling/awaiting_shipment?page=1&per_page=25", handler.Url);
        Assert.Equal("2", order.OrderNumber);
        Assert.Equal(84.48m, order.Payout!.Value);
        Assert.Equal("140 Main Street", order.ShippingAddress!.StreetAddress);
        Assert.Equal(new[] { "3" }, ReverbSaleRules.ItemIds(order));
    }

    [Fact]
    public async Task ARefusedKey_NamesTheMissingScope()
    {
        var handler = new RecordingHandler(HttpStatusCode.Forbidden, """{"message":"Not allowed"}""");

        var ex = await Assert.ThrowsAsync<ReverbOrdersException>(() => ClientWith(handler).GetOrdersAsync(false, 1, 25));

        Assert.Contains("read_orders", ex.Message);
    }

    [Fact]
    public async Task Tracking_PostsToTheOrdersShipEndpoint()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, "{}");

        await ClientWith(handler).ShipAsync("77", "UPS", "1Z999");

        Assert.Equal("https://api.reverb.com/api/my/orders/selling/77/ship", handler.Url);
        Assert.Equal("""{"provider":"UPS","tracking_number":"1Z999","send_notification":true}""", handler.Body);
    }

    [Fact]
    public void AGuitarForSale_IsMarkedSoldWithItsPayout()
    {
        var fill = ReverbSaleRules.Plan(ForSale(), Order())!;

        Assert.Equal(new DateTime(2026, 12, 20), fill.SaleDate); // the shop's day, not the UTC one
        Assert.Equal(912.50m, fill.Revenue);
        Assert.Equal(312.50m, fill.Profit);
    }

    [Theory]
    [InlineData("unpaid")]
    [InlineData("payment_pending")]
    [InlineData("pending_review")]
    [InlineData("blocked")]
    [InlineData("refunded")]
    [InlineData("cancelled")]
    public void AnOrderThatIsNotAStandingSale_ChangesNothing(string status) =>
        Assert.Null(ReverbSaleRules.Plan(ForSale(), Order(status)));

    [Fact]
    public void TheAdminsFigures_AreKept()
    {
        var txn = new Transaction { TransactionType = "sold", SoldVia = "Reverb", Revenue = 900m, Profit = 250m };

        var fill = ReverbSaleRules.Plan(txn, Order())!;

        Assert.Null(fill.SaleDate);
        Assert.Null(fill.Revenue);
        Assert.Null(fill.Profit);
    }

    [Theory]
    [InlineData("sold", "lukesguitarshop.com")]
    [InlineData("sold", "Cash")]
    [InlineData("traded", null)]
    public void AGuitarThatLeftAnotherWay_IsLeftAlone(string type, string? via) =>
        Assert.Null(ReverbSaleRules.Plan(new Transaction { TransactionType = type, SoldVia = via }, Order()));

    [Fact]
    public void ASalePutBackByTheAdmin_IsNotMarkedSoldAgain()
    {
        var txn = ForSale();
        txn.ReverbOrderNumber = "77";

        Assert.Null(ReverbSaleRules.Plan(txn, Order()));
        Assert.NotNull(ReverbSaleRules.Plan(txn, Order(number: "78")));
    }

    [Fact]
    public void TrackingAddedLater_IsFilledOnce()
    {
        var txn = new Transaction { TransactionType = "sold", SoldVia = "Reverb", ReverbOrderNumber = "77", Revenue = 1m };
        var order = Order("shipped");
        order.ShippingProvider = "UPS";
        order.ShippingCode = "1Z999";

        Assert.Equal("1Z999", ReverbSaleRules.Plan(txn, order)!.TrackingNumber);
        txn.TrackingNumber = "1Z999";
        Assert.Null(ReverbSaleRules.Plan(txn, order));
    }

    [Fact]
    public void SalesFromBeforeTheFillStarted_AreNotTouched()
    {
        var order = Order();
        order.CreatedAt = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);

        Assert.Null(ReverbSaleRules.Plan(ForSale(), order));
    }
}
