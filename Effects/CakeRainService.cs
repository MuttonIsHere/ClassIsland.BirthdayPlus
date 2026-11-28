using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Threading;
using BirthdayPlus.Services;

namespace BirthdayPlus.Effects;

/// <summary>
/// 轻量级「蛋糕雨」：一个透明的置顶 Avalonia 窗口 + Canvas + 24 个 Emoji TextBlock。
/// 性能红线：
///   · 不用粒子引擎、不用 GPU 着色器、不引入任何第三方渲染库；
///   · 固定 24 个 TextBlock，33ms 一跳（≈30fps）；
///   · 每个元素只有一个 TranslateTransform，逐帧只改 X/Y；
///   · 到时立刻停表、清空 Canvas、关闭窗口，并释放全部引用。
/// </summary>
public sealed class CakeRainService
{
    private const int ItemCount = 24;
    private const double FadeSeconds = 0.8;

    private static readonly string[] Emojis = { "🎂", "🍰", "🎉" };

    private readonly Random _random = new();

    private Window? _window;
    private Canvas? _canvas;
    private DispatcherTimer? _timer;
    private CakeItem[] _items = Array.Empty<CakeItem>();
    private Stopwatch? _watch;
    private double _width;
    private double _height;
    private double _duration;
    private double _lastElapsed;
    private double _lastFade = 1;
    private double _frameSeconds = 1.0 / PerformanceGuard.DefaultFps;
    private int _fps = PerformanceGuard.DefaultFps;

    public bool IsPlaying { get; private set; }

