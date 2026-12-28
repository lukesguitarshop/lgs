using System.Security.Cryptography;
using System.Text;
using GuitarDb.API.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace GuitarDb.API.Controllers;

/// <summary>
/// The two calls Claude's scheduled brief makes. It has no login, only a key of its own that
/// opens nothing else. Both are closed until Brief:Key is set.
/// </summary>
[ApiController]
[Route("api/brief")]
[EnableRateLimiting("auth")]
public class BriefController : ControllerBase
{
    private const int MinKeyLength = 32;

    private readonly OwnerDeskService _desk;
    private readonly IConfiguration _configuration;

    public BriefController(OwnerDeskService desk, IConfiguration configuration)
    {
        _desk = desk;
        _configuration = configuration;
    }

    /// <summary>Brings the board up to date and returns the state of the shop.</summary>
    [HttpPost("start")]
    public async Task<IActionResult> Start(CancellationToken cancellationToken) =>
        HasKey() ? Ok(await _desk.StartBriefAsync(cancellationToken)) : Unauthorized();

    /// <summary>Files the finished brief, with the purchases and tasks found in the inbox.</summary>
    [HttpPost("publish")]
    [RequestSizeLimit(200_000)]
    public async Task<IActionResult> Publish([FromBody] BriefReport report, CancellationToken cancellationToken) =>
        HasKey() ? Ok(await _desk.PublishBriefAsync(report, cancellationToken)) : Unauthorized();

    private bool HasKey() => IsKey(Request.Headers["X-Brief-Key"].ToString(), _configuration["Brief:Key"]);

    /// <summary>A missing or short key in the settings lets nobody in.</summary>
    public static bool IsKey(string given, string? expected) =>
        expected is { Length: >= MinKeyLength }
        && CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(given)), SHA256.HashData(Encoding.UTF8.GetBytes(expected)));
}
