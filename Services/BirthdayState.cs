using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using BirthdayPlus.Models;

namespace BirthdayPlus.Services;

/// <summary>
/// 今日生日状态（单例）。组件订阅 Changed 事件刷新； scheduler 负责写入。
/// 快照是不可变对象，跨线程读取安全。
/// </summary>
public sealed class BirthdayState
{
    private readonly object _sync = new();
    private BirthdaySnapshot _snapshot = new()
    {
        Date = DateOnly.FromDateTime(DateTime.Today),
    };

    public event EventHandler? Changed;

    public BirthdaySnapshot Snapshot()
    {
        lock (_sync)
        {
            return _snapshot;
        }
    }

    public void Update(
        DateOnly date,
        IReadOnlyList<BirthdayStudent> students,
        IReadOnlyList<BirthdayWish> wishes,
        bool isPreview,
        DateTime updatedAt,
        bool isMakeUp = false)
    {
        lock (_sync)
        {
            _snapshot = new BirthdaySnapshot
            {
                Date = date,
                Students = students.ToArray(),
                Wishes = wishes.ToArray(),
                IsPreview = isPreview,
                IsMakeUp = isMakeUp,
                UpdatedAt = updatedAt,
            };
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>设置页保存后让组件重读设置（比如「无寿星时隐藏」）。</summary>
    public void NotifyChanged() => Changed?.Invoke(this, EventArgs.Empty);
}

/// <summary>当日结果缓存。宿主重启后直接复用，不再重复调用 AI。</summary>
public sealed class BirthdayCacheStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string CachePath => Path.Combine(PluginPaths.ConfigFolder, "state-cache.json");

    public BirthdayCache? TryLoad()
    {
        try
        {
            if (!File.Exists(CachePath))
            {
                return null;
            }

            var json = File.ReadAllText(CachePath, Encoding.UTF8);
            var cache = JsonSerializer.Deserialize<BirthdayCache>(json, JsonOptions);
            if (cache is null
                || !DateOnly.TryParseExact(cache.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            {
                return null;
            }

            return cache;
        }
        catch (Exception ex)
        {
            PluginLog.Warn("读取 state-cache.json 失败：" + ex.GetType().Name);
            return null;
        }
    }

    public void Save(BirthdaySnapshot snapshot)
    {
        if (snapshot.IsPreview)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(PluginPaths.ConfigFolder);
            var cache = new BirthdayCache
            {
                Date = snapshot.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Students = snapshot.Students.ToList(),
                Wishes = snapshot.Wishes.ToList(),
                IsMakeUp = snapshot.IsMakeUp,
                UpdatedAt = snapshot.UpdatedAt,
            };

            var json = JsonSerializer.Serialize(cache, JsonOptions);
            var path = CachePath;
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            File.Move(tmp, path, true);
        }
        catch (Exception ex)
        {
            PluginLog.Warn("写入 state-cache.json 失败：" + ex.GetType().Name);
        }
    }
}
