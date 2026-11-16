using System.Runtime.InteropServices;
using System.Text;

namespace pxdHardwareMonitor.Core;

/// <summary>
/// NVIDIA's management library (nvml.dll, installed with the NVIDIA driver in System32): the card's own reasons for
/// running slower (power cap, thermal slowdown, power brake), its enforced power limit and its slowdown temperature.
/// Read-only; works without administrator rights. Loaded only from System32, never from the app folder.
/// </summary>
public sealed class Nvml : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int InitFn();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int CountFn(out uint count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int HandleFn(uint index, out IntPtr device);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NameFn(IntPtr device, byte[] name, uint length);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReasonsFn(IntPtr device, out ulong reasons);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int UIntFn(IntPtr device, out uint value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ThresholdFn(IntPtr device, int type, out uint temp);

    private readonly IntPtr _lib;
    private readonly InitFn? _shutdown;
    private readonly ReasonsFn? _reasons;
    private readonly UIntFn? _limit;
    private readonly ThresholdFn? _threshold;
    private readonly List<(IntPtr Handle, string Name)> _devices = [];

    public bool Available { get; }
    public IReadOnlyList<string> Names => _devices.Select(d => d.Name).ToList();

    public Nvml()
    {
        try
        {
            var path = Path.Combine(Environment.SystemDirectory, "nvml.dll");
            if (!File.Exists(path) || !NativeLibrary.TryLoad(path, out _lib)) return;
            T? Fn<T>(string name) where T : Delegate =>
                NativeLibrary.TryGetExport(_lib, name, out var p) ? Marshal.GetDelegateForFunctionPointer<T>(p) : null;
            var init = Fn<InitFn>("nvmlInit_v2");
            var count = Fn<CountFn>("nvmlDeviceGetCount_v2");
            var handle = Fn<HandleFn>("nvmlDeviceGetHandleByIndex_v2");
            var name = Fn<NameFn>("nvmlDeviceGetName");
            _shutdown = Fn<InitFn>("nvmlShutdown");
            _reasons = Fn<ReasonsFn>("nvmlDeviceGetCurrentClocksEventReasons") ?? Fn<ReasonsFn>("nvmlDeviceGetCurrentClocksThrottleReasons");
            _limit = Fn<UIntFn>("nvmlDeviceGetEnforcedPowerLimit");
            _threshold = Fn<ThresholdFn>("nvmlDeviceGetTemperatureThreshold");
            if (init is null || count is null || handle is null || init() != 0) return;
            if (count(out var n) != 0) return;
            for (uint i = 0; i < n; i++)
            {
                if (handle(i, out var dev) != 0) continue;
                var buf = new byte[96];
                var devName = name is not null && name(dev, buf, (uint)buf.Length) == 0 ? Encoding.ASCII.GetString(buf).TrimEnd('\0') : $"NVIDIA GPU {i}";
                _devices.Add((dev, devName));
            }

            Available = _devices.Count > 0;
        }
        catch
        {
            Available = false;
        }
    }

    /// <summary>The card whose name matches <paramref name="gpuName"/> best (or the first).</summary>
    private IntPtr? Pick(string? gpuName)
    {
        if (_devices.Count == 0) return null;
        if (gpuName is not null)
            foreach (var d in _devices)
                if (gpuName.Contains(d.Name, StringComparison.OrdinalIgnoreCase) || d.Name.Contains(gpuName, StringComparison.OrdinalIgnoreCase))
                    return d.Handle;
        return _devices[0].Handle;
    }

    /// <summary>Fills the NVIDIA facts for the card named <paramref name="gpuName"/>.</summary>
    public void Fill(HardwareFacts f, string? gpuName)
    {
        if (!Available || Pick(gpuName) is not { } dev) return;
        try
        {
            if (_reasons is not null && _reasons(dev, out var r) == 0) f.GpuReasons = (GpuReasons)r;
            if (_limit is not null && _limit(dev, out var mw) == 0 && mw > 0) f.GpuPowerLimitW = mw / 1000.0;
            // 3 = GPU_MAX (where the driver starts trimming clocks), 1 = SLOWDOWN (hardware slowdown).
            if (_threshold is not null && (_threshold(dev, 3, out var t) == 0 || _threshold(dev, 1, out t) == 0) && t > 0) f.GpuSlowdownTempC = t;
        }
        catch
        {
            /* the driver went away (update): skip this read */
        }
    }

    public void Dispose()
    {
        try
        {
            if (Available) _shutdown?.Invoke();
            if (_lib != IntPtr.Zero) NativeLibrary.Free(_lib);
        }
        catch
        {
            /* closing */
        }
    }
}
