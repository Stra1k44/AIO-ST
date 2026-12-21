using AIO.St.Core.Models;

namespace AIO.St.Core.Services;

/// <summary>
/// Sensor layer on top of LibreHardwareMonitor. Never throws to the caller:
/// missing sensors, unavailable hardware or library errors are swallowed and
/// reflected only as missing readings.
/// </summary>
public sealed class SensorService : ISensorService
{
    public const int HistoryCapacity = 600;

    private readonly object _sync = new();
    private readonly List<SensorSnapshot> _history = new();
    private readonly Dictionary<string, Range> _ranges = new(StringComparer.Ordinal);
    private readonly List<SensorItem> _latest = new();

    private LibreHardwareMonitor.Hardware.Computer? _computer;
    private bool _opened;
    private bool _disposed;
    private long _updateCount;

    private struct Range
    {
        public double Min;
        public double Max;
    }

    public long UpdateCount
    {
        get { lock (_sync) { return _updateCount; } }
    }

    // ---------------------------------------------------------------- Open / Update

    public void Open()
    {
        lock (_sync)
        {
            if (_disposed || _opened) return;
            OpenCore();
        }
    }

    /// <summary>Must be called while holding <see cref="_sync"/>.</summary>
    private void OpenCore()
    {
        try
        {
            if (_computer == null)
            {
                var computer = new LibreHardwareMonitor.Hardware.Computer
                {
                    IsCpuEnabled = true,
                    IsGpuEnabled = true,
                    IsMotherboardEnabled = true,
                    IsMemoryEnabled = true,
                    IsStorageEnabled = true,
                    IsNetworkEnabled = true,
                    IsControllerEnabled = true,
                    IsBatteryEnabled = true
                };
                _computer = computer;
            }

            _opened = true;   // set before Open() so a partially failing Open does not retry forever
            _computer.Open();
        }
        catch (Exception ex)
        {
            _opened = true;
            Warn("Open", ex);
        }
    }

    public void Update()
    {
        lock (_sync)
        {
            if (_disposed) return;

            if (!_opened) OpenCore();

            var items = new List<SensorItem>(64);

            try
            {
                var computer = _computer;
                if (computer != null)
                {
                    var hardware = computer.Hardware;
                    if (hardware != null)
                    {
                        foreach (var hw in hardware)
                        {
                            if (hw == null) continue;
                            try
                            {
                                UpdateHardware(hw);
                                CollectHardware(hw, items);
                            }
                            catch (Exception ex) { Warn("hardware " + SafeName(hw), ex); }
                        }
                    }
                }
            }
            catch (Exception ex) { Warn("Update", ex); }

            try
            {
                _latest.Clear();
                _latest.AddRange(items);

                var snapshot = new SensorSnapshot
                {
                    Time = DateTime.Now,
                    Sensors = items
                };
                _history.Add(snapshot);
                while (_history.Count > HistoryCapacity) _history.RemoveAt(0);
            }
            catch (Exception ex) { Warn("history", ex); }

            _updateCount++;
        }
    }

    // ---------------------------------------------------------------- traversal

    private static void UpdateHardware(LibreHardwareMonitor.Hardware.IHardware hw)
    {
        try { hw.Update(); } catch { }

        LibreHardwareMonitor.Hardware.IHardware[]? subs = null;
        try { subs = hw.SubHardware?.ToArray(); } catch { }
        if (subs == null) return;

        foreach (var sub in subs)
        {
            if (sub == null) continue;
            try { UpdateHardware(sub); } catch { }
        }
    }

