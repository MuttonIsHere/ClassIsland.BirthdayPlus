using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using BirthdayPlus.Models;
using BirthdayPlus.Services;

namespace BirthdayPlus.Settings;

/// <summary>
/// 插件配置。保存在 &lt;插件配置目录&gt;/settings.json。
/// AI 字段与 QQ 调课同步插件（qq.classsync）完全兼容，可一键复用它的「内置通讯录」配置。
/// </summary>
public sealed class BirthdayPlusSettings
{
    public const string FileName = "settings.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // ── 基本 ──────────────────────────────────────────────────────────────
    public bool Enabled { get; set; } = true;

    /// <summary>每天触发更新的时间，HH:mm。平时不刷新，到点才查名单。</summary>
    public string TriggerTime { get; set; } = "08:00";

    /// <summary>宿主启动时如果已经过了触发时间，是否补查一次（只补一次）。</summary>
    public bool CatchUpOnStartup { get; set; } = true;

    /// <summary>
    /// 周末 / 假期补发：启动时回溯上次运行之后、今天之前的生日，补放一次特效。
    /// 学校大屏周末和假期通常不开机，没有它就会整段错过。
    /// </summary>
    public bool MakeUpMissedOnStartup { get; set; } = true;

    /// <summary>补发最多回溯的天数，默认 14 天（覆盖国庆、春节长假）。</summary>
    public int MakeUpMaxDays { get; set; } = 14;

    /// <summary>最后一次执行每日检查的日期（yyyy-MM-dd），用于计算补发区间。</summary>
    public string LastRunDate { get; set; } = "";

    /// <summary>没有寿星时隐藏组件。默认 false：显示极简的「今日无生日」，方便点击预览。</summary>
    public bool HideWhenNoBirthday { get; set; }

    /// <summary>欢迎向导是否已走完。首次安装后弹一次三步向导，完成或跳过后置 true，不再自动弹。</summary>
    public bool WizardCompleted { get; set; }

    /// <summary>名单文件名，相对插件配置目录。支持 .json / .csv。</summary>
    public string DataFileName { get; set; } = "birthday.json";

    // ── AI ────────────────────────────────────────────────────────────────
    public bool AiEnabled { get; set; } = true;
    public string AiApiKey { get; set; } = "";
    public string AiBaseUrl { get; set; } = "";
    public string AiModel { get; set; } = "";

    /// <summary>
    /// 单次请求最大输出 token。默认 1024；设为 0 表示不传该参数，由模型自行决定。
    /// 推理模型（带思考链）建议调大，否则 token 会被 reasoning_content 吃光、正文为空。
    /// </summary>
    public int AiMaxTokens { get; set; } = 1024;

    public int AiTimeoutSeconds { get; set; } = 8;

    /// <summary>AI 不可用时的本地兜底文案，{name} 会替换成学生姓名。</summary>
    public string DefaultBlessing { get; set; } = "祝{name}同学生日快乐，今日运势大吉！";

    /// <summary>上次从哪个文件导入了 AI 配置（仅用于设置页显示）。</summary>
    public string AiImportedFrom { get; set; } = "";

    // ── 特效 ──────────────────────────────────────────────────────────────
    /// <summary>
    /// 生日特效总开关。关闭后任何特效都不播，只显示祝福文字卡片——
    /// 遇到上课、考试、重要活动等不适合放特效的场合，一键静音。
    /// </summary>
    public bool EffectsEnabled { get; set; } = true;

    /// <summary>特效模式：全屏炸屏 / 轻量蛋糕雨 / 关闭所有特效。</summary>
    public EffectMode EffectMode { get; set; } = EffectMode.Fireworks;

    /// <summary>全屏炸屏时长，只支持 5 / 8 / 10 秒，默认 8。</summary>
    public int FireworksDurationSeconds { get; set; } = 8;

