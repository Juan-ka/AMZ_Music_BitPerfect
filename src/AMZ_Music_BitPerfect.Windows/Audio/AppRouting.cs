using System.Runtime.InteropServices;
using AMZ_Music_BitPerfect.Windows.Interop;
using AMZ_Music_BitPerfect.Core;

namespace AMZ_Music_BitPerfect.Windows.Audio;

/// <summary>
/// Per-application default output, persisted by Windows per executable.
/// Amazon Music does not remember the output it was given, so the app routes
/// it here: Amazon's "Default" then means the DAC, whatever the Windows default is.
/// </summary>
public static class AppRouting
{
    private const string MmDevApiToken = @"\\?\SWD#MMDEVAPI#";
    private const string RenderInterface = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";

    private static IAudioPolicyConfigFactory Factory()
    {
        const string className = "Windows.Media.Internal.AudioPolicyConfig";
        Marshal.ThrowExceptionForHR(NativeMethods.WindowsCreateString(className, (uint)className.Length, out IntPtr name));
        try
        {
            var iid = typeof(IAudioPolicyConfigFactory).GUID;
            Marshal.ThrowExceptionForHR(NativeMethods.RoGetActivationFactory(name, ref iid, out IntPtr raw));
            try { return (IAudioPolicyConfigFactory)Marshal.GetObjectForIUnknown(raw); }
            finally { Marshal.Release(raw); }
        }
        finally { NativeMethods.WindowsDeleteString(name); }
    }

    /// <summary>The endpoint id the process's app is routed to, or null when it follows the Windows default.</summary>
    public static string? Get(uint processId)
    {
        int hr = Factory().GetPersistedDefaultAudioEndpoint(processId, EDataFlow.Render, ERole.Multimedia, out IntPtr value);
        try
        {
            if (hr != 0 || value == IntPtr.Zero) return null;
            IntPtr buffer = NativeMethods.WindowsGetStringRawBuffer(value, out uint length);
            var path = Marshal.PtrToStringUni(buffer, (int)length);
            return path.StartsWith(MmDevApiToken, StringComparison.OrdinalIgnoreCase) && path.EndsWith(RenderInterface, StringComparison.OrdinalIgnoreCase)
                ? path[MmDevApiToken.Length..^RenderInterface.Length]
                : null;
        }
        finally { if (value != IntPtr.Zero) NativeMethods.WindowsDeleteString(value); }
    }

    /// <summary>Routes the process's app to an endpoint (null: back to the Windows default). Returns an HRESULT.</summary>
    public static int Set(uint processId, string? endpointId)
    {
        var factory = Factory();
        IntPtr value = IntPtr.Zero;
        if (endpointId is not null)
        {
            var path = MmDevApiToken + endpointId + RenderInterface;
            Marshal.ThrowExceptionForHR(NativeMethods.WindowsCreateString(path, (uint)path.Length, out value));
        }
        try
        {
            int hr = factory.SetPersistedDefaultAudioEndpoint(processId, EDataFlow.Render, ERole.Multimedia, value);
            return hr != 0 ? hr : factory.SetPersistedDefaultAudioEndpoint(processId, EDataFlow.Render, ERole.Console, value);
        }
        finally { if (value != IntPtr.Zero) NativeMethods.WindowsDeleteString(value); }
    }

    /// <summary>
    /// Proves the undocumented layout on this very process (set, read back, clear)
    /// before anything touches Amazon. Windows only keeps a per-app output for a
    /// process that owns an audio session, so a silent stream is opened first.
    /// Returns null when it works, or why it does not.
    /// </summary>
    public static string? SelfTest(string endpointId)
    {
        if (AudioEndpoints.Device(endpointId) is not { } device) return L.T("el DAC no está conectado", "the DAC is not connected");
        IAudioClient? client = null;
        IntPtr mix = IntPtr.Zero;
        try
        {
            client = AudioEndpoints.Activate<IAudioClient>(device);
            client.GetMixFormat(out mix);
            client.Initialize(AudClntShareMode.Shared, 0, 10_000_000, 0, mix, IntPtr.Zero);
            uint self = (uint)Environment.ProcessId;
            int hr = Set(self, endpointId);
            if (hr != 0) return L.T($"Windows no aceptó la salida por aplicación (0x{hr:X8})", $"Windows did not accept the per-app output (0x{hr:X8})");
            var readBack = Get(self);
            Set(self, null);
            return string.Equals(readBack, endpointId, StringComparison.OrdinalIgnoreCase) ? null : L.T("la lectura de comprobación no coincide", "reading it back does not match");
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
        finally
        {
            if (mix != IntPtr.Zero) Marshal.FreeCoTaskMem(mix);
            if (client is not null) Marshal.ReleaseComObject(client);
        }
    }
}
