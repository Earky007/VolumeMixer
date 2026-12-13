using System.Runtime.InteropServices;

namespace VolumeMixer.Audio;

// Nedokumentované rozhraní, které používá i Windows pro přepnutí výchozího zařízení.
[ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPolicyConfig
{
    [PreserveSig] int GetMixFormat(IntPtr a, IntPtr b);
    [PreserveSig] int GetDeviceFormat(IntPtr a, int b, IntPtr c);
    [PreserveSig] int ResetDeviceFormat(IntPtr a);
    [PreserveSig] int SetDeviceFormat(IntPtr a, IntPtr b, IntPtr c);
    [PreserveSig] int GetProcessingPeriod(IntPtr a, int b, IntPtr c, IntPtr d);
    [PreserveSig] int SetProcessingPeriod(IntPtr a, IntPtr b);
    [PreserveSig] int GetShareMode(IntPtr a, IntPtr b);
    [PreserveSig] int SetShareMode(IntPtr a, IntPtr b);
    [PreserveSig] int GetPropertyValue(IntPtr a, int b, IntPtr c, IntPtr d);
    [PreserveSig] int SetPropertyValue(IntPtr a, int b, IntPtr c, IntPtr d);
    [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);
    [PreserveSig] int SetEndpointVisibility(IntPtr a, int b);
}

[ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
class PolicyConfigClient { }

public static class DefaultDevice
{
    public static string? LastError { get; private set; }

    public static bool Set(string deviceId)
    {
        IPolicyConfig? pc = null;
        try
        {
            pc = (IPolicyConfig)new PolicyConfigClient();
            foreach (int role in new[] { 0, 1, 2 })   // console, multimedia, communications
            {
                int hr = pc.SetDefaultEndpoint(deviceId, role);
                if (hr != 0)
                {
                    LastError = $"Nastavení výchozího zařízení selhalo: 0x{hr:X8}";
                    return false;
                }
            }
            return true;
        }
        catch (Exception ex)
        {
            LastError = "Nastavení výchozího zařízení selhalo: " + ex.Message;
            return false;
        }
        finally
        {
            if (pc != null) Marshal.ReleaseComObject(pc);
        }
    }
}
