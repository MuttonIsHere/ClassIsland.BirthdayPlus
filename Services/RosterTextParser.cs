using System.Text;
using System.Text.RegularExpressions;
using BirthdayPlus.Models;

namespace BirthdayPlus.Services;

/// <summary>一行名单的解析错误。LineNumber 从 1 开始，直接展示给老师。</summary>
public sealed record RosterParseError(int LineNumber, string Reason);

/// <summary>流式解析结果。文件导入时逐行调用 ParseLineInto，最后调用 Finish 去重。</summary>
public sealed class RosterParseResult
{
    public List<BirthdayStudent> Students { get; } = new();
    public List<RosterParseError> Errors { get; } = new();
    public int TotalLines { get; set; }
    public int SkippedLines { get; set; }

    public bool HasErrors => Errors.Count > 0;
}

/// <summary>
/// 轻量名单解析器：不依赖 Excel / 第三方库，只用正则、StringReader、string.Split。
///
/// 支持：
///   · 逗号（中英文）、空格、制表符、分号、竖线作为字段分隔符；
///   · 姓名在前或生日在前（自动寻找第一个可识别的生日）；
///   · CSV 双引号字段（"" 转义）；
///   · 表头、空行、# / // 注释自动跳过；
///   · 坏行只记录「第 X 行格式错误」，绝不抛异常。
/// </summary>
public static class RosterTextParser
{
    private static readonly Regex Separator = new(@"[\s,，\t;；|]+", RegexOptions.Compiled);
    private static readonly Regex TagSeparator = new(@"[、,，;；/|｜]+", RegexOptions.Compiled);

    /// <summary>把「农历 2008-12-08」「阴历：12-08」紧贴成「农历2008-12-08」，避免被空格拆成两个字段。</summary>
    private static readonly Regex LunarSpacing = new(
        @"(?<p>农历|阴历|農曆|lunar)\s*[:：]?\s*(?=\d)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>解析整段文本（剪贴板 / 小文件）。</summary>
    public static RosterParseResult ParseText(string? text)
    {
        var result = new RosterParseResult();
        if (string.IsNullOrWhiteSpace(text))
        {
            return result;
        }

        using var reader = new StringReader(text);
        var lineNumber = 0;
        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            ParseLineInto(result, line, lineNumber);
        }

        Finish(result);
        return result;
    }

    /// <summary>逐行解析。文件导入时用 StreamReader.ReadLineAsync 调用它，保持流式、低内存。</summary>
    public static void ParseLineInto(RosterParseResult result, string line, int lineNumber)
    {
        result.TotalLines++;

        var raw = (line ?? string.Empty).Trim().TrimStart('\uFEFF');
        if (raw.Length == 0
            || raw.StartsWith('#' )
            || raw.StartsWith("//", StringComparison.Ordinal))
        {
            result.SkippedLines++;
            return;
        }

        // 「农历 2008-12-08」→「农历2008-12-08」：空格不能把农历标记和日期拆开。
        raw = LunarSpacing.Replace(raw, "${p}");

        try
        {
            // 冒号格式：「张三：2012/08/15」「李四: 08-15」「王五：12/08/15：学霸」。
            // 中英文冒号都认；表头「姓名：生日」按空格探测后跳过，不会被当成数据。
            if (raw.IndexOf('：') >= 0 || raw.IndexOf(':') >= 0)
            {
                var probe = SplitFields(raw.Replace('：', ' ').Replace(':', ' '));
                if (IsHeader(probe))
                {
                    result.SkippedLines++;
                    return;
                }

                if (TryParseColonLine(result, raw))
                {
                    return;
                }
            }

            var fields = SplitFields(raw);
            if (fields.Count == 0)
            {
                result.SkippedLines++;
                return;
            }

            if (IsHeader(fields))
            {
                result.SkippedLines++;
                return;
            }

            if (fields.Count < 2)
            {
                AddError(result, lineNumber, "字段不足（至少需要「姓名 生日」，也支持「姓名：生日」）");
                return;
            }

            var birthdayIndex = -1;
            var monthDay = "";
            DateOnly? birthDate = null;
            var isLunar = false;
            for (var i = 0; i < fields.Count; i++)
            {
                if (BirthdayRepository.TryParseBirthdayField(fields[i], out monthDay, out birthDate, out var lunar))
                {
                    birthdayIndex = i;
                    isLunar = lunar;
                    break;
                }
            }

            if (birthdayIndex < 0)
            {
                AddError(result, lineNumber, "找不到生日（支持 11-27 / 11月27日 / 1999-11-27 / 2012/08/15）");
                return;
            }

            var nameIndex = birthdayIndex == 0 ? 1 : 0;
            if (nameIndex >= fields.Count)
            {
                AddError(result, lineNumber, "缺少姓名");
                return;
            }

            var name = CleanName(fields[nameIndex]);
            if (name.Length == 0)
            {
                AddError(result, lineNumber, "姓名为空");
                return;
            }

            var tags = new List<string>();
            for (var i = 0; i < fields.Count; i++)
            {
                if (i == nameIndex || i == birthdayIndex)
                {
                    continue;
                }

                foreach (var tag in TagSeparator.Split(fields[i]))
                {
                    var value = tag.Trim().Trim('"', '\'', '“', '”', '‘', '’');
                    if (value.Length > 0)
                    {
                        tags.Add(value);
                    }
                }
            }

            result.Students.Add(new BirthdayStudent
            {
                Name = name,
                Birthday = monthDay,
                IsLunar = isLunar,
                BirthDate = birthDate,
                Tags = tags
                    .Distinct(StringComparer.Ordinal)
                    .Take(12)
                    .ToArray(),
            });
        }
        catch (Exception ex)
        {
            AddError(result, lineNumber, "无法解析（" + ex.GetType().Name + "）");
        }
    }

