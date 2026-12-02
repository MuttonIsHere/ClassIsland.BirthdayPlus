using Avalonia.Media;
using BirthdayPlus.Models;

namespace BirthdayPlus.Effects;

/// <summary>
/// 中文颜色名 → RGB 的映射与亮度校正。
/// 免费运势接口返回的是「草根白」「宝石蓝」「梅子青」这类带修饰词的颜色名，
/// 所以采用「精确表 → 去「色」后缀 → 关键词（按长度降序）」三级匹配，最后回退到星座默认色。
/// </summary>
public static class ZodiacPalette
{
    public const string FallbackName = "暖金";

    private static readonly Color FallbackColor = Color.Parse("#FFD166");

    /// <summary>精确匹配表：覆盖常见中文颜色名与 API 里出现过的诗意色名。</summary>
    private static readonly Dictionary<string, Color> Exact = new(StringComparer.OrdinalIgnoreCase)
    {
        // 红
        ["红"] = Color.Parse("#E53935"),
        ["大红"] = Color.Parse("#D32F2F"),
        ["正红"] = Color.Parse("#D32F2F"),
        ["樱桃红"] = Color.Parse("#D32F2F"),
        ["朱红"] = Color.Parse("#E64A19"),
        ["绯红"] = Color.Parse("#C2185B"),
        ["丹红"] = Color.Parse("#C62828"),
        ["酒红"] = Color.Parse("#8E2A3C"),
        ["枣红"] = Color.Parse("#7B2D26"),
        ["砖红"] = Color.Parse("#B33A2B"),
        ["胭脂红"] = Color.Parse("#C2185B"),
        ["石榴红"] = Color.Parse("#D93B3B"),
        ["珊瑚红"] = Color.Parse("#FF6F61"),
        ["番茄红"] = Color.Parse("#FF6347"),
        ["玫瑰红"] = Color.Parse("#E91E63"),
        ["浅莲红"] = Color.Parse("#F2A0B5"),
        // 粉
        ["粉"] = Color.Parse("#F48FB1"),
        ["粉红"] = Color.Parse("#F48FB1"),
        ["桃粉"] = Color.Parse("#FFB6C1"),
        ["樱花粉"] = Color.Parse("#FFD1DC"),
        ["藕粉"] = Color.Parse("#E6C2C8"),
        ["玫瑰粉"] = Color.Parse("#F4A6C8"),
        // 橙
        ["橙"] = Color.Parse("#FB8C00"),
        ["橙色"] = Color.Parse("#FB8C00"),
        ["橘"] = Color.Parse("#FB8C00"),
        ["橘黄"] = Color.Parse("#FFA726"),
        ["杏橙"] = Color.Parse("#F2A65A"),
        ["金杏橙"] = Color.Parse("#F5A623"),
        ["蜜橙"] = Color.Parse("#FFA726"),
        ["南瓜橙"] = Color.Parse("#E67E22"),
        ["琥珀"] = Color.Parse("#FFB300"),
        ["琥珀金"] = Color.Parse("#FFB300"),
        // 黄
        ["黄"] = Color.Parse("#FFD54F"),
        ["明黄"] = Color.Parse("#FFE066"),
        ["稻草黄"] = Color.Parse("#E8CF8D"),
        ["柠檬黄"] = Color.Parse("#FFF176"),
        ["鹅黄"] = Color.Parse("#F7E6A6"),
        ["米黄"] = Color.Parse("#F5E6B8"),
        ["姜黄"] = Color.Parse("#D4A017"),
        ["金"] = Color.Parse("#FFD700"),
        ["金色"] = Color.Parse("#FFD700"),
        ["暖金"] = Color.Parse("#FFD166"),
        ["香槟金"] = Color.Parse("#F7E7CE"),
        // 绿
        ["绿"] = Color.Parse("#43A047"),
        ["草绿"] = Color.Parse("#7CB342"),
        ["嫩芽绿"] = Color.Parse("#A8D08D"),
        ["橄榄绿"] = Color.Parse("#6B8E23"),
        ["薄荷绿"] = Color.Parse("#98E4C1"),
        ["松绿"] = Color.Parse("#2E7D32"),
        ["墨绿"] = Color.Parse("#1B4D3E"),
        ["翠绿"] = Color.Parse("#00A86B"),
        ["玉绿"] = Color.Parse("#7FBF9F"),
        ["梅子青"] = Color.Parse("#7FA88C"),
        ["青瓷"] = Color.Parse("#9BBFA8"),
        ["青瓷绿"] = Color.Parse("#9BBFA8"),
        // 青
        ["青"] = Color.Parse("#26C6DA"),
        ["青色"] = Color.Parse("#26C6DA"),
        ["湖青"] = Color.Parse("#4DD0E1"),
        ["天青"] = Color.Parse("#7FD8E8"),
        // 蓝
        ["蓝"] = Color.Parse("#1E88E5"),
        ["蓝色"] = Color.Parse("#1E88E5"),
        ["天蓝"] = Color.Parse("#87CEEB"),
        ["天蓝色"] = Color.Parse("#87CEEB"),
        ["湖蓝"] = Color.Parse("#4FC3F7"),
        ["冰蓝"] = Color.Parse("#A5D8F3"),
        ["宝石蓝"] = Color.Parse("#1565C0"),
        ["藏蓝"] = Color.Parse("#1A237E"),
        ["深海蓝"] = Color.Parse("#0B3D5C"),
        ["牛仔蓝"] = Color.Parse("#5B7DB1"),
        ["月光蓝"] = Color.Parse("#9FD8E8"),
        ["星蓝"] = Color.Parse("#4CC9F0"),
        // 紫
        ["紫"] = Color.Parse("#8E24AA"),
        ["紫色"] = Color.Parse("#8E24AA"),
        ["水晶紫"] = Color.Parse("#E0B0FF"),
        ["薰衣草紫"] = Color.Parse("#B57EDC"),
        ["薰衣草"] = Color.Parse("#B57EDC"),
        ["葡萄紫"] = Color.Parse("#6A1B9A"),
        ["丁香紫"] = Color.Parse("#C8A2C8"),
        ["紫罗兰"] = Color.Parse("#7F5AF0"),
        ["梦幻紫"] = Color.Parse("#C77DFF"),
        ["深紫"] = Color.Parse("#9B5DE5"),
        // 白
        ["白"] = Color.Parse("#F5F5F5"),
        ["白色"] = Color.Parse("#F5F5F5"),
        ["奶油白"] = Color.Parse("#FFF8DC"),
        ["玉石白"] = Color.Parse("#F0F4E8"),
        ["草根白"] = Color.Parse("#EDEBDD"),
        ["象牙白"] = Color.Parse("#FFFFF0"),
        ["珍珠白"] = Color.Parse("#F8F6F2"),
        ["雪白"] = Color.Parse("#FAFAFA"),
        ["月光白"] = Color.Parse("#F2F4F7"),
        // 黑 / 灰 / 银
        ["黑"] = Color.Parse("#212121"),
        ["黑色"] = Color.Parse("#212121"),
        ["墨黑"] = Color.Parse("#14161A"),
        ["炭灰"] = Color.Parse("#4A4A4A"),
        ["灰"] = Color.Parse("#9E9E9E"),
        ["灰色"] = Color.Parse("#9E9E9E"),
        ["银灰"] = Color.Parse("#C0C0C0"),
        ["雾灰"] = Color.Parse("#B0B8BF"),
        ["银"] = Color.Parse("#C0C0C0"),
        ["银色"] = Color.Parse("#C0C0C0"),
        // 棕 / 米
        ["棕"] = Color.Parse("#795548"),
        ["棕色"] = Color.Parse("#795548"),
        ["褐"] = Color.Parse("#795548"),
        ["咖啡"] = Color.Parse("#6F4E37"),
        ["咖啡色"] = Color.Parse("#6F4E37"),
        ["焦糖"] = Color.Parse("#A0522D"),
        ["驼色"] = Color.Parse("#C19A6B"),
        ["卡其"] = Color.Parse("#C3B091"),
        ["大地色"] = Color.Parse("#9C7A54"),
        ["米"] = Color.Parse("#F5F5DC"),
        ["米色"] = Color.Parse("#F5F5DC"),
    };

