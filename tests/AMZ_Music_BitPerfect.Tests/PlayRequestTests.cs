using AMZ_Music_BitPerfect.Core;

namespace AMZ_Music_BitPerfect.Tests;

public class PlayRequestTests
{
    private const string Output = "{0.0.0.00000000}.{1f2e3d4c-5b6a-4978-8a9b-0c1d2e3f4a5b}";
    private static readonly DateTime Made = new(2030, 1, 2, 8, 30, 0, 125, DateTimeKind.Utc);

    private static string Request(string requested = "2030-01-02T08:30:00.125Z", string endpointId = Output,
        string app = "EasyEqualizerjk", string action = "playOn", int version = 1) =>
        $$"""
        {
          "version": {{version}},
          "app": "{{app}}",
          "action": "{{action}}",
          "endpointId": "{{endpointId}}",
          "name": "DAC USB",
          "requested": "{{requested}}"
        }
        """;

    [Fact]
    public void WithoutEasyEqualizerjkThereIsNeverARequest()
    {
        var requests = new PlayRequests();
        for (int i = 0; i < 5; i++)
            Assert.Null(requests.Take(null, Made.AddSeconds(i)));
    }

    [Fact]
    public void ARecentRequestIsTakenOnce()
    {
        var requests = new PlayRequests();
        var request = requests.Take(Request(), Made.AddSeconds(1));
        Assert.NotNull(request);
        Assert.Equal(Output, request.EndpointId);
        Assert.Equal("DAC USB", request.Name);
        Assert.Equal(Made, request.Requested);
        Assert.Equal(DateTimeKind.Utc, request.Requested.Kind);
        Assert.Null(requests.Take(Request(), Made.AddSeconds(2)));   // the same file, read again
        Assert.NotNull(requests.Take(Request("2030-01-02T08:30:05.000Z"), Made.AddSeconds(6)));   // a new one
    }

    [Fact]
    public void AnOldRequestIsNotObeyed()
    {
        // A file left behind (this app started later)
        Assert.Null(new PlayRequests().Take(Request(), Made + PlayRequest.MaxAge + TimeSpan.FromSeconds(1)));
        Assert.Null(new PlayRequests().Take(Request(), Made.AddMinutes(-1)));   // from the future
    }

    [Fact]
    public void AnOlderRequestThanTheLastOneTakenIsIgnored()
    {
        var requests = new PlayRequests();
        Assert.NotNull(requests.Take(Request("2030-01-02T08:30:05.000Z"), Made.AddSeconds(6)));
        Assert.Null(requests.Take(Request(), Made.AddSeconds(7)));
    }

    [Theory]
    [InlineData("AMZ_Music_BitPerfect", "playOn", 1, Output)]
    [InlineData("EasyEqualizerjk", "somethingElse", 1, Output)]
    [InlineData("EasyEqualizerjk", "playOn", 2, Output)]
    [InlineData("EasyEqualizerjk", "playOn", 1, "no es un dispositivo")]
    public void RequestsThisAppDoesNotKnowAreIgnored(string app, string action, int version, string endpointId) =>
        Assert.Null(new PlayRequests().Take(Request(app: app, action: action, version: version, endpointId: endpointId), Made));

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{\"version\": \"1\"}")]
    public void ABrokenFileIsIgnored(string json) => Assert.Null(new PlayRequests().Take(json, Made));

    [Fact]
    public void AWrongTimeIsIgnored() => Assert.Null(new PlayRequests().Take(Request("ayer"), Made));
}
