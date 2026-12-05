using AMZ_Music_BitPerfect.Core;

namespace AMZ_Music_BitPerfect.Tests;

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
        public bool Muted { get; private set; }
        public bool Previous() { Commands.Add("previous"); return true; }
        public bool Next() { Commands.Add("next"); return true; }
        public bool SetMuted(bool muted)
        {
            Commands.Add(muted ? "mute" : "unmute");
            Muted = muted;
            return true;
        }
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

    private CapabilityUpdated Capability(int rate) => new(_clock.Now, new AudioFormat(24, rate));

    /// <summary>Song Z plays (best version), then the user picks A, which Amazon prepared worse.</summary>
    private Orchestrator StartWithWorseSong(FakeDac dac, string playing = "HD44", string best = "UHD96")
    {
        var o = Create(dac);
        o.Handle(Track("Z", "1"));
        o.Handle(Attributes("HD44", "HD44"));
        o.Handle(Track("A", "2"));
        o.Handle(Attributes(playing, best));
        return o;
    }

    [Fact]
    public void ReloadIsSilentAndAtOnce()
    {
        var dac = new FakeDac(44100);
        var o = StartWithWorseSong(dac);         // A prepared at 44.1 although 24/96 exists

        // At once: Amazon muted and the DAC at its maximum so Amazon records it.
        Assert.Equal(["mute"], _player.Commands);
        Assert.Equal([192000], dac.Changes);
        o.Handle(Capability(192000));
        Assert.Equal(["mute", "previous"], _player.Commands);

        o.Handle(Track("Z", "3"));               // Previous goes to the song before (muted)…
        o.Handle(new TrackInitialized(_clock.Now, "Z"));
        Assert.Equal(["mute", "previous"], _player.Commands);           // Amazon would ignore Next yet
        o.Handle(new TrackInitialized(_clock.Now, "A"));                // A prepared again in the new queue
        Assert.Equal(["mute", "previous", "next"], _player.Commands);   // …and Next comes back

        o.Handle(Track("A", "4"));               // A again, from the start, in its best version
        o.Handle(Attributes("UHD96", "UHD96"));
        Assert.Equal([192000, 96000], dac.Changes);
        Assert.True(_player.Muted);              // still silent while Amazon reopens the DAC at 96
        o.Handle(new OutputOpened(_clock.Now, 96000, "flt"));
        Assert.Equal(["mute", "previous", "next", "unmute"], _player.Commands);
        Assert.Equal(ReloadPhase.None, o.Snapshot.Reload);
        Assert.True(o.Snapshot.Reloaded);
    }

    [Fact]
    public void WhenPreviousRestartsTheSameSongNoNextIsNeeded()
    {
        var dac = new FakeDac(44100);
        var o = Create(dac);
        o.Handle(Track("A", "1"));               // first song of the list: nothing before it
        o.Handle(Attributes("HD44", "UHD48"));
        o.Handle(Capability(192000));
        o.Handle(Track("A", "2"));
        o.Handle(Attributes("UHD48", "UHD48"));
        o.Handle(new OutputOpened(_clock.Now, 48000, "flt"));
        Assert.Equal(["mute", "previous", "unmute"], _player.Commands);
        Assert.Equal(48000, dac.CurrentRate);
    }

    [Fact]
    public void TheSoundComesBackEvenIfAmazonDoesNotLogTheNewOutput()
    {
        var dac = new FakeDac(44100);
        var o = StartWithWorseSong(dac);
        o.Handle(Capability(192000));
        o.Handle(Track("Z", "3"));
        o.Handle(new TrackInitialized(_clock.Now, "Z"));
        o.Handle(new TrackInitialized(_clock.Now, "A"));
        o.Handle(Track("A", "4"));
        o.Handle(Attributes("UHD96", "UHD96"));
        Wait(o, 1.4);
        Assert.True(_player.Muted);
        Wait(o, 0.2);
        Assert.False(_player.Muted);
    }

    [Fact]
    public void NoWaitWhenTheNewVersionHasTheMaximumRate()
    {
        var dac = new FakeDac(96000);
        var o = StartWithWorseSong(dac, "UHD96", "UHD192");
        o.Handle(Capability(192000));
        o.Handle(Track("A", "3"));
        o.Handle(Attributes("UHD192", "UHD192"));   // the DAC is already at 192: nothing to reopen
        Assert.Equal(["mute", "previous", "unmute"], _player.Commands);
    }

    [Fact]
    public void ReloadSendsPreviousEvenIfTheCapabilityLineIsMissing()
    {
        var dac = new FakeDac(44100);
        var o = StartWithWorseSong(dac, "HD44", "UHD48");
        Wait(o, 1.9);
        Assert.Equal(["mute"], _player.Commands);
        Wait(o, 0.2);
        Assert.Equal(["mute", "previous"], _player.Commands);
    }

    [Fact]
    public void PreviousAtOnceWhenAmazonAlreadySeesTheMaximum()
    {
        var dac = new FakeDac(192000);
        var o = Create(dac);
        o.Handle(Capability(192000));
        o.Handle(Track("A", "1"));
        o.Handle(Attributes("HD44", "UHD96"));   // prepared earlier, with the DAC lower
        Assert.Equal(["mute", "previous"], _player.Commands);
        Assert.Empty(dac.Changes);
    }

    [Fact]
    public void NextIsSentAnywayIfAmazonDoesNotSayTheSongIsReadyAgain()
    {
        var dac = new FakeDac(44100);
        var o = StartWithWorseSong(dac);
        o.Handle(Capability(192000));
        o.Handle(Track("Z", "3"));
        o.Handle(new TrackInitialized(_clock.Now, "Z"));
        o.Handle(new TrackInitialized(_clock.Now, "B"));   // another song of the queue
        Wait(o, 1.9);
        Assert.Equal(["mute", "previous"], _player.Commands);
        Wait(o, 0.2);
        Assert.Equal(["mute", "previous", "next"], _player.Commands);
    }

    [Fact]
    public void IgnoredNextIsRetriedThreeTimesThenGivesUpAndUnmutes()
    {
        var dac = new FakeDac(44100);
        var o = StartWithWorseSong(dac, "HD44", "UHD48");
        o.Handle(Capability(192000));
        o.Handle(Track("Z", "3"));
        o.Handle(new TrackInitialized(_clock.Now, "Z"));
        o.Handle(new TrackInitialized(_clock.Now, "A"));
        Wait(o, 6);
        Assert.Equal(["mute", "previous", "next", "next", "next", "unmute"], _player.Commands);
        Assert.Equal(ReloadPhase.None, o.Snapshot.Reload);
    }

    [Fact]
    public void AmazonIsNeverMutedLongerThanTheLimit()
    {
        var dac = new FakeDac(44100);
        var o = StartWithWorseSong(dac);
        // Amazon is slow at every step: no capability line (Previous after 2 s), the song
        // before shows up late, never reports that it is ready, and Next keeps being ignored.
        Wait(o, 2.9);
        o.Handle(Track("Z", "3"));
        Wait(o, 5.0);
        Assert.True(_player.Muted);              // 7.9 s
        Wait(o, 0.2);
        Assert.False(_player.Muted);             // 8 s at most
        Assert.Equal(ReloadPhase.None, o.Snapshot.Reload);
    }

    [Fact]
    public void UserChangingSongBeforePreviousCancelsAndUnmutes()
    {
        var dac = new FakeDac(44100);
        var o = StartWithWorseSong(dac);
        o.Handle(Track("C", "3"));               // the user picks another song at once
        Wait(o, 5);
        Assert.Equal(["mute", "unmute"], _player.Commands);
        Assert.Equal(ReloadPhase.None, o.Snapshot.Reload);
    }

    [Fact]
    public void AClickInAmazonDuringTheReloadCancelsIt()
    {
        var dac = new FakeDac(44100);
        var o = StartWithWorseSong(dac);
        o.Handle(Capability(192000));
        o.Handle(new UserCommand(_clock.Now, "StartPlayback"));   // the user picked a song
        o.Handle(Track("C", "3"));
        o.Handle(new TrackInitialized(_clock.Now, "C"));
        Wait(o, 5);
        Assert.Equal(["mute", "previous", "unmute"], _player.Commands);   // no Next behind the user's back
    }

    [Fact]
    public void TheAppsOwnCommandsAreNotTakenForClicks()
    {
        var dac = new FakeDac(44100);
        var o = StartWithWorseSong(dac);
        o.Handle(Capability(192000));
        o.Handle(new UserCommand(_clock.Now, "PlayPreviousTrack"));   // in case Amazon logs ours
        o.Handle(Track("Z", "3"));
        o.Handle(new TrackInitialized(_clock.Now, "Z"));
        o.Handle(new TrackInitialized(_clock.Now, "A"));
        o.Handle(new UserCommand(_clock.Now, "PlayNextTrack"));
        Assert.Equal(ReloadPhase.ReturningFromPrevious, o.Snapshot.Reload);
        Assert.Equal(["mute", "previous", "next"], _player.Commands);
    }

    [Fact]
    public void ASongIsReloadedAtMostOnce()
    {
        var dac = new FakeDac(44100);
        var o = Create(dac);
        o.Handle(Track("A", "1"));
        o.Handle(Attributes("HD44", "UHD96"));
        o.Handle(Capability(192000));
        o.Handle(Track("A", "2"));
        o.Handle(Attributes("HD44", "UHD96"));   // still the worse version
        Wait(o, 10);
        Assert.Equal(["mute", "previous", "unmute"], _player.Commands);
        Assert.Equal(44100, dac.CurrentRate);    // keeps what plays untouched
    }

    [Fact]
    public void ASongPickedAgainLaterGetsANewReload()
    {
        // Seen live: after reopening Amazon, the song reloaded minutes before came out
        // worse again and the app kept it, because it remembered the earlier reload.
        var dac = new FakeDac(44100);
        var o = Create(dac);
        o.Handle(Track("A", "1"));
        o.Handle(Attributes("HD44", "UHD96"));
        o.Handle(Capability(192000));
        o.Handle(Track("A", "2"));
        o.Handle(Attributes("UHD96", "UHD96"));
        o.Handle(new OutputOpened(_clock.Now, 96000, "flt"));
        Assert.Equal(["mute", "previous", "unmute"], _player.Commands);

        o.Handle(Track("Z", "3"));               // other songs play…
        o.Handle(Attributes("HD44", "HD44"));
        o.Handle(Track("A", "4"));               // …and A is picked again while the DAC is at 44.1
        o.Handle(Attributes("HD44", "UHD96"));
        Assert.Equal(["mute", "previous", "unmute", "mute"], _player.Commands);
        Assert.Equal(ReloadPhase.RaisingDac, o.Snapshot.Reload);
    }

    [Fact]
    public void LossyFastStartAfterTheReloadKeepsWaitingForTheLosslessVersion()
    {
        var dac = new FakeDac(44100);
        var o = Create(dac);
        o.Handle(Track("A", "1"));
        o.Handle(Attributes("HD44", "UHD96"));
        o.Handle(Capability(192000));
        o.Handle(Track("A", "2"));
        o.Handle(new AttributesUpdated(_clock.Now, "LOW", new AudioFormat(16, 48000), "UHD96", new AudioFormat(24, 96000)));
        Assert.True(_player.Muted);
        Assert.Equal(96000, dac.CurrentRate);    // ready for the lossless version
        o.Handle(Attributes("UHD96", "UHD96"));
        Assert.False(_player.Muted);             // no format change left to wait for
    }

    [Fact]
    public void StopGivesTheSoundBack()
    {
        var dac = new FakeDac(44100);
        var o = StartWithWorseSong(dac);
        o.Stop();
        Assert.Equal(["mute", "unmute"], _player.Commands);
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

    // ---- DAC in use by another app ------------------------------------------

    [Fact]
    public void WhileEasyEqualizerjkUsesTheDacItsRateIsLeftAlone()
    {
        var dac = new FakeDac(192000);
        var o = Create(dac);
        o.SetDacBusy("EasyEqualizerjk");          // another app uses the DAC
        o.Handle(Track("A", "1"));
        o.Handle(Attributes("UHD96", "UHD96"));
        Assert.Empty(dac.Changes);
        Assert.Contains(_activity, a => a.Contains("EasyEqualizerjk está usando el DAC"));

        o.SetDacBusy(null);                       // free again: the song's rate at once
        Assert.Equal([96000], dac.Changes);
    }

    [Fact]
    public void WhileEasyEqualizerjkUsesTheDacNoReloadStarts()
    {
        var dac = new FakeDac(44100);
        var o = Create(dac);
        o.SetDacBusy("EasyEqualizerjk");
        o.Handle(Track("Z", "1"));
        o.Handle(Attributes("HD44", "HD44"));
        o.Handle(Track("A", "2"));
        o.Handle(Attributes("HD44", "UHD96"));    // prepared worse than its best version
        Assert.Empty(_player.Commands);           // Amazon not muted, no Previous
        Assert.Empty(dac.Changes);

        o.SetDacBusy(null);                       // free again: now the reload
        Assert.Equal(["mute"], _player.Commands);
        Assert.Equal([192000], dac.Changes);
    }

    [Fact]
    public void AReloadInProgressStopsAndGivesTheSoundBackWhenEasyEqualizerjkTakesTheDac()
    {
        var dac = new FakeDac(44100);
        var o = StartWithWorseSong(dac);
        Assert.Equal(ReloadPhase.RaisingDac, o.Snapshot.Reload);
        o.SetDacBusy("EasyEqualizerjk");
        Assert.Equal(ReloadPhase.None, o.Snapshot.Reload);
        Assert.Equal(["mute", "unmute"], _player.Commands);
        Wait(o, 10);
        Assert.Equal([192000], dac.Changes);      // nothing else while it is in use
    }

    [Fact]
    public void PausedWhileEasyEqualizerjkUsesTheDacParksOnlyOnceItIsFree()
    {
        var dac = new FakeDac(192000);
        var o = Create(dac);
        o.Handle(Track("A", "1"));
        o.Handle(Attributes("HD44", "HD44"));
        o.SetPlaying(false);
        o.SetDacBusy("EasyEqualizerjk");
        Wait(o, 10);
        Assert.Equal([44100], dac.Changes);       // not parked while in use
        Assert.False(o.Snapshot.ParkedAtMax);

        o.SetDacBusy(null);
        Wait(o, 0.1);
        Assert.Equal([44100, 192000], dac.Changes);
    }

    [Fact]
    public void StartedWhileEasyEqualizerjkUsesTheDacWaitsForIt()
    {
        var dac = new FakeDac(44100);
        var o = new Orchestrator(dac, _player, _clock);
        o.Prime(Track("A", "1"));
        o.Prime(Attributes("UHD48", "UHD48"));
        o.SetPlaying(false);
        o.SetDacBusy("EasyEqualizerjk");
        o.Start();
        Assert.Empty(dac.Changes);
        Wait(o, 6);
        Assert.Empty(dac.Changes);

        o.SetDacBusy(null);
        Wait(o, 0.1);
        Assert.Equal([192000], dac.Changes);      // paused long enough: parked at once
    }

    [Fact]
    public void WithoutEasyEqualizerjkNothingChanges()
    {
        var dac = new FakeDac(192000);
        var o = Create(dac);
        o.SetDacBusy(null);                       // what the engine says every 100 ms without it
        o.Handle(Track("A", "1"));
        o.Handle(Attributes("UHD96", "UHD96"));
        Assert.Equal([96000], dac.Changes);
        Assert.DoesNotContain(_activity, a => a.Contains("EasyEqualizerjk") || a.Contains("libre"));
    }
}
