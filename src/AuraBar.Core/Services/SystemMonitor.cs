using System.Buffers;
using System.Diagnostics;
using System.Runtime.InteropServices;
using AuraBar.Core.Interop;
using AuraBar.Core.Models;
using Microsoft.Win32;

namespace AuraBar.Core.Services;

/// <summary>Facts about the machine that do not change while AuraBar runs.</summary>
/// <param name="CpuName">Short processor name.</param>
/// <param name="LogicalCores">Hardware threads.</param>
/// <param name="GpuName">Graphics adapter name; empty when unknown.</param>
/// <param name="GpuMemoryBytes">Dedicated video memory; 0 when unknown.</param>
public sealed record SystemInfo(string CpuName, int LogicalCores, string GpuName, long GpuMemoryBytes);

/// <summary>
/// Samples CPU, memory, GPU and every process for the System tab. It owns no timer: the tab calls
/// <see cref="Sample"/> every two seconds while it is visible and <see cref="Stop"/> when hidden,
/// which closes the performance-counter query and drops all cached state.
/// One call lists all processes in a single system query — no per-process handles, no WMI.
/// </summary>
public sealed unsafe class SystemMonitor : IDisposable
{
    private const string GpuCounter = @"\GPU Engine(*engtype_3D)\Utilization Percentage";

    // Field offsets inside SYSTEM_PROCESS_INFORMATION on 64-bit Windows.
    private const int NextEntryOffset = 0;
    private const int WorkingSetPrivateOffset = 8;
    private const int CreateTimeOffset = 32;
    private const int UserTimeOffset = 40;
    private const int KernelTimeOffset = 48;
    private const int ImageNameLengthOffset = 56;
    private const int ImageNameBufferOffset = 64;
    private const int ProcessIdOffset = 80;

    private static readonly Lazy<SystemInfo> LazyInfo = new(ReadInfo);

    private readonly Lock _gate = new();
    private readonly int _cores = Environment.ProcessorCount;
    private Dictionary<int, Known> _previous = [];
    private Dictionary<int, Known> _current = [];
    private readonly Dictionary<int, double> _gpuByPid = [];
    private byte[] _processBuffer = [];
    private byte[] _gpuBuffer = [];
    private long _previousTimestamp;
    private long _idle;
    private long _kernel;
    private long _user;
    private nint _gpuQuery;
    private nint _gpuCounterHandle;
    private bool _started;

    /// <summary>Processor and graphics adapter names (read once, on first use).</summary>
    public static SystemInfo Info => LazyInfo.Value;

    /// <summary>Opens the GPU counters and resets the deltas. The first sample after this reports 0% CPU.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_started)
                return;
            _started = true;
            _previous.Clear();
            _previousTimestamp = 0;
            NativeMethods.GetSystemTimes(out _idle, out _kernel, out _user);

