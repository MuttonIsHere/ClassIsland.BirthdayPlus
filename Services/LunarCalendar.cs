using System.Globalization;

namespace BirthdayPlus.Services;

/// <summary>
/// 离线农历换算。基于 .NET 内置的 <see cref="ChineseLunisolarCalendar"/>（1901–2100），
/// 不联网、不引第三方库，宿主启动即可用。
///
/// 约定：
///   · 闰月不单独过生日：闰四月出生按四月算（老师录入时不区分闰月）；
///   · 腊月三十遇到只有 29 天的小月，按腊月廿九过（传统做法）；
///   · 超出支持年份或非法月日一律返回 false，绝不抛异常。
/// </summary>
public static class LunarCalendar
{
    public const int MinYear = 1901;
    public const int MaxYear = 2100;

    private static readonly ChineseLunisolarCalendar Calendar = new();

    /// <summary>农历 year 年 month 月 day 日 → 公历日期。</summary>
    public static bool TryToGregorian(int lunarYear, int month, int day, out DateOnly date)
    {
        date = default;
        if (lunarYear is < MinYear or > MaxYear || month is < 1 or > 12 || day is < 1 or > 30)
        {
            return false;
        }

        try
        {
            var calendarMonth = ResolveMonth(lunarYear, month);
            if (calendarMonth < 1 || calendarMonth > Calendar.GetMonthsInYear(lunarYear))
            {
                return false;
            }

            // 小月只有 29 天：腊月三十按廿九过。
            var maxDay = Calendar.GetDaysInMonth(lunarYear, calendarMonth);
            if (maxDay < 1)
            {
                return false;
            }

            var effectiveDay = Math.Min(day, maxDay);
            var value = Calendar.ToDateTime(lunarYear, calendarMonth, effectiveDay, 0, 0, 0, 0);
            date = DateOnly.FromDateTime(value);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>公历日期所属的农历年（以春节为界）。超出范围返回 0。</summary>
    public static int GetLunarYear(DateOnly date)
    {
        try
        {
            return Calendar.GetYear(date.ToDateTime(TimeOnly.MinValue));
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>公历日期对应的农历月 / 日（月份已跳过闰月，可直接用于展示）。</summary>
    public static bool TryGetLunarDate(DateOnly date, out int month, out int day)
    {
        month = 0;
        day = 0;
        try
        {
            var value = date.ToDateTime(TimeOnly.MinValue);
            var calendarMonth = Calendar.GetMonth(value);
            var leap = Calendar.GetLeapMonth(Calendar.GetYear(value));
            // GetMonth 返回含闰月的编号；展示时换算回真实月份。
            month = leap > 0 && calendarMonth >= leap ? calendarMonth - 1 : calendarMonth;
            day = Calendar.GetDayOfMonth(value);
            return month is >= 1 and <= 12 && day is >= 1 and <= 30;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>农历 MM-dd 生日在 reference 所属农历年对应的公历日期。</summary>
    public static bool TryResolveBirthday(int month, int day, DateOnly reference, out DateOnly date)
    {
        var lunarYear = GetLunarYear(reference);
        if (lunarYear == 0)
        {
            date = default;
            return false;
        }

        return TryToGregorian(lunarYear, month, day, out date);
    }

    /// <summary>
    /// 计算农历日历月编号：闰月会占一个编号，真实月份在闰月之后的都要 +1。
    /// 例：2020 年闰四月，GetLeapMonth=5；四月 → 4，五月 → 6。
    /// </summary>
    private static int ResolveMonth(int lunarYear, int month)
    {
        var leap = Calendar.GetLeapMonth(lunarYear);
        return leap > 0 && month >= leap ? month + 1 : month;
    }
}
