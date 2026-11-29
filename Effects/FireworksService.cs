using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using BirthdayPlus.Services;
using BirthdayPlus.Settings;

namespace BirthdayPlus.Effects;

/// <summary>
/// 全屏「赛博派对」炸屏特效。
/// 定位：窗口铺满 ClassIsland 主窗口所在屏幕，文字与爆发中心严格位于屏幕正中心 (W/2, H/2)。
/// 视觉：发光粒子光斑 + 多层冲击波 + 粗描边霓虹文字（字体可在设置页选择）。
/// 性能红线：粒子与画笔全部预分配、逐帧零分配；60fps；到时立刻清空并释放。
/// </summary>
public sealed class FireworksService
{
    private const double FrameSeconds = 1.0 / 60.0;
    private const string DefaultFont = "Microsoft YaHei";

    private readonly Random _random = new();
    private readonly BirthdayPlusSettings? _settings;

    private Window? _window;
    private ParticleStage? _stage;
    private DispatcherTimer? _timer;
    private Stopwatch? _watch;
    private double _lastElapsed;
    private double _duration;

    /// <summary>settings 由 DI 注入；也允许无参构造（测试 / 兜底），此时使用默认字体。</summary>
    public FireworksService(BirthdayPlusSettings? settings = null)
    {
        _settings = settings;
    }

    public bool IsPlaying { get; private set; }

    /// <summary>仅测试用：非 null 时把定位诊断写出去（生产环境保持 null）。</summary>
    public static Action<string>? DiagnosticSink;

