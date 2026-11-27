using AmazonBitPerfect.Core;

namespace AmazonBitPerfect.Tests;

public class OrchestratorTests
{
    private sealed class FakeDac(int currentRate, int maxRate = 192000) : IDacControl
    {
        public List<int> Changes { get; } = [];
        public int CurrentRate { get; private set; } = currentRate;
        public int MaxRate { get; } = maxRate;

        public string? SetRate(int rate)
        {
            Changes.Add(rate);
            CurrentRate = rate;
            return null;
        }
    }

    private sealed class FakePlayer : IPlayerControl
    {
        public List<string> Commands { get; } = [];
        public bool Previous() { Commands.Add("previous"); return true; }
        public bool Next() { Commands.Add("next"); return true; }
    }

    private sealed class FakeClock : IClock
    {
        public DateTime Now { get; set; } = new(2026, 11, 27, 12, 0, 0);
        public void Advance(double seconds) => Now = Now.AddSeconds(seconds);
    }

    private readonly FakeClock _clock = new();
    private readonly FakePlayer _player = new();
    private readonly List<string> _activity = [];

    private Orchestrator Create(FakeDac dac, OrchestratorSettings? settings = null)
    {
        var o = new Orchestrator(dac, _player, _clock, settings);
        o.Activity += _activity.Add;
        o.SetPlaying(true);
        return o;
    }

    private TrackStarted Track(string asin, string instance) => new(_clock.Now, asin, instance);

    private AttributesUpdated Attributes(string quality, string best) =>
        new(_clock.Now, quality, AmazonQuality.FormatOf(quality), best, AmazonQuality.FormatOf(best));

    /// <summary>Runs ticks for a while, as the engine does every 100 ms.</summary>
    private void Wait(Orchestrator o, double seconds)
    {
        int steps = (int)Math.Round(seconds * 10);   // integer steps: no floating-point drift
        for (int i = 0; i < steps; i++)
        {
            _clock.Advance(0.1);
            o.Tick();
        }
    }

    [Fact]
    public void SwitchesTheDacToTheRateOfWhatPlays()
    {
        var dac = new FakeDac(192000);
        var o = Create(dac);
        o.Handle(Track("A", "1"));
        Assert.Empty(dac.Changes);   // nothing until Amazon says what it decodes
        o.Handle(Attributes("UHD96", "UHD96"));
        Assert.Equal([96000], dac.Changes);
        Assert.Empty(_player.Commands);
    }

    [Fact]
    public void RepeatedAttributesDoNotSwitchAgain()
    {
        var dac = new FakeDac(192000);
        var o = Create(dac);
        o.Handle(Track("A", "1"));
        o.Handle(Attributes("HD44", "HD44"));
        o.Handle(Attributes("HD44", "HD44"));
        Assert.Equal([44100], dac.Changes);
    }

    [Fact]
    public void ReloadRestartsTheSongAtTheDacMaximum()
    {
        var dac = new FakeDac(44100);
        var o = Create(dac);
        o.Handle(Track("A", "1"));
        o.Handle(Attributes("HD44", "UHD96"));   // prepared at 44.1 although 24/96 exists

        Assert.Empty(dac.Changes);              // meanwhile it already plays untouched at 44.1
        Wait(o, 4.0);
        Assert.Empty(_player.Commands);         // too early: Previous would go to the song before

        Wait(o, 0.6);
        Assert.Equal([192000], dac.Changes);    // raised so Amazon records the maximum
        o.Handle(new CapabilityUpdated(_clock.Now, new AudioFormat(24, 192000)));
        Assert.Equal(["previous"], _player.Commands);

        o.Handle(Track("A", "2"));              // the same song restarts
        o.Handle(Attributes("UHD96", "UHD96"));
        Assert.Equal([192000, 96000], dac.Changes);
        Assert.Equal(["previous"], _player.Commands);
    }

    [Fact]
    public void ReloadSendsPreviousEvenIfTheCapabilityLineIsMissing()
    {
        var dac = new FakeDac(44100);
        var o = Create(dac);
        o.Handle(Track("A", "1"));
        o.Handle(Attributes("HD44", "UHD48"));
        Wait(o, 4.6 + 2.1);
        Assert.Equal(["previous"], _player.Commands);
    }

