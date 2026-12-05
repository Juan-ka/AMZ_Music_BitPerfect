using System.Runtime.InteropServices;
using AMZ_Music_BitPerfect.Core;
using AMZ_Music_BitPerfect.Windows.Interop;

namespace AMZ_Music_BitPerfect.Windows.Audio;

/// <summary>
/// Changes the DAC's default (shared-mode) format, which Amazon follows in
/// shared mode. Learns which PCM layouts the DAC accepts while it is free:
/// DACs differ (the Chord takes packed 24-bit, the OPPO HA-1 24-in-32).
/// </summary>
public sealed class DacController : IDacControl
{
    // Amazon's catalogue tops out at 24/192.
    private static readonly int[] AmazonRates = [192000, 176400, 96000, 88200, 48000, 44100];

    private readonly Dictionary<int, WaveFormatExtensible> _layouts = new();

    public DacController(AudioEndpoint endpoint)
    {
        Endpoint = endpoint;
        LearnLayouts();
    }

    public AudioEndpoint Endpoint { get; }

    public bool IsPresent => AudioEndpoints.Device(Endpoint.Id) is not null;

    public int MaxRate => AmazonRates.FirstOrDefault(r => _layouts.ContainsKey(r), 44100);

    /// <summary>True once the accepted layouts are known (the DAC was free at least once).</summary>
    public bool LayoutsKnown => _layouts.Count > 0;

    public int CurrentRate => Device() is { } device && AudioEndpoints.DefaultFormat(device) is { } f ? f.Rate : 0;

    public (int ValidBits, int ContainerBits, int Rate)? CurrentFormat =>
        Device() is { } device ? AudioEndpoints.DefaultFormat(device) : null;

    public (float Level, bool Muted)? WindowsVolume =>
        Device() is { } device ? AudioEndpoints.Volume(device) : null;

    /// <summary>Windows' volume for the DAC to 100 % and unmuted: the only setting that leaves the samples untouched.</summary>
    public bool SetWindowsVolumeFull()
    {
        if (Device() is not { } device) return false;
        AudioEndpoints.SetVolume(device, 1.0f);
        return true;
    }

    public string? SetRate(int rate)
    {
        if (Device() is not { } device) return L.T("el DAC no está conectado", "the DAC is not connected");
        if (!LayoutsKnown) LearnLayouts();
        if (!_layouts.TryGetValue(rate, out var endpointFormat))
        {
            // Unknown (the DAC was busy when we asked): reuse the container of its
            // current default format, which the DAC accepted when it was set.
            if (AudioEndpoints.DefaultFormat(device) is not { ContainerBits: 24 or 32 } current) return L.T($"el DAC no acepta {rate} Hz a 24 bit", $"the DAC does not accept {rate} Hz at 24 bit");
            endpointFormat = WaveFormatExtensible.Pcm(rate, current.ContainerBits, 24);
        }
        var mixFormat = WaveFormatExtensible.Float32(rate);
        int size = Marshal.SizeOf<WaveFormatExtensible>();
        IntPtr endpointPointer = Marshal.AllocHGlobal(size), mixPointer = Marshal.AllocHGlobal(size);
        var policy = (IPolicyConfig)new PolicyConfigClient();
        try
        {
            Marshal.StructureToPtr(endpointFormat, endpointPointer, false);
            Marshal.StructureToPtr(mixFormat, mixPointer, false);
            int hr = policy.SetDeviceFormat(Endpoint.Id, endpointPointer, mixPointer);
            return hr == 0 ? null : L.T($"Windows rechazó el formato (0x{hr:X8})", $"Windows rejected the format (0x{hr:X8})");
        }
        finally
        {
            Marshal.FreeHGlobal(endpointPointer);
            Marshal.FreeHGlobal(mixPointer);
            Marshal.ReleaseComObject(policy);
        }
    }

    private IMMDevice? Device() => AudioEndpoints.Device(Endpoint.Id);

    /// <summary>For each Amazon rate, the first 24-bit layout the DAC accepts in exclusive mode.</summary>
    private void LearnLayouts()
    {
        if (Device() is not { } device) return;
        foreach (int rate in AmazonRates)
        {
            foreach (int container in new[] { 32, 24 })
            {
                var candidate = WaveFormatExtensible.Pcm(rate, container, 24);
                int hr = AudioEndpoints.QueryExclusive(device, candidate);
                if (hr == AudioErrors.DeviceInUse) { _layouts.Clear(); return; }   // busy: learn later
                if (hr == 0) { _layouts[rate] = candidate; break; }
            }
        }
    }
}
