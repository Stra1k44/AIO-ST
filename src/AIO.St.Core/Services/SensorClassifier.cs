using System.Text.RegularExpressions;
using AIO.St.Core.Models;

namespace AIO.St.Core.Services;

/// <summary>
/// Single source of truth for classifying sensors into CPU / GPU / memory.
/// <para>
/// The hardware type reported by LibreHardwareMonitor (<see cref="SensorItem.HardwareType"/>)
/// has priority whenever it is present: an APU named "AMD Ryzen 3 3200U with Radeon
/// Vega Mobile Gfx" is Cpu, while "AMD Radeon(TM) Vega 3 Graphics" is Gpu.
/// </para>
/// <para>
/// When the type is missing, a name heuristic is used. CPU is checked first and
/// wins for APU names ("... with Radeon ... Graphics"), unless the hardware name
/// explicitly says GPU/NVIDIA/GeForce. Only then is GPU checked. A CPU-hardware
/// sensor named "GFX" is the iGPU temperature inside an APU and is excluded from
/// CPU (and never treated as GPU).
/// </para>
/// </summary>
public static class SensorClassifier
{
    private static readonly Regex CpuWords = new(
        @"\b(Ryzen|Athlon|Threadripper|EPYC|FX|Processor|CPU|Core)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly string[] ExplicitGpuMarkers = { "GPU", "NVIDIA", "GeForce" };
    private static readonly string[] GpuMarkers = { "GPU", "NVIDIA", "Radeon", "GeForce", "Graphics" };
    private static readonly string[] MemoryMarkers = { "Memory", "RAM" };

    public static bool IsCpu(SensorItem? sensor)
    {
        if (sensor is null) return false;

        string hardwareType = (sensor.HardwareType ?? string.Empty).Trim();
        if (hardwareType.Length > 0)
            return IsCpuType(hardwareType) && !IsGfxSensor(sensor.Name);

        return IsCpuHardwareFallback(sensor.Hardware) && !IsGfxSensor(sensor.Name);
    }

    public static bool IsGpu(SensorItem? sensor)
    {
        if (sensor is null) return false;

        string hardwareType = (sensor.HardwareType ?? string.Empty).Trim();
        if (hardwareType.Length > 0)
            return IsGpuType(hardwareType);

        // CPU (including APU names with Radeon/Graphics) wins over GPU when no type is known.
        if (IsCpuHardwareFallback(sensor.Hardware)) return false;
        return ContainsAny(sensor.Hardware, GpuMarkers);
    }

    public static bool IsMemory(SensorItem? sensor)
    {
        if (sensor is null) return false;

        string hardwareType = (sensor.HardwareType ?? string.Empty).Trim();
        if (hardwareType.Length > 0)
            return IsMemoryType(hardwareType);

        return ContainsAny(sensor.Hardware, MemoryMarkers);
    }

    /// <summary>True for iGPU sensor ("GFX") found on an APU CPU hardware — not a CPU temperature.</summary>
    public static bool IsGfxSensor(string? name)
    {
        string n = (name ?? string.Empty).Trim();
        return n.Equals("GFX", StringComparison.OrdinalIgnoreCase)
               || n.StartsWith("GFX ", StringComparison.OrdinalIgnoreCase)
               || n.StartsWith("GFX#", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsCpuType(string type) =>
        type.Equals("Cpu", StringComparison.OrdinalIgnoreCase)
        || type.StartsWith("Cpu", StringComparison.OrdinalIgnoreCase);

    private static bool IsGpuType(string type) =>
        type.Equals("Gpu", StringComparison.OrdinalIgnoreCase)
        || type.StartsWith("Gpu", StringComparison.OrdinalIgnoreCase);

    private static bool IsMemoryType(string type) =>
        type.Equals("Memory", StringComparison.OrdinalIgnoreCase)
        || type.Equals("RAM", StringComparison.OrdinalIgnoreCase);

    private static bool IsCpuHardwareFallback(string? hardware)
    {
        string hw = hardware ?? string.Empty;
        if (hw.Length == 0) return false;
        // Explicit GPU names are never CPU, even if they contain "Core" or "FX".
        if (ContainsAny(hw, ExplicitGpuMarkers)) return false;
        return CpuWords.IsMatch(hw);
    }

    private static bool ContainsAny(string? text, string[] markers)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (var marker in markers)
        {
            if (text.Contains(marker, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}
