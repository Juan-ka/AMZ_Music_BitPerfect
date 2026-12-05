using AMZ_Music_BitPerfect.Core;

namespace AMZ_Music_BitPerfect.Tests;

public class EqualizerPresenceTests
{
    private static readonly ExternalEqualizer Equalizer = new("EasyEqualizerjk", 19, 96000);
    private const long Audio = 96000;
    private const long Silence = 0;

    [Fact]
    public void ItIsSaidOnceWhenItStartsAndAgainIfTheFiltersChange()
    {
        var presence = new EqualizerPresence();
        Assert.Equal((EqualizerChange.Started, Equalizer), presence.Update(Equalizer, Audio));
        Assert.Equal(EqualizerChange.None, presence.Update(Equalizer, Audio).Change);
        Assert.Equal(EqualizerChange.None, presence.Update(Equalizer with { SampleRate = 44100 }, Audio).Change);
        var more = Equalizer with { Filters = 20 };
        Assert.Equal((EqualizerChange.Started, more), presence.Update(more, Audio));
    }

    [Fact]
    public void ASecondWithoutItAfterTheDacChangesRateIsNotNews()
    {
        // Resuming from a pause: the DAC goes from 192 to 96 kHz and, for a second, the
        // equalizer's state still says 192 kHz.
        var presence = new EqualizerPresence();
        presence.Update(Equalizer, Audio);
        Assert.Equal(EqualizerChange.None, presence.Update(null, Audio).Change);
        Assert.Equal(EqualizerChange.None, presence.Update(Equalizer, Audio).Change);   // and no "started" again
    }

    [Fact]
    public void ItStopsAfterAFewSecondsInARowWithAudio()
    {
        var presence = new EqualizerPresence();
        presence.Update(Equalizer, Audio);
        for (int i = 1; i < EqualizerPresence.SecondsToStop; i++)
            Assert.Equal(EqualizerChange.None, presence.Update(null, Audio).Change);
        Assert.Equal((EqualizerChange.Stopped, Equalizer), presence.Update(null, Audio));
        Assert.Equal(EqualizerChange.None, presence.Update(null, Audio).Change);    // said once
        Assert.Equal((EqualizerChange.Started, Equalizer), presence.Update(Equalizer, Audio));
    }

    [Fact]
    public void WithNothingPlayingWindowsStopsItAndThatIsNoNews()
    {
        var presence = new EqualizerPresence();
        presence.Update(Equalizer, Audio);
        for (int i = 0; i < 10; i++)
            Assert.Equal(EqualizerChange.None, presence.Update(null, Silence).Change);
        Assert.Equal(EqualizerChange.None, presence.Update(Equalizer, Audio).Change);
    }

    [Fact]
    public void OnlySecondsInARowCount()
    {
        // Two short gaps separated by silence do not add up to a stop
        var presence = new EqualizerPresence();
        presence.Update(Equalizer, Audio);
        presence.Update(null, Audio);
        presence.Update(null, Audio);
        presence.Update(null, Silence);
        Assert.Equal(EqualizerChange.None, presence.Update(null, Audio).Change);
        Assert.Equal(EqualizerChange.None, presence.Update(null, Audio).Change);
        Assert.Equal(EqualizerChange.Stopped, presence.Update(null, Audio).Change);
    }

    [Fact]
    public void WithoutEasyEqualizerjkNothingIsEverSaid()
    {
        var presence = new EqualizerPresence();
        for (int i = 0; i < 10; i++)
            Assert.Equal(EqualizerChange.None, presence.Update(null, i % 2 == 0 ? Audio : Silence).Change);
    }

    [Fact]
    public void AnotherDacStartsAgain()
    {
        var presence = new EqualizerPresence();
        presence.Update(Equalizer, Audio);
        presence.Reset();
        Assert.Equal(EqualizerChange.Started, presence.Update(Equalizer, Audio).Change);
    }
}
