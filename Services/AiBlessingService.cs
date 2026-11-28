using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BirthdayPlus.Models;
using BirthdayPlus.Settings;

namespace BirthdayPlus.Services;

public sealed record BlessingResult(BirthdayWish Wish, bool UsedAi, string? Error);

/// <summary>
/// 生日祝福生成器：任意 OpenAI 兼容接口（DeepSeek / 智谱 GLM / Kimi / 通义 / 豆包 / OpenAI …）。
/// 红线：
///   · 8 秒级超时，任何失败都回退本地文案，不弹窗、不抛异常到宿主；
///   · 日志不打印 API Key，也不打印模型返回原文；
///   · 输出强制清洗并截断到 30 个字符以内。
/// </summary>
public sealed class AiBlessingService
{
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    private const string SystemPrompt = """
        你是班级大屏的生日彩蛋文案生成器。根据学生姓名和性格标签，写一句 30 个汉字以内的中文生日祝福。
        风格：游戏「属性面板」+ 轻毒鸡汤，具体、有梗、不低俗、不冒犯。
        规则：
        1. 必须以「姓名生日快乐！」开头，姓名用学生本人的名字；
        2. 后面接 1-2 个夸张的属性加成，把性格标签变成游戏 buff（例如「篮球命中率+50%」「数学题护甲+100%」「迟到豁免+1」）；
        3. 只输出这一句祝福本身，不要引号、不要换行、不要解释、不要 Markdown、不要表情符号；
        4. 总长度不超过 30 个汉字（含标点和符号）。
        示例：张三生日快乐！篮球命中率+50%，数学题护甲+100%
        """;

    private readonly BirthdayPlusSettings _settings;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public AiBlessingService(BirthdayPlusSettings settings)
    {
        _settings = settings;
    }

    public bool IsConfigured => _settings.IsAiConfigured;

    public string BuildFallback(string name)
    {
        var template = string.IsNullOrWhiteSpace(_settings.DefaultBlessing)
            ? "祝{name}同学生日快乐，今日运势大吉！"
            : _settings.DefaultBlessing;

        var text = template
            .Replace("{name}", name)
            .Replace("｛name｝", name)
            .Replace("{姓名}", name)
            .Trim();

        if (!text.Contains(name, StringComparison.Ordinal))
        {
            text = $"祝{name}：{text}";
        }

        return Truncate(text, 30);
    }

    public async Task<IReadOnlyList<BirthdayWish>> GenerateForStudentsAsync(
        IReadOnlyList<BirthdayStudent> students,
        CancellationToken cancellationToken)
    {
        var wishes = new List<BirthdayWish>();
        foreach (var student in students.Take(3))
        {
            var result = await GenerateAsync(student, cancellationToken);
            wishes.Add(result.Wish);
        }

        return wishes;
    }

    public async Task<BlessingResult> GenerateAsync(BirthdayStudent student, CancellationToken cancellationToken)
    {
        var fallbackText = BuildFallback(student.Name);
        var fallback = new BirthdayWish { Name = student.Name, Text = fallbackText, FromAi = false };

        if (!IsConfigured)
        {
            return new BlessingResult(fallback, false, "AI 未配置");
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(_settings.AiTimeoutSeconds, 3, 20)));

            var endpoint = AiProviderPresets.BuildChatCompletionsUrl(_settings.AiBaseUrl);
            if (endpoint.Length == 0)
            {
                PluginLog.Warn("AI 祝福失败：Base URL 为空，回退本地文案");
                return new BlessingResult(fallback, false, "Base URL 为空");
            }

