using System.Diagnostics;
using AMZ_Music_BitPerfect.Core;
using AMZ_Music_BitPerfect.Windows.Audio;
using AMZ_Music_BitPerfect.Windows.Interop;

namespace AMZ_Music_BitPerfect.Windows.Amazon;

/// <summary>
/// Sends media commands to Amazon Music's window (WM_APPCOMMAND), the same as
/// the keyboard's media keys but aimed at Amazon only. Proven in Phase 0.
/// Mutes Amazon during a reload through its Windows audio session; a marker file
/// remembers it, so that if the app closes mid-reload the sound is given back later.
/// </summary>
public sealed class AmazonCommands : IPlayerControl
{
    private const uint WmAppCommand = 0x0319;
    private const int NextTrack = 11;
    private const int PreviousTrack = 12;

    private static readonly string MutedMarker = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AMZ_Music_BitPerfect", "amazon-silenciado");

    public bool Previous() => Send(PreviousTrack);
    public bool Next() => Send(NextTrack);

    /// <summary>True while the app has Amazon muted for a reload.</summary>
    public bool MutedByUs { get; private set; }

    public bool SetMuted(bool muted)
    {
        int sessions;
        try { sessions = AudioSessions.SetAmazonMuted(muted); }
        catch (Exception) { sessions = 0; }
        MutedByUs = muted && sessions > 0;
        try
        {
            if (MutedByUs)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(MutedMarker)!);
                File.WriteAllText(MutedMarker, DateTime.Now.ToString("O"));
            }
            else if (!muted && sessions > 0)
                File.Delete(MutedMarker);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return sessions > 0;
    }

    /// <summary>
    /// If the app closed while Amazon was muted for a reload, unmutes it. Keeps trying
    /// (call it regularly) until Amazon has an audio session to unmute. True when done now.
    /// </summary>
    public bool RestoreIfInterrupted()
    {
        if (MutedByUs || !File.Exists(MutedMarker)) return false;
        return SetMuted(false);
    }

    public static bool IsRunning => Process.GetProcessesByName("Amazon Music").Length > 0;

    private static bool Send(int command)
    {
        var process = Process.GetProcessesByName("Amazon Music").FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero);
        if (process is null) return false;
        NativeMethods.SendMessage(process.MainWindowHandle, WmAppCommand, process.MainWindowHandle, (IntPtr)(command << 16));
        return true;
    }
}
