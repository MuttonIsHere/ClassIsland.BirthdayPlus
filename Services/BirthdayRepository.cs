using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using BirthdayPlus.Models;
using BirthdayPlus.Settings;

namespace BirthdayPlus.Services;

/// <summary>
/// 读取生日名单（birthday.json / birthday.csv）。所有错误都转成 BirthdayLoadResult.Error，
/// 绝不把异常抛给组件或宿主。文件不存在时自动写一份带「今天」的示例名单，装完就能看到效果。
/// </summary>
public sealed class BirthdayRepository
{
    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly string[] TagSeparators = { "、", ",", "，", ";", "；", "/", "|", "｜", " " };

    private readonly BirthdayPlusSettings _settings;

    public BirthdayRepository(BirthdayPlusSettings settings)
    {
        _settings = settings;
    }

    public string DataPath => Path.Combine(PluginPaths.ConfigFolder, _settings.DataFileName);

    public BirthdayLoadResult Load()
    {
        var path = DataPath;
        try
        {
            Directory.CreateDirectory(PluginPaths.ConfigFolder);
            var created = false;
            if (!File.Exists(path))
            {
                CreateSample(path);
                created = true;
            }

            var text = File.ReadAllText(path, Encoding.UTF8);
            var trimmed = text.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            var looksJson = trimmed.StartsWith('{') || trimmed.StartsWith('[');
            var parsed = path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) && !looksJson
                ? ParseCsv(text)
                : ParseJson(text);

            var students = parsed
                .Where(s => !string.IsNullOrWhiteSpace(s.Name) && TryNormalizeBirthday(s.Birthday, out _))
                .Select(s =>
                {
                    TryParseBirthDate(s.Birthday, out var monthDay, out var parsedDate);
                    return new BirthdayStudent
                    {
                        Name = s.Name.Trim(),
                        Birthday = monthDay,
                        IsLunar = s.IsLunar,
                        BirthDate = s.BirthDate ?? parsedDate,
                        Tags = s.Tags
                            .Select(t => t.Trim())
                            .Where(t => t.Length > 0)
                            .Distinct(StringComparer.Ordinal)
                            .Take(12)
                            .ToArray(),
                        // 这一层投影曾经把 IsLunar 弄丢过（v1.3.0）。新加的字段同理：
                        // 只要这里漏一个，读盘后就会静默变空，设置页看起来像没保存。
                        CustomColor = s.CustomColor,
                        Signature = s.Signature,
                        Idol = s.Idol,
                        FutureMessage = s.FutureMessage,
                    };
                })
                .GroupBy(s => s.Name + "|" + s.Birthday + "|" + s.IsLunar, StringComparer.Ordinal)
                .Select(g => g.First())
                .ToList();

            if (created)
            {
                PluginLog.Info("名单不存在，已生成示例文件：" + path);
            }

            PluginLog.Info($"名单读取成功：{students.Count} 人（{Path.GetFileName(path)}）");
            return new BirthdayLoadResult { Students = students, Path = path, FileCreated = created };
        }
        catch (Exception ex)
        {
            PluginLog.Error("读取生日名单失败：" + path, ex);
            return new BirthdayLoadResult
            {
                Path = path,
                Error = ex is JsonException ? "名单 JSON 格式有误：" + ex.Message : ex.Message,
            };
        }
    }

    public string EnsureDataFileExists()
    {
        var path = DataPath;
        try
        {
            Directory.CreateDirectory(PluginPaths.ConfigFolder);
            if (!File.Exists(path))
            {
                CreateSample(path);
            }
        }
        catch (Exception ex)
        {
            PluginLog.Warn("创建示例名单失败：" + ex.GetType().Name);
        }

        return path;
    }

    /// <summary>
    /// 把设置页里的名单静默写回 birthday.json。原子替换，失败只返回错误文本，不抛异常。
    /// 空姓名 / 非法生日的行会被过滤，避免把半成品行写进组件数据源。
    /// </summary>
    public bool Save(IReadOnlyList<BirthdayStudent> students, out string? error)
    {
        error = null;
        var path = DataPath;

        try
        {
            Directory.CreateDirectory(PluginPaths.ConfigFolder);

            var cleaned = students
                .Where(s => !string.IsNullOrWhiteSpace(s.Name))
                .Select(s =>
                {
                    if (!TryNormalizeBirthday(s.Birthday, out var monthDay))
                    {
                        return null;
                    }

                    return new BirthdayStudent
                    {
                        Name = s.Name.Trim(),
                        Birthday = monthDay,
                        IsLunar = s.IsLunar,
                        BirthDate = s.BirthDate,
                        Tags = (s.Tags ?? Array.Empty<string>())
                            .Select(t => (t ?? string.Empty).Trim())
                            .Where(t => t.Length > 0)
                            .Distinct(StringComparer.Ordinal)
                            .Take(12)
                            .ToArray(),
                        CustomColor = s.CustomColor,
                        Signature = s.Signature,
                        Idol = s.Idol,
                        FutureMessage = s.FutureMessage,
                    };
                })
                .Where(s => s is not null)
                .Select(s => s!)
                .GroupBy(s => s.Name + "|" + s.Birthday + "|" + s.IsLunar, StringComparer.Ordinal)
                .Select(g => g.First())
                .ToList();

            var payload = new
            {
                _说明 = "由 BirthdayPlus 设置页自动生成；birthday 使用 MM-dd；农历生日设 isLunar=true 或在生日前写「农历」。",
                students = cleaned.Select(s => new
                {
                    name = s.Name,
                    birthday = s.Birthday,
                    isLunar = s.IsLunar,
                    birthDate = s.BirthDate?.ToString("yyyy-MM-dd"),
                    tags = s.Tags,
                    // 空字符串统一写成 null：WriteOptions 里开了 WhenWritingNull，
                    // 没填的字段不会在 JSON 里留一堆 ""，文件仍然清爽。
                    customColor = string.IsNullOrEmpty(s.CustomColor) ? null : s.CustomColor,
                    signature = string.IsNullOrEmpty(s.Signature) ? null : s.Signature,
                    idol = string.IsNullOrEmpty(s.Idol) ? null : s.Idol,
                    futureMessage = string.IsNullOrEmpty(s.FutureMessage) ? null : s.FutureMessage,
                }).ToArray(),
            };

            var json = JsonSerializer.Serialize(payload, WriteOptions);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            File.Move(tmp, path, true);

            PluginLog.Info($"名单已保存：{cleaned.Count} 人（{Path.GetFileName(path)}）");
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            PluginLog.Error("保存生日名单失败：" + path, ex);
            return false;
        }
    }

    private void CreateSample(string path)
    {
        if (path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
        {
            var csv = new StringBuilder()
                .AppendLine("姓名,生日,性格标签")
                .AppendLine($"示例同学,{DateTime.Today:MM-dd},喜欢打篮球、数学课代表")
                .AppendLine("林小满,03-15,画画很厉害、经常迟到")
                .ToString();
            File.WriteAllText(path, csv, new UTF8Encoding(true));
            return;
        }

        var sample = new
        {
            _说明 = "示例名单：请把 students 换成你班的真实名单。birthday 用 MM-dd；tags 可写数组，也可用逗号分隔。",
            students = new object[]
            {
                new
                {
                    name = "示例同学",
                    birthday = DateTime.Today.ToString("MM-dd"),
                    tags = new[] { "喜欢打篮球", "数学课代表" },
                },
                new
                {
                    name = "林小满",
                    birthday = "03-15",
                    tags = new[] { "画画很厉害", "经常迟到" },
                },
            },
        };

        File.WriteAllText(path, JsonSerializer.Serialize(sample, WriteOptions), new UTF8Encoding(false));
    }

    // ── JSON ────────────────────────────────────────────────────────────────

    private static List<BirthdayStudent> ParseJson(string text)
    {
        using var document = JsonDocument.Parse(text, DocumentOptions);
        var root = document.RootElement;

        JsonElement array;
        if (root.ValueKind == JsonValueKind.Array)
        {
            array = root;
        }
        else if (root.ValueKind == JsonValueKind.Object
                 && TryGetProperty(root, "students", out var students)
                 && students.ValueKind == JsonValueKind.Array)
        {
            array = students;
        }
        else if (root.ValueKind == JsonValueKind.Object
                 && TryGetProperty(root, "名单", out var roster)
                 && roster.ValueKind == JsonValueKind.Array)
        {
            array = roster;
        }
        else
        {
            throw new InvalidDataException("JSON 根节点应为数组，或包含 students 数组");
        }

        var result = new List<BirthdayStudent>();
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var birthdayRaw = ReadString(item, "birthday", "birth", "生日", "出生日期");
            var isLunar = ReadBool(item, "isLunar", "is_lunar", "lunar", "农历");
            DateOnly? parsedDate = null;

            // 统一规范化成 MM-dd；字段里的「农历」前缀同样识别。
            if (TryParseBirthdayField(birthdayRaw, out var monthDay, out parsedDate, out var prefixLunar))
            {
                isLunar |= prefixLunar;
                birthdayRaw = monthDay;
            }

            var birthDateRaw = ReadString(item, "birthDate", "birth_date", "出生年月日");
            var birthDate = DateOnly.TryParseExact(birthDateRaw, "yyyy-MM-dd", out var explicitDate)
                ? explicitDate
                : parsedDate;

            result.Add(new BirthdayStudent
            {
                Name = ReadString(item, "name", "姓名", "名字"),
                Birthday = birthdayRaw,
                IsLunar = isLunar,
                BirthDate = birthDate,
                Tags = ReadTags(item),
                CustomColor = ReadString(item, "customColor", "custom_color", "专属色", "color"),
                Signature = ReadString(item, "signature", "签名", "个性签名"),
                Idol = ReadString(item, "idol", "担", "偶像", "喜欢的明星"),
                FutureMessage = ReadString(item, "futureMessage", "future_message", "寄语", "未来寄语"),
            });
        }

        return result;
    }

    private static bool ReadBool(JsonElement item, params string[] names)
    {
        foreach (var name in names)
        {
            if (!TryGetProperty(item, name, out var value))
            {
                continue;
            }

            if (value.ValueKind == JsonValueKind.True)
            {
                return true;
            }

            if (value.ValueKind == JsonValueKind.False)
            {
                return false;
            }

            if (value.ValueKind == JsonValueKind.String
                && bool.TryParse(value.GetString(), out var parsed))
            {
                return parsed;
            }
        }

        return false;
    }

    private static string ReadString(JsonElement item, params string[] names)
    {
        foreach (var name in names)
        {
            if (!TryGetProperty(item, name, out var value))
            {
                continue;
            }

            if (value.ValueKind == JsonValueKind.String)
            {
                return value.GetString() ?? "";
            }

            if (value.ValueKind == JsonValueKind.Number)
            {
                return value.ToString();
            }
        }

        return "";
    }

    private static string[] ReadTags(JsonElement item)
    {
        foreach (var name in new[] { "tags", "tag", "标签", "性格标签" })
        {
            if (!TryGetProperty(item, name, out var value))
            {
                continue;
            }

            if (value.ValueKind == JsonValueKind.Array)
            {
                return value.EnumerateArray()
                    .Where(e => e.ValueKind == JsonValueKind.String)
                    .Select(e => (e.GetString() ?? "").Trim())
                    .Where(e => e.Length > 0)
                    .ToArray();
            }

            if (value.ValueKind == JsonValueKind.String)
            {
                return SplitTags(value.GetString());
            }
        }

        return Array.Empty<string>();
    }

    private static bool TryGetProperty(JsonElement item, string name, out JsonElement value)
    {
        foreach (var property in item.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    // ── CSV ─────────────────────────────────────────────────────────────────

    private static List<BirthdayStudent> ParseCsv(string text)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(line => !string.IsNullOrWhiteSpace(line) && !line.TrimStart().StartsWith('#'))
            .ToList();

        if (lines.Count == 0)
        {
            return new List<BirthdayStudent>();
        }

        var delimiter = lines[0].Contains('\t') && !lines[0].Contains(',') ? '\t' : ',';
        var header = SplitCsvLine(lines[0], delimiter);

        var nameIndex = FindHeader(header, "姓名", "名字", "name");
        var birthdayIndex = FindHeader(header, "生日", "出生日期", "birthday", "birth");
        var tagsIndex = FindHeader(header, "标签", "性格标签", "tags", "tag");

        var hasHeader = nameIndex >= 0 || birthdayIndex >= 0 || tagsIndex >= 0;
        if (!hasHeader)
        {
            nameIndex = 0;
            birthdayIndex = 1;
            tagsIndex = 2;
        }

        var result = new List<BirthdayStudent>();
        foreach (var line in lines.Skip(hasHeader ? 1 : 0))
        {
            var cells = SplitCsvLine(line, delimiter);
            var name = Cell(cells, nameIndex);
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var birthdayCell = Cell(cells, birthdayIndex);
            var parsed = TryParseBirthdayField(birthdayCell, out var monthDay, out var birthDate, out var isLunar);

            result.Add(new BirthdayStudent
            {
                Name = name,
                Birthday = parsed ? monthDay : birthdayCell,
                IsLunar = isLunar,
                BirthDate = birthDate,
                Tags = SplitTags(Cell(cells, tagsIndex)),
            });
        }

        return result;
    }

    private static int FindHeader(IReadOnlyList<string> header, params string[] names)
    {
        for (var i = 0; i < header.Count; i++)
        {
            var cell = header[i].Trim();
            if (names.Any(n => string.Equals(cell, n, StringComparison.OrdinalIgnoreCase)))
            {
                return i;
            }
        }

        return -1;
    }

    private static string Cell(IReadOnlyList<string> cells, int index)
        => index >= 0 && index < cells.Count ? cells[index].Trim() : "";

    private static List<string> SplitCsvLine(string line, char delimiter)
    {
        var result = new List<string>();
        var builder = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"')
                    {
                        builder.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    builder.Append(c);
                }
            }
            else if (c == '"')
            {
                inQuotes = true;
            }
            else if (c == delimiter)
            {
                result.Add(builder.ToString());
                builder.Clear();
            }
            else
            {
                builder.Append(c);
            }
        }

        result.Add(builder.ToString());
        return result;
    }

    public static string[] SplitTags(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Array.Empty<string>();
        }

        return text.Split(TagSeparators, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim())
            .Where(t => t.Length > 0)
            .ToArray();
    }

    // ── 生日解析 ────────────────────────────────────────────────────────────

    /// <summary>
    /// 解析生日字段，支持「农历 / 阴历 / 農曆 / lunar」前缀。
    /// 例：<c>农历 2008-12-08</c>、<c>阴历12-08</c>、<c>lunar: 2008/12/08</c>。
    /// 返回的 monthDay 仍是 MM-dd；IsLunar 由前缀决定。
    /// </summary>
    public static bool TryParseBirthdayField(
        string? raw,
        out string monthDay,
        out DateOnly? birthDate,
        out bool isLunar)
    {
        monthDay = "";
        birthDate = null;
        isLunar = false;

        var text = (raw ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return false;
        }

        foreach (var prefix in LunarPrefixes)
        {
            if (!text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            isLunar = true;
            text = text[prefix.Length..].Trim().TrimStart(':', '：', ' ');
            break;
        }

        return TryParseBirthDate(text, out monthDay, out birthDate);
    }

    private static readonly string[] LunarPrefixes = { "农历", "阴历", "農曆", "lunar" };

    /// <summary>
    /// 解析生日，同时给出 MM-dd 与可选的完整出生日期：
    ///   · 含年份：1999-11-27 / 1999/11/27 / 1999.11.27 / 19991127 / 1999年11月27日；
    ///   · 不含年份：11-27 / 11/27 / 11月27日 / 1127（birthDate 为 null，只祝福、不算年龄）。
    /// 年份不在 1900–2100 或日期非法（如非闰年的 2/29）时，保留 MM-dd 但不计算年龄。
    /// </summary>
    public static bool TryParseBirthDate(string? raw, out string monthDay, out DateOnly? birthDate)
    {
        monthDay = "";
        birthDate = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var text = raw.Trim().Replace('：', ':');

        // 中文写法：1999年11月27日 / 11月27日
        var chinese = Regex.Match(text, @"(?:(?<y>\d{4})\s*年\s*)?(?<m>\d{1,2})\s*月\s*(?<d>\d{1,2})\s*日?");
        if (chinese.Success)
        {
            return Build(chinese.Groups["y"].Value, chinese.Groups["m"].Value, chinese.Groups["d"].Value, out monthDay, out birthDate);
        }

        // 纯数字：1127 / 19991127
        if (text.Length > 0 && text.All(char.IsDigit))
        {
            if (text.Length == 3)
            {
                return Build("", text[..1], text[1..], out monthDay, out birthDate);
            }

            if (text.Length == 4)
            {
                return Build("", text[..2], text[2..], out monthDay, out birthDate);
            }

            if (text.Length == 8)
            {
                return Build(text[..4], text[4..6], text[6..8], out monthDay, out birthDate);
            }

            return false;
        }

        // 带分隔符：1999-11-27 / 11-27 / 1999/11/27 / 12/08/15
        var parts = text.Split(new[] { '-', '/', '.', '_', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 3)
        {
            if (parts[0].Length == 4)
            {
                return Build(parts[0], parts[1], parts[2], out monthDay, out birthDate);
            }

            if (parts[2].Length == 4)
            {
                return Build(parts[2], parts[0], parts[1], out monthDay, out birthDate);
            }

            // v1.2.5：两位年份。老师习惯写 YY/MM/DD（12/08/15 → 2012-08-15），
            // 但 Excel 也常导出 MM/DD/YY（08/15/12），所以先按前者解析，失败再试后者。
            if (parts[0].Length == 2 && parts[1].Length <= 2 && parts[2].Length <= 2)
            {
                if (Build(ExpandTwoDigitYear(parts[0]), parts[1], parts[2], out monthDay, out birthDate))
                {
                    return true;
                }

                if (Build(ExpandTwoDigitYear(parts[2]), parts[0], parts[1], out monthDay, out birthDate))
                {
                    return true;
                }
            }

            return false;
        }

        if (parts.Length == 2)
        {
            return Build("", parts[0], parts[1], out monthDay, out birthDate);
        }

        return false;
    }

    /// <summary>兼容旧调用：只取 MM-dd，忽略年份。</summary>
    public static bool TryNormalizeBirthday(string? raw, out string monthDay)
        => TryParseBirthDate(raw, out monthDay, out _);

    /// <summary>
    /// 两位数年份补全：90 及以上补 19，其余补 20（老师习惯：95 → 1995，12 → 2012）。
    /// 额外一层防呆：若补 20 后落到未来（如 89 → 2089），改补 19，避免「未来出生」。
    /// </summary>
    private static string ExpandTwoDigitYear(string twoDigits)
    {
        if (!int.TryParse(twoDigits, out var value) || value is < 0 or > 99)
        {
            return twoDigits;
        }

        var year = value >= 90 ? 1900 + value : 2000 + value;
        if (year > DateTime.Now.Year + 1)
        {
            year -= 100;
        }

        return year.ToString("0000");
    }

    private static bool Build(string yearText, string monthText, string dayText, out string monthDay, out DateOnly? birthDate)
    {
        monthDay = "";
        birthDate = null;

        if (!int.TryParse(monthText, out var month) || !int.TryParse(dayText, out var day))
        {
            return false;
        }

        if (month is < 1 or > 12)
        {
            return false;
        }

        var maxDay = DateTime.DaysInMonth(2000, month); // 2000 是闰年，允许 02-29
        if (day < 1 || day > maxDay)
        {
            return false;
        }

        monthDay = $"{month:00}-{day:00}";

        if (!string.IsNullOrWhiteSpace(yearText)
            && int.TryParse(yearText, out var year)
            && year is >= 1900 and <= 2100)
        {
            try
            {
                birthDate = new DateOnly(year, month, day);
            }
            catch (ArgumentOutOfRangeException)
            {
                // 非闰年的 2/29 等：保留 MM-dd，只祝福、不显示年龄
                birthDate = null;
            }
        }

        return true;
    }
}