            var payload = new Dictionary<string, object?>
            {
                ["model"] = AiProviderPresets.NormalizeModelName(_settings.AiModel),
                ["temperature"] = 1.15,
                ["max_tokens"] = 120,
                ["messages"] = new object[]
                {
                    new { role = "system", content = SystemPrompt },
                    new { role = "user", content = BuildUserPrompt(student) },
                },
            };

            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.AiApiKey.Trim());
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var response = await Http.SendAsync(
                request,
                HttpCompletionOption.ResponseContentRead,
                timeout.Token);

            if (!response.IsSuccessStatusCode)
            {
                var reason = (int)response.StatusCode switch
                {
                    401 or 403 => "鉴权失败（HTTP " + (int)response.StatusCode + "）",
                    404 => "接口地址不存在（HTTP 404）",
                    429 => "请求被限流（HTTP 429）",
                    _ => "HTTP " + (int)response.StatusCode,
                };
                PluginLog.Warn("AI 祝福失败：" + reason + "，回退本地文案");
                return new BlessingResult(fallback, false, reason);
            }

            var body = await response.Content.ReadAsStringAsync(timeout.Token);
            var content = ExtractContent(body);
            if (string.IsNullOrWhiteSpace(content))
            {
                PluginLog.Warn("AI 祝福失败：返回内容为空，回退本地文案");
                return new BlessingResult(fallback, false, "返回内容为空");
            }

            var text = Sanitize(content, student.Name);
            if (text.Length == 0)
            {
                return new BlessingResult(fallback, false, "返回内容无法识别");
            }

            PluginLog.Info($"AI 祝福生成成功（{text.Length} 字）");
            return new BlessingResult(
                new BirthdayWish { Name = student.Name, Text = text, FromAi = true },
                true,
                null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            PluginLog.Warn("AI 祝福失败：请求超时，回退本地文案");
            return new BlessingResult(fallback, false, "请求超时");
        }
        catch (HttpRequestException)
        {
            PluginLog.Warn("AI 祝福失败：网络错误，回退本地文案");
            return new BlessingResult(fallback, false, "网络错误");
        }
        catch (Exception ex)
        {
            PluginLog.Warn("AI 祝福失败：" + ex.GetType().Name + "，回退本地文案");
            return new BlessingResult(fallback, false, "调用异常：" + ex.GetType().Name);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>设置页「测试 AI 祝福」用。</summary>
    public Task<BlessingResult> TestAsync(CancellationToken cancellationToken)
    {
        var student = new BirthdayStudent
        {
            Name = "测试同学",
            Birthday = DateTime.Today.ToString("MM-dd"),
            Tags = new[] { "喜欢打篮球", "数学课代表" },
        };
        return GenerateAsync(student, cancellationToken);
    }

    private static string BuildUserPrompt(BirthdayStudent student)
    {
        var tags = student.Tags.Length == 0 ? "（没有标签，自由发挥）" : string.Join("、", student.Tags);
        return $"姓名：{student.Name}\n性格标签：{tags}\n今天日期：{DateTime.Today:M月d日}";
    }

    private static string Sanitize(string raw, string name)
    {
        var text = raw
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Replace("**", string.Empty)
            .Trim()
            .Trim('"', '\'', '“', '”', '‘', '’', '「', '」', '『', '』', '`', ' ');

        text = Regex.Replace(text, @"^(祝福语|生日祝福|文案|答案)\s*[:：]\s*", string.Empty);
        text = Regex.Replace(text, @"\s+", " ").Trim();

        if (text.Length == 0)
        {
            return string.Empty;
        }

        if (!text.Contains(name, StringComparison.Ordinal))
        {
            text = $"祝{name}：{text}";
        }

        return Truncate(text, 30);
    }

    private static string ExtractContent(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;

            if (root.TryGetProperty("choices", out var choices)
                && choices.ValueKind == JsonValueKind.Array)
            {
                foreach (var choice in choices.EnumerateArray())
                {
                    if (choice.TryGetProperty("message", out var message)
                        && message.TryGetProperty("content", out var content))
                    {
                        var text = ReadContent(content);
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            return text;
                        }
                    }

                    if (choice.TryGetProperty("text", out var legacyText)
                        && legacyText.ValueKind == JsonValueKind.String)
                    {
                        return legacyText.GetString() ?? "";
                    }
                }
            }

            if (root.TryGetProperty("output_text", out var outputText)
                && outputText.ValueKind == JsonValueKind.String)
            {
                return outputText.GetString() ?? "";
            }
        }
        catch
        {
            // ignored
        }

        return "";
    }

    private static string ReadContent(JsonElement content)
    {
        if (content.ValueKind == JsonValueKind.String)
        {
            return content.GetString() ?? "";
        }

        if (content.ValueKind != JsonValueKind.Array)
        {
            return "";
        }

        var builder = new StringBuilder();
        foreach (var part in content.EnumerateArray())
        {
            if (part.ValueKind == JsonValueKind.String)
            {
                builder.Append(part.GetString());
            }
            else if (part.ValueKind == JsonValueKind.Object
                     && part.TryGetProperty("text", out var text)
                     && text.ValueKind == JsonValueKind.String)
            {
                builder.Append(text.GetString());
            }
        }

        return builder.ToString();
    }

    /// <summary>按文本元素截断，避免把 emoji 的代理对切成半个字符。</summary>
    private static string Truncate(string text, int maxTextElements)
    {
        var info = new StringInfo(text);
        if (info.LengthInTextElements <= maxTextElements)
        {
            return text;
        }

        return info.SubstringByTextElements(0, Math.Max(1, maxTextElements - 1)) + "…";
    }
}
