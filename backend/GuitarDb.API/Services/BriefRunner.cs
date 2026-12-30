using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace GuitarDb.API.Services;

/// <summary>
/// Starts the daily brief on demand. The brief is a Claude cloud scheduled task with an API
/// trigger; Brief:RunToken can start that one task and nothing else.
/// </summary>
public class BriefRunner
{
    /// <summary>A run that has not filed a brief by now is not going to.</summary>
    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromMinutes(10);

    private readonly IHttpClientFactory _http;
    private readonly IConfiguration _configuration;
    private readonly ILogger<BriefRunner> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTime? _startedAt;

    public BriefRunner(IHttpClientFactory http, IConfiguration configuration, ILogger<BriefRunner> logger)
    {
        _http = http;
        _configuration = configuration;
        _logger = logger;
    }

    /// <param name="lastBriefAt">When the newest brief was filed.</param>
    public bool IsRunning(DateTime? lastBriefAt) => IsRunning(_startedAt, lastBriefAt, DateTime.UtcNow);

    public static bool IsRunning(DateTime? startedAt, DateTime? lastBriefAt, DateTime now) =>
        startedAt is { } started && now - started < GiveUpAfter && !(lastBriefAt >= started);

    /// <summary>
    /// Starts a run, unless one is already going: every call Claude accepts is a run of its own.
    /// Returns what went wrong, or null.
    /// </summary>
    public async Task<string?> StartAsync(DateTime? lastBriefAt, CancellationToken cancellationToken)
    {
        var token = _configuration["Brief:RunToken"]?.Trim();
        var url = _configuration["Brief:RunUrl"];
        if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(url))
            return "The rerun button is not set up yet: its key is missing on the server.";

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (IsRunning(lastBriefAt)) return null;

            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json")
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Add("anthropic-version", "2023-06-01");
            request.Headers.Add("anthropic-beta", "experimental-cc-routine-2026-04-01");

            var startedAt = DateTime.UtcNow;
            using var response = await _http.CreateClient(nameof(BriefRunner)).SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                _startedAt = startedAt;
                return null;
            }
            _logger.LogWarning("Claude refused to start the brief: {Status} {Body}", (int)response.StatusCode,
                await response.Content.ReadAsStringAsync(cancellationToken));
            return Explain(response.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Could not reach Claude to start the brief");
            return "Could not reach Claude. Try again in a minute.";
        }
        finally
        {
            _gate.Release();
        }
    }

    private static string Explain(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Claude did not accept the rerun key. Make a new one.",
        HttpStatusCode.BadRequest or HttpStatusCode.NotFound => "Claude could not start the brief. Check that it is not paused at claude.ai/code/routines.",
        HttpStatusCode.TooManyRequests => "The brief has run too many times this hour. Try again later.",
        _ => "Claude could not start the brief. Try again in a minute."
    };
}
