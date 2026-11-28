namespace BirthdayPlus.Models;

/// <summary>十二星座。顺序按黄道起点（摩羯 → 水瓶 → …）不是自然顺序，这里按公历月份排。</summary>
public enum ZodiacSign
{
    Aquarius = 1,
    Pisces = 2,
    Aries = 3,
    Taurus = 4,
    Gemini = 5,
    Cancer = 6,
    Leo = 7,
    Virgo = 8,
    Libra = 9,
    Scorpio = 10,
    Sagittarius = 11,
    Capricorn = 12,
}

/// <summary>
/// 星座判定。分界日期采用通行的公历区间（如双子座 5/21–6/21）：
/// 水瓶 1/20、双鱼 2/19、白羊 3/21、金牛 4/20、双子 5/21、巨蟹 6/22、
/// 狮子 7/23、处女 8/23、天秤 9/23、天蝎 10/24、射手 11/23、摩羯 12/22。
/// 跨年的 1/1–1/19 属于摩羯座（上一年 12/22 起）。
/// </summary>
public static class Zodiac
{
    /// <summary>每个星座的起始日期（含）。摩羯的两个区间在下方单独处理。</summary>
    private static readonly (int Month, int Day, ZodiacSign Sign)[] Starts =
    {
        (1, 20, ZodiacSign.Aquarius),
        (2, 19, ZodiacSign.Pisces),
        (3, 21, ZodiacSign.Aries),
        (4, 20, ZodiacSign.Taurus),
        (5, 21, ZodiacSign.Gemini),
        (6, 22, ZodiacSign.Cancer),
        (7, 23, ZodiacSign.Leo),
        (8, 23, ZodiacSign.Virgo),
        (9, 23, ZodiacSign.Libra),
        (10, 24, ZodiacSign.Scorpio),
        (11, 23, ZodiacSign.Sagittarius),
        (12, 22, ZodiacSign.Capricorn),
    };

    private static readonly string[] ChineseNames =
    {
        "", // 占位，让下标与 ZodiacSign 数值对齐
        "水瓶座",
        "双鱼座",
        "白羊座",
        "金牛座",
        "双子座",
        "巨蟹座",
        "狮子座",
        "处女座",
        "天秤座",
        "天蝎座",
        "射手座",
        "摩羯座",
    };

    /// <summary>根据公历月日判定星座。非法日期返回 null（调用方走回退色）。</summary>
    public static ZodiacSign? FromMonthDay(int month, int day)
    {
        if (month is < 1 or > 12 || day < 1 || day > DaysInMonth(month))
        {
            return null;
        }

        // 1/1–1/19：摩羯座（跨年区间）
        if (month == 1 && day < 20)
        {
            return ZodiacSign.Capricorn;
        }

        var current = ZodiacSign.Capricorn;
        foreach (var (startMonth, startDay, sign) in Starts)
        {
            if (month > startMonth || (month == startMonth && day >= startDay))
            {
                current = sign;
            }
            else
            {
                break;
            }
        }

        return current;
    }

    /// <summary>从 MM-dd 或 yyyy-MM-dd 文本里取月日并判定星座。</summary>
    public static ZodiacSign? FromBirthday(string? birthday)
    {
        if (!TryParseMonthDay(birthday, out var month, out var day))
        {
            return null;
        }

        return FromMonthDay(month, day);
    }

    /// <summary>解析生日文本：支持 MM-dd、M-d、MM/dd、yyyy-MM-dd、yyyy/MM/dd。</summary>
    public static bool TryParseMonthDay(string? birthday, out int month, out int day)
    {
        month = 0;
        day = 0;

        var text = (birthday ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return false;
        }

        var parts = text.Split(
            new[] { '-', '/', '.' },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            return false;
        }

        // 带年份时取后两段；只有月日时取前两段。
        var monthIndex = parts.Length >= 3 ? parts.Length - 2 : 0;
        var dayIndex = parts.Length >= 3 ? parts.Length - 1 : 1;

        return int.TryParse(parts[monthIndex], out month)
               && int.TryParse(parts[dayIndex], out day)
               && month is >= 1 and <= 12
               && day >= 1
               && day <= DaysInMonth(month);
    }

    public static string ToChinese(this ZodiacSign sign)
    {
        var index = (int)sign;
        return index >= 1 && index < ChineseNames.Length ? ChineseNames[index] : "";
    }

    private static int DaysInMonth(int month) => month switch
    {
        1 or 3 or 5 or 7 or 8 or 10 or 12 => 31,
        4 or 6 or 9 or 11 => 30,
        2 => 29, // 只做合法性校验，2/29 是有效生日
        _ => 0,
    };
}
