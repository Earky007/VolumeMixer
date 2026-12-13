using System.Runtime.InteropServices;

namespace VolumeMixer.Audio;

/// <summary>
/// Nastavení výstupního/vstupního zařízení pro konkrétní aplikaci.
/// Používá NEDOKUMENTOVANÉ rozhraní Windows (stejné jako Nastavení → Mixér hlasitosti).
/// Volá se přes ručně procházenou vtable, protože .NET 8 nepodporuje IInspectable/HSTRING v klasickém COM interopu.
/// Rozložení vtable může být jiné v různých buildech Windows – viz zdroják EarTrumpet
/// (AudioPolicyConfigFactory*). Při chybě vrací false/null a aplikace běží dál.
/// </summary>
internal static unsafe class AudioPolicy
{
    const string ClassName = "Windows.Media.Internal.AudioPolicyConfig";
    const string RenderSuffix = "{e6327cad-dcec-4949-ae8a-991e976a79d2}";
    const string CaptureSuffix = "{2eef81be-33fa-4800-9670-1cd474972c3f}";

    // IUnknown (3) + IInspectable (3) = 6 metod, pak 19 "nepoužitých" metod, pak Set/Get
    const int SetSlot = 6 + 19;
    const int GetSlot = SetSlot + 1;

    static readonly Guid[] Iids =
    {
        new("ab3d4648-e242-459f-b02f-541c70306324"),   // Windows 10 21H2+ (build >= 21390), Windows 11
        new("2a59116d-6c4f-45e0-a74f-707e3fef9258"),   // starší buildy
    };

    [DllImport("combase.dll")]
    static extern int RoGetActivationFactory(IntPtr classId, ref Guid iid, out IntPtr factory);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    static extern int WindowsCreateString(string src, int length, out IntPtr hstring);
    [DllImport("combase.dll")]
    static extern int WindowsDeleteString(IntPtr hstring);
    [DllImport("combase.dll")]
    static extern IntPtr WindowsGetStringRawBuffer(IntPtr hstring, out uint length);

    static IntPtr _factory;
    static bool _tried;

    public static string? LastError { get; private set; }
    public static event Action<string>? Failed;
    public static void ReportError() => Failed?.Invoke(LastError ?? "Neznámá chyba při přepnutí zařízení.");
    public static void Report(string message) { LastError = message; Failed?.Invoke(message); }

    static bool Init()
    {
        if (_factory != IntPtr.Zero) return true;
        if (_tried) return false;
        _tried = true;
        try
        {
            if (WindowsCreateString(ClassName, ClassName.Length, out var cls) != 0)
            {
                LastError = "Nelze vytvořit HSTRING pro AudioPolicyConfig.";
                return false;
            }
            try
            {
                string hrs = "";
                foreach (var iid in Iids)
                {
                    var g = iid;
                    int hr = RoGetActivationFactory(cls, ref g, out var f);
                    if (hr == 0 && f != IntPtr.Zero)
                    {
                        _factory = f;
                        return true;
                    }
                    hrs += $" {iid.ToString()[..8]}=0x{hr:X8}";
                }
                LastError = "Windows nenabízejí rozhraní AudioPolicyConfig (RoGetActivationFactory:" + hrs + "). Tento build Windows není podporován.";
            }
            finally { WindowsDeleteString(cls); }
        }
        catch (Exception ex) { LastError = "Chyba při inicializaci: " + ex.Message; }
        return false;
    }

    static string FullId(string deviceId, bool capture)
        => $@"\\?\SWD#MMDEVAPI#{deviceId}#{(capture ? CaptureSuffix : RenderSuffix)}";

    /// <param name="deviceId">null = vrátit na výchozí zařízení Windows</param>
    public static bool SetDevice(uint pid, bool capture, string? deviceId)
    {
        if (!Init()) return false;
        IntPtr hs = IntPtr.Zero;
        try
        {
            if (!string.IsNullOrEmpty(deviceId))
            {
                var full = FullId(deviceId, capture);
                if (WindowsCreateString(full, full.Length, out hs) != 0) return false;
            }

            var vtbl = *(IntPtr**)_factory;
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, int, int, IntPtr, int>)vtbl[SetSlot];
            int flow = capture ? 1 : 0;
            bool ok = true;
            foreach (int role in new[] { 0, 1 })   // eConsole, eMultimedia
            {
                int hr = fn(_factory, pid, flow, role, hs);
                if (hr != 0) { ok = false; LastError = $"SetPersistedDefaultAudioEndpoint selhalo (PID {pid}): 0x{hr:X8}"; }
            }
            return ok;
        }
        catch (Exception ex) { LastError = "Výjimka při přepnutí zařízení: " + ex.Message; return false; }
        finally { if (hs != IntPtr.Zero) WindowsDeleteString(hs); }
    }

    public static string? GetDevice(uint pid, bool capture)
    {
        if (!Init()) return null;
        try
        {
            var vtbl = *(IntPtr**)_factory;
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, int, int, IntPtr*, int>)vtbl[GetSlot];
            IntPtr res = IntPtr.Zero;
            int hr = fn(_factory, pid, capture ? 1 : 0, 1, &res);
            if (hr != 0 || res == IntPtr.Zero) return null;
            var buf = WindowsGetStringRawBuffer(res, out var len);
            var s = Marshal.PtrToStringUni(buf, (int)len);
            WindowsDeleteString(res);
            return s;
        }
        catch { return null; }
    }
}
