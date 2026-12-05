using System.Diagnostics;
using AMZ_Music_BitPerfect.Core;

namespace AMZ_Music_BitPerfect.Windows.Audio;

/// <summary>
/// Reads what a compatible equalizer publishes (see <see cref="EasyEqualizerjkState"/>).
/// Only reads files: if there is nothing it recognises, the answer is "no equalizer"
/// and the app works exactly as without it.
/// </summary>
public static class EasyEqualizerjkReader
{
    public static ExternalEqualizer? Read(string endpointId, int dacRate)
    {
        try
        {
            if (EasyEqualizerjkState.FileNameFor(endpointId) is not { } name) return null;
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "EasyEqualizerjk", "live", name);
            if (!File.Exists(path)) return null;
            var first = EasyEqualizerjkState.Parse(ReadFile(path));
            if (first is null) return null;
            var state = EasyEqualizerjkState.Consistent(first, EasyEqualizerjkState.Parse(ReadFile(path)));
            return EasyEqualizerjkState.Applying(state, dacRate, IsRunning, DateTime.UtcNow.ToFileTimeUtc());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// The equalizer is using this output now: its mutex exists.
    /// </summary>
    public static bool DacInUse(string endpointId)
    {
        if (EasyEqualizerjkState.DacInUseMutexName(endpointId) is not { } name) return false;
        try
        {
            if (!Mutex.TryOpenExisting(name, out var mutex)) return false;
            mutex.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;   // it exists (e.g. created by an elevated process), it just cannot be opened
        }
        catch (Exception ex) when (ex is IOException or WaitHandleCannotBeOpenedException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// The text of a request to play through another output (see
    /// <see cref="PlayRequest"/>), or null when there is none.
    /// </summary>
    public static string? ReadRequest()
    {
        try
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "EasyEqualizerjk", PlayRequest.FileName);
            if (!File.Exists(path)) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > 64 * 1024) return null;
            using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static byte[] ReadFile(string path)
    {
        // The file may be open (mapped) by its writer: share everything.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var bytes = new byte[EasyEqualizerjkState.FileSize];
        int read = 0;
        while (read < bytes.Length)
        {
            int n = stream.Read(bytes, read, bytes.Length - read);
            if (n == 0) break;
            read += n;
        }
        return read == bytes.Length ? bytes : [];
    }

    /// <summary>The Windows audio engine that wrote the state is still the one running (same id and start time).</summary>
    private static bool IsRunning(uint processId, long processStart)
    {
        try
        {
            using var process = Process.GetProcessById((int)processId);
            long start = process.StartTime.ToUniversalTime().ToFileTimeUtc();
            return Math.Abs(start - processStart) < TimeSpan.TicksPerSecond;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return false;
        }
    }
}
