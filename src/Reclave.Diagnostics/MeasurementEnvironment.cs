using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Reclave.Diagnostics;

/// <summary>Происхождение сборки и счётчики диагностики; не меняют состояние игры.</summary>
internal static partial class MeasurementEnvironment
{
    public static string Header()
    {
        var assembly = typeof(MeasurementEnvironment).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        var configuration = assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration ?? "unknown";
        var dirty = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "WorkingTree")?.Value ?? "unknown";
        var power = "unknown"; var scheme = "unknown";
        if (OperatingSystem.IsWindows())
        {
            if (GetSystemPowerStatus(out var status) != 0)
            { power = status.AcLineStatus switch { 0 => "battery", 1 => "AC", _ => "unknown" }; }
            if (PowerGetActiveScheme(0, out var pointer) == 0)
            {
                try { scheme = Marshal.PtrToStructure<Guid>(pointer).ToString(); }
                finally { _ = LocalFree(pointer); }
            }
        }
        // PublishAot=true может выключить dynamic code и у обычного CoreCLR build.
        // Наличие уже скомпилированных JIT-методов отличает этот случай от Native AOT.
        var jit = JitInfo.GetCompiledMethodCount() > 0;
        return string.Create(CultureInfo.InvariantCulture,
            $"measure-build: version {version}; configuration {configuration}; working tree {dirty}; " +
            $"RuntimeFeature.IsDynamicCodeSupported {RuntimeFeature.IsDynamicCodeSupported}; runtime {(jit ? "JIT" : "AOT")}; " +
            $"binary SHA256 {BinaryHash(assembly)}; UTC {DateTime.UtcNow:O}; power {power}; power scheme {scheme}");
    }

    // В JIT хэшируем DLL, в Native AOT — исполняемый файл. Assembly.Location там пуст.
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("SingleFile", "IL3000", Justification = "Пустой Assembly.Location в AOT/single-file явно заменяется ProcessPath")]
    private static string BinaryHash(Assembly assembly)
    {
        var path = string.IsNullOrEmpty(assembly.Location) ? Environment.ProcessPath : assembly.Location;
        if (string.IsNullOrEmpty(path)) { return "unknown"; }
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    public static TickCounters Counters() => new(ThreadCpuTicks(), GC.GetTotalPauseDuration(),
        GC.GetAllocatedBytesForCurrentThread(), JitInfo.GetCompilationTime());

    private static long ThreadCpuTicks() => OperatingSystem.IsWindows()
        && GetThreadTimes(GetCurrentThread(), out _, out _, out var kernel, out var user) != 0 ? kernel + user : -1;

    public static string SlowTick(string name, long started, double elapsed, in TickCounters before)
    {
        var after = Counters();
        var cpu = before.CpuTicks < 0 || after.CpuTicks < 0 ? "unknown"
            : ((after.CpuTicks - before.CpuTicks) / (double)TimeSpan.TicksPerMillisecond).ToString("0.###", CultureInfo.InvariantCulture);
        return string.Create(CultureInfo.InvariantCulture,
            $"slow-tick: {name}; {elapsed:0.###} ms; thread CPU {cpu} ms; " +
            $"JIT global {(after.Jit - before.Jit).TotalMilliseconds:0.###} ms; " +
            $"GC pause {(after.Pause - before.Pause).TotalMilliseconds:0.###} ms; allocated {after.Allocated - before.Allocated} B; timestamp {started}");
    }

    internal readonly record struct TickCounters(long CpuTicks, TimeSpan Pause, long Allocated, TimeSpan Jit);

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte AcLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public uint BatteryLifeTime, BatteryFullLifeTime;
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentThread();
    [LibraryImport("kernel32.dll")]
    private static partial int GetThreadTimes(nint thread, out long creation, out long exit, out long kernel, out long user);
    [LibraryImport("kernel32.dll")]
    private static partial int GetSystemPowerStatus(out PowerStatus status);
    [LibraryImport("powrprof.dll")]
    private static partial uint PowerGetActiveScheme(nint root, out nint scheme);
    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint memory);
}
