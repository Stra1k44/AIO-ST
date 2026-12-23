using AIO.St.Stress.Models;

namespace AIO.St.App.ViewModels;

/// <summary>
/// Visibility rules for the stress test ("Что тестируем" / "Режим" / "Дополнительно") parameter fields.
/// Pure classifier with no WPF dependencies so it can be unit-tested directly.
/// </summary>
public static class StressViewOptions
{
    /// <summary>CPU family: max CPU temperature, Data set and the thread/cycle expander apply.</summary>
    public static bool ShowCpuOptions(StressKind kind) => kind switch
    {
        StressKind.Cpu
            or StressKind.Integer
            or StressKind.Cache
            or StressKind.Linpack
            or StressKind.CpuRam
            or StressKind.All => true,
        _ => false,
    };

    /// <summary>GPU family: max GPU temperature applies.</summary>
    public static bool ShowGpuOptions(StressKind kind) => kind switch
    {
        StressKind.Gpu
            or StressKind.GpuVariable
            or StressKind.GpuAdaptive
            or StressKind.GpuCompute
            or StressKind.GpuD3D11
            or StressKind.Vram
            or StressKind.All => true,
        _ => false,
    };

    /// <summary>Thread / fixed threads / cycle start / cycle seconds expander: CPU family (incl. All) only.</summary>
    public static bool ShowThreadOptions(StressKind kind) => ShowCpuOptions(kind);
}
