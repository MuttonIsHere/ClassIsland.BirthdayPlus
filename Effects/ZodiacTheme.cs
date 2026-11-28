using Avalonia.Media;
using BirthdayPlus.Models;

namespace BirthdayPlus.Effects;

/// <summary>一次生日派对使用的星座主题色。</summary>
public sealed class ZodiacTheme
{
    /// <summary>星座中文名，例如「双子座」。生日无法解析时为空。</summary>
    public string SignName { get; init; } = "";

    /// <summary>幸运色原名（来自 API，通常是「草根白」「宝石蓝」这类词）。</summary>
    public string ColorName { get; init; } = "";

    /// <summary>最终用于渲染的主题色：已按亮度校正，暗色会调亮、过亮会压暗。</summary>
    public Color Color { get; init; } = Color.Parse("#FFD166");

    /// <summary>高光色：文字渐变末端、粒子白核、冲击波亮边，保证比主题色更亮。</summary>
    public Color Accent { get; init; } = Color.Parse("#FFF3D6");

    /// <summary>中心径向光晕的不透明度。颜色越亮，透明度越低，避免压住文字。</summary>
    public double AuraOpacity { get; init; } = 0.26;

    /// <summary>true = 来自免费运势 API；false = 本地回退色。</summary>
    public bool FromApi { get; init; }

    /// <summary>颜色来源说明（写入日志，便于排查「为什么今天不紫了」）。</summary>
    public string Source { get; init; } = "";

    /// <summary>日志用的一行摘要。</summary>
    public string Describe()
        => $"{SignName} · {ColorName} · #{Color.R:X2}{Color.G:X2}{Color.B:X2}" +
           $"(光晕 {AuraOpacity:P0}, {Source})";
}
