using System.Diagnostics;
using System.IO;

namespace AMZ_Music_BitPerfect.App;

/// <summary>
/// The app was called AmazonBitPerfect before it was published. On the first start
/// with the new name, its settings, activity log and "start with Windows" entry move
/// over, so nothing has to be set up again.
/// </summary>
internal static class FormerName
{
    private const string Name = "AmazonBitPerfect";

    /// <returns>What was moved, for the activity log (empty if nothing).</returns>
    public static IReadOnlyList<string> MoveOver()
    {
        var moved = new List<string>();
        var running = Process.GetProcessesByName(Name);
        bool stillRunning = running.Length > 0;
        foreach (var process in running) process.Dispose();
        if (stillRunning) return moved;   // the old version still writes there: next start

        if (Move(Environment.SpecialFolder.ApplicationData, AppSettings.Folder)) moved.Add("ajustes");
        if (Move(Environment.SpecialFolder.LocalApplicationData, Path.GetDirectoryName(ActivityLog.Folder)!)) moved.Add("registro de actividad");
        try
        {
            if (StartWithWindows.TakeOver(Name)) moved.Add("inicio con Windows");
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException) { }
        return moved;
    }

    private static bool Move(Environment.SpecialFolder root, string to)
    {
        var from = Path.Combine(Environment.GetFolderPath(root), Name);
        if (!Directory.Exists(from) || Directory.Exists(to)) return false;
        try
        {
            Directory.Move(from, to);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
