namespace BirthdayPlus.Services;

/// <summary>时间解析小工具：只认 HH:mm，容错全角冒号、8:00、0800。</summary>
public static class TimeUtil
{
    public static bool TryParseTimeOfDay(string? text, out TimeSpan value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var raw = text.Trim()
            .Replace('：', ':')
            .Replace('．', '.')
            .Replace(" ", string.Empty);

        int hour;
        int minute;

        if (raw.Contains(':'))
        {
            var parts = raw.Split(':', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2
                || !int.TryParse(parts[0], out hour)
                || !int.TryParse(parts[1], out minute))
            {
                return false;
            }
        }
        else if (raw.Length is 3 or 4 && raw.All(char.IsDigit))
        {
            hour = int.Parse(raw[..^2]);
            minute = int.Parse(raw[^2..]);
        }
        else
        {
            return false;
        }

        if (hour is < 0 or > 23 || minute is < 0 or > 59)
        {
            return false;
        }

        value = new TimeSpan(hour, minute, 0);
        return true;
    }

    public static string Format(TimeSpan value) => $"{value.Hours:00}:{value.Minutes:00}";
}
