using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BirthdayPlus.Models;
using BirthdayPlus.Settings;

namespace BirthdayPlus.Services;

public sealed record BlessingResult(BirthdayWish Wish, bool UsedAi, string? Error);

/// <summary>单次请求的结果：Ok=false 表示 HTTP/参数错误；ReasoningOnly 表示正文为空但存在思考内容。</summary>
internal sealed record ChatReply(bool Ok, string Content, bool ReasoningOnly, string? Error);

/// <summary>
/// 生日祝福生成器：任意 OpenAI 兼容接口（DeepSeek / 智谱 GLM / Kimi / 通义 / 豆包 / OpenAI …）。
/// 红线：
///   · 请求体保持最标准的 OpenAI Chat Completions 结构，只带 5 个通用字段；
///   · 推理模型把 token 全花在 reasoning_content 上时，先从思考内容里挖答案，再自动重试一次；
///   · 任何失败都回退本地文案，不弹窗、不抛异常到宿主；日志不打印 Key。
/// </summary>
public sealed class AiBlessingService
{
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>
    /// 0.9 同时落在 OpenAI 的 [0,2] 与智谱 GLM 的 [0,1] 合法区间内。
    /// 旧代码写死 1.15，OpenAI / DeepSeek 能接受，但智谱会直接拒绝：
    /// HTTP 400 / code 1210「temperature参数非法：限制数值范围[0,1]」。
    /// </summary>
    private const double Temperature = 0.9;

    /// <summary>推理模型重试时至少给到 2048 token，避免思考链又把预算吃光。</summary>
    private const int RetryMinTokens = 2048;

    private const string ForceAnswerPrompt = "直接输出最终祝福本身，不要输出任何思考过程、推理步骤或解释。";

    private const string SystemPrompt = """
        你是班级大屏的生日彩蛋文案生成器。请结合该同学的偶像（如：周杰伦）、个性签名和未来寄语，
        生成一段极具网感、幽默且热血的「专属生日属性面板」。
        规则：
        1. 必须以「姓名生日快乐！」开头，姓名用学生本人的名字；
        2. 把偶像、签名、寄语转成夸张的游戏属性加成，例如「杰伦同款buff：唱歌命中率+100%」「未来首富预兆+1」；
        3. 标着「（未填写）」的项不要编造，改用性格标签发挥；
        4. 只输出这一句祝福本身，不要引号、不要换行、不要解释、不要 Markdown、不要表情符号；
        5. 总长度不超过 30 个汉字（含标点和符号）。
        示例：张三生日快乐！杰伦buff加持，唱歌命中率+100%，未来首富预兆+1
        """;

    private readonly BirthdayPlusSettings _settings;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public AiBlessingService(BirthdayPlusSettings settings)
    {
        _settings = settings;
    }

    public bool IsConfigured => _settings.IsAiConfigured;

    /// <summary>
    /// 用户配置的 max_tokens：0 表示不传该参数，交给模型自行决定；
    /// 其余按 64–8192 收敛。旧版 settings.json 缺该字段时，属性初始值就是 1024。
    /// </summary>
    private int EffectiveMaxTokens
    {
        get
        {
            var value = _settings.AiMaxTokens;
            if (value <= 0)
            {
                return 0;
            }

            return Math.Clamp(value, 64, 8192);
        }
    }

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

            var maxTokens = EffectiveMaxTokens;

            // 第一次：按用户配置（默认 1024；设 0 则不传 max_tokens）。
            var first = await SendChatAsync(
                endpoint,
                BuildPayload(student, maxTokens, forceAnswer: false),
                timeout.Token);

            if (!first.Ok)
            {
                PluginLog.Warn("AI 祝福失败：" + first.Error + "｜POST " + endpoint);
                return new BlessingResult(fallback, false, first.Error ?? "请求失败");
            }

            var content = first.Content;

