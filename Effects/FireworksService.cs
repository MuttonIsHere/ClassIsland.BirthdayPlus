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
    /// <param name="theme">星座幸运色或同学专属色主题；null 时使用默认金色 + 深空黑。</param>
    /// <param name="subtitle">主文案下方的小字（签名 / 担 / 寄语），为空则不显示。</param>
    public void Play(int durationSeconds, string celebrationText, ZodiacTheme? theme = null, string? subtitle = null)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Play(durationSeconds, celebrationText, theme, subtitle));
            return;
        }

        try
        {
            Stop();
            Start(durationSeconds, celebrationText, theme, subtitle);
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

    private void Start(int durationSeconds, string celebrationText, ZodiacTheme? theme, string? subtitle)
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

        // 双保险：可用内存低于 500MB 时砍掉蝴蝶/彩带/火箭，只保留文字与中心粒子。
        var available = SystemMemory.GetAvailableBytes();
        var richEffects = available < 0 || available >= 500L * 1024 * 1024;
        var stage = new ParticleStage(_random, celebrationText, fontFamily, theme, richEffects, subtitle);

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
            $"炸屏特效开始：{ParticleStage.ParticleCount} 粒子 + 18 蝴蝶{(richEffects ? "" : "（低内存精简）")}，{_duration:0} 秒，60fps，" +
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
        public const int ParticleCount = 186;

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

        /// <summary>主文案下方的小字（签名 / 担 / 寄语）；没有个性信息时为 null。</summary>
        private readonly TextBlock? _subtitle;

        public ParticleStage(
            Random random,
            string celebrationText,
            FontFamily fontFamily,
            ZodiacTheme? theme,
            bool richEffects,
            string? subtitle)
        {
            var accent = theme?.Accent ?? Color.Parse("#FFD98A");
            var glow = theme?.Color ?? Color.Parse("#FFB300");

            // 描边跟着主题走：主题色压到很深，比纯黑更协调，也保证任何背景下的对比度。
            var outline = theme is null
                ? Color.Parse("#120610")
                : ZodiacPalette.Mix(theme.Color, Color.Parse("#05030A"), 0.86);

            // 不再对整个自绘层做 BlurEffect：1920x1200 的离屏高斯模糊会把 60fps 拖到 17fps，
            // 而且会把蝴蝶轮廓糊成椭圆。粒子本身用径向渐变就有柔边发光。
            _canvas = new ParticleCanvas(random, theme, richEffects);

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

            // 主文字 + 小字整体垂直居中：主文案仍是视觉中心，小字挂在它下面。
            // 缩放的 RenderTransform 只作用在 _textPanel 上，小字不跟着抖，读起来更稳。
            var textRoot = new StackPanel
            {
                Orientation = Avalonia.Layout.Orientation.Vertical,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                Spacing = 14,
            };
            textRoot.Children.Add(_textPanel);

            if (!string.IsNullOrWhiteSpace(subtitle))
            {
                _subtitle = new TextBlock
                {
                    Text = subtitle.Trim(),
                    FontSize = 21,
                    FontWeight = FontWeight.Medium,
                    FontFamily = fontFamily,
                    // 比主文字暗一档，但不至于看不清：主题高光往白色提一点。
                    Foreground = new SolidColorBrush(ZodiacPalette.Mix(accent, Colors.White, 0.16)),
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 30,
                    MaxWidth = 1000,
                    Opacity = 0,
                    IsHitTestVisible = false,
                    Effect = new DropShadowEffect
                    {
                        Color = outline,
                        BlurRadius = 16,
                        OffsetX = 0,
                        OffsetY = 0,
                        Opacity = 0.85,
                    },
                };
                textRoot.Children.Add(_subtitle);
            }

            Children.Add(textRoot);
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

            if (_subtitle is not null)
            {
                _subtitle.MaxWidth = Math.Max(240, width * 0.76);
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

            if (_subtitle is not null)
            {
                _subtitle.Text = "";
                _subtitle.Effect = null;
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

            if (_subtitle is not null)
            {
                // 主文案「砸」稳之后再浮现小字，避免一屏文字同时炸出来显得吵。
                var subAppear = Math.Clamp((elapsed - 0.45) / 0.45, 0, 1);
                var subFade = Math.Clamp((duration - elapsed) / 0.8, 0, 1);
                _subtitle.Opacity = Math.Min(subAppear, subFade) * 0.92;
            }
        }

        private static double EaseOutCubic(double t)
        {
            var p = 1 - Math.Clamp(t, 0, 1);
            return 1 - p * p * p;
        }
    }

    /// <summary>
    /// 自绘图层（v1.4.0 赛博奇幻森林）。
    /// 分层：暗色渐变星空 + 星座连线（底）→ 彩带礼花炮 / 升空火箭 / 中心粒子（中）
    ///       → 霓虹流光边框 → 蝴蝶（上，文字在 Panel 层）。
    /// 性能：粒子池固定 239 个（上限 300），蝴蝶 18 只、星星 64 颗全部预分配；
    ///       路径点预计算，逐帧只做索引查表；震屏用矩阵平移，不改窗口位置。
    /// </summary>
    private sealed class ParticleCanvas : Control
    {
        private const int ColorCount = 6;
        private const int AlphaSteps = 8;

        // 粒子预算：中心 84 + 彩带 36 + 火箭星光 66 = 186（硬上限 300，留足性能余量）。
        private const int CenterBurstCount = 84;
        private const int ConfettiCount = 36;
        private const int RocketCount = 6;
        private const int SparksPerRocket = 11;
        private const int TotalParticles = CenterBurstCount + ConfettiCount + RocketCount * SparksPerRocket;

        private const int CenterStart = 0;
        private const int ConfettiStart = CenterBurstCount;
        private const int SparkStart = ConfettiStart + ConfettiCount;

        private const int ButterflyCount = 16;
        private const int OrbitButterflyCount = 8;
        private const int FreeButterflyCount = ButterflyCount - OrbitButterflyCount;
        private const int ButterflyPathPoints = 300;
        private const int StarCount = 48;

        private const double ButterflyPathSeconds = 5.0;

        private enum ParticleKind
        {
            Center,
            Confetti,
            Spark,
        }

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

        /// <summary>星座简笔画：归一化坐标，按顺序连线。</summary>
        private static readonly Point[][] ConstellationPatterns =
        {
            // 北斗七星
            new[]
            {
                new Point(0.04, 0.38), new Point(0.17, 0.30), new Point(0.31, 0.34),
                new Point(0.45, 0.44), new Point(0.59, 0.40), new Point(0.73, 0.48),
                new Point(0.88, 0.42),
            },
            // 猎户座（腰带 + 四肢）
            new[]
            {
                new Point(0.10, 0.24), new Point(0.30, 0.34), new Point(0.48, 0.42),
                new Point(0.66, 0.50), new Point(0.86, 0.62), new Point(0.52, 0.70),
                new Point(0.74, 0.82),
            },
            // 仙后座 W
            new[]
            {
                new Point(0.06, 0.44), new Point(0.27, 0.22), new Point(0.48, 0.46),
                new Point(0.69, 0.20), new Point(0.90, 0.40),
            },
            // 天鹅座十字
            new[]
            {
                new Point(0.50, 0.06), new Point(0.50, 0.30), new Point(0.50, 0.54),
                new Point(0.50, 0.80), new Point(0.22, 0.38), new Point(0.78, 0.38),
            },
        };

        private readonly Random _random;
        private readonly bool _richEffects;
        private readonly Particle[] _particles;
        private readonly Shockwave[] _waves;
        private readonly Rocket[] _rockets;
        private readonly Butterfly[] _butterflies;
        private readonly Point[][] _butterflyPaths;
        private readonly Star[] _stars;
        private readonly Point[][] _constellationPoints;

        // 以下画笔在开播时按主题色一次性预构建，逐帧只读，零分配。
        private readonly IBrush[][] _glowBrushes;
        private readonly IBrush[][] _coreBrushes;
        private readonly Pen[][] _trailPens;
        private readonly Pen[][] _wavePens;
        private readonly Pen[][] _confettiPens;
        private readonly IBrush[] _starBrushes;
        private readonly IBrush[][] _butterflyBrushes;
        private readonly IBrush[][] _butterflyGlowBrushes;
        private readonly Pen[][] _butterflyPens;
        private readonly Pen _constellationPen;
        private readonly Pen _neonOuterPen;
        private readonly Pen _neonInnerPen;
        private readonly Pen[] _flowPens;
        private readonly Pen[] _rocketTrailPens;
        private readonly IBrush _rocketCoreBrush;
        private readonly IBrush _rocketGlowBrush;
        private readonly RadialGradientBrush _centerFlash;
        private readonly IBrush _dimBrush;
        private readonly IBrush _auraBrush;
        private readonly StreamGeometry _butterflyGeometry;

        private double _width;
        private double _height;
        private Point _center;
        private double _elapsed;
        private double _shakeX;
        private double _shakeY;
        private double _lastResizeWidth;
        private double _lastResizeHeight;
        private bool _released;

        public ParticleCanvas(Random random, ZodiacTheme? theme, bool richEffects)
        {
            _random = random;
            _richEffects = richEffects;
            _particles = new Particle[TotalParticles];
            _waves = new Shockwave[4];
            _rockets = new Rocket[RocketCount];
            _butterflies = new Butterfly[ButterflyCount];
            _butterflyPaths = new Point[FreeButterflyCount][];

            var palette = BuildPalette(theme);
            _glowBrushes = BuildGlowBrushes(palette);
            _coreBrushes = BuildCoreBrushes();
            _trailPens = BuildTrailPens(palette);
            _wavePens = BuildWavePens(palette);
            _confettiPens = BuildConfettiPens(palette);
            _starBrushes = BuildStarBrushes(theme);
            _butterflyBrushes = BuildButterflyBrushes(theme);
            _butterflyGlowBrushes = BuildButterflyGlowBrushes(theme);
            _butterflyPens = BuildButterflyPens(theme);
            _constellationPen = new Pen(new SolidColorBrush(WithAlpha(theme?.Accent ?? Color.Parse("#FFD98A"), 105)), 1.25);
            _neonOuterPen = new Pen(new SolidColorBrush(WithAlpha(theme?.Color ?? Color.Parse("#FFD166"), 62)), 10);
            _neonInnerPen = new Pen(new SolidColorBrush(WithAlpha(theme?.Accent ?? Color.Parse("#FFD98A"), 170)), 2.4);
            _flowPens = BuildFlowPens(theme);
            _rocketTrailPens = BuildRocketTrailPens(palette);
            _rocketCoreBrush = new SolidColorBrush(WithAlpha(theme?.Accent ?? Colors.White, 245));
            _rocketGlowBrush = new SolidColorBrush(WithAlpha(theme?.Color ?? Color.Parse("#FFD166"), 95));
            _centerFlash = BuildCenterFlash(theme);
            _dimBrush = BuildDimBrush(theme);
            _auraBrush = BuildAuraBrush(theme);
            _butterflyGeometry = BuildButterflyGeometry();

            for (var i = 0; i < _particles.Length; i++)
            {
                _particles[i] = new Particle();
            }

            for (var i = 0; i < _rockets.Length; i++)
            {
                _rockets[i] = new Rocket();
            }

            for (var i = 0; i < _butterflies.Length; i++)
            {
                _butterflies[i] = new Butterfly();
            }

            _stars = new Star[StarCount];
            _constellationPoints = BuildConstellations();
        }

        public void Resize(double width, double height)
        {
            var nextWidth = Math.Max(320, width);
            var nextHeight = Math.Max(240, height);
            var changed = Math.Abs(nextWidth - _lastResizeWidth) > 1
                          || Math.Abs(nextHeight - _lastResizeHeight) > 1;

            _width = nextWidth;
            _height = nextHeight;
            _center = new Point(_width / 2, _height / 2);

            if (changed || _stars[0] is null)
            {
                _lastResizeWidth = _width;
                _lastResizeHeight = _height;
                BuildStars();
                BuildButterflies();
            }

            InvalidateVisual();
        }

        public void Release()
        {
            _released = true;
            Array.Clear(_particles);
            Array.Clear(_waves);
            Array.Clear(_rockets);
            Array.Clear(_butterflies);
            Array.Clear(_butterflyPaths);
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

            // 震屏：高频正弦指数衰减，只影响绘制矩阵，不碰窗口布局。
            var amp = 8 * Math.Exp(-7 * elapsed);
            _shakeX = Math.Sin(elapsed * 112 + 1.3) * amp;
            _shakeY = Math.Cos(elapsed * 89 + 0.7) * amp * 0.72;

            for (var i = 0; i < _particles.Length; i++)
            {
                var p = _particles[i];
                if (p is null)
                {
                    continue;
                }

                if (!p.Active)
                {
                    if (elapsed < p.Delay)
                    {
                        continue;
                    }

                    if (p.Kind == ParticleKind.Center)
                    {
                        LaunchCenter(p);
                    }
                    else
                    {
                        p.Active = true;
                    }
                }

                if (p.Life <= 0)
                {
                    p.Active = false;
                    continue;
                }

                p.PrevX = p.X;
                p.PrevY = p.Y;
                var drag = Math.Pow(p.Drag, dt);
                p.Vx *= drag;
                p.Vy = p.Vy * drag + p.Gravity * dt;
                p.X += p.Vx * dt;
                p.Y += p.Vy * dt;
                p.Rotation += p.AngularSpeed * dt;
                p.Life -= dt;
            }

            for (var i = 0; i < _rockets.Length; i++)
            {
                var rocket = _rockets[i];
                if (rocket.Exploded || !_richEffects)
                {
                    continue;
                }

                if (!rocket.Active)
                {
                    if (elapsed >= rocket.Delay)
                    {
                        LaunchRocket(rocket, i);
                    }

                    continue;
                }

                rocket.Y += rocket.Vy * dt;
                if (rocket.Y <= rocket.TargetY)
                {
                    ExplodeRocket(rocket, i);
                }
            }

            UpdateButterflies();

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
            // ── 中心三波爆发 ──────────────────────────────────────────────
            for (var i = 0; i < CenterBurstCount; i++)
            {
                var p = _particles[CenterStart + i];
                p.Kind = ParticleKind.Center;
                p.Delay = i < 66
                    ? 0.02
                    : i < 92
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
                p.Gravity = 430;
                p.Drag = 0.30;
            }

            // ── 彩带礼花炮：左右下角向斜上方喷射 ─────────────────────────
            for (var i = 0; i < ConfettiCount && _richEffects; i++)
            {
                var p = _particles[ConfettiStart + i];
                var fromLeft = i % 2 == 0;
                p.Kind = ParticleKind.Confetti;
                p.X = fromLeft ? -12 : _width + 12;
                p.Y = _height * (0.84 + _random.NextDouble() * 0.14);
                p.PrevX = p.X;
                p.PrevY = p.Y;
                p.Vx = (fromLeft ? 1 : -1) * (260 + _random.NextDouble() * 380);
                p.Vy = -(820 + _random.NextDouble() * 420);
                p.Gravity = 920;
                p.Drag = 0.55;
                p.Rotation = _random.NextDouble() * Math.PI * 2;
                p.AngularSpeed = (200 + _random.NextDouble() * 520) * (_random.Next(2) == 0 ? 1 : -1);
                p.Width = 4.5 + _random.NextDouble() * 3.5;
                p.Length = 12 + _random.NextDouble() * 9;
                p.MaxLife = 3.4 + _random.NextDouble() * 1.1;
                p.Life = p.MaxLife;
                // 分两批：开场齐射 + 2.4 秒补射，8 秒全程都有彩带。
                p.Delay = i < ConfettiCount / 2
                    ? _random.NextDouble() * 0.22
                    : 2.3 + _random.NextDouble() * 0.4;
                p.Active = false;
                p.ColorIndex = _random.Next(ColorCount);
            }

            // ── 火箭：每 1 秒一枚，从底部随机位置升空 ────────────────────
            for (var i = 0; i < RocketCount; i++)
            {
                var rocket = _rockets[i];
                rocket.Delay = 0.35 + i * 1.05;
                rocket.X = _width * (0.15 + _random.NextDouble() * 0.7);
                rocket.Y = _height + 12;
                rocket.TargetY = _height * (0.20 + _random.NextDouble() * 0.22);
                rocket.Vy = -(620 + _random.NextDouble() * 260);
                rocket.Active = false;
                rocket.Exploded = false;
                rocket.ColorIndex = _random.Next(ColorCount);
                rocket.Radius = 2.4 + _random.NextDouble() * 1.2;
            }

            var minSide = Math.Min(_width, _height);
            _waves[0] = new Shockwave { Delay = 0.00, Life = 0.70, MaxRadius = minSide * 0.56, ColorIndex = 1 };
            _waves[1] = new Shockwave { Delay = 0.10, Life = 0.85, MaxRadius = minSide * 0.42, ColorIndex = 3 };
            _waves[2] = new Shockwave { Delay = 0.28, Life = 1.00, MaxRadius = minSide * 0.74, ColorIndex = 0 };
            _waves[3] = new Shockwave { Delay = 0.50, Life = 1.15, MaxRadius = minSide * 0.95, ColorIndex = 4 };
        }

        private void LaunchCenter(Particle p)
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

        private void LaunchRocket(Rocket rocket, int index)
        {
            if (index >= RocketCount)
            {
                return;
            }

            rocket.X = _width * (0.15 + _random.NextDouble() * 0.7);
            rocket.Y = _height + 12;
            rocket.TargetY = _height * (0.20 + _random.NextDouble() * 0.22);
            rocket.Active = true;
            rocket.Exploded = false;
        }

        private void ExplodeRocket(Rocket rocket, int index)
        {
            rocket.Exploded = true;
            rocket.Active = false;

            var start = SparkStart + index * SparksPerRocket;
            for (var j = 0; j < SparksPerRocket; j++)
            {
                if (start + j >= _particles.Length)
                {
                    break;
                }

                var p = _particles[start + j];
                var angle = j / (double)SparksPerRocket * Math.PI * 2 + _random.NextDouble() * 0.18;
                var speed = 95 + _random.NextDouble() * 165;
                p.Kind = ParticleKind.Spark;
                p.X = rocket.X;
                p.Y = rocket.Y;
                p.PrevX = p.X;
                p.PrevY = p.Y;
                p.Vx = Math.Cos(angle) * speed;
                p.Vy = Math.Sin(angle) * speed;
                p.Gravity = 150;
                p.Drag = 0.45;
                p.Radius = 1.5 + _random.NextDouble() * 2.0;
                p.ColorIndex = _random.Next(ColorCount);
                p.MaxLife = 0.9 + _random.NextDouble() * 0.8;
                p.Life = p.MaxLife;
                p.Delay = 0;
                p.Active = true;
            }
        }

        public override void Render(DrawingContext context)
        {
            if (_released || _width <= 0 || _height <= 0)
            {
                return;
            }

            // 0) 全屏底色 + 中心幸运色光晕（背景不参与震屏，避免边缘露底）。
            var screen = new Rect(0, 0, _width, _height);
            context.DrawRectangle(_dimBrush, null, screen);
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

            var shake = Matrix.CreateTranslation(_shakeX, _shakeY);

            // 2) 星空 + 星座连线（底）
            using (context.PushTransform(shake))
            {
                DrawStars(context);
                DrawConstellations(context);
            }

            // 3) 中景：彩带 / 火箭 / 中心粒子 / 星光
            using (context.PushTransform(shake))
            {
                DrawConfetti(context);
                DrawRockets(context);
                DrawShockwaves(context);
                DrawParticles(context);
            }

            // 4) 霓虹流光边框：贴屏幕边缘，不随震屏移动
            DrawNeonBorder(context);

            // 5) 蝴蝶：顶层，围绕文字与画面翻飞
            using (context.PushTransform(shake))
            {
                DrawButterflies(context);
            }
        }

        private void DrawStars(DrawingContext context)
        {
            if (!_richEffects)
            {
                return;
            }

            for (var i = 0; i < _stars.Length; i++)
            {
                var star = _stars[i];
                var twinkle = 0.45 + 0.4 * Math.Sin(_elapsed * star.Speed + star.Phase);
                var index = Math.Clamp((int)(twinkle * (_starBrushes.Length - 1)), 0, _starBrushes.Length - 1);
                var radius = star.Size * (0.8 + twinkle * 0.4);
                context.DrawEllipse(_starBrushes[index], null, new Point(star.X * _width, star.Y * _height), radius, radius);
            }
        }

        private void DrawConstellations(DrawingContext context)
        {
            if (!_richEffects)
            {
                return;
            }

            for (var c = 0; c < _constellationPoints.Length; c++)
            {
                var points = _constellationPoints[c];
                if (points.Length < 2)
                {
                    continue;
                }

                for (var i = 0; i < points.Length - 1; i++)
                {
                    context.DrawLine(_constellationPen, points[i], points[i + 1]);
                }

                for (var i = 0; i < points.Length; i++)
                {
                    context.DrawEllipse(_starBrushes[5], null, points[i], 1.7, 1.7);
                }
            }
        }

        private void DrawConfetti(DrawingContext context)
        {
            if (!_richEffects)
            {
                return;
            }

            for (var i = 0; i < ConfettiCount; i++)
            {
                var p = _particles[ConfettiStart + i];
                if (p is null || !p.Active || p.Life <= 0)
                {
                    continue;
                }

                var lifeRatio = Math.Clamp(p.Life / p.MaxLife, 0, 1);
                var alphaIndex = Math.Clamp((int)(lifeRatio * (AlphaSteps - 1)), 0, AlphaSteps - 1);
                var pen = _confettiPens[p.ColorIndex][alphaIndex];

                // 直接画一条按当前角度旋转的短线：比 PushTransform + DrawRectangle 少一次图层变换。
                var half = p.Length / 2;
                var cos = Math.Cos(p.Rotation);
                var sin = Math.Sin(p.Rotation);
                context.DrawLine(
                    pen,
                    new Point(p.X - cos * half, p.Y - sin * half),
                    new Point(p.X + cos * half, p.Y + sin * half));
            }
        }

        private void DrawRockets(DrawingContext context)
        {
            if (!_richEffects)
            {
                return;
            }

            for (var i = 0; i < _rockets.Length; i++)
            {
                var rocket = _rockets[i];
                if (!rocket.Active || rocket.Exploded)
                {
                    continue;
                }

                var pen = _rocketTrailPens[rocket.ColorIndex];
                context.DrawLine(pen, new Point(rocket.X, rocket.Y), new Point(rocket.X, rocket.Y + 62));
                context.DrawEllipse(_rocketGlowBrush, null, new Point(rocket.X, rocket.Y), 9, 9);
                context.DrawEllipse(_rocketCoreBrush, null, new Point(rocket.X, rocket.Y), rocket.Radius, rocket.Radius);
            }
        }

        private void DrawShockwaves(DrawingContext context)
        {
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
        }

        private void DrawParticles(DrawingContext context)
        {
            for (var i = 0; i < _particles.Length; i++)
            {
                var p = _particles[i];
                if (p is null || !p.Active || p.Life <= 0)
                {
                    continue;
                }

                if (p.Kind == ParticleKind.Confetti)
                {
                    continue; // 彩带在 DrawConfetti 里按矩形绘制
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

                var glowRadius = p.Radius * (2.2 + lifeRatio * 1.4);
                context.DrawEllipse(_glowBrushes[p.ColorIndex][alphaIndex], null, new Point(p.X, p.Y), glowRadius, glowRadius);
                context.DrawEllipse(_coreBrushes[p.ColorIndex][alphaIndex], null, new Point(p.X, p.Y), p.Radius * lifeRatio, p.Radius * lifeRatio);
            }
        }

        private void DrawNeonBorder(DrawingContext context)
        {
            var rect = new Rect(2, 2, Math.Max(1, _width - 4), Math.Max(1, _height - 4));
            context.DrawRectangle(null, _neonOuterPen, rect);
            context.DrawRectangle(null, _neonInnerPen, rect);

            if (!_richEffects)
            {
                return;
            }

            // 流光沿四边匀速移动：画 3 段长度递减的高亮线，形成拖尾。
            var perimeter = 2 * (_width + _height);
            if (perimeter <= 0)
            {
                return;
            }

            var head = (_elapsed * 260) % perimeter;
            DrawFlowSegment(context, head, 120, _flowPens[2]);
            DrawFlowSegment(context, (head - 90 + perimeter) % perimeter, 70, _flowPens[1]);
            DrawFlowSegment(context, (head - 150 + perimeter) % perimeter, 36, _flowPens[0]);
        }

        private void DrawFlowSegment(DrawingContext context, double position, double length, Pen pen)
        {
            var w = _width;
            var h = _height;
            double x1;
            double y1;
            double x2;
            double y2;

            if (position < w)
            {
                x1 = position;
                y1 = 2;
                x2 = Math.Min(w, position + length);
                y2 = 2;
            }
            else if (position < w + h)
            {
                x1 = w - 2;
                y1 = position - w;
                x2 = w - 2;
                y2 = Math.Min(h, position - w + length);
            }
            else if (position < 2 * w + h)
            {
                x1 = position - w - h;
                y1 = h - 2;
                x2 = Math.Min(w, position - w - h + length);
                y2 = h - 2;
            }
            else
            {
                x1 = 2;
                y1 = position - 2 * w - h;
                x2 = 2;
                y2 = Math.Min(h, position - 2 * w - h + length);
            }

            context.DrawLine(pen, new Point(x1, y1), new Point(x2, y2));
        }

        private void DrawButterflies(DrawingContext context)
        {
            if (!_richEffects)
            {
                return;
            }

            for (var i = 0; i < _butterflies.Length; i++)
            {
                var butterfly = _butterflies[i];
                if (butterfly.Opacity <= 0.01)
                {
                    continue;
                }

                var wing = 0.55 + 0.45 * Math.Abs(Math.Sin(_elapsed * butterfly.WingSpeed + butterfly.Phase));

                // 用 4 档预建画刷代替 PushOpacity：后者会给每只蝴蝶创建一次全屏图层，
                // 18 只叠加会直接把帧率打到个位数。
                var alphaIndex = Math.Clamp((int)(butterfly.Opacity * 3.999), 0, 3);
                var fill = _butterflyBrushes[butterfly.ColorIndex][alphaIndex];
                var glow = _butterflyGlowBrushes[butterfly.ColorIndex][alphaIndex];
                var pen = _butterflyPens[butterfly.ColorIndex][alphaIndex];

                using (context.PushTransform(
                           Matrix.CreateScale(wing * butterfly.Scale, butterfly.Scale) *
                           Matrix.CreateRotation(butterfly.Angle) *
                           Matrix.CreateTranslation(butterfly.X, butterfly.Y)))
                {
                    // 外发光收小，避免把蝴蝶轮廓糊成一个圆。
                    context.DrawEllipse(glow, null, default, 14, 14);
                    context.DrawGeometry(fill, pen, _butterflyGeometry);
                }
            }
        }

        private void BuildStars()
        {
            for (var i = 0; i < _stars.Length; i++)
            {
                var star = _stars[i] ?? new Star();
                star.X = _random.NextDouble();
                star.Y = _random.NextDouble() * 0.9;
                star.Speed = 0.8 + _random.NextDouble() * 2.4;
                star.Phase = _random.NextDouble() * Math.PI * 2;
                star.Size = 0.7 + _random.NextDouble() * 1.5;
                _stars[i] = star;
            }
        }

        private Point[][] BuildConstellations()
        {
            var result = new Point[ConstellationPatterns.Length][];
            for (var c = 0; c < ConstellationPatterns.Length; c++)
            {
                var pattern = ConstellationPatterns[c];
                var points = new Point[pattern.Length];
                for (var i = 0; i < pattern.Length; i++)
                {
                    points[i] = new Point(pattern[i].X * _width, pattern[i].Y * _height);
                }

                result[c] = points;
            }

            return result;
        }

        private void BuildButterflies()
        {
            // 飞入组：预计算 5 秒 × 60fps 的路径点，逐帧只查表。
            for (var b = 0; b < FreeButterflyCount; b++)
            {
                var side = b % 3;
                Point start;
                Point end;
                if (side == 0)
                {
                    start = new Point(_width * (0.1 + _random.NextDouble() * 0.2), _height + 40);
                    end = new Point(_width * (0.62 + _random.NextDouble() * 0.28), -50);
                }
                else if (side == 1)
                {
                    start = new Point(-40, _height * (0.5 + _random.NextDouble() * 0.3));
                    end = new Point(_width + 50, _height * (0.1 + _random.NextDouble() * 0.3));
                }
                else
                {
                    start = new Point(_width + 40, _height * (0.55 + _random.NextDouble() * 0.25));
                    end = new Point(-50, _height * (0.15 + _random.NextDouble() * 0.3));
                }

                var control1 = new Point(
                    start.X + (_random.NextDouble() - 0.5) * _width * 0.6,
                    start.Y - _height * (0.3 + _random.NextDouble() * 0.2));
                var control2 = new Point(
                    end.X + (_random.NextDouble() - 0.5) * _width * 0.5,
                    end.Y + _height * (0.3 + _random.NextDouble() * 0.2));

                var phase = _random.NextDouble() * Math.PI * 2;
                var wobbleX = 18 + _random.NextDouble() * 22;
                var wobbleY = 12 + _random.NextDouble() * 16;

                var path = new Point[ButterflyPathPoints];
                for (var i = 0; i < ButterflyPathPoints; i++)
                {
                    var t = i / (double)(ButterflyPathPoints - 1);
                    var basePoint = CubicBezier(start, control1, control2, end, t);
                    path[i] = new Point(
                        basePoint.X + Math.Sin(t * Math.PI * 4 + phase) * wobbleX,
                        basePoint.Y + Math.Sin(t * Math.PI * 6 + phase) * wobbleY);
                }

                _butterflyPaths[b] = path;
            }

            // 环绕组 + 飞入组参数
            for (var i = 0; i < ButterflyCount; i++)
            {
                var butterfly = _butterflies[i] ?? new Butterfly();
                butterfly.Scale = 1.05 + _random.NextDouble() * 0.65;
                butterfly.Phase = _random.NextDouble() * Math.PI * 2;
                butterfly.WingSpeed = 8 + _random.NextDouble() * 7;
                butterfly.Angle = _random.NextDouble() * Math.PI * 2;
                butterfly.ColorIndex = i % 3;
                butterfly.Opacity = 1;

                if (i < OrbitButterflyCount)
                {
                    butterfly.Orbit = true;
                    butterfly.OrbitAngle = i / (double)OrbitButterflyCount * Math.PI * 2;
                    butterfly.OrbitRadiusX = _width * (0.22 + _random.NextDouble() * 0.12);
                    butterfly.OrbitRadiusY = _height * (0.12 + _random.NextDouble() * 0.08);
                    butterfly.OrbitSpeed = 0.35 + _random.NextDouble() * 0.35;
                    butterfly.OrbitWobble = 14 + _random.NextDouble() * 18;
                    butterfly.EnterDelay = 0.35 + _random.NextDouble() * 0.5;
                }
                else
                {
                    butterfly.Orbit = false;
                    butterfly.PathIndex = i - OrbitButterflyCount;
                    butterfly.EnterDelay = (i - OrbitButterflyCount) * 0.26 + _random.NextDouble() * 0.2;
                    butterfly.PathDuration = ButterflyPathSeconds;
                }

                _butterflies[i] = butterfly;
            }
        }

        private void UpdateButterflies()
        {
            // 蝴蝶位置只在这里算：路径组查表，环绕组用三角函数的椭圆轨道（O(1)）。
            for (var i = 0; i < _butterflies.Length; i++)
            {
                var butterfly = _butterflies[i];
                var t = _elapsed - butterfly.EnterDelay;
                if (t < 0)
                {
                    butterfly.Opacity = 0;
                    continue;
                }

                if (butterfly.Orbit)
                {
                    var angle = butterfly.OrbitAngle + t * butterfly.OrbitSpeed;
                    butterfly.X = _center.X + Math.Cos(angle) * butterfly.OrbitRadiusX;
                    butterfly.Y = _center.Y + Math.Sin(angle) * butterfly.OrbitRadiusY
                                                + Math.Sin(t * 1.7 + butterfly.Phase) * butterfly.OrbitWobble;
                    butterfly.Angle = angle + Math.PI / 2;
                    butterfly.Opacity = 1;
                }
                else
                {
                    var path = _butterflyPaths[butterfly.PathIndex];
                    if (path is null || path.Length == 0)
                    {
                        butterfly.Opacity = 0;
                        continue;
                    }

                    var progress = t / butterfly.PathDuration;
                    if (progress >= 1)
                    {
                        butterfly.Opacity = 0;
                        continue;
                    }

                    var index = Math.Clamp((int)(progress * (path.Length - 1)), 0, path.Length - 1);
                    var point = path[index];
                    butterfly.X = point.X;
                    butterfly.Y = point.Y;
                    butterfly.Angle = Math.Sin(t * 1.3 + butterfly.Phase) * 0.5;
                    butterfly.Opacity = progress < 0.08
                        ? progress / 0.08
                        : progress > 0.9
                            ? (1 - progress) / 0.1
                            : 1;
                }
            }
        }

        private static Point CubicBezier(Point p0, Point p1, Point p2, Point p3, double t)
        {
            var u = 1 - t;
            var a = u * u * u;
            var b = 3 * u * u * t;
            var c = 3 * u * t * t;
            var d = t * t * t;
            return new Point(
                a * p0.X + b * p1.X + c * p2.X + d * p3.X,
                a * p0.Y + b * p1.Y + c * p2.Y + d * p3.Y);
        }

        private static StreamGeometry BuildButterflyGeometry()
        {
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                // 左上翅
                ctx.BeginFigure(new Point(0, -1), true);
                ctx.CubicBezierTo(new Point(-4, -12), new Point(-15, -14), new Point(-13, -3));
                ctx.CubicBezierTo(new Point(-12, 2), new Point(-5, 4), new Point(0, 1));
                ctx.EndFigure(true);

                // 左下翅
                ctx.BeginFigure(new Point(0, 1), true);
                ctx.CubicBezierTo(new Point(-7, 2), new Point(-11, 8), new Point(-7, 12));
                ctx.CubicBezierTo(new Point(-3, 14), new Point(0, 6), new Point(0, 1));
                ctx.EndFigure(true);

                // 右上翅
                ctx.BeginFigure(new Point(0, -1), true);
                ctx.CubicBezierTo(new Point(4, -12), new Point(15, -14), new Point(13, -3));
                ctx.CubicBezierTo(new Point(12, 2), new Point(5, 4), new Point(0, 1));
                ctx.EndFigure(true);

                // 右下翅
                ctx.BeginFigure(new Point(0, 1), true);
                ctx.CubicBezierTo(new Point(7, 2), new Point(11, 8), new Point(7, 12));
                ctx.CubicBezierTo(new Point(3, 14), new Point(0, 6), new Point(0, 1));
                ctx.EndFigure(true);
            }

            return geometry;
        }

        /// <summary>
        /// 粒子光晕：纯色 + 低透明度，不再逐粒子使用 RadialGradientBrush。
        /// 200 个渐变 shader 每帧重绑是 39fps 的主要瓶颈之一；纯色椭圆填充快一个量级。
        /// </summary>
        private static IBrush[][] BuildGlowBrushes(Color[] palette)
        {
            var result = new IBrush[ColorCount][];
            for (var c = 0; c < ColorCount; c++)
            {
                var color = palette[c];
                result[c] = new IBrush[AlphaSteps];
                for (var a = 0; a < AlphaSteps; a++)
                {
                    var alpha = (byte)((a + 1) * 105 / AlphaSteps);
                    result[c][a] = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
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

        private static Pen[][] BuildConfettiPens(Color[] palette)
        {
            var result = new Pen[ColorCount][];
            for (var c = 0; c < ColorCount; c++)
            {
                var color = palette[c];
                result[c] = new Pen[AlphaSteps];
                for (var a = 0; a < AlphaSteps; a++)
                {
                    var alpha = (byte)((a + 1) * 245 / AlphaSteps);
                    result[c][a] = new Pen(new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B)), 4.2);
                }
            }

            return result;
        }

        private static IBrush[] BuildStarBrushes(ZodiacTheme? theme)
        {
            var baseColor = theme?.Accent ?? Color.Parse("#FFF3D6");
            var result = new IBrush[6];
            for (var i = 0; i < result.Length; i++)
            {
                var alpha = (byte)(40 + i * 42);
                result[i] = new SolidColorBrush(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B));
            }

            return result;
        }

        private static Color[] ButterflyColors(ZodiacTheme? theme)
        {
            var color = theme?.Color ?? Color.Parse("#FFD166");
            var accent = theme?.Accent ?? Color.Parse("#FFF3D6");
            return new[]
            {
                color,
                accent,
                ZodiacPalette.Mix(color, Colors.White, 0.45),
            };
        }

        private static IBrush[][] BuildButterflyBrushes(ZodiacTheme? theme)
        {
            var colors = ButterflyColors(theme);
            var result = new IBrush[colors.Length][];
            for (var c = 0; c < colors.Length; c++)
            {
                result[c] = new IBrush[4];
                for (var a = 0; a < 4; a++)
                {
                    var alpha = (byte)((a + 1) * 235 / 4);
                    result[c][a] = new SolidColorBrush(WithAlpha(colors[c], alpha));
                }
            }

            return result;
        }

        private static IBrush[][] BuildButterflyGlowBrushes(ZodiacTheme? theme)
        {
            var colors = ButterflyColors(theme);
            var result = new IBrush[colors.Length][];
            for (var c = 0; c < colors.Length; c++)
            {
                result[c] = new IBrush[4];
                for (var a = 0; a < 4; a++)
                {
                    var alpha = (byte)((a + 1) * 46 / 4);
                    result[c][a] = new SolidColorBrush(WithAlpha(colors[c], alpha));
                }
            }

            return result;
        }

        private static Pen[][] BuildButterflyPens(ZodiacTheme? theme)
        {
            var accent = theme?.Accent ?? Color.Parse("#FFF3D6");
            var result = new Pen[ButterflyColors(theme).Length][];
            for (var c = 0; c < result.Length; c++)
            {
                result[c] = new Pen[4];
                for (var a = 0; a < 4; a++)
                {
                    var alpha = (byte)((a + 1) * 245 / 4);
                    result[c][a] = new Pen(new SolidColorBrush(WithAlpha(accent, alpha)), 1.6);
                }
            }

            return result;
        }

        private static Pen[] BuildFlowPens(ZodiacTheme? theme)
        {
            var color = theme?.Accent ?? Color.Parse("#FFF3D6");
            return new[]
            {
                new Pen(new SolidColorBrush(WithAlpha(color, 70)), 2.0),
                new Pen(new SolidColorBrush(WithAlpha(color, 140)), 2.6),
                new Pen(new SolidColorBrush(WithAlpha(color, 235)), 3.2),
            };
        }

        private static Pen[] BuildRocketTrailPens(Color[] palette)
        {
            var result = new Pen[ColorCount];
            for (var c = 0; c < ColorCount; c++)
            {
                var color = palette[c];
                result[c] = new Pen(new SolidColorBrush(WithAlpha(color, 185)), 3.2);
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

        /// <summary>不透明主题暗底：主题色压到约 6%，整屏像浸在幸运色里，而不是死黑。</summary>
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

        private static Color WithAlpha(Color color, byte alpha)
            => Color.FromArgb(alpha, color.R, color.G, color.B);

        private static byte ClampByte(int value) => (byte)Math.Clamp(value, 0, 255);

        private static double EaseOutCubic(double t)
        {
            var p = 1 - Math.Clamp(t, 0, 1);
            return 1 - p * p * p;
        }

        private sealed class Particle
        {
            public ParticleKind Kind;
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
            public double Rotation;
            public double AngularSpeed;
            public double Width;
            public double Length;
            public double Gravity;
            public double Drag;
            public int ColorIndex;
            public bool Active;
        }

        private sealed class Rocket
        {
            public double X;
            public double Y;
            public double Vy;
            public double TargetY;
            public double Delay;
            public double Radius;
            public int ColorIndex;
            public bool Active;
            public bool Exploded;
        }

        private sealed class Butterfly
        {
            public double X;
            public double Y;
            public double Scale;
            public double Phase;
            public double WingSpeed;
            public double Angle;
            public double Opacity;
            public double EnterDelay;
            public double PathDuration;
            public int ColorIndex;
            public int PathIndex;
            public bool Orbit;
            public double OrbitAngle;
            public double OrbitRadiusX;
            public double OrbitRadiusY;
            public double OrbitSpeed;
            public double OrbitWobble;
        }

        private sealed class Star
        {
            public double X;
            public double Y;
            public double Speed;
            public double Phase;
            public double Size;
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
