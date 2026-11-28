using System.Text;
using System.Text.Json;

namespace BirthdayPlus.Services;

/// <summary>从其他插件配置里读取到的 AI 参数（BaseUrl / Key / Model）。</summary>
public sealed record ImportedAiConfig(string BaseUrl, string ApiKey, string Model, string SourceName, string SourcePath);

/// <summary>
/// 一键复用本机其他 ClassIsland 插件已配置好的 AI 接口参数（OpenAI 兼容）。
/// 只读兄弟插件的配置 JSON，绝不联网、绝不把 Key 写进日志；任何失败返回 null，不抛异常。
/// </summary>
public static class AiConfigImporter
{
    /// <summary>QQ 调课同步插件（qq.classsync）：Settings.json，字段 AiApiKey / AiBaseUrl / AiModel。</summary>
    public static ImportedAiConfig? FromQqPlugin(string configFolder)
        => Import(
            configFolder,
            pluginIds: new[] { "qq.classsync", "QqClassSync" },
            fileNames: new[] { "Settings.json", "settings.json" },
            sourceName: "QQ 调课同步插件",
            baseUrlKeys: new[] { "AiBaseUrl", "BaseUrl", "Endpoint", "endpoint", "apiBase", "baseUrl" },
            apiKeyKeys: new[] { "AiApiKey", "ApiKey", "apiKey", "Key" },
            modelKeys: new[] { "AiModel", "Model", "model", "modelName" });

    /// <summary>AIIsland（ClassIsland.AISmartClass）：aisettings.json，字段 endpoint / apiKey / model。</summary>
    public static ImportedAiConfig? FromAiIsland(string configFolder)
        => Import(
            configFolder,
            pluginIds: new[] { "ClassIsland.AISmartClass" },
            fileNames: new[] { "aisettings.json", "settings.json", "Settings.json" },
            sourceName: "AIIsland",
            baseUrlKeys: new[] { "endpoint", "baseUrl", "AiBaseUrl", "BaseUrl", "apiBase" },
            apiKeyKeys: new[] { "apiKey", "AiApiKey", "ApiKey", "key", "token" },
            modelKeys: new[] { "model", "AiModel", "Model", "modelName" });

    private static ImportedAiConfig? Import(
        string configFolder,
        string[] pluginIds,
        string[] fileNames,
        string sourceName,
        string[] baseUrlKeys,
        string[] apiKeyKeys,
        string[] modelKeys)
    {
        try
        {
            var path = FindConfig(configFolder, pluginIds, fileNames);
            if (path is null)
            {
                return null;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
            var root = document.RootElement;

            var apiKey = ReadFirstString(root, apiKeyKeys);
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                return null;
            }

            var baseUrl = ReadFirstString(root, baseUrlKeys);
            var model = ReadFirstString(root, modelKeys);

            return new ImportedAiConfig(baseUrl.Trim(), apiKey.Trim(), model.Trim(), sourceName, path);
        }
        catch (Exception ex)
        {
            PluginLog.Warn($"从{sourceName}导入 AI 配置失败：" + ex.GetType().Name);
            return null;
        }
    }

    /// <summary>configFolder 形如 .../Config/Plugins/mutton.birthdayplus，兄弟插件在同级目录。</summary>
    private static string? FindConfig(string configFolder, string[] pluginIds, string[] fileNames)
    {
        try
        {
            var parent = Directory.GetParent(configFolder)?.FullName;
            if (string.IsNullOrWhiteSpace(parent))
            {
                return null;
            }

            foreach (var pluginId in pluginIds)
            {
                foreach (var fileName in fileNames)
                {
                    var path = Path.Combine(parent, pluginId, fileName);
                    if (File.Exists(path))
                    {
                        return path;
                    }
                }
            }
        }
        catch
        {
            // ignored
        }

        return null;
    }

    /// <summary>大小写不敏感地按候选名顺序找第一个非空字符串字段。</summary>
    private static string ReadFirstString(JsonElement root, string[] names)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return "";
        }

        foreach (var name in names)
        {
            foreach (var property in root.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)
                    && property.Value.ValueKind == JsonValueKind.String)
                {
                    return property.Value.GetString() ?? "";
                }
            }
        }

        return "";
    }
}