    /// <summary>Collects sensors of <paramref name="hw"/> and recursively of its sub-hardware.</summary>
    private void CollectHardware(LibreHardwareMonitor.Hardware.IHardware hw, List<SensorItem>? target)
    {
        if (target != null)
        {
            LibreHardwareMonitor.Hardware.ISensor[]? sensors = null;
            try { sensors = hw.Sensors?.ToArray(); } catch { }

            if (sensors != null)
            {
                string hwName = SafeName(hw);
                foreach (var sensor in sensors)
                {
                    if (sensor == null) continue;
                    try
                    {
                        var item = CreateItem(sensor, hwName);
                        if (item != null) target.Add(item);
                    }
                    catch { }
                }
            }
        }

        LibreHardwareMonitor.Hardware.IHardware[]? subs = null;
        try { subs = hw.SubHardware?.ToArray(); } catch { }
        if (subs == null) return;

        foreach (var sub in subs)
        {
            if (sub == null) continue;
            try { CollectHardware(sub, target); } catch { }
        }
    }

    private SensorItem? CreateItem(LibreHardwareMonitor.Hardware.ISensor sensor, string fallbackHardware)
    {
        float? raw = sensor.Value;
        if (!raw.HasValue) return null;
        float v = raw.Value;
        if (float.IsNaN(v) || float.IsInfinity(v)) return null;

        var kind = MapKind(sensor.SensorType);
        if (!kind.HasValue) return null;

        // LHM какое-то «нет данных» отдаёт мусорными числами (пример: GPU Memory Junction = 255 °C).
        // Такие значения не должны попадать в датчики, Min/Max и отчёт.
        if (!IsPlausible(kind.Value, v)) return null;

        string hardwareName = fallbackHardware;
        string hardwareType = "";
        try
        {
            var hw = sensor.Hardware;
            if (hw != null)
            {
                hardwareType = MapHardwareType(hw.HardwareType);
                var n = hw.Name;
                if (!string.IsNullOrWhiteSpace(n)) hardwareName = n;
            }
        }
        catch { }

        string name = "";
        try { name = sensor.Name ?? ""; } catch { }

        double value = v;
        // Contract key is "Hardware||Name"; the Kind is appended because LHM reuses
        // names like "GPU Core" for temperature, load and clock on the same hardware,
        // which would otherwise merge different sensors into one Min/Max range.
        string key = hardwareName + "||" + name + "||" + kind.Value;

        Range range;
        if (_ranges.TryGetValue(key, out range))
        {
            if (value < range.Min) range.Min = value;
            if (value > range.Max) range.Max = value;
        }
        else
        {
            range = new Range { Min = value, Max = value };
        }
        _ranges[key] = range;

        return new SensorItem
        {
            Hardware = hardwareName,
            HardwareType = hardwareType,
            Kind = kind.Value,
            Name = name,
            Value = value,
            Unit = UnitFor(kind.Value),
            Min = range.Min,
            Max = range.Max
        };
    }

    /// <summary>Отсекает sentinel-значения LHM (255 °C = «нет данных») и физически невозможные числа.</summary>
    private static bool IsPlausible(SensorKind kind, float v)
    {
        if (float.IsNaN(v) || float.IsInfinity(v)) return false;
        switch (kind)
        {
            case SensorKind.Temperature: return v > 0 && v < 150;
            case SensorKind.Voltage:     return v > 0 && v < 60;
            case SensorKind.Power:       return v >= 0 && v < 2000;
            case SensorKind.Load:        return v >= 0 && v <= 100.5;
            case SensorKind.Clock:       return v > 0 && v < 25000;
            case SensorKind.Fan:         return v >= 0 && v < 20000;
            case SensorKind.Data:        return true;
            default:                     return true;
        }
    }

    private static SensorKind? MapKind(LibreHardwareMonitor.Hardware.SensorType type)
    {
        switch (type)
        {
            case LibreHardwareMonitor.Hardware.SensorType.Temperature: return SensorKind.Temperature;
            case LibreHardwareMonitor.Hardware.SensorType.Voltage: return SensorKind.Voltage;
            case LibreHardwareMonitor.Hardware.SensorType.Power: return SensorKind.Power;
            case LibreHardwareMonitor.Hardware.SensorType.Load: return SensorKind.Load;
            case LibreHardwareMonitor.Hardware.SensorType.Clock: return SensorKind.Clock;
            case LibreHardwareMonitor.Hardware.SensorType.Fan: return SensorKind.Fan;
            case LibreHardwareMonitor.Hardware.SensorType.Data: return SensorKind.Data;
            default: return null;
        }
    }

