namespace AMZ_Music_BitPerfect.Core;

public enum TrackVerification
{
    /// <summary>Not checked yet (too short, still starting, or paused).</summary>
    Pending,
    BitPerfect,
    /// <summary>The samples reached the DAC altered at some point while it played.</summary>
    Altered,
    /// <summary>Could not be checked (an app had the DAC in exclusive mode).</summary>
    NotVerifiable,
    /// <summary>Played with an equalizer on the DAC and no resampling.</summary>
    Equalized,
}

/// <summary>One song as it played: what Amazon sent, the best version, and the check.</summary>
public sealed record TrackRecord(
    string Asin,
    string Title,
    string Artist,
    string Quality,
    AudioFormat Playing,
    string BestQuality,
    AudioFormat Best,
    bool Reloaded,
    TrackVerification Verification,
    DateTime StartedAt);

/// <summary>The last songs played, newest first, for the panel.</summary>
public sealed class TrackHistory
{
    public const int Capacity = 20;

    private readonly List<TrackRecord> _items = [];

    public IReadOnlyList<TrackRecord> Items => _items.ToList();

    /// <summary>Changes every time the list changes, to know when to redraw.</summary>
    public int Version { get; private set; }

    /// <summary>
    /// Called regularly with what plays now. The same song keeps its entry (also
    /// across a reload, which restarts it); another song starts a new one.
    /// </summary>
    public void Update(OrchestratorSnapshot s, string title, string artist, DateTime now)
    {
        if (!s.AmazonPlaying || s.Asin.Length == 0 || s.PlayingQuality.Length == 0) return;
        // During a reload Amazon goes back to the song before for a moment, muted: not listened to.
        if (s.Reload is ReloadPhase.WaitingRestart or ReloadPhase.ReturningFromPrevious) return;

        if (_items.Count > 0 && _items[0].Asin.Equals(s.Asin, StringComparison.OrdinalIgnoreCase))
        {
            var current = _items[0];
            bool usable = title.Length > 0 && !IsStale(_items.Count > 1 ? _items[1] : null, title, artist);
            var updated = current with
            {
                Title = usable ? title : current.Title,
                Artist = usable ? artist : current.Artist,
                Quality = s.PlayingQuality,
                Playing = s.Playing,
                BestQuality = s.BestQuality,
                Best = s.Best,
                Reloaded = current.Reloaded || s.Reloaded || s.Reload != ReloadPhase.None,
            };
            if (updated != current)
            {
                _items[0] = updated;
                Version++;
            }
            return;
        }

        // Windows' media controls can still show the previous song for a moment.
        bool stale = IsStale(_items.Count > 0 ? _items[0] : null, title, artist);
        _items.Insert(0, new TrackRecord(
            s.Asin, stale ? "" : title, stale ? "" : artist,
            s.PlayingQuality, s.Playing, s.BestQuality, s.Best,
            s.Reloaded || s.Reload != ReloadPhase.None, TrackVerification.Pending, now));
        if (_items.Count > Capacity) _items.RemoveAt(_items.Count - 1);
        Version++;
    }

    /// <summary>
    /// Records the check of the song playing now. An alteration sticks: the entry
    /// says something went wrong even if the song was intact before or after.
    /// </summary>
    public void Verify(string asin, TrackVerification verification)
    {
        if (_items.Count == 0 || !_items[0].Asin.Equals(asin, StringComparison.OrdinalIgnoreCase)) return;
        var current = _items[0];
        if (current.Verification == TrackVerification.Altered || current.Verification == verification) return;
        if (verification == TrackVerification.NotVerifiable && current.Verification is TrackVerification.BitPerfect or TrackVerification.Equalized) return;
        _items[0] = current with { Verification = verification };
        Version++;
    }

    private static bool IsStale(TrackRecord? previous, string title, string artist) =>
        previous is not null && title.Length > 0 && previous.Title == title && previous.Artist == artist;
}
