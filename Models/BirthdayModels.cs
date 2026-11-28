namespace BirthdayPlus.Models;

/// <summary>名单里的一位同学。</summary>
public sealed class BirthdayStudent
{
    public string Name { get; set; } = "";

    /// <summary>规范化后的生日，格式固定为 MM-dd。</summary>
    public string Birthday { get; set; } = "";

    /// <summary>完整出生日期（含年份）。null 表示只填了 MM-DD，保持「只祝福、不显示年龄」。</summary>
    public DateOnly? BirthDate { get; set; }

    /// <summary>性格标签，例如「喜欢打篮球」「数学课代表」「经常迟到」。</summary>
    public string[] Tags { get; set; } = Array.Empty<string>();

    public string TagText => string.Join("、", Tags.Where(t => !string.IsNullOrWhiteSpace(t)));

    /// <summary>
    /// 实足年龄：当前年份 − 出生年份，今年生日还没到再减 1。
    /// 2/29 出生者在非闰年：2/28 仍算没过生日，3/1 起算过生日（由月日比较自然得出）。
    /// 未来日期或异常年份返回 null。
    /// </summary>
    public int? AgeAt(DateOnly today)
    {
        if (BirthDate is not { } birth || birth > today)
        {
            return null;
        }

        var age = today.Year - birth.Year;
        if (today.Month < birth.Month || (today.Month == birth.Month && today.Day < birth.Day))
        {
            age--;
        }

        return age is >= 0 and <= 150 ? age : null;
    }

    public override string ToString() => string.IsNullOrWhiteSpace(Name) ? "?" : Name;
}

/// <summary>一条生日祝福。</summary>
public sealed class BirthdayWish
{
    public string Name { get; set; } = "";
    public string Text { get; set; } = "";

    /// <summary>true = 云端 AI 生成；false = 本地内置文案回退。</summary>
    public bool FromAi { get; set; }
}

/// <summary>组件和设置页共用的只读快照。</summary>
public sealed class BirthdaySnapshot
{
    public DateOnly Date { get; set; }
    public IReadOnlyList<BirthdayStudent> Students { get; set; } = Array.Empty<BirthdayStudent>();
    public IReadOnlyList<BirthdayWish> Wishes { get; set; } = Array.Empty<BirthdayWish>();
    public bool IsPreview { get; set; }
    public DateTime UpdatedAt { get; set; }

    public bool HasBirthday => Students.Count > 0;

    public string Names => string.Join("、", Students.Select(s => s.Name).Where(n => !string.IsNullOrWhiteSpace(n)));

    /// <summary>
    /// 组件标题：有人填了出生年份时显示「祝张三（17岁）、李四同学生日快乐！」；
    /// 全员只有 MM-DD 时保持原来的「张三 生日快乐」。
    /// </summary>
    public string CelebrationText
    {
        get
        {
            if (Students.Count == 0)
            {
                return "";
            }

            var today = DateOnly.FromDateTime(DateTime.Today);
            var hasAge = Students.Any(s => s.AgeAt(today) is not null);
            if (!hasAge)
            {
                return $"{Names} 生日快乐";
            }

            var parts = Students.Select(s =>
                s.AgeAt(today) is int age ? $"{s.Name}（{age}岁）" : s.Name);
            return $"祝{string.Join("、", parts)}同学生日快乐！";
        }
    }
}

/// <summary>持久化到 state-cache.json 的当日结果，宿主重启后不必重新烧 token。</summary>
public sealed class BirthdayCache
{
    public string Date { get; set; } = "";
    public List<BirthdayStudent> Students { get; set; } = new();
    public List<BirthdayWish> Wishes { get; set; } = new();
    public DateTime UpdatedAt { get; set; }
}

/// <summary>名单读取结果（错误不抛异常，交给设置页展示）。</summary>
public sealed class BirthdayLoadResult
{
    public IReadOnlyList<BirthdayStudent> Students { get; init; } = Array.Empty<BirthdayStudent>();
    public string? Error { get; init; }
    public string Path { get; init; } = "";
    public bool FileCreated { get; init; }
}
