using AMZ_Music_BitPerfect.Core;

namespace AMZ_Music_BitPerfect.Tests;

public class AmazonLogUserCommandTests
{
    private static readonly DateTime T = new(2026, 11, 27, 14, 24, 14);

    [Theory]
    [InlineData("261127:132414 MorphoBrowser : I app : JsConsole : line = 1 : Comment In Log:     Command: Executing command:  StartPlayback", "StartPlayback")]
    [InlineData("261127:132329 MorphoBrowser : I app : JsConsole : line = 1 : Comment In Log:     Command: Executing command:  PlayNextTrack", "PlayNextTrack")]
    [InlineData("261127:132135 MorphoBrowser : I app : JsConsole : line = 1 : Comment In Log:     Command: Executing command:  PausePlayback", "PausePlayback")]
    public void ClicksInAmazonAreRecognised(string line, string name)
    {
        var command = Assert.IsType<UserCommand>(AmazonLogParser.Parse(line, T));
        Assert.Equal(name, command.Name);
    }

    [Theory]
    [InlineData("261127:132414 MorphoBrowser : I app : JsConsole : line = 1 : Comment In Log:     Command: Executing command:  UIClick")]
    [InlineData("261127:132414 MorphoBrowser : I app : JsConsole : line = 1 : Comment In Log:     Command: Executing command:  CheckItemEligibility")]
    [InlineData("261127:132609 MorphoBrowser : I app : JsConsole : line = 1 : Comment In Log:     Command: Executing command:  ToggleRepeat")]
    public void OtherCommandsAreIgnored(string line) => Assert.Null(AmazonLogParser.Parse(line, T));
}

// Real lines from AmazonMusic.log (Amazon Music for Windows 9.5.2), Phase 0.
public class AmazonLogParserTests
{
    private static readonly DateTime T = new(2026, 11, 27, 10, 0, 0);

    [Fact]
    public void NewTrack()
    {
        var e = AmazonLogParser.Parse("261127:094830      Browser INFO in Harley : DT:M [TrackPreFetcher.cpp:74] new track playing : asin://B009U7VOX6:1:17968", T);
        var started = Assert.IsType<TrackStarted>(e);
        Assert.Equal("B009U7VOX6", started.Asin);
        Assert.Equal("1", started.Instance);
    }

    [Fact]
    public void AttributesOfASongPreparedBelowItsBestVersion()
    {
        var e = AmazonLogParser.Parse("261127:095404 MorphoBrowser : I PlayerModel : UpdateAudioAttributes : audioQuality = HD44 , bestAvailableAudioQuality = UHD48 , bestAvailableBitDepth = 24 , bestAvailableSampleRate = 48000 , bitDepth = 16 , bitrate = 672944 , function = Morpho>Player>PlayerModel>updateAudioAttributes , isDownloaded = false , sampleRate = 44100 : line 364, ", T);
        var a = Assert.IsType<AttributesUpdated>(e);
        Assert.True(a.IsKnown);
        Assert.Equal("HD44", a.Quality);
        Assert.Equal(new AudioFormat(16, 44100), a.Playing);
        Assert.Equal("UHD48", a.BestQuality);
        Assert.Equal(new AudioFormat(24, 48000), a.Best);
    }

    [Fact]
    public void LossyFastStartAttributes()
    {
        var e = AmazonLogParser.Parse("261127:101031 MorphoBrowser : I PlayerModel : UpdateAudioAttributes : audioQuality = LOW , bestAvailableAudioQuality = HD44 , bestAvailableBitDepth = 16 , bestAvailableSampleRate = 44100 , bitDepth = 16 , bitrate = 48000 , function = Morpho>Player>PlayerModel>updateAudioAttributes , isDownloaded = false , sampleRate = 48000 : line 364, ", T);
        var a = Assert.IsType<AttributesUpdated>(e);
        Assert.Equal("LOW", a.Quality);
        Assert.False(AmazonQuality.IsLossless(a.Quality));
        Assert.Equal("HD44", a.BestQuality);
    }

    [Fact]
    public void UnknownAttributesAreMarkedUnknown()
    {
        var e = AmazonLogParser.Parse("261127:094831 MorphoBrowser : I PlayerModel : UpdateAudioAttributes : audioQuality = UNKNOWN , bestAvailableAudioQuality = UNKNOWN , bestAvailableBitDepth = 0 , bestAvailableSampleRate = 0 , bitDepth = 0 , bitrate = 0 , function = Morpho>Player>PlayerModel>updateAudioAttributes , isDownloaded = false , sampleRate = 0 : line 364, ", T);
        Assert.False(Assert.IsType<AttributesUpdated>(e).IsKnown);
    }

