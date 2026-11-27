using System.Diagnostics;
using AmazonBitPerfect.Core;
using AmazonBitPerfect.Windows.Interop;

namespace AmazonBitPerfect.Windows.Amazon;

/// <summary>
/// Sends media commands to Amazon Music's window (WM_APPCOMMAND), the same as
/// the keyboard's media keys but aimed at Amazon only. Proven in Phase 0.
/// </summary>
public sealed class AmazonCommands : IPlayerControl
{
    private const uint WmAppCommand = 0x0319;
    private const int NextTrack = 11;
    private const int PreviousTrack = 12;

    public bool Previous() => Send(PreviousTrack);
    public bool Next() => Send(NextTrack);

    public static bool IsRunning => Process.GetProcessesByName("Amazon Music").Length > 0;

    private static bool Send(int command)
    {
        var process = Process.GetProcessesByName("Amazon Music").FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero);
        if (process is null) return false;
        NativeMethods.SendMessage(process.MainWindowHandle, WmAppCommand, process.MainWindowHandle, (IntPtr)(command << 16));
        return true;
    }
}