            // 推理模型兜底：正文为空、只有思考内容时，加大 max_tokens 并强制「只输出答案」重试一次。
            if (string.IsNullOrWhiteSpace(content) && first.ReasoningOnly)
            {
                var retryTokens = maxTokens <= 0 ? 0 : Math.Max(maxTokens * 2, RetryMinTokens);
                PluginLog.Info(
                    "模型只返回了思考内容，自动重试一次（max_tokens=" +
                    (retryTokens <= 0 ? "不传" : retryTokens.ToString()) + "）");

                using var retryTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                retryTimeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(_settings.AiTimeoutSeconds, 3, 20)));

                var retry = await SendChatAsync(
                    endpoint,
                    BuildPayload(student, retryTokens, forceAnswer: true),
                    retryTimeout.Token);

                if (!retry.Ok)
                {
                    PluginLog.Warn("AI 祝福重试失败：" + retry.Error + "｜POST " + endpoint);
                    return new BlessingResult(fallback, false, retry.Error ?? "请求失败");
                }

                if (!string.IsNullOrWhiteSpace(retry.Content))
                {
                    content = retry.Content;
                    PluginLog.Info("推理模型重试成功：已拿到最终祝福");
                }
            }

            if (string.IsNullOrWhiteSpace(content))
            {
                var reason = first.ReasoningOnly
                    ? "模型只返回了思考内容（建议调大 max_tokens 或换用非推理模型）"
                    : "返回内容为空";
                PluginLog.Warn("AI 祝福失败：" + reason + "，回退本地文案");
                return new BlessingResult(fallback, false, reason);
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
        catch (HttpRequestException ex)
        {
            var hint = (ex.InnerException?.Message ?? ex.Message).Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (hint.Length > 160)
            {
                hint = hint[..160] + "…";
            }

            PluginLog.Warn("AI 祝福失败：网络错误（" + hint + "），回退本地文案");
            return new BlessingResult(fallback, false, "网络错误：" + hint);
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
            Signature = "不努力就去搬砖",
            Idol = "周杰伦",
            FutureMessage = "希望考上理想高中",
        };
        return GenerateAsync(student, cancellationToken);
    }

    /// <summary>
    /// 最标准的 OpenAI Chat Completions 结构：model / messages / temperature /
    /// max_tokens（可选）/ stream。forceAnswer=true 时追加一条 system 提示压制思考过程。
    /// </summary>
    private object BuildPayload(BirthdayStudent student, int maxTokens, bool forceAnswer)
    {
        var messages = new List<object>
        {
            new { role = "system", content = SystemPrompt },
            new { role = "user", content = BuildUserPrompt(student) },
        };

        if (forceAnswer)
        {
            messages.Add(new { role = "system", content = ForceAnswerPrompt });
        }

        var model = AiProviderPresets.NormalizeModelName(_settings.AiModel);

        return maxTokens > 0
            ? new
            {
                model,
                messages,
                temperature = Temperature,
                max_tokens = maxTokens,
                stream = false,
            }
            : new
            {
                model,
                messages,
                temperature = Temperature,
                stream = false,
            };
    }

    private async Task<ChatReply> SendChatAsync(string endpoint, object payload, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.AiApiKey.Trim());
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await Http.SendAsync(
            request,
            HttpCompletionOption.ResponseContentRead,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var errorBody = await TryReadBodyAsync(response, cancellationToken);
            var detail = ExtractErrorMessage(errorBody);
            var suffix = string.IsNullOrWhiteSpace(detail) ? "" : "：" + detail;
            var reason = (int)response.StatusCode switch
            {
                400 => "请求参数被拒绝（HTTP 400）" + suffix,
                401 or 403 => "鉴权失败（HTTP " + (int)response.StatusCode + "）" + suffix,
                404 => "接口地址不存在（HTTP 404）",
                429 => "请求被限流（HTTP 429）",
                _ => "HTTP " + (int)response.StatusCode + suffix,
            };
            return new ChatReply(false, "", false, reason);
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        var content = ExtractContent(body);
        if (!string.IsNullOrWhiteSpace(content))
        {
            return new ChatReply(true, content, false, null);
        }

        // 正文为空：推理模型往往已经把答案写在 reasoning_content 里，先直接挖出来，省一次请求。
        var reasoning = ExtractReasoning(body);
        if (!string.IsNullOrWhiteSpace(reasoning))
        {
            var mined = TryMineAnswerFromReasoning(reasoning);
            if (!string.IsNullOrWhiteSpace(mined))
            {
                PluginLog.Info("模型正文为空，已从 reasoning_content 中提取最终祝福");
                return new ChatReply(true, mined, true, null);
            }

            return new ChatReply(true, "", true, null);
        }

        return new ChatReply(true, "", false, null);
    }

    /// <summary>
    /// 把这位同学的全部资料交给模型：姓名、年龄、爱好、担、签名、寄语。
    /// 「（未填写）」是给模型的明确信号 —— 空项不要编造，改用别项发挥。
    /// </summary>
    private static string BuildUserPrompt(BirthdayStudent student)
    {
        var tags = student.Tags.Length == 0 ? "（未填写）" : string.Join("、", student.Tags);
        var age = student.AgeAt(DateOnly.FromDateTime(DateTime.Today));
        var ageText = age is int value ? $"{value} 岁" : "（未填写）";
        var idol = string.IsNullOrWhiteSpace(student.Idol) ? "（未填写）" : student.Idol.Trim();
        var signature = string.IsNullOrWhiteSpace(student.Signature) ? "（未填写）" : student.Signature.Trim();
        var future = string.IsNullOrWhiteSpace(student.FutureMessage) ? "（未填写）" : student.FutureMessage.Trim();

        var builder = new StringBuilder();
        builder.AppendLine("姓名：" + student.Name);
        builder.AppendLine("年龄：" + ageText);
        builder.AppendLine("性格标签：" + tags);
        builder.AppendLine("偶像/担：" + idol);
        builder.AppendLine("个性签名：" + signature);
        builder.AppendLine("未来寄语：" + future);
        builder.Append("今天日期：" + DateTime.Today.ToString("M月d日"));
        if (age is not null)
        {
            builder.Append("，今天是他的生日，请结合年龄生成属性面板。");
        }

        return builder.ToString();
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

    private static async Task<string> TryReadBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            return body.Length > 4000 ? body[..4000] : body;
        }
        catch
        {
            return "";
        }
    }

    /// <summary>从 OpenAI / 智谱的错误响应里提取可读原因（error.message），不含 Key。</summary>
    private static string ExtractErrorMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return "";
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;

            if (root.TryGetProperty("error", out var error))
            {
                if (error.ValueKind == JsonValueKind.Object
                    && error.TryGetProperty("message", out var message)
                    && message.ValueKind == JsonValueKind.String)
                {
                    return ShortenDetail(message.GetString());
                }

                if (error.ValueKind == JsonValueKind.String)
                {
                    return ShortenDetail(error.GetString());
                }
            }

            if (root.TryGetProperty("message", out var rootMessage)
                && rootMessage.ValueKind == JsonValueKind.String)
            {
                return ShortenDetail(rootMessage.GetString());
            }

            if (root.TryGetProperty("msg", out var msg) && msg.ValueKind == JsonValueKind.String)
            {
                return ShortenDetail(msg.GetString());
            }
        }
        catch
        {
            return ShortenDetail(body);
        }

        return "";
    }

    private static string ShortenDetail(string? text)
    {
        var value = (text ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        return value.Length <= 120 ? value : value[..120] + "…";
    }

    /// <summary>读取推理模型的思考内容（reasoning_content）；没有则返回空串。</summary>
    private static string ExtractReasoning(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("choices", out var choices)
                || choices.ValueKind != JsonValueKind.Array)
            {
                return "";
            }

            foreach (var choice in choices.EnumerateArray())
            {
                if (choice.TryGetProperty("message", out var message)
                    && message.TryGetProperty("reasoning_content", out var reasoning)
                    && reasoning.ValueKind == JsonValueKind.String)
                {
                    return reasoning.GetString() ?? "";
                }
            }
        }
        catch
        {
            // ignored
        }

        return "";
    }

    /// <summary>
    /// 推理模型的思考过程里通常已经写出答案。按「XX生日快乐！」直接挖出来，
    /// 避免因为 content 为空而白白重试一次。
    /// </summary>
    private static string TryMineAnswerFromReasoning(string reasoning)
    {
        if (string.IsNullOrWhiteSpace(reasoning))
        {
            return "";
        }

        var match = Regex.Match(
            reasoning,
            @"[\u4e00-\u9fa5A-Za-z·]{1,12}\s*生日快乐[！!][^\r\n。]{0,60}");
        if (match.Success)
        {
            return match.Value.Trim();
        }

        var index = reasoning.LastIndexOf("生日快乐", StringComparison.Ordinal);
        if (index < 0)
        {
            return "";
        }

        var start = Math.Max(0, index - 20);
        var end = Math.Min(reasoning.Length, index + 40);
        return reasoning[start..end].Replace('\r', ' ').Replace('\n', ' ').Trim();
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