    /// <summary>关键词兜底（按长度降序匹配，保证「宝石蓝」优先于「蓝」）。</summary>
    private static readonly (string Key, string Hex)[] KeywordSource =
    {
        ("水晶紫", "#E0B0FF"), ("薰衣草", "#B57EDC"), ("紫罗兰", "#7F5AF0"),
        ("葡萄紫", "#6A1B9A"), ("丁香", "#C8A2C8"), ("宝石蓝", "#1565C0"),
        ("深海", "#0B3D5C"), ("牛仔", "#5B7DB1"), ("湖蓝", "#4FC3F7"),
        ("天蓝", "#87CEEB"), ("冰蓝", "#A5D8F3"), ("藏蓝", "#1A237E"),
        ("橄榄", "#6B8E23"), ("薄荷", "#98E4C1"), ("嫩芽", "#A8D08D"),
        ("草根", "#EDEBDD"), ("梅子", "#7FA88C"), ("青瓷", "#9BBFA8"),
        ("翠绿", "#00A86B"), ("墨绿", "#1B4D3E"), ("松绿", "#2E7D32"),
        ("樱桃", "#D32F2F"), ("珊瑚", "#FF6F61"), ("石榴", "#D93B3B"),
        ("酒红", "#8E2A3C"), ("砖红", "#B33A2B"), ("枣红", "#7B2D26"),
        ("胭脂", "#C2185B"), ("番茄", "#FF6347"), ("玫瑰", "#E91E63"),
        ("金杏", "#F5A623"), ("琥珀", "#FFB300"), ("蜜橙", "#FFA726"),
        ("南瓜", "#E67E22"), ("稻草", "#E8CF8D"), ("柠檬", "#FFF176"),
        ("鹅黄", "#F7E6A6"), ("米黄", "#F5E6B8"), ("姜黄", "#D4A017"),
        ("香槟", "#F7E7CE"), ("奶油", "#FFF8DC"), ("玉石", "#F0F4E8"),
        ("象牙", "#FFFFF0"), ("珍珠", "#F8F6F2"), ("雪白", "#FAFAFA"),
        ("月光", "#F2F4F7"), ("焦糖", "#A0522D"), ("卡其", "#C3B091"),
        ("驼", "#C19A6B"), ("咖啡", "#6F4E37"), ("银灰", "#C0C0C0"),
        ("雾灰", "#B0B8BF"), ("炭灰", "#4A4A4A"), ("樱花", "#FFD1DC"),
        ("桃", "#FFB6C1"), ("莲", "#F2A0B5"), ("杏", "#F2A65A"),
        ("橙", "#FB8C00"), ("橘", "#FB8C00"), ("红", "#E53935"),
        ("粉", "#F48FB1"), ("黄", "#FFD54F"), ("绿", "#43A047"),
        ("青", "#26C6DA"), ("蓝", "#1E88E5"), ("紫", "#8E24AA"),
        ("白", "#F5F5F5"), ("黑", "#212121"), ("灰", "#9E9E9E"),
        ("棕", "#795548"), ("褐", "#795548"), ("金", "#FFD700"),
        ("银", "#C0C0C0"), ("米", "#F5F5DC"), ("墨", "#14161A"),
        ("丹", "#C62828"), ("赤", "#D32F2F"), ("碧", "#00A86B"),
        ("黛", "#4A4458"), ("苍", "#8FA6A0"),
    };

