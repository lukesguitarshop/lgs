using GuitarDb.API.Attributes;
using GuitarDb.API.Models;
using GuitarDb.API.Services;
using Microsoft.AspNetCore.Mvc;

namespace GuitarDb.API.Controllers;

/// <summary>The owner's bell, pop-ups, task board and latest brief.</summary>
[ApiController]
[Route("api/admin/desk")]
[AdminAuthorize]
public class AdminDeskController : ControllerBase
{
    private readonly OwnerDeskStore _store;
    private readonly OwnerAlertService _alerts;
    private readonly WebPushSender _push;
    private readonly BriefRunner _briefRunner;

    public AdminDeskController(OwnerDeskStore store, OwnerAlertService alerts, WebPushSender push, BriefRunner briefRunner)
    {
        _store = store;
        _alerts = alerts;
        _push = push;
        _briefRunner = briefRunner;
    }

    [HttpGet("alerts")]
    public async Task<IActionResult> GetAlerts() => Ok(new
    {
        unread = await _store.CountUnreadAlertsAsync(),
        alerts = await _store.GetAlertsAsync(30)
    });

    [HttpPost("alerts/{id:length(24)}/read")]
    public async Task<IActionResult> MarkRead(string id)
    {
        await _store.MarkAlertReadAsync(id);
        return NoContent();
    }

    [HttpPost("alerts/read-all")]
    public async Task<IActionResult> MarkAllRead()
    {
        await _store.MarkAllAlertsReadAsync();
        return NoContent();
    }

    /// <summary>The key a browser needs to sign up for pop-ups; null while they are not set up.</summary>
    [HttpGet("push-key")]
    public IActionResult GetPushKey() => Ok(new { key = _push.Enabled ? _push.PublicKey : null });

    public record DeviceRequest(string Endpoint, string P256dh, string Auth);

    [HttpPost("devices")]
    public async Task<IActionResult> AddDevice([FromBody] DeviceRequest request)
    {
        if (!Uri.TryCreate(request.Endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || !WebPushCrypto.IsDeviceKey(request.P256dh, request.Auth))
            return BadRequest(new { error = "This browser's pop-up details were not usable." });

        await _store.SaveDeviceAsync(new PushDevice { Endpoint = request.Endpoint, P256dh = request.P256dh, Auth = request.Auth });
        return NoContent();
    }

    [HttpPost("devices/remove")]
    public async Task<IActionResult> RemoveDevice([FromBody] DeviceRequest request)
    {
        await _store.RemoveDeviceAsync(request.Endpoint);
        return NoContent();
    }

    /// <summary>Sends a pop-up to every device, to see that it arrives.</summary>
    [HttpPost("devices/test")]
    public async Task<IActionResult> Test() => Ok(new
    {
        sent = await _alerts.PushAsync(new OwnerAlert
        {
            Title = "Pop-ups are on", Body = "This is how a new order will look.", Path = "/admin/tasks"
        }, "test")
    });

    [HttpGet("board")]
    public async Task<IActionResult> GetBoard()
    {
        var brief = await _store.GetLatestBriefAsync();
        return Ok(new { tasks = await _store.GetBoardAsync(), brief, briefRunning = _briefRunner.IsRunning(brief?.CreatedAt) });
    }

    /// <summary>Has Claude write today's brief again. It shows up on the board a few minutes later.</summary>
    [HttpPost("brief/run")]
    public async Task<IActionResult> RunBrief(CancellationToken cancellationToken)
    {
        var last = await _store.GetLatestBriefAsync();
        return await _briefRunner.StartAsync(last?.CreatedAt, cancellationToken) is { } error
            ? StatusCode(StatusCodes.Status502BadGateway, new { error })
            : NoContent();
    }

    public record TaskRequest(string? Title, string? Notes, string? Status, string? DueDate);

    [HttpPost("tasks")]
    public async Task<IActionResult> AddTask([FromBody] TaskRequest request)
    {
        var task = new OwnerTask();
        if (Apply(request, task) is { } error) return BadRequest(new { error });
        await _store.AddTaskAsync(task);
        return Ok(task);
    }

    [HttpPut("tasks/{id:length(24)}")]
    public async Task<IActionResult> UpdateTask(string id, [FromBody] TaskRequest request)
    {
        var task = await _store.GetTaskAsync(id);
        if (task == null || task.Dismissed) return NotFound(new { error = "That task is gone." });
        if (Apply(request, task) is { } error) return BadRequest(new { error });
        await _store.SaveTaskAsync(task);
        return Ok(task);
    }

    [HttpDelete("tasks/{id:length(24)}")]
    public async Task<IActionResult> DeleteTask(string id)
    {
        var task = await _store.GetTaskAsync(id);
        if (task?.Key != null)
        {
            // Kept out of sight, or the next sync would add it again.
            task.Dismissed = true;
            await _store.SaveTaskAsync(task);
        }
        else
        {
            await _store.DeleteTaskAsync(id);
        }
        return NoContent();
    }

    /// <summary>Copies the owner's edit onto the task. Returns what is wrong with it, or null.</summary>
    private static string? Apply(TaskRequest request, OwnerTask task)
    {
        var title = request.Title?.Trim() ?? "";
        if (title.Length is 0 or > 200) return "Give the task a name (up to 200 characters).";
        if (!OwnerTaskStatus.IsValid(request.Status)) return "Unknown status.";
        if (!string.IsNullOrEmpty(request.DueDate) && !OwnerTaskRules.IsDay(request.DueDate)) return "That due date is not a date.";

        task.Title = title;
        task.Notes = (request.Notes ?? "").Trim();
        task.DueDate = string.IsNullOrEmpty(request.DueDate) ? null : request.DueDate;
        if (task.Status != request.Status)
        {
            if (task.Source == OwnerTaskSource.Owner && task.AutoFinished) task.KeepOpen = true;
            task.DoneNote = task.DoneEmail = null;
            task.Status = request.Status!;
            task.CompletedAt = request.Status == OwnerTaskStatus.Done ? DateTime.UtcNow : null;
            task.AutoFinished = false;
        }
        return null;
    }
}
