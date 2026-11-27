using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using BirthdayPlus.Services;
using BirthdayPlus.Settings;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Enums.SettingsWindow;
using ClassIsland.Shared;

namespace BirthdayPlus.Settings;

/// <summary>
/// 生日惊喜设置页。纯 C# 构建控件树（不依赖 XAML 编译），任何异常都降级为提示文本，绝不炸宿主设置窗口。
/// </summary>
[SettingsPageInfo("mutton.birthdayplus.settings", "生日惊喜", SettingsPageCategory.External)]
public sealed class BirthdayPlusSettingsPage : SettingsPageBase
{
    private readonly BirthdayPlusSettings _settings;
    private readonly BirthdayState? _state;
    private readonly BirthdayScheduler? _scheduler;
    private readonly AiBlessingService _ai;
    private readonly BirthdayRepository _repository;
    private readonly string _configFolder;

    private CheckBox? _enabledCheck;
    private TimePicker? _timePicker;
    private TextBox? _timeFallbackBox;
    private CheckBox? _catchUpCheck;
    private CheckBox? _hideEmptyCheck;
    private TextBox? _dataFileBox;
    private TextBlock? _dataStatusText;
    private CheckBox? _aiEnabledCheck;
    private ComboBox? _aiPresetCombo;
    private TextBox? _baseUrlBox;
    private TextBox? _modelBox;
    private TextBox? _apiKeyBox;
    private NumericUpDown? _aiTimeoutBox;
    private TextBox? _defaultBlessingBox;
    private CheckBox? _rainEnabledCheck;
    private Slider? _rainDurationSlider;
    private TextBlock? _durationLabel;
    private Button? _testButton;
    private TextBlock? _statusText;
    private bool _syncing;

    public BirthdayPlusSettingsPage(
        BirthdayPlusSettings settings,
        BirthdayState state,
        BirthdayScheduler scheduler,
        AiBlessingService ai,
        BirthdayRepository repository)
    {
        _settings = settings ?? BirthdayPlusSettings.Load(PluginPaths.ConfigFolder);
        _state = state;
        _scheduler = scheduler;
        _ai = ai ?? new AiBlessingService(_settings);
        _repository = repository ?? new BirthdayRepository(_settings);
        _configFolder = PluginPaths.ConfigFolder;

        BuildPageSafely();
    }

    /// <summary>兜底构造：宿主若用非 DI 方式实例化页面，就走服务定位器。</summary>
    public BirthdayPlusSettingsPage()
    {
        _settings = Resolve<BirthdayPlusSettings>() ?? BirthdayPlusSettings.Load(PluginPaths.ConfigFolder);
        _state = Resolve<BirthdayState>();
        _scheduler = Resolve<BirthdayScheduler>();
        _ai = Resolve<AiBlessingService>() ?? new AiBlessingService(_settings);
        _repository = Resolve<BirthdayRepository>() ?? new BirthdayRepository(_settings);
        _configFolder = PluginPaths.ConfigFolder;

        BuildPageSafely();
    }

    private static T? Resolve<T>()
        where T : class
    {
        try
        {
            return IAppHost.TryGetService<T>();
        }
        catch
        {
            return null;
        }
    }

    private void BuildPageSafely()
    {
        try
        {
            Content = BuildPage();
            SyncControls();

            AttachedToVisualTree += (_, _) =>
            {
                try
                {
                    SyncControls();
                }
                catch
                {
                    // ignored
                }
            };
        }
        catch (Exception ex)
        {
            PluginLog.Error("构建设置页失败（已降级）", ex);
            try
            {
                Content = new TextBlock
                {
                    Text = "「生日惊喜」设置页初始化失败：" + ex.Message +
                           "\n可以直接编辑插件配置目录下的 settings.json，或查看 logs 下的日志。",
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(24),
                };
            }
            catch
            {
                // ignored
            }
        }
    }

    // ── UI ──────────────────────────────────────────────────────────────────

