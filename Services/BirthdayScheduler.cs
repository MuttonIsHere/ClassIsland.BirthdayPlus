using System.Globalization;
using Avalonia.Threading;
using BirthdayPlus.Effects;
using BirthdayPlus.Models;
using BirthdayPlus.Settings;
using Microsoft.Extensions.Hosting;

namespace BirthdayPlus.Services;

/// <summary>
/// 每日调度器：
///   · 平时 20 秒才做一次「现在几点」的比较，不读文件、不联网；
///   · 到达 TriggerTime 且今天还没跑过，才读名单、调 AI、放蛋糕雨；
///   · 宿主启动时如果已过触发时间，可补查一次（可关）；
///   · 手动预览会在若干秒后自动恢复真实状态，避免大屏一直挂着示例寿星。
/// </summary>
public sealed class BirthdayScheduler : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(20);

    private readonly BirthdayPlusSettings _settings;
    private readonly BirthdayRepository _repository;
    private readonly AiBlessingService _ai;
    private readonly BirthdayState _state;
    private readonly BirthdayCacheStore _cache;
    private readonly CakeRainService _rain;
    private readonly FireworksService _fireworks;
    private readonly ZodiacColorService _zodiac;

    private DateOnly? _lastRunDate;
    private int _busy;
    private CancellationTokenSource? _previewCts;

    public BirthdayScheduler(
        BirthdayPlusSettings settings,
        BirthdayRepository repository,
        AiBlessingService ai,
        BirthdayState state,
        BirthdayCacheStore cache,
        CakeRainService rain,
        FireworksService fireworks,
        ZodiacColorService zodiac)
    {
        _settings = settings;
        _repository = repository;
        _ai = ai;
        _state = state;
        _cache = cache;
        _rain = rain;
        _fireworks = fireworks;
        _zodiac = zodiac;
    }

    public bool IsBusy => Volatile.Read(ref _busy) != 0;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();

        try
        {
            RestoreCache();
        }
        catch (Exception ex)
        {
            PluginLog.Warn("恢复今日缓存失败：" + ex.GetType().Name);
        }

        try
        {
            await CatchUpAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            PluginLog.Error("启动补查失败（已忽略）", ex);
        }

        using var timer = new PeriodicTimer(CheckInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await CheckScheduleAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    PluginLog.Error("每日生日检查失败（已忽略）", ex);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 宿主退出
        }

        PluginLog.Info("生日调度器已停止");
    }

    /// <summary>设置页「立即预览」/ 组件点击：生成一份 AI 祝福并放蛋糕雨。</summary>
    public async Task<string> PreviewAsync()
    {
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            return "上一次生日更新还没结束，请稍后再试";
        }

        try
        {
            var today = DateOnly.FromDateTime(DateTime.Now);
            var previous = _state.Snapshot();

            var load = _repository.Load();
            var todays = load.Students
                .Where(s => BirthdayMatcher.IsBirthdayOn(s, today))
                .ToList();

            var isDemo = todays.Count == 0;
            if (isDemo)
            {
                todays = new List<BirthdayStudent>
                {
                    new()
                    {
                        Name = "示例同学",
                        Birthday = today.ToString("MM-dd"),
                        Tags = new[] { "喜欢打篮球", "数学课代表" },
                    },
                };
            }

            var wishes = await _ai.GenerateForStudentsAsync(todays.Take(3).ToList(), CancellationToken.None);

            // 预览只改内存状态，不写 state-cache.json。
            _state.Update(today, todays, wishes, isDemo, DateTime.Now);

            if (_settings.EffectsEnabled)
            {
                await PlayEffectAsync(PrefetchThemeAsync(todays, today));
            }

            if (isDemo)
            {
                SchedulePreviewRestore(previous);
            }

            var aiCount = wishes.Count(w => w.FromAi);
            PluginLog.Info($"手动预览：{string.Join("、", todays.Select(s => s.Name))}，AI {aiCount}/{wishes.Count}");
            return isDemo
                ? $"预览已触发（示例同学，{Math.Max(10, _settings.CakeRainDurationSeconds + 4)} 秒后自动恢复）"
                : $"预览已触发：{string.Join("、", todays.Select(s => s.Name))}";
        }
        catch (Exception ex)
        {
            PluginLog.Error("手动预览失败（已忽略）", ex);
            return "预览失败：" + ex.Message;
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    /// <summary>设置页「重新读取名单」：强制按今天的日期跑一次。</summary>
    public Task<string> RefreshNowAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        return RunDailyAsync(today, playEffect: true, cancellationToken: CancellationToken.None);
    }

    private void RestoreCache()
    {
        var cache = _cache.TryLoad();
        if (cache is null)
        {
            return;
        }

        if (!DateOnly.TryParseExact(cache.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return;
        }

        var today = DateOnly.FromDateTime(DateTime.Now);
        if (date != today)
        {
            return;
        }

        _state.Update(date, cache.Students, cache.Wishes, false, cache.UpdatedAt == default ? DateTime.Now : cache.UpdatedAt, cache.IsMakeUp);
        _lastRunDate = date;
        PluginLog.Info($"已恢复今日生日缓存：{cache.Students.Count} 位寿星" +
                       (cache.IsMakeUp ? "（补发模式）" : ""));
    }

    private async Task CatchUpAsync(CancellationToken cancellationToken)
    {
        if (!_settings.Enabled || !_settings.CatchUpOnStartup)
        {
            return;
        }

        var now = DateTime.Now;
        var today = DateOnly.FromDateTime(now);
        if (_lastRunDate == today)
        {
            return;
        }

        if (now.TimeOfDay < _settings.GetTriggerTime())
        {
            return;
        }

        PluginLog.Info("宿主启动时已过触发时间，补查一次今日生日");
        await RunDailyAsync(today, playEffect: false, cancellationToken: cancellationToken);
    }

    private async Task CheckScheduleAsync(CancellationToken cancellationToken)
    {
        if (!_settings.Enabled)
        {
            return;
        }

        var now = DateTime.Now;
        if (now.TimeOfDay < _settings.GetTriggerTime())
        {
            return;
        }

        var today = DateOnly.FromDateTime(now);
        if (_lastRunDate == today)
        {
            return;
        }

        PluginLog.Info($"到达每日触发时间 {_settings.TriggerTime}，开始检查今日生日");
        await RunDailyAsync(today, playEffect: true, cancellationToken: cancellationToken);
    }

    private async Task<string> RunDailyAsync(
        DateOnly today,
        bool playEffect,
        CancellationToken cancellationToken)
    {
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            return "上一次生日更新还没结束，请稍后再试";
        }

        try
        {
            // 先记日期：即使后续失败也不要在 20 秒后反复重试、反复烧 token。
            _lastRunDate = today;

            var load = _repository.Load();
            if (!string.IsNullOrWhiteSpace(load.Error))
            {
                PluginLog.Warn("名单读取有错误：" + load.Error);
            }

            var monthDay = today.ToString("MM-dd");
            var todays = load.Students
                .Where(s => BirthdayMatcher.IsBirthdayOn(s, today))
                .ToList();
            var isMakeUp = false;

            // 今天没有寿星时，回看上次运行之后错过的生日（周末 / 假期大屏没开）。
            if (todays.Count == 0 && _settings.MakeUpMissedOnStartup)
            {
                var missed = FindMissedBirthdays(load.Students, today);
                if (missed.Count > 0)
                {
                    todays = missed
                        .GroupBy(m => m.Student.Name + "|" + m.Student.Birthday, StringComparer.Ordinal)
                        .Select(g => g.First().Student)
                        .ToList();
                    isMakeUp = true;
                    PluginLog.Info(
                        $"补发模式：{missed[0].Date:MM-dd} ~ {missed[^1].Date:MM-dd} 共 {missed.Count} 条，" +
                        $"涉及 {todays.Count} 位同学（上次运行 {_settings.LastRunDate}）");
                }
            }

            if (todays.Count == 0)
            {
                _state.Update(today, Array.Empty<BirthdayStudent>(), Array.Empty<BirthdayWish>(), false, DateTime.Now);
                _cache.Save(_state.Snapshot());
                PluginLog.Info("今日无生日，保持安静");
                return "今日无生日";
            }

            // 幸运色请求与 AI 生成并行：播特效时基本已就绪，不会凭空多等几秒。
            var themeTask = PrefetchThemeAsync(todays, today);

            IReadOnlyList<BirthdayWish> wishes;
            try
            {
                wishes = await _ai.GenerateForStudentsAsync(todays.Take(3).ToList(), cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                PluginLog.Error("生成 AI 祝福失败，全部回退本地文案", ex);
                wishes = todays.Take(3)
                    .Select(s => new BirthdayWish { Name = s.Name, Text = _ai.BuildFallback(s.Name), FromAi = false })
                    .ToArray();
            }

            _state.Update(today, todays, wishes, false, DateTime.Now, isMakeUp);
            _cache.Save(_state.Snapshot());

            // 补发同样要放特效：这正是「假期回来补一场」的意义。
            if (playEffect || isMakeUp)
            {
                await PlayEffectAsync(themeTask);
            }

            var aiCount = wishes.Count(w => w.FromAi);
            var summary = $"今日寿星：{string.Join("、", todays.Select(s => s.Name))}（AI {aiCount} 条 / 回退 {wishes.Count - aiCount} 条）";
            PluginLog.Info(summary);
            return summary;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return "已取消";
        }
        catch (Exception ex)
        {
            PluginLog.Error("每日生日更新失败（已忽略）", ex);
            return "刷新失败：" + ex.Message;
        }
        finally
        {
            // 记录「最后一次运行日期」，供下次启动计算补发区间。
            try
            {
                var stamp = today.ToString("yyyy-MM-dd");
                if (!string.Equals(_settings.LastRunDate, stamp, StringComparison.Ordinal))
                {
                    _settings.LastRunDate = stamp;
                    _settings.TrySave(PluginPaths.ConfigFolder);
                }
            }
            catch (Exception ex)
            {
                PluginLog.Warn("记录最后运行日期失败（忽略）：" + ex.GetType().Name);
            }

            Volatile.Write(ref _busy, 0);
        }
    }

    /// <summary>
    /// 找出「上次运行之后、今天之前」错过的生日。最多回溯 MakeUpMaxDays 天。
    /// 没有历史记录（首次安装）时不补发，避免突然翻出很久以前的生日。
    /// </summary>
    private List<(BirthdayStudent Student, DateOnly Date)> FindMissedBirthdays(
        IReadOnlyList<BirthdayStudent> students,
        DateOnly today)
    {
        var lastRun = ParseLastRunDate();
        if (!BirthdayMatcher.TryResolveMakeUpRange(lastRun, today, _settings.MakeUpMaxDays, out var from, out var to))
        {
            return new List<(BirthdayStudent, DateOnly)>();
        }

        return BirthdayMatcher.FindInRange(students, from, to);
    }

    private DateOnly? ParseLastRunDate()
        => DateOnly.TryParseExact(
            _settings.LastRunDate ?? "",
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var value)
            ? value
            : null;

    /// <summary>
    /// 按用户选择的模式播放特效，并在播放前做一次内存守门：
    ///   炸屏（&lt;500MB 降级为蛋糕雨）→ 蛋糕雨（&lt;300MB 直接跳过）→ 只显示文字。
    /// </summary>
    /// <param name="themeTask">已提前启动的幸运色任务；null 时不使用主题（默认金色）。</param>
    private async Task PlayEffectAsync(Task<ZodiacTheme?>? themeTask = null)
    {
        try
        {
            if (!_settings.EffectsEnabled || _settings.EffectMode == EffectMode.None)
            {
                PluginLog.Info("生日特效已关闭（总开关或模式为「关闭所有特效」），只显示祝福文字");
                return;
            }

            // 每次播放前读一次可用内存：内存吃紧就降级，绝不让特效把一体机拖死。
            var plan = PerformanceGuard.ResolveMode(
                _settings.EffectMode,
                _settings.AutoDowngradeOnLowMemory ? SystemMemory.GetAvailableBytes() : -1,
                _settings.AutoDowngradeOnLowMemory,
                _settings.CakeRainFps);

            if (!string.IsNullOrWhiteSpace(plan.Reason))
            {
                PluginLog.Info("特效降级：" + plan.Reason);
            }

            switch (plan.Mode)
            {
                case EffectMode.Fireworks:
                    var snapshot = _state.Snapshot();
                    var text = snapshot.CelebrationText;
                    // 副标题：签名 / 担 / 寄语，交给特效层做优雅小字排版。
                    var subtitle = snapshot.ProfileLines;
                    var fireworksSeconds = _settings.FireworksDurationSeconds;
                    var theme = themeTask is null ? null : await themeTask;
                    await Dispatcher.UIThread.InvokeAsync(
                        () => _fireworks.Play(fireworksSeconds, text, theme, subtitle));
                    break;

                case EffectMode.CakeRain:
                    var seconds = Math.Clamp(_settings.CakeRainDurationSeconds, 3, 10);
                    var fps = plan.Fps;
                    await Dispatcher.UIThread.InvokeAsync(() => _rain.Play(seconds, fps));
                    break;

                default:
                    PluginLog.Info("生日特效已跳过：" + plan.Reason);
                    break;
            }
        }
        catch (Exception ex)
        {
            // 特效永远只是锦上添花：失败只记日志，绝不能影响祝福上屏。
            PluginLog.Warn("生日特效播放失败（已忽略）：" + ex.GetType().Name);
        }
    }

    /// <summary>提前启动幸运色请求（与 AI 生成并行）。关闭主题时返回 null 主题。</summary>
    private Task<ZodiacTheme?> PrefetchThemeAsync(IReadOnlyList<BirthdayStudent> students, DateOnly date)
    {
        // 专属色优先级最高：命中就直接用，连星座接口都不请求。
        // 注意这不受 ZodiacThemeEnabled 影响 —— 那是「星座幸运色」的开关，
        // 同学亲手指定的颜色属于个人意图，不该被它悄悄关掉。
        var custom = ZodiacColorService.TryBuildCustomTheme(students);
        if (custom is not null)
        {
            PluginLog.Info("使用同学专属色：" + custom.Describe() + "（已跳过星座幸运色接口）");
            return Task.FromResult<ZodiacTheme?>(custom);
        }

        if (!_settings.ZodiacThemeEnabled)
        {
            return Task.FromResult<ZodiacTheme?>(null);
        }

        var first = students.FirstOrDefault();
        var birthday = first is null ? "" : BirthdayMatcher.ZodiacMonthDayOf(first) ?? "";
        return ResolveThemeAsync(birthday, date);
    }

    /// <summary>取主题，最多等 3 秒；任何失败都回退到该星座的默认色，绝不影响祝福上屏。</summary>
    private async Task<ZodiacTheme?> ResolveThemeAsync(string birthday, DateOnly date)
    {
        try
        {
            var cached = _zodiac.Peek(birthday, date);
            if (cached is not null)
            {
                return cached;
            }

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            return await _zodiac.GetThemeAsync(birthday, date, cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            PluginLog.Warn("星座幸运色不可用（回退默认配色）：" + ex.GetType().Name);
            return null;
        }
    }

    private void SchedulePreviewRestore(BirthdaySnapshot previous)
    {
        _previewCts?.Cancel();
        _previewCts?.Dispose();

        var cts = new CancellationTokenSource();
        _previewCts = cts;
        var seconds = Math.Max(10, Math.Clamp(_settings.CakeRainDurationSeconds, 3, 10) + 4);

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(seconds), cts.Token);
                if (cts.IsCancellationRequested)
                {
                    return;
                }

                _state.Update(previous.Date, previous.Students, previous.Wishes, false, previous.UpdatedAt);
                PluginLog.Info("预览结束，已恢复今日真实状态");
            }
            catch (OperationCanceledException)
            {
                // 被新的预览取代
            }
            catch (Exception ex)
            {
                PluginLog.Warn("恢复预览前状态失败：" + ex.GetType().Name);
            }
        });
    }
}