    /// <summary>全屏炸屏文字字体（系统字体名）。默认微软雅黑，留空同样回退微软雅黑。</summary>
    public string EffectFontFamily { get; set; } = "Microsoft YaHei";

    /// <summary>
    /// 星座幸运色背景：按寿星星座每天从免费运势接口取 luckyColor，
    /// 用作全屏径向渐变的中心色。关闭后回到默认金色 + 深空黑。
    /// </summary>
    public bool ZodiacThemeEnabled { get; set; } = true;

    /// <summary>旧版（v1.2.2 及更早）的蛋糕雨开关，保留用于配置迁移与向后兼容。</summary>
    public bool CakeRainEnabled { get; set; } = true;

    public int CakeRainDurationSeconds { get; set; } = 5;

    /// <summary>蛋糕雨帧率，只支持 30 / 60 / 120，默认 60。</summary>
    public int CakeRainFps { get; set; } = 60;

    /// <summary>
    /// 性能吃紧时自动降频 / 关闭特效：播放前检测系统可用内存，
    /// 低于 300MB 直接跳过蛋糕雨（只显示祝福文字），300–600MB 自动降到 30fps。
    /// </summary>
    public bool AutoDowngradeOnLowMemory { get; set; } = true;

    [JsonIgnore]
    public bool IsAiConfigured =>
        AiEnabled
        && !string.IsNullOrWhiteSpace(AiApiKey)
        && !string.IsNullOrWhiteSpace(AiBaseUrl)
        && !string.IsNullOrWhiteSpace(AiModel);

    public TimeSpan GetTriggerTime()
        => TimeUtil.TryParseTimeOfDay(TriggerTime, out var value)
            ? value
            : new TimeSpan(8, 0, 0);

    public void Normalize()
    {
        TriggerTime = TimeUtil.TryParseTimeOfDay(TriggerTime, out var trigger)
            ? TimeUtil.Format(trigger)
            : "08:00";

        if (string.IsNullOrWhiteSpace(DataFileName))
        {
            DataFileName = "birthday.json";
        }
        else
        {
            var name = DataFileName.Trim().Trim('"');
            if (Path.IsPathRooted(name))
            {
                name = Path.GetFileName(name);
            }

            DataFileName = name;
        }

        if (string.IsNullOrWhiteSpace(DefaultBlessing))
        {
            DefaultBlessing = "祝{name}同学生日快乐，今日运势大吉！";
        }
        else
        {
            DefaultBlessing = DefaultBlessing.Trim();
        }

        CakeRainDurationSeconds = Math.Clamp(CakeRainDurationSeconds, 3, 10);
        FireworksDurationSeconds = NormalizeFireworksDuration(FireworksDurationSeconds);
        EffectFontFamily = NormalizeFontFamily(EffectFontFamily);
        CakeRainFps = PerformanceGuard.NormalizeFps(CakeRainFps);
        AiTimeoutSeconds = Math.Clamp(AiTimeoutSeconds, 3, 20);
        AiMaxTokens = AiMaxTokens <= 0 ? 0 : Math.Clamp(AiMaxTokens, 64, 8192);
        MakeUpMaxDays = Math.Clamp(MakeUpMaxDays, 1, 60);

        // LastRunDate 是补发区间的锚点：格式非法就清空，避免回溯到奇怪的日期。
        LastRunDate = DateOnly.TryParseExact(
            (LastRunDate ?? "").Trim(),
            "yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None,
            out var lastRun)
            ? lastRun.ToString("yyyy-MM-dd")
            : "";

        AiApiKey = (AiApiKey ?? string.Empty).Trim();
        AiBaseUrl = AiProviderPresets.NormalizeBaseUrl(AiBaseUrl);
        AiModel = AiProviderPresets.NormalizeModelName(AiModel);
        AiImportedFrom = (AiImportedFrom ?? string.Empty).Trim();
    }

    private static int NormalizeFireworksDuration(int seconds) => seconds switch
    {
        5 or 10 => seconds,
        _ => 8,
    };

