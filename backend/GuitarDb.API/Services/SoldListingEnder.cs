using System.Text.Json;
using GuitarDb.API.Models;

namespace GuitarDb.API.Services;

/// <summary>What one look at a sold guitar's Reverb listing came to.</summary>
/// <param name="Settled">False to look again on a later run.</param>
/// <param name="Off">Reverb no longer sells it, so the task need not name Reverb.</param>
/// <param name="Note">For the task, when settled.</param>
public record ReverbEnding(bool Settled, bool Off, string Note);

/// <summary>
/// Ends the Reverb listing of a guitar that sold somewhere else. It works from the open "Remove ..."
/// tasks that name a listing (<see cref="OwnerTask.EndOnReverb"/>): once the listing is down, Reverb
/// comes off the task; if it cannot be ended, Reverb stays on the task with the reason.
/// </summary>
public class SoldListingEnder
{
    /// <summary>At one try per board sync, about an hour of Reverb being out of reach.</summary>
    private const int MaxTries = 6;

    /// <summary>A sale older than this was sorted out by hand, or fell through.</summary>
    private static readonly TimeSpan TryFor = TimeSpan.FromDays(2);

    private readonly ReverbOrdersClient _reverb;
    private readonly ReverbSalesService _reverbSales;
    private readonly MongoDbService _mongoDbService;
    private readonly OwnerDeskStore _store;
    private readonly ILogger<SoldListingEnder> _logger;

    public SoldListingEnder(ReverbOrdersClient reverb, ReverbSalesService reverbSales, MongoDbService mongoDbService,
        OwnerDeskStore store, ILogger<SoldListingEnder> logger)
    {
        _reverb = reverb;
        _reverbSales = reverbSales;
        _mongoDbService = mongoDbService;
        _store = store;
        _logger = logger;
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        // The dev site has the real shop's key, and must never end its listings.
        if (!_reverbSales.ChecksReverbInBackground) return;

        foreach (var task in await _store.GetTasksToEndOnReverbAsync(DateTime.UtcNow - TryFor))
        {
            try
            {
                var listing = await _mongoDbService.GetMyListingByIdAsync(task.EndOnReverb!);
                // Still for sale here: the sale is only half recorded, or it fell through.
                if (listing is { Disabled: false }) continue;
                if (ReverbSaleRules.ItemIdOf(listing?.ReverbLink) is not { } itemId)
                {
                    await _store.SettleReverbEndingAsync(task, task.Title, task.Notes);
                    continue;
                }

                var ending = await EndAsync(_reverb, itemId, lastTry: task.ReverbTries + 1 >= MaxTries, cancellationToken);
                _logger.LogInformation("Reverb listing {ItemId} of a guitar sold elsewhere: {Note}", itemId, ending.Note);
                if (ending.Settled)
                {
                    await _store.SettleReverbEndingAsync(task,
                        ending.Off ? RemovalTaskRules.WithoutReverb(task.Title) : task.Title, $"{task.Notes}\n{ending.Note}".Trim());
                }
                else await _store.CountReverbTryAsync(task);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                // One guitar's trouble must not hold up the rest, or the board.
                _logger.LogError(ex, "Could not take a sold guitar off Reverb");
            }
        }
    }

    /// <summary>Ends the listing if it is live, and believes it only once Reverb shows it.</summary>
    public static async Task<ReverbEnding> EndAsync(ReverbOrdersClient reverb, string itemId, bool lastTry, CancellationToken cancellationToken = default)
    {
        string problem;
        try
        {
            var before = await reverb.GetListingStateAsync(itemId, cancellationToken);
            if (IsOff(before)) return new(true, true, "Its Reverb listing had already ended.");
            if (before.State is "sold" or "ordered")
                return new(true, false, "Reverb shows it as sold there too. Check that it did not sell twice.");
            if (before.State != "live")
                return new(true, false, $"Not ended on Reverb, which shows it as \"{before.State}\". Please check it there.");
            if (before.Quantity > 1)
                return new(true, false, $"Not ended on Reverb, where the listing has {before.Quantity} in stock. Please lower it there.");

            await reverb.EndListingAsync(itemId, cancellationToken);
            if (IsOff(await reverb.GetListingStateAsync(itemId, cancellationToken)))
                return new(true, true, "The site ended its Reverb listing.");
            problem = "Reverb still shows the listing.";
        }
        catch (ReverbOrdersException ex) when (!ex.MayPass)
        {
            return new(true, false, $"Could not end it on Reverb, so please do. {ex.Message}");
        }
        catch (Exception ex) when (ex is ReverbOrdersException or HttpRequestException or JsonException or OperationCanceledException
            && !cancellationToken.IsCancellationRequested)
        {
            problem = ex is ReverbOrdersException ? ex.Message : "Reverb did not answer.";
        }
        return new(lastTry, false, $"Could not end it on Reverb, so please do. {problem}");
    }

    private static bool IsOff((string State, int Quantity) listing) => listing.State is "ended" or "deleted";
}
