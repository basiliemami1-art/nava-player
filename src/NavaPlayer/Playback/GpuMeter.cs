using System.Runtime.InteropServices;

namespace NavaPlayer.Playback;

// Busiest GPU engine owned by this process, not total system utilisation.
// PDH is optional (absent counters, older drivers or restricted accounts).
internal sealed class GpuMeter : IDisposable
{
    private nint _query, _counter;
    private long _nextSample;
    private double? _last;
    public double? Read()
    {
        long now = Environment.TickCount64;
        if (now < _nextSample) return _last;
        _nextSample = now + 2000;
        try
        {
            if (_query == 0)
            {
                if (PdhOpenQueryW(null, 0, out _query) != 0 ||
                    PdhAddEnglishCounterW(_query, $@"\GPU Engine(pid_{Environment.ProcessId}_*)\Utilization Percentage", 0, out _counter) != 0)
                    return Disable();
                PdhCollectQueryData(_query);
                return null;
            }
            if (PdhCollectQueryData(_query) != 0) return Disable();
            uint size = 0, count = 0;
            PdhGetFormattedCounterArrayW(_counter, 0x200, ref size, ref count, 0);
            if (size is 0 or > 1048576) return _last = null;
            nint data = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArrayW(_counter, 0x200, ref size, ref count, data) != 0) return _last = null;
                double? peak = null;
                int stride = Marshal.SizeOf<Item>();
                for (int i = 0; i < count && (i + 1) * stride <= size; i++)
                {
                    var v = Marshal.PtrToStructure<Item>(data + i * stride);
                    if (v.Status <= 1 && double.IsFinite(v.Value)) peak = Math.Max(peak ?? 0, Math.Clamp(v.Value, 0, 100));
                }
                return _last = peak;
            }
            finally { Marshal.FreeHGlobal(data); }
        }
        catch (Exception) { return Disable(); }
    }

    private double? Disable() { Dispose(); _nextSample = long.MaxValue; return _last = null; }
    public void Dispose() { if (_query != 0) PdhCloseQuery(_query); _query = 0; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Item { public nint Name; public uint Status; public double Value; }
    [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint PdhOpenQueryW(string? source, nint user, out nint query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint PdhAddEnglishCounterW(nint query, string name, nint user, out nint counter);
    [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(nint query);
    [DllImport("pdh.dll")] private static extern uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint size, ref uint count, nint data);
    [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(nint query);
}