    [Fact]
    public void WhenPreviousGoesBackItReturnsWithNextOnceTheSongIsReady()
    {
        var dac = new FakeDac(44100);
        var o = Create(dac);
        o.Handle(Track("Z", "1"));
        o.Handle(Attributes("HD44", "HD44"));
        o.Handle(Track("A", "2"));
        o.Handle(Attributes("HD44", "UHD48"));
        Wait(o, 4.6);
        o.Handle(new CapabilityUpdated(_clock.Now, new AudioFormat(24, 192000)));

        o.Handle(Track("Z", "3"));               // Previous went to the song before
        Assert.Equal(["previous"], _player.Commands);
        o.Handle(new TrackInitialized(_clock.Now, "Z"));
        Assert.Equal(["previous", "next"], _player.Commands);

        o.Handle(Track("A", "4"));
        o.Handle(Attributes("UHD48", "UHD48"));
        Assert.Equal(48000, dac.CurrentRate);
        Assert.Equal(["previous", "next"], _player.Commands);
    }

    [Fact]
    public void IgnoredNextIsRetriedThreeTimesThenGivesUp()
    {
        var dac = new FakeDac(44100);
        var o = Create(dac);
        o.Handle(Track("Z", "1"));
        o.Handle(Attributes("HD44", "HD44"));
        o.Handle(Track("A", "2"));
        o.Handle(Attributes("HD44", "UHD48"));
        Wait(o, 4.6);
        o.Handle(new CapabilityUpdated(_clock.Now, new AudioFormat(24, 192000)));
        o.Handle(Track("Z", "3"));
        o.Handle(new TrackInitialized(_clock.Now, "Z"));
        Wait(o, 6);
        Assert.Equal(["previous", "next", "next", "next"], _player.Commands);
        Assert.Equal(ReloadPhase.None, o.Snapshot.Reload);
    }

    [Fact]
    public void UserChangingTrackWhileWaitingCancelsTheReload()
    {
        var dac = new FakeDac(44100);
        var o = Create(dac);
        o.Handle(Track("A", "1"));
        o.Handle(Attributes("HD44", "UHD96"));
        Wait(o, 2);
        o.Handle(Track("C", "2"));               // the user picks another song
        Wait(o, 5);
        Assert.Empty(_player.Commands);
        Assert.Equal(ReloadPhase.None, o.Snapshot.Reload);
    }

    [Fact]
    public void UserActionRightAfterPreviousIsNotMistakenForGoingBack()
    {
        var dac = new FakeDac(44100);
        var o = Create(dac);
        o.Handle(Track("Z", "1"));
        o.Handle(Attributes("HD44", "HD44"));
        o.Handle(Track("A", "2"));
        o.Handle(Attributes("HD44", "UHD48"));
        Wait(o, 4.6);
        o.Handle(new CapabilityUpdated(_clock.Now, new AudioFormat(24, 192000)));

        o.Handle(Track("C", "3"));               // neither A nor the song before: the user clicked
        o.Handle(new TrackInitialized(_clock.Now, "C"));
        Wait(o, 5);
        Assert.Equal(["previous"], _player.Commands);   // no Next sent behind the user's back
    }

    [Fact]
    public void ASongIsRestartedAtMostOnce()
    {
        var dac = new FakeDac(44100);
        var o = Create(dac);
        o.Handle(Track("A", "1"));
        o.Handle(Attributes("HD44", "UHD96"));
        Wait(o, 4.6);
        o.Handle(new CapabilityUpdated(_clock.Now, new AudioFormat(24, 192000)));
        o.Handle(Track("A", "2"));
        o.Handle(Attributes("HD44", "UHD96"));   // still the worse version
        Wait(o, 10);
        Assert.Equal(["previous"], _player.Commands);
        Assert.Equal(44100, dac.CurrentRate);    // keeps what plays untouched
    }

    [Fact]
    public void WithReloadDisabledItKeepsWhatPlaysUntouched()
    {
        var dac = new FakeDac(192000);
        var o = Create(dac, new OrchestratorSettings { ReloadEnabled = false });
        o.Handle(Track("A", "1"));
        o.Handle(Attributes("HD44", "UHD96"));
        Wait(o, 10);
        Assert.Equal([44100], dac.Changes);
        Assert.Empty(_player.Commands);
    }

    [Fact]
    public void NoReloadWhenTheBestVersionIsBeyondTheDac()
    {
        var dac = new FakeDac(96000, maxRate: 96000);
        var o = Create(dac);
        o.Handle(Track("A", "1"));
        o.Handle(Attributes("UHD96", "UHD192"));
        Wait(o, 10);
        Assert.Empty(_player.Commands);
        Assert.Equal(96000, dac.CurrentRate);
    }