    private static string UnitFor(SensorKind kind)
    {
        switch (kind)
        {
            case SensorKind.Temperature: return "\u00B0C";
            case SensorKind.Voltage: return "V";
            case SensorKind.Power: return "W";
            case SensorKind.Load: return "%";
            case SensorKind.Clock: return "MHz";
            case SensorKind.Fan: return "RPM";
            default: return "";
        }
    }

    // ---------------------------------------------------------------- queries

    public IReadOnlyList<SensorItem> GetAll()
    {
        lock (_sync)
        {
            var copy = new List<SensorItem>(_latest.Count);
            foreach (var item in _latest)
            {
                if (item != null) copy.Add(Clone(item));
            }
            return copy;
        }
    }

    public SensorSnapshot GetSnapshot()
    {
        lock (_sync)
        {
            if (_history.Count > 0)
            {
                var last = _history[_history.Count - 1];
                var copy = new SensorSnapshot { Time = last.Time, Sensors = new List<SensorItem>(last.Sensors.Count) };
                foreach (var s in last.Sensors)
                {
                    if (s != null) copy.Sensors.Add(Clone(s));
                }
                return copy;
            }

            var empty = new SensorSnapshot { Time = DateTime.Now, Sensors = new List<SensorItem>() };
            foreach (var s in _latest)
            {
                if (s != null) empty.Sensors.Add(Clone(s));
            }
            return empty;
        }
    }

    public IReadOnlyList<SensorSnapshot> GetHistory()
    {
        lock (_sync)
        {
            var result = new List<SensorSnapshot>(_history.Count);
            foreach (var snap in _history)
            {
                if (snap == null) continue;
                var copy = new SensorSnapshot { Time = snap.Time, Sensors = new List<SensorItem>(snap.Sensors.Count) };
                foreach (var s in snap.Sensors)
                {
                    if (s != null) copy.Sensors.Add(Clone(s));
                }
                result.Add(copy);
            }
            return result;
        }
    }

    private static string MapHardwareType(LibreHardwareMonitor.Hardware.HardwareType type)
    {
        switch (type)
        {
            case LibreHardwareMonitor.Hardware.HardwareType.Cpu: return "Cpu";
            case LibreHardwareMonitor.Hardware.HardwareType.GpuNvidia:
            case LibreHardwareMonitor.Hardware.HardwareType.GpuAmd:
            case LibreHardwareMonitor.Hardware.HardwareType.GpuIntel: return "Gpu";
            case LibreHardwareMonitor.Hardware.HardwareType.Memory: return "Memory";
            case LibreHardwareMonitor.Hardware.HardwareType.Motherboard: return "Mainboard";
            case LibreHardwareMonitor.Hardware.HardwareType.Storage: return "Storage";
            default: return type.ToString();
        }
    }

    private static SensorItem Clone(SensorItem s)
    {
        return new SensorItem
        {
            Hardware = s.Hardware,
            HardwareType = s.HardwareType,
            Kind = s.Kind,
            Name = s.Name,
            Value = s.Value,
            Unit = s.Unit,
            Min = s.Min,
            Max = s.Max
        };
    }

    // ---------------------------------------------------------------- lifetime

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            _opened = false;

            var computer = _computer;
            _computer = null;
            if (computer != null)
            {
                try { computer.Close(); } catch { }
                try { (computer as IDisposable)?.Dispose(); } catch { }
            }
        }
    }

    private static string SafeName(LibreHardwareMonitor.Hardware.IHardware hw)
    {
        try { return hw.Name ?? ""; } catch { return ""; }
    }

    private static void Warn(string where, Exception ex)
    {
        try { System.Diagnostics.Debug.WriteLine("[AIO-ST] SensorService " + where + ": " + ex.Message); }
        catch { }
    }
}
