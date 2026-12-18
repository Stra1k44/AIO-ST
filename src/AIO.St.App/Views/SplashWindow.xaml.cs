using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace AIO.St.App.Views;

public partial class SplashWindow : Window
{
    private const double Duration = 2.6;   // the star flies the whole line in 2.6 s
    private const double FadeOut = 0.5;    // soft fade after the end; then the cycle restarts
    private const double PathHeight = 64;

    // Same line as the app icon and the prototype (430 x 64 logical canvas).
    private static readonly (double X, double Y)[] Points =
    {
        (0, 34), (180, 34), (192, 22), (204, 54), (216, 8), (229, 34), (430, 34)
    };

    private static readonly double[] SegLen = BuildSegments();
    private static readonly double TotalLen = SumSegments();

    private readonly Stopwatch _sw = new();
    private readonly DispatcherTimer _statusTimer;
    private int _statusIndex;
    private bool _done;

    private static readonly string[] StatusPhrases =
    {
        "Инициализация датчиков и оборудования…",
        "Сбор данных о системе…",
        "Проверка накопителей (SMART)…",
        "Чтение журнала событий…",
        "Подготовка интерфейса…",
        "Почти готово…"
    };

    public SplashWindow()
    {
        InitializeComponent();
        try
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            if (v is not null) VersionText.Text = "v" + v.ToString(3);
        }
        catch { /* version is cosmetic */ }

        // Rotating "what is being prepared" phrases while the pulse animates.
        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        _statusTimer.Tick += (_, _) =>
        {
            try
            {
                if (_statusIndex >= StatusPhrases.Length - 1)
                {
                    _statusTimer.Stop();
                    return;
                }
                _statusIndex++;
                StatusText.Text = StatusPhrases[_statusIndex];
            }
            catch { _statusTimer.Stop(); }
        };

        Loaded += (_, _) =>
        {
            _sw.Restart();
            CompositionTarget.Rendering += OnRendering;
            try { _statusTimer.Start(); } catch { }
        };
        Closed += (_, _) =>
        {
            try { CompositionTarget.Rendering -= OnRendering; } catch { }
            try { _statusTimer.Stop(); } catch { }
        };
    }

    public void SetStatus(string text)
    {
        try { StatusText.Text = text; } catch { }
    }

    /// <summary>Per-frame animation (same math as the HTML prototype in .plan/splash_preview.html).</summary>
    private void OnRendering(object? sender, EventArgs e)
    {
        if (_done) return;

        double t = _sw.Elapsed.TotalSeconds;
        double p = Math.Min(1, t / Duration);
        var head = PointAt(p);

        // Bright line is revealed up to the star's current X on the path.
        PulseClip.Rect = new Rect(0, 0, Math.Max(0, head.X + 0.5), PathHeight);

        // Fading tail: hide everything left of (head - span) with the card background,
        // and let the last "span" pixels fade into the background (comet tail).
        double span = Math.Min(head.X, 260) * 0.9 + 60;
        double fadeStart = Math.Max(0, head.X - span);
        double fw = Math.Max(0, head.X - fadeStart);
        MaskLeft.Width = fadeStart;
        FadeRect.Width = fw;
        Canvas.SetLeft(FadeRect, fadeStart);

        // Star: soft fade-in at the start, soft fade-out after the end.
        double k = t > Duration ? Math.Max(0, 1 - (t - Duration) / FadeOut) : 1.0;
        double alpha = Math.Min(1, t / 0.35) * k;
        Canvas.SetLeft(StarHost, head.X);
        Canvas.SetTop(StarHost, head.Y);
        StarHost.Opacity = Math.Max(0, alpha);
        PulseGlow.Opacity = Math.Max(0, k);

        if (t >= Duration + FadeOut)
        {
            // Cycle: the star flew to the end and faded — if the application is still starting,
            // the whole animation starts again (the splash stays until the main window is ready).
            _sw.Restart();
            return;
        }
    }

    private static (double X, double Y) PointAt(double t)
    {
        if (t <= 0) return Points[0];
        if (t >= 1) return Points[^1];

        double d = t * TotalLen;
        for (int i = 0; i < SegLen.Length; i++)
        {
            if (d <= SegLen[i])
            {
                double u = SegLen[i] > 0 ? d / SegLen[i] : 0;
                return (Points[i].X + (Points[i + 1].X - Points[i].X) * u,
                        Points[i].Y + (Points[i + 1].Y - Points[i].Y) * u);
            }
            d -= SegLen[i];
        }
        return Points[^1];
    }

    private static double[] BuildSegments()
    {
        var result = new double[Points.Length - 1];
        for (int i = 0; i < result.Length; i++)
        {
            double dx = Points[i + 1].X - Points[i].X;
            double dy = Points[i + 1].Y - Points[i].Y;
            result[i] = Math.Sqrt(dx * dx + dy * dy);
        }
        return result;
    }

    private static double SumSegments()
    {
        double sum = 0;
        foreach (var l in SegLen) sum += l;
        return sum;
    }
}
