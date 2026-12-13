using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;

namespace GuiTech;

/// <summary>Conversões e validações puras; nenhuma função consulta ou altera o Windows.</summary>
public static class RamMetricsCalculator
{
    public const ulong BytesPerKiB = 1024UL;
    public const ulong BytesPerMiB = 1024UL * 1024UL;
    public const ulong BytesPerGiB = 1024UL * 1024UL * 1024UL;

    public static ulong? KibToBytes(ulong kib)
    {
        if (kib == 0) return null;
        try { return checked(kib * BytesPerKiB); }
        catch (OverflowException) { return null; }
    }

    public static ulong? PagesToBytes(ulong pages, ulong pageSizeBytes)
    {
        if (pageSizeBytes == 0) return null;
        try { return checked(pages * pageSizeBytes); }
        catch (OverflowException) { return null; }
    }

    public static RamPhysicalUsage CalculatePhysicalUsage(ulong? usableBytes, ulong? availableBytes)
    {
        if (usableBytes is not > 0 || availableBytes == null || availableBytes > usableBytes)
            return new(null, null);

        ulong inUse = usableBytes.Value - availableBytes.Value;
        double percent = inUse / (double)usableBytes.Value * 100.0;
        return new(inUse, percent);
    }

    public static double? BytesToMiB(ulong? bytes)
        => bytes == null ? null : bytes.Value / (double)BytesPerMiB;

    public static double? BytesToGiB(ulong? bytes)
        => bytes == null ? null : bytes.Value / (double)BytesPerGiB;
}

public readonly record struct RamPhysicalUsage(ulong? InUseBytes, double? UtilizationPercent);

/// <summary>Texto somente para apresentação; cálculos continuam usando os bytes originais.</summary>
public static class RamMetricText
{
    public static string GiB(ulong? bytes)
        => RamMetricsCalculator.BytesToGiB(bytes) is double value ? $"{value:0.##} GiB" : "Indisponível";

    public static string MiB(ulong? bytes)
        => RamMetricsCalculator.BytesToMiB(bytes) is double value ? $"{value:0.##} MiB" : "Indisponível";

    public static string Percent(double? percent)
        => percent is double value ? $"{value:0.#} %" : "Indisponível";
}

internal readonly record struct RamNativePhysicalMemory(ulong UsableBytes, ulong AvailableBytes);
internal readonly record struct RamNativePerformance(
    ulong CommitTotalPages,
    ulong CommitLimitPages,
    ulong PageSizeBytes,
    uint ProcessCount);

/// <summary>Fronteira P/Invoke substituível por dados simulados nos testes.</summary>
internal interface IRamNativeMemoryApi
{
    bool TryGetInstalledKib(out ulong installedKib);
    bool TryGetPhysicalMemory(out RamNativePhysicalMemory memory);
    bool TryGetPerformance(out RamNativePerformance performance);
}

internal interface IRamInstalledMemoryFallback
{
    ulong? TryReadInstalledBytes();
}

/// <summary>Coleta independente por métrica: uma falha não apaga as demais respostas.</summary>
public sealed class WindowsRamMemorySource : IRamMemorySource
{
    private readonly IRamNativeMemoryApi _native;
    private readonly IRamInstalledMemoryFallback _fallback;
    private readonly IRamClock _clock;

    public WindowsRamMemorySource(IRamClock? clock = null)
        : this(new WindowsNativeMemoryApi(), new WmiInstalledMemoryFallback(), clock ?? new SystemRamClock()) { }

    internal WindowsRamMemorySource(
        IRamNativeMemoryApi native,
        IRamInstalledMemoryFallback fallback,
        IRamClock clock)
    {
        _native = native;
        _fallback = fallback;
        _clock = clock;
    }

    public RamMetricsSnapshot Read()
    {
        var result = new RamMetricsSnapshot { CapturedAtUtc = _clock.UtcNow };
        ReadInstalled(result);
        ReadPhysical(result);
        ReadPerformance(result);
        return result;
    }

