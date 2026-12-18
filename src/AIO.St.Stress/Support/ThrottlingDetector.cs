using System.Globalization;
using AIO.St.Stress.Models;

namespace AIO.St.Stress.Support;

/// <summary>Тип обнаруженного троттлинга.</summary>
public enum ThrottlingKind
{
    /// <summary>Частотный: Clock &lt; 85% пика при LoadPct ≥ 90 и TempC ≥ 70 дольше 2 сэмплов подряд.</summary>
    Frequency,
    /// <summary>Температурный: TempC ≥ 95 °C.</summary>
    Temperature,
    /// <summary>Общий: падение Clock больше чем на 15% от пика.</summary>
    General
}

/// <summary>Краткая запись одного эпизода троттлинга (для отчёта/UI).</summary>
public sealed class ThrottlingEvent
{
    public ThrottlingKind Kind { get; init; }
    /// <summary>Метка времени сэмпла (StressSample.Seconds).</summary>
    public double TimestampSeconds { get; init; }
    public double ClockMhz { get; init; }
    public double TempC { get; init; }
    public double LoadPct { get; init; }
}

/// <summary>
/// Детектор троттлинга «на лету» по потоку <see cref="StressSample"/>.
/// Пик частоты — максимум виденного Clock, поэтому детектор работает в один проход.
/// События считаются по фронту (rising edge): один длящийся эпизод = одно событие,
/// после снятия условия детектор снова готов к срабатыванию.
/// Нет данных (Clock/Temp = 0, NaN, Infinity, сэмпл null) — детектор не падает и просто
/// игнорирует такие значения; без Clock не будет частотных/общих событий, без Temp —
/// температурных и частотных (частотный требует Temp ≥ 70).
/// </summary>
public sealed class ThrottlingDetector
{
    /// <summary>Порог падения: Clock &lt; 0.85 × пик (т.е. падение &gt; 15%).</summary>
    public const double ClockDropRatio = 0.85;
    public const double MinLoadPct = 90.0;
    public const double MinTempForFrequencyC = 70.0;
    public const double MaxTempThresholdC = 95.0;
    /// <summary>«Дольше 2 сэмплов» — условие должно выполняться 3 сэмпла подряд.</summary>
    public const int MinSamplesForFrequency = 3;

    private readonly object _sync = new();
    private readonly List<ThrottlingEvent> _events = new();

    private double _peakClockMhz;
    private double _minClockMhz = double.MaxValue;
    private double _maxTempC;
    private bool _hasClock;
    private bool _hasTemp;
    private double _firstSeconds = -1;
    private double _lastSeconds = -1;

    private int _freqStreak;
    private bool _freqActive;
    private bool _tempActive;
    private bool _generalActive;

    /// <summary>Список событий в порядке обнаружения.</summary>
    public IReadOnlyList<ThrottlingEvent> Events
    {
        get { lock (_sync) return _events.ToArray(); }
    }

    public int Count
    {
        get { lock (_sync) return _events.Count; }
    }

    public bool Detected => Count > 0;

    /// <summary>Максимум виденного Clock, МГц (0 — данных не было).</summary>
    public double PeakClockMhz
    {
        get { lock (_sync) return _hasClock ? _peakClockMhz : 0; }
    }

    /// <summary>Минимум виденного Clock, МГц (0 — данных не было).</summary>
    public double MinClockMhz
    {
        get { lock (_sync) return _hasClock ? _minClockMhz : 0; }
    }

    /// <summary>Максимум виденной температуры CPU, °C (0 — данных не было).</summary>
    public double MaxTempC
    {
        get { lock (_sync) return _hasTemp ? _maxTempC : 0; }
    }

    /// <summary>Время первого события, с (от начала прогона); -1 — событий не было.</summary>
    public double FirstEventSeconds
    {
        get { lock (_sync) return _firstSeconds; }
    }

    /// <summary>Время последнего события, с; -1 — событий не было.</summary>
    public double LastEventSeconds
    {
        get { lock (_sync) return _lastSeconds; }
    }

    public bool HasClockData
    {
        get { lock (_sync) return _hasClock; }
    }

    public bool HasTemperatureData
    {
        get { lock (_sync) return _hasTemp; }
    }

    public void Observe(StressSample? sample)
    {
        if (sample == null) return;
        lock (_sync) ObserveCore(sample);
    }

