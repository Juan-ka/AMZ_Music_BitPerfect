using AMZ_Music_BitPerfect.Core;

namespace AMZ_Music_BitPerfect.Tests;

public class IntegrityCheckTests
{
    private static IntegrityStats Stats(long nonZero, long on16, long on24, bool capture = true, int mixRate = 44100) =>
        new(Frames: 44100, NonZero: nonZero, On16Grid: on16, On24Grid: on24, Peak: 0.5, MixRate: mixRate, CaptureAvailable: capture);

    private static readonly ExternalEqualizer Equalizer = new("EasyEqualizerjk", 18, 96000);

    [Fact]
    public void SixteenBitTrackFullyOnItsGridIsIntact() =>
        Assert.Equal(IntegrityState.Intact, IntegrityCheck.Evaluate(Stats(88200, 88200, 88200), 16).State);

    [Fact]
    public void SixteenBitTrackOnlyOnTheTwentyFourBitGridWasAttenuated()
    {
        // Phase 0 test 7: Amazon's volume at 50 % halves 16-bit samples onto the 24-bit grid.
        var verdict = IntegrityCheck.Evaluate(Stats(88200, 44000, 88200), 16);
        Assert.Equal(IntegrityState.Altered, verdict.State);
        Assert.Contains("volumen", verdict.Text);
    }

    [Fact]
    public void TwentyFourBitTrackOnItsGridIsIntact() =>
        Assert.Equal(IntegrityState.Intact, IntegrityCheck.Evaluate(Stats(88200, 350, 88200), 24).State);

    [Fact]
    public void ResampledAudioIsAltered() =>
        Assert.Equal(IntegrityState.Altered, IntegrityCheck.Evaluate(Stats(88200, 200, 5000), 24).State);

    [Fact]
    public void TooFewSamplesIsSilent() =>
        Assert.Equal(IntegrityState.Silent, IntegrityCheck.Evaluate(Stats(100, 100, 100), 16).State);

    [Fact]
    public void NoCaptureMeansNotVerifiable() =>
        Assert.Equal(IntegrityState.NotVerifiable, IntegrityCheck.Evaluate(Stats(0, 0, 0, capture: false), 16).State);

    [Fact]
    public void WithoutAnEqualizerTheCheckIsExactlyTheSame()
    {
        IntegrityStats[] cases = [Stats(88200, 88200, 88200), Stats(88200, 44000, 88200), Stats(88200, 200, 5000), Stats(100, 100, 100), Stats(0, 0, 0, capture: false)];
        foreach (var stats in cases)
            foreach (int bits in new[] { 0, 16, 24 })
                Assert.Equal(IntegrityCheck.Evaluate(stats, bits), IntegrityCheck.Evaluate(stats, bits, null, 44100));
    }

    [Fact]
    public void EqualizedAudioWithoutResamplingIsNotAProblem()
    {
        var verdict = IntegrityCheck.Evaluate(Stats(96000, 150, 4000, mixRate: 96000), 24, Equalizer, 96000);
        Assert.Equal(IntegrityState.Equalized, verdict.State);
        Assert.Contains("EasyEqualizerjk", verdict.Text);
        Assert.Contains("sin remuestreo", verdict.Text);
    }

    [Fact]
    public void ResamplingIsStillAlteredWithAnEqualizer()
    {
        // The song is 96 kHz but the DAC is at 44.1: Windows resamples, whatever the EQ does.
        var verdict = IntegrityCheck.Evaluate(Stats(88200, 150, 4000), 24, Equalizer, 96000);
        Assert.Equal(IntegrityState.Altered, verdict.State);
        Assert.Contains("remuestreo", verdict.Text);
    }

    [Fact]
    public void WithAnEqualizerUntouchedSamplesAreStillIntact() =>
        Assert.Equal(IntegrityState.Intact, IntegrityCheck.Evaluate(Stats(88200, 350, 88200), 24, Equalizer, 44100).State);

    [Fact]
    public void WithAnEqualizerAndAnUnknownSongRateTheChangeIsOnPurpose() =>
        Assert.Equal(IntegrityState.Equalized, IntegrityCheck.Evaluate(Stats(88200, 150, 4000), 0, Equalizer, 0).State);

    [Fact]
    public void WithAnEqualizerTheAudioCanBeCheckedUpToTheEqualizer()
    {
        // Every sample was on the 24-bit grid before the equalizer: the song reached it intact
        var input = new IntegrityStats(12800, 12000, 30, 12000, 0.5, 96000, true);
        var verdict = IntegrityCheck.Evaluate(Stats(96000, 150, 4000, mixRate: 96000), 24, Equalizer with { Input = input }, 96000);
        Assert.Equal(IntegrityState.Equalized, verdict.State);
        Assert.Contains("intacto hasta el EQ (24 bit)", verdict.Text);
        // A 16-bit song, on its grid
        var cd = new IntegrityStats(12800, 12000, 12000, 12000, 0.5, 44100, true);
        Assert.Contains("(16 bit)", IntegrityCheck.Evaluate(Stats(88200, 150, 4000), 16, Equalizer with { Input = cd }, 44100).Text);
    }

    [Fact]
    public void WithAnEqualizerAnAlterationBeforeItIsStillAProblem()
    {
        // Off the grid before the equalizer: Amazon's volume, resampling or another effect
        var input = new IntegrityStats(12800, 12000, 10, 900, 0.5, 96000, true);
        var verdict = IntegrityCheck.Evaluate(Stats(96000, 150, 4000, mixRate: 96000), 24, Equalizer with { Input = input }, 96000);
        Assert.Equal(IntegrityState.Altered, verdict.State);
        Assert.Contains("antes del EQ", verdict.Text);
        // A 16-bit song with more resolution before the equalizer: Amazon's volume below 100 %
        var louder = new IntegrityStats(12800, 12000, 500, 12000, 0.5, 44100, true);
        Assert.Contains("volumen", IntegrityCheck.Evaluate(Stats(88200, 150, 4000), 16, Equalizer with { Input = louder }, 44100).Text);
    }

    [Fact]
    public void WithAnEqualizerAndTooLittleInputTheRatesStillDecide()
    {
        var quiet = new IntegrityStats(12800, 300, 300, 300, 0.01, 96000, true);
        var verdict = IntegrityCheck.Evaluate(Stats(96000, 150, 4000, mixRate: 96000), 24, Equalizer with { Input = quiet }, 96000);
        Assert.Equal(IntegrityState.Equalized, verdict.State);
        Assert.DoesNotContain("intacto", verdict.Text);
    }

    [Fact]
    public void WithAnEqualizerSilenceAndExclusiveModeStayTheSame()
    {
        Assert.Equal(IntegrityState.Silent, IntegrityCheck.Evaluate(Stats(100, 0, 0), 24, Equalizer, 44100).State);
        Assert.Equal(IntegrityState.NotVerifiable, IntegrityCheck.Evaluate(Stats(0, 0, 0, capture: false), 24, Equalizer, 44100).State);
    }
}
