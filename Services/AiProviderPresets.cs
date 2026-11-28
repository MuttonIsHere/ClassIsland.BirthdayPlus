namespace BirthdayPlus.Services;

/// <summary>
/// AI 服务商预设（复用 QQ 调课同步插件的内置通讯录）。只描述 Base URL + 推荐模型，不含任何 Key。
/// </summary>
public sealed record AiProviderPreset(string Name, string BaseUrl, string Model, string Note = "")
{
    public bool IsCustom => string.IsNullOrEmpty(BaseUrl) && string.IsNullOrEmpty(Model);

    public override string ToString() => Name;
}

public static class AiProviderPresets
{
    public static AiProviderPreset Custom { get; } = new(
        "自定义 (Custom)",
        string.Empty,
        string.Empty,
        "手动填写 Base URL 与模型名称");

    public static IReadOnlyList<AiProviderPreset> All { get; } =
    [
        new("DeepSeek", "https://api.deepseek.com/v1", "deepseek-chat", "Key 需为 DeepSeek 的 Key"),
        new("智谱 GLM", "https://open.bigmodel.cn/api/paas/v4", "glm-4", "Key 需为智谱开放平台的 Key"),
        new("Kimi (Moonshot)", "https://api.moonshot.cn/v1", "moonshot-v1-8k", "Key 需为 Moonshot 的 Key"),
        new("通义千问", "https://dashscope.aliyuncs.com/compatible-mode/v1", "qwen-plus", "Key 需为阿里云百炼的 Key"),
        new("豆包（火山方舟）", "https://ark.cn-beijing.volces.com/api/v3", string.Empty, "模型填控制台的「接入点 ID」（ep-…）"),
        new("OpenAI", "https://api.openai.com/v1", "gpt-4o-mini", "Key 需为 OpenAI 的 Key"),
        new("硅基流动 SiliconFlow", "https://api.siliconflow.cn/v1", "Qwen/Qwen2.5-7B-Instruct", "Key 需为 SiliconFlow 的 Key"),
        new("OpenRouter", "https://openrouter.ai/api/v1", "openai/gpt-4o-mini", "Key 需为 OpenRouter 的 Key"),
        Custom
    ];

    public static string NormalizeBaseUrl(string? url)
    {
        var value = (url ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return string.Empty;
        }

        if (!value.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            value = "https://" + value;
        }

        return value.TrimEnd('/');
    }

    /// <summary>
    /// 智能拼接 chat/completions 地址：
    ///   · Base URL 已经是完整 .../chat/completions 时原样使用，绝不重复追加；
    ///   · 末尾多余的 / 先 TrimEnd('/')；
    ///   · 有 query / fragment 时把后缀插在它们前面。
    /// </summary>
    public static string BuildChatCompletionsUrl(string? baseUrl)
    {
        var normalized = NormalizeBaseUrl(baseUrl);
        if (normalized.Length == 0)
        {
            return string.Empty;
        }

        var cutIndex = normalized.IndexOfAny(new[] { '?', '#' });
        var head = cutIndex >= 0 ? normalized[..cutIndex] : normalized;
        var tail = cutIndex >= 0 ? normalized[cutIndex..] : string.Empty;
        head = head.TrimEnd('/');

        return head.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
            ? head + tail
            : head + "/chat/completions" + tail;
    }

    /// <summary>
    /// 模型 ID 统一 Trim。含 '/' 的路由型 ID（SiliconFlow 的 Qwen/Qwen2.5-7B-Instruct、
    /// OpenRouter 的 vendor/model 等）大小写敏感，只去首尾空格、绝不转小写；
    /// 其余模型 ID 强制小写，兼容智谱等对大小写敏感的服务商。
    /// </summary>
    public static string NormalizeModelName(string? model)
    {
        var value = (model ?? string.Empty).Trim();
        return value.Contains('/') ? value : value.ToLowerInvariant();
    }

    public static AiProviderPreset? Match(string? baseUrl)
    {
        var normalized = NormalizeBaseUrl(baseUrl);
        if (normalized.Length == 0)
        {
            return null;
        }

        return All.FirstOrDefault(preset =>
            !preset.IsCustom
            && string.Equals(NormalizeBaseUrl(preset.BaseUrl), normalized, StringComparison.OrdinalIgnoreCase));
    }
}
