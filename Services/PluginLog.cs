using System.Text;

namespace BirthdayPlus.Services;

/// <summary>插件运行时路径。Plugin.Initialize 时写入，供不依赖 DI 的兜底代码使用。</summary>
public static class PluginPaths
{
    public static string ConfigFolder { get; set; } = AppContext.BaseDirectory;
}

/// <summary>
/// 极简文件日志。写入 &lt;插件配置目录&gt;/logs/birthdayplus-yyyyMMdd.log。
/// 任何日志失败都静默忽略——日志绝不能反过来影响宿主。
/// </summary>
public static class PluginLog
{
    private static readonly object Sync = new();
    private static string? _logFolder;

    public static void Init(string configFolder)
    {
        try
        {
            _logFolder = Path.Combine(configFolder, "logs");
            Directory.CreateDirectory(_logFolder);
        }
        catch
        {
            _logFolder = null;
        }
    }

    public static void Info(string message) => Write("INFO", message, null);

    public static void Warn(string message) => Write("WARN", message, null);

    public static void Debug(string message) => Write("DEBUG", message, null);

    public static void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private static void Write(string level, string message, Exception? exception)
    {
        try
        {
            var folder = _logFolder;
            if (string.IsNullOrEmpty(folder))
            {
                return;
            }

            var path = Path.Combine(folder, $"birthdayplus-{DateTime.Now:yyyyMMdd}.log");
            var builder = new StringBuilder()
                .Append(DateTime.Now.ToString("HH:mm:ss.fff"))
                .Append('|').Append(level).Append('|')
                .Append(message);
            if (exception is not null)
            {
                builder.AppendLine().Append(exception);
            }

            builder.AppendLine();
            lock (Sync)
            {
                File.AppendAllText(path, builder.ToString(), Encoding.UTF8);
            }
        }
        catch
        {
            // ignored
        }
    }
}
