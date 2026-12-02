using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using BirthdayPlus.Effects;
using BirthdayPlus.Models;
using BirthdayPlus.Services;
using BirthdayPlus.Settings;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Attributes;

namespace BirthdayPlus.Components;

/// <summary>
/// 主界面生日卡片。有寿星时显示「🎂 姓名 生日快乐 + AI 签文」；
/// 没有寿星时默认显示极简的「今日无生日」（可在设置里改成隐藏）。
/// 左键 / 右键点击卡片 = 手动预览一次 AI + 蛋糕雨。
/// </summary>
[ComponentInfo(
    "E4B7A2C9-5D61-4F83-9A0B-7C2E8D4F6A15",
    "生日惊喜",
    "\uE8BD",
    "显示今日寿星与 AI 专属祝福；点击卡片可预览蛋糕雨。")]
public sealed class BirthdayComponent : ComponentBase
{
    private readonly BirthdayState _state;
    private readonly BirthdayScheduler _scheduler;
    private readonly BirthdayPlusSettings _settings;

    private readonly Border _root;
    private readonly TextBlock _icon;
    private readonly TextBlock _title;
    private readonly TextBlock _wish;
    private readonly TextBlock _flavor;

    private bool _subscribed;
    private bool _previewing;

    public BirthdayComponent(
        BirthdayState state,
        BirthdayScheduler scheduler,
        BirthdayPlusSettings settings)
    {
        _state = state;
        _scheduler = scheduler;
        _settings = settings;

        _icon = new TextBlock
        {
            Text = "🎂",
            FontSize = 22,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 2, 0),
        };

