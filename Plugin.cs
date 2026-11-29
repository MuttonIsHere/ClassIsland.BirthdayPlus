using BirthdayPlus.Components;
using BirthdayPlus.Effects;
using BirthdayPlus.Services;
using BirthdayPlus.Settings;
using ClassIsland.Core.Abstractions;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Extensions.Registry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace BirthdayPlus;

/// <summary>生日惊喜插件入口。初始化阶段只注册服务 + 读配置，不做任何阻塞/弹窗操作。</summary>
[PluginEntrance]
public sealed class BirthdayPlusPlugin : PluginBase
{
    public override void Initialize(HostBuilderContext context, IServiceCollection services)
    {
        try
        {
            PluginPaths.ConfigFolder = PluginConfigFolder;
            PluginLog.Init(PluginConfigFolder);

            var settings = BirthdayPlusSettings.Load(PluginConfigFolder);

            services.AddSingleton(this);
            services.AddSingleton(settings);
            services.AddSingleton<BirthdayRepository>();
            services.AddSingleton<BirthdayState>();
            services.AddSingleton<BirthdayCacheStore>();
            services.AddSingleton<AiBlessingService>();
            services.AddSingleton<CakeRainService>();
            services.AddSingleton<FireworksService>();
            services.AddSingleton<ZodiacColorService>();
            services.AddSingleton<BirthdayScheduler>();
            services.AddHostedService(provider => provider.GetRequiredService<BirthdayScheduler>());
            services.AddHostedService<WelcomeWizardService>();

            try
            {
                services.AddComponent<BirthdayComponent>();
                PluginLog.Info("组件已注册：「生日惊喜」（主界面 → 组件 里添加）");
            }
            catch (Exception ex)
            {
                PluginLog.Error("注册生日组件失败（其余功能继续工作）", ex);
            }

            try
            {
                services.AddSettingsPage<BirthdayPlusSettingsPage>();
                PluginLog.Info("设置页已注册：设置 → 插件 → 生日惊喜");
            }
            catch (Exception ex)
            {
                PluginLog.Error("注册设置页失败（其余功能继续工作）", ex);
            }

            PluginLog.Info(
                "BirthdayPlus 初始化完成：v1.3.1｜触发 " + settings.TriggerTime +
                "｜名单 " + settings.DataFileName +
                "｜AI " + (settings.IsAiConfigured ? "已配置" : "未配置") +
                "｜蛋糕雨 " + (settings.CakeRainEnabled ? settings.CakeRainDurationSeconds + "s" : "关闭"));
        }
        catch (Exception ex)
        {
            try
            {
                PluginLog.Error("插件初始化异常（已捕获，宿主继续启动）", ex);
            }
            catch
            {
                // ignored
            }
        }
    }
}