    private void ReadInstalled(RamMetricsSnapshot result)
    {
        try
        {
            if (_native.TryGetInstalledKib(out ulong kib) &&
                RamMetricsCalculator.KibToBytes(kib) is ulong bytes)
            {
                result.InstalledBytes = bytes;
                result.InstalledSource = "GetPhysicallyInstalledSystemMemory";
                return;
            }
        }
        catch { }

        try
        {
            if (_fallback.TryReadInstalledBytes() is > 0 and { } bytes)
            {
                result.InstalledBytes = bytes;
                result.InstalledSource = "WMI Win32_PhysicalMemory";
            }
        }
        catch { }
    }

    private void ReadPhysical(RamMetricsSnapshot result)
    {
        try
        {
            if (!_native.TryGetPhysicalMemory(out var memory) || memory.UsableBytes == 0) return;

            result.UsableBytes = memory.UsableBytes;
            if (memory.AvailableBytes <= memory.UsableBytes)
                result.AvailableBytes = memory.AvailableBytes;

            var usage = RamMetricsCalculator.CalculatePhysicalUsage(result.UsableBytes, result.AvailableBytes);
            result.InUseBytes = usage.InUseBytes;
            result.UtilizationPercent = usage.UtilizationPercent;
        }
        catch { }
    }

    private void ReadPerformance(RamMetricsSnapshot result)
    {
        try
        {
            if (!_native.TryGetPerformance(out var performance)) return;

            result.ProcessCount = performance.ProcessCount;
            result.CommittedBytes = RamMetricsCalculator.PagesToBytes(
                performance.CommitTotalPages, performance.PageSizeBytes);
            result.CommitLimitBytes = RamMetricsCalculator.PagesToBytes(
                performance.CommitLimitPages, performance.PageSizeBytes);
        }
        catch { }
    }
}

/// <summary>Fallback WMI isolado. Qualquer módulo ilegível torna o total indisponível, evitando subestimar a RAM.</summary>
internal sealed class WmiInstalledMemoryFallback : IRamInstalledMemoryFallback
{
    public ulong? TryReadInstalledBytes()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Capacity FROM Win32_PhysicalMemory");
            using var modules = searcher.Get();
            ulong total = 0;
            bool found = false;

            foreach (ManagementObject module in modules)
            {
                using (module)
                {
                    string? text = Convert.ToString(module["Capacity"], CultureInfo.InvariantCulture);
                    if (!ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong bytes) || bytes == 0)
                        return null;
                    total = checked(total + bytes);
                    found = true;
                }
            }

            return found ? total : null;
        }
        catch { return null; }
    }
}

/// <summary>Assinaturas nativas reais, mantidas fora das regras e nunca invocadas pelos testes simulados.</summary>
internal sealed class WindowsNativeMemoryApi : IRamNativeMemoryApi
{
    public bool TryGetInstalledKib(out ulong installedKib)
    {
        installedKib = 0;
        try { return GetPhysicallyInstalledSystemMemory(out installedKib); }
        catch { installedKib = 0; return false; }
    }

    public bool TryGetPhysicalMemory(out RamNativePhysicalMemory memory)
    {
        memory = default;
        try
        {
            var native = new MemoryStatusExNative { Length = (uint)Marshal.SizeOf<MemoryStatusExNative>() };
            if (!GlobalMemoryStatusEx(ref native)) return false;
            memory = new(native.TotalPhys, native.AvailPhys);
            return true;
        }
        catch { memory = default; return false; }
    }

