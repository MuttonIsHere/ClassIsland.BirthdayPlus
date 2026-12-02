using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using BirthdayPlus.Models;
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
    private readonly BirthdayCacheStore? _cache;
    private readonly string _configFolder;

    /// <summary>
    /// 名单数据源。用 ObservableCollection + ListBox 虚拟化：新增/删除只改集合，
    /// 不再为每一行创建真实控件、也不整表重建。
    /// </summary>
    private readonly ObservableCollection<BirthdayStudent> _roster = new();

    private ListBox? _rosterList;
    private TextBlock? _rosterEmptyHint;
    private DispatcherTimer? _rosterSummaryTimer;
    private TextBlock? _rosterCountText;
    private TextBlock? _rosterSaveStatusText;
    private TextBlock? _importStatusText;
    private TextBlock? _importErrorText;
    private CheckBox? _importMergeCheck;
    private bool _buildingRoster;
    private bool _rosterDirty;
    private int _rosterAddCount;
    private string? _rosterLoadError;

    private CheckBox? _enabledCheck;
    private TimePicker? _timePicker;
    private TextBox? _timeFallbackBox;
    private CheckBox? _catchUpCheck;
    private CheckBox? _makeUpCheck;
    private CheckBox? _hideEmptyCheck;
    private TextBox? _dataFileBox;
    private TextBlock? _dataStatusText;
    private CheckBox? _aiEnabledCheck;
    private ComboBox? _aiPresetCombo;
    private TextBox? _baseUrlBox;
    private TextBox? _modelBox;
    private TextBox? _apiKeyBox;
    private NumericUpDown? _aiTimeoutBox;
    private NumericUpDown? _maxTokensBox;
    private TextBox? _defaultBlessingBox;
    private CheckBox? _effectsEnabledCheck;
    private ComboBox? _effectModeCombo;
    private ComboBox? _fireworksDurationCombo;
    private ComboBox? _effectFontCombo;
    private TextBox? _effectFontBox;
    private CheckBox? _zodiacThemeCheck;
    private Slider? _rainDurationSlider;
    private TextBlock? _durationLabel;
    private ComboBox? _cakeFpsCombo;
    private CheckBox? _autoDowngradeCheck;
    private Button? _testButton;
    private TextBlock? _statusText;
    private bool _syncing;

    public BirthdayPlusSettingsPage(
        BirthdayPlusSettings settings,
        BirthdayState state,
        BirthdayScheduler scheduler,
        AiBlessingService ai,
        BirthdayRepository repository,
        BirthdayCacheStore cache)
    {
        _settings = settings ?? BirthdayPlusSettings.Load(PluginPaths.ConfigFolder);
        _state = state;
        _scheduler = scheduler;
        _ai = ai ?? new AiBlessingService(_settings);
        _repository = repository ?? new BirthdayRepository(_settings);
        _cache = cache;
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
        _cache = Resolve<BirthdayCacheStore>();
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
            // 完整统计（含农历换算）合并到 300ms 后执行，连续新增不重复扫全表。
            _rosterSummaryTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _rosterSummaryTimer.Tick += (_, _) =>
            {
                _rosterSummaryTimer?.Stop();
                UpdateRosterSummary();
            };

            LoadRosterFromDisk();

            Content = BuildPage();
            RebuildRosterRows();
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

            DetachedFromVisualTree += (_, _) =>
            {
                try
                {
                    _rosterSummaryTimer?.Stop();
                    if (_rosterDirty)
                    {
                        SaveRosterSilently();
                    }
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
            Spacing = 10,
            Margin = new Thickness(28, 18, 28, 28),
            MaxWidth = 900,
            HorizontalAlignment = HorizontalAlignment.Left,
        };

        root.Children.Add(new TextBlock
        {
            Text = "🎂 生日惊喜 BirthdayPlus",
            FontSize = 24,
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

        // 顶部总开关：上课 / 考试时一键静音，不必展开任何折叠组。
        _effectsEnabledCheck = new CheckBox
        {
            Content = "启用生日特效（总开关，上课时一键静音）",
            IsChecked = _settings.EffectsEnabled,
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
        };
        root.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.Parse("#14FF6B9D")),
            BorderBrush = new SolidColorBrush(Color.Parse("#44FF6B9D")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 9, 14, 9),
            Child = _effectsEnabledCheck,
        });

        // 三组折叠面板：名单与时间 / AI / 特效，避免设置项散落一屏。
        root.Children.Add(BuildRosterAndTimeGroup());
        root.Children.Add(BuildAiModelGroup());
        root.Children.Add(BuildEffectsGroup());

        var saveRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 8, 0, 6),
        };
        var saveButton = MakeButton("保存并应用");
        saveButton.Click += OnSaveClick;
        var wizardButton = MakeButton("重新运行欢迎向导");
        wizardButton.Click += OnRunWizardClick;
        saveRow.Children.Add(saveButton);
        saveRow.Children.Add(wizardButton);
        root.Children.Add(saveRow);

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

    /// <summary>统一的折叠分组外观：加粗标题 + 内边距 + 默认展开。</summary>
    private static Expander MakeGroup(string title, Control content)
        => new()
        {
            Header = new TextBlock
            {
                Text = title,
                FontSize = 15,
                FontWeight = FontWeight.SemiBold,
                Margin = new Thickness(2, 2, 0, 2),
            },
            Content = new Border
            {
                Child = content,
                Padding = new Thickness(12, 8, 12, 10),
            },
            IsExpanded = true,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 0, 0, 6),
        };

    // ── 第一组：名单与时间 ──────────────────────────────────────────────────

    private Control BuildRosterAndTimeGroup()
    {
        var panel = new StackPanel { Orientation = Orientation.Vertical, Spacing = 4 };

        _enabledCheck = new CheckBox
        {
            Content = "启用生日惊喜（关闭后不检查名单、不显示组件内容）",
            IsChecked = _settings.Enabled,
            Margin = new Thickness(0, 2, 0, 6),
        };
        panel.Children.Add(_enabledCheck);

        panel.Children.Add(FieldLabel("每天触发时间"));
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
        panel.Children.Add(timeRow);
        panel.Children.Add(Hint("默认 08:00。宿主需要保持运行；如果 08:00 时没开机，可在下面的「启动补查」里补一次。"));

        _catchUpCheck = new CheckBox
        {
            Content = "宿主启动时如果已过触发时间，补查一次（只补一次）",
            IsChecked = _settings.CatchUpOnStartup,
            Margin = new Thickness(0, 2, 0, 4),
        };
        panel.Children.Add(_catchUpCheck);

        _makeUpCheck = new CheckBox
        {
            Content = "补发周末 / 假期错过的生日",
            IsChecked = _settings.MakeUpMissedOnStartup,
            Margin = new Thickness(0, 0, 0, 4),
        };
        panel.Children.Add(_makeUpCheck);
        panel.Children.Add(Hint(
            $"大屏周末和假期通常不开机。开启后，周一或假期结束第一次启动会回看上次运行之后最多 {_settings.MakeUpMaxDays} 天的寿星，" +
            "补放一次特效，文案为「周末错过的祝福：…」。首次安装没有历史记录时不补发。"));

        _hideEmptyCheck = new CheckBox
        {
            Content = "今日无寿星时隐藏组件（默认显示极简的「今日无生日」，方便点击预览）",
            IsChecked = _settings.HideWhenNoBirthday,
            Margin = new Thickness(0, 0, 0, 6),
        };
        panel.Children.Add(_hideEmptyCheck);

        panel.Children.Add(Divider());

        panel.Children.Add(FieldLabel("名单文件名（相对插件配置目录）"));
        _dataFileBox = new TextBox
        {
            Text = _settings.DataFileName,
            Width = 300,
            HorizontalAlignment = HorizontalAlignment.Left,
            Watermark = "birthday.json",
            Margin = new Thickness(0, 0, 0, 4),
        };
        panel.Children.Add(_dataFileBox);
        panel.Children.Add(Hint(
            "支持 .json 和 .csv。JSON 可以是数组或 {\"students\":[...]}；字段：name / birthday / birthDate / tags。" +
            "CSV 表头：姓名,生日,性格标签。生日支持 YYYY-MM-DD、YYYY/MM/DD、11-27、11月27日、1127。"));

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
        panel.Children.Add(dataButtons);

        _dataStatusText = new TextBlock
        {
            Text = "名单路径：" + _repository.DataPath,
            FontSize = 12,
            Foreground = Brushes.Gray,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6),
        };
        panel.Children.Add(_dataStatusText);

        panel.Children.Add(Divider());

        panel.Children.Add(FieldLabel("导入与可视化编辑"));
        panel.Children.Add(Hint(
            "支持 TXT / CSV / 剪贴板。分隔符可用逗号、空格、制表符、分号；每行格式：姓名 生日 标签1 标签2。" +
            "农历生日写「张三 农历 2008-12-08」或「李四：农历12-08」。" +
            "格式不对的行会提示「第 X 行格式错误」并自动跳过。导入或编辑后统一写回 birthday.json。"));

        _importMergeCheck = new CheckBox
        {
            Content = "导入时合并到现有名单（不勾选 = 用导入内容替换原名单）",
            IsChecked = false,
            Margin = new Thickness(0, 0, 0, 6),
        };
        panel.Children.Add(_importMergeCheck);

        var importButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 2, 0, 4),
        };
        var fileImportButton = MakeButton("导入 TXT / CSV");
        fileImportButton.Click += OnImportFileClick;
        var clipboardImportButton = MakeButton("从剪贴板导入");
        clipboardImportButton.Click += OnImportClipboardClick;
        var addStudentButton = MakeButton("新增同学");
        addStudentButton.Click += OnAddStudentClick;
        importButtons.Children.Add(fileImportButton);
        importButtons.Children.Add(clipboardImportButton);
        importButtons.Children.Add(addStudentButton);
        panel.Children.Add(importButtons);

        _importStatusText = new TextBlock
        {
            Text = "尚未导入。也可以直接在下方表格里编辑。",
            FontSize = 12,
            Foreground = Brushes.Gray,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 2),
        };
        panel.Children.Add(_importStatusText);

        _importErrorText = new TextBlock
        {
            Text = "",
            FontSize = 12,
            Foreground = Brushes.IndianRed,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 4),
        };
        panel.Children.Add(_importErrorText);

        _rosterCountText = new TextBlock
        {
            Text = "",
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 2, 0, 3),
        };
        panel.Children.Add(_rosterCountText);

        panel.Children.Add(BuildRosterTable());

        _rosterSaveStatusText = new TextBlock
        {
            Text = "名单修改会自动保存到 birthday.json。",
            FontSize = 12,
            Foreground = Brushes.Gray,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 4),
        };
        panel.Children.Add(_rosterSaveStatusText);
        panel.Children.Add(Hint(
            "支持 YYYY-MM-DD（含年份，会自动算年龄）或 MM-DD（只祝福不算年龄）；" +
            "也兼容 1999/11/27、1999年11月27日、1127。标签用顿号或逗号分隔。" +
            "新增的空行不会写入 JSON；已有同学清空字段时，离开输入框会恢复上一个有效值。"));

        return MakeGroup("① 名单与时间配置", panel);
    }

    // ── 第二组：AI 模型 ────────────────────────────────────────────────────

    private Control BuildAiModelGroup()
    {
        var panel = new StackPanel { Orientation = Orientation.Vertical, Spacing = 4 };

        _aiEnabledCheck = new CheckBox
        {
            Content = "启用云端 AI 生成祝福（失败自动回退本地文案，不弹错、不卡顿）",
            IsChecked = _settings.AiEnabled,
            Margin = new Thickness(0, 2, 0, 6),
        };
        panel.Children.Add(_aiEnabledCheck);

        var aiButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 2, 0, 6),
        };
        var importButton = MakeButton("从 QQ 调课插件导入");
        importButton.Click += OnImportClick;
        var importAiIslandButton = MakeButton("从 AIIsland 导入配置");
        importAiIslandButton.Click += OnImportAiIslandClick;
        _testButton = MakeButton("测试 AI 祝福");
        _testButton.Click += OnTestAiClick;
        aiButtons.Children.Add(importButton);
        aiButtons.Children.Add(importAiIslandButton);
        aiButtons.Children.Add(_testButton);
        panel.Children.Add(aiButtons);

        panel.Children.Add(FieldLabel("服务商预设（可一键填充 Base URL / 模型）"));
        _aiPresetCombo = new ComboBox
        {
            ItemsSource = AiProviderPresets.All,
            MinWidth = 260,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 4),
        };
        _aiPresetCombo.SelectionChanged += (_, _) => OnPresetChanged();
        panel.Children.Add(_aiPresetCombo);

        panel.Children.Add(FieldLabel("Base URL"));
        _baseUrlBox = new TextBox
        {
            Width = 480,
            HorizontalAlignment = HorizontalAlignment.Left,
            Watermark = "https://api.deepseek.com/v1",
            Margin = new Thickness(0, 0, 0, 4),
        };
        panel.Children.Add(_baseUrlBox);

        panel.Children.Add(FieldLabel("模型名称"));
        _modelBox = new TextBox
        {
            Width = 300,
            HorizontalAlignment = HorizontalAlignment.Left,
            Watermark = "deepseek-chat",
            Margin = new Thickness(0, 0, 0, 4),
        };
        panel.Children.Add(_modelBox);

        panel.Children.Add(FieldLabel("API Key（只存本机 settings.json，不写日志）"));
        _apiKeyBox = new TextBox
        {
            Width = 480,
            HorizontalAlignment = HorizontalAlignment.Left,
            PasswordChar = '●',
            Watermark = "sk-...",
            Margin = new Thickness(0, 0, 0, 4),
        };
        panel.Children.Add(_apiKeyBox);

        panel.Children.Add(FieldLabel("最大输出 tokens（max_tokens）"));
        _maxTokensBox = new NumericUpDown
        {
            Minimum = 0,
            Maximum = 8192,
            Increment = 64,
            Value = _settings.AiMaxTokens,
            FormatString = "0",
            Width = 160,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 4),
        };
        panel.Children.Add(_maxTokensBox);
        panel.Children.Add(Hint(
            "默认 1024。如果使用推理模型（带思考链），建议调大此值；填 0 表示不传该参数，由模型自行决定。"));

        panel.Children.Add(FieldLabel("AI 超时（秒）"));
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
        panel.Children.Add(_aiTimeoutBox);
        panel.Children.Add(Hint("默认 8 秒。超时、断网、Key 错误都会静默回退本地文案，不会弹红错。"));

        panel.Children.Add(FieldLabel("本地兜底祝福（{name} 会替换成学生姓名）"));
        _defaultBlessingBox = new TextBox
        {
            Text = _settings.DefaultBlessing,
            Width = 520,
            HorizontalAlignment = HorizontalAlignment.Left,
            Watermark = "祝{name}同学生日快乐，今日运势大吉！",
            Margin = new Thickness(0, 0, 0, 4),
        };
        panel.Children.Add(_defaultBlessingBox);

        return MakeGroup("② AI 模型配置", panel);
    }

    // ── 第三组：特效与开关 ──────────────────────────────────────────────────

    private Control BuildEffectsGroup()
    {
        var panel = new StackPanel { Orientation = Orientation.Vertical, Spacing = 4 };

        panel.Children.Add(FieldLabel("特效模式"));
        _effectModeCombo = new ComboBox
        {
            ItemsSource = new[]
            {
                "全屏炸屏（高配机首选，最炫酷）",
                "轻量蛋糕雨（纯 Emoji，不耗显存）",
                "关闭所有特效（只弹极简文字卡片）",
            },
            SelectedIndex = (int)_settings.EffectMode,
            MinWidth = 340,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 4),
        };
        panel.Children.Add(_effectModeCombo);
        panel.Children.Add(Hint("全屏炸屏会暗化整块大屏，中央爆发冲击波与 200 个粒子，文字从模糊到清晰地 Q 弹放大。"));
        panel.Children.Add(Hint("一体机偏弱时选「轻量蛋糕雨」；顶部「启用生日特效」总开关关闭后，任何模式都不会播放。"));

        panel.Children.Add(FieldLabel("全屏炸屏时长"));
        _fireworksDurationCombo = new ComboBox
        {
            ItemsSource = new[] { "5 秒（速战速决）", "8 秒（推荐）", "10 秒（拉满）" },
            SelectedIndex = FireworksDurationToIndex(_settings.FireworksDurationSeconds),
            MinWidth = 220,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 4),
        };
        panel.Children.Add(_fireworksDurationCombo);
        panel.Children.Add(Hint("时间一到立刻停表、清空粒子、关闭透明窗口并释放引用，绝不留驻内存。"));

        panel.Children.Add(FieldLabel("全屏文字字体"));
        _effectFontCombo = new ComboBox
        {
            ItemsSource = new[] { "微软雅黑（默认，无衬线）", "宋体（衬线）", "黑体", "自定义字体…" },
            SelectedIndex = FontToIndex(_settings.EffectFontFamily),
            MinWidth = 280,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 4),
        };
        panel.Children.Add(_effectFontCombo);

        _effectFontBox = new TextBox
        {
            Text = _settings.EffectFontFamily,
            Watermark = "自定义字体名称，例如 思源黑体 / HarmonyOS Sans SC",
            Width = 360,
            HorizontalAlignment = HorizontalAlignment.Left,
            IsVisible = _effectFontCombo.SelectedIndex == EffectFontCustomIndex,
            Margin = new Thickness(0, 0, 0, 4),
        };
        _effectFontCombo.SelectionChanged += (_, _) =>
        {
            if (_effectFontBox is not null)
            {
                _effectFontBox.IsVisible = _effectFontCombo.SelectedIndex == EffectFontCustomIndex;
            }
        };
        panel.Children.Add(_effectFontBox);
        panel.Children.Add(Hint("字体需系统已安装。默认微软雅黑；正式场合可用宋体 / 黑体，自定义可填「思源黑体」等。"));

        _zodiacThemeCheck = new CheckBox
        {
            Content = "按寿星星座使用「幸运色」作为全屏背景主题",
            IsChecked = _settings.ZodiacThemeEnabled,
            Margin = new Thickness(0, 8, 0, 4),
        };
        panel.Children.Add(_zodiacThemeCheck);
        panel.Children.Add(Hint(
            "每天按寿星星座从免费运势接口取一次幸运色（同一天同一星座只请求一次，结果本地缓存），" +
            "以径向渐变铺满大屏：中心是幸运色光晕、四周渐变为深色。颜色过暗会自动调亮，过亮会降低透明度。" +
            "接口不可用时静默使用该星座的默认配色。"));
        panel.Children.Add(Hint("关闭后回到默认金色主题；只影响「全屏炸屏」模式。"));

        panel.Children.Add(Divider());

        panel.Children.Add(FieldLabel("蛋糕雨持续时间"));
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
        panel.Children.Add(durationRow);

        panel.Children.Add(FieldLabel("蛋糕雨帧率"));
        _cakeFpsCombo = new ComboBox
        {
            ItemsSource = new[] { "30 fps（省电）", "60 fps（推荐）", "120 fps（高刷）" },
            SelectedIndex = FpsToIndex(_settings.CakeRainFps),
            MinWidth = 200,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 4),
        };
        panel.Children.Add(_cakeFpsCombo);
        panel.Children.Add(Hint("默认 60fps。一体机偏弱选 30fps；高刷新率大屏可选 120fps。"));

        _autoDowngradeCheck = new CheckBox
        {
            Content = "性能吃紧时自动降级 / 关闭特效",
            IsChecked = _settings.AutoDowngradeOnLowMemory,
            Margin = new Thickness(0, 6, 0, 4),
        };
        panel.Children.Add(_autoDowngradeCheck);
        panel.Children.Add(Hint("每次播放前检测系统可用内存：低于 500MB 时全屏炸屏自动降级为轻量蛋糕雨；低于 300MB 时连雨都不下，只显示祝福文字。"));

        var previewButton = MakeButton("立即预览（AI + 特效）");
        previewButton.Click += OnPreviewClick;
        previewButton.Margin = new Thickness(0, 4, 0, 2);
        panel.Children.Add(previewButton);
        panel.Children.Add(Hint("预览会按当前选择的模式播放，同样受内存守门与总开关约束。"));

        return MakeGroup("③ 特效与模式", panel);
    }

    // ── 名单表格与导入 ──────────────────────────────────────────────────────

    private Control BuildRosterTable()
    {
        var panel = new StackPanel { Spacing = 4 };

        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("140,180,*,150"),
            Margin = new Thickness(0, 0, 0, 2),
        };
        header.Children.Add(HeaderCell("姓名", 0));
        header.Children.Add(HeaderCell("生日 (YYYY-MM-DD / MM-DD / 农历 2008-12-08)", 1));
        header.Children.Add(HeaderCell("标签", 2));
        header.Children.Add(HeaderCell("操作", 3));
        panel.Children.Add(header);

        _rosterEmptyHint = new TextBlock
        {
            Text = "还没有同学。点「新增同学」或从 TXT / CSV / 剪贴板导入。",
            FontSize = 12,
            Foreground = Brushes.Gray,
            Margin = new Thickness(2, 6, 2, 6),
            IsVisible = _roster.Count == 0,
        };
        panel.Children.Add(_rosterEmptyHint);

        _rosterList = new ListBox
        {
            ItemsSource = _roster,
            // supportsRecycling：容器复用，100 人也只创建屏幕上那十几套控件。
            ItemTemplate = new FuncDataTemplate<BirthdayStudent>(
                (student, _) => BuildRosterRow(student),
                supportsRecycling: true),
            ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            // 固定高度而不是只给 MaxHeight：即使外层是 StackPanel / ScrollViewer，
            // 测量阶段也能拿到有限高度，VirtualizingStackPanel 不会退化成「全部实现」。
            Height = 360,
            MaxHeight = 360,
            SelectionMode = SelectionMode.Single,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
        };

        // ListBoxItem 默认带内边距与最小高度，会让行高不一致、虚拟化估算失准；这里全部归零。
        _rosterList.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters =
            {
                new Setter(ListBoxItem.PaddingProperty, new Thickness(0)),
                new Setter(ListBoxItem.MarginProperty, new Thickness(0)),
                new Setter(Layoutable.MinHeightProperty, 0d),
                new Setter(ListBoxItem.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch),
            },
        });

        // 事件统一挂在列表上（每行不再订阅 lambda）：删除行时容器被回收，不会留下事件引用。
        _rosterList.AddHandler(TextBox.TextChangedEvent, OnRosterTextChanged, RoutingStrategies.Bubble);
        _rosterList.AddHandler(InputElement.LostFocusEvent, OnRosterFieldLostFocus, RoutingStrategies.Bubble);
        _rosterList.AddHandler(Button.ClickEvent, OnRosterDeleteClick, RoutingStrategies.Bubble);

        panel.Children.Add(_rosterList);

        // 列表真正进入视觉树后再记一条：真实宿主里可直接看到初始容器数，
        // 例如「数据 100 条｜已实现容器 11 个」说明虚拟化生效。
        _rosterList.Loaded += (_, _) => Dispatcher.UIThread.Post(
            () => LogRosterDiagnostics("名单列表加载完成", TimeSpan.Zero),
            DispatcherPriority.Background);

        return new Border
        {
            BorderBrush = new SolidColorBrush(Color.Parse("#22808080")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8),
            Margin = new Thickness(0, 2, 0, 4),
            Child = panel,
        };
    }

    private static TextBlock HeaderCell(string text, int column)
    {
        var cell = new TextBlock
        {
            Text = text,
            FontWeight = FontWeight.SemiBold,
            FontSize = 12,
            Margin = new Thickness(0, 0, 6, 0),
        };
        Grid.SetColumn(cell, column);
        return cell;
    }

    /// <summary>行模板：只建控件 + 双向绑定，不订阅任何事件（事件由 ListBox 统一处理）。</summary>
    private Control BuildRosterRow(BirthdayStudent student)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("140,180,*,150"),
            Margin = new Thickness(0, 0, 0, 2),
        };

        var nameBox = new TextBox
        {
            Tag = "name",
            Watermark = "姓名",
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        nameBox.Bind(
            TextBox.TextProperty,
            new Binding(nameof(BirthdayStudent.Name))
            {
                Mode = BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
            });
        Grid.SetColumn(nameBox, 0);
        grid.Children.Add(nameBox);

        var birthdayBox = new TextBox
        {
            Tag = "birthday",
            Watermark = "1999-11-27、11-27 或 农历 2008-12-08",
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        birthdayBox.Bind(
            TextBox.TextProperty,
            new Binding(nameof(BirthdayStudent.BirthdayInput))
            {
                Mode = BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
            });
        Grid.SetColumn(birthdayBox, 1);
        grid.Children.Add(birthdayBox);

        var tagsBox = new TextBox
        {
            Tag = "tags",
            Watermark = "标签，用顿号分隔",
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        tagsBox.Bind(
            TextBox.TextProperty,
            new Binding(nameof(BirthdayStudent.TagsText))
            {
                Mode = BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
            });
        Grid.SetColumn(tagsBox, 2);
        grid.Children.Add(tagsBox);

        // 行内只留最常用的编辑入口：签名 / 担 / 寄语 / 专属色这些长字段
        // 全部收进弹窗，表格不会被撑爆，也不会因为列太多而挤成一团。
        var editButton = MakeButton("详细编辑");
        editButton.Tag = "edit";
        editButton.Padding = new Thickness(8, 4, 8, 4);
        editButton.VerticalAlignment = VerticalAlignment.Center;

        var deleteButton = MakeButton("删除");
        deleteButton.Tag = "delete";
        deleteButton.Padding = new Thickness(8, 4, 8, 4);
        deleteButton.VerticalAlignment = VerticalAlignment.Center;
        deleteButton.Foreground = Brushes.IndianRed;

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { editButton, deleteButton },
        };
        Grid.SetColumn(actions, 3);
        grid.Children.Add(actions);

        return grid;
    }

    /// <summary>
    /// 使用 ObservableCollection + ListBox 虚拟化后，增删会自动刷新列表，
    /// 这里只更新计数与空列表提示（保留方法名以兼容既有调用点）。
    /// </summary>
    private void RebuildRosterRows() => UpdateRosterSummary();

    /// <summary>整体替换名单（导入 / 重新读取 / 去重）：只在集合层面操作，绝不重建控件树。</summary>
    private void ReplaceRoster(IEnumerable<BirthdayStudent> students)
    {
        _buildingRoster = true;
        try
        {
            _roster.Clear();
            foreach (var student in students)
            {
                _roster.Add(student);
            }
        }
        finally
        {
            _buildingRoster = false;
        }
    }

    private void UpdateRosterSummary()
    {
        try
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var valid = _roster.Count(IsValidStudent);
            var incomplete = _roster.Count - valid;
            var todayCount = _roster.Count(s => IsValidStudent(s) && BirthdayMatcher.IsBirthdayOn(s, today));

            if (_rosterCountText is not null)
            {
                _rosterCountText.Text = $"共 {valid} 人" +
                                        (incomplete > 0 ? $" · {incomplete} 行待完善" : "") +
                                        $" · 今日寿星 {todayCount} 人";
            }

            if (_rosterEmptyHint is not null)
            {
                _rosterEmptyHint.IsVisible = _roster.Count == 0;
            }
        }
        catch
        {
            // ignored
        }
    }

    /// <summary>
    /// 新增 / 连续编辑时只做 O(1) 提示，完整统计（含农历换算）合并到 300ms 后，
    /// 避免每点一次「新增」就扫一遍全表。
    /// </summary>
    private void ScheduleRosterSummaryRefresh()
    {
        if (_rosterCountText is not null)
        {
            _rosterCountText.Text = $"共 {_roster.Count} 人 · 统计中…";
        }

        _rosterSummaryTimer?.Stop();
        _rosterSummaryTimer?.Start();
    }

    /// <summary>把实际渲染的容器数写进 ClassIsland 日志，便于在真实宿主里核对虚拟化。</summary>
    private void LogRosterDiagnostics(string action, TimeSpan elapsed)
    {
        try
        {
            var list = _rosterList;
            var realized = list?.GetRealizedContainers().Count() ?? -1;
            PluginLog.Info(
                $"[名单诊断] {action} 用时 {elapsed.TotalMilliseconds:0.0} ms｜" +
                $"数据 {_roster.Count} 条｜已实现容器 {realized} 个｜" +
                $"ListBox {list?.Bounds.Width:0}x{list?.Bounds.Height:0}（Height={list?.Height}）｜" +
                $"脏标记 {_rosterDirty}");
        }
        catch (Exception ex)
        {
            PluginLog.Warn("名单诊断日志写入失败：" + ex.GetType().Name);
        }
    }

    private static bool IsValidStudent(BirthdayStudent student)
        => student is not null
           && !string.IsNullOrWhiteSpace(student.Name)
           && BirthdayRepository.TryNormalizeBirthday(student.Birthday, out _);

    private void LoadRosterFromDisk()
    {
        try
        {
            var result = _repository.Load();
            ReplaceRoster(result.Students);
            _rosterLoadError = result.Error;
            _rosterDirty = false;
        }
        catch (Exception ex)
        {
            _rosterLoadError = ex.Message;
            PluginLog.Error("加载名单到编辑器失败", ex);
        }
    }

    /// <summary>
    /// 只标记「名单有改动」，不启动任何定时器、不做全量校验。
    /// 真正落盘发生在：输入框失焦、删除行、点「保存并应用」、离开设置页。
    /// </summary>
    private void ScheduleRosterSave()
    {
        if (_buildingRoster)
        {
            return;
        }

        _rosterDirty = true;
    }

    private void SaveRosterSilently()
    {
        if (_buildingRoster)
        {
            return;
        }

        try
        {
            EnsureCanonicalJsonFileName();

            var valid = _roster.Where(IsValidStudent).ToList();
            var incomplete = _roster.Count - valid.Count;
            var saved = _repository.Save(valid, out var error);

            if (!saved)
            {
                SetRosterSaveStatus("保存失败：" + (error ?? "未知错误"), false);
                return;
            }

            SetRosterSaveStatus(
                $"已自动保存 {valid.Count} 人" +
                (incomplete > 0 ? $"，{incomplete} 行待完善未写入" : "") +
                $" · {DateTime.Now:HH:mm:ss}",
                incomplete == 0);

            RefreshTodayState(valid);
            UpdateRosterSummary();
            _rosterDirty = false;
        }
        catch (Exception ex)
        {
            PluginLog.Error("自动保存名单失败（已捕获）", ex);
            SetRosterSaveStatus("保存失败：" + ex.Message, false);
        }
    }

    /// <summary>
    /// 导入/编辑后的唯一持久化目标：birthday.json。
    /// 如果老师之前把名单文件名设成了 .csv，这里静默切回 JSON，保证组件读到的就是编辑器里的最新数据。
    /// </summary>
    private void EnsureCanonicalJsonFileName()
    {
        if (string.Equals(_settings.DataFileName, "birthday.json", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _settings.DataFileName = "birthday.json";
        _settings.TrySave(_configFolder);
        if (_dataFileBox is not null)
        {
            _dataFileBox.Text = "birthday.json";
        }

        if (_dataStatusText is not null)
        {
            _dataStatusText.Text = "名单路径：" + _repository.DataPath + "（已统一为 JSON）";
        }
    }

    private void RefreshTodayState(IReadOnlyList<BirthdayStudent> valid)
    {
        if (_state is null)
        {
            return;
        }

        try
        {
            var today = DateOnly.FromDateTime(DateTime.Now);
            var todays = valid.Where(s => BirthdayMatcher.IsBirthdayOn(s, today)).ToList();
            var previous = _state.Snapshot();

            var wishes = todays.Select(student =>
            {
                var existing = previous.Wishes.FirstOrDefault(
                    w => string.Equals(w.Name, student.Name, StringComparison.Ordinal));
                return existing ?? new BirthdayWish
                {
                    Name = student.Name,
                    Text = _ai.BuildFallback(student.Name),
                    FromAi = false,
                };
            }).ToList();

            _state.Update(today, todays, wishes, false, DateTime.Now);
            _cache?.Save(_state.Snapshot());
        }
        catch (Exception ex)
        {
            PluginLog.Warn("刷新组件今日状态失败（已忽略）：" + ex.GetType().Name);
        }
    }

    private void SetRosterSaveStatus(string message, bool success)
    {
        if (_rosterSaveStatusText is null)
        {
            return;
        }

        _rosterSaveStatusText.Text = message;
        _rosterSaveStatusText.Foreground = success ? Brushes.SeaGreen : Brushes.IndianRed;
    }

    // ── 名单行事件（统一挂在 ListBox 上，每行零订阅）─────────────────────

    private void OnRosterTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_buildingRoster || e.Source is not TextBox box)
        {
            return;
        }

        if (box.DataContext is not BirthdayStudent student || FieldMatchesModel(box, student))
        {
            return;
        }

        // 只标记脏：不落盘、不做全量校验。连续点「新增」不会产生任何 IO。
        _rosterDirty = true;
    }

    private void OnRosterFieldLostFocus(object? sender, RoutedEventArgs e)
    {
        if (_buildingRoster || e.Source is not TextBox box)
        {
            return;
        }

        if (box.DataContext is not BirthdayStudent student)
        {
            return;
        }

        var changed = false;
        switch (box.Tag as string)
        {
            case "name":
                var name = (box.Text ?? string.Empty).Trim();
                if (name.Length == 0)
                {
                    box.BorderBrush = Brushes.IndianRed;
                    box.Text = student.Name;
                    SetRosterSaveStatus("姓名不能为空；已恢复上一个姓名。", false);
                    return;
                }

                box.ClearValue(TextBox.BorderBrushProperty);
                if (!string.Equals(student.Name, name, StringComparison.Ordinal))
                {
                    student.Name = name;
                    changed = true;
                }
                break;

            case "birthday":
                if (BirthdayRepository.TryParseBirthdayField(
                        box.Text, out var monthDay, out var birthDate, out var isLunar))
                {
                    changed = student.Birthday != monthDay
                              || student.BirthDate != birthDate
                              || student.IsLunar != isLunar;
                    student.Birthday = monthDay;
                    student.BirthDate = birthDate;
                    student.IsLunar = isLunar;
                    box.Text = student.BirthdayInput;
                    box.ClearValue(TextBox.BorderBrushProperty);
                }
                else
                {
                    box.BorderBrush = Brushes.IndianRed;
                    box.Text = student.BirthdayInput;
                    SetRosterSaveStatus(
                        "生日格式应为 YYYY-MM-DD、MM-DD 或 农历 2008-12-08；已恢复上一个有效值。", false);
                    return;
                }
                break;

            case "tags":
                var tags = BirthdayRepository.SplitTags(box.Text);
                changed = !student.Tags.SequenceEqual(tags, StringComparer.Ordinal);
                student.Tags = tags;
                box.Text = student.TagsText;
                break;

            default:
                return;
        }

        UpdateRosterSummary();
        if (changed)
        {
            _rosterDirty = true;
        }

        // 失焦即落盘：不再依赖定时器，也不会因为连续新增触发全量保存。
        if (_rosterDirty)
        {
            SaveRosterSilently();
        }
    }

    private void OnRosterDeleteClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not Button button || button.DataContext is not BirthdayStudent student)
        {
            return;
        }

        switch (button.Tag as string)
        {
            case "delete":
                OnDeleteStudent(student);
                break;

            case "edit":
                // 弹窗是模态的，不能 await 在事件里阻塞 UI 线程，交给 async 方法自己跑。
                _ = OpenStudentEditorAsync(student);
                break;
        }
    }

    /// <summary>打开「详细编辑」弹窗；保存成功后立掉落盘并刷新统计。</summary>
    private async Task OpenStudentEditorAsync(BirthdayStudent student)
    {
        try
        {
            var owner = TopLevel.GetTopLevel(this) as Window;
            var dialog = new StudentEditorWindow(student);

            if (owner is not null)
            {
                await dialog.ShowDialog(owner);
            }
            else
            {
                // 极端情况（页面还没挂到窗口上）退化成非模态，至少不吞掉用户的编辑。
                dialog.Show();
            }

            if (!dialog.Saved)
            {
                return;
            }

            _rosterDirty = true;
            SaveRosterSilently();
            UpdateRosterSummary();
            SetImportStatus(
                "已保存「" + (string.IsNullOrWhiteSpace(student.Name) ? "未命名" : student.Name) + "」的详细资料。",
                true);
        }
        catch (Exception ex)
        {
            PluginLog.Warn("打开详细编辑失败（已忽略）：" + ex.GetType().Name);
            SetImportStatus("打开详细编辑失败：" + ex.Message, false);
        }
    }

    private static bool FieldMatchesModel(TextBox box, BirthdayStudent student) => (box.Tag as string) switch
    {
        "name" => string.Equals(box.Text ?? string.Empty, student.Name, StringComparison.Ordinal),
        "birthday" => string.Equals(box.Text ?? string.Empty, student.BirthdayInput, StringComparison.Ordinal),
        "tags" => string.Equals(box.Text ?? string.Empty, student.TagsText, StringComparison.Ordinal),
        _ => true,
    };

    private void OnAddStudentClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            var stopwatch = Stopwatch.StartNew();

            // 只往 ObservableCollection 里加一个空对象，ListBox 自己刷新；
            // 不再重建整张表，连续点 100 次也只会多 100 个数据对象。
            var student = new BirthdayStudent();
            _roster.Add(student);
            _rosterDirty = true;
            ScheduleRosterSummaryRefresh();
            stopwatch.Stop();

            // 诊断日志节流：只在第 1/2/3/5/10/20 次与每 50 次输出。
            // 每次点击都写日志会让磁盘 IO 反过来拖慢点击，适得其反。
            _rosterAddCount++;
            if (_rosterAddCount <= 3 || _rosterAddCount is 5 or 10 or 20 || _rosterAddCount % 50 == 0)
            {
                LogRosterDiagnostics($"新增同学（第 {_rosterAddCount} 次）", stopwatch.Elapsed);
            }

            SetImportStatus("已新增一行，请填写姓名与生日。", true);
            // 故意不调用 ScrollIntoView：BringIntoView 会冒泡到设置页外层 ScrollViewer，
            // 每点一次都触发整页重排，连点十几下就卡死。新行在列表末尾，用户自己滚即可。
        }
        catch (Exception ex)
        {
            SetImportStatus("新增失败：" + ex.Message, false);
        }
    }

    private void OnDeleteStudent(BirthdayStudent student)
    {
        try
        {
            if (!_roster.Remove(student))
            {
                return;
            }

            _rosterDirty = true;
            SaveRosterSilently();
            SetImportStatus(
                "已删除「" + (string.IsNullOrWhiteSpace(student.Name) ? "未命名" : student.Name) + "」，名单已自动保存。",
                true);
        }
        catch (Exception ex)
        {
            SetImportStatus("删除失败：" + ex.Message, false);
        }
    }

    private async void OnImportFileClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel?.StorageProvider is null)
            {
                SetImportStatus("当前环境不支持文件选择。", false);
                return;
            }

            var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择生日名单（TXT / CSV）",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("生日名单")
                    {
                        Patterns = new[] { "*.txt", "*.csv", "*.tsv" },
                    },
                },
            });

            if (files.Count == 0)
            {
                return;
            }

            var file = files[0];
            var result = new RosterParseResult();
            var lineNumber = 0;

            using (var stream = await file.OpenReadAsync())
            using (var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
            {
                while (await reader.ReadLineAsync() is { } line)
                {
                    lineNumber++;
                    RosterTextParser.ParseLineInto(result, line, lineNumber);
                }
            }

            RosterTextParser.Finish(result);
            ApplyParsedRoster(result, file.Name, "文件");
        }
        catch (Exception ex)
        {
            PluginLog.Warn("文件导入失败（已捕获）：" + ex.GetType().Name);
            SetImportStatus("文件导入失败：" + ex.Message, false);
        }
    }

    private async void OnImportClipboardClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            var topLevel = TopLevel.GetTopLevel(this);
            var clipboard = topLevel?.Clipboard;
            if (clipboard is null)
            {
                SetImportStatus("当前环境不支持剪贴板。", false);
                return;
            }

            var text = await clipboard.TryGetTextAsync();
            if (string.IsNullOrWhiteSpace(text))
            {
                SetImportStatus("剪贴板没有可导入的文本。", false);
                return;
            }

            if (text.Length > 2_000_000)
            {
                SetImportStatus("剪贴板文本超过 2 MB，请改用文件导入。", false);
                return;
            }

            var result = RosterTextParser.ParseText(text);
            ApplyParsedRoster(result, "剪贴板", "剪贴板");
        }
        catch (Exception ex)
        {
            PluginLog.Warn("剪贴板导入失败（已捕获）：" + ex.GetType().Name);
            SetImportStatus("剪贴板导入失败：" + ex.Message, false);
        }
    }

    private void ApplyParsedRoster(RosterParseResult result, string sourceName, string sourceKind)
    {
        try
        {
            if (result.Students.Count == 0)
            {
                SetImportStatus($"从{sourceKind}没有解析到有效同学，原名单未变。", false);
                ShowImportErrors(result);
                return;
            }

            var merge = _importMergeCheck?.IsChecked == true;
            if (merge)
            {
                foreach (var imported in result.Students)
                {
                    var existing = _roster.FirstOrDefault(s =>
                        !string.IsNullOrWhiteSpace(s.Name)
                        && string.Equals(s.Name, imported.Name, StringComparison.OrdinalIgnoreCase));

                    if (existing is null)
                    {
                        _roster.Add(imported);
                    }
                    else
                    {
                        existing.Birthday = imported.Birthday;
                        existing.BirthDate = imported.BirthDate;
                        existing.IsLunar = imported.IsLunar;
                        existing.Tags = imported.Tags;
                    }
                }
            }
            else
            {
                ReplaceRoster(result.Students);
            }

            DedupeRoster();
            RebuildRosterRows();
            _rosterDirty = true;
            SaveRosterSilently();

            var skipped = result.Errors.Count;
            SetImportStatus(
                $"已从{sourceKind}「{sourceName}」导入 {result.Students.Count} 人" +
                (merge ? "（合并到原名单）" : "（替换原名单）") +
                (skipped > 0 ? $"，跳过 {skipped} 行" : "") + "。",
                skipped == 0);

            ShowImportErrors(result);
        }
        catch (Exception ex)
        {
            PluginLog.Error("应用导入名单失败（已捕获）", ex);
            SetImportStatus("导入应用失败：" + ex.Message, false);
        }
    }

    private void DedupeRoster()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var unique = new List<BirthdayStudent>(_roster.Count);

        foreach (var student in _roster)
        {
            if (!IsValidStudent(student))
            {
                unique.Add(student);
                continue;
            }

            if (seen.Add(student.Name + "|" + student.Birthday + "|" + student.IsLunar))
            {
                unique.Add(student);
            }
        }

        if (unique.Count == _roster.Count)
        {
            return;
        }

        ReplaceRoster(unique);
    }

    private void SetImportStatus(string message, bool success)
    {
        if (_importStatusText is null)
        {
            return;
        }

        _importStatusText.Text = message;
        _importStatusText.Foreground = success ? Brushes.SeaGreen : Brushes.IndianRed;
    }

    private void ShowImportErrors(RosterParseResult result)
    {
        if (_importErrorText is null)
        {
            return;
        }

        if (result.Errors.Count == 0)
        {
            _importErrorText.Text = "";
            return;
        }

        var lines = result.Errors
            .Take(6)
            .Select(error => $"第 {error.LineNumber} 行格式错误：{error.Reason}")
            .ToList();

        var text = string.Join(Environment.NewLine, lines);
        if (result.Errors.Count > 6)
        {
            text += Environment.NewLine + $"……等 {result.Errors.Count} 行格式错误";
        }

        _importErrorText.Text = text;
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

    /// <summary>帧率 <-> 下拉索引：30 / 60 / 120 三档，默认 60。</summary>
    private static readonly string[] EffectFontNames = { "Microsoft YaHei", "SimSun", "SimHei" };

    private const int EffectFontCustomIndex = 3;

    private static int FontToIndex(string name)
    {
        for (var i = 0; i < EffectFontNames.Length; i++)
        {
            if (string.Equals(EffectFontNames[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return EffectFontCustomIndex;
    }

    private static string IndexToFont(int index)
        => index >= 0 && index < EffectFontNames.Length ? EffectFontNames[index] : "";

    private static int FireworksDurationToIndex(int seconds) => seconds switch
    {
        5 => 0,
        10 => 2,
        _ => 1,
    };

    private static int IndexToFireworksDuration(int index) => index switch
    {
        0 => 5,
        2 => 10,
        _ => 8,
    };

    private static int FpsToIndex(int fps) => fps switch
    {
        120 => 2,
        30 => 0,
        _ => 1,
    };

    private static int IndexToFps(int index) => index switch
    {
        2 => 120,
        0 => 30,
        _ => 60,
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
            if (_makeUpCheck is not null) _makeUpCheck.IsChecked = _settings.MakeUpMissedOnStartup;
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
            if (_maxTokensBox is not null) _maxTokensBox.Value = _settings.AiMaxTokens;
            if (_defaultBlessingBox is not null) _defaultBlessingBox.Text = _settings.DefaultBlessing;

            if (_aiPresetCombo is not null)
            {
                _aiPresetCombo.SelectedItem =
                    AiProviderPresets.Match(_settings.AiBaseUrl)
                    ?? (string.IsNullOrWhiteSpace(_settings.AiBaseUrl) ? AiProviderPresets.Custom : null);
            }

            if (_effectsEnabledCheck is not null) _effectsEnabledCheck.IsChecked = _settings.EffectsEnabled;
            if (_effectModeCombo is not null) _effectModeCombo.SelectedIndex = (int)_settings.EffectMode;
            if (_fireworksDurationCombo is not null) _fireworksDurationCombo.SelectedIndex = FireworksDurationToIndex(_settings.FireworksDurationSeconds);
            if (_effectFontCombo is not null) _effectFontCombo.SelectedIndex = FontToIndex(_settings.EffectFontFamily);
            if (_effectFontBox is not null)
            {
                _effectFontBox.Text = _settings.EffectFontFamily;
                _effectFontBox.IsVisible = _effectFontCombo?.SelectedIndex == EffectFontCustomIndex;
            }
            if (_zodiacThemeCheck is not null) _zodiacThemeCheck.IsChecked = _settings.ZodiacThemeEnabled;
            if (_rainDurationSlider is not null) _rainDurationSlider.Value = _settings.CakeRainDurationSeconds;
            if (_durationLabel is not null) _durationLabel.Text = $"{_settings.CakeRainDurationSeconds} 秒";
            if (_cakeFpsCombo is not null) _cakeFpsCombo.SelectedIndex = FpsToIndex(_settings.CakeRainFps);
            if (_autoDowngradeCheck is not null) _autoDowngradeCheck.IsChecked = _settings.AutoDowngradeOnLowMemory;

            if (_dataStatusText is not null)
            {
                var errorSuffix = string.IsNullOrWhiteSpace(_rosterLoadError)
                    ? ""
                    : "｜上次读取错误：" + _rosterLoadError;
                _dataStatusText.Text = "名单路径：" + _repository.DataPath +
                                       (File.Exists(_repository.DataPath) ? "（文件存在）" : "（文件不存在，保存后会自动生成示例）") +
                                       errorSuffix;
            }

            UpdateRosterSummary();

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
        if (_makeUpCheck is not null) _settings.MakeUpMissedOnStartup = _makeUpCheck.IsChecked ?? _settings.MakeUpMissedOnStartup;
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
        if (_maxTokensBox?.Value is decimal maxTokens) _settings.AiMaxTokens = (int)maxTokens;
        if (_defaultBlessingBox is not null) _settings.DefaultBlessing = _defaultBlessingBox.Text ?? _settings.DefaultBlessing;

        if (_effectsEnabledCheck is not null) _settings.EffectsEnabled = _effectsEnabledCheck.IsChecked ?? _settings.EffectsEnabled;
        if (_effectModeCombo is not null) _settings.EffectMode = (EffectMode)Math.Clamp(_effectModeCombo.SelectedIndex, 0, 2);
        if (_fireworksDurationCombo is not null) _settings.FireworksDurationSeconds = IndexToFireworksDuration(_fireworksDurationCombo.SelectedIndex);

        if (_effectFontCombo is not null)
        {
            _settings.EffectFontFamily = _effectFontCombo.SelectedIndex == EffectFontCustomIndex
                ? (_effectFontBox?.Text ?? _settings.EffectFontFamily)
                : IndexToFont(_effectFontCombo.SelectedIndex);
        }

        if (_zodiacThemeCheck is not null) _settings.ZodiacThemeEnabled = _zodiacThemeCheck.IsChecked ?? _settings.ZodiacThemeEnabled;

        // 旧字段与新模式保持一致，便于回滚到旧版本时行为不突变。
        _settings.CakeRainEnabled = _settings.EffectMode != EffectMode.None;

        if (_rainDurationSlider is not null) _settings.CakeRainDurationSeconds = (int)Math.Round(_rainDurationSlider.Value);
        if (_cakeFpsCombo is not null) _settings.CakeRainFps = IndexToFps(_cakeFpsCombo.SelectedIndex);
        if (_autoDowngradeCheck is not null) _settings.AutoDowngradeOnLowMemory = _autoDowngradeCheck.IsChecked ?? _settings.AutoDowngradeOnLowMemory;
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
            // 保存按钮同时落盘名单：用户可能改完最后一个输入框直接点保存（尚未失焦）。
            if (_rosterDirty)
            {
                SaveRosterSilently();
            }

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

    private void OnRunWizardClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            ReadControls();
            _settings.Normalize();
            _settings.TrySave(_configFolder);
            WelcomeWizardWindow.ShowOnce(_settings, _repository, _ai, _state, _configFolder);
        }
        catch (Exception ex)
        {
            SetStatus("打开欢迎向导失败：" + ex.Message, false);
        }
    }

    private void OnReloadClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            var result = _repository.Load();
            ReplaceRoster(result.Students);
            _rosterLoadError = result.Error;
            _rosterDirty = false;
            RebuildRosterRows();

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

    private void OnImportAiIslandClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            if (_settings.TryImportFromAiIsland(_configFolder))
            {
                _settings.Normalize();
                _settings.TrySave(_configFolder);
                SyncControls();
                SetStatus("已从 AIIsland 导入 AI 配置（接口 / 模型 / Key）。", true);
            }
            else
            {
                SetStatus("没找到 AIIsland 的配置（或 Key 为空）。请手动填写。", false);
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
