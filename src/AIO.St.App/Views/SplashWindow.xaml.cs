using System;
using System.Reflection;
using System.Windows;

namespace AIO.St.App.Views;

public partial class SplashWindow : Window
{
    public SplashWindow()
    {
        InitializeComponent();
        try
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            if (v is not null) VersionText.Text = "v" + v.ToString(3);
        }
        catch { /* version is cosmetic */ }

        // Rotating "what is being prepared" phrases in the bottom line, while the pulse animates.
        _statusTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(800)
        };
        _statusTimer.Tick += (_, _) =>
        {
            try
            {
                if (_statusIndex >= StatusPhrases.Length - 1)
                {
                    _statusTimer!.Stop();
                    return;
                }
                _statusIndex++;
                StatusText.Text = StatusPhrases[_statusIndex];
            }
            catch { _statusTimer?.Stop(); }
        };
        Closed += (_, _) => { try { _statusTimer?.Stop(); } catch { } };

        // Start the animation when the window is actually on screen.
        Loaded += (_, _) =>
        {
            try
            {
                if (FindResource("SplashStory") is System.Windows.Media.Animation.Storyboard sb)
                    sb.Begin(this, true);
            }
            catch { /* animation must never break startup */ }

            try { _statusTimer?.Start(); } catch { }
        };
    }

    private static readonly string[] StatusPhrases =
    {
        "Инициализация датчиков и оборудования…",
        "Сбор данных о системе…",
        "Проверка накопителей (SMART)…",
        "Чтение журнала событий…",
        "Подготовка интерфейса…",
        "Почти готово…"
    };

    private readonly System.Windows.Threading.DispatcherTimer? _statusTimer;
    private int _statusIndex;

    public void SetStatus(string text)
    {
        try { StatusText.Text = text; } catch { }
    }
}
