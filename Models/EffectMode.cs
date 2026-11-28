namespace BirthdayPlus.Models;

/// <summary>生日特效模式。老师在设置页自己选，性能不够时还会自动降级。</summary>
public enum EffectMode
{
    /// <summary>全屏炸屏：中心冲击波 + 粒子爆发 + 文字 Q 弹，高配机首选。</summary>
    Fireworks = 0,

    /// <summary>轻量蛋糕雨：纯 Emoji，不耗显存，稳如老狗。</summary>
    CakeRain = 1,

    /// <summary>关闭所有特效：只显示极简文字卡片，绝不打扰上课。</summary>
    None = 2,
}
