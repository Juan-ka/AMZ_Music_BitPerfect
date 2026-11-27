namespace AMZ_Music_BitPerfect.Core;

/// <summary>Something Amazon Music wrote to its log.</summary>
public abstract record AmazonEvent(DateTime Time);

/// <summary>A song starts playing. Each playback, including a restart of the same song, has its own instance.</summary>
public sealed record TrackStarted(DateTime Time, string Asin, string Instance) : AmazonEvent(Time)
{
    public string Key => $"{Asin}:{Instance}";
}

/// <summary>
/// What is being decoded right now and the best version of the current song.
/// <see cref="Quality"/> is authoritative for what plays (it can be a lossy
/// fast-start quality such as LOW for the first seconds after a resume).
/// </summary>
public sealed record AttributesUpdated(DateTime Time, string Quality, AudioFormat Playing, string BestQuality, AudioFormat Best) : AmazonEvent(Time)
{
    public bool IsKnown => Quality.Length > 0 && !Quality.Equals("UNKNOWN", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Amazon (re)opened its audio output. "flt" means shared mode, "s32" exclusive mode.</summary>
public sealed record OutputOpened(DateTime Time, int Rate, string SampleFormat) : AmazonEvent(Time)
{
    public bool Exclusive => SampleFormat.Equals("s32", StringComparison.OrdinalIgnoreCase);
}

/// <summary>The device capability Amazon will use when it next prepares a queue.</summary>
public sealed record CapabilityUpdated(DateTime Time, AudioFormat Capability) : AmazonEvent(Time);

/// <summary>Amazon's own "Exclusive mode" switch.</summary>
public sealed record ExclusiveModeChanged(DateTime Time, bool Enabled) : AmazonEvent(Time);

/// <summary>One of the qualities Amazon offers for a song (an init segment it downloaded).</summary>
public sealed record QualityOffered(DateTime Time, string Asin, string Quality) : AmazonEvent(Time);

/// <summary>The fragment Amazon is downloading for a playback, with its quality.</summary>
public sealed record FragmentRequested(DateTime Time, string Asin, string Instance, string Quality) : AmazonEvent(Time);

/// <summary>A song is prepared and ready to play.</summary>
public sealed record TrackInitialized(DateTime Time, string Asin) : AmazonEvent(Time);

/// <summary>Amazon's report when a playback ends: average bitrate and duration actually played.</summary>
public sealed record TrackPlayed(DateTime Time, string Asin, int Bitrate, int Milliseconds) : AmazonEvent(Time);

/// <summary>Windows invalidated Amazon's audio stream (usually because the DAC format changed).</summary>
public sealed record OutputInvalidated(DateTime Time) : AmazonEvent(Time);

/// <summary>
/// A playback command from Amazon's own interface (a click): StartPlayback, PlayNextTrack,
/// PlayPreviousTrack or PausePlayback. The app's commands (WM_APPCOMMAND) do not appear this way.
/// </summary>
public sealed record UserCommand(DateTime Time, string Name) : AmazonEvent(Time);
