using GuitarDb.API.Models;
using MongoDB.Driver;

namespace GuitarDb.API.Services;

/// <summary>The shop's eBay orders, kept from the Orders reports the owner drops in.</summary>
public class EbayOrderService
{
    private readonly IMongoCollection<EbayOrder> _orders;
    private readonly OwnerDeskStore _desk;
    private readonly MongoDbService _mongoDbService;

    public EbayOrderService(IConfiguration configuration, OwnerDeskStore desk, MongoDbService mongoDbService)
    {
        _orders = new MongoClient(configuration["MongoDb:ConnectionString"])
            .GetDatabase(configuration["MongoDb:DatabaseName"])
            .GetCollection<EbayOrder>("ebay_orders");
        _desk = desk;
        _mongoDbService = mongoDbService;
    }

    public async Task<List<EbayOrderView>> GetOrdersAsync() => EbayOrderRules.Combine(
        await _orders.Find(_ => true).ToListAsync(),
        await _desk.GetSalesAsync(EbayOrderRules.Source),
        await _mongoDbService.GetTransactionsAsync());

    /// <summary>Saves the orders. One already saved is replaced, so a newer report brings it up to date.</summary>
    public async Task<(int Added, int Updated, int Skipped)> ImportAsync(IReadOnlyCollection<EbayOrderRow> rows)
    {
        var now = DateTime.UtcNow;
        var orders = rows.Select(r => EbayOrderRules.Read(r, now)).OfType<EbayOrder>()
            .GroupBy(o => o.OrderNumber).Select(g => g.Last()).ToList();
        if (orders.Count == 0) return (0, 0, rows.Count);

        var result = await _orders.BulkWriteAsync(orders.Select(o =>
            new ReplaceOneModel<EbayOrder>(Builders<EbayOrder>.Filter.Eq(x => x.OrderNumber, o.OrderNumber), o) { IsUpsert = true }));
        var added = result.Upserts.Count;
        return (added, orders.Count - added, rows.Count - orders.Count);
    }
}
