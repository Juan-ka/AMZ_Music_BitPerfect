using AMZ_Music_BitPerfect.Core;

namespace AMZ_Music_BitPerfect.Tests;

public class TrackHistoryTests
{
    private static readonly DateTime Now = new(2026, 11, 27, 15, 0, 0);

    private static OrchestratorSnapshot Playing(string asin, string quality, string best = "", ReloadPhase reload = ReloadPhase.None, bool playing = true) =>
        new(asin, quality, AmazonQuality.FormatOf(quality), best.Length > 0 ? best : quality, AmazonQuality.FormatOf(best.Length > 0 ? best : quality),
            48000, playing, false, false, false, reload);

    [Fact]
    public void EachSongGetsOneEntryNewestFirst()
    {
        var h = new TrackHistory();
        h.Update(Playing("A", "HD44"), "Uno", "X", Now);
        h.Update(Playing("A", "HD44"), "Uno", "X", Now);
        h.Update(Playing("B", "UHD96"), "Dos", "Y", Now);
        Assert.Equal(["B", "A"], h.Items.Select(i => i.Asin));
        Assert.Equal("Dos", h.Items[0].Title);
    }

    [Fact]
    public void AReloadKeepsTheSameEntryAndEndsWithTheBetterVersion()
    {
        var h = new TrackHistory();
        h.Update(Playing("A", "UHD48", "UHD96"), "Uno", "X", Now);
        h.Update(Playing("A", "UHD48", "UHD96", ReloadPhase.RaisingDac), "Uno", "X", Now);
        h.Update(Playing("A", "UHD96") with { Reloaded = true }, "Uno", "X", Now);
        var entry = Assert.Single(h.Items);
        Assert.Equal("UHD96", entry.Quality);
        Assert.True(entry.Reloaded);
    }

    [Fact]
    public void TheSongAmazonGoesBackToDuringAReloadIsNotRecorded()
    {
        var h = new TrackHistory();
        h.Update(Playing("Z", "HD44"), "Cero", "X", Now);
        h.Update(Playing("A", "HD44", "UHD96", ReloadPhase.RaisingDac), "Uno", "X", Now);
        h.Update(Playing("Z", "HD44", reload: ReloadPhase.ReturningFromPrevious), "Cero", "X", Now);   // muted
        h.Update(Playing("A", "UHD96", reload: ReloadPhase.Settling), "Uno", "X", Now);
        Assert.Equal(["A", "Z"], h.Items.Select(i => i.Asin));
        Assert.Equal("UHD96", h.Items[0].Quality);
        Assert.True(h.Items[0].Reloaded);
        Assert.False(h.Items[1].Reloaded);
    }

    [Fact]
    public void TheTitleOfThePreviousSongIsNotCopiedToTheNewOne()
    {
        var h = new TrackHistory();
        h.Update(Playing("A", "HD44"), "Uno", "X", Now);
        h.Update(Playing("B", "UHD48"), "Uno", "X", Now);   // media controls not updated yet
        Assert.Equal("", h.Items[0].Title);
        h.Update(Playing("B", "UHD48"), "Dos", "Y", Now);
        Assert.Equal("Dos", h.Items[0].Title);
        Assert.Equal("Uno", h.Items[1].Title);
    }

    [Fact]
    public void NothingIsRecordedWhilePausedOrBeforeAmazonSaysWhatPlays()
    {
        var h = new TrackHistory();
        h.Update(Playing("A", "HD44", playing: false), "Uno", "X", Now);
        h.Update(Playing("B", ""), "Dos", "Y", Now);
        Assert.Empty(h.Items);
    }

    [Fact]
    public void AnAlterationSticksToTheSong()
    {
        var h = new TrackHistory();
        h.Update(Playing("A", "UHD96"), "Uno", "X", Now);
        h.Verify("A", TrackVerification.BitPerfect);
        Assert.Equal(TrackVerification.BitPerfect, h.Items[0].Verification);
        h.Verify("A", TrackVerification.Altered);
        h.Verify("A", TrackVerification.BitPerfect);
        Assert.Equal(TrackVerification.Altered, h.Items[0].Verification);
    }

    [Fact]
    public void ASongPlayedWithAnEqualizerKeepsItWhenItCannotBeCheckedForAMoment()
    {
        var h = new TrackHistory();
        h.Update(Playing("A", "UHD96"), "Uno", "X", Now);
        h.Verify("A", TrackVerification.Equalized);
        h.Verify("A", TrackVerification.NotVerifiable);
        Assert.Equal(TrackVerification.Equalized, h.Items[0].Verification);
        h.Verify("A", TrackVerification.Altered);
        h.Verify("A", TrackVerification.Equalized);
        Assert.Equal(TrackVerification.Altered, h.Items[0].Verification);
    }

    [Fact]
    public void AVerdictForAnotherSongIsIgnored()
    {
        var h = new TrackHistory();
        h.Update(Playing("A", "UHD96"), "Uno", "X", Now);
        h.Verify("B", TrackVerification.Altered);
        Assert.Equal(TrackVerification.Pending, h.Items[0].Verification);
    }

    [Fact]
    public void KeepsOnlyTheLastSongs()
    {
        var h = new TrackHistory();
        for (int i = 0; i < TrackHistory.Capacity + 5; i++) h.Update(Playing($"S{i}", "HD44"), $"T{i}", "X", Now);
        Assert.Equal(TrackHistory.Capacity, h.Items.Count);
        Assert.Equal($"S{TrackHistory.Capacity + 4}", h.Items[0].Asin);
    }
}
