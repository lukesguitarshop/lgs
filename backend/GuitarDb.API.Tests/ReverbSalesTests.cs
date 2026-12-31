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

    private static ReverbMoney Usd(decimal amount) => new() { AmountCents = (long)(amount * 100), Currency = "USD" };

    // $1,000 plus $60 tax that Reverb sends in; $87.50 in fees; $912.50 before any label.
    private static ReverbOrder FullOrder(string status = "paid", decimal label = 0m)
    {
        var order = Order(status);
        order.AmountProductSubtotal = Usd(1000m);
        order.Shipping = Usd(0m);
        order.Tax = Usd(60m);
        order.TaxResponsibleParty = "reverb";
        order.Total = Usd(1060m);
        order.SellingFee = Usd(50m);
        order.CheckoutFee = Usd(37.50m);
        order.LabelFee = Usd(label);
        order.Payout = Usd(912.50m - label);
        order.ShippingAddress = new ReverbOrderAddress { CountryCode = "US", Region = "MD" };
        return order;
    }

    private static Transaction AfterThePaidFill() => new()
    {
        TransactionType = "sold", SoldVia = "Reverb", ReverbOrderNumber = "77", NeedsReview = true,
        PurchasePrice = 600m, Revenue = 912.50m, Profit = 312.50m, SalePrice = 1000m, SaleFees = 87.50m, BuyerState = "MD"
    };

    [Fact]
    public async Task TheDocumentedOrder_AddsUp()
    {
        var page = Page.Replace("\"buyer_name\"", """
            "amount_product_subtotal":{"amount_cents":9500,"currency":"USD"},"shipping":{"amount_cents":800,"currency":"USD"},
            "amount_tax":{"amount_cents":0,"currency":"USD"},"selling_fee":{"amount_cents":361,"currency":"USD"},
            "shipping_label_fee":{"amount_cents":1188,"currency":"USD"},"direct_checkout_fee":{"amount_cents":303,"currency":"USD"},
            "buyer_name"
            """);
        var order = (await ClientWith(new RecordingHandler(HttpStatusCode.OK, page)).GetOrdersAsync(false, 1, 25)).Orders!.Single();

        Assert.Equal(new ReverbSaleMoney(84.48m, 96.36m, 11.88m, 103m, 6.64m, null), ReverbSaleMoney.Of(order));
        Assert.Equal("IL", ReverbSaleRules.StateOf(order.ShippingAddress));
    }

    [Fact]
    public void ANewSale_GetsItsTaxRecordsToo()
    {
        var fill = ReverbSaleRules.Plan(ForSale(), FullOrder())!;

        Assert.Equal((912.50m, 312.50m), (fill.Revenue, fill.Profit));
        Assert.Equal((1000m, 87.50m, "MD"), (fill.SalePrice, fill.SaleFees, fill.BuyerState));
        Assert.Null(fill.ShippingCost); // no label yet, or one from somewhere else
        Assert.Null(fill.SalesTaxCollected); // Reverb sent it in
    }

    [Fact]
    public void ALabelBoughtLater_BecomesTheShippingCost()
    {
        var txn = AfterThePaidFill();
        var fill = ReverbSaleRules.Plan(txn, FullOrder("shipped", 62.10m))!;

        Assert.Equal(62.10m, fill.ShippingCost);
        Assert.Equal(250.40m, fill.Profit);
        Assert.Null(fill.Revenue);

        (txn.ShippingCost, txn.Profit) = (fill.ShippingCost, fill.Profit);
        Assert.Null(ReverbSaleRules.Plan(txn, FullOrder("shipped", 62.10m)));
    }

    [Fact]
    public void ALabelBoughtBeforeTheFirstFill_IsNotCountedTwice()
    {
        var fill = ReverbSaleRules.Plan(ForSale(), FullOrder("shipped", 62.10m))!;

        Assert.Equal((912.50m, 62.10m, 250.40m, 87.50m), (fill.Revenue, fill.ShippingCost, fill.Profit, fill.SaleFees));
    }

    [Fact]
    public void ALabelNotYetTakenFromThePayout_IsNotAddedBack()
    {
        var order = FullOrder("shipped", 62.10m);
        order.Payout = Usd(912.50m);

        var fill = ReverbSaleRules.Plan(ForSale(), order)!;

        Assert.Equal((912.50m, 62.10m, 250.40m), (fill.Revenue, fill.ShippingCost, fill.Profit));
    }

    [Fact]
    public void AnEarlierFillWithTheLabelInsideRevenue_IsSplitWithoutChangingProfit()
    {
        var txn = AfterThePaidFill();
        (txn.Revenue, txn.Profit) = (850.40m, 250.40m);

        var fill = ReverbSaleRules.Plan(txn, FullOrder("shipped", 62.10m))!;
        Assert.Equal((912.50m, 62.10m, 250.40m), (fill.Revenue, fill.ShippingCost, fill.Profit));

        // Once the admin has saved the row, its figures stand.
        txn.NeedsReview = false;
        Assert.Null(ReverbSaleRules.Plan(txn, FullOrder("shipped", 62.10m)));
    }

    [Theory]
    [InlineData(900, 300, null)]
    [InlineData(912.50, 200, null)]
    [InlineData(912.50, 262.50, 50.0)]
    public void ALabel_LeavesTheAdminsMoneyAlone(double revenue, double profit, double? shipping)
    {
        var txn = AfterThePaidFill();
        txn.NeedsReview = false;
        (txn.Revenue, txn.Profit, txn.ShippingCost) = ((decimal)revenue, (decimal)profit, (decimal?)shipping);

        Assert.Null(ReverbSaleRules.Plan(txn, FullOrder("shipped", 62.10m)));
    }

    [Fact]
    public void TaxTheShopOwes_IsRecordedAndLeftOutOfRevenue()
    {
        var order = FullOrder();
        order.TaxResponsibleParty = "seller";
        order.Payout = Usd(972.50m);

        var fill = ReverbSaleRules.Plan(ForSale(), order)!;

        Assert.Equal((912.50m, 60m, 87.50m), (fill.Revenue, fill.SalesTaxCollected, fill.SaleFees));
    }

    [Fact]
    public void AForeignAddress_HasNoState() =>
        Assert.Null(ReverbSaleRules.StateOf(new ReverbOrderAddress { CountryCode = "CA", Region = "QC" }));

    [Fact]
    public void TheSaleRecord_WaitsForShippingAndComesOnce()
    {
        var txn = AfterThePaidFill();
        Assert.False(ReverbSaleRules.WantsRecord(txn, FullOrder()));
        Assert.True(ReverbSaleRules.WantsRecord(txn, FullOrder("shipped")));
        Assert.False(ReverbSaleRules.WantsRecord(txn, FullOrder("refunded")));

        txn.SaleRecordAt = DateTime.UtcNow;
        Assert.False(ReverbSaleRules.WantsRecord(txn, FullOrder("shipped")));
    }

    [Fact]
    public void TheSaleRecord_IsAPdfOfTheOrder()
    {
        var order = FullOrder("shipped", 62.10m);
        order.Title = "Ibanez AZ2203N-BK Prestige 2023 (Black) \u2013 W/ Premium Road Runner Case and a title long enough to wrap \u2605";
        order.BuyerName = "Some Buyer";

        var lines = ReverbSaleRecord.Lines(order, new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc));
        var pdf = ReverbSaleRecord.Create(order, DateTime.UtcNow);

        Assert.Contains(lines, l => l.Contains("Shipping label") && l.Contains("62.10"));
        Assert.Contains(lines, l => l.Contains("not a document issued by Reverb"));
        Assert.All(lines, l => Assert.True(l.Length <= 80, l));
        Assert.Equal("application/pdf", ReceiptRules.TypeOf(pdf)?.ContentType);
        if (Environment.GetEnvironmentVariable("SALE_RECORD_OUT") is { } path) File.WriteAllBytes(path, pdf);
    }
}
