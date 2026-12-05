using System.Diagnostics;
using System.Runtime.InteropServices;
using AMZ_Music_BitPerfect.Windows.Interop;
using AMZ_Music_BitPerfect.Core;

namespace AMZ_Music_BitPerfect.Windows.Audio;

/// <summary>An app's audio session on an output device.</summary>
public sealed record AudioSession(string EndpointId, uint ProcessId, string ProcessName, bool Active, float Volume, bool Muted);

public static class AudioSessions
{
    public const string AmazonProcess = "Amazon Music";

    public static IReadOnlyList<AudioSession> On(AudioEndpoint endpoint)
    {
        var result = new List<AudioSession>();
        if (AudioEndpoints.Device(endpoint.Id) is not { } device) return result;
        var manager = AudioEndpoints.Activate<IAudioSessionManager2>(device);
        try
        {
            manager.GetSessionEnumerator(out var sessions);
            sessions.GetCount(out int count);
            for (int i = 0; i < count; i++)
            {
                sessions.GetSession(i, out object raw);
                try
                {
                    var control = (IAudioSessionControl2)raw;
                    control.GetProcessId(out uint pid);
                    control.GetState(out int state);
                    var volume = (ISimpleAudioVolume)raw;
                    volume.GetMasterVolume(out float level);
                    volume.GetMute(out bool muted);
                    result.Add(new AudioSession(endpoint.Id, pid, ProcessName(pid), state == 1, level, muted));
                }
                finally { Marshal.ReleaseComObject(raw); }
            }
            Marshal.ReleaseComObject(sessions);
        }
        finally { Marshal.ReleaseComObject(manager); }
        return result;
    }

    /// <summary>Sets the volume (0–1) of Amazon Music's sessions on the endpoint and unmutes them. Returns how many.</summary>
    public static int SetAmazonVolume(AudioEndpoint endpoint, float level) => ForEachAmazonSession(endpoint, volume =>
    {
        volume.SetMasterVolume(level, IntPtr.Zero);
        volume.SetMute(false, IntPtr.Zero);
    });

    /// <summary>Mutes or unmutes Amazon Music on every output device (its volume is left as it is). Returns how many sessions.</summary>
    public static int SetAmazonMuted(bool muted) =>
        AudioEndpoints.Outputs().Sum(endpoint =>
        {
            try { return ForEachAmazonSession(endpoint, volume => volume.SetMute(muted, IntPtr.Zero)); }
            catch (COMException) { return 0; }   // device being reconfigured
        });

    private static int ForEachAmazonSession(AudioEndpoint endpoint, Action<ISimpleAudioVolume> action)
    {
        int changed = 0;
        if (AudioEndpoints.Device(endpoint.Id) is not { } device) return 0;
        var manager = AudioEndpoints.Activate<IAudioSessionManager2>(device);
        try
        {
            manager.GetSessionEnumerator(out var sessions);
            sessions.GetCount(out int count);
            for (int i = 0; i < count; i++)
            {
                sessions.GetSession(i, out object raw);
                try
                {
                    ((IAudioSessionControl2)raw).GetProcessId(out uint pid);
                    if (!ProcessName(pid).Equals(AmazonProcess, StringComparison.OrdinalIgnoreCase)) continue;
                    action((ISimpleAudioVolume)raw);
                    changed++;
                }
                finally { Marshal.ReleaseComObject(raw); }
            }
            Marshal.ReleaseComObject(sessions);
        }
        finally { Marshal.ReleaseComObject(manager); }
        return changed;
    }

    /// <summary>Amazon Music's sessions on every output device.</summary>
    public static IReadOnlyList<AudioSession> Amazon() =>
        AudioEndpoints.Outputs().SelectMany(e => SafeOn(e)).Where(IsAmazon).ToList();

    public static bool IsAmazon(AudioSession s) => s.ProcessName.Equals(AmazonProcess, StringComparison.OrdinalIgnoreCase);

    /// <summary>A process id of Amazon Music that owns an audio session, else of its main window.</summary>
    public static uint? AmazonProcessId()
    {
        var session = Amazon().FirstOrDefault();
        if (session is not null) return session.ProcessId;
        var process = Process.GetProcessesByName(AmazonProcess).FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero);
        return process is null ? null : (uint)process.Id;
    }

    private static IReadOnlyList<AudioSession> SafeOn(AudioEndpoint endpoint)
    {
        try { return On(endpoint); }
        catch (COMException) { return []; }   // device being reconfigured
    }

    private static string ProcessName(uint pid)
    {
        if (pid == 0) return L.T("(sonidos del sistema)", "(system sounds)");
        try { return Process.GetProcessById((int)pid).ProcessName; }
        catch { return $"pid {pid}"; }
    }
}