    private Control BuildPage()
    {
        var root = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = 4,
            Margin = new Thickness(24, 16, 24, 24),
            MaxWidth = 800,
            HorizontalAlignment = HorizontalAlignment.Left,
        };

        root.Children.Add(new TextBlock
        {
            Text = "生日惊喜 BirthdayPlus",
            FontSize = 22,
            FontWeight = FontWeight.Bold,
        });

        root.Children.Add(new TextBlock
        {
            Text = "每天只在设定时间检查一次名单；有寿星才调用 AI 并飘蛋糕雨，其余时间安静待机。" +
                   "点击主界面上的生日卡片也可以手动预览。",
            FontSize = 12,
            Foreground = Brushes.Gray,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6),
        });

        // 1 · 触发与显示
        root.Children.Add(SectionTitle("1 · 触发与显示"));

        _enabledCheck = new CheckBox
        {
            Content = "启用生日惊喜（关闭后不检查名单、不显示组件内容）",
            IsChecked = _settings.Enabled,
            Margin = new Thickness(0, 2, 0, 6),
        };
        root.Children.Add(_enabledCheck);

        root.Children.Add(FieldLabel("每天触发时间"));
        var timeRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            Margin = new Thickness(0, 0, 0, 4),
        };
        timeRow.Children.Add(BuildTriggerTimeControl());
        timeRow.Children.Add(new TextBlock
        {
            Text = "到点才读取名单并调用 AI；平时不刷新",
            FontSize = 12,
            Foreground = Brushes.Gray,
            VerticalAlignment = VerticalAlignment.Center,
        });
        root.Children.Add(timeRow);

        root.Children.Add(Hint("默认 08:00。宿主需要保持运行；如果 08:00 时没开机，可在下面的「启动补查」里补一次。"));

        _catchUpCheck = new CheckBox
        {
            Content = "宿主启动时如果已过触发时间，补查一次（只补一次）",
            IsChecked = _settings.CatchUpOnStartup,
            Margin = new Thickness(0, 2, 0, 4),
        };
        root.Children.Add(_catchUpCheck);

        _hideEmptyCheck = new CheckBox
        {
            Content = "今日无寿星时隐藏组件（默认显示极简的「今日无生日」，方便点击预览）",
            IsChecked = _settings.HideWhenNoBirthday,
            Margin = new Thickness(0, 0, 0, 6),
        };
        root.Children.Add(_hideEmptyCheck);

        root.Children.Add(Divider());

        // 2 · 名单
        root.Children.Add(SectionTitle("2 · 生日名单"));

        root.Children.Add(FieldLabel("名单文件名（相对插件配置目录）"));
        _dataFileBox = new TextBox
        {
            Text = _settings.DataFileName,
            Width = 300,
            HorizontalAlignment = HorizontalAlignment.Left,
            Watermark = "birthday.json",
            Margin = new Thickness(0, 0, 0, 4),
        };
        root.Children.Add(_dataFileBox);
        root.Children.Add(Hint(
            "支持 .json 和 .csv。JSON 可以是数组或 {\"students\":[...]}；字段：name / birthday / tags。" +
            "CSV 表头：姓名,生日,性格标签。生日支持 11-27、11月27日、1999-11-27、1127。"));

        var dataButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 2, 0, 4),
        };
        var reloadButton = MakeButton("重新读取名单");
        reloadButton.Click += OnReloadClick;
        var openButton = MakeButton("打开名单文件");
        openButton.Click += OnOpenDataClick;
        dataButtons.Children.Add(reloadButton);
        dataButtons.Children.Add(openButton);
        root.Children.Add(dataButtons);

        _dataStatusText = new TextBlock
        {
            Text = "名单路径：" + _repository.DataPath,
            FontSize = 12,
            Foreground = Brushes.Gray,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6),
        };
        root.Children.Add(_dataStatusText);

        root.Children.Add(Divider());

        // 3 · AI
        root.Children.Add(SectionTitle("3 · AI 赛博签文"));

        _aiEnabledCheck = new CheckBox
        {
            Content = "启用云端 AI 生成祝福（失败自动回退本地文案，不弹错、不卡顿）",
            IsChecked = _settings.AiEnabled,
            Margin = new Thickness(0, 2, 0, 6),
        };
        root.Children.Add(_aiEnabledCheck);

        root.Children.Add(FieldLabel("服务商预设（复用 QQ 调课同步插件的内置通讯录）"));
        _aiPresetCombo = new ComboBox
        {
            ItemsSource = AiProviderPresets.All,
            MinWidth = 260,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 4),
        };
        _aiPresetCombo.SelectionChanged += (_, _) => OnPresetChanged();
        root.Children.Add(_aiPresetCombo);
        root.Children.Add(Hint("选预设只会填充 Base URL / 模型；Key 必须自己填，或点下面的「从 QQ 调课插件导入」。"));

        root.Children.Add(FieldLabel("Base URL"));
        _baseUrlBox = new TextBox
        {
            Width = 480,
            HorizontalAlignment = HorizontalAlignment.Left,
            Watermark = "https://api.deepseek.com/v1",
            Margin = new Thickness(0, 0, 0, 4),
        };
        root.Children.Add(_baseUrlBox);

        root.Children.Add(FieldLabel("模型名称"));
        _modelBox = new TextBox
        {
            Width = 300,
            HorizontalAlignment = HorizontalAlignment.Left,
            Watermark = "deepseek-chat",
            Margin = new Thickness(0, 0, 0, 4),
        };
        root.Children.Add(_modelBox);

        root.Children.Add(FieldLabel("API Key（只存本机 settings.json，不写日志）"));
        _apiKeyBox = new TextBox
        {
            Width = 480,
            HorizontalAlignment = HorizontalAlignment.Left,
            PasswordChar = '●',
            Watermark = "sk-...",
            Margin = new Thickness(0, 0, 0, 4),
        };
        root.Children.Add(_apiKeyBox);

        root.Children.Add(FieldLabel("AI 超时（秒）"));
        _aiTimeoutBox = new NumericUpDown
        {
            Minimum = 3,
            Maximum = 20,
            Increment = 1,
            Value = _settings.AiTimeoutSeconds,
            FormatString = "0",
            Width = 140,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 4),
        };
        root.Children.Add(_aiTimeoutBox);
        root.Children.Add(Hint("默认 8 秒。超时、断网、Key 错误都会静默回退本地文案，不会弹红错。"));

        root.Children.Add(FieldLabel("本地兜底祝福（{name} 会替换成学生姓名）"));
        _defaultBlessingBox = new TextBox
        {
            Text = _settings.DefaultBlessing,
            Width = 520,
            HorizontalAlignment = HorizontalAlignment.Left,
            Watermark = "祝{name}同学生日快乐，今日运势大吉！",
            Margin = new Thickness(0, 0, 0, 4),
        };
        root.Children.Add(_defaultBlessingBox);

        var aiButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 2, 0, 4),
        };
        var importButton = MakeButton("从 QQ 调课插件导入");
        importButton.Click += OnImportClick;
        _testButton = MakeButton("测试 AI 祝福");
        _testButton.Click += OnTestAiClick;
        aiButtons.Children.Add(importButton);
        aiButtons.Children.Add(_testButton);
        root.Children.Add(aiButtons);

        root.Children.Add(Divider());

        // 4 · 特效
        root.Children.Add(SectionTitle("4 · 蛋糕雨特效"));

        _rainEnabledCheck = new CheckBox
        {
            Content = "启用蛋糕雨（透明置顶 Canvas，24 个 Emoji，30fps）",
            IsChecked = _settings.CakeRainEnabled,
            Margin = new Thickness(0, 2, 0, 6),
        };
        root.Children.Add(_rainEnabledCheck);

        root.Children.Add(FieldLabel("特效持续时间"));
        var durationRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Margin = new Thickness(0, 0, 0, 4),
        };
        _rainDurationSlider = new Slider
        {
            Minimum = 3,
            Maximum = 10,
            Value = _settings.CakeRainDurationSeconds,
            TickFrequency = 1,
            IsSnapToTickEnabled = true,
            Width = 320,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _rainDurationSlider.ValueChanged += (_, e) =>
        {
            if (_durationLabel is not null)
            {
                _durationLabel.Text = $"{(int)e.NewValue} 秒";
            }
        };
        _durationLabel = new TextBlock
        {
            Text = $"{_settings.CakeRainDurationSeconds} 秒",
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 44,
        };
        durationRow.Children.Add(_rainDurationSlider);
        durationRow.Children.Add(_durationLabel);
        root.Children.Add(durationRow);
        root.Children.Add(Hint("3–10 秒。结束后立即停止计时器、清空 Canvas、关闭透明窗口并释放引用，绝不留驻内存。"));

        var previewButton = MakeButton("立即预览（AI + 蛋糕雨）");
        previewButton.Click += OnPreviewClick;
        previewButton.Margin = new Thickness(0, 4, 0, 6);
        root.Children.Add(previewButton);

        root.Children.Add(Divider());

        // 5 · 保存
        var saveButton = MakeButton("保存并应用");
        saveButton.Click += OnSaveClick;
        saveButton.Margin = new Thickness(0, 4, 0, 6);
        root.Children.Add(saveButton);

        _statusText = new TextBlock
        {
            Text = "",
            FontSize = 12,
            Foreground = Brushes.Gray,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 4),
        };
        root.Children.Add(_statusText);

        root.Children.Add(Hint(
            "配置文件：" + Path.Combine(_configFolder, BirthdayPlusSettings.FileName) +
            "\n日志目录：" + Path.Combine(_configFolder, "logs")));

        return new ScrollViewer
        {
            Content = root,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
    }

    private Control BuildTriggerTimeControl()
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

    private static TextBlock SectionTitle(string text) => new()
    {
        Text = text,
        FontSize = 16,
        FontWeight = FontWeight.Bold,
        Margin = new Thickness(0, 14, 0, 4),
    };

    private static TextBlock FieldLabel(string text) => new()
    {
        Text = text,
        FontWeight = FontWeight.SemiBold,
        Margin = new Thickness(0, 4, 0, 3),
    };

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        FontSize = 12,
        Foreground = Brushes.Gray,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, 6),
    };

    private static Border Divider() => new()
    {
        Height = 1,
        Background = new SolidColorBrush(Color.Parse("#22808080")),
        Margin = new Thickness(0, 8, 0, 2),
    };

    private static Button MakeButton(string text) => new()
    {
        Content = text,
        Padding = new Thickness(14, 6, 14, 6),
        HorizontalAlignment = HorizontalAlignment.Left,
    };

    // ── 控件同步 ────────────────────────────────────────────────────────────

    private void SyncControls()
    {
        _syncing = true;
        try
        {
            if (_enabledCheck is not null) _enabledCheck.IsChecked = _settings.Enabled;
            if (_catchUpCheck is not null) _catchUpCheck.IsChecked = _settings.CatchUpOnStartup;
            if (_hideEmptyCheck is not null) _hideEmptyCheck.IsChecked = _settings.HideWhenNoBirthday;
            if (_dataFileBox is not null) _dataFileBox.Text = _settings.DataFileName;

            if (_timePicker is not null)
            {
                _timePicker.SelectedTime = _settings.GetTriggerTime();
            }

            if (_timeFallbackBox is not null)
            {
                _timeFallbackBox.Text = _settings.TriggerTime;
            }

            if (_aiEnabledCheck is not null) _aiEnabledCheck.IsChecked = _settings.AiEnabled;
            if (_baseUrlBox is not null) _baseUrlBox.Text = _settings.AiBaseUrl;
            if (_modelBox is not null) _modelBox.Text = _settings.AiModel;
            if (_apiKeyBox is not null) _apiKeyBox.Text = _settings.AiApiKey;
            if (_aiTimeoutBox is not null) _aiTimeoutBox.Value = _settings.AiTimeoutSeconds;
            if (_defaultBlessingBox is not null) _defaultBlessingBox.Text = _settings.DefaultBlessing;

            if (_aiPresetCombo is not null)
            {
                _aiPresetCombo.SelectedItem =
                    AiProviderPresets.Match(_settings.AiBaseUrl)
                    ?? (string.IsNullOrWhiteSpace(_settings.AiBaseUrl) ? AiProviderPresets.Custom : null);
            }

            if (_rainEnabledCheck is not null) _rainEnabledCheck.IsChecked = _settings.CakeRainEnabled;
            if (_rainDurationSlider is not null) _rainDurationSlider.Value = _settings.CakeRainDurationSeconds;
            if (_durationLabel is not null) _durationLabel.Text = $"{_settings.CakeRainDurationSeconds} 秒";

            if (_dataStatusText is not null)
            {
                _dataStatusText.Text = "名单路径：" + _repository.DataPath +
                                       (File.Exists(_repository.DataPath) ? "（文件存在）" : "（文件不存在，保存后会自动生成示例）");
            }

            if (_statusText is not null)
            {
                _statusText.Text = BuildStatusText();
                _statusText.Foreground = Brushes.Gray;
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    private string BuildStatusText()
    {
        try
        {
            var snapshot = _state?.Snapshot();
            var names = snapshot is null ? "—" : (snapshot.HasBirthday ? snapshot.Names : "无");
            var updated = snapshot is null || snapshot.UpdatedAt == default
                ? "—"
                : snapshot.UpdatedAt.ToString("HH:mm:ss");
            var ai = _settings.IsAiConfigured ? "已配置" : "未配置（回退本地文案）";
            return $"今日寿星：{names}｜上次更新：{updated}｜AI：{ai}";
        }
        catch
        {
            return "状态读取失败";
        }
    }

    private void ReadControls()
    {
        if (_enabledCheck is not null) _settings.Enabled = _enabledCheck.IsChecked ?? _settings.Enabled;
        if (_catchUpCheck is not null) _settings.CatchUpOnStartup = _catchUpCheck.IsChecked ?? _settings.CatchUpOnStartup;
        if (_hideEmptyCheck is not null) _settings.HideWhenNoBirthday = _hideEmptyCheck.IsChecked ?? _settings.HideWhenNoBirthday;

        if (_timePicker?.SelectedTime is TimeSpan selected)
        {
            _settings.TriggerTime = TimeUtil.Format(selected);
        }
        else if (!string.IsNullOrWhiteSpace(_timeFallbackBox?.Text))
        {
            _settings.TriggerTime = _timeFallbackBox.Text.Trim();
        }

        if (_dataFileBox is not null) _settings.DataFileName = _dataFileBox.Text ?? _settings.DataFileName;
        if (_aiEnabledCheck is not null) _settings.AiEnabled = _aiEnabledCheck.IsChecked ?? _settings.AiEnabled;
        if (_baseUrlBox is not null) _settings.AiBaseUrl = _baseUrlBox.Text ?? _settings.AiBaseUrl;
        if (_modelBox is not null) _settings.AiModel = _modelBox.Text ?? _settings.AiModel;
        if (_apiKeyBox is not null) _settings.AiApiKey = _apiKeyBox.Text ?? _settings.AiApiKey;
        if (_aiTimeoutBox?.Value is decimal timeout) _settings.AiTimeoutSeconds = (int)timeout;
        if (_defaultBlessingBox is not null) _settings.DefaultBlessing = _defaultBlessingBox.Text ?? _settings.DefaultBlessing;

        if (_rainEnabledCheck is not null) _settings.CakeRainEnabled = _rainEnabledCheck.IsChecked ?? _settings.CakeRainEnabled;
        if (_rainDurationSlider is not null) _settings.CakeRainDurationSeconds = (int)Math.Round(_rainDurationSlider.Value);
    }

    private void SetStatus(string message, bool success)
    {
        try
        {
            if (_statusText is null)
            {
                return;
            }

            _statusText.Text = message;
            _statusText.Foreground = success ? Brushes.SeaGreen : Brushes.IndianRed;
        }
        catch
        {
            // ignored
        }
    }

    // ── 事件 ────────────────────────────────────────────────────────────────

    private void OnPresetChanged()
    {
        if (_syncing)
        {
            return;
        }

        if (_aiPresetCombo?.SelectedItem is not AiProviderPreset preset || preset.IsCustom)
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

        SetStatus($"已套用 {preset.Name}：{preset.Note}（记得保存）", true);
    }

    private void OnSaveClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            ReadControls();
            _settings.Normalize();
            SyncControls();

            var saved = _settings.TrySave(_configFolder);
            _state?.NotifyChanged();

            SetStatus(
                saved
                    ? "已保存。触发时间从下一次检查起生效；组件会立即刷新显示。"
                    : "已应用到内存，但写入 settings.json 失败（详见日志）；重启宿主后修改会丢失。",
                saved);
        }
        catch (Exception ex)
        {
            PluginLog.Error("设置页保存失败（已捕获）", ex);
            SetStatus("保存失败：" + ex.Message, false);
        }
    }

    private void OnReloadClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            var result = _repository.Load();
            if (_dataStatusText is not null)
            {
                _dataStatusText.Text = result.Error is null
                    ? $"名单读取成功：{result.Students.Count} 人｜{result.Path}"
                    : $"名单读取失败：{result.Error}｜{result.Path}";
            }

            SetStatus(result.Error is null ? "名单已重新读取（不会触发 AI / 特效）。" : "名单有问题：" + result.Error, result.Error is null);
        }
        catch (Exception ex)
        {
            SetStatus("读取名单失败：" + ex.Message, false);
        }
    }

    private void OnOpenDataClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            var path = _repository.EnsureDataFileExists();
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            SetStatus("已打开名单文件：" + path, true);
        }
        catch (Exception ex)
        {
            SetStatus("打开名单文件失败：" + ex.Message, false);
        }
    }

    private void OnImportClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            if (_settings.TryImportFromQqPlugin(_configFolder))
            {
                _settings.Normalize();
                _settings.TrySave(_configFolder);
                SyncControls();
                SetStatus("已从 QQ 调课同步插件导入 AI 配置（Base URL / 模型 / Key）。", true);
            }
            else
            {
                SetStatus("没找到 qq.classsync 的 AI 配置（或 Key 为空）。请手动填写。", false);
            }
        }
        catch (Exception ex)
        {
            SetStatus("导入失败：" + ex.Message, false);
        }
    }

    private async void OnTestAiClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            if (_testButton is not null)
            {
                _testButton.IsEnabled = false;
            }

            ReadControls();
            _settings.Normalize();
            SetStatus("正在测试 AI……", true);

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(_settings.AiTimeoutSeconds + 5));
            var result = await _ai.TestAsync(cts.Token);

            SetStatus(
                result.UsedAi
                    ? "AI 返回：" + result.Wish.Text
                    : "已静默回退本地文案：" + result.Wish.Text + (result.Error is null ? "" : $"（{result.Error}）"),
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

    private async void OnPreviewClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            if (_scheduler is null)
            {
                SetStatus("调度器不可用，无法预览。", false);
                return;
            }

            ReadControls();
            _settings.Normalize();
            SetStatus("正在生成 AI 祝福并播放蛋糕雨……", true);
            var message = await _scheduler.PreviewAsync();
            SetStatus(message, true);
        }
        catch (Exception ex)
        {
            SetStatus("预览失败（已忽略）：" + ex.Message, false);
        }
    }
}
