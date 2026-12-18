namespace AIO.St.Core.Services;

/// <summary>Health areas the score is split into (matches VerdictService areas).</summary>
public enum HealthAxis
{
    Smart = 0,
    Stress = 1,
    Sensors = 2,
    Events = 3,
    Battery = 4,
    Devices = 5
}

/// <summary>Severity of one verdict line (mirrors VerdictStatus without referencing AIO.St.Stress).</summary>
public enum HealthSeverity
{
    Ok = 0,
    Warning = 1,
    Critical = 2,
    Unknown = 3
}

/// <summary>Overall grade: Отлично / Хорошо / Есть замечания / Плохо.</summary>
public enum HealthLevel
{
    Excellent = 0,
    Good = 1,
    Fair = 2,
    Poor = 3
}

/// <summary>One verdict line fed into the health score (area + severity).</summary>
public sealed class HealthSignal
{
    public HealthAxis Axis { get; set; }
    public HealthSeverity Severity { get; set; }
    public string Text { get; set; } = "";
}

/// <summary>Per-axis result: 0..100 plus the penalties that produced it.</summary>
public sealed class HealthAxisScore
{
    public HealthAxis Axis { get; set; }
    public int Score { get; set; } = HealthScoreService.MaxScore;

    /// <summary>Points deducted on this axis (WarningPenalty * Warnings + CriticalPenalty * Criticals).</summary>
    public double Penalty { get; set; }

    public int OkCount { get; set; }
    public int Warnings { get; set; }
    public int Criticals { get; set; }
    public int Unknowns { get; set; }

    /// <summary>At least one Ok/Warning/Critical line — axes with only Unknown lines are not penalized or weighted.</summary>
    public bool HasData { get; set; }

    /// <summary>Normalized weight actually used in the overall score (0 when the axis has no data).</summary>
    public double Weight { get; set; }
}

/// <summary>Overall health score: 0..100, grade, colour and the per-axis breakdown.</summary>
public sealed class HealthScoreResult
{
    public int Score { get; set; } = HealthScoreService.MaxScore;
    public HealthLevel Level { get; set; } = HealthLevel.Excellent;

    /// <summary>Hex colour for the level (#3FB950 / #8BC34A / #D29922 / #F85149).</summary>
    public string Color { get; set; } = HealthScoreService.ColorExcellent;

    /// <summary>True when at least one axis had a known (Ok/Warning/Critical) verdict line.</summary>
    public bool HasData { get; set; }

    public int Warnings { get; set; }
    public int Criticals { get; set; }
    public int Unknowns { get; set; }

    /// <summary>All axes in canonical order (Smart, Stress, Sensors, Events, Battery, and Devices when present).</summary>
    public List<HealthAxisScore> Axes { get; set; } = new();

    public HealthAxisScore? Axis(HealthAxis axis) => Axes.FirstOrDefault(a => a.Axis == axis);

    /// <summary>History snapshot breakdown: axis key → score, only for axes that had data.</summary>
    public Dictionary<string, int> Breakdown()
    {
        var map = new Dictionary<string, int>();
        foreach (var a in Axes)
        {
            if (!a.HasData) continue;
            map[HealthScoreService.AxisKey(a.Axis)] = a.Score;
        }
        return map;
    }
}

