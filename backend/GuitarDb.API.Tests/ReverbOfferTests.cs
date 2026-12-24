using System.Net;
using GuitarDb.API.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace GuitarDb.API.Tests;

public class ReverbOfferTests
{
    private sealed class RecordingHandler(HttpStatusCode status, string responseBody) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            Body = request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent(responseBody) };
        }
    }

    private static ReverbDealFinderClient ClientWith(RecordingHandler handler)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ReverbApi:ApiKey"] = "shop-key" })
            .Build();
        return new ReverbDealFinderClient(new HttpClient(handler), configuration, NullLogger<ReverbDealFinderClient>.Instance);
    }

    [Fact]
    public async Task AnOffer_PostsThePriceToTheListingsOfferEndpoint()
    {
        var handler = new RecordingHandler(HttpStatusCode.Created, "{}");

        var (sent, _, error) = await ClientWith(handler).MakeOfferAsync(94307976, 1335m, "USD");

        Assert.True(sent);
        Assert.Null(error);
        Assert.Equal(HttpMethod.Post, handler.Request!.Method);
        Assert.Equal("https://api.reverb.com/api/listings/94307976/offer", handler.Request.RequestUri!.ToString());
        Assert.Equal("Bearer shop-key", handler.Request.Headers.GetValues("Authorization").Single());
        Assert.Equal("""{"price":{"amount":"1335.00","currency":"USD"}}""", handler.Body);
    }

    [Fact]
    public async Task AnOfferWithAMessage_SendsItAlongsideThePrice()
    {
        var handler = new RecordingHandler(HttpStatusCode.Created, "{}");

        await ClientWith(handler).MakeOfferAsync(94307976, 1335m, "USD", "Hope this works. Merry Christmas :)");

        Assert.Equal("""{"price":{"amount":"1335.00","currency":"USD"},"message":"Hope this works. Merry Christmas :)"}""", handler.Body);
    }

    [Fact]
    public async Task AnOfferWithABlankMessage_LeavesItOut()
    {
        var handler = new RecordingHandler(HttpStatusCode.Created, "{}");

        await ClientWith(handler).MakeOfferAsync(94307976, 1335m, "USD", "  ");

        Assert.Equal("""{"price":{"amount":"1335.00","currency":"USD"}}""", handler.Body);
    }

    [Fact]
    public async Task AnOfferReverbTurnsDown_ReportsReverbsOwnMessage()
    {
        var handler = new RecordingHandler(HttpStatusCode.UnprocessableEntity, """{"message":"Offer is too low","error_type":null}""");

        var (sent, status, error) = await ClientWith(handler).MakeOfferAsync(94307976, 5m, "USD");

        Assert.False(sent);
        Assert.Equal(422, status);
        Assert.Equal("Offer is too low", error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html>Bad gateway</html>")]
    [InlineData("""{"errors":["nope"]}""")]
    public void AnErrorBodyWithoutAMessage_GivesNone(string body)
    {
        Assert.Null(ReverbDealFinderClient.ReadErrorMessage(body));
    }
}
