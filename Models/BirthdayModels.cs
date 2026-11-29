using System.ComponentModel;
using System.Text.Json.Serialization;
using BirthdayPlus.Services;

namespace BirthdayPlus.Models;

/// <summary>
/// 名单里的一位同学。
/// 实现 <see cref="INotifyPropertyChanged"/>，设置页用 ListBox + 数据绑定直接渲染，
/// 不再为每次新增/删除重建整棵 UI 树。
/// </summary>
public sealed class BirthdayStudent : INotifyPropertyChanged
{
    private string _name = "";
    private string _birthday = "";
    private bool _isLunar;
    private DateOnly? _birthDate;
    private string[] _tags = Array.Empty<string>();

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name
    {
        get => _name;
        set
        {
            if (SetField(ref _name, value ?? "", nameof(Name)))
            {
                Raise(nameof(ToString));
            }
        }
    }

    /// <summary>规范化后的生日，格式固定为 MM-dd。农历生日时月日按农历理解。</summary>
    public string Birthday
    {
        get => _birthday;
        set
        {
            if (SetField(ref _birthday, value ?? "", nameof(Birthday)))
            {
                Raise(nameof(BirthdayInput));
            }
        }
    }

    /// <summary>是否农历生日。true 时 Birthday 的月日按农历解释，每天用离线农历表换算。</summary>
    public bool IsLunar
    {
        get => _isLunar;
        set
        {
            if (SetField(ref _isLunar, value, nameof(IsLunar)))
            {
                Raise(nameof(BirthdayInput));
            }
        }
    }

    /// <summary>完整出生日期（含年份）。null 表示只填了 MM-DD，保持「只祝福、不显示年龄」。</summary>
    public DateOnly? BirthDate
    {
        get => _birthDate;
        set
        {
            if (SetField(ref _birthDate, value, nameof(BirthDate)))
            {
                Raise(nameof(BirthdayInput));
            }
        }
    }

    /// <summary>性格标签，例如「喜欢打篮球」「数学课代表」「经常迟到」。</summary>
    public string[] Tags
    {
        get => _tags;
        set
        {
            if (SetField(ref _tags, value ?? Array.Empty<string>(), nameof(Tags)))
            {
                // 外部修改（导入合并、去重）时刷新输入框；用户自己输入走 TagsText，不会触发这里。
                Raise(nameof(TagsText));
                Raise(nameof(TagText));
            }
        }
    }

    /// <summary>
    /// 生日输入框的文本（含「农历」前缀）。解析成功才写回模型；
    /// 输入过程中不反向通知，避免光标跳动；失焦时由设置页校验并格式化。
    /// </summary>
    [JsonIgnore]
    public string BirthdayInput
    {
        get
        {
            var baseValue = _birthDate?.ToString("yyyy-MM-dd") ?? _birthday;
            return _isLunar ? "农历 " + baseValue : baseValue;
        }
        set
        {
            var text = (value ?? string.Empty).Trim();
            if (text.Length == 0)
            {
                SetField(ref _birthday, "", nameof(Birthday));
                SetField(ref _birthDate, null, nameof(BirthDate));
                SetField(ref _isLunar, false, nameof(IsLunar));
                return;
            }

            if (BirthdayRepository.TryParseBirthdayField(text, out var monthDay, out var birthDate, out var isLunar))
            {
                // 直接写字段，不 Raise BirthdayInput，否则会在用户输入时重写文本、光标跳到末尾。
                SetField(ref _birthday, monthDay, nameof(Birthday));
                SetField(ref _birthDate, birthDate, nameof(BirthDate));
                SetField(ref _isLunar, isLunar, nameof(IsLunar));
            }
        }
    }

    /// <summary>标签输入框的文本：顿号拼接；输入时直接写字段，不反向刷新，避免打断输入。</summary>
    [JsonIgnore]
    public string TagsText
    {
        get => string.Join("、", _tags.Where(t => !string.IsNullOrWhiteSpace(t)));
        set
        {
            var tags = BirthdayRepository.SplitTags(value)
                .Where(t => t.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .Take(12)
                .ToArray();
            SetField(ref _tags, tags, nameof(Tags));
        }
    }

    public string TagText => TagsText;

    /// <summary>
    /// 实足年龄：当前年份 − 出生年份，今年生日还没到再减 1。
    /// 2/29 出生者在非闰年：2/28 仍算没过生日，3/1 起算过生日（由月日比较自然得出）。
    /// 农历生日请使用 <see cref="BirthdayMatcher.AgeOf"/>（按农历年计算）。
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

    private bool SetField<T>(ref T field, T value, string propertyName)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        Raise(propertyName);
        return true;
    }

    private void Raise(string propertyName)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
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

    /// <summary>补发模式：周末 / 假期没开机，今天补发错过的祝福。</summary>
    public bool IsMakeUp { get; set; }

    public DateTime UpdatedAt { get; set; }

    public bool HasBirthday => Students.Count > 0;

    public string Names => string.Join("、", Students.Select(s => s.Name).Where(n => !string.IsNullOrWhiteSpace(n)));

    /// <summary>
    /// 组件标题：
    ///   · 有人填了出生年份：显示「祝张三（17岁）、李四同学生日快乐！」；
    ///   · 全员只有 MM-DD：保持「张三 生日快乐」；
    ///   · 全员农历：把「生日快乐」换成「农历生日快乐」；
    ///   · 混合日历时，农历同学名字后加「·农历」；
    ///   · 补发模式加前缀「周末错过的祝福：」。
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
            var allLunar = Students.All(s => s.IsLunar);
            var hasLunar = Students.Any(s => s.IsLunar);
            var hasAge = Students.Any(s => BirthdayMatcher.AgeOf(s, today) is not null);

            string body;
            if (!hasAge)
            {
                body = $"{Names} 生日快乐";
            }
            else
            {
                var parts = Students.Select(s =>
                {
                    var label = BirthdayMatcher.AgeOf(s, today) is int age
                        ? $"{s.Name}（{age}岁）"
                        : s.Name;
                    return hasLunar && !allLunar && s.IsLunar ? label + "·农历" : label;
                });
                body = $"祝{string.Join("、", parts)}同学生日快乐！";
            }

            if (allLunar)
            {
                body = body.Replace("生日快乐", "农历生日快乐");
            }

            return IsMakeUp ? "周末错过的祝福：" + body : body;
        }
    }
}

/// <summary>持久化到 state-cache.json 的当日结果，宿主重启后不必重新烧 token。</summary>
public sealed class BirthdayCache
{
    public string Date { get; set; } = "";
    public List<BirthdayStudent> Students { get; set; } = new();
    public List<BirthdayWish> Wishes { get; set; } = new();
    public bool IsMakeUp { get; set; }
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
