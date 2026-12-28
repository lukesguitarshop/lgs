using GuitarDb.API.Controllers;
using GuitarDb.API.Models;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;

namespace GuitarDb.API.Tests;

public class ExtraExpenseTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("   ", null)]
    [InlineData("  LLC filing fee ", "LLC filing fee")]
    public void Description_IsTrimmed_AndBlankMeansNone(string? typed, string? kept) =>
        Assert.Equal(kept, new CreateExtraExpenseRequest { Description = typed }.CleanDescription);

    [Fact]
    public void ExpensesSavedBeforeDescriptions_StillLoad_AndAreNotGivenAnEmptyOne()
    {
        var old = new BsonDocument { { "date", DateTime.UtcNow }, { "category", "Boxes" }, { "cost", "12.50" }, { "created_at", DateTime.UtcNow } };

        var expense = BsonSerializer.Deserialize<ExtraExpense>(old);

        Assert.Null(expense.Description);
        Assert.Equal(12.50m, expense.Cost);
        Assert.False(expense.ToBsonDocument().Contains("description"));
    }
}
