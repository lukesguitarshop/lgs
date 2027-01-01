using GuitarDb.API.Models;
using MongoDB.Bson;
using MongoDB.Driver;

namespace GuitarDb.API.Services;

/// <summary>The owner's alerts, push devices, task board and daily briefs.</summary>
public class OwnerDeskStore
{
    /// <summary>Finished tasks stay on the board this long.</summary>
    private static readonly TimeSpan ShowDoneFor = TimeSpan.FromDays(14);

    private readonly IMongoCollection<OwnerAlert> _alerts;
    private readonly IMongoCollection<PushDevice> _devices;
    private readonly IMongoCollection<OwnerTask> _tasks;
    private readonly IMongoCollection<DailyBrief> _briefs;
    private readonly IMongoCollection<ShopPurchase> _purchases;
    private readonly IMongoCollection<ShopSale> _sales;
    private readonly IMongoCollection<BsonDocument> _state;
    private readonly Lazy<Task> _indexes;

    public OwnerDeskStore(IConfiguration configuration)
    {
        var database = new MongoClient(configuration["MongoDb:ConnectionString"])
            .GetDatabase(configuration["MongoDb:DatabaseName"]);
        _alerts = database.GetCollection<OwnerAlert>("owner_alerts");
        _devices = database.GetCollection<PushDevice>("owner_push_devices");
        _tasks = database.GetCollection<OwnerTask>("owner_tasks");
        _briefs = database.GetCollection<DailyBrief>("daily_briefs");
        _purchases = database.GetCollection<ShopPurchase>("shop_purchases");
        _sales = database.GetCollection<ShopSale>("shop_sales");
        _state = database.GetCollection<BsonDocument>("owner_desk_state");
        _indexes = new Lazy<Task>(CreateIndexesAsync);
    }

    private async Task CreateIndexesAsync()
    {
        await _alerts.Indexes.CreateManyAsync(new[]
        {
            new CreateIndexModel<OwnerAlert>(Builders<OwnerAlert>.IndexKeys.Ascending(a => a.Key),
                new CreateIndexOptions { Name = "key_idx", Unique = true }),
            new CreateIndexModel<OwnerAlert>(Builders<OwnerAlert>.IndexKeys.Descending(a => a.CreatedAt),
                new CreateIndexOptions { Name = "created_ttl_idx", ExpireAfter = TimeSpan.FromDays(180) }),
        });
        await _devices.Indexes.CreateOneAsync(new CreateIndexModel<PushDevice>(
            Builders<PushDevice>.IndexKeys.Ascending(d => d.Endpoint),
            new CreateIndexOptions { Name = "endpoint_idx", Unique = true }));
        await _tasks.Indexes.CreateOneAsync(new CreateIndexModel<OwnerTask>(
            Builders<OwnerTask>.IndexKeys.Ascending(t => t.Key),
            new CreateIndexOptions { Name = "key_idx", Unique = true, Sparse = true }));
    }

    // ---- Alerts ----