/// <summary>
/// Health Score 0..100 built from verdict lines (VerdictService output mapped to <see cref="HealthSignal"/>).
///
/// Formula (documented on purpose — every number is a constant below):
///   1. Per axis: start at 100, subtract WarningPenalty (15) for every Warning line and
///      CriticalPenalty (40) for every Critical line; clamp to 0..100.
///        axis.Score = clamp(100 - 15*W - 40*C, 0, 100)
///      Unknown lines are never penalized: an axis that only has Unknown lines keeps Score = 100
///      but is marked HasData = false and gets Weight = 0 (excluded from the overall score).
///   2. Axis weights: Smart 0.25, Stress 0.25, Sensors 0.20, Events 0.15, Battery 0.10,
///      Devices 0.05 (Devices only when the verdict has problem-device lines, Battery only when
///      a battery is present). Weights are renormalized over axes with HasData:
///        Overall = round( sum(Weight_i * Score_i) / sum(Weight_i) )
///      If no axis has data (empty input) the overall score is 100 and nothing throws.
///   3. Grade:
///        Poor (Плохо)            — any Critical line, or score < 50, or some axis score < 50;
///        Excellent (Отлично)     — score >= 90 and no Warning/Critical lines;
///        Good (Хорошо)           — score >= 75 and no axis below 60;
///        Fair (Есть замечания)   — everything else (warnings present / score 75..89).
///   4. Colour: Excellent #3FB950, Good #8BC34A, Fair #D29922, Poor #F85149.
/// </summary>
public sealed class HealthScoreService
{
    public const int MaxScore = 100;
    public const int WarningPenalty = 15;
    public const int CriticalPenalty = 40;

    public const int ExcellentMinScore = 90;
    public const int GoodMinScore = 75;
    public const int FairMinScore = 50;
    public const int GoodMinAxisScore = 60;

    public const string ColorExcellent = "#3FB950";
    public const string ColorGood = "#8BC34A";
    public const string ColorFair = "#D29922";
    public const string ColorPoor = "#F85149";
    public const string ColorUnknown = "#8B95A7";

    private static readonly (HealthAxis Axis, double Weight)[] WeightTable =
    {
        (HealthAxis.Smart, 0.25),
        (HealthAxis.Stress, 0.25),
        (HealthAxis.Sensors, 0.20),
        (HealthAxis.Events, 0.15),
        (HealthAxis.Battery, 0.10),
        (HealthAxis.Devices, 0.05)
    };

    private static readonly HealthAxis[] BaseAxes =
    {
        HealthAxis.Smart, HealthAxis.Stress, HealthAxis.Sensors, HealthAxis.Events, HealthAxis.Battery
    };

    /// <summary>Weight of an axis before normalization (0 for an unknown enum value).</summary>
    public static double AxisWeight(HealthAxis axis)
    {
        foreach (var (a, w) in WeightTable)
            if (a == axis) return w;
        return 0;
    }

    /// <summary>Stable lower-case axis key used in JSON history ("smart", "stress", ...).</summary>
    public static string AxisKey(HealthAxis axis) => axis switch
    {
        HealthAxis.Smart => "smart",
        HealthAxis.Stress => "stress",
        HealthAxis.Sensors => "sensors",
        HealthAxis.Events => "events",
        HealthAxis.Battery => "battery",
        HealthAxis.Devices => "devices",
        _ => axis.ToString().ToLowerInvariant()
    };

    /// <summary>Default (Russian) axis caption; the UI localizes it via keys health_axis_*.</summary>
    public static string AxisTitle(HealthAxis axis) => axis switch
    {
        HealthAxis.Smart => "SMART",
        HealthAxis.Stress => "Стресс-тесты",
        HealthAxis.Sensors => "Датчики",
        HealthAxis.Events => "Журнал событий",
        HealthAxis.Battery => "Батарея",
        HealthAxis.Devices => "Устройства",
        _ => axis.ToString()
    };

    /// <summary>Default (Russian) level caption; the UI localizes it via keys health_level_*.</summary>
    public static string LevelTitle(HealthLevel level) => level switch
    {
        HealthLevel.Excellent => "Отлично",
        HealthLevel.Good => "Хорошо",
        HealthLevel.Fair => "Есть замечания",
        HealthLevel.Poor => "Плохо",
        _ => "Нет данных"
    };

    /// <summary>Level colour as a hex string.</summary>
    public static string ColorForLevel(HealthLevel level) => level switch
    {
        HealthLevel.Excellent => ColorExcellent,
        HealthLevel.Good => ColorGood,
        HealthLevel.Fair => ColorFair,
        HealthLevel.Poor => ColorPoor,
        _ => ColorUnknown
    };