            if (NativeMethods.PdhOpenQuery(0, 0, out _gpuQuery) != 0
                || NativeMethods.PdhAddEnglishCounter(_gpuQuery, GpuCounter, 0, out _gpuCounterHandle) != 0)
            {
                CloseGpu(); // no GPU counters on this machine (old driver, VM)
            }
            else
            {
                NativeMethods.PdhCollectQueryData(_gpuQuery); // rate counters need a first reading
            }
        }
    }

    /// <summary>Closes the counters and frees the buffers.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            if (!_started)
                return;
            _started = false;
            CloseGpu();
            _previous.Clear();
            _current.Clear();
            _gpuByPid.Clear();
            _processBuffer = [];
            _gpuBuffer = [];
        }
    }

    /// <summary>Takes one sample. Call from a background thread; calls are serialised.</summary>
    public SystemSample Sample()
    {
        lock (_gate)
        {
            if (!_started)
                Start();

            var cpu = SampleTotalCpu();
            var memory = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)sizeof(NativeMethods.MEMORYSTATUSEX) };
            NativeMethods.GlobalMemoryStatusEx(ref memory);
            var gpu = SampleGpu();
            var processes = SampleProcesses();

            return new SystemSample(
                cpu,
                (long)(memory.ullTotalPhys - memory.ullAvailPhys),
                (long)memory.ullTotalPhys,
                gpu,
                processes);
        }
    }

    /// <summary>
    /// Bytes received and sent so far over every connected network adapter (loopback and tunnels
    /// left out). Two readings a known time apart give the current speed.
    /// </summary>
    public static (long Received, long Sent) NetworkTotals()
    {
        long received = 0, sent = 0;
        try
        {
            foreach (var adapter in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up
                    || adapter.NetworkInterfaceType is System.Net.NetworkInformation.NetworkInterfaceType.Loopback
                        or System.Net.NetworkInformation.NetworkInterfaceType.Tunnel
                    || SystemMath.IsFilterLayer(adapter.Description))
                {
                    continue;
                }

                var statistics = adapter.GetIPStatistics();
                received += statistics.BytesReceived;
                sent += statistics.BytesSent;
            }
        }
        catch (System.Net.NetworkInformation.NetworkInformationException)
        {
            // An adapter vanished mid-enumeration; the next reading will be whole again.
        }

        return (received, sent);
    }

    /// <summary>Used and total bytes of the drive Windows is installed on, and its letter ("C:").</summary>
    public static (string Name, long Used, long Total) SystemDrive()
    {
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
            return (drive.Name.TrimEnd('\\'), drive.TotalSize - drive.TotalFreeSpace, drive.TotalSize);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return ("", 0, 0);
        }
    }

    /// <summary>Full path of a process's executable, or <c>null</c> when Windows will not say (system processes).</summary>
    public static string? GetExecutablePath(int pid)
    {
        var handle = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (handle == 0)
            return null;
        try
        {
            var buffer = stackalloc char[1024];
            var size = 1024u;
            return NativeMethods.QueryFullProcessImageName(handle, 0, buffer, ref size) ? new string(buffer, 0, (int)size) : null;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    /// <summary>The friendly name stored in an executable ("Google Chrome"), or <c>null</c>.</summary>
    public static string? GetDescription(string executablePath)
    {
        try
        {
            var description = FileVersionInfo.GetVersionInfo(executablePath).FileDescription?.Trim();
            return string.IsNullOrEmpty(description) ? null : description;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public void Dispose() => Stop();

    // ── Sampling ────────────────────────────────────────────────────────────

    private double SampleTotalCpu()
    {
        NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user);
        var percent = SystemMath.TotalCpuPercent(idle - _idle, kernel - _kernel, user - _user);
        (_idle, _kernel, _user) = (idle, kernel, user);
        return percent;
    }

    private double? SampleGpu()
    {
        _gpuByPid.Clear();
        if (_gpuQuery == 0)
            return null;
        if (NativeMethods.PdhCollectQueryData(_gpuQuery) != 0)
            return 0;

        var size = (uint)_gpuBuffer.Length;
        uint count;
        int status;
        fixed (byte* buffer = _gpuBuffer)
            status = NativeMethods.PdhGetFormattedCounterArray(_gpuCounterHandle, NativeMethods.PDH_FMT_DOUBLE, ref size, out count, buffer);
        if (status == NativeMethods.PDH_MORE_DATA)
        {
            _gpuBuffer = new byte[size + 4096]; // room for engines that appear before the next tick
            size = (uint)_gpuBuffer.Length;
            fixed (byte* buffer = _gpuBuffer)
                status = NativeMethods.PdhGetFormattedCounterArray(_gpuCounterHandle, NativeMethods.PDH_FMT_DOUBLE, ref size, out count, buffer);
        }

        if (status != 0)
            return 0; // nothing has used the GPU yet, or the data is not ready

        double total = 0;
        fixed (byte* buffer = _gpuBuffer)
        {
            var items = (NativeMethods.PDH_COUNTER_ITEM*)buffer;
            for (var i = 0; i < count; i++)
            {
                var value = items[i].Value;
                if (items[i].Status != 0 || !(value > 0))
                    continue;
                total += value;
                var pid = SystemMath.PidOfGpuInstance(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(items[i].Name));
                if (pid > 0)
                    _gpuByPid[pid] = _gpuByPid.GetValueOrDefault(pid) + value;
            }
        }

        return Math.Clamp(total, 0, 100);
    }

    private List<ProcessSample> SampleProcesses()
    {
        var now = Stopwatch.GetTimestamp();
        var wallDelta = _previousTimestamp == 0
            ? 0
            : (long)(Stopwatch.GetElapsedTime(_previousTimestamp, now).TotalMilliseconds * 10_000); // → 100 ns units
        _previousTimestamp = now;

        QueryProcesses(out var length);
        _current.Clear();
        var result = new List<ProcessSample>(_previous.Count + 16);

        fixed (byte* buffer = _processBuffer)
        {
            var entry = buffer;
            var end = buffer + length;
            while (entry < end)
            {
                var pid = (int)*(long*)(entry + ProcessIdOffset);
                var created = *(long*)(entry + CreateTimeOffset);
                var time = *(long*)(entry + UserTimeOffset) + *(long*)(entry + KernelTimeOffset);

                // Reuse the name string while the same process (same pid and start time) lives.
                string name;
                long cpuDelta = 0;
                if (_previous.TryGetValue(pid, out var known) && known.Created == created)
                {
                    name = known.Name;
                    cpuDelta = time - known.Time;
                }
                else
                {
                    var chars = *(ushort*)(entry + ImageNameLengthOffset) / sizeof(char);
                    var text = *(char**)(entry + ImageNameBufferOffset);
                    name = chars > 0 && text is not null ? new string(text, 0, chars) : pid == 0 ? "" : "System";
                }

                _current[pid] = new Known(name, created, time);
                result.Add(new ProcessSample(
                    pid,
                    name,
                    SystemMath.ProcessCpuPercent(cpuDelta, wallDelta, _cores),
                    *(long*)(entry + WorkingSetPrivateOffset),
                    Math.Min(100, _gpuByPid.GetValueOrDefault(pid))));

                var next = *(uint*)(entry + NextEntryOffset);
                if (next == 0)
                    break;
                entry += next;
            }
        }

        (_previous, _current) = (_current, _previous);
        return result;
    }

    /// <summary>Fills <see cref="_processBuffer"/> with the process list, growing it when it is too small.</summary>
    private void QueryProcesses(out uint length)
    {
        if (_processBuffer.Length == 0)
            _processBuffer = new byte[512 * 1024];

        while (true)
        {
            int status;
            fixed (byte* buffer = _processBuffer)
            {
                status = NativeMethods.NtQuerySystemInformation(
                    NativeMethods.SystemProcessInformation, buffer, (uint)_processBuffer.Length, out length);
            }

            if (status == NativeMethods.STATUS_INFO_LENGTH_MISMATCH)
            {
                _processBuffer = new byte[Math.Max(length, (uint)_processBuffer.Length) + 128 * 1024];
                continue;
            }

            if (status != 0)
                length = 0;
            return;
        }
    }

    private void CloseGpu()
    {
        if (_gpuQuery != 0)
            NativeMethods.PdhCloseQuery(_gpuQuery);
        _gpuQuery = 0;
        _gpuCounterHandle = 0;
    }

    private static SystemInfo ReadInfo()
    {
        string cpu = "", gpu = "";
        long gpuMemory = 0;
        try
        {
            using var cpuKey = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            cpu = SystemMath.ShortCpuName(cpuKey?.GetValue("ProcessorNameString") as string);

            // Display adapters; the first one with a description is the primary GPU.
            using var adapters = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            foreach (var name in adapters?.GetSubKeyNames() ?? [])
            {
                if (name.Length != 4)
                    continue;
                using var adapter = adapters!.OpenSubKey(name);
                if (adapter?.GetValue("DriverDesc") is not string description || description.Length == 0)
                    continue;
                gpu = description;
                gpuMemory = adapter.GetValue("HardwareInformation.qwMemorySize") switch
                {
                    long bytes => bytes,
                    byte[] { Length: >= 8 } raw => BitConverter.ToInt64(raw, 0),
                    _ => adapter.GetValue("HardwareInformation.MemorySize") switch
                    {
                        int bytes => (uint)bytes,
                        byte[] { Length: >= 4 } raw => BitConverter.ToUInt32(raw, 0),
                        _ => 0,
                    },
                };
                break;
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // Names stay empty; the tiles then show only the numbers.
        }

        return new SystemInfo(cpu, Environment.ProcessorCount, gpu, gpuMemory);
    }

    private readonly record struct Known(string Name, long Created, long Time);
}
