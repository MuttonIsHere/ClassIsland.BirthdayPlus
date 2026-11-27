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