    /// <summary>False when this event was already recorded.</summary>
    public async Task<bool> AddAlertAsync(OwnerAlert alert)
    {
        await _indexes.Value;
        try
        {
            await _alerts.InsertOneAsync(alert);
            return true;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    public Task<List<OwnerAlert>> GetAlertsAsync(int limit) =>
        _alerts.Find(_ => true).SortByDescending(a => a.CreatedAt).Limit(limit).ToListAsync();

    public Task<List<OwnerAlert>> GetAlertsSinceAsync(DateTime since) =>
        _alerts.Find(a => a.CreatedAt >= since).SortByDescending(a => a.CreatedAt).Limit(200).ToListAsync();

    public Task<long> CountUnreadAlertsAsync() => _alerts.CountDocumentsAsync(a => a.ReadAt == null);

    public Task MarkAlertReadAsync(string id) =>
        _alerts.UpdateOneAsync(a => a.Id == id && a.ReadAt == null,
            Builders<OwnerAlert>.Update.Set(a => a.ReadAt, DateTime.UtcNow));

    public Task MarkAllAlertsReadAsync() =>
        _alerts.UpdateManyAsync(a => a.ReadAt == null,
            Builders<OwnerAlert>.Update.Set(a => a.ReadAt, DateTime.UtcNow));

    // ---- Push devices ----

    public Task<List<PushDevice>> GetDevicesAsync() => _devices.Find(_ => true).ToListAsync();

    public async Task SaveDeviceAsync(PushDevice device)
    {
        await _indexes.Value;
        await _devices.UpdateOneAsync(d => d.Endpoint == device.Endpoint,
            Builders<PushDevice>.Update
                .Set(d => d.P256dh, device.P256dh)
                .Set(d => d.Auth, device.Auth)
                .SetOnInsert(d => d.CreatedAt, DateTime.UtcNow),
            new UpdateOptions { IsUpsert = true });
    }

    public Task RemoveDeviceAsync(string endpoint) => _devices.DeleteOneAsync(d => d.Endpoint == endpoint);

    // ---- Tasks ----

    /// <summary>Everything the board shows: open tasks, and those finished lately.</summary>
    public Task<List<OwnerTask>> GetBoardAsync()
    {
        var since = DateTime.UtcNow - ShowDoneFor;
        return _tasks.Find(t => !t.Dismissed && (t.Status != OwnerTaskStatus.Done || t.CompletedAt >= since))
            .SortByDescending(t => t.CreatedAt).ToListAsync();
    }

    /// <summary>Every automatic task from one source, dismissed ones included.</summary>
    public Task<List<OwnerTask>> GetAutomaticTasksAsync(string source) =>
        _tasks.Find(t => t.Source == source && t.Key != null).ToListAsync();

    public async Task<OwnerTask?> GetTaskAsync(string id) =>
        await _tasks.Find(t => t.Id == id).FirstOrDefaultAsync();

    /// <summary>False when an automatic task with the same key already exists.</summary>
    public async Task<bool> AddTaskAsync(OwnerTask task)
    {
        await _indexes.Value;
        try
        {
            await _tasks.InsertOneAsync(task);
            return true;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    /// <summary>
    /// When this shop began adding "remove from the other platforms" tasks: the first time
    /// anything asked. Sales from before then get none.
    /// </summary>
    public async Task<DateTime> GetRemovalStartAsync()
    {
        var state = await _state.FindOneAndUpdateAsync(
            Builders<BsonDocument>.Filter.Eq("_id", "removal_tasks"),
            Builders<BsonDocument>.Update.SetOnInsert("since", DateTime.UtcNow),
            new FindOneAndUpdateOptions<BsonDocument> { IsUpsert = true, ReturnDocument = ReturnDocument.After });
        return state["since"].ToUniversalTime();
    }

    /// <summary>Open tasks for guitars still to be taken off Reverb. One the owner has closed is dealt with.</summary>
    public Task<List<OwnerTask>> GetTasksToEndOnReverbAsync(DateTime since) =>
        _tasks.Find(t => t.EndOnReverb != null && t.CreatedAt >= since && t.Status != OwnerTaskStatus.Done && !t.Dismissed).ToListAsync();

    /// <summary>Nothing more to do on Reverb for this task.</summary>
    public Task SettleReverbEndingAsync(OwnerTask task, string title, string notes) =>
        _tasks.UpdateOneAsync(t => t.Id == task.Id, Builders<OwnerTask>.Update
            .Set(t => t.Title, title).Set(t => t.Notes, notes).Unset(t => t.EndOnReverb));

    public Task CountReverbTryAsync(OwnerTask task) =>
        _tasks.UpdateOneAsync(t => t.Id == task.Id, Builders<OwnerTask>.Update.Inc(t => t.ReverbTries, 1));

    /// <summary>Links an automatic task to the email about it, unless it has one.</summary>
    public Task LinkTaskEmailAsync(string key, string email) =>
        _tasks.UpdateOneAsync(t => t.Key == key && t.Email == null, Builders<OwnerTask>.Update.Set(t => t.Email, email));

    public Task SaveTaskAsync(OwnerTask task) => _tasks.ReplaceOneAsync(t => t.Id == task.Id, task);

    public Task DeleteTaskAsync(string id) => _tasks.DeleteOneAsync(t => t.Id == id);

    /// <summary>
    /// Ticks off an automatic task the brief found finished. The filter repeats the rule
    /// that the owner's own tasks are off limits, and leaves one the owner just closed alone.
    /// </summary>
    public async Task<bool> FinishAutomaticTaskAsync(string key, string source)
    {
        var result = await _tasks.UpdateOneAsync(
            t => t.Key == key && t.Source == source && t.Status != OwnerTaskStatus.Done && !t.Dismissed,
            Builders<OwnerTask>.Update
                .Set(t => t.Status, OwnerTaskStatus.Done)
                .Set(t => t.AutoFinished, true)
                .Set(t => t.CompletedAt, DateTime.UtcNow));
        return result.ModifiedCount > 0;
    }

    /// <summary>
    /// Ticks off one of the owner's own tasks, noting what showed it was done. Its words stay
    /// as they are, and one the owner has reopened is left alone.
    /// </summary>
    public async Task<bool> FinishOwnTaskAsync(string id, string note, string? email)
    {
        var result = await _tasks.UpdateOneAsync(
            t => t.Id == id && t.Source == OwnerTaskSource.Owner && t.Status != OwnerTaskStatus.Done && !t.KeepOpen,
            Builders<OwnerTask>.Update
                .Set(t => t.Status, OwnerTaskStatus.Done)
                .Set(t => t.AutoFinished, true)
                .Set(t => t.DoneNote, note)
                .Set(t => t.DoneEmail, email)
                .Set(t => t.CompletedAt, DateTime.UtcNow));
        return result.ModifiedCount > 0;
    }

    /// <summary>
    /// Takes down the "Receive" and "Check over and photograph" cards the board made before a
    /// guitar had a single "List" card. Hidden rather than ticked off: they may not be done.
    /// </summary>
    public Task HideOldStepCardsAsync() =>
        _tasks.UpdateManyAsync(
            Builders<OwnerTask>.Filter.Eq(t => t.Source, OwnerTaskSource.Shop)
                & Builders<OwnerTask>.Filter.Ne(t => t.Status, OwnerTaskStatus.Done)
                & Builders<OwnerTask>.Filter.Regex(t => t.Key, new MongoDB.Bson.BsonRegularExpression(":(receive|prep)$")),
            Builders<OwnerTask>.Update.Set(t => t.Dismissed, true));

    public Task ReopenAutomaticTaskAsync(string key) =>
        _tasks.UpdateOneAsync(t => t.Key == key && t.AutoFinished && !t.Dismissed,
            Builders<OwnerTask>.Update
                .Set(t => t.Status, OwnerTaskStatus.Todo)
                .Set(t => t.AutoFinished, false)
                .Set(t => t.CompletedAt, null));

    // ---- Purchases ----

    public Task<List<ShopPurchase>> GetPurchasesAsync(DateTime since) =>
        _purchases.Find(p => p.BoughtAt >= since && !p.Cancelled).SortBy(p => p.BoughtAt).ToListAsync();

    /// <summary>
    /// Adds a purchase or brings it up to date. The key is the shop and order number, so the
    /// same purchase read from an API and from an email is one record. Arrived and cancelled
    /// only ever go from no to yes.
    /// </summary>
    /// <param name="fromApi">
    /// An API's details replace what is there. An email's only fill what is still missing.
    /// </param>
    public async Task SavePurchaseAsync(ShopPurchase purchase, bool fromApi)
    {
        var set = Builders<ShopPurchase>.Update;
        var update = set
            .SetOnInsert(p => p.Source, purchase.Source)
            .SetOnInsert(p => p.Reference, purchase.Reference);
        update = fromApi
            ? update.Set(p => p.Title, purchase.Title).Set(p => p.BoughtAt, purchase.BoughtAt)
            : update.SetOnInsert(p => p.Title, purchase.Title).SetOnInsert(p => p.BoughtAt, purchase.BoughtAt);
        update = purchase.Arrived ? update.Set(p => p.Arrived, true) : update.SetOnInsert(p => p.Arrived, false);
        update = purchase.Cancelled ? update.Set(p => p.Cancelled, true) : update.SetOnInsert(p => p.Cancelled, false);
        await _purchases.UpdateOneAsync(p => p.Key == purchase.Key, update, new UpdateOptions { IsUpsert = true });

        if (purchase.Total != null)
            await _purchases.UpdateOneAsync(p => p.Key == purchase.Key && (fromApi || p.Total == null),
                set.Set(p => p.Total, purchase.Total));
        if (!string.IsNullOrEmpty(purchase.Tracking))
            await _purchases.UpdateOneAsync(p => p.Key == purchase.Key && (fromApi || p.Tracking == null),
                set.Set(p => p.Carrier, purchase.Carrier).Set(p => p.Tracking, purchase.Tracking));
    }

    public Task MarkPurchaseArrivedAsync(string key) =>
        _purchases.UpdateOneAsync(p => p.Key == key, Builders<ShopPurchase>.Update.Set(p => p.Arrived, true));

    public Task LinkPurchaseAsync(string key, string listingId) =>
        _purchases.UpdateOneAsync(p => p.Key == key && p.ListingId == null,
            Builders<ShopPurchase>.Update.Set(p => p.ListingId, listingId));

    // ---- Sales read in emails ----

    public async Task<ShopSale?> GetSaleAsync(string key) => await _sales.Find(s => s.Key == key).FirstOrDefaultAsync();

    public Task SaveSaleAsync(ShopSale sale) =>
        _sales.ReplaceOneAsync(s => s.Key == sale.Key, sale, new ReplaceOptions { IsUpsert = true });

    // ---- Briefs ----

    public async Task<DailyBrief?> GetLatestBriefAsync() =>
        await _briefs.Find(_ => true).SortByDescending(b => b.Day).FirstOrDefaultAsync();

    /// <summary>The newest brief from a day before this one ("yyyy-MM-dd").</summary>
    public async Task<DailyBrief?> GetLatestBriefBeforeAsync(string day) =>
        await _briefs.Find(Builders<DailyBrief>.Filter.Lt(b => b.Day, day)).SortByDescending(b => b.Day).FirstOrDefaultAsync();

    public Task SaveBriefAsync(DailyBrief brief) =>
        _briefs.ReplaceOneAsync(b => b.Day == brief.Day, brief, new ReplaceOptions { IsUpsert = true });
}
