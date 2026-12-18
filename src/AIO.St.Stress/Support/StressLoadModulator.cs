using System.Diagnostics;
using AIO.St.Stress.Models;

namespace AIO.St.Stress.Support;

/// <summary>
/// Модулятор нагрузки Variable-режима (аналог OCCT Variable load): нагрузка циклична во времени,
/// а не 100% постоянно. Цикл 4 с: 3 с полная нагрузка (100%) → 1 с спад/пауза (15%),
/// переходы плавные (0.25 с). Один экземпляр создаёт <see cref="StressTestRunner"/> на прогон
/// и кладёт в <see cref="StressConfig.LoadModulator"/>; движки при прямом вызове создают его
/// сами через <see cref="Ensure"/>.
///
/// Рабочие потоки движков в своём цикле вызывают:
///  - <see cref="Throttle"/> — для мелких шагов (SIMD-чанки, memory ops, 4K IO): в паузе поток
///    спит по duty-cycle (работает долю LoadPct от окна 50 мс), в рабочей фазе — без изменений;
///  - <see cref="WaitForActive"/> — для крупных шагов (диск 64 МБ, LU-разложение): ждёт начало
///    фазы полной нагрузки, чтобы не начинать тяжёлую операцию в паузе.
/// </summary>
public sealed class StressLoadModulator
{
    /// <summary>Длина цикла, с: полная нагрузка + пауза.</summary>
    public const double CycleSeconds = 4.0;
    /// <summary>Длительность паузы (спада) в конце цикла, с.</summary>
    public const double RestSeconds = 1.0;
    /// <summary>Остаточная нагрузка в паузе, %.</summary>
    public const double RestLoadPct = 15.0;
    /// <summary>Длительность плавного перехода 100% ↔ 15% в начале и конце паузы, с.</summary>
    public const double RampSeconds = 0.25;

    private const double WindowMs = 50.0;      // окно duty-cycle для Throttle
    private const double SliceMs = 10.0;       // максимальный шаг сна
    private const double FullLoadPct = 99.5;   // порог «полная нагрузка»

    private readonly long _startTimestamp;
    private readonly bool _enabled;

    public StressLoadModulator(bool enabled = true)
    {
        _enabled = enabled;
        _startTimestamp = Stopwatch.GetTimestamp();
    }

    /// <summary>true — модуляция включена (LoadType == Variable); false — всегда 100%.</summary>
    public bool Enabled => _enabled;

    public double ElapsedSeconds =>
        (Stopwatch.GetTimestamp() - _startTimestamp) / (double)Stopwatch.Frequency;

    /// <summary>Текущая целевая загрузка, 0..100 (100 в рабочей фазе, 15 в паузе, плавные переходы).</summary>
    public double CurrentLoadPct => _enabled ? LoadPctAt(ElapsedSeconds) : 100.0;

    /// <summary>Целевая нагрузка на момент <paramref name="seconds"/> от старта модулятора.</summary>
    public static double LoadPctAt(double seconds)
    {
        double phase = seconds % CycleSeconds;
        if (phase < 0) phase += CycleSeconds;

        double active = CycleSeconds - RestSeconds; // 3.0 с
        if (phase < active - RampSeconds) return 100.0;
        if (phase < active)
        {
            double t = (phase - (active - RampSeconds)) / RampSeconds;
            return 100.0 + (RestLoadPct - 100.0) * t;
        }
        double restEnd = CycleSeconds - RampSeconds;
        if (phase < restEnd) return RestLoadPct;
        double t2 = (phase - restEnd) / RampSeconds;
        return RestLoadPct + (100.0 - RestLoadPct) * t2;
    }

    /// <summary>
    /// Притормозить рабочий поток в фазе спада/паузы (duty-cycle: работает долю LoadPct
    /// от окна 50 мс, остальное окно спит). В фазе полной нагрузки возвращается сразу.
    /// </summary>
    public void Throttle(CancellationToken ct = default)
    {
        if (!_enabled) return;

        while (true)
        {
            if (ct.CanBeCanceled && ct.IsCancellationRequested) return;

            double now = ElapsedSeconds;
            double load = LoadPctAt(now);
            if (load >= FullLoadPct) return;

            double frac = Math.Clamp(load, 0.0, 100.0) / 100.0;
            double pos = (now * 1000.0) % WindowMs;
            if (pos < frac * WindowMs) return; // рабочее окно текущего duty-cycle

            double sleepMs = Math.Min(WindowMs - pos, SliceMs);
            Sleep((int)Math.Ceiling(Math.Max(1.0, sleepMs)), ct);
        }
    }

    /// <summary>
    /// Дождаться фазы полной нагрузки — для операций с крупным шагом (диск, LU-разложение),
    /// которые нельзя дробить: в паузе новая операция не начинается.
    /// </summary>
    public void WaitForActive(CancellationToken ct = default)
    {
        if (!_enabled) return;

        while (LoadPctAt(ElapsedSeconds) < FullLoadPct)
        {
            if (ct.CanBeCanceled && ct.IsCancellationRequested) return;
            Sleep((int)SliceMs, ct);
        }
    }

    private static void Sleep(int ms, CancellationToken ct)
    {
        if (ct.CanBeCanceled)
        {
            try { ct.WaitHandle.WaitOne(ms); } catch { }
        }
        else
        {
            try { Thread.Sleep(ms); } catch { }
        }
    }

    /// <summary>
    /// Модулятор для конфига: null для Steady; для Variable — общий экземпляр из
    /// <see cref="StressConfig.LoadModulator"/> (его создаёт раннер), либо новый, если движок
    /// запущен напрямую без раннера.
    /// </summary>
    public static StressLoadModulator? Ensure(StressConfig? cfg)
    {
        if (cfg == null || cfg.LoadType != StressLoadType.Variable) return null;
        return cfg.LoadModulator ??= new StressLoadModulator();
    }
}