    private static string NormalizeFontFamily(string? name)
    {
        var value = (name ?? string.Empty).Trim();
        return value.Length == 0 ? "Microsoft YaHei" : value;
    }

    public static BirthdayPlusSettings Load(string configFolder)
    {
        var settings = new BirthdayPlusSettings();
        var created = false;

        try
        {
            Directory.CreateDirectory(configFolder);
            var path = Path.Combine(configFolder, FileName);
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path, Encoding.UTF8);
                settings = JsonSerializer.Deserialize<BirthdayPlusSettings>(json, JsonOptions)
                           ?? new BirthdayPlusSettings();

                // v1.2.2 及更早只有 CakeRainEnabled，没有特效模式：升级时保持原有观感，
                // 不要因为默认值突然给老用户的教室大屏来一场全屏炸屏。
                if (!json.Contains("\"EffectMode\"", StringComparison.OrdinalIgnoreCase))
                {
                    settings.EffectMode = settings.CakeRainEnabled ? EffectMode.CakeRain : EffectMode.None;
                    settings.EffectsEnabled = settings.CakeRainEnabled;
                }
            }
            else
            {
                created = true;
            }
        }
        catch (Exception ex)
        {
            PluginLog.Error("读取 settings.json 失败，使用默认配置", ex);
            settings = new BirthdayPlusSettings();
        }

        // 首次安装 / Key 为空时，自动复用 QQ 调课同步插件的 AI 配置（同目录兄弟插件）。
        var imported = false;
        if (string.IsNullOrWhiteSpace(settings.AiApiKey))
        {
            imported = settings.TryImportFromQqPlugin(configFolder);
        }

        settings.Normalize();

        if (created || imported)
        {
            settings.TrySave(configFolder);
        }

        PluginLog.Info(
            $"配置载入：启用={settings.Enabled} 触发={settings.TriggerTime} " +
            $"名单={settings.DataFileName} AI={(settings.IsAiConfigured ? "已配置" : "未配置")} " +
            $"蛋糕雨={settings.CakeRainEnabled}/{settings.CakeRainDurationSeconds}s " +
            $"自动导入AI={(imported ? "是" : "否")}");

        return settings;
    }

    public bool TrySave(string configFolder)
    {
        try
        {
            Directory.CreateDirectory(configFolder);
            var path = Path.Combine(configFolder, FileName);
            var tmp = path + ".tmp";
            var json = JsonSerializer.Serialize(this, JsonOptions);
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            File.Move(tmp, path, true);
            return true;
        }
        catch (Exception ex)
        {
            PluginLog.Error("写入 settings.json 失败", ex);
            return false;
        }
    }

    /// <summary>从 QQ 调课同步插件（qq.classsync）导入 AI 配置。只读本地文件，不联网，失败返回 false。</summary>
    public bool TryImportFromQqPlugin(string configFolder)
        => ApplyImportedConfig(AiConfigImporter.FromQqPlugin(configFolder));

    /// <summary>从 AIIsland（ClassIsland.AISmartClass）导入 AI 配置（endpoint / apiKey / model）。</summary>
    public bool TryImportFromAiIsland(string configFolder)
        => ApplyImportedConfig(AiConfigImporter.FromAiIsland(configFolder));

    private bool ApplyImportedConfig(ImportedAiConfig? config)
    {
        if (config is null || string.IsNullOrWhiteSpace(config.ApiKey))
        {
            return false;
        }

        AiApiKey = config.ApiKey.Trim();
        if (!string.IsNullOrWhiteSpace(config.BaseUrl))
        {
            AiBaseUrl = config.BaseUrl.Trim();
        }

        if (!string.IsNullOrWhiteSpace(config.Model))
        {
            AiModel = config.Model.Trim();
        }

        AiImportedFrom = config.SourcePath;
        PluginLog.Info("已从 " + config.SourceName + " 导入 AI 配置（Key 不写日志）");
        return true;
    }
}