    /// <summary>解析结束后调用：按「姓名 + 生日」去重，保留第一次出现的行。</summary>
    public static void Finish(RosterParseResult result)
    {
        if (result.Students.Count < 2)
        {
            return;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var unique = new List<BirthdayStudent>(result.Students.Count);
        foreach (var student in result.Students)
        {
            if (seen.Add(student.Name + "|" + student.Birthday + "|" + student.IsLunar))
            {
                unique.Add(student);
            }
        }

        if (unique.Count == result.Students.Count)
        {
            return;
        }

        result.Students.Clear();
        result.Students.AddRange(unique);
    }

    private static void AddError(RosterParseResult result, int lineNumber, string reason)
        => result.Errors.Add(new RosterParseError(lineNumber, reason));

    /// <summary>
    /// 解析「姓名：生日[: 标签]」这种记事本里最常见的写法。
    /// 中英文冒号均可；姓名可在生日前或后；生日后剩余段全部按标签处理。
    /// 冒号行解析不出生日时返回 false，交回通用逻辑（可能是带冒号的 CSV 标签，不能武断报错）。
    /// </summary>
    private static bool TryParseColonLine(RosterParseResult result, string raw)
    {
        var segments = raw
            .Split(new[] { '：', ':' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => s.Trim().Trim('"', '\'', '“', '”', '‘', '’'))
            .Where(s => s.Length > 0)
            .ToList();

        if (segments.Count < 2)
        {
            return false;
        }

        var birthdayIndex = -1;
        var monthDay = "";
        DateOnly? birthDate = null;
        var isLunar = false;
        for (var i = 0; i < segments.Count; i++)
        {
            if (BirthdayRepository.TryParseBirthdayField(segments[i], out monthDay, out birthDate, out var lunar))
            {
                birthdayIndex = i;
                isLunar = lunar;
                break;
            }
        }

        if (birthdayIndex < 0)
        {
            return false;
        }

        var nameIndex = birthdayIndex == 0 ? 1 : 0;
        if (nameIndex >= segments.Count)
        {
            return false;
        }

        var name = CleanName(segments[nameIndex]);
        if (name.Length == 0)
        {
            return false;
        }

        var tags = new List<string>();
        for (var i = 0; i < segments.Count; i++)
        {
            if (i == nameIndex || i == birthdayIndex)
            {
                continue;
            }

            foreach (var tag in TagSeparator.Split(segments[i]))
            {
                var value = tag.Trim().Trim('"', '\'', '“', '”', '‘', '’');
                if (value.Length > 0)
                {
                    tags.Add(value);
                }
            }
        }

        result.Students.Add(new BirthdayStudent
        {
            Name = name,
            Birthday = monthDay,
            IsLunar = isLunar,
            BirthDate = birthDate,
            Tags = tags.Distinct(StringComparer.Ordinal).Take(12).ToArray(),
        });

        return true;
    }

    private static bool IsHeader(IReadOnlyList<string> fields)
    {
        var hasNameHeader = fields.Any(IsNameHeader);
        var hasBirthdayHeader = fields.Any(IsBirthdayHeader);

        if (hasNameHeader && hasBirthdayHeader)
        {
            return true;
        }

        // 只有「姓名 / 名字 / name」开头、且不是单独一个词时，按表头处理。
        return hasNameHeader && fields.Count >= 2;
    }

    private static bool IsNameHeader(string value)
    {
        var text = value.Trim();
        return text.Equals("姓名", StringComparison.Ordinal)
               || text.Equals("名字", StringComparison.Ordinal)
               || text.Equals("name", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsBirthdayHeader(string value)
    {
        var text = value.Trim();
        return text.Equals("生日", StringComparison.Ordinal)
               || text.Equals("出生日期", StringComparison.Ordinal)
               || text.Equals("birthday", StringComparison.OrdinalIgnoreCase)
               || text.Equals("birth", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 先按 CSV 规则处理引号，再用正则拆空格/逗号/制表符。
    /// 这样 Excel 导出的 "张三","11-27","篮球,数学" 也能正常解析。
    /// </summary>
    private static List<string> SplitFields(string line)
    {
        IEnumerable<string> parts = line.Contains('"') ? SplitQuoted(line) : Separator.Split(line);

        var result = new List<string>();
        foreach (var part in parts)
        {
            foreach (var cell in Separator.Split(part))
            {
                var value = cell.Trim().Trim('"', '\'', '“', '”', '‘', '’');
                if (value.Length > 0)
                {
                    result.Add(value);
                }
            }
        }

        return result;
    }

    private static List<string> SplitQuoted(string line)
    {
        var fields = new List<string>();
        var builder = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    builder.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (!inQuotes && IsFieldDelimiter(c))
            {
                fields.Add(builder.ToString());
                builder.Clear();
            }
            else
            {
                builder.Append(c);
            }
        }

        fields.Add(builder.ToString());
        return fields;
    }

    private static bool IsFieldDelimiter(char c)
        => c is ',' or '，' or '\t' or ';' or '；' or '|';

    private static string CleanName(string value)
    {
        var name = value.Trim().Trim('"', '\'', '“', '”', '‘', '’');
        return Regex.Replace(name, @"\s+", " ");
    }
}