    private static readonly (string Key, string Hex)[] Keywords =
        KeywordSource.OrderByDescending(k => k.Key.Length).ToArray();

    /// <summary>每个星座的回退色：API 挂了也有专属观感，而不是全场一片金。</summary>
    private static readonly Dictionary<ZodiacSign, (string Name, string Hex)> SignDefaults = new()
    {
        [ZodiacSign.Aquarius] = ("天青蓝", "#6FA8DC"),
        [ZodiacSign.Pisces] = ("梦幻紫", "#C77DFF"),
        [ZodiacSign.Aries] = ("珊瑚红", "#FF6B6B"),
        [ZodiacSign.Taurus] = ("嫩芽绿", "#7BC67E"),
        [ZodiacSign.Gemini] = ("暖金", "#FFD166"),
        [ZodiacSign.Cancer] = ("月光蓝", "#9FD8E8"),
        [ZodiacSign.Leo] = ("琥珀橙", "#FFA94D"),
        [ZodiacSign.Virgo] = ("橄榄绿", "#B8C6A0"),
        [ZodiacSign.Libra] = ("玫瑰粉", "#F4A6C8"),
        [ZodiacSign.Scorpio] = ("深紫", "#9B5DE5"),
        [ZodiacSign.Sagittarius] = ("星蓝", "#4CC9F0"),
        [ZodiacSign.Capricorn] = ("驼色", "#C1A57B"),
    };