    /// <summary>Colour for an arbitrary 0..100 score (used for axis bars).</summary>
    public static string ColorForScore(int score)
    {
        if (score >= 85) return ColorExcellent;
        if (score >= 70) return ColorGood;
        if (score >= FairMinScore) return ColorFair;
        return ColorPoor;
    }

    /// <summary>
    /// Computes the health score from verdict lines. Accepts null/empty and never throws:
    /// an empty input yields Score = 100, HasData = false and the five base axes with HasData = false.
    /// </summary>
    public HealthScoreResult Compute(IEnumerable<HealthSignal?>? signals)
    {
        var counts = new Dictionary<HealthAxis, (int Ok, int Warn, int Crit, int Unknown)>();
        foreach (var axis in BaseAxes) counts[axis] = default;
        bool anyDevices = false;

        if (signals is not null)
        {
            foreach (var s in signals)
            {
                if (s is null) continue;
                if (s.Axis == HealthAxis.Devices) anyDevices = true;
                if (!counts.TryGetValue(s.Axis, out var c))
                {
                    c = default;
                }
                switch (s.Severity)
                {
                    case HealthSeverity.Ok: c.Ok++; break;
                    case HealthSeverity.Warning: c.Warn++; break;
                    case HealthSeverity.Critical: c.Crit++; break;
                    default: c.Unknown++; break;
                }
                counts[s.Axis] = c;
            }
        }

        var result = new HealthScoreResult();

        double weightedSum = 0, weightSum = 0;
        bool anyWarning = false, anyCritical = false, anyAxisBelowFair = false, hasData = false;

        foreach (var (axis, rawWeight) in WeightTable)
        {
            if (axis == HealthAxis.Devices && !anyDevices) continue;

            counts.TryGetValue(axis, out var c);
            int known = c.Ok + c.Warn + c.Crit;
            bool hasAxisData = known > 0;

            double penalty = WarningPenalty * c.Warn + CriticalPenalty * c.Crit;
            int score = hasAxisData
                ? (int)Math.Clamp(MaxScore - penalty, 0, MaxScore)
                : MaxScore;

            var axisScore = new HealthAxisScore
            {
                Axis = axis,
                Score = score,
                Penalty = penalty,
                OkCount = c.Ok,
                Warnings = c.Warn,
                Criticals = c.Crit,
                Unknowns = c.Unknown,
                HasData = hasAxisData,
                Weight = hasAxisData ? rawWeight : 0
            };
            result.Axes.Add(axisScore);

            result.Warnings += c.Warn;
            result.Criticals += c.Crit;
            result.Unknowns += c.Unknown;
            if (c.Warn > 0) anyWarning = true;
            if (c.Crit > 0) anyCritical = true;
            if (hasAxisData && score < FairMinScore) anyAxisBelowFair = true;

            if (hasAxisData)
            {
                hasData = true;
                weightedSum += rawWeight * score;
                weightSum += rawWeight;
                axisScore.Weight = rawWeight;
            }
        }

        // Normalized axis weights for display/debugging.
        if (weightSum > 0)
        {
            foreach (var a in result.Axes)
                if (a.HasData) a.Weight = a.Weight / weightSum;
        }

        int overall = weightSum > 0
            ? (int)Math.Round(weightedSum / weightSum, MidpointRounding.AwayFromZero)
            : MaxScore;
        overall = Math.Clamp(overall, 0, MaxScore);

        result.Score = overall;
        result.HasData = hasData;

        HealthLevel level;
        if (anyCritical || overall < FairMinScore || anyAxisBelowFair)
            level = HealthLevel.Poor;
        else if (overall >= ExcellentMinScore && !anyWarning)
            level = HealthLevel.Excellent;
        else if (overall >= GoodMinScore && !result.Axes.Any(a => a.HasData && a.Score < GoodMinAxisScore))
            level = HealthLevel.Good;
        else
            level = HealthLevel.Fair;

        result.Level = level;
        result.Color = ColorForLevel(level);
        return result;
    }
}
