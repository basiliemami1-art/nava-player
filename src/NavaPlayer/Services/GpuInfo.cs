using System.Runtime.InteropServices;
using Vortice.DXGI;

namespace NavaPlayer.Services;

public static class GpuInfo
{
    /// <summary>
    /// Name of the adapter mpv's Direct3D 11 renderer uses: it takes DXGI adapter 0, the GPU Windows
    /// prefers for this app (on laptops this follows Settings › Display › Graphics).
    /// </summary>
    public static string RenderAdapterName()
    {
        try
        {
            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            if (MainWindow.IsTestMode && Environment.GetEnvironmentVariable("NAVA_TEST_ADAPTER") is { Length: > 0 } requested)
            {
                for (uint i = 0; factory.EnumAdapters1(i, out var candidate).Success; i++)
                    using (candidate)
                        if (candidate.Description1.Description == requested) return requested;
            }
            string fallback = "";
            for (uint i = 0; factory.EnumAdapters1(i, out var adapter).Success; i++)
            {
                using (adapter)
                {
                    var d = adapter.Description1;
                    if (fallback.Length == 0) fallback = d.Description;
                    if ((d.Flags & AdapterFlags.Software) == 0) return d.Description;
                }
            }
            if (fallback.Length > 0) return fallback;
        }
        catch (Exception ex) { Log.Warn("adapter query failed: " + ex.Message); }
        return "";
    }

    private static readonly Dictionary<string, string> Drivers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The installed driver version of a display adapter (from the display class key in the registry,
    /// matched by its name), or "" when unknown. A driver update changes what the shader cache holds.
    /// </summary>
    public static string DriverVersion(string adapter)
    {
        if (adapter.Length == 0) return "";
        lock (Drivers)
        {
            if (Drivers.TryGetValue(adapter, out var known)) return known;
            string found = "";
            try
            {
                using var cls = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
                foreach (var name in cls?.GetSubKeyNames() ?? Array.Empty<string>())
                {
                    if (name.Length != 4 || !name.All(char.IsDigit)) continue;
                    try
                    {
                        using var key = cls!.OpenSubKey(name);
                        if (key?.GetValue("DriverDesc") is string desc && desc.Equals(adapter, StringComparison.OrdinalIgnoreCase)
                            && key.GetValue("DriverVersion") is string version) { found = version; break; }
                    }
                    catch (System.Security.SecurityException) { }
                }
            }
            catch (Exception ex) { Log.Info("driver version: " + ex.Message); }
            return Drivers[adapter] = found;
        }
    }

    /// <summary>What the screen showing a window can do: Windows HDR on, and its peak brightness.</summary>
    public readonly record struct DisplayHdr(bool Known, bool HdrOn, double MaxNits, string Name);

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    private const uint MONITOR_DEFAULTTONEAREST = 2;

    /// <summary>
    /// Whether "Use HDR" is on for the monitor the window is on (its DXGI output reports the PQ
    /// BT.2020 colour space). A new factory each time: Windows HDR can be switched while we run.
    /// </summary>
    public static DisplayHdr HdrFor(IntPtr hwnd)
    {
        try
        {
            var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            for (uint a = 0; factory.EnumAdapters1(a, out var adapter).Success; a++)
            {
                using (adapter)
                {
                    for (uint o = 0; adapter.EnumOutputs(o, out var output).Success; o++)
                    {
                        using (output)
                        {
                            using var output6 = output.QueryInterfaceOrNull<IDXGIOutput6>();
                            if (output6 == null) continue;
                            var d = output6.Description1;
                            if (monitor != IntPtr.Zero && d.Monitor != monitor) continue;
                            return new DisplayHdr(true, d.ColorSpace == ColorSpaceType.RgbFullG2084NoneP2020, d.MaxLuminance, d.DeviceName);
                        }
                    }
                }
            }
        }
        catch (Exception ex) { Log.Warn("display HDR query failed: " + ex.Message); }
        return default;
    }
}
