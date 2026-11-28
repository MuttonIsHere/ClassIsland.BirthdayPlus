using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using BirthdayPlus.Models;
using BirthdayPlus.Services;

namespace BirthdayPlus.Settings;

/// <summary>
/// 首次使用的三步欢迎向导：导入名单 → 配置 AI → 设置时间。
/// 独立置顶窗口、纯 C# 控件树；任何一步出错都降级为状态文本，绝不炸宿主。
/// </summary>
public sealed class WelcomeWizardWindow : Window
{
    private const int StepCount = 3;

    private static bool _open;

    private readonly BirthdayPlusSettings _settings;
    private readonly BirthdayRepository _repository;
    private readonly AiBlessingService _ai;
    private readonly BirthdayState? _state;
    private readonly string _configFolder;

    private int _step;

    private readonly TextBlock[] _stepIndicators = new TextBlock[StepCount];
    private readonly TextBlock _title;
    private readonly TextBlock _subtitle;
    private readonly ContentControl _body;
    private readonly TextBlock _statusText;
    private readonly Button _backButton;
    private readonly Button _nextButton;
    private readonly Button _skipButton;

    // 步骤 1：名单
    private readonly List<BirthdayStudent> _roster = new();
    private TextBlock? _rosterSummary;

    // 步骤 2：AI
    private ComboBox? _presetCombo;
    private TextBox? _baseUrlBox;
    private TextBox? _modelBox;
    private TextBox? _apiKeyBox;
    private Button? _testButton;
    private bool _syncingPreset;

    // 步骤 3：时间
    private TimePicker? _timePicker;
    private TextBox? _timeFallbackBox;
    private CheckBox? _enabledCheck;
    private CheckBox? _catchUpCheck;
    private CheckBox? _rainCheck;

    private WelcomeWizardWindow(
        BirthdayPlusSettings settings,
        BirthdayRepository repository,
        AiBlessingService ai,
        BirthdayState? state,
        string configFolder)
    {
        _settings = settings;
        _repository = repository;
        _ai = ai;
        _state = state;
        _configFolder = configFolder;

        Title = "🎂 生日惊喜 · 欢迎向导";
        Width = 720;
        Height = 620;
        CanResize = false;
        Topmost = true;
        ShowInTaskbar = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _title = new TextBlock
        {
            FontSize = 22,
            FontWeight = FontWeight.Bold,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
        };
        _subtitle = new TextBlock
        {
            FontSize = 12,
            Foreground = Brushes.Gray,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
        };

        _body = new ContentControl { Margin = new Thickness(0, 6, 0, 6) };

        _statusText = new TextBlock
        {
            Text = "",
            FontSize = 12,
            Foreground = Brushes.Gray,
            TextWrapping = TextWrapping.Wrap,
        };

        _backButton = MakeButton("上一步");
        _backButton.Click += (_, _) => GoTo(_step - 1);

        _nextButton = MakeButton("下一步");
        _nextButton.Click += (_, _) => OnNext();

        _skipButton = MakeButton("跳过向导");
        _skipButton.Click += (_, _) => Finish(skip: true);

        Content = BuildLayout();
        RenderStep();
    }

    /// <summary>首次启动 / 设置页手动重开都用它；同一时间只保留一个向导窗口。</summary>
    public static void ShowOnce(
        BirthdayPlusSettings settings,
        BirthdayRepository repository,
        AiBlessingService ai,
        BirthdayState? state,
        string configFolder)
    {
        if (_open)
        {
            return;
        }

        _open = true;
        try
        {
            var window = new WelcomeWizardWindow(settings, repository, ai, state, configFolder);
            window.Closed += (_, _) => _open = false;
            window.Show();
            PluginLog.Info("欢迎向导已弹出");
        }
        catch (Exception ex)
        {
            _open = false;
            PluginLog.Error("打开欢迎向导失败（已忽略）", ex);
        }
    }

