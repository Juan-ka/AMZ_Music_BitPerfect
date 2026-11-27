using AMZ_Music_BitPerfect.Core;

namespace AMZ_Music_BitPerfect.Tests;

public class IntegrityCheckTests
{
    private static IntegrityStats Stats(long nonZero, long on16, long on24, bool capture = true) =>
        new(Frames: 44100, NonZero: nonZero, On16Grid: on16, On24Grid: on24, Peak: 0.5, MixRate: 44100, CaptureAvailable: capture);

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
}