    /// <summary>把颜色名解析成 RGB。支持 #RRGGBB、精确名、去「色」后缀、关键词兜底。</summary>
    public static bool TryResolveColor(string? name, out Color color)
    {
        color = default;

        var text = (name ?? string.Empty).Trim().Trim('"', '\'', '，', ',', '。', '.', ' ');
        if (text.Length == 0)
        {
            return false;
        }

        if (text[0] == '#' && text.Length is 4 or 7 or 9)
        {
            try
            {
                color = Color.Parse(text);
                return true;
            }
            catch
            {
                // 落到下面的名字匹配
            }
        }

        if (Exact.TryGetValue(text, out color))
        {
            return true;
        }

        var withoutSuffix = text.EndsWith("色", StringComparison.Ordinal) && text.Length > 1
            ? text[..^1]
            : text;

        if (!string.Equals(withoutSuffix, text, StringComparison.Ordinal)
            && Exact.TryGetValue(withoutSuffix, out color))
        {
            return true;
        }

        foreach (var (key, hex) in Keywords)
        {
            if (text.Contains(key, StringComparison.Ordinal)
                || withoutSuffix.Contains(key, StringComparison.Ordinal))
            {
                color = Color.Parse(hex);
                return true;
            }
        }

        return false;
    }

    /// <summary>用颜色名 + 星座构造主题；颜色名解析失败时用该星座的默认回退色。</summary>
    public static ZodiacTheme Build(ZodiacSign? sign, string? colorName, bool fromApi, string source)
    {
        var hasName = TryResolveColor(colorName, out var raw);

        var usedName = hasName
            ? (colorName ?? string.Empty).Trim()
            : DefaultColorName(sign);
        var baseColor = hasName ? raw : DefaultColor(sign);

        var color = NormalizeByLuminance(baseColor);
        var luminance = Luminance(color);

        // 用户要求：亮色降低透明度、暗色调亮。这里按最终亮度分档，保证文字永远压得住背景。
        var aura = luminance switch
        {
            < 0.40 => 0.40,
            < 0.58 => 0.34,
            < 0.74 => 0.28,
            < 0.86 => 0.22,
            _ => 0.17,
        };

        var accent = LiftTo(Mix(color, Colors.White, 0.58), 0.78);

        return new ZodiacTheme
        {
            SignName = sign?.ToChinese() ?? "",
            ColorName = usedName,
            Color = color,
            Accent = accent,
            AuraOpacity = aura,
            FromApi = fromApi && hasName,
            Source = source,
        };
    }