    /// <summary>在 UI 线程调用。duration 只取 5 / 8 / 10；重复调用会先收掉上一场。</summary>
    /// <param name="theme">星座幸运色主题；null 时使用默认金色 + 深空黑。</param>
    public void Play(int durationSeconds, string celebrationText, ZodiacTheme? theme = null)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Play(durationSeconds, celebrationText, theme));
            return;
        }

        try
        {
            Stop();
            Start(durationSeconds, celebrationText, theme);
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

    private void Start(int durationSeconds, string celebrationText, ZodiacTheme? theme)
    {
        _duration = durationSeconds switch
        {
            5 or 10 => durationSeconds,
            _ => 8,
        };

        var screen = TryGetTargetScreen();
        var bounds = screen?.Bounds ?? new PixelRect(0, 0, 1280, 720);
        var scaling = screen?.Scaling ?? 1.0;
        if (scaling is <= 0.1 or > 8)
        {
            scaling = 1.0;
        }

        // PixelRect 是物理像素，Window.Width/Height 是 DIP：必须除以缩放比。
        var width = Math.Max(320, bounds.Width / scaling);
        var height = Math.Max(240, bounds.Height / scaling);

        var fontFamily = ResolveFontFamily(_settings?.EffectFontFamily);
        var stage = new ParticleStage(_random, celebrationText, fontFamily, theme);

        var window = new Window
        {
            SystemDecorations = SystemDecorations.None,
            CanResize = false,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            Focusable = false,
            IsHitTestVisible = false,
            // 背景交给自绘层（见 ParticleCanvas.Render）：窗口背景在 DPI 虚拟化下
            // 只会填充部分物理区域，导致「暗化只覆盖半屏、粒子却全屏」。
            Background = Brushes.Transparent,
            TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent },
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            // 平台级全屏：不依赖 DIP 换算，系统直接把窗口铺满所在屏幕。
            WindowState = WindowState.FullScreen,
            Width = width,
            Height = height,
            Content = stage,
        };

        window.Show();
        ApplyClickThrough(window);

        if (DiagnosticSink is not null)
        {
            try
            {
                var hwnd = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
                var rect = default(RECT);
                if (hwnd != IntPtr.Zero)
                {
                    GetWindowRect(hwnd, out rect);
                }

                DiagnosticSink(
                    $"screen.bounds={bounds} scaling={scaling:0.###} calcDIP={width:0}x{height:0} " +
                    $"client={window.ClientSize} pos={window.Position} state={window.WindowState} " +
                    $"renderScaling={window.RenderScaling:0.###} " +
                    $"hwndRect=({rect.Left},{rect.Top})-({rect.Right},{rect.Bottom})");
            }
            catch (Exception ex)
            {
                DiagnosticSink("diag failed: " + ex.GetType().Name);
            }
        }

        _window = window;
        _stage = stage;

        var client = window.ClientSize;
        stage.Resize(
            client.Width > 1 ? client.Width : width,
            client.Height > 1 ? client.Height : height);

        // 再等一个布局周期校正一次，专治平台在显示后重置窗口尺寸。
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                if (_window != window)
                {
                    return;
                }

                var size = window.ClientSize;
                stage.Resize(
                    size.Width > 1 ? size.Width : width,
                    size.Height > 1 ? size.Height : height);
            }
            catch
            {
                // ignored
            }
        }, DispatcherPriority.Loaded);

        _watch = Stopwatch.StartNew();
        _lastElapsed = 0;
        IsPlaying = true;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(FrameSeconds) };
        _timer.Tick += OnTick;
        _timer.Start();

        PluginLog.Info(
            $"炸屏特效开始：{ParticleStage.ParticleCount} 个粒子，{_duration:0} 秒，60fps，" +
            $"屏幕 {bounds.Width}x{bounds.Height}@{scaling:0.##}x，窗口 {width:0}x{height:0} DIP，" +
            $"字体 {fontFamily.Name}，主题 {(theme is null ? "默认金色" : theme.Describe())}");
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

    private static FontFamily ResolveFontFamily(string? name)
    {
        var value = (name ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            value = DefaultFont;
        }

        try
        {
            return new FontFamily(value);
        }
        catch
        {
            return new FontFamily(DefaultFont);
        }
    }

    /// <summary>目标屏幕：优先 ClassIsland 主窗口所在屏（多屏教室常见），回退系统主屏。</summary>
    private static Screen? TryGetTargetScreen()
    {
        try
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                var mainWindow = desktop.MainWindow;
                if (mainWindow is not null)
                {
                    return mainWindow.Screens.ScreenFromWindow(mainWindow) ?? mainWindow.Screens.Primary;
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
    /// 用物理像素把窗口精确铺满目标屏。这是唯一不受 DIP / DPI 换算影响的做法：
    /// Avalonia 的 Width/Height 是 DIP，某些宿主环境下换算后只覆盖半屏。
    /// </summary>
    private static void ForceFullscreen(Window window, PixelRect bounds)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            var hwnd = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            const uint SWP_NOACTIVATE = 0x0010;
            const uint SWP_SHOWWINDOW = 0x0040;

            SetWindowPos(
                hwnd,
                IntPtr.Zero,
                bounds.X,
                bounds.Y,
                bounds.Width,
                bounds.Height,
                SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }
        catch (Exception ex)
        {
            PluginLog.Warn("强制全屏失败（回退 DIP 尺寸）：" + ex.GetType().Name);
        }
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

    // ── 舞台：Panel 容器（描边 + 发光 + 渐变文字）+ 自绘 Control 图层 ────────

    private sealed class ParticleStage : Panel
    {
        public const int ParticleCount = 220;

        /// <summary>字号按文案长度自适应：补发多人时自动缩小，避免撑破屏幕。</summary>
        private readonly double _fontSize;

        /// <summary>8 方向描边偏移：保证任何背景色下文字都清晰。</summary>
        private static readonly (double X, double Y)[] OutlineOffsets =
        {
            (-2.6, 0), (2.6, 0), (0, -2.6), (0, 2.6),
            (-1.9, -1.9), (1.9, -1.9), (-1.9, 1.9), (1.9, 1.9),
        };

        private readonly ParticleCanvas _canvas;
        private readonly TextBlock _glowText;
        private readonly TextBlock _mainText;
        private readonly Panel _textPanel;
        private readonly List<TextBlock> _textLayers = new();
        private readonly ScaleTransform _scale = new(1, 1);
        private readonly TranslateTransform _shake = new(0, 0);
        private readonly TransformGroup _group;
        private readonly BlurEffect _textBlur = new() { Radius = 26 };

        public ParticleStage(Random random, string celebrationText, FontFamily fontFamily, ZodiacTheme? theme)
        {
            var accent = theme?.Accent ?? Color.Parse("#FFD98A");
            var glow = theme?.Color ?? Color.Parse("#FFB300");

            // 描边跟着主题走：主题色压到很深，比纯黑更协调，也保证任何背景下的对比度。
            var outline = theme is null
                ? Color.Parse("#120610")
                : ZodiacPalette.Mix(theme.Color, Color.Parse("#05030A"), 0.86);

            _canvas = new ParticleCanvas(random, theme)
            {
                // 整个自绘层加一点模糊：光斑会晕开，像真的在发光。
                Effect = new BlurEffect { Radius = 2.4 },
            };

            var text = string.IsNullOrWhiteSpace(celebrationText) ? "生日快乐！" : celebrationText;
            _fontSize = ResolveFontSize(text);
            _textPanel = new Panel
            {
                RenderTransformOrigin = RelativePoint.Center,
                RenderTransform = _group = new TransformGroup { Children = { _scale, _shake } },
            };

            // 1) 粗描边：深色文字向 8 个方向偏移，叠在底层
            foreach (var (offsetX, offsetY) in OutlineOffsets)
            {
                var outlineLayer = CreateText(text, new SolidColorBrush(outline), fontFamily, _fontSize);
                outlineLayer.RenderTransform = new TranslateTransform(offsetX, offsetY);
                _textPanel.Children.Add(outlineLayer);
                _textLayers.Add(outlineLayer);
            }

            // 2) 发光层：主题色 DropShadow，给整行字套一层光晕
            _glowText = CreateText(text, new SolidColorBrush(accent), fontFamily, _fontSize);
            _glowText.Effect = new DropShadowEffect
            {
                Color = glow,
                BlurRadius = 52,
                OffsetX = 0,
                OffsetY = 0,
                Opacity = 0.95,
            };
            _textPanel.Children.Add(_glowText);
            _textLayers.Add(_glowText);

            // 3) 主文字：白 → 主题高光渐变 + 对焦模糊
            _mainText = CreateText(
                text,
                new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                    GradientStops = new GradientStops
                    {
                        new GradientStop(Color.Parse("#FFFFFF"), 0.0),
                        new GradientStop(ZodiacPalette.Mix(accent, Colors.White, 0.30), 0.45),
                        new GradientStop(accent, 1.0),
                    },
                },
                fontFamily,
                _fontSize);
            _mainText.Effect = _textBlur;
            _textPanel.Children.Add(_mainText);
            _textLayers.Add(_mainText);

            Children.Add(_canvas);
            Children.Add(_textPanel);
        }

        private static double ResolveFontSize(string text) => text.Length switch
        {
            <= 14 => 56,
            <= 22 => 48,
            <= 32 => 40,
            _ => 34,
        };

        private static TextBlock CreateText(string text, IBrush foreground, FontFamily fontFamily, double fontSize) => new()
        {
            Text = text,
            FontSize = fontSize,
            FontWeight = FontWeight.Bold,
            FontFamily = fontFamily,
            Foreground = foreground,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 1000,
            IsHitTestVisible = false,
        };

        public void Resize(double width, double height)
        {
            _canvas.Resize(width, height);

            var maxWidth = Math.Max(240, width * 0.82);
            foreach (var layer in _textLayers)
            {
                layer.MaxWidth = maxWidth;
            }
        }

        public void Release()
        {
            _canvas.Release();
            foreach (var layer in _textLayers)
            {
                layer.Text = "";
                layer.Effect = null;
            }

            _textLayers.Clear();
            _textPanel.Children.Clear();
        }

        public void Advance(double elapsed, double dt, double duration)
        {
            _canvas.Advance(elapsed, dt);
            UpdateText(elapsed, duration);
        }

        private void UpdateText(double elapsed, double duration)
        {
            double scale;
            if (elapsed < 0.16)
            {
                // 从中心「砸」出来：0.30 → 1.18，冲过头
                scale = 0.30 + 0.88 * EaseOutCubic(elapsed / 0.16);
            }
            else if (elapsed < 0.30)
            {
                scale = 1.18 - 0.21 * EaseOutCubic((elapsed - 0.16) / 0.14);
            }
            else if (elapsed < 0.45)
            {
                scale = 0.97 + 0.03 * EaseOutCubic((elapsed - 0.30) / 0.15);
            }
            else
            {
                scale = 1.0;
            }

            _scale.ScaleX = scale;
            _scale.ScaleY = scale;

            // 短促震动：前 0.4 秒最明显，迅速衰减
            var amp = 13 * Math.Exp(-8 * elapsed);
            _shake.X = Math.Sin(elapsed * 95 + 1.7) * amp;
            _shake.Y = Math.Cos(elapsed * 73 + 1.7) * amp * 0.55;

            var blur = elapsed < 0.22 ? 26 * (1 - elapsed / 0.22) : 0;
            if (Math.Abs(_textBlur.Radius - blur) > 0.5)
            {
                _textBlur.Radius = blur;
            }

            var appear = Math.Clamp(elapsed / 0.08, 0, 1);
            var fade = Math.Clamp((duration - elapsed) / 0.9, 0, 1);
            var opacity = Math.Min(appear, fade);
            _mainText.Opacity = opacity;
            _glowText.Opacity = opacity * 0.9;

            for (var i = 0; i < OutlineOffsets.Length && i < _textPanel.Children.Count; i++)
            {
                if (_textPanel.Children[i] is TextBlock outline)
                {
                    outline.Opacity = opacity;
                }
            }
        }

        private static double EaseOutCubic(double t)
        {
            var p = 1 - Math.Clamp(t, 0, 1);
            return 1 - p * p * p;
        }
    }

    /// <summary>自绘图层：中心闪光 + 多层冲击波 + 发光粒子（光晕 / 拖尾 / 亮核）。</summary>
    private sealed class ParticleCanvas : Control
    {
        private const int ColorCount = 6;
        private const int AlphaSteps = 8;

        /// <summary>没有星座主题时的默认六色（保持 v1.2.4 观感）。</summary>
        private static readonly Color[] DefaultPalette =
        {
            Color.Parse("#FFD166"),
            Color.Parse("#FF6B9D"),
            Color.Parse("#4CC9F0"),
            Color.Parse("#F7FFF7"),
            Color.Parse("#C77DFF"),
            Color.Parse("#FF9F1C"),
        };

        private readonly Random _random;
        private readonly Particle[] _particles;
        private readonly Shockwave[] _waves;

        // 以下画笔在开播时按主题色一次性预构建（6 色 × 8 档亮度），逐帧只读，零分配。
        private readonly RadialGradientBrush[][] _glowBrushes;
        private readonly IBrush[][] _coreBrushes;
        private readonly Pen[][] _trailPens;
        private readonly Pen[][] _wavePens;
        private readonly RadialGradientBrush _centerFlash;
        private readonly IBrush _dimBrush;
        private readonly IBrush _auraBrush;

        private double _width;
        private double _height;
        private Point _center;
        private double _elapsed;
        private bool _released;

        public ParticleCanvas(Random random, ZodiacTheme? theme)
        {
            _random = random;
            _particles = new Particle[ParticleStage.ParticleCount];
            _waves = new Shockwave[4];

            var palette = BuildPalette(theme);
            _glowBrushes = BuildGlowBrushes(palette);
            _coreBrushes = BuildCoreBrushes();
            _trailPens = BuildTrailPens(palette);
            _wavePens = BuildWavePens(palette);
            _centerFlash = BuildCenterFlash(theme);
            _dimBrush = BuildDimBrush(theme);
            _auraBrush = BuildAuraBrush(theme);

            for (var i = 0; i < _particles.Length; i++)
            {
                _particles[i] = new Particle();
            }
        }

        public void Resize(double width, double height)
        {
            _width = Math.Max(320, width);
            _height = Math.Max(240, height);
            // 文字与爆发中心：严格屏幕正中心
            _center = new Point(_width / 2, _height / 2);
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
                p.Vx *= Math.Pow(0.30, dt);
                p.Vy = p.Vy * Math.Pow(0.30, dt) + 430 * dt;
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

                // 三波爆发：主爆发 + 0.45s 副爆发 + 0.95s 余韵
                p.Delay = i < 130
                    ? 0.02
                    : i < 185
                        ? 0.45 + _random.NextDouble() * 0.12
                        : 0.95 + _random.NextDouble() * 0.2;
                p.MaxLife = 1.5 + _random.NextDouble() * 1.3;
                p.Life = 0;
                p.Active = false;
                p.ColorIndex = _random.Next(ColorCount);
                p.Speed = 170 + _random.NextDouble() * 520;
                p.Angle = _random.NextDouble() * Math.PI * 2;
                p.Spread = 0.55 + _random.NextDouble() * 0.45;
                p.Radius = 2.2 + _random.NextDouble() * 3.6;
            }

            var minSide = Math.Min(_width, _height);
            _waves[0] = new Shockwave { Delay = 0.00, Life = 0.70, MaxRadius = minSide * 0.56, ColorIndex = 2 };
            _waves[1] = new Shockwave { Delay = 0.10, Life = 0.85, MaxRadius = minSide * 0.42, ColorIndex = 1 };
            _waves[2] = new Shockwave { Delay = 0.28, Life = 1.00, MaxRadius = minSide * 0.74, ColorIndex = 0 };
            _waves[3] = new Shockwave { Delay = 0.50, Life = 1.15, MaxRadius = minSide * 0.95, ColorIndex = 4 };
        }

        private void Launch(Particle p)
        {
            p.X = _center.X + (_random.NextDouble() - 0.5) * 24;
            p.Y = _center.Y + (_random.NextDouble() - 0.5) * 24;
            p.PrevX = p.X;
            p.PrevY = p.Y;
            p.Vx = Math.Cos(p.Angle) * p.Speed;
            p.Vy = Math.Sin(p.Angle) * p.Speed * p.Spread - 70;
            p.Life = p.MaxLife;
            p.Active = true;
        }

        public override void Render(DrawingContext context)
        {
            if (_released || _width <= 0 || _height <= 0)
            {
                return;
            }

            // 0) 全屏底色：把幸运色压暗后的「染色夜空」，彻底告别死板的纯黑。
            var screen = new Rect(0, 0, _width, _height);
            context.DrawRectangle(_dimBrush, null, screen);

            // 0.1) 中心幸运色光晕：径向渐变向四周淡出。
            //      透明度由 ZodiacPalette 按亮度算好——亮色更透、暗色更实，保证文字压得住。
            context.DrawRectangle(_auraBrush, null, screen);

            // 1) 中心闪光：开局 0.28 秒的「高光冲击」
            var flash = Math.Clamp(1 - _elapsed / 0.28, 0, 1);
            if (flash > 0.01)
            {
                using (context.PushOpacity(flash * 0.9))
                {
                    var radius = Math.Min(_width, _height) * 0.55;
                    context.DrawEllipse(_centerFlash, null, _center, radius, radius);
                }
            }

            // 2) 多层冲击波：每层画内外两个同心圆，形成有厚度的环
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
                var penSet = _wavePens[wave.ColorIndex];
                var index = Math.Clamp((int)((1 - progress) * (penSet.Length - 1)), 0, penSet.Length - 1);
                var pen = penSet[index];

                context.DrawEllipse(null, pen, _center, radius, radius);
                context.DrawEllipse(null, pen, _center, radius - 10, radius - 10);
            }

            // 3) 粒子：拖尾 + 渐变光晕 + 亮核
            for (var i = 0; i < _particles.Length; i++)
            {
                var p = _particles[i];
                if (p is null || !p.Active || p.Life <= 0)
                {
                    continue;
                }

                var lifeRatio = Math.Clamp(p.Life / p.MaxLife, 0, 1);
                var alphaIndex = Math.Clamp((int)(lifeRatio * (AlphaSteps - 1)), 0, AlphaSteps - 1);

                var dx = p.X - p.PrevX;
                var dy = p.Y - p.PrevY;
                if (dx * dx + dy * dy > 0.6)
                {
                    context.DrawLine(
                        _trailPens[p.ColorIndex][alphaIndex],
                        new Point(p.PrevX, p.PrevY),
                        new Point(p.X, p.Y));
                }

                var glowRadius = p.Radius * (2.6 + lifeRatio * 1.8);
                context.DrawEllipse(_glowBrushes[p.ColorIndex][alphaIndex], null, new Point(p.X, p.Y), glowRadius, glowRadius);
                context.DrawEllipse(_coreBrushes[p.ColorIndex][alphaIndex], null, new Point(p.X, p.Y), p.Radius * lifeRatio, p.Radius * lifeRatio);
            }
        }

        private static RadialGradientBrush[][] BuildGlowBrushes(Color[] palette)
        {
            var result = new RadialGradientBrush[ColorCount][];
            for (var c = 0; c < ColorCount; c++)
            {
                var color = palette[c];
                result[c] = new RadialGradientBrush[AlphaSteps];
                for (var a = 0; a < AlphaSteps; a++)
                {
                    var strength = (byte)((a + 1) * 255 / AlphaSteps);
                    result[c][a] = new RadialGradientBrush
                    {
                        Center = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
                        GradientOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
                        RadiusX = new RelativeScalar(0.5, RelativeUnit.Relative),
                        RadiusY = new RelativeScalar(0.5, RelativeUnit.Relative),
                        GradientStops = new GradientStops
                        {
                            new GradientStop(Color.FromArgb(strength, color.R, color.G, color.B), 0),
                            new GradientStop(Color.FromArgb((byte)(strength / 2), color.R, color.G, color.B), 0.55),
                            new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1),
                        },
                    };
                }
            }

            return result;
        }

        private static IBrush[][] BuildCoreBrushes()
        {
            var result = new IBrush[ColorCount][];
            for (var c = 0; c < ColorCount; c++)
            {
                result[c] = new IBrush[AlphaSteps];
                for (var a = 0; a < AlphaSteps; a++)
                {
                    var alpha = (byte)((a + 1) * 255 / AlphaSteps);
                    result[c][a] = new SolidColorBrush(Color.FromArgb(alpha, 255, 255, 255));
                }
            }

            return result;
        }

        private static Pen[][] BuildTrailPens(Color[] palette)
        {
            var result = new Pen[ColorCount][];
            for (var c = 0; c < ColorCount; c++)
            {
                var color = palette[c];
                result[c] = new Pen[AlphaSteps];
                for (var a = 0; a < AlphaSteps; a++)
                {
                    var alpha = (byte)((a + 1) * 220 / AlphaSteps);
                    result[c][a] = new Pen(new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B)), 2.6);
                }
            }

            return result;
        }

        private static Pen[][] BuildWavePens(Color[] palette)
        {
            var result = new Pen[ColorCount][];
            for (var c = 0; c < ColorCount; c++)
            {
                var color = palette[c];
                result[c] = new Pen[AlphaSteps];
                for (var a = 0; a < AlphaSteps; a++)
                {
                    var alpha = (byte)((a + 1) * 200 / AlphaSteps);
                    result[c][a] = new Pen(new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B)), 3.0 + a * 1.4);
                }
            }

            return result;
        }

        private static RadialGradientBrush BuildCenterFlash(ZodiacTheme? theme)
        {
            var color = theme?.Color ?? Color.Parse("#FFD2A0");
            return new RadialGradientBrush
            {
                Center = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
                GradientOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
                RadiusX = new RelativeScalar(0.5, RelativeUnit.Relative),
                RadiusY = new RelativeScalar(0.5, RelativeUnit.Relative),
                GradientStops = new GradientStops
                {
                    new GradientStop(Color.FromArgb(230, 255, 250, 235), 0),
                    new GradientStop(Color.FromArgb(90, color.R, color.G, color.B), 0.35),
                    new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1),
                },
            };
        }

        /// <summary>主题色系调色板：高光 / 主题 / 提亮 / 两个邻近色 / 白核。</summary>
        private static Color[] BuildPalette(ZodiacTheme? theme)
        {
            if (theme is null)
            {
                return DefaultPalette;
            }

            var color = theme.Color;
            return new[]
            {
                theme.Accent,
                color,
                ZodiacPalette.Mix(color, Colors.White, 0.30),
                NudgeHue(color, 1),
                NudgeHue(color, -1),
                Colors.White,
            };
        }

        /// <summary>邻近色：相邻通道一升一降，亮度大致不变，避免整屏只有一个色相。</summary>
        private static Color NudgeHue(Color color, int direction)
            => Color.FromRgb(
                ClampByte(color.R + direction * 34),
                ClampByte(color.G - direction * 14),
                ClampByte(color.B + direction * 26));

        /// <summary>不透明主题暗底：主题色压到约 10%，整屏像浸在幸运色里，而不是死黑。</summary>
        private static IBrush BuildDimBrush(ZodiacTheme? theme)
        {
            if (theme is null)
            {
                return new SolidColorBrush(Color.Parse("#F504020C"));
            }

            var tint = ZodiacPalette.Mix(theme.Color, Color.Parse("#05030A"), 0.94);
            return new SolidColorBrush(Color.FromArgb(250, tint.R, tint.G, tint.B));
        }

        /// <summary>中心径向光晕：中心幸运色 → 外围透明，透明度按亮度自适应。</summary>
        private static IBrush BuildAuraBrush(ZodiacTheme? theme)
        {
            var color = theme?.Color ?? Color.Parse("#FFD166");
            var alpha = theme?.AuraOpacity ?? 0.24;

            var center = (byte)Math.Round(255 * alpha);
            var middle = (byte)Math.Round(255 * alpha * 0.55);

            return new RadialGradientBrush
            {
                Center = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
                GradientOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
                RadiusX = new RelativeScalar(0.92, RelativeUnit.Relative),
                RadiusY = new RelativeScalar(0.92, RelativeUnit.Relative),
                GradientStops = new GradientStops
                {
                    new GradientStop(Color.FromArgb(center, color.R, color.G, color.B), 0),
                    new GradientStop(Color.FromArgb(middle, color.R, color.G, color.B), 0.50),
                    new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1),
                },
            };
        }

        private static byte ClampByte(int value) => (byte)Math.Clamp(value, 0, 255);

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
            public double Radius;
            public int ColorIndex;
            public bool Active;
        }

        private sealed class Shockwave
        {
            public double Delay;
            public double Life;
            public double MaxRadius;
            public int ColorIndex;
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

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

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