    public void ObserveRange(IEnumerable<StressSample>? samples)
    {
        if (samples == null) return;
        foreach (var s in samples)
        {
            if (s != null) Observe(s);
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _events.Clear();
            _peakClockMhz = 0;
            _minClockMhz = double.MaxValue;
            _maxTempC = 0;
            _hasClock = false;
            _hasTemp = false;
            _firstSeconds = -1;
            _lastSeconds = -1;
            _freqStreak = 0;
            _freqActive = false;
            _tempActive = false;
            _generalActive = false;
        }
    }

    private void ObserveCore(StressSample s)
    {
        double clock = s.CpuClockMhz;
        bool clockOk = double.IsFinite(clock) && clock > 0;
        double temp = s.CpuTempC;
        // 255 — sentinel LHM «нет данных»; 0/отрицательные/мусор тоже считаем отсутствием данных.
        bool tempOk = double.IsFinite(temp) && temp > 0 && temp < 150;
        double load = double.IsFinite(s.CpuLoadPct) ? s.CpuLoadPct : 0;

        if (clockOk)
        {
            _hasClock = true;
            if (clock > _peakClockMhz) _peakClockMhz = clock;
            if (clock < _minClockMhz) _minClockMhz = clock;
        }
        if (tempOk)
        {
            _hasTemp = true;
            if (temp > _maxTempC) _maxTempC = temp;
        }

        bool dropped = clockOk && _peakClockMhz > 0 && clock < ClockDropRatio * _peakClockMhz;

        // (a) частотный троттлинг: падение > 15% при высокой нагрузке и нагреве, дольше 2 сэмплов.
        bool freqCond = dropped && load >= MinLoadPct && tempOk && temp >= MinTempForFrequencyC;
        if (freqCond)
        {
            _freqStreak++;
            if (_freqStreak >= MinSamplesForFrequency && !_freqActive)
            {
                AddEvent(ThrottlingKind.Frequency, s);
                _freqActive = true;
            }
        }
        else
        {
            _freqStreak = 0;
            _freqActive = false;
        }

        // (b) температурный троттлинг: TempC ≥ 95 °C.
        bool tempCond = tempOk && temp >= MaxTempThresholdC;
        if (tempCond)
        {
            if (!_tempActive)
            {
                AddEvent(ThrottlingKind.Temperature, s);
                _tempActive = true;
            }
        }
        else
        {
            _tempActive = false;
        }

        // (c) общий троттлинг: падение частоты > 15% от пика (без условий по нагрузке/температуре).
        if (dropped)
        {
            if (!_generalActive)
            {
                AddEvent(ThrottlingKind.General, s);
                _generalActive = true;
            }
        }
        else
        {
            _generalActive = false;
        }
    }

    private void AddEvent(ThrottlingKind kind, StressSample s)
    {
        if (_events.Count == 0) _firstSeconds = s.Seconds;
        _lastSeconds = s.Seconds;
        _events.Add(new ThrottlingEvent
        {
            Kind = kind,
            TimestampSeconds = s.Seconds,
            ClockMhz = s.CpuClockMhz,
            TempC = s.CpuTempC,
            LoadPct = s.CpuLoadPct
        });
    }

    /// <summary>
    /// Краткая сводка вида «троттлинг: 3 события, частота 4900→3850 МГц, 78 °C».
    /// Частотная часть выводится, только если были события по частоте (Frequency/General)
    /// и есть данные Clock; температурная — если есть данные Temp.
    /// </summary>
    public string BuildSummary()
    {
        lock (_sync)
        {
            var parts = new List<string>(3) { EventsPlural(_events.Count) };

            bool hasClockEvent = false;
            foreach (var e in _events)
            {
                if (e.Kind != ThrottlingKind.Temperature) { hasClockEvent = true; break; }
            }

            if (hasClockEvent && _hasClock && _peakClockMhz > 0 && _minClockMhz <= _peakClockMhz)
                parts.Add(FormattableString.Invariant($"частота {_peakClockMhz:0}→{_minClockMhz:0} МГц"));

            if (_hasTemp && _maxTempC > 0)
                parts.Add(FormattableString.Invariant($"{_maxTempC:0.#} °C"));

            return "троттлинг: " + string.Join(", ", parts);
        }
    }

    /// <summary>Число + «событие/события/событий» по правилам русского языка.</summary>
    public static string EventsPlural(int count)
    {
        int mod10 = count % 10;
        int mod100 = count % 100;
        string word = mod10 == 1 && mod100 != 11 ? "событие"
            : mod10 >= 2 && mod10 <= 4 && !(mod100 >= 12 && mod100 <= 14) ? "события"
            : "событий";
        return count.ToString(CultureInfo.InvariantCulture) + " " + word;
    }
}
