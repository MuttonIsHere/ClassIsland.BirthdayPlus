using BirthdayPlus.Models;

namespace BirthdayPlus.Services;

/// <summary>
/// 公历 / 农历统一的生日判断与年龄计算。
/// 名单里的 <c>Birthday</c> 统一存 MM-dd（农历生日的月日按农历理解），
/// <c>IsLunar</c> 决定它按哪套日历解释。
/// </summary>
public static class BirthdayMatcher
{
    /// <summary>该同学的公历/农历生日是否正好落在 date 这一天。</summary>
    public static bool IsBirthdayOn(BirthdayStudent? student, DateOnly date)
    {
        if (student is null || string.IsNullOrWhiteSpace(student.Birthday))
        {
            return false;
        }

        if (!TryParseMonthDay(student.Birthday, out var month, out var day))
        {
            return false;
        }

        if (!student.IsLunar)
        {
            return date.Month == month && date.Day == day;
        }

        return LunarCalendar.TryResolveBirthday(month, day, date, out var gregorian)
               && gregorian == date;
    }

    /// <summary>
    /// 实足年龄。农历生日按农历年计算：今年农历生日未到就减 1。
    /// 没有出生年份（只有 MM-dd）返回 null，保持「只祝福、不显示年龄」。
    /// </summary>
    public static int? AgeOf(BirthdayStudent? student, DateOnly today)
    {
        if (student is null)
        {
            return null;
        }

        if (!student.IsLunar)
        {
            return student.AgeAt(today);
        }

        if (student.BirthDate is not { } lunarBirth)
        {
            return null;
        }

        try
        {
            var lunarYear = LunarCalendar.GetLunarYear(today);
            if (lunarYear == 0 || lunarBirth.Year > lunarYear)
            {
                return null;
            }

            var age = lunarYear - lunarBirth.Year;
            if (!LunarCalendar.TryToGregorian(lunarYear, lunarBirth.Month, lunarBirth.Day, out var birthdayThisYear)
                || today < birthdayThisYear)
            {
                age--;
            }

            return age is >= 0 and <= 150 ? age : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 在 [from, to] 区间内查找寿星（含公历与农历）。返回按日期升序的命中列表。
    /// 用于周末 / 假期补发。
    /// </summary>
    public static List<(BirthdayStudent Student, DateOnly Date)> FindInRange(
        IEnumerable<BirthdayStudent>? students,
        DateOnly from,
        DateOnly to)
    {
        var hits = new List<(BirthdayStudent, DateOnly)>();
        if (students is null || from > to)
        {
            return hits;
        }

        var list = students.Where(s => s is not null).ToList();
        if (list.Count == 0)
        {
            return hits;
        }

        for (var date = from; date <= to; date = date.AddDays(1))
        {
            foreach (var student in list)
            {
                if (IsBirthdayOn(student, date))
                {
                    hits.Add((student, date));
                }
            }
        }

        return hits
            .OrderBy(h => h.Item2)
            .ThenBy(h => h.Item1.Name, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// 用于星座 / 主题色判断的公历月日（MM-dd）。
    /// 公历生日直接取；农历生日用出生年换算成公历（星座由出生那天的公历决定）。
    /// 没有出生年份或换算失败返回 null，调用方回退默认主题。
    /// </summary>
    public static string? ZodiacMonthDayOf(BirthdayStudent? student)
    {
        if (student is null)
        {
            return null;
        }

        if (!student.IsLunar)
        {
            return TryParseMonthDay(student.Birthday, out var m, out var d) ? $"{m:00}-{d:00}" : null;
        }

        if (student.BirthDate is { } lunarBirth
            && LunarCalendar.TryToGregorian(lunarBirth.Year, lunarBirth.Month, lunarBirth.Day, out var gregorian))
        {
            return $"{gregorian.Month:00}-{gregorian.Day:00}";
        }

        return null;
    }

    /// <summary>
    /// 计算补发区间：上次运行之后、今天之前，最多回溯 maxDays 天。
    /// 返回 false 表示没有可补发区间（首次安装无记录 / 今天已跑过 / 区间为空）。
    /// </summary>
    public static bool TryResolveMakeUpRange(
        DateOnly? lastRun,
        DateOnly today,
        int maxDays,
        out DateOnly from,
        out DateOnly to)
    {
        from = default;
        to = default;

        if (lastRun is not { } lastRunDate)
        {
            return false;
        }

        var start = lastRunDate.AddDays(1);
        var end = today.AddDays(-1);
        if (start > end)
        {
            return false;
        }

        var days = Math.Clamp(maxDays, 1, 60);
        if (end.DayNumber - start.DayNumber + 1 > days)
        {
            start = end.AddDays(-(days - 1));
        }

        from = start;
        to = end;
        return true;
    }

    /// <summary>MM-dd / M-d 解析。</summary>
    public static bool TryParseMonthDay(string? value, out int month, out int day)
    {
        month = 0;
        day = 0;

        var parts = (value ?? string.Empty).Trim().Split(
            new[] { '-', '/', '.' },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (parts.Length < 2)
        {
            return false;
        }

        return int.TryParse(parts[0], out month)
               && int.TryParse(parts[1], out day)
               && month is >= 1 and <= 12
               && day is >= 1 and <= 31;
    }
}
