using System.Text.Json;
using AMZ_Music_BitPerfect.Core;

namespace AMZ_Music_BitPerfect.Tests;

public class PublishedStateTests
{
    private static readonly DateTime Started = new(2030, 1, 2, 8, 30, 0, 125, DateTimeKind.Utc);

    private static PublishedState Playing(string? dacInUseBy = null) => new(
        ProcessId: 4321, ProcessStart: Started, Updated: Started.AddMinutes(3), State: "equalized",
        Headline: "24/96k · con EQ (EasyEqualizerjk)", DacEndpointId: "{0.0.0.00000000}.{1f2e3d4c-5b6a-4978-8a9b-0c1d2e3f4a5b}",
        DacName: "DAC USB", DacRate: 96000, AmazonPlaying: true,
        PlayingQuality: "UHD96", Playing: new AudioFormat(24, 96000), BestQuality: "UHD96", Best: new AudioFormat(24, 96000),
        Verification: IntegrityState.Equalized, VerificationText: "intacto hasta el EQ (24 bit); EQ de EasyEqualizerjk, sin remuestreo (96 kHz)",
        Reloading: false, DacInUseBy: dacInUseBy);

    [Fact]
    public void TheFileSaysWhatPlaysAndAtWhatResolution()
    {
        using var json = JsonDocument.Parse(Playing().ToJson("0.1.0"));
        var root = json.RootElement;
        Assert.Equal(1, root.GetProperty("version").GetInt32());
        Assert.Equal("AMZ_Music_BitPerfect", root.GetProperty("app").GetString());
        Assert.Equal("0.1.0", root.GetProperty("appVersion").GetString());
        Assert.Equal(4321, root.GetProperty("processId").GetInt32());
        Assert.Equal("2030-01-02T08:30:00.125Z", root.GetProperty("processStart").GetString());
        Assert.Equal("2030-01-02T08:33:00.125Z", root.GetProperty("updated").GetString());
        Assert.Equal("equalized", root.GetProperty("state").GetString());
        Assert.Equal("DAC USB", root.GetProperty("dac").GetProperty("name").GetString());
        Assert.Equal(96000, root.GetProperty("dac").GetProperty("rate").GetInt32());
        Assert.StartsWith("{0.0.0.00000000}.", root.GetProperty("dac").GetProperty("endpointId").GetString());
        Assert.True(root.GetProperty("amazonPlaying").GetBoolean());
        var playing = root.GetProperty("playing");
        Assert.Equal("UHD96", playing.GetProperty("quality").GetString());
        Assert.Equal(24, playing.GetProperty("bits").GetInt32());
        Assert.Equal(96000, playing.GetProperty("rate").GetInt32());
        Assert.Equal(96000, root.GetProperty("best").GetProperty("rate").GetInt32());
        Assert.Equal("equalized", root.GetProperty("verification").GetProperty("state").GetString());
        Assert.Contains("intacto hasta el EQ", root.GetProperty("verification").GetProperty("text").GetString());
        Assert.False(root.GetProperty("reloading").GetBoolean());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("dacInUseBy").ValueKind);
    }

    [Fact]
    public void UnknownFormatsAreNullAndTheAppUsingTheDacIsNamed()
    {
        var paused = Playing("EasyEqualizerjk") with
        {
            AmazonPlaying = false, State = "inactive", PlayingQuality = "", Playing = default, BestQuality = "", Best = default,
            Verification = IntegrityState.NotVerifiable,
        };
        using var json = JsonDocument.Parse(paused.ToJson(""));
        var root = json.RootElement;
        Assert.Equal(JsonValueKind.Null, root.GetProperty("playing").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("best").ValueKind);
        Assert.Equal("notVerifiable", root.GetProperty("verification").GetProperty("state").GetString());
        Assert.Equal("EasyEqualizerjk", root.GetProperty("dacInUseBy").GetString());
    }

    [Fact]
    public void TimesAreWrittenInUtc()
    {
        var local = Started.ToLocalTime();
        using var json = JsonDocument.Parse((Playing() with { ProcessStart = local }).ToJson(""));
        Assert.Equal("2030-01-02T08:30:00.125Z", json.RootElement.GetProperty("processStart").GetString());
    }

    [Theory]
    [InlineData(IntegrityState.Silent, "silent")]
    [InlineData(IntegrityState.Intact, "intact")]
    [InlineData(IntegrityState.Altered, "altered")]
    [InlineData(IntegrityState.NotVerifiable, "notVerifiable")]
    [InlineData(IntegrityState.Equalized, "equalized")]
    public void EveryVerificationHasAFixedName(IntegrityState state, string name) =>
        Assert.Equal(name, PublishedState.NameOf(state));
}