    [Fact]
    public void LossyFastStartAimsAtTheBestLosslessVersion()
    {
        var dac = new FakeDac(192000);
        var o = Create(dac);
        o.Handle(Track("A", "1"));
        o.Handle(new AttributesUpdated(_clock.Now, "LOW", new AudioFormat(16, 48000), "HD44", new AudioFormat(16, 44100)));
        Assert.Equal([44100], dac.Changes);
        Assert.Empty(_player.Commands);
    }

    [Fact]
    public void PausedParksAtMaximumAndResumeRestoresTheSongRate()
    {
        var dac = new FakeDac(192000);
        var o = Create(dac);
        o.Handle(Track("A", "1"));
        o.Handle(Attributes("HD44", "HD44"));
        Assert.Equal(44100, dac.CurrentRate);

        o.SetPlaying(false);
        Wait(o, 4.9);
        Assert.Equal(44100, dac.CurrentRate);
        Wait(o, 0.2);
        Assert.Equal(192000, dac.CurrentRate);

        // Amazon reopens at the maximum and logs its attributes again: stay parked.
        o.Handle(new CapabilityUpdated(_clock.Now, new AudioFormat(24, 192000)));
        o.Handle(Attributes("HD44", "HD44"));
        Assert.Equal(192000, dac.CurrentRate);

        o.SetPlaying(true);
        Assert.Equal(44100, dac.CurrentRate);
    }

    [Fact]
    public void NewMusicChosenWhilePausedUsesItsRate()
    {
        var dac = new FakeDac(44100);
        var o = Create(dac);
        o.Handle(Track("A", "1"));
        o.Handle(Attributes("HD44", "HD44"));
        o.SetPlaying(false);
        Wait(o, 6);
        Assert.Equal(192000, dac.CurrentRate);

        o.Handle(Track("B", "2"));               // chosen while parked: queue built at the maximum
        o.Handle(Attributes("UHD96", "UHD96"));
        o.SetPlaying(true);
        Assert.Equal(96000, dac.CurrentRate);
        Assert.Empty(_player.Commands);
    }

    [Fact]
    public void PrimingRebuildsStateWithoutActingUntilStart()
    {
        var dac = new FakeDac(192000);
        var o = Create(dac);
        o.Prime(Track("A", "1"));
        o.Prime(Attributes("UHD48", "UHD48"));
        Assert.Empty(dac.Changes);
        o.Start();
        Assert.Equal([48000], dac.Changes);
    }

    [Fact]
    public void StartedWhileAmazonIsPausedParksAtMaximumNotAtTheSongRate()
    {
        var dac = new FakeDac(44100);
        var o = new Orchestrator(dac, _player, _clock);
        o.Prime(Track("A", "1"));
        o.Prime(Attributes("UHD48", "UHD48"));
        o.SetPlaying(false);
        o.Start();
        Assert.Equal([192000], dac.Changes);

        Wait(o, 6);
        o.Handle(Attributes("UHD48", "UHD48"));   // Amazon reopens at the maximum: stay parked
        Assert.Equal(192000, dac.CurrentRate);

        o.SetPlaying(true);
        Assert.Equal(48000, dac.CurrentRate);
    }

    [Fact]
    public void WithParkingDisabledStartWhilePausedUsesTheSongRate()
    {
        var dac = new FakeDac(192000);
        var o = new Orchestrator(dac, _player, _clock, new OrchestratorSettings { ParkAtMaxWhenIdle = false });
        o.Prime(Track("A", "1"));
        o.Prime(Attributes("UHD48", "UHD48"));
        o.SetPlaying(false);
        o.Start();
        Wait(o, 6);
        Assert.Equal([48000], dac.Changes);
    }

    [Fact]
    public void QuickPauseAndResumeRestoresTheSongRateIfSomethingMovedTheDac()
    {
        var dac = new FakeDac(192000);
        var o = Create(dac);
        o.Handle(Track("A", "1"));
        o.Handle(Attributes("UHD96", "UHD96"));
        o.SetPlaying(false);
        Wait(o, 2);                               // shorter than the idle delay
        dac.SetRate(44100);                       // e.g. another app or Windows changed it
        o.SetPlaying(true);
        Assert.Equal(96000, dac.CurrentRate);
    }

    [Fact]
    public void ExclusiveModeIsReported()
    {
        var o = Create(new FakeDac(44100));
        o.Handle(new ExclusiveModeChanged(_clock.Now, true));
        Assert.True(o.Snapshot.ExclusiveMode);
        Assert.Contains(_activity, a => a.Contains("exclusivo"));
    }
}
