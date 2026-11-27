using System.ComponentModel;
using System.Diagnostics;

namespace AMZ_Music_BitPerfect.Windows.Audio;

/// <summary>
/// The "Windows Audio" service (Audiosrv). Seen once: its engine stopped and no
/// app could play until it was restarted. Restarting needs administrator rights,
/// so Windows asks the user first (UAC). Call from the UI thread.
/// </summary>
public static class WindowsAudioService
{
    /// <summary>Starts the restart; false if the user declined the administrator prompt or it failed.</summary>
    public static bool Restart()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -NonInteractive -WindowStyle Hidden -Command \"Restart-Service -Name Audiosrv -Force\"",
                Verb = "runas",
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            return process is not null;
        }
        catch (Win32Exception)
        {
            return false;   // the user said no to the administrator prompt
        }
    }
}
