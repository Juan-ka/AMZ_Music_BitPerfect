using System.Runtime.InteropServices;
using AMZ_Music_BitPerfect.Core;
using AMZ_Music_BitPerfect.Windows.Interop;

namespace AMZ_Music_BitPerfect.Windows.Audio;

public enum AudioFailure
{
    None,
    /// <summary>The Windows audio engine stopped: only restarting the "Windows Audio" service helps.</summary>
    AudioServiceStopped,
    /// <summary>The DAC's capture cannot be opened for another reason.</summary>
    CannotOpen,
}

/// <summary>
/// Captures the shared-mode mix sent to the DAC (WASAPI loopback) and counts
/// how many samples sit exactly on the 16-bit and 24-bit grids. Untouched
/// audio is always on its grid; resampling, volume or effects push it off.
/// Nothing is stored: the samples are only counted in memory.
/// </summary>
public sealed class IntegrityMonitor : IDisposable
{
    private const uint LoopbackFlag = 0x00020000;
    private const uint SilentFlag = 0x2;

    // Float residue below half a 24-bit step becomes exactly 0 at the DAC.
    private const double BelowHalfStep = 1.0 / 16777216.0;

    // Amazon's and Windows' arithmetic leaves residue far below a step (seen:
    // under 0.0001 of a 24-bit step); the conversion for the DAC rounds it away.
    private const double ResidueTolerance = 0.001;

    private readonly string _endpointId;
    private readonly Thread _thread;
    private readonly object _gate = new();
    private volatile bool _stop;
    private long _frames, _nonZero, _on16, _on24;
    private double _peak;
    private int _rate;
    private DateTime _lastInUse = DateTime.MinValue;

    private const int InvalidHandle = unchecked((int)0x80070006);   // E_HANDLE
    private int _failingHr;
    private DateTime _failingSince = DateTime.MaxValue;

    /// <summary>
    /// Set when the capture cannot even be opened for a while for a reason other
    /// than another app holding the DAC. E_HANDLE on every device means the
    /// Windows audio engine (audiodg) stopped: seen once in Phase 1; only a
    /// restart of the "Windows Audio" service fixed it.
    /// </summary>
    public string? Failure => FailureKind switch
    {
        AudioFailure.AudioServiceStopped => L.T("El audio de Windows no responde: ninguna app puede sonar. Reinicia el servicio «Audio de Windows» (o el PC)",
            "Windows audio is not responding: no app can play. Restart the “Windows Audio” service (or the PC)"),
        AudioFailure.CannotOpen => L.T($"No consigo abrir el audio del DAC (0x{FailingHr:X8})", $"Cannot open the DAC's audio (0x{FailingHr:X8})"),
        _ => null,
    };

    private int FailingHr
    {
        get { lock (_gate) return _failingHr; }
    }

    /// <summary>Why the capture cannot be opened, or <see cref="AudioFailure.None"/>.</summary>
    public AudioFailure FailureKind
    {
        get
        {
            lock (_gate)
            {
                if (_failingHr == 0 || DateTime.Now - _failingSince < TimeSpan.FromSeconds(3)) return AudioFailure.None;
                return _failingHr == InvalidHandle ? AudioFailure.AudioServiceStopped : AudioFailure.CannotOpen;
            }
        }
    }

    public IntegrityMonitor(string endpointId)
    {
        _endpointId = endpointId;
        _thread = new Thread(Run) { IsBackground = true, Name = "Verificación" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    /// <summary>Statistics since the previous call.</summary>
    public IntegrityStats Take()
    {
        lock (_gate)
        {
            bool available = DateTime.Now - _lastInUse > TimeSpan.FromSeconds(2);
            var stats = new IntegrityStats(_frames, _nonZero, _on16, _on24, _peak, _rate, available);
            _frames = _nonZero = _on16 = _on24 = 0;
            _peak = 0;
            return stats;
        }
    }

    public void Dispose()
    {
        _stop = true;
        _thread.Join(1000);
    }

    private void Run()
    {
        while (!_stop)
        {
            try
            {
                Capture();
            }
            catch (COMException ex)
            {
                // The DAC format changed (stream invalidated), the DAC was unplugged,
                // or an app holds it in exclusive mode: try again shortly.
                lock (_gate)
                {
                    if (ex.HResult == AudioErrors.DeviceInUse)
                        _lastInUse = DateTime.Now;
                    else if (ex.HResult != _failingHr)
                    {
                        _failingHr = ex.HResult;
                        _failingSince = DateTime.Now;
                    }
                }
                Thread.Sleep(250);
            }
            catch (Exception)
            {
                Thread.Sleep(1000);
            }
        }
    }

    private void Capture()
    {
        if (AudioEndpoints.Device(_endpointId) is not { } device)
        {
            Thread.Sleep(1000);
            return;
        }
        var client = AudioEndpoints.Activate<IAudioClient>(device);
        client.GetMixFormat(out IntPtr mix);
        IAudioCaptureClient? capture = null;
        try
        {
            int channels = Marshal.ReadInt16(mix, 2);
            int rate = Marshal.ReadInt32(mix, 4);
            int bits = Marshal.ReadInt16(mix, 14);
            client.Initialize(AudClntShareMode.Shared, LoopbackFlag, 10_000_000, 0, mix, IntPtr.Zero);
            var iid = typeof(IAudioCaptureClient).GUID;
            client.GetService(ref iid, out object service);
            capture = (IAudioCaptureClient)service;
            client.Start();
            lock (_gate)
            {
                _rate = rate;
                _failingHr = 0;   // capture open: Windows audio works
                _failingSince = DateTime.MaxValue;
            }

            var buffer = Array.Empty<float>();
            while (!_stop)
            {
                Thread.Sleep(10);
                capture.GetNextPacketSize(out uint packet);
                while (packet > 0)
                {
                    capture.GetBuffer(out IntPtr data, out uint frames, out uint flags, out _, out _);
                    int count = (int)frames * channels;
                    if ((flags & SilentFlag) == 0 && count > 0 && bits == 32)
                    {
                        if (buffer.Length < count) buffer = new float[count];
                        Marshal.Copy(data, buffer, 0, count);
                        Count(buffer.AsSpan(0, count));
                    }
                    lock (_gate) _frames += frames;
                    capture.ReleaseBuffer(frames);
                    capture.GetNextPacketSize(out packet);
                }
            }
            client.Stop();
        }
        finally
        {
            if (capture is not null) Marshal.ReleaseComObject(capture);
            Marshal.FreeCoTaskMem(mix);
            Marshal.ReleaseComObject(client);
        }
    }

    private void Count(ReadOnlySpan<float> samples)
    {
        double peak = 0;
        long nonZero = 0, on16 = 0, on24 = 0;
        foreach (float sample in samples)
        {
            double magnitude = Math.Abs(sample);
            if (magnitude > peak) peak = magnitude;
            if (magnitude < BelowHalfStep) continue;
            nonZero++;
            if (OnGrid(sample * 32768.0)) on16++;
            if (OnGrid(sample * 8388608.0)) on24++;
        }
        lock (_gate)
        {
            if (peak > _peak) _peak = peak;
            _nonZero += nonZero;
            _on16 += on16;
            _on24 += on24;
        }
    }

    private static bool OnGrid(double scaled) => Math.Abs(scaled - Math.Round(scaled)) < ResidueTolerance;
}
