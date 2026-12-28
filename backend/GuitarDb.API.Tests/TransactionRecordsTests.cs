using GuitarDb.API.Controllers;
using GuitarDb.API.Models;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;

namespace GuitarDb.API.Tests;

public class TransactionRecordsTests
{
    [Fact]
    public void Records_are_copied_without_touching_the_money_figures()
    {
        var txn = new Transaction { PurchasePrice = 1000m, Revenue = 1300m, ShippingCost = 25m, Profit = 275m };

        new CreateTransactionRequest
        {
            PurchaseDate = new DateTime(2027, 1, 2),
            PurchaseSource = " Reverb ",
            PurchaseReference = "123",
            CostNotes = "$976.24 + $23.76 label",
            SalePrice = 1350m,
            SaleFees = 50m,
            SalesTaxCollected = 0m,
            BuyerState = "oh",
        }.ApplyRecordsTo(txn);

        Assert.Equal(new DateTime(2027, 1, 2, 0, 0, 0, DateTimeKind.Utc), txn.PurchaseDate);
        Assert.Equal(DateTimeKind.Utc, txn.PurchaseDate!.Value.Kind);
        Assert.Equal("Reverb", txn.PurchaseSource);
        Assert.Equal("OH", txn.BuyerState);
        Assert.Equal(0m, txn.SalesTaxCollected);
        Assert.Equal((1000m, 1300m, 25m, 275m), (txn.PurchasePrice, txn.Revenue, txn.ShippingCost, txn.Profit));
    }

    [Fact]
    public void An_entry_from_before_these_fields_still_loads_and_saves_unchanged()
    {
        var old = new BsonDocument { { "date", new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc) }, { "guitar_name", "SG" }, { "transaction_type", "sold" }, { "profit", "99.5" } };

        var txn = BsonSerializer.Deserialize<Transaction>(old);
        new CreateTransactionRequest { PurchaseSource = "", BuyerState = " " }.ApplyRecordsTo(txn);
        var saved = txn.ToBsonDocument();

        Assert.Equal(99.5m, txn.Profit);
        foreach (var field in new[] { "purchase_date", "purchase_source", "purchase_reference", "cost_notes", "sale_price", "sale_fees", "sales_tax_collected", "buyer_state" })
            Assert.False(saved.Contains(field), field);
    }
}
