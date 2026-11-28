using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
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

    /// <summary>没有寿星时隐藏组件。默认 false：显示极简的「今日无生日」，方便点击预览。</summary>
    public bool HideWhenNoBirthday { get; set; }

    /// <summary>名单文件名，相对插件配置目录。支持 .json / .csv。</summary>
    public string DataFileName { get; set; } = "birthday.json";

    // ── AI ────────────────────────────────────────────────────────────────
    public bool AiEnabled { get; set; } = true;
    public string AiApiKey { get; set; } = "";
    public string AiBaseUrl { get; set; } = "";
    public string AiModel { get; set; } = "";
    public int AiTimeoutSeconds { get; set; } = 8;

    /// <summary>AI 不可用时的本地兜底文案，{name} 会替换成学生姓名。</summary>
    public string DefaultBlessing { get; set; } = "祝{name}同学生日快乐，今日运势大吉！";

    /// <summary>上次从哪个文件导入了 AI 配置（仅用于设置页显示）。</summary>
    public string AiImportedFrom { get; set; } = "";

    // ── 特效 ──────────────────────────────────────────────────────────────
    public bool CakeRainEnabled { get; set; } = true;
    public int CakeRainDurationSeconds { get; set; } = 5;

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
        AiTimeoutSeconds = Math.Clamp(AiTimeoutSeconds, 3, 20);

        AiApiKey = (AiApiKey ?? string.Empty).Trim();
        AiBaseUrl = AiProviderPresets.NormalizeBaseUrl(AiBaseUrl);
        AiModel = AiProviderPresets.NormalizeModelName(AiModel);
        AiImportedFrom = (AiImportedFrom ?? string.Empty).Trim();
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

    /// <summary>
    /// 从同级的 qq.classsync 插件配置里读取 AiApiKey / AiBaseUrl / AiModel。
    /// 只读本地文件，不联网；失败返回 false，不抛异常。
    /// </summary>
    public bool TryImportFromQqPlugin(string configFolder)
    {
        try
        {
            var source = FindQqSettings(configFolder);
            if (source is null)
            {
                return false;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(source, Encoding.UTF8));
            var key = ReadString(document.RootElement, "AiApiKey");
            if (string.IsNullOrWhiteSpace(key))
            {
                return false;
            }

            AiApiKey = key.Trim();
            var baseUrl = ReadString(document.RootElement, "AiBaseUrl");
            var model = ReadString(document.RootElement, "AiModel");
            if (!string.IsNullOrWhiteSpace(baseUrl))
            {
                AiBaseUrl = baseUrl.Trim();
            }

            if (!string.IsNullOrWhiteSpace(model))
            {
                AiModel = model.Trim();
            }

            AiImportedFrom = source;
            PluginLog.Info("已从 QQ 调课同步插件导入 AI 配置（Key 不写日志）");
            return true;
        }
        catch (Exception ex)
        {
            PluginLog.Warn("导入 QQ 调课插件 AI 配置失败：" + ex.GetType().Name);
            return false;
        }
    }

    private static string? FindQqSettings(string configFolder)
    {
        try
        {
            var parent = Directory.GetParent(configFolder)?.FullName;
            if (string.IsNullOrWhiteSpace(parent))
            {
                return null;
            }

            foreach (var id in new[] { "qq.classsync", "QqClassSync" })
            {
                var path = Path.Combine(parent, id, "Settings.json");
                if (File.Exists(path))
                {
                    return path;
                }
            }
        }
        catch
        {
            // ignored
        }

        return null;
    }

    private static string ReadString(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return "";
        }

        foreach (var property in root.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.String)
            {
                return property.Value.GetString() ?? "";
            }
        }

        return "";
    }
}
