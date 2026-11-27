using System.Runtime.InteropServices;
using AMZ_Music_BitPerfect.Windows.Interop;

namespace AMZ_Music_BitPerfect.Windows.Audio;

/// <summary>An active output device.</summary>
public sealed record AudioEndpoint(string Id, string Name);

/// <summary>Helpers over the Core Audio device API.</summary>
public static class AudioEndpoints
{
    private const uint DeviceStateActive = 0x1;
    private const uint ClsCtxAll = 0x17;

    internal static IMMDeviceEnumerator Enumerator() => (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();

    public static IReadOnlyList<AudioEndpoint> Outputs()
    {
        var list = new List<AudioEndpoint>();
        Enumerator().EnumAudioEndpoints(EDataFlow.Render, DeviceStateActive, out var collection);
        collection.GetCount(out uint count);
        for (uint i = 0; i < count; i++)
        {
            collection.Item(i, out var device);
            device.GetId(out string id);
            list.Add(new AudioEndpoint(id, FriendlyName(device) ?? id));
        }
        return list;
    }

    public static AudioEndpoint? WindowsDefault()
    {
        try
        {
            Enumerator().GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Multimedia, out var device);
            device.GetId(out string id);
            return new AudioEndpoint(id, FriendlyName(device) ?? id);
        }
        catch (COMException)
        {
            return null;   // no output device at all
        }
    }

    /// <summary>Makes the endpoint the Windows default for every role.</summary>
    public static bool SetWindowsDefault(string endpointId)
    {
        var policy = (IPolicyConfig)new PolicyConfigClient();
        try
        {
            return new[] { ERole.Console, ERole.Multimedia, ERole.Communications }
                .All(role => policy.SetDefaultEndpoint(endpointId, role) == 0);
        }
        finally { Marshal.ReleaseComObject(policy); }
    }

    internal static IMMDevice? Device(string id)
    {
        try
        {
            Enumerator().GetDevice(id, out var device);
            device.GetState(out uint state);
            return state == DeviceStateActive ? device : null;
        }
        catch (COMException)
        {
            return null;
        }
    }

    internal static T Activate<T>(IMMDevice device) where T : class
    {
        var iid = typeof(T).GUID;
        device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out object instance);
        return (T)instance;
    }

    internal static string? FriendlyName(IMMDevice device)
    {
        var key = AudioKeys.FriendlyName;
        device.OpenPropertyStore(0, out var store);
        store.GetValue(ref key, out var value);
        try { return value.VarType == 31 ? Marshal.PtrToStringUni(value.Pointer) : null; }
        finally { NativeMethods.PropVariantClear(ref value); }
    }

    /// <summary>The endpoint's default (shared-mode) format: valid bits, container bits and rate.</summary>
    internal static (int ValidBits, int ContainerBits, int Rate)? DefaultFormat(IMMDevice device)
    {
        var key = AudioKeys.DeviceFormat;
        device.OpenPropertyStore(0, out var store);
        store.GetValue(ref key, out var value);
        try
        {
            if (value.VarType != 65 || value.BlobSize < 18) return null;
            int rate = Marshal.ReadInt32(value.BlobData, 4);
            int container = Marshal.ReadInt16(value.BlobData, 14);
            ushort tag = (ushort)Marshal.ReadInt16(value.BlobData, 0);
            int valid = tag == 0xFFFE && value.BlobSize >= 40 ? Marshal.ReadInt16(value.BlobData, 18) : container;
            return (valid, container, rate);
        }
        finally { NativeMethods.PropVariantClear(ref value); }
    }

    /// <summary>Raw HRESULT of an exclusive-mode format query (0 = accepted).</summary>
    internal static int QueryExclusive(IMMDevice device, WaveFormatExtensible format)
    {
        var client = Activate<IAudioClient>(device);
        IntPtr pointer = Marshal.AllocHGlobal(Marshal.SizeOf<WaveFormatExtensible>());
        try
        {
            Marshal.StructureToPtr(format, pointer, false);
            return client.IsFormatSupported(AudClntShareMode.Exclusive, pointer, IntPtr.Zero);
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
            Marshal.ReleaseComObject(client);
        }
    }

    /// <summary>Sets Windows' volume for the endpoint (scalar 0–1) and unmutes it.</summary>
    internal static void SetVolume(IMMDevice device, float level)
    {
        var volume = Activate<IAudioEndpointVolume>(device);
        try
        {
            volume.SetMasterVolumeLevelScalar(level, IntPtr.Zero);
            volume.SetMute(false, IntPtr.Zero);
        }
        finally { Marshal.ReleaseComObject(volume); }
    }

    /// <summary>Windows' volume for the endpoint (scalar 0–1) and mute.</summary>
    internal static (float Level, bool Muted) Volume(IMMDevice device)
    {
        var volume = Activate<IAudioEndpointVolume>(device);
        try
        {
            volume.GetMasterVolumeLevelScalar(out float level);
            volume.GetMute(out bool muted);
            return (level, muted);
        }
        finally { Marshal.ReleaseComObject(volume); }
    }
}
