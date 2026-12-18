using AIO.St.Stress.Models;
using AIO.St.Stress.Support;

namespace AIO.St.App.Services;

/// <summary>Result of feeding one sample through <see cref="StressAlertService"/>.</summary>
public sealed class ThrottleAlertResult
{
    public static readonly ThrottleAlertResult None = new();

    /// <summary>Events detected on this sample (usually 0 or 1; a big clock drop can yield several kinds).</summary>
    public IReadOnlyList<ThrottlingEvent> NewEvents { get; init; } = Array.Empty<ThrottlingEvent>();

    /// <summary>True when a tray toast (and sound) should be shown — already rate-limited by the cooldown.</summary>
    public bool ToastDue { get; init; }

    /// <summary>Total events detected since the last reset.</summary>
    public int TotalEvents { get; init; }

    public double PeakClockMhz { get; init; }
    public double MinClockMhz { get; init; }
    public double MaxTempC { get; init; }

    public bool HasNewEvents => NewEvents.Count > 0;
}

/// <summary>
/// Real-time throttling alerting for a stress run. Wraps <see cref="ThrottlingDetector"/>,
/// extracts only the newly detected events on each sample, and rate-limits tray toasts to at
/// most one per <see cref="DefaultToastCooldown"/> (15 s) so a sustained episode does not spam.
/// Logging and the badge counter are not throttled: every new event is reported once.
/// No WPF / localization dependencies — pure logic, unit-testable.
/// </summary>
public sealed class StressAlertService
{
    public static readonly TimeSpan DefaultToastCooldown = TimeSpan.FromSeconds(15);

    private readonly ThrottlingDetector _detector;
    private readonly Func<DateTime> _utcNow;
    private readonly TimeSpan _toastCooldown;
    private readonly object _sync = new();

    private int _seenEvents;
    private DateTime _lastToastUtc = DateTime.MinValue;
    private bool _toastShown;

    public StressAlertService(ThrottlingDetector? detector = null, Func<DateTime>? utcNow = null, TimeSpan? toastCooldown = null)
    {
        _detector = detector ?? new ThrottlingDetector();
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _toastCooldown = toastCooldown ?? DefaultToastCooldown;
    }

    public ThrottlingDetector Detector => _detector;

    public int EventCount
    {
        get { lock (_sync) return _detector.Count; }
    }

    public bool Detected => EventCount > 0;

    /// <summary>
    /// Feeds one sample to the detector and returns the events discovered by this sample.
    /// Sets <see cref="ThrottleAlertResult.ToastDue"/> when at least one new event appeared and
    /// the cooldown since the previous toast has elapsed (the very first event always toasts).
    /// Null samples or samples without clock/temperature data produce no events.
    /// </summary>
    public ThrottleAlertResult Observe(StressSample? sample)
    {
        if (sample is null) return ThrottleAlertResult.None;

        lock (_sync)
        {
            _detector.Observe(sample);

            var all = _detector.Events;
            int total = all.Count;
            if (total <= _seenEvents) return ThrottleAlertResult.None;

            var fresh = new List<ThrottlingEvent>(total - _seenEvents);
            for (int i = _seenEvents; i < total; i++) fresh.Add(all[i]);
            _seenEvents = total;

            var now = _utcNow();
            bool due = !_toastShown || now - _lastToastUtc >= _toastCooldown;
            if (due)
            {
                _toastShown = true;
                _lastToastUtc = now;
            }

            return new ThrottleAlertResult
            {
                NewEvents = fresh,
                ToastDue = due,
                TotalEvents = total,
                PeakClockMhz = _detector.PeakClockMhz,
                MinClockMhz = _detector.MinClockMhz,
                MaxTempC = _detector.MaxTempC
            };
        }
    }

    /// <summary>Drops detector state, event counter and toast cooldown (call at start and end of a run).</summary>
    public void Reset()
    {
        lock (_sync)
        {
            _detector.Reset();
            _seenEvents = 0;
            _lastToastUtc = DateTime.MinValue;
            _toastShown = false;
        }
    }
}