    public bool TryGetPerformance(out RamNativePerformance performance)
    {
        performance = default;
        try
        {
            var native = new PerformanceInformationNative();
            uint size = (uint)Marshal.SizeOf<PerformanceInformationNative>();
            native.Size = size;
            if (!GetPerformanceInfo(out native, size)) return false;
            performance = new(
                native.CommitTotal.ToUInt64(),
                native.CommitLimit.ToUInt64(),
                native.PageSize.ToUInt64(),
                native.ProcessCount);
            return true;
        }
        catch { performance = default; return false; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusExNative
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

    // SIZE_T é UIntPtr: a estrutura preserva o layout correto em x86 e x64.
    [StructLayout(LayoutKind.Sequential)]
    private struct PerformanceInformationNative
    {
        public uint Size;
        public UIntPtr CommitTotal;
        public UIntPtr CommitLimit;
        public UIntPtr CommitPeak;
        public UIntPtr PhysicalTotal;
        public UIntPtr PhysicalAvailable;
        public UIntPtr SystemCache;
        public UIntPtr KernelTotal;
        public UIntPtr KernelPaged;
        public UIntPtr KernelNonpaged;
        public UIntPtr PageSize;
        public uint HandleCount;
        public uint ProcessCount;
        public uint ThreadCount;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPhysicallyInstalledSystemMemory(out ulong totalMemoryKilobytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusExNative buffer);

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPerformanceInfo(out PerformanceInformationNative performanceInformation, uint size);
}

internal interface IRamProcessHandle : IDisposable
{
    int Id { get; }
    string ProcessName { get; }
    long WorkingSet64 { get; }
    string? ExecutablePath { get; }
}

internal interface IRamProcessProvider
{
    IReadOnlyList<IRamProcessHandle> GetProcesses();
}

/// <summary>
/// Inventário sob demanda, sem Kill, suspend, prioridade ou escrita. Cada Process é descartado,
/// inclusive quando o processo termina ou nega acesso durante a leitura.
/// </summary>
public sealed class WindowsRamProcessInventory : IRamProcessInventory
{
    private readonly IRamProcessProvider _provider;

    public WindowsRamProcessInventory() : this(new WindowsProcessProvider()) { }
    internal WindowsRamProcessInventory(IRamProcessProvider provider) => _provider = provider;

    public IReadOnlyList<RamProcessMemoryInfo> ReadTop(int maximumCount)
    {
        if (maximumCount < 0) throw new ArgumentOutOfRangeException(nameof(maximumCount));
        if (maximumCount == 0) return Array.Empty<RamProcessMemoryInfo>();

        IReadOnlyList<IRamProcessHandle> processes;
        try { processes = _provider.GetProcesses(); }
        catch { return Array.Empty<RamProcessMemoryInfo>(); }

        var result = new List<RamProcessMemoryInfo>();
        foreach (var process in processes)
        {
            if (process == null) continue;
            using (process)
            {
                RamProcessMemoryInfo item;
                try
                {
                    string name = process.ProcessName;
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    item = new RamProcessMemoryInfo { ProcessId = process.Id, ProcessName = name };
                }
                catch { continue; }

                try
                {
                    long workingSet = process.WorkingSet64;
                    if (workingSet >= 0) item.WorkingSetBytes = (ulong)workingSet;
                }
                catch { }

                try
                {
                    string? path = process.ExecutablePath;
                    item.ExecutablePath = string.IsNullOrWhiteSpace(path) ? null : path;
                }
                catch { }

                result.Add(item);
            }
        }

        return result
            .OrderByDescending(p => p.WorkingSetBytes.HasValue)
            .ThenByDescending(p => p.WorkingSetBytes)
            .ThenBy(p => p.ProcessName, StringComparer.CurrentCultureIgnoreCase)
            .Take(maximumCount)
            .ToList();
    }
}

internal sealed class WindowsProcessProvider : IRamProcessProvider
{
    public IReadOnlyList<IRamProcessHandle> GetProcesses()
        => Process.GetProcesses().Select(p => (IRamProcessHandle)new WindowsProcessHandle(p)).ToList();
}

internal sealed class WindowsProcessHandle : IRamProcessHandle
{
    private readonly Process _process;
    public WindowsProcessHandle(Process process) => _process = process;
    public int Id => _process.Id;
    public string ProcessName => _process.ProcessName;
    public long WorkingSet64 => _process.WorkingSet64;
    public string? ExecutablePath => _process.MainModule?.FileName;
    public void Dispose() => _process.Dispose();
}
