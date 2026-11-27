using System.Text;
using AMZ_Music_BitPerfect.Core;

namespace AMZ_Music_BitPerfect.Windows.Amazon;

/// <summary>
/// Follows AmazonMusic.log, reading only what was appended. The log exists only
/// while Amazon Music runs: on exit Amazon renames it, on start it creates a new one.
/// </summary>
public sealed class AmazonLogWatcher
{
    private string? _path;
    private DateTime _createdUtc;
    private long _offset;
    private string _partial = "";

    public bool LogFound => _path is not null && File.Exists(_path);

    public static string? Locate()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var packages = Path.Combine(local, "Packages");
        if (Directory.Exists(packages))
        {
            foreach (var dir in Directory.EnumerateDirectories(packages, "AmazonMobileLLC.AmazonMusic_*"))
            {
                var candidate = Path.Combine(dir, "LocalCache", "Local", "Amazon Music", "Logs", "AmazonMusic.log");
                if (File.Exists(candidate)) return candidate;
            }
        }
        var classic = Path.Combine(local, "Amazon Music", "Logs", "AmazonMusic.log");
        return File.Exists(classic) ? classic : null;
    }

    /// <summary>
    /// Everything already in the log, timed by each line's own stamp, to rebuild
    /// the state before the app started. Later calls to <see cref="ReadNew"/> continue from here.
    /// </summary>
    public List<AmazonEvent> ReadExisting()
    {
        _path = Locate();
        if (_path is null) return [];
        _createdUtc = File.GetCreationTimeUtc(_path);
        _offset = 0;
        _partial = "";
        var events = new List<AmazonEvent>();
        foreach (var line in ReadLines())
            if (AmazonLogParser.Parse(line, AmazonLogParser.Timestamp(line) ?? DateTime.Now) is { } e)
                events.Add(e);
        return events;
    }

    /// <summary>Events appended since the last call, timed now (lines are read every ~100 ms).</summary>
    public List<AmazonEvent> ReadNew()
    {
        var current = Locate();
        if (current is null) { _path = null; return []; }   // Amazon closed
        var created = File.GetCreationTimeUtc(current);
        if (current != _path || created != _createdUtc)
        {
            // Amazon restarted: a new log from the beginning, all of it new.
            _path = current;
            _createdUtc = created;
            _offset = 0;
            _partial = "";
        }
        var now = DateTime.Now;
        var events = new List<AmazonEvent>();
        foreach (var line in ReadLines())
            if (AmazonLogParser.Parse(line, now) is { } e)
                events.Add(e);
        return events;
    }

    private List<string> ReadLines()
    {
        var lines = new List<string>();
        if (_path is null) return lines;
        try
        {
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length < _offset) { _offset = 0; _partial = ""; }
            if (stream.Length == _offset) return lines;
            stream.Seek(_offset, SeekOrigin.Begin);
            var bytes = new byte[stream.Length - _offset];
            int total = 0, read;
            while (total < bytes.Length && (read = stream.Read(bytes, total, bytes.Length - total)) > 0) total += read;
            _offset += total;
            var parts = (_partial + Encoding.UTF8.GetString(bytes, 0, total)).Split('\n');
            _partial = parts[^1];
            for (int i = 0; i < parts.Length - 1; i++) lines.Add(parts[i].TrimEnd('\r'));
        }
        catch (IOException)
        {
            // Being renamed as Amazon closes: try again on the next call.
        }
        return lines;
    }
}
