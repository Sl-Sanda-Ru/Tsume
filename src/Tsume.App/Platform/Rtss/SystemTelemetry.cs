using System.Runtime.InteropServices;

namespace Tsume.App.Platform.Rtss;

/// <summary>
/// CPU load, GPU 3D load and RAM use for the Classic overlay, which Tsume draws itself and so cannot take from
/// RTSS OverlayEditor's sensors. The GPU counter is opened only while the Classic overlay samples, and closed by
/// <see cref="Reset"/>.
/// </summary>
public sealed class SystemTelemetry : IDisposable
{
    private const uint PdhMoreData = 0x800007D2;
    private const uint PdhFmtDouble = 0x00000200;
    private const uint PdhCStatusValidData = 0x00000000;
    private const uint PdhCStatusNewData = 0x00000001;

    private bool _hasCpuSample;
    private long _prevIdle;
    private long _prevKernel;
    private long _prevUser;

    private nint _pdhQuery;
    private nint _gpuUtilCounter;
    private bool _pdhInitialized;
    private bool _pdhPrimed;

    /// <summary>
    /// CPU and GPU load in percent, RAM in use in GB and as a percent of installed RAM. A load is null on the
    /// first call, since it is measured between two calls.
    /// </summary>
    public (int? CpuPercent, int? GpuPercent, double? RamUsedGb, int? RamPercent) Sample()
    {
        var cpu = SampleCpuPercent();
        var (ramUsed, ramPercent) = SampleMemory();
        var gpu = SampleGpuPercent();
        return (cpu, gpu, ramUsed, ramPercent);
    }

    /// <summary>Closes the GPU counter and forgets the last CPU sample.</summary>
    public void Reset()
    {
        _hasCpuSample = false;
        ClosePdh();
    }

    public void Dispose() => ClosePdh();

    private int? SampleCpuPercent()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return null;

        if (!_hasCpuSample)
        {
            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;
            _hasCpuSample = true;
            return null;
        }

        var dIdle = idle - _prevIdle;
        var dKernel = kernel - _prevKernel;
        var dUser = user - _prevUser;

        _prevIdle = idle;
        _prevKernel = kernel;
        _prevUser = user;

        // Kernel time includes idle time.
        var total = dKernel + dUser;
        if (total <= 0) return null;

        var busy = Math.Max(0, total - dIdle);
        return (int)Math.Clamp(Math.Round(100.0 * busy / total), 0, 100);
    }

    private static (double? UsedGb, int? Percent) SampleMemory()
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref status) || status.TotalPhys == 0) return (null, null);

        const double gb = 1024.0 * 1024.0 * 1024.0;
        var used = (status.TotalPhys - status.AvailPhys) / gb;
        return (Math.Max(0, used), (int)Math.Clamp(status.MemoryLoad, 0u, 100u));
    }

    private int? SampleGpuPercent()
    {
        EnsurePdh();
        if (_pdhQuery == 0 || _gpuUtilCounter == 0) return null;
        if (PdhCollectQueryData(_pdhQuery) != 0) return null;

        if (!_pdhPrimed)
        {
            // A rate counter needs two collections before it has a value.
            _pdhPrimed = true;
            return null;
        }

        return TrySumDoubleCounter(_gpuUtilCounter, out var sum)
            ? (int)Math.Clamp(Math.Round(sum), 0, 100)
            : null;
    }

    private void EnsurePdh()
    {
        if (_pdhInitialized) return;
        _pdhInitialized = true;

        if (PdhOpenQueryW(null, 0, out _pdhQuery) != 0)
        {
            _pdhQuery = 0;
            return;
        }

        // English counter names work whatever Windows' display language.
        if (PdhAddEnglishCounterW(_pdhQuery, @"\GPU Engine(*engtype_3D)\Utilization Percentage", 0, out _gpuUtilCounter) != 0)
            _gpuUtilCounter = 0;
    }

    private void ClosePdh()
    {
        if (_pdhQuery != 0)
        {
            _ = PdhCloseQuery(_pdhQuery);
            _pdhQuery = 0;
        }

        _gpuUtilCounter = 0;
        _pdhInitialized = false;
        _pdhPrimed = false;
    }

    private static unsafe bool TrySumDoubleCounter(nint counter, out double total)
    {
        total = 0;
        uint bufferSize = 0;
        var status = PdhGetFormattedCounterArrayW(counter, PdhFmtDouble, ref bufferSize, out var count, 0);
        if (status != PdhMoreData || bufferSize == 0) return false;

        var buffer = Marshal.AllocHGlobal((int)bufferSize);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, PdhFmtDouble, ref bufferSize, out count, buffer) != 0)
                return false;

            var items = (PdhCounterItemDouble*)buffer;
            var any = false;
            for (var i = 0; i < count; i++)
            {
                if (items[i].CStatus is PdhCStatusValidData or PdhCStatusNewData)
                {
                    total += items[i].Value;
                    any = true;
                }
            }
            return any;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PdhCounterItemDouble
    {
        [FieldOffset(0)] public nint Name;
        [FieldOffset(8)] public uint CStatus;
        [FieldOffset(16)] public double Value;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? dataSource, nuint userData, out nint query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(nint query, string fullCounterPath, nuint userData, out nint counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(nint query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArrayW(
        nint counter, uint format, ref uint bufferSize, out uint itemCount, nint itemBuffer);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(nint query);
}
