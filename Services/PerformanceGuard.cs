using System.Runtime.InteropServices;
using BirthdayPlus.Models;

namespace BirthdayPlus.Services;

/// <summary>一次生日特效的最终执行计划：实际模式、帧率、降级原因。</summary>
public sealed record EffectPlan(EffectMode Mode, int Fps, string Reason);

/// <summary>
/// 生日特效的性能守门员。教室一体机内存吃紧时，宁可只看祝福文字，也不能让全屏特效把机器拖垮。
/// 阈值（与设置页文案保持一致）：
///   · 可用内存 &lt; 300MB：跳过所有特效，只显示文字；
///   · 300–500MB：全屏炸屏降级为轻量蛋糕雨，蛋糕雨最高 30fps；
///   · ≥ 500MB：按用户选择的模式与帧率执行。
/// </summary>
public static class PerformanceGuard
{
    public const long LowMemoryBytes = 300L * 1024 * 1024;
    public const long FireworksDowngradeBytes = 500L * 1024 * 1024;
    public const int DowngradedFps = 30;
    public const int DefaultFps = 60;

    /// <summary>只允许 30 / 60 / 120 三档，异常值回落到默认 60。</summary>
    public static int NormalizeFps(int fps) => fps switch
    {
        120 => 120,
        30 => 30,
        _ => DefaultFps,
    };

    /// <summary>
    /// 根据可用内存、用户开关与请求的模式给出最终执行计划。
    /// availableBytes &lt;= 0 表示读不到（非 Windows / 调用失败），此时不做任何降级。
    /// </summary>
    public static EffectPlan ResolveMode(
        EffectMode requested,
        long availableBytes,
        bool autoDowngrade,
        int requestedFps)
    {
        var fps = NormalizeFps(requestedFps);

        if (requested == EffectMode.None)
        {
            return new EffectPlan(EffectMode.None, fps, "");
        }

        if (!autoDowngrade || availableBytes <= 0)
        {
            return new EffectPlan(requested, fps, "");
        }

        if (availableBytes < LowMemoryBytes)
        {
            var mb = availableBytes / (1024 * 1024);
            return new EffectPlan(
                EffectMode.None,
                fps,
                $"可用内存仅 {mb} MB（低于 300 MB），已跳过所有特效，只显示祝福文字");
        }

        if (availableBytes < FireworksDowngradeBytes)
        {
            var mb = availableBytes / (1024 * 1024);
            if (requested == EffectMode.Fireworks)
            {
                return new EffectPlan(
                    EffectMode.CakeRain,
                    DowngradedFps,
                    $"可用内存 {mb} MB（低于 500 MB），全屏炸屏已降级为轻量蛋糕雨（{DowngradedFps}fps）");
            }

            var downgraded = Math.Min(fps, DowngradedFps);
            return new EffectPlan(
                requested,
                downgraded,
                $"可用内存 {mb} MB，轻量蛋糕雨已降到 {downgraded}fps");
        }

        return new EffectPlan(requested, fps, "");
    }
}

/// <summary>读取系统可用物理内存。读不到时返回 -1，调用方应视为「不判断」。</summary>
public static class SystemMemory
{
    public static long GetAvailableBytes()
    {
        if (!OperatingSystem.IsWindows())
        {
            return -1;
        }

        try
        {
            var status = new MemoryStatusEx
            {
                dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>(),
            };

            return GlobalMemoryStatusEx(ref status) ? (long)status.ullAvailPhys : -1;
        }
        catch
        {
            return -1;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailableVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);
}
