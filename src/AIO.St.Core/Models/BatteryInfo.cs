namespace AIO.St.Core.Models;

/// <summary>
/// Battery / UPS summary collected through WMI (Win32_Battery + Win32_PortableBattery).
/// When the machine has no battery (desktop) <see cref="Present"/> stays false and every
/// other field keeps its neutral default.
/// </summary>
public sealed class BatteryInfo
{
    public bool Present { get; set; }
    public string Name { get; set; } = "";
    public string Manufacturer { get; set; } = "";

    /// <summary>EstimatedChargeRemaining, % (0..100). Null when unknown.</summary>
    public double? ChargePct { get; set; }

    /// <summary>FullChargeCapacity / DesignCapacity * 100, % (0..100). Null when capacities are unavailable.</summary>
    public double? HealthPct { get; set; }

    /// <summary>Wear = 100 - HealthPct, % (0..100). Null when <see cref="HealthPct"/> is unknown.</summary>
    public double? WearPct => HealthPct.HasValue ? Math.Round(100.0 - HealthPct.Value, 1) : null;

    /// <summary>Human-readable Win32_Battery.BatteryStatus (RU).</summary>
    public string Status { get; set; } = "";

    /// <summary>Raw Win32_Battery.BatteryStatus code.</summary>
    public int StatusCode { get; set; }

    /// <summary>Win32_PortableBattery.DesignCapacity, mWh.</summary>
    public long DesignCapacity { get; set; }

    /// <summary>Win32_PortableBattery.FullChargeCapacity, mWh.</summary>
    public long FullChargeCapacity { get; set; }

    /// <summary>Win32_Battery.DesignVoltage converted from mV to V.</summary>
    public double? Voltage { get; set; }

    /// <summary>Battery cycle count (BATTERY_INFORMATION.CycleCount / battery report); 0 = not reported.</summary>
    public int CycleCount { get; set; }
}