    private Control BuildLayout()
    {
        var indicatorBar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 18),
        };
        for (var i = 0; i < StepCount; i++)
        {
            var chip = new TextBlock
            {
                FontSize = 12,
                FontWeight = FontWeight.SemiBold,
                Padding = new Thickness(10, 4, 10, 4),
            };
            _stepIndicators[i] = chip;
            indicatorBar.Children.Add(new Border
            {
                Child = chip,
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.Parse("#22000000")),
            });
        }

        var header = new StackPanel
        {
            Spacing = 6,
            MaxWidth = 600,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        header.Children.Add(_title);
        header.Children.Add(_subtitle);

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0),
        };
        footer.Children.Add(_skipButton);
        footer.Children.Add(_backButton);
        footer.Children.Add(_nextButton);

        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto"),
            Margin = new Thickness(40, 30, 40, 24),
            MaxWidth = 660,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        Grid.SetRow(indicatorBar, 0);
        grid.Children.Add(indicatorBar);
        Grid.SetRow(header, 1);
        grid.Children.Add(header);

        var bodyBorder = new Border
        {
            Child = new ScrollViewer
            {
                Content = _body,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            },
            Margin = new Thickness(0, 14, 0, 14),
            MaxWidth = 600,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        Grid.SetRow(bodyBorder, 2);
        grid.Children.Add(bodyBorder);

        Grid.SetRow(_statusText, 3);
        grid.Children.Add(_statusText);
        Grid.SetRow(footer, 4);
        grid.Children.Add(footer);

        return grid;
    }

    // ── 步骤渲染 ────────────────────────────────────────────────────────────

    private void RenderStep()
    {
        var labels = new[] { "① 导入名单", "② 配置 AI", "③ 设置时间" };
        for (var i = 0; i < StepCount; i++)
        {
            _stepIndicators[i].Text = labels[i];
            var active = i == _step;
            _stepIndicators[i].Foreground = active
                ? new SolidColorBrush(Color.Parse("#FF6B9D"))
                : Brushes.Gray;
            _stepIndicators[i].FontWeight = active ? FontWeight.Bold : FontWeight.Normal;
        }

        _backButton.IsEnabled = _step > 0;
        _nextButton.Content = _step == StepCount - 1 ? "完成 🎉" : "下一步";

        _body.Content = _step switch
        {
            0 => BuildRosterStep(),
            1 => BuildAiStep(),
            _ => BuildTimeStep(),
        };
    }

    private void GoTo(int step)
    {
        if (step < 0 || step >= StepCount)
        {
            return;
        }

        // 离开 AI 步骤时把当前输入同步进 settings，避免用户填了却丢失。
        if (_step == 1)
        {
            ReadAiControls();
        }

        _step = step;
        RenderStep();
    }

    private void OnNext()
    {
        if (_step == 1)
        {
            ReadAiControls();
        }

        if (_step >= StepCount - 1)
        {
            Finish(skip: false);
            return;
        }

        _step++;
        RenderStep();
    }

    // ── 步骤 1：导入名单 ────────────────────────────────────────────────────

    private Control BuildRosterStep()
    {
        _title.Text = "第一步 · 导入生日名单";
        _subtitle.Text = "把你班的同学名单导进来：支持 TXT / CSV / 剪贴板，也可以先用示例名单试试效果。";

        var panel = new StackPanel { Spacing = 8 };

        panel.Children.Add(Hint(
            "每行格式：姓名 生日 标签1 标签2。生日支持 11-27、11月27日、1999-11-27；" +
            "分隔符可用逗号、空格、制表符、分号。格式不对的行会提示「第 X 行格式错误」并自动跳过。"));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var fileButton = MakeButton("从 TXT / CSV 导入");
        fileButton.Click += OnWizardImportFile;
        var clipButton = MakeButton("从剪贴板导入");
        clipButton.Click += OnWizardImportClipboard;
        var sampleButton = MakeButton("添加示例同学");
        sampleButton.Click += (_, _) => AddSampleStudents();
        buttons.Children.Add(fileButton);
        buttons.Children.Add(clipButton);
        buttons.Children.Add(sampleButton);
        panel.Children.Add(buttons);

        _rosterSummary = new TextBlock { FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(_rosterSummary);

        panel.Children.Add(Hint("也可以先跳过：导入名单随时都能在设置页完成。"));
        UpdateRosterSummary();
        return panel;
    }

    private void UpdateRosterSummary()
    {
        if (_rosterSummary is null)
        {
            return;
        }

        var valid = _roster.Count(s =>
            !string.IsNullOrWhiteSpace(s.Name) && BirthdayRepository.TryNormalizeBirthday(s.Birthday, out _));

        _rosterSummary.Text = valid > 0
            ? $"当前名单：{valid} 人（完成向导时会自动保存）"
            : "名单还是空的。可以导入，或先用示例同学看效果。";
        _rosterSummary.Foreground = valid > 0 ? Brushes.SeaGreen : Brushes.Gray;
    }

    private void AddSampleStudents()
    {
        var today = DateTime.Today.ToString("MM-dd");
        _roster.Add(new BirthdayStudent { Name = "示例同学", Birthday = today, Tags = new[] { "喜欢打篮球", "数学课代表" } });
        _roster.Add(new BirthdayStudent { Name = "林小满", Birthday = "03-15", Tags = new[] { "画画很厉害", "经常迟到" } });
        UpdateRosterSummary();
        SetStatus("已添加 2 位示例同学，完成向导后会保存。", true);
    }

    private async void OnWizardImportFile(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            if (StorageProvider is null)
            {
                SetStatus("当前环境不支持文件选择。", false);
                return;
            }

            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择生日名单（TXT / CSV）",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("生日名单") { Patterns = new[] { "*.txt", "*.csv", "*.tsv" } },
                },
            });

            if (files.Count == 0)
            {
                return;
            }

            var result = new RosterParseResult();
            var lineNumber = 0;
            using (var stream = await files[0].OpenReadAsync())
            using (var reader = new StreamReader(stream, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
            {
                while (await reader.ReadLineAsync() is { } line)
                {
                    lineNumber++;
                    RosterTextParser.ParseLineInto(result, line, lineNumber);
                }
            }
            RosterTextParser.Finish(result);

            ApplyWizardRoster(result, files[0].Name);
        }
        catch (Exception ex)
        {
            SetStatus("文件导入失败：" + ex.Message, false);
        }
    }

    private async void OnWizardImportClipboard(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            var clipboard = Clipboard;
            if (clipboard is null)
            {
                SetStatus("当前环境不支持剪贴板。", false);
                return;
            }

            var text = await clipboard.TryGetTextAsync();
            if (string.IsNullOrWhiteSpace(text))
            {
                SetStatus("剪贴板没有可导入的文本。", false);
                return;
            }

            if (text.Length > 2_000_000)
            {
                SetStatus("剪贴板文本超过 2 MB，请改用文件导入。", false);
                return;
            }

            var result = RosterTextParser.ParseText(text);
            ApplyWizardRoster(result, "剪贴板");
        }
        catch (Exception ex)
        {
            SetStatus("剪贴板导入失败：" + ex.Message, false);
        }
    }

    private void ApplyWizardRoster(RosterParseResult result, string sourceName)
    {
        if (result.Students.Count == 0)
        {
            SetStatus("没有解析到有效同学。" + FormatErrors(result), false);
            return;
        }

        _roster.Clear();
        _roster.AddRange(result.Students);
        UpdateRosterSummary();
        SetStatus(
            $"已从「{sourceName}」导入 {result.Students.Count} 人" +
            (result.Errors.Count > 0 ? $"，跳过 {result.Errors.Count} 行" : "") + "。" + FormatErrors(result),
            result.Errors.Count == 0);
    }

    private static string FormatErrors(RosterParseResult result)
    {
        if (result.Errors.Count == 0)
        {
            return "";
        }

        var lines = result.Errors.Take(4).Select(x => $"第 {x.LineNumber} 行格式错误：{x.Reason}");
        return "（" + string.Join("；", lines) + (result.Errors.Count > 4 ? $" 等 {result.Errors.Count} 处" : "") + "）";
    }

    // ── 步骤 2：配置 AI ────────────────────────────────────────────────────

    private Control BuildAiStep()
    {
        _title.Text = "第二步 · 配置 AI 赛博签文";
        _subtitle.Text = "接入任意 OpenAI 兼容接口；失败自动回退本地文案，不弹错、不卡顿。可以一键复用已装插件的配置。";

        var panel = new StackPanel { Spacing = 6 };

        var importRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 4) };
        var qqButton = MakeButton("从 QQ 调课插件导入");
        qqButton.Click += (_, _) => ImportAi(fromAiIsland: false);
        var aiIslandButton = MakeButton("从 AIIsland 导入");
        aiIslandButton.Click += (_, _) => ImportAi(fromAiIsland: true);
        _testButton = MakeButton("测试 AI 祝福");
        _testButton.Click += OnWizardTestAi;
        importRow.Children.Add(qqButton);
        importRow.Children.Add(aiIslandButton);
        importRow.Children.Add(_testButton);
        panel.Children.Add(importRow);

        panel.Children.Add(FieldLabel("服务商预设"));
        _presetCombo = new ComboBox
        {
            ItemsSource = AiProviderPresets.All,
            MinWidth = 280,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        _presetCombo.SelectedItem = AiProviderPresets.Match(_settings.AiBaseUrl) ?? AiProviderPresets.Custom;
        _presetCombo.SelectionChanged += (_, _) => OnWizardPresetChanged();
        panel.Children.Add(_presetCombo);

        panel.Children.Add(FieldLabel("Base URL（可直接填完整的 .../chat/completions）"));
        _baseUrlBox = new TextBox
        {
            Text = _settings.AiBaseUrl,
            Width = 460,
            HorizontalAlignment = HorizontalAlignment.Left,
            Watermark = "https://api.deepseek.com/v1",
        };
        panel.Children.Add(_baseUrlBox);

        panel.Children.Add(FieldLabel("模型名称"));
        _modelBox = new TextBox
        {
            Text = _settings.AiModel,
            Width = 300,
            HorizontalAlignment = HorizontalAlignment.Left,
            Watermark = "deepseek-chat / glm-4-flash",
        };
        panel.Children.Add(_modelBox);

        panel.Children.Add(FieldLabel("API Key（只存本机，不写日志）"));
        _apiKeyBox = new TextBox
        {
            Text = _settings.AiApiKey,
            Width = 460,
            HorizontalAlignment = HorizontalAlignment.Left,
            PasswordChar = '●',
            Watermark = "sk-...",
        };
        panel.Children.Add(_apiKeyBox);

        panel.Children.Add(Hint("跳过这一步也可以：插件会用本地兜底祝福。之后随时能在设置页补配。"));
        return panel;
    }

    private void OnWizardPresetChanged()
    {
        if (_syncingPreset)
        {
            return;
        }

        if (_presetCombo?.SelectedItem is not AiProviderPreset preset || preset.IsCustom)
        {
            return;
        }

        if (_baseUrlBox is not null)
        {
            _baseUrlBox.Text = preset.BaseUrl;
        }

        if (_modelBox is not null && !string.IsNullOrWhiteSpace(preset.Model))
        {
            _modelBox.Text = preset.Model;
        }
    }

    private void ReadAiControls()
    {
        if (_baseUrlBox is not null)
        {
            _settings.AiBaseUrl = _baseUrlBox.Text ?? _settings.AiBaseUrl;
        }

        if (_modelBox is not null)
        {
            _settings.AiModel = _modelBox.Text ?? _settings.AiModel;
        }

        if (_apiKeyBox is not null)
        {
            _settings.AiApiKey = _apiKeyBox.Text ?? _settings.AiApiKey;
        }
    }

    private void ImportAi(bool fromAiIsland)
    {
        try
        {
            var imported = fromAiIsland
                ? _settings.TryImportFromAiIsland(_configFolder)
                : _settings.TryImportFromQqPlugin(_configFolder);

            if (!imported)
            {
                SetStatus(
                    fromAiIsland ? "没找到 AIIsland 的配置（或 Key 为空）。" : "没找到 QQ 调课插件的配置（或 Key 为空）。",
                    false);
                return;
            }

            _settings.Normalize();
            _syncingPreset = true;
            try
            {
                if (_baseUrlBox is not null) _baseUrlBox.Text = _settings.AiBaseUrl;
                if (_modelBox is not null) _modelBox.Text = _settings.AiModel;
                if (_apiKeyBox is not null) _apiKeyBox.Text = _settings.AiApiKey;
                if (_presetCombo is not null)
                {
                    _presetCombo.SelectedItem = AiProviderPresets.Match(_settings.AiBaseUrl) ?? AiProviderPresets.Custom;
                }
            }
            finally
            {
                _syncingPreset = false;
            }

            SetStatus((fromAiIsland ? "已从 AIIsland" : "已从 QQ 调课插件") + "导入接口 / 模型 / Key。", true);
        }
        catch (Exception ex)
        {
            SetStatus("导入失败：" + ex.Message, false);
        }
    }

    private async void OnWizardTestAi(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            if (_testButton is not null)
            {
                _testButton.IsEnabled = false;
            }

            ReadAiControls();
            _settings.Normalize();
            SetStatus("正在测试 AI……", true);

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(_settings.AiTimeoutSeconds + 5));
            var result = await _ai.TestAsync(cts.Token);

            SetStatus(
                result.UsedAi
                    ? "AI 返回：" + result.Wish.Text
                    : "已回退本地文案：" + result.Wish.Text + (result.Error is null ? "" : $"（{result.Error}）"),
                result.UsedAi);
        }
        catch (Exception ex)
        {
            SetStatus("测试失败（已忽略）：" + ex.Message, false);
        }
        finally
        {
            if (_testButton is not null)
            {
                _testButton.IsEnabled = true;
            }
        }
    }

    // ── 步骤 3：设置时间 ────────────────────────────────────────────────────

    private Control BuildTimeStep()
    {
        _title.Text = "第三步 · 设置触发时间";
        _subtitle.Text = "每天到这个时间才读取名单并调用 AI；平时安静待机，不耗资源。";

        var panel = new StackPanel { Spacing = 10 };

        _enabledCheck = new CheckBox
        {
            Content = "启用生日惊喜（关闭后不检查、不显示）",
            IsChecked = _settings.Enabled,
        };
        panel.Children.Add(_enabledCheck);

        panel.Children.Add(FieldLabel("每天触发时间"));
        panel.Children.Add(BuildTimeControl());
        panel.Children.Add(Hint("默认 08:00。如果那个时间没开机，勾选下面的「启动补查」会补一次。"));

        _catchUpCheck = new CheckBox
        {
            Content = "宿主启动时如果已过触发时间，补查一次（只补一次）",
            IsChecked = _settings.CatchUpOnStartup,
        };
        panel.Children.Add(_catchUpCheck);

        _rainCheck = new CheckBox
        {
            Content = "有寿星时播放生日特效（默认全屏炸屏，可在设置页切换为蛋糕雨或一键静音）",
            IsChecked = _settings.EffectsEnabled,
        };
        panel.Children.Add(_rainCheck);

        panel.Children.Add(Hint("点「完成」就全部搞定！之后这些选项都能在「设置 → 插件 → 生日惊喜」里随时改。"));
        return panel;
    }

    private Control BuildTimeControl()
    {
        try
        {
            var picker = new TimePicker
            {
                ClockIdentifier = "24HourClock",
                SelectedTime = _settings.GetTriggerTime(),
                MinWidth = 150,
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            _timePicker = picker;
            return picker;
        }
        catch (Exception ex)
        {
            PluginLog.Warn("TimePicker 创建失败，退回文本框：" + ex.GetType().Name);
            var box = new TextBox
            {
                Text = _settings.TriggerTime,
                Watermark = "08:00",
                Width = 120,
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            _timeFallbackBox = box;
            return box;
        }
    }

    // ── 完成 / 跳过 ─────────────────────────────────────────────────────────

    private void Finish(bool skip)
    {
        try
        {
            if (!skip)
            {
                // 时间步骤控件可能还没创建（直接跳过），先读取存在的控件。
                ReadAiControls();

                if (_enabledCheck is not null) _settings.Enabled = _enabledCheck.IsChecked ?? _settings.Enabled;
                if (_catchUpCheck is not null) _settings.CatchUpOnStartup = _catchUpCheck.IsChecked ?? _settings.CatchUpOnStartup;
                if (_rainCheck is not null) _settings.EffectsEnabled = _rainCheck.IsChecked ?? _settings.EffectsEnabled;

                if (_timePicker?.SelectedTime is TimeSpan selected)
                {
                    _settings.TriggerTime = TimeUtil.Format(selected);
                }
                else if (!string.IsNullOrWhiteSpace(_timeFallbackBox?.Text))
                {
                    _settings.TriggerTime = _timeFallbackBox.Text.Trim();
                }
            }

            // 名单不丢：只要在向导里导入/添加过，就保存一次。
            var valid = _roster
                .Where(s => !string.IsNullOrWhiteSpace(s.Name) && BirthdayRepository.TryNormalizeBirthday(s.Birthday, out _))
                .ToList();
            var rosterNote = "";
            if (valid.Count > 0)
            {
                var saved = _repository.Save(valid, out var error);
                rosterNote = saved ? $"名单已保存 {valid.Count} 人。" : ("名单保存失败：" + error);
            }

            _settings.WizardCompleted = true;
            _settings.Normalize();
            var ok = _settings.TrySave(_configFolder);
            _state?.NotifyChanged();

            PluginLog.Info($"欢迎向导完成（skip={skip}）：{rosterNote} 设置保存={(ok ? "成功" : "失败")}");
        }
        catch (Exception ex)
        {
            PluginLog.Error("欢迎向导收尾失败（已忽略）", ex);
        }
        finally
        {
            Close();
        }
    }

    // ── 小部件 ──────────────────────────────────────────────────────────────

    private void SetStatus(string message, bool success)
    {
        _statusText.Text = message;
        _statusText.Foreground = success ? Brushes.SeaGreen : Brushes.IndianRed;
    }

    private static Button MakeButton(string text) => new()
    {
        Content = text,
        Padding = new Thickness(14, 6, 14, 6),
        HorizontalAlignment = HorizontalAlignment.Left,
    };

    private static TextBlock FieldLabel(string text) => new()
    {
        Text = text,
        FontWeight = FontWeight.SemiBold,
        Margin = new Thickness(0, 6, 0, 2),
    };

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        FontSize = 12,
        Foreground = Brushes.Gray,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 2, 0, 4),
    };
}
