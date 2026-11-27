using System.Globalization;
using System.Text.RegularExpressions;

namespace AMZ_Music_BitPerfect.Core;

/// <summary>
/// Turns one line of AmazonMusic.log into an <see cref="AmazonEvent"/>, or null.
/// The formats were taken from Amazon Music for Windows 9.5.2 (Phase 0).
/// </summary>
public static partial class AmazonLogParser
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"^(?<d>\d{6}):(?<t>\d{6})", Options)]
    private static partial Regex Stamp();

    [GeneratedRegex(@"new track playing\s*:\s*asin://(?<asin>[A-Z0-9]+):(?<inst>\d+)", Options)]
    private static partial Regex NewTrack();

    [GeneratedRegex(@"UpdateAudioAttributes\s*:\s*audioQuality\s*=\s*(?<q>\w+)\s*,\s*bestAvailableAudioQuality\s*=\s*(?<bq>\w+)\s*,\s*bestAvailableBitDepth\s*=\s*(?<bb>\d+)\s*,\s*bestAvailableSampleRate\s*=\s*(?<br>\d+)\s*,\s*bitDepth\s*=\s*(?<b>\d+).*?sampleRate\s*=\s*(?<r>\d+)", Options)]
    private static partial Regex Attributes();

    [GeneratedRegex(@"The audio output format is .*?sample_rate=(?<r>\d+)\s+sample_format=(?<f>\w+)", Options)]
    private static partial Regex OutputFormat();

    [GeneratedRegex(@"Device capability updated:\s*maxBitDepth:\s*(?<b>\d+),\s*maxSampleRate:\s*(?<r>\d+)", Options)]
    private static partial Regex Capability();

    [GeneratedRegex(@"setExclusiveMode\((?<m>[01])\)", Options)]
    private static partial Regex Exclusive();

    [GeneratedRegex(@"Dash fragment successfully received:\s*<Track:\s*asin://(?<asin>[A-Z0-9]+):\d+:.*?FragmentIndex:\s*4294967295,\s*AudioQuality:\s*(?<q>\w+)", Options)]
    private static partial Regex InitSegment();

    [GeneratedRegex(@"Fetching fragment:\s*<Track:\s*asin://(?<asin>[A-Z0-9]+):(?<inst>\d+):.*?AudioQuality:\s*(?<q>\w+)", Options)]
    private static partial Regex Fetching();

    [GeneratedRegex(@"Track Initialization Succeeded:\s*track\s+asin://(?<asin>[A-Z0-9]+)", Options)]
    private static partial Regex Initialized();

    [GeneratedRegex(@"Track asin://(?<asin>[A-Z0-9]+) has been played at bitrate (?<br>\d+) for (?<ms>\d+)", Options)]
    private static partial Regex Played();

    [GeneratedRegex(@"AUDCLNT_E_(DEVICE|RESOURCES)_INVALIDATED", Options)]
    private static partial Regex Invalidated();

    [GeneratedRegex(@"Command: Executing command:\s+(?<c>StartPlayback|PlayNextTrack|PlayPreviousTrack|PausePlayback)\b", Options)]
    private static partial Regex Command();

    /// <summary>The UTC stamp Amazon puts at the start of each line (to the second), converted to local time.</summary>
    public static DateTime? Timestamp(string line)
    {
        var m = Stamp().Match(line);
        return m.Success && DateTime.TryParseExact(m.Groups["d"].Value + m.Groups["t"].Value, "yyMMddHHmmss",
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc)
            ? utc.ToLocalTime()
            : null;
    }

    /// <param name="line">One log line.</param>
    /// <param name="time">When the event happened (the watcher passes the read time for live lines).</param>
    public static AmazonEvent? Parse(string line, DateTime time)
    {
        Match m;
        if ((m = NewTrack().Match(line)).Success)
            return new TrackStarted(time, Upper(m, "asin"), m.Groups["inst"].Value);
        if ((m = Attributes().Match(line)).Success)
            return new AttributesUpdated(time,
                Upper(m, "q"), new AudioFormat(Int(m, "b"), Int(m, "r")),
                Upper(m, "bq"), new AudioFormat(Int(m, "bb"), Int(m, "br")));
        if ((m = OutputFormat().Match(line)).Success)
            return new OutputOpened(time, Int(m, "r"), m.Groups["f"].Value);
        if ((m = Capability().Match(line)).Success)
            return new CapabilityUpdated(time, new AudioFormat(Int(m, "b"), Int(m, "r")));
        if ((m = Exclusive().Match(line)).Success)
            return new ExclusiveModeChanged(time, m.Groups["m"].Value == "1");
        if ((m = InitSegment().Match(line)).Success)
            return new QualityOffered(time, Upper(m, "asin"), Upper(m, "q"));
        if ((m = Fetching().Match(line)).Success)
            return new FragmentRequested(time, Upper(m, "asin"), m.Groups["inst"].Value, Upper(m, "q"));
        if ((m = Initialized().Match(line)).Success)
            return new TrackInitialized(time, Upper(m, "asin"));
        if ((m = Played().Match(line)).Success)
            return new TrackPlayed(time, Upper(m, "asin"), Int(m, "br"), Int(m, "ms"));
        if (Invalidated().IsMatch(line))
            return new OutputInvalidated(time);
        if ((m = Command().Match(line)).Success)
            return new UserCommand(time, m.Groups["c"].Value);
        return null;
    }

    private static string Upper(Match m, string group) => m.Groups[group].Value.ToUpperInvariant();
    private static int Int(Match m, string group) => int.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture);
}