        _title = new TextBlock
        {
            Text = "今日无生日",
            FontSize = 16,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        _wish = new TextBlock
        {
            Text = "",
            FontSize = 12,
            Opacity = 0.8,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 380,
            IsVisible = false,
        };

        // 个性小字：签名 / 担 / 寄语。字号更小、更淡，作为签文下面的「手写注脚」。
        _flavor = new TextBlock
        {
            Text = "",
            FontSize = 11,
            Opacity = 0.78,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 380,
            LineHeight = 16,
            IsVisible = false,
        };

        var textPanel = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = 1,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { _title, _wish, _flavor },
        };

        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { _icon, textPanel },
        };

        _root = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#1FFF6B9D")),
            BorderBrush = new SolidColorBrush(Color.Parse("#33FF6B9D")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10, 5, 12, 5),
            Margin = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 150,
            MaxWidth = 430,
            Child = content,
        };

        ToolTip.SetTip(_root, "点击预览生日特效（AI 祝福 + 蛋糕雨）");
        _root.PointerPressed += OnPointerPressed;

        Content = _root;

        AttachedToVisualTree += (_, _) =>
        {
            Subscribe();
            UpdateDisplay();
        };
        DetachedFromVisualTree += (_, _) => Unsubscribe();
    }

    private void Subscribe()
    {
        if (_subscribed)
        {
            return;
        }

        _state.Changed += OnStateChanged;
        _subscribed = true;
    }

    private void Unsubscribe()
    {
        if (!_subscribed)
        {
            return;
        }

        _state.Changed -= OnStateChanged;
        _subscribed = false;
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            UpdateDisplay();
        }
        else
        {
            Dispatcher.UIThread.Post(UpdateDisplay);
        }
    }

    private void UpdateDisplay()
    {
        try
        {
            if (!_settings.Enabled)
            {
                _root.IsVisible = false;
                return;
            }

            var snapshot = _state.Snapshot();

            if (!snapshot.HasBirthday)
            {
                if (_settings.HideWhenNoBirthday)
                {
                    _root.IsVisible = false;
                    return;
                }

                _root.IsVisible = true;
                _root.Opacity = 0.55;
                _icon.Text = "🎂";
                _title.Text = "今日无生日";
                _wish.Text = "";
                _wish.IsVisible = false;
                _flavor.Text = "";
                _flavor.IsVisible = false;
                RestoreDefaultTint();
                return;
            }

            _root.IsVisible = true;
            _root.Opacity = 1;
            _icon.Text = "🎂";
            _title.Text = snapshot.IsPreview
                ? snapshot.CelebrationText + "（预览）"
                : snapshot.CelebrationText;

            var wishText = string.Join(
                "  ",
                snapshot.Wishes
                    .Select(w => w.Text)
                    .Where(t => !string.IsNullOrWhiteSpace(t)));

            _wish.Text = wishText;
            _wish.IsVisible = wishText.Length > 0;

            var flavor = BuildFlavorText(snapshot);
            _flavor.Text = flavor;
            _flavor.IsVisible = flavor.Length > 0;

            // 同学填了专属色时，卡片底色/边框/小字一起跟着变，和全屏特效保持同一套配色。
            ApplyCustomTint(snapshot);
        }
        catch
        {
            // 组件刷新失败绝不能影响宿主。
        }
    }

    /// <summary>卡片底色的默认基色（粉色系，与插件图标一致）。</summary>
    private static readonly Color TintBase = Color.Parse("#FF6B9D");

    /// <summary>拼装卡片的个性小字：签名 / 担 / 寄语，最多 3 位同学。</summary>
    private static string BuildFlavorText(BirthdaySnapshot snapshot)
    {
        var who = snapshot.Students.Where(s => s.HasProfile).Take(3).ToList();
        if (who.Count == 0)
        {
            return "";
        }

        var lines = new List<string>(who.Count * 2);
        foreach (var student in who)
        {
            var head = new List<string>(2);
            if (student.Signature.Length > 0)
            {
                head.Add("「" + student.Signature + "」");
            }

            if (student.Idol.Length > 0)
            {
                head.Add("担 · " + student.Idol);
            }

            if (head.Count > 0)
            {
                lines.Add(who.Count > 1
                    ? student.Name + " " + string.Join("  ", head)
                    : string.Join("  ", head));
            }

            if (student.FutureMessage.Length > 0)
            {
                lines.Add("—— " + student.FutureMessage);
            }
        }

        return string.Join("\n", lines);
    }

    /// <summary>取名单里第一位填了合法专属色的同学。</summary>
    private static Color? FindCustomColor(BirthdaySnapshot snapshot)
    {
        foreach (var student in snapshot.Students)
        {
            if (student.HasCustomColor && ZodiacPalette.TryParseHex(student.CustomColor, out var color))
            {
                return color;
            }
        }

        return null;
    }

    /// <summary>有专属色就整体换色，没有则回到默认粉色。</summary>
    private void ApplyCustomTint(BirthdaySnapshot snapshot)
    {
        if (FindCustomColor(snapshot) is not { } color)
        {
            RestoreDefaultTint();
            return;
        }

        _root.Background = new SolidColorBrush(Color.FromArgb(0x26, color.R, color.G, color.B));
        _root.BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, color.R, color.G, color.B));
        _flavor.Foreground = new SolidColorBrush(ZodiacPalette.Mix(color, Colors.White, 0.55));
        _flavor.Opacity = 0.95;
    }

    private void RestoreDefaultTint()
    {
        _root.Background = new SolidColorBrush(Color.FromArgb(0x1F, TintBase.R, TintBase.G, TintBase.B));
        _root.BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, TintBase.R, TintBase.G, TintBase.B));
        _flavor.ClearValue(TextBlock.ForegroundProperty);
        _flavor.Opacity = 0.78;
    }

    private async void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        try
        {
            var point = e.GetCurrentPoint(_root);
            if (!point.Properties.IsLeftButtonPressed && !point.Properties.IsRightButtonPressed)
            {
                return;
            }

            if (_previewing || _scheduler.IsBusy)
            {
                return;
            }

            _previewing = true;
            await _scheduler.PreviewAsync();
        }
        catch (Exception ex)
        {
            PluginLog.Warn("组件点击预览失败（已忽略）：" + ex.GetType().Name);
        }
        finally
        {
            _previewing = false;
        }
    }
}