    /// <summary>在 UI 线程调用。fps 只支持 30 / 60 / 120；重复调用会先收掉上一场。</summary>
    public void Play(int durationSeconds, int fps = PerformanceGuard.DefaultFps)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Play(durationSeconds, fps));
            return;
        }

        try
        {
            Stop();
            Start(durationSeconds, PerformanceGuard.NormalizeFps(fps));
        }
        catch (Exception ex)
        {
            PluginLog.Error("蛋糕雨启动失败（已忽略）", ex);
            Stop();
        }
    }

    public void Stop()
    {
        try
        {
            var timer = _timer;
            _timer = null;
            if (timer is not null)
            {
                timer.Stop();
                timer.Tick -= OnTick;
            }

            var canvas = _canvas;
            _canvas = null;
            if (canvas is not null)
            {
                canvas.Children.Clear();
            }

            var window = _window;
            _window = null;
            if (window is not null)
            {
                try
                {
                    window.Content = null;
                    window.Close();
                }
                catch
                {
                    // ignored
                }
            }

            _items = Array.Empty<CakeItem>();
            _watch = null;
            IsPlaying = false;
        }
        catch
        {
            // ignored
        }
    }

    private void Start(int durationSeconds, int fps)
    {
        _duration = Math.Clamp(durationSeconds, 3, 10);
        _fps = fps;
        _frameSeconds = 1.0 / fps;

        var screen = TryGetPrimaryScreen();
        var width = screen is null ? 1280d : Math.Max(320d, screen.Value.Bounds.Width / Math.Max(1.0, screen.Value.Scaling));
        var height = screen is null ? 720d : Math.Max(240d, screen.Value.Bounds.Height / Math.Max(1.0, screen.Value.Scaling));

        var canvas = new Canvas
        {
            Background = null,
            IsHitTestVisible = false,
            ClipToBounds = true,
            Width = width,
            Height = height,
        };

        var window = new Window
        {
            SystemDecorations = SystemDecorations.None,
            CanResize = false,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            Focusable = false,
            IsHitTestVisible = false,
            Background = Brushes.Transparent,
            TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent },
            WindowStartupLocation = WindowStartupLocation.Manual,
            Width = width,
            Height = height,
            Content = canvas,
        };

        if (screen is { } info)
        {
            window.Position = info.Bounds.Position;
        }

        window.Show();
        ApplyClickThrough(window);

        _window = window;
        _canvas = canvas;

        // 显示后以实际客户区为准（DPI 缩放时 DIP 尺寸可能略有差异）。
        var client = window.ClientSize;
        _width = client.Width > 1 ? client.Width : width;
        _height = client.Height > 1 ? client.Height : height;
        canvas.Width = _width;
        canvas.Height = _height;

        _items = new CakeItem[ItemCount];
        for (var i = 0; i < ItemCount; i++)
        {
            var text = new TextBlock
            {
                Text = Emojis[_random.Next(Emojis.Length)],
                FontFamily = new FontFamily("Segoe UI Emoji"),
                FontSize = 26 + _random.NextDouble() * 20,
                Opacity = 1,
                IsHitTestVisible = false,
            };

            var transform = new TranslateTransform();
            text.RenderTransform = transform;

            var baseX = _random.NextDouble() * Math.Max(1, _width - 64);
            var y = -_random.NextDouble() * _height - 48;

            transform.X = baseX;
            transform.Y = y;
            canvas.Children.Add(text);

            _items[i] = new CakeItem
            {
                Text = text,
                Transform = transform,
                BaseX = baseX,
                Y = y,
                Speed = 220 + _random.NextDouble() * 220,
                SwayAmplitude = 6 + _random.NextDouble() * 16,
                SwayFrequency = 0.6 + _random.NextDouble() * 1.2,
                Phase = _random.NextDouble() * Math.PI * 2,
            };
        }

        _watch = Stopwatch.StartNew();
        _lastElapsed = 0;
        _lastFade = 1;
        IsPlaying = true;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(_frameSeconds) };
        _timer.Tick += OnTick;
        _timer.Start();

        PluginLog.Info($"蛋糕雨开始：{ItemCount} 个 Emoji，{_duration:0} 秒，{_fps}fps");
    }

    private void OnTick(object? sender, EventArgs e)
    {
        try
        {
            var watch = _watch;
            var items = _items;
            if (watch is null || items.Length == 0)
            {
                Stop();
                return;
            }

            var elapsed = watch.Elapsed.TotalSeconds;
            var dt = Math.Clamp(elapsed - _lastElapsed, 0, 0.1);
            _lastElapsed = elapsed;

            foreach (var item in items)
            {
                item.Y += item.Speed * dt;
                if (item.Y > _height + 64)
                {
                    item.Y = -64;
                    item.BaseX = _random.NextDouble() * Math.Max(1, _width - 64);
                }

                item.Transform.X = item.BaseX + Math.Sin(elapsed * item.SwayFrequency + item.Phase) * item.SwayAmplitude;
                item.Transform.Y = item.Y;
            }

            var remaining = _duration - elapsed;
            var fade = remaining < FadeSeconds ? Math.Max(0, remaining / FadeSeconds) : 1.0;
            if (Math.Abs(fade - _lastFade) > 0.01)
            {
                foreach (var item in items)
                {
                    item.Text.Opacity = fade;
                }

                _lastFade = fade;
            }

            if (remaining <= 0)
            {
                Stop();
            }
        }
        catch (Exception ex)
        {
            PluginLog.Warn("蛋糕雨帧更新失败（已收场）：" + ex.GetType().Name);
            Stop();
        }
    }

    private static (PixelRect Bounds, double Scaling)? TryGetPrimaryScreen()
    {
        try
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                var mainWindow = desktop.MainWindow;
                var screen = mainWindow?.Screens.Primary;
                if (screen is not null)
                {
                    return (screen.Bounds, screen.Scaling);
                }
            }
        }
        catch
        {
            // ignored
        }

        return null;
    }

    /// <summary>
    /// Windows 专属：WS_EX_TRANSPARENT 让鼠标穿透，WS_EX_NOACTIVATE 不抢焦点，
    /// WS_EX_TOOLWINDOW 不出现在 Alt+Tab。只需设置一次，不影响逐帧性能。
    /// </summary>
    private static void ApplyClickThrough(Window window)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            var handle = window.TryGetPlatformHandle();
            var hwnd = handle?.Handle ?? IntPtr.Zero;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            var style = GetWindowLongPtr(hwnd, -20).ToInt64();
            style |= 0x00000020; // WS_EX_TRANSPARENT
            style |= 0x00000080; // WS_EX_TOOLWINDOW
            style |= 0x08000000; // WS_EX_NOACTIVATE
            SetWindowLongPtr(hwnd, -20, new IntPtr(style));

            // 保持在最上层，但不改变尺寸、不抢焦点。
            SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
        }
        catch (Exception ex)
        {
            PluginLog.Warn("设置蛋糕雨鼠标穿透失败（不影响显示）：" + ex.GetType().Name);
        }
    }

    private sealed class CakeItem
    {
        public required TextBlock Text { get; init; }
        public required TranslateTransform Transform { get; init; }
        public double BaseX { get; set; }
        public double Y { get; set; }
        public double Speed { get; init; }
        public double SwayAmplitude { get; init; }
        public double SwayFrequency { get; init; }
        public double Phase { get; init; }
    }

    // ── Win32 ───────────────────────────────────────────────────────────────

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    private static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex)
        => IntPtr.Size == 8
            ? GetWindowLongPtr64(hWnd, nIndex)
            : new IntPtr(GetWindowLong32(hWnd, nIndex));

    private static void SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr value)
    {
        if (IntPtr.Size == 8)
        {
            SetWindowLongPtr64(hWnd, nIndex, value);
        }
        else
        {
            SetWindowLong32(hWnd, nIndex, value.ToInt32());
        }
    }
}
