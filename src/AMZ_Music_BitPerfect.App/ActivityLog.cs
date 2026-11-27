using System.IO;
using System.Text;

namespace AMZ_Music_BitPerfect.App;

/// <summary>
/// Activity record: one file per day in %LOCALAPPDATA%\AMZ_Music_BitPerfect\registro,
/// plus the most recent lines in memory for the tray menu.
/// </summary>
public sealed class ActivityLog
{
    private const int RecentCount = 8;
    private readonly object _gate = new();
    private readonly Queue<string> _recent = new();

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AMZ_Music_BitPerfect", "registro");

    public string TodayFile => Path.Combine(Folder, $"actividad-{DateTime.Now:yyyy-MM-dd}.log");

    public IReadOnlyList<string> Recent
    {
        get { lock (_gate) return _recent.ToList(); }
    }

    public void Write(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        lock (_gate)
        {
            _recent.Enqueue(line);
            while (_recent.Count > RecentCount) _recent.Dequeue();
            try
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(TodayFile, line + Environment.NewLine, Encoding.UTF8);
            }
            catch (IOException)
            {
                // Logging must never take the app down.
            }
        }
    }
}
