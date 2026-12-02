using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using BirthdayPlus.Effects;
using BirthdayPlus.Models;

namespace BirthdayPlus.Services;

/// <summary>
/// 按「寿星星座 + 当天日期」获取幸运色主题。
/// 数据源：https://xiaoapi.cn/v1/zs_xzys.php?msg=双子座（返回 lucklyColor）。
/// 纪律：同一天同一星座只请求一次；失败静默回退到该星座的默认色；
///       结果写入内存 + 磁盘缓存，宿主重启后也不会重复消耗接口。
/// </summary>
public sealed class ZodiacColorService
{
    private const string RequestUrl = "https://xiaoapi.cn/v1/zs_xzys.php?msg=";
    private const string CacheFileName = "zodiac-color-cache.json";
    private const int CacheKeepDays = 14;

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(4);

    private static readonly HttpClient Http = new() { Timeout = RequestTimeout };

    private readonly ConcurrentDictionary<string, ZodiacTheme> _memory = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _configFolder;

    public ZodiacColorService()
    {
        _configFolder = PluginPaths.ConfigFolder;
    }

    /// <summary>取主题。永远不抛异常，最差返回回退色。</summary>
    public async Task<ZodiacTheme> GetThemeAsync(string? birthday, DateOnly date, CancellationToken ct = default)
    {
        var sign = Zodiac.FromBirthday(birthday);
        var key = BuildCacheKey(date, sign);
        var signName = sign?.ToChinese() ?? "";

        if (_memory.TryGetValue(key, out var cached))
        {
            return cached;
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_memory.TryGetValue(key, out cached))
            {
                return cached;
            }

            // 1) 磁盘缓存：当天已取过就直接用，不再联网。
            var disk = TryLoadFromDisk(key);
            if (disk is not null)
            {
                _memory[key] = disk;
                return disk;
            }

            // 2) 联网取幸运色；失败 / 超时 / 字段缺失都走回退。
            var theme = await FetchAsync(sign, ct).ConfigureAwait(false);
            _memory[key] = theme;

            if (theme.FromApi)
            {
                SaveToDisk(key, theme);
            }

            PluginLog.Info("星座主题：" + theme.Describe() +
                            (theme.FromApi ? "" : "（接口不可用，使用默认配色）"));
            return theme;
        }
        catch (Exception ex)
        {
            PluginLog.Warn("星座幸运色获取失败（回退默认色）：" + ex.GetType().Name);
            return ZodiacPalette.Build(sign, null, false, "error");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>只查内存，不联网。给炸屏播放这种不能等待的路径用。</summary>
    public ZodiacTheme? Peek(string? birthday, DateOnly date)
    {
        var sign = Zodiac.FromBirthday(birthday);
        return _memory.TryGetValue(BuildCacheKey(date, sign), out var theme) ? theme : null;
    }

    /// <summary>
    /// 专属色优先：只要名单里有寿星填了合法的 Hex 专属色，就直接用它，
    /// 完全不请求星座幸运色接口（需求：填了就无视每日幸运色 API）。
    /// 多位寿星各有专属色时，取名单里第一位有专属色的同学。
    /// </summary>
    public static ZodiacTheme? TryBuildCustomTheme(IEnumerable<BirthdayStudent>? students)
    {
        if (students is null)
        {
            return null;
        }

        foreach (var student in students)
        {
            if (!student.HasCustomColor)
            {
                continue;
            }

            if (ZodiacPalette.TryParseHex(student.CustomColor, out var color))
            {
                return ZodiacPalette.BuildCustom(color, "custom:" + student.Name);
            }
        }

        return null;
    }

    /// <summary>缓存键：yyyy-MM-dd|星座。同一天换星座会各请求一次，符合「一天一次」。</summary>
    public static string BuildCacheKey(DateOnly date, ZodiacSign? sign)
        => date.ToString("yyyy-MM-dd") + "|" + (sign?.ToChinese() ?? "未知");

    private static ZodiacSign? ParseSignFromKey(string key)
    {
        var name = key.Split('|').LastOrDefault() ?? "";
        foreach (var candidate in Enum.GetValues<ZodiacSign>())
        {
            if (candidate.ToChinese() == name)
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>从接口 JSON 里取幸运色。字段拼写以 lucklyColor 为准，同时容错常见变体。</summary>
    public static string? ParseLuckyColor(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        // 部分接口会在 JSON 前带 BOM，JsonDocument 不接受。
        var text = json.TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
        if (text.Length == 0 || (text[0] != '{' && text[0] != '['))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            foreach (var name in new[] { "lucklyColor", "luckyColor", "lucky_color", "color" })
            {
                if (root.TryGetProperty(name, out var element)
                    && element.ValueKind == JsonValueKind.String)
                {
                    var value = (element.GetString() ?? "").Trim();
                    if (value.Length > 0)
                    {
                        return value;
                    }
                }
            }
        }
        catch
        {
            // 返回体不是 JSON（例如限流页）时静默放弃
        }

        return null;
    }

    private static async Task<ZodiacTheme> FetchAsync(ZodiacSign? sign, CancellationToken ct)
    {
        var name = sign?.ToChinese() ?? "";
        if (name.Length == 0)
        {
            return ZodiacPalette.Build(null, null, false, "no-birthday");
        }

        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                RequestUrl + Uri.EscapeDataString(name));
            request.Headers.TryAddWithoutValidation(
                "User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) BirthdayPlus/1.2.5");

            using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                PluginLog.Warn($"星座接口返回 HTTP {(int)response.StatusCode}，使用默认配色");
                return ZodiacPalette.Build(sign, null, false, $"http-{(int)response.StatusCode}");
            }

            var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var colorName = ParseLuckyColor(json);

            return ZodiacPalette.Build(sign, colorName, colorName is not null, colorName is not null ? "api" : "api-no-color");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            PluginLog.Warn("星座接口请求失败（使用默认配色）：" + ex.GetType().Name);
            return ZodiacPalette.Build(sign, null, false, "network");
        }
    }

    // ── 磁盘缓存 ────────────────────────────────────────────────────────────

    private string CachePath => Path.Combine(_configFolder, CacheFileName);

    private ZodiacTheme? TryLoadFromDisk(string key)
    {
        try
        {
            var path = CachePath;
            if (!File.Exists(path))
            {
                return null;
            }

            var json = File.ReadAllText(path, Encoding.UTF8);
            var cache = JsonSerializer.Deserialize<DiskCache>(json);
            if (cache?.Entries is null || !cache.Entries.TryGetValue(key, out var entry))
            {
                return null;
            }

            var sign = Enum.IsDefined(typeof(ZodiacSign), entry.Sign)
                ? (ZodiacSign)entry.Sign
                : ZodiacSign.Gemini;

            return ZodiacPalette.Build(sign, entry.ColorName, entry.FromApi, "cache");
        }
        catch
        {
            return null;
        }
    }

    private void SaveToDisk(string key, ZodiacTheme theme)
    {
        try
        {
            Directory.CreateDirectory(_configFolder);
            var path = CachePath;

            var cache = new DiskCache();
            if (File.Exists(path))
            {
                try
                {
                    cache = JsonSerializer.Deserialize<DiskCache>(File.ReadAllText(path, Encoding.UTF8))
                            ?? new DiskCache();
                }
                catch
                {
                    cache = new DiskCache();
                }
            }

            cache.Entries ??= new Dictionary<string, DiskEntry>();
            var sign = ParseSignFromKey(key);
            cache.Entries[key] = new DiskEntry
            {
                Sign = (int)(sign ?? ZodiacSign.Gemini),
                ColorName = theme.ColorName,
                FromApi = theme.FromApi,
                SavedAt = DateTime.Now,
            };

            // 只保留最近 14 天，避免文件无限增长。
            var cutoff = DateTime.Now.AddDays(-CacheKeepDays);
            foreach (var stale in cache.Entries.Where(p => p.Value.SavedAt < cutoff).Select(p => p.Key).ToList())
            {
                cache.Entries.Remove(stale);
            }

            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(cache, CacheJsonOptions), new UTF8Encoding(false));
            File.Move(tmp, path, true);
        }
        catch (Exception ex)
        {
            PluginLog.Warn("写入星座颜色缓存失败（忽略）：" + ex.GetType().Name);
        }
    }

    private static readonly JsonSerializerOptions CacheJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private sealed class DiskCache
    {
        public Dictionary<string, DiskEntry> Entries { get; set; } = new();
    }

    private sealed class DiskEntry
    {
        public int Sign { get; set; }
        public string ColorName { get; set; } = "";
        public bool FromApi { get; set; }
        public DateTime SavedAt { get; set; }
    }
}
