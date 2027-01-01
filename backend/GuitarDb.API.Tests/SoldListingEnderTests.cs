using System.Net;
using GuitarDb.API.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace GuitarDb.API.Tests;

public class SoldListingEnderTests
{
    /// <summary>A Reverb with one listing, which ends when told to unless the request is refused or ignored.</summary>
    private sealed class FakeReverb(string state, int inventory = 1, HttpStatusCode endStatus = HttpStatusCode.OK, bool ignores = false) : HttpMessageHandler
    {
        private string _state = state;
        public List<string> Ends { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Put)
            {
                Ends.Add($"{request.RequestUri} {await request.Content!.ReadAsStringAsync(cancellationToken)}");
                if (endStatus == HttpStatusCode.OK && !ignores) _state = "ended";
                return new(endStatus) { Content = new StringContent("""{"message":"Nope"}""") };
            }
            Assert.Equal("https://api.reverb.com/api/listings/123", request.RequestUri!.ToString());
            return _state == "gone"
                ? new(HttpStatusCode.NotFound) { Content = new StringContent("{}") }
                : new(HttpStatusCode.OK) { Content = new StringContent($$"""{"id":123,"state":{"slug":"{{_state}}"},"inventory":{{inventory}}}""") };
        }
    }

    private sealed class Broken(Func<HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(answer());
    }

    private static Task<ReverbEnding> End(HttpMessageHandler reverb, bool lastTry = false) => SoldListingEnder.EndAsync(
        new ReverbOrdersClient(new HttpClient(reverb), new ConfigurationBuilder().Build(), NullLogger<ReverbOrdersClient>.Instance), "123", lastTry);

    [Fact]
    public async Task A_live_listing_is_ended_without_a_selling_fee()
    {
        var reverb = new FakeReverb("live");
        var ending = await End(reverb);

        Assert.True(ending is { Settled: true, Off: true });
        Assert.Equal("""https://api.reverb.com/api/my/listings/123/state/end {"reason":"not_sold"}""", Assert.Single(reverb.Ends));
    }

    [Theory]
    [InlineData("ended", 1, true)]
    [InlineData("gone", 1, true)]
    [InlineData("sold", 1, false)] // sold twice: the owner has to know
    [InlineData("ordered", 1, false)]
    [InlineData("suspended", 1, false)]
    [InlineData("live", 3, false)] // the other two are still for sale
    public async Task Anything_but_one_live_guitar_is_left_as_it_is(string state, int inventory, bool off)
    {
        var reverb = new FakeReverb(state, inventory);
        var ending = await End(reverb);

        Assert.Equal((true, off), (ending.Settled, ending.Off));
        Assert.Empty(reverb.Ends);
    }

    [Fact]
    public async Task A_key_without_the_scope_is_not_tried_again_and_says_what_is_missing()
    {
        var ending = await End(new FakeReverb("live", endStatus: HttpStatusCode.Forbidden));

        Assert.True(ending is { Settled: true, Off: false });
        Assert.Contains("write_listings", ending.Note);
    }

    [Fact]
    public async Task Trouble_that_may_pass_is_tried_again_until_the_last_try()
    {
        HttpMessageHandler[] troubles =
        [
            new FakeReverb("live", endStatus: HttpStatusCode.TooManyRequests),
            new FakeReverb("live", endStatus: HttpStatusCode.BadGateway),
            new FakeReverb("live", ignores: true), // said yes, still live
            new Broken(() => throw new HttpRequestException()),
            new Broken(() => throw new TaskCanceledException()), // timed out
            new Broken(() => new(HttpStatusCode.OK) { Content = new StringContent("<html>") })
        ];
        foreach (var trouble in troubles)
        {
            Assert.True(await End(trouble) is { Settled: false, Off: false });
            Assert.True(await End(trouble, lastTry: true) is { Settled: true, Off: false });
        }
    }
}
