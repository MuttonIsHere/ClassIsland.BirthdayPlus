using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using BirthdayPlus.Effects;
using BirthdayPlus.Models;
using BirthdayPlus.Services;

namespace BirthdayPlus.Settings;

/// <summary>
/// 「详细编辑」弹窗：表格行放不下的字段全部收在这里。
/// 纪律：
///   · 从头到尾只改草稿副本，点「保存」才一次性写回原对象；点「取消」原对象一字不动；
///   · 专属色只接受 Hex，输入过程中实时预览，非法值不会写进模型；
///   · 任何异常都留在窗内提示，不影响宿主。
/// </summary>
public sealed class StudentEditorWindow : Window
{
    /// <summary>预设色板：12 个常用高饱和色，够同学/老师快速挑一个不踩雷的。</summary>
    private static readonly (string Hex, string Name)[] Palette =
    {
        ("#FF6B9D", "樱粉"), ("#F72585", "玫红"), ("#FF5E5B", "珊瑚"), ("#FF9F1C", "琥珀"),
        ("#FFD166", "暖金"), ("#8AC926", "青柠"), ("#06D6A0", "薄荷"), ("#00C896", "翡翠"),
        ("#4CC9F0", "星蓝"), ("#3A86FF", "钴蓝"), ("#7F5AF0", "紫罗兰"), ("#E0B0FF", "水晶紫"),
    };

    private readonly BirthdayStudent _source;
    private readonly BirthdayStudent _draft = new();

    private readonly TextBox _nameBox;
    private readonly TextBox _birthdayBox;
    private readonly TextBox _tagsBox;
    private readonly TextBox _signatureBox;
    private readonly TextBox _idolBox;
    private readonly TextBox _futureBox;
    private readonly TextBox _colorBox;
    private readonly Border _colorPreview;
    private readonly TextBlock _colorHint;
    private readonly TextBlock _errorText;
    private readonly List<Border> _swatches = new();

    /// <summary>true 表示用户点了保存（父页面据此决定是否落盘）。</summary>
    public bool Saved { get; private set; }

    /// <summary>设计器/兜底用的无参构造。</summary>
    public StudentEditorWindow()
        : this(new BirthdayStudent())
    {
    }

    public StudentEditorWindow(BirthdayStudent student)
    {
        _source = student ?? new BirthdayStudent();
        _draft.CopyProfileFrom(_source);

        Title = "详细编辑 · " + DisplayName(_draft);
        Width = 580;
        Height = 730;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        _nameBox = new TextBox
        {
            Text = _draft.Name,
            Watermark = "姓名（必填）",
            MaxLength = 24,
        };
        HookTitleRefresh(_nameBox);

        _birthdayBox = new TextBox
        {
            Text = _draft.BirthdayInput,
            Watermark = "2008-12-08、12-08 或 农历 2008-12-08",
        };

        _tagsBox = new TextBox
        {
            Text = _draft.TagsText,
            Watermark = "用顿号分隔，如：喜欢打篮球、数学课代表",
            MaxLength = 120,
        };

        _signatureBox = new TextBox
        {
            Text = _draft.Signature,
            Watermark = "一句话人设，如：不努力就去搬砖",
            MaxLength = 40,
        };

        _idolBox = new TextBox
        {
            Text = _draft.Idol,
            Watermark = "担 / 偶像 / 喜欢的明星，如：周杰伦",
            MaxLength = 24,
        };

        _futureBox = new TextBox
        {
            Text = _draft.FutureMessage,
            Watermark = "写给未来的自己（会出现在全屏特效小字里）",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 92,
            MaxLength = 80,
        };

        _colorPreview = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
        };

