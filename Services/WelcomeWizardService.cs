using Avalonia.Threading;
using BirthdayPlus.Settings;
using Microsoft.Extensions.Hosting;

namespace BirthdayPlus.Services;

/// <summary>
/// 首次安装后弹一次三步欢迎向导；完成或跳过后（WizardCompleted=true）再也不自动弹。
/// 任何失败只记日志，绝不阻塞宿主启动。
/// </summary>
public sealed class WelcomeWizardService : BackgroundService
{
    private readonly BirthdayPlusSettings _settings;
    private readonly BirthdayRepository _repository;
    private readonly AiBlessingService _ai;
    private readonly BirthdayState _state;

    public WelcomeWizardService(
        BirthdayPlusSettings settings,
        BirthdayRepository repository,
        AiBlessingService ai,
        BirthdayState state)
    {
        _settings = settings;
        _repository = repository;
        _ai = ai;
        _state = state;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_settings.WizardCompleted)
        {
            return;
        }

        try
        {
            // 等宿主主界面起来再弹，避免和启动动画 / 初始化抢窗口焦点。
            await Task.Delay(TimeSpan.FromSeconds(2.5), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (_settings.WizardCompleted || stoppingToken.IsCancellationRequested)
        {
            return;
        }

        try
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                try
                {
                    WelcomeWizardWindow.ShowOnce(_settings, _repository, _ai, _state, PluginPaths.ConfigFolder);
                }
                catch (Exception ex)
                {
                    PluginLog.Warn("欢迎向导弹窗失败（已忽略）：" + ex.GetType().Name);
                }
            });
        }
        catch (Exception ex)
        {
            PluginLog.Warn("调度欢迎向导失败（已忽略）：" + ex.GetType().Name);
        }
    }
}
