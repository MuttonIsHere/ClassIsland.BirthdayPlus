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
/// 全屏「赛博派对」炸屏特效。
/// 性能红线（与蛋糕雨同一套纪律）：
///   · 不引 SkiaSharp / 粒子引擎 / GPU 着色器，只用 Avalonia 的 DrawingContext 自绘；
///   · 粒子数量固定 200，数组预分配，运行期不扩容；
///   · 画笔按「6 色 × 8 档亮度」预创建，逐帧零分配；
///   · 60fps 一跳，到时立刻停表、清空粒子、关窗并释放全部引用。
/// </summary>
public sealed class FireworksService
{
    private const double FrameSeconds = 1.0 / 60.0;

    private readonly Random _random = new();

    private Window? _window;
    private ParticleStage? _stage;
    private DispatcherTimer? _timer;
    private Stopwatch? _watch;
    private double _lastElapsed;
    private double _duration;

    public bool IsPlaying { get; private set; }

    /// <summary>在 UI 线程调用。duration 只取 5 / 8 / 10；重复调用会先收掉上一场。</summary>
    public void Play(int durationSeconds, string celebrationText)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Play(durationSeconds, celebrationText));
            return;
        }

        try
        {
            Stop();
            Start(durationSeconds, celebrationText);
        }
        catch (Exception ex)
        {
            PluginLog.Error("炸屏特效启动失败（已忽略）", ex);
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

            var stage = _stage;
            _stage = null;
            stage?.Release();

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

            _watch = null;
            IsPlaying = false;
        }
        catch
        {
            // ignored
        }
    }

    private void Start(int durationSeconds, string celebrationText)
    {
        _duration = durationSeconds switch
        {
            5 or 10 => durationSeconds,
            _ => 8,
        };

        var screen = TryGetPrimaryScreen();
        var width = screen is null ? 1280d : Math.Max(320d, screen.Value.Bounds.Width / Math.Max(1.0, screen.Value.Scaling));
        var height = screen is null ? 720d : Math.Max(240d, screen.Value.Bounds.Height / Math.Max(1.0, screen.Value.Scaling));

        var stage = new ParticleStage(_random, celebrationText);

        var window = new Window
        {
            SystemDecorations = SystemDecorations.None,
            CanResize = false,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            Focusable = false,
            IsHitTestVisible = false,
            // 76% 深空紫黑：大屏底层暗化，让粒子与文字成为唯一焦点。
            Background = new SolidColorBrush(Color.Parse("#C4080212")),
            TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent },
            WindowStartupLocation = WindowStartupLocation.Manual,
            Width = width,
            Height = height,
            Content = stage,
        };

        if (screen is { } info)
        {
            window.Position = info.Bounds.Position;
        }

        window.Show();
        ApplyClickThrough(window);

        _window = window;
        _stage = stage;

        var client = window.ClientSize;
        stage.Resize(
            client.Width > 1 ? client.Width : width,
            client.Height > 1 ? client.Height : height);

        _watch = Stopwatch.StartNew();
        _lastElapsed = 0;
        IsPlaying = true;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(FrameSeconds) };
        _timer.Tick += OnTick;
        _timer.Start();

        PluginLog.Info($"炸屏特效开始：{ParticleStage.ParticleCount} 个粒子 + 3 道冲击波，{_duration:0} 秒，60fps");
    }

    private void OnTick(object? sender, EventArgs e)
    {
        try
        {
            var watch = _watch;
            var stage = _stage;
            if (watch is null || stage is null)
            {
                Stop();
                return;
            }

            var elapsed = watch.Elapsed.TotalSeconds;
            var dt = Math.Clamp(elapsed - _lastElapsed, 0, 0.1);
            _lastElapsed = elapsed;

            stage.Advance(elapsed, dt, _duration);

            if (elapsed >= _duration)
            {
                Stop();
            }
        }
        catch (Exception ex)
        {
            PluginLog.Warn("炸屏帧更新失败（已收场）：" + ex.GetType().Name);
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

            SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
        }
        catch (Exception ex)
        {
            PluginLog.Warn("设置炸屏鼠标穿透失败（不影响显示）：" + ex.GetType().Name);
        }
    }

    // ── 舞台：Panel 容器（文字）+ 自绘 Control 图层（粒子 / 冲击波）────────

    /// <summary>
    /// 叠层容器：底层是自绘粒子，上层是带模糊/Q 弹动画的文字。
    /// Panel 的 Render 在 Avalonia 里是 sealed，所以粒子必须放在独立的 Control 子层。
    /// </summary>
    private sealed class ParticleStage : Panel
    {
        public const int ParticleCount = 200;

        private readonly ParticleCanvas _canvas;
        private readonly TextBlock _text;
        private readonly ScaleTransform _scale = new(0.5, 0.5);
        private readonly BlurEffect _blur = new() { Radius = 24 };

        public ParticleStage(Random random, string celebrationText)
        {
            _canvas = new ParticleCanvas(random);

            _text = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(celebrationText) ? "生日快乐！" : celebrationText,
                FontSize = 54,
                FontWeight = FontWeight.Bold,
                Foreground = new SolidColorBrush(Color.Parse("#FFF7E6")),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 1000,
                RenderTransformOrigin = RelativePoint.Center,
                RenderTransform = _scale,
                Effect = _blur,
                IsHitTestVisible = false,
            };

            Children.Add(_canvas);
            Children.Add(_text);
        }

        public void Resize(double width, double height)
        {
            _canvas.Resize(width, height);
            _text.MaxWidth = Math.Max(240, width * 0.82);
        }

        public void Release()
        {
            _canvas.Release();
            _text.Text = "";
            _text.Effect = null;
        }

        public void Advance(double elapsed, double dt, double duration)
        {
            _canvas.Advance(elapsed, dt);
            UpdateText(elapsed, duration);
        }

        private void UpdateText(double elapsed, double duration)
        {
            double scale;
            double blur;

            if (elapsed < 0.62)
            {
                var progress = elapsed / 0.62;
                scale = 0.5 + 0.62 * EaseOutBack(progress);
                blur = 24 * (1 - progress);
            }
            else if (elapsed < 0.92)
            {
                var progress = (elapsed - 0.62) / 0.3;
                scale = 1.12 - 0.12 * EaseOutCubic(progress);
                blur = 0;
            }
            else
            {
                scale = 1.0;
                blur = 0;
            }

            _scale.ScaleX = scale;
            _scale.ScaleY = scale;

            if (Math.Abs(_blur.Radius - blur) > 0.4)
            {
                _blur.Radius = blur;
            }

            var remaining = duration - elapsed;
            _text.Opacity = remaining < 0.9 ? Math.Clamp(remaining / 0.9, 0, 1) : 1;
        }

        private static double EaseOutCubic(double t)
        {
            var p = 1 - Math.Clamp(t, 0, 1);
            return 1 - p * p * p;
        }

        /// <summary>Q 弹缓动：略微冲过头再回弹。</summary>
        private static double EaseOutBack(double t)
        {
            const double c1 = 1.70158;
            const double c3 = c1 + 1;
            var p = Math.Clamp(t, 0, 1) - 1;
            return 1 + c3 * p * p * p + c1 * p * p;
        }
    }

    /// <summary>自绘图层：冲击波圆环 + 粒子拖尾（Control.Render 可重写，Panel.Render 是 sealed）。</summary>
    private sealed class ParticleCanvas : Control
    {
        private const int ColorCount = 6;
        private const int AlphaSteps = 8;
        private const double CenterYRatio = 0.42;

        private static readonly Color[] Palette =
        {
            Color.Parse("#FFD166"),
            Color.Parse("#FF6B9D"),
            Color.Parse("#4CC9F0"),
            Color.Parse("#F7FFF7"),
            Color.Parse("#C77DFF"),
            Color.Parse("#FF9F1C"),
        };

        private static readonly Pen[][] Pens = BuildPens();
        private static readonly Pen[] WavePens = BuildWavePens();

        private static readonly RadialGradientBrush Glow = new()
        {
            Center = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(0.5, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.5, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new GradientStop(Color.FromArgb(90, 255, 220, 160), 0),
                new GradientStop(Color.FromArgb(0, 255, 220, 160), 1),
            },
        };

        private readonly Random _random;
        private readonly Particle[] _particles;
        private readonly Shockwave[] _waves;

        private double _width;
        private double _height;
        private Point _center;
        private double _elapsed;
        private bool _released;

        public ParticleCanvas(Random random)
        {
            _random = random;
            _particles = new Particle[ParticleStage.ParticleCount];
            _waves = new Shockwave[3];

            for (var i = 0; i < _particles.Length; i++)
            {
                _particles[i] = new Particle();
            }
        }

        public void Resize(double width, double height)
        {
            _width = Math.Max(320, width);
            _height = Math.Max(240, height);
            _center = new Point(_width / 2, _height * CenterYRatio);
            InvalidateVisual();
        }

        public void Release()
        {
            _released = true;
            Array.Clear(_particles);
            Array.Clear(_waves);
        }

        public void Advance(double elapsed, double dt)
        {
            if (_released)
            {
                return;
            }

            _elapsed = elapsed;

            if (_waves[0] is null)
            {
                SpawnAll();
            }

            for (var i = 0; i < _particles.Length; i++)
            {
                var p = _particles[i];
                if (p is null)
                {
                    continue;
                }

                if (!p.Active)
                {
                    if (elapsed >= p.Delay)
                    {
                        Launch(p);
                    }
                    else
                    {
                        continue;
                    }
                }

                if (p.Life <= 0)
                {
                    p.Active = false;
                    continue;
                }

                p.PrevX = p.X;
                p.PrevY = p.Y;
                p.Vx *= Math.Pow(0.32, dt);
                p.Vy = p.Vy * Math.Pow(0.32, dt) + 420 * dt;
                p.X += p.Vx * dt;
                p.Y += p.Vy * dt;
                p.Life -= dt;
            }

            InvalidateVisual();
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var width = double.IsInfinity(availableSize.Width) ? _width : availableSize.Width;
            var height = double.IsInfinity(availableSize.Height) ? _height : availableSize.Height;
            return new Size(width, height);
        }

        private void SpawnAll()
        {
            for (var i = 0; i < _particles.Length; i++)
            {
                var p = _particles[i];

                // 三波爆发：主爆发 + 0.45s 副爆发 + 0.9s 余韵
                p.Delay = i < 120
                    ? 0.02
                    : i < 170
                        ? 0.45 + _random.NextDouble() * 0.12
                        : 0.9 + _random.NextDouble() * 0.2;
                p.MaxLife = 1.4 + _random.NextDouble() * 1.2;
                p.Life = 0;
                p.Active = false;
                p.ColorIndex = _random.Next(ColorCount);
                p.Speed = 150 + _random.NextDouble() * 460;
                p.Angle = _random.NextDouble() * Math.PI * 2;
                p.Spread = 0.55 + _random.NextDouble() * 0.45;
            }

            var minSide = Math.Min(_width, _height);
            _waves[0] = new Shockwave { Delay = 0.0, Life = 0.85, MaxRadius = minSide * 0.52 };
            _waves[1] = new Shockwave { Delay = 0.18, Life = 0.7, MaxRadius = minSide * 0.38 };
            _waves[2] = new Shockwave { Delay = 0.42, Life = 0.9, MaxRadius = minSide * 0.66 };
        }

        private void Launch(Particle p)
        {
            p.X = _center.X + (_random.NextDouble() - 0.5) * 26;
            p.Y = _center.Y + (_random.NextDouble() - 0.5) * 26;
            p.PrevX = p.X;
            p.PrevY = p.Y;
            p.Vx = Math.Cos(p.Angle) * p.Speed;
            p.Vy = Math.Sin(p.Angle) * p.Speed * p.Spread - 60;
            p.Life = p.MaxLife;
            p.Active = true;
        }

        public override void Render(DrawingContext context)
        {
            if (_released || _width <= 0 || _height <= 0)
            {
                return;
            }

            // 中心光晕：静态径向渐变，跨帧复用，零分配
            var glowRadius = Math.Min(_width, _height) * 0.62;
            context.DrawEllipse(Glow, null, _center, glowRadius, glowRadius);

            // 冲击波圆环
            for (var i = 0; i < _waves.Length; i++)
            {
                var wave = _waves[i];
                if (wave is null || wave.MaxRadius <= 0)
                {
                    continue;
                }

                var progress = (_elapsed - wave.Delay) / wave.Life;
                if (progress <= 0 || progress >= 1)
                {
                    continue;
                }

                var radius = wave.MaxRadius * EaseOutCubic(progress);
                var pen = WavePens[Math.Clamp((int)((1 - progress) * (WavePens.Length - 1)), 0, WavePens.Length - 1)];
                context.DrawEllipse(null, pen, _center, radius, radius);
            }

            // 粒子拖尾：每条线段一个预创建 Pen，逐帧零分配
            for (var i = 0; i < _particles.Length; i++)
            {
                var p = _particles[i];
                if (p is null || !p.Active || p.Life <= 0)
                {
                    continue;
                }

                var lifeRatio = Math.Clamp(p.Life / p.MaxLife, 0, 1);
                var pen = Pens[p.ColorIndex][Math.Clamp((int)(lifeRatio * (AlphaSteps - 1)), 0, AlphaSteps - 1)];
                context.DrawLine(pen, new Point(p.PrevX, p.PrevY), new Point(p.X, p.Y));
            }
        }

        private static Pen[][] BuildPens()
        {
            var result = new Pen[ColorCount][];
            for (var c = 0; c < ColorCount; c++)
            {
                var color = Palette[c];
                result[c] = new Pen[AlphaSteps];
                for (var a = 0; a < AlphaSteps; a++)
                {
                    var alpha = (byte)((a + 1) * 255 / AlphaSteps);
                    result[c][a] = new Pen(
                        new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B)),
                        2.4);
                }
            }

            return result;
        }

        private static Pen[] BuildWavePens()
        {
            var pens = new Pen[AlphaSteps];
            for (var a = 0; a < AlphaSteps; a++)
            {
                var alpha = (byte)((a + 1) * 210 / AlphaSteps);
                pens[a] = new Pen(new SolidColorBrush(Color.FromArgb(alpha, 255, 240, 200)), 2.0 + a * 0.9);
            }

            return pens;
        }

        private static double EaseOutCubic(double t)
        {
            var p = 1 - Math.Clamp(t, 0, 1);
            return 1 - p * p * p;
        }

        private sealed class Particle
        {
            public double X;
            public double Y;
            public double PrevX;
            public double PrevY;
            public double Vx;
            public double Vy;
            public double Life;
            public double MaxLife;
            public double Delay;
            public double Speed;
            public double Angle;
            public double Spread;
            public int ColorIndex;
            public bool Active;
        }

        private sealed class Shockwave
        {
            public double Delay;
            public double Life;
            public double MaxRadius;
        }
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