    /// <summary>
    /// 只接受 Hex（#RGB / #RRGGBB / #AARRGGBB，可省略 #），不接受「宝石蓝」这类颜色名。
    /// 专属色必须是用户明确指定的精确值，不能被关键词联想悄悄改掉。
    /// </summary>
    public static bool TryParseHex(string? hex, out Color color)
    {
        color = default;
        var text = (hex ?? "").Trim().Trim('"', '\'', '，', ',', ' ', '；', ';');
        if (text.Length == 0)
        {
            return false;
        }

        if (text[0] != '#')
        {
            text = "#" + text;
        }

        var body = text[1..];
        if (body.Length == 3 && body.All(Uri.IsHexDigit))
        {
            body = string.Concat(body.Select(c => new string(c, 2)));
        }
        else if (body.Length == 8 && body.All(Uri.IsHexDigit))
        {
            body = body[2..];
        }

        if (body.Length != 6 || !body.All(Uri.IsHexDigit))
        {
            return false;
        }

        try
        {
            color = Color.Parse("#" + body);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 用同学指定的专属色构造主题：完全跳过星座幸运色接口。
    /// 只做最低限度的可读性保护（过暗提亮、过亮压暗），色相保持不变 ——
    /// 否则填一个纯黑会让整屏全黑、文字彻底看不见。
    /// </summary>
    public static ZodiacTheme BuildCustom(Color color, string source = "custom")
    {
        var normalized = NormalizeByLuminance(color);
        var luminance = Luminance(normalized);

        var aura = luminance switch
        {
            < 0.40 => 0.40,
            < 0.58 => 0.34,
            < 0.74 => 0.28,
            < 0.86 => 0.22,
            _ => 0.17,
        };

        var accent = LiftTo(Mix(normalized, Colors.White, 0.58), 0.78);

        return new ZodiacTheme
        {
            SignName = "",
            ColorName = "专属色",
            Color = normalized,
            Accent = accent,
            AuraOpacity = aura,
            FromApi = false,
            Source = source,
        };
    }

    public static Color DefaultColor(ZodiacSign? sign)
        => sign is { } value && SignDefaults.TryGetValue(value, out var entry)
            ? Color.Parse(entry.Hex)
            : FallbackColor;

    public static string DefaultColorName(ZodiacSign? sign)
        => sign is { } value && SignDefaults.TryGetValue(value, out var entry)
            ? entry.Name
            : FallbackName;

    /// <summary>Rec.709 相对亮度，0（黑）~1（白）。</summary>
    public static double Luminance(Color color)
        => (0.2126 * color.R + 0.7152 * color.G + 0.0722 * color.B) / 255.0;

    /// <summary>线性混色：t=0 返回 a，t=1 返回 b。</summary>
    public static Color Mix(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb(
            (byte)Math.Round(a.A + (b.A - a.A) * t),
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }

    /// <summary>暗色调亮：低于 0.34 时向白色逐级混合到 0.52 左右，保留色相。</summary>
    private static Color NormalizeByLuminance(Color color)
    {
        var luminance = Luminance(color);
        if (luminance < 0.34)
        {
            return LiftTo(color, 0.52);
        }

        // 过亮（接近纯白）时压一点，避免整屏发灰、文字对比不足。
        return luminance > 0.90 ? Mix(color, Color.Parse("#0A0812"), 0.12) : color;
    }

    /// <summary>
    /// 向白色精确混合到目标亮度：混合 t 后亮度约为 L + t·(1−L)，
    /// 反解 t 一次到位，避免逐次混合冲过头、把「藏蓝」调成「天蓝」。
    /// </summary>
    private static Color LiftTo(Color color, double target)
    {
        var luminance = Luminance(color);
        if (luminance >= target || luminance >= 0.999)
        {
            return color;
        }

        var t = Math.Clamp((target - luminance) / (1 - luminance), 0, 1);
        return Mix(color, Colors.White, t);
    }
}
