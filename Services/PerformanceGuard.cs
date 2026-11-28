using System.Runtime.InteropServices;

namespace BirthdayPlus.Services;

/// <summary>一次蛋糕雨的最终执行计划：是否跳过、用多少 fps、为什么。</summary>
public sealed record EffectPlan(bool SkipEffect, int Fps, string Reason);

/// <summary>
/// 蛋糕雨的性能守门员。教室一体机内存吃紧时，宁可只看祝福文字，也不能让全屏特效把机器拖垮。
/// 阈值：可用内存 &lt; 300MB 直接跳过；300–600MB 降到 30fps；其余用用户选择的帧率。
/// </summary>
public static class PerformanceGuard
{
    public const long LowMemoryBytes = 300L * 1024 * 1024;
    public const long DowngradeBytes = 600L * 1024 * 1024;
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
    /// 根据可用内存与用户开关给出执行计划。
    /// availableBytes &lt;= 0 表示读不到（非 Windows / 调用失败），此时不做任何降级。
    /// </summary>
    public static EffectPlan Resolve(long availableBytes, bool autoDowngrade, int requestedFps)
    {
        var fps = NormalizeFps(requestedFps);

        if (!autoDowngrade || availableBytes <= 0)
        {
            return new EffectPlan(false, fps, "");
        }

        if (availableBytes < LowMemoryBytes)
        {
            var mb = availableBytes / (1024 * 1024);
            return new EffectPlan(
                true,
                fps,
                $"可用内存仅 {mb} MB（低于 300 MB），已跳过蛋糕雨，只显示祝福文字");
        }

        if (availableBytes < DowngradeBytes)
        {
            var mb = availableBytes / (1024 * 1024);
            var downgraded = Math.Min(fps, DowngradedFps);
            return new EffectPlan(
                false,
                downgraded,
                $"可用内存 {mb} MB，蛋糕雨自动降到 {downgraded}fps");
        }

        return new EffectPlan(false, fps, "");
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
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);
}