    [Theory]
    [InlineData("261127:094830      Browser INFO in Harley : DT:M [AudioDriverImpl.cpp:804] The audio output format is num_channels=2 channel_layout=0x3 sample_rate=44100 sample_format=flt", 44100, false)]
    [InlineData("261127:101020 Browser INFO in Harley : DT:M [AudioDriverImpl.cpp:804] The audio output format is num_channels=2 channel_layout=0x3 sample_rate=192000 sample_format=s32", 192000, true)]
    public void OutputOpened(string line, int rate, bool exclusive)
    {
        var o = Assert.IsType<OutputOpened>(AmazonLogParser.Parse(line, T));
        Assert.Equal(rate, o.Rate);
        Assert.Equal(exclusive, o.Exclusive);
    }

    [Fact]
    public void Capability()
    {
        var e = AmazonLogParser.Parse("261127:094831      Browser INFO in Harley : DT:M [AudioPipeline.cpp:1269] Device capability updated: maxBitDepth: 24, maxSampleRate: 44100, supportsUHD: true", T);
        Assert.Equal(new AudioFormat(24, 44100), Assert.IsType<CapabilityUpdated>(e).Capability);
    }

    [Fact]
    public void ExclusiveMode()
    {
        var e = AmazonLogParser.Parse("261127:095441      Browser INFO in Harley : 14124 [PlaybackEngine.cpp:1469] setExclusiveMode(1)", T);
        Assert.True(Assert.IsType<ExclusiveModeChanged>(e).Enabled);
    }

    [Fact]
    public void QualityOffered()
    {
        var e = AmazonLogParser.Parse("261127:095405      Browser INFO in Harley : 14124 [DashFragmentResponseHandler.cpp:83] Dash fragment successfully received: <Track: asin://B008LJHGMM:12:17968, FragmentIndex: 4294967295, AudioQuality: UHD192> KB=1 seconds=0.013 KBps=81", T);
        var offered = Assert.IsType<QualityOffered>(e);
        Assert.Equal("B008LJHGMM", offered.Asin);
        Assert.Equal("UHD192", offered.Quality);
    }

    [Fact]
    public void FragmentRequested()
    {
        var e = AmazonLogParser.Parse("261127:094831      Browser INFO in Harley : DT:M [DASHRangeFragmentLoader.cpp:100] Fetching fragment: <Track: asin://B009U7VOX6:1:17968, FragmentIndex: 0, AudioQuality: HD44>", T);
        var f = Assert.IsType<FragmentRequested>(e);
        Assert.Equal(("B009U7VOX6", "1", "HD44"), (f.Asin, f.Instance, f.Quality));
    }

    [Fact]
    public void Initialized()
    {
        var e = AmazonLogParser.Parse("261127:094831      Browser INFO in Harley : DT:M [AudioPipeline.cpp:807] Track Initialization Succeeded: track asin://B009U7VOX6:1:17968", T);
        Assert.Equal("B009U7VOX6", Assert.IsType<TrackInitialized>(e).Asin);
    }

    [Fact]
    public void PlayedReport()
    {
        var e = AmazonLogParser.Parse("261127:095404      Browser INFO in Harley : DT:M [Track.cpp:447] Track asin://B009U7VOX6 has been played at bitrate 487069 for 263993", T);
        var p = Assert.IsType<TrackPlayed>(e);
        Assert.Equal((487069, 263993), (p.Bitrate, p.Milliseconds));
    }

    [Fact]
    public void Invalidated()
    {
        var e = AmazonLogParser.Parse("261127:101043     Browser ERROR in Harley : 9400 [AudioDriverImpl.cpp:129] can't get the buffer size : AUDCLNT_E_RESOURCES_INVALIDATED", T);
        Assert.IsType<OutputInvalidated>(e);
    }

    [Fact]
    public void UnrelatedLineIsIgnored()
    {
        Assert.Null(AmazonLogParser.Parse("261127:100950 MorphoBrowser : I PreferencesClient : isCookieConsentEnabled : Feature_Enabled = false", T));
    }

    [Fact]
    public void TimestampIsUtcConvertedToLocal()
    {
        var stamp = AmazonLogParser.Timestamp("261127:094830      Browser INFO in Harley : new track playing : asin://X:1:2");
        Assert.Equal(new DateTime(2026, 11, 27, 9, 48, 30, DateTimeKind.Utc).ToLocalTime(), stamp);
    }

    [Theory]
    [InlineData("HD44", 16, 44100)]
    [InlineData("HD48", 16, 48000)]
    [InlineData("UHD44", 24, 44100)]
    [InlineData("UHD88", 24, 88200)]
    [InlineData("UHD176", 24, 176400)]
    [InlineData("UHD192", 24, 192000)]
    public void LosslessQualityCodes(string code, int bits, int rate)
    {
        Assert.True(AmazonQuality.IsLossless(code));
        Assert.Equal(new AudioFormat(bits, rate), AmazonQuality.FormatOf(code));
    }

    [Theory]
    [InlineData("LOW")]
    [InlineData("MEDIUM")]
    [InlineData("HIGH")]
    [InlineData("UNKNOWN")]
    public void LossyOrUnknownCodes(string code) => Assert.False(AmazonQuality.IsLossless(code));
}