        _colorBox = new TextBox
        {
            Watermark = "#FF6B9D",
            MaxLength = 9,
            Width = 120,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _colorBox.Text = _draft.CustomColor;
        _colorBox.TextChanged += (_, _) => UpdateColorPreview();

        _colorHint = new TextBlock
        {
            FontSize = 11,
            Opacity = 0.7,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
        };

        _errorText = new TextBlock
        {
            Foreground = Brushes.IndianRed,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false,
            Margin = new Thickness(0, 4, 0, 0),
        };

        Content = BuildContent();
        UpdateColorPreview();
    }

    private Control BuildContent()
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = 10,
            Margin = new Thickness(22, 18, 22, 18),
        };

        panel.Children.Add(FieldRow("姓名", _nameBox));
        panel.Children.Add(FieldRow("生日", _birthdayBox));
        panel.Children.Add(Hint("支持 2008-12-08、12-08；农历生日写「农历 2008-12-08」，只填月日则不计年龄。"));
        panel.Children.Add(FieldRow("标签", _tagsBox));
        panel.Children.Add(FieldRow("签名", _signatureBox));
        panel.Children.Add(FieldRow("担 / 偶像", _idolBox));
        panel.Children.Add(FieldRow("未来寄语", _futureBox));
        panel.Children.Add(BuildColorPicker());
        panel.Children.Add(_errorText);

        var cancel = new Button
        {
            Content = "取消",
            Padding = new Thickness(20, 7, 20, 7),
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 0, 8, 0),
        };
        cancel.Click += (_, _) => Close();

        var save = new Button
        {
            Content = "保存",
            Padding = new Thickness(24, 7, 24, 7),
            HorizontalAlignment = HorizontalAlignment.Right,
            Background = new SolidColorBrush(Color.Parse("#FF6B9D")),
            Foreground = Brushes.White,
        };
        save.Click += OnSaveClick;

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 0,
            Margin = new Thickness(0, 8, 0, 0),
            Children = { cancel, save },
        };
        panel.Children.Add(buttons);

        return new ScrollViewer
        {
            Content = panel,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
    }

    /// <summary>专属色：预览块 + Hex 输入 + 一键清除 + 12 色预设板。</summary>
    private Control BuildColorPicker()
    {
        var head = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 0,
            Children = { _colorPreview, _colorBox, _colorHint },
        };

        var clear = new Button
        {
            Content = "清除",
            Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        clear.Click += (_, _) => _colorBox.Text = "";
        head.Children.Add(clear);

        var swatches = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        foreach (var (hex, name) in Palette)
        {
            var color = Color.Parse(hex);
            var swatch = new Border
            {
                Width = 30,
                Height = 30,
                CornerRadius = new CornerRadius(7),
                Margin = new Thickness(0, 0, 7, 7),
                Background = new SolidColorBrush(color),
                BorderThickness = new Thickness(2),
                BorderBrush = Brushes.Transparent,
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            ToolTip.SetTip(swatch, name + " " + hex);
            var captured = hex;
            swatch.PointerPressed += (_, _) => _colorBox.Text = captured;
            _swatches.Add(swatch);
            swatches.Children.Add(swatch);
        }

        var block = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = 0,
            Children = { head, swatches },
        };

        var label = new TextBlock
        {
            Text = "专属色",
            FontWeight = FontWeight.SemiBold,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 8, 0, 0),
            Width = 84,
        };

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("84,*") };
        Grid.SetColumn(label, 0);
        Grid.SetColumn(block, 1);
        grid.Children.Add(label);
        grid.Children.Add(block);
        return grid;
    }

    private static Control FieldRow(string label, Control input)
    {
        var text = new TextBlock
        {
            Text = label,
            FontWeight = FontWeight.SemiBold,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(text, 0);
        Grid.SetColumn(input, 1);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("84,*") };
        grid.Children.Add(text);
        grid.Children.Add(input);
        return grid;
    }

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        FontSize = 11,
        Opacity = 0.62,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(84, -4, 0, 2),
    };

    private void HookTitleRefresh(TextBox nameBox)
    {
        nameBox.TextChanged += (_, _) =>
        {
            var name = (nameBox.Text ?? "").Trim();
            Title = "详细编辑 · " + (name.Length == 0 ? "新同学" : name);
        };
    }

    /// <summary>实时预览专属色：空 = 跟随星座；非法 = 红框提示；合法 = 显示色块并高亮对应色板。</summary>
    private void UpdateColorPreview()
    {
        var text = (_colorBox.Text ?? "").Trim();
        var normalized = BirthdayStudent.NormalizeHex(text);

        if (text.Length == 0)
        {
            _colorPreview.Background = new SolidColorBrush(Color.Parse("#00000000"));
            _colorPreview.BorderBrush = new SolidColorBrush(Color.Parse("#55808080"));
            _colorHint.Text = "未设置 · 跟随每日星座幸运色";
            _colorBox.ClearValue(TextBox.BorderBrushProperty);
        }
        else if (normalized.Length == 0)
        {
            _colorPreview.Background = new SolidColorBrush(Color.Parse("#22FF0000"));
            _colorPreview.BorderBrush = Brushes.IndianRed;
            _colorHint.Text = "格式不对，需要 #RRGGBB";
            _colorBox.BorderBrush = Brushes.IndianRed;
        }
        else if (ZodiacPalette.TryParseHex(normalized, out var color))
        {
            _colorPreview.Background = new SolidColorBrush(color);
            _colorPreview.BorderBrush = new SolidColorBrush(Color.Parse("#55808080"));
            _colorHint.Text = normalized + " · 全屏特效将使用这个颜色";
            _colorBox.ClearValue(TextBox.BorderBrushProperty);
        }

        // 色板高亮：选中的那个加白边。
        var picked = normalized.Length > 0 ? normalized : "";
        for (var i = 0; i < _swatches.Count && i < Palette.Length; i++)
        {
            var isPicked = string.Equals(Palette[i].Hex, picked, StringComparison.OrdinalIgnoreCase);
            _swatches[i].BorderBrush = isPicked ? Brushes.White : Brushes.Transparent;
        }
    }

    private void OnSaveClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            var name = (_nameBox.Text ?? "").Trim();
            if (name.Length == 0)
            {
                ShowError("姓名不能为空。");
                _nameBox.Focus();
                return;
            }

            if (!BirthdayRepository.TryParseBirthdayField(
                    _birthdayBox.Text, out var monthDay, out var birthDate, out var isLunar))
            {
                ShowError("生日格式应为 2008-12-08、12-08 或 农历 2008-12-08。");
                _birthdayBox.Focus();
                return;
            }

            var colorText = (_colorBox.Text ?? "").Trim();
            var normalizedColor = BirthdayStudent.NormalizeHex(colorText);
            if (colorText.Length > 0 && normalizedColor.Length == 0)
            {
                ShowError("专属色需要 #RRGGBB 格式，例如 #FF6B9D；留空表示跟随星座幸运色。");
                _colorBox.Focus();
                return;
            }

            _draft.Name = name;
            _draft.Birthday = monthDay;
            _draft.BirthDate = birthDate;
            _draft.IsLunar = isLunar;
            _draft.Tags = BirthdayRepository.SplitTags(_tagsBox.Text);
            _draft.Signature = _signatureBox.Text ?? "";
            _draft.Idol = _idolBox.Text ?? "";
            _draft.FutureMessage = _futureBox.Text ?? "";
            _draft.CustomColor = normalizedColor;

            _source.CopyProfileFrom(_draft);
            Saved = true;
            Close();
        }
        catch (Exception ex)
        {
            ShowError("保存失败：" + ex.Message);
            PluginLog.Warn("详细编辑弹窗保存失败（已拦截）：" + ex.GetType().Name);
        }
    }

    private void ShowError(string message)
    {
        _errorText.Text = message;
        _errorText.IsVisible = true;
    }

    private static string DisplayName(BirthdayStudent student)
        => string.IsNullOrWhiteSpace(student.Name) ? "新同学" : student.Name.Trim();
}
