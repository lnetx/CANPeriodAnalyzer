using System.Reflection;

namespace CANPeriodAnalyzer.Core.Changelog;

/// <summary>版本信息的唯一读取入口（来源是项目的 InformationalVersion）。</summary>
public static class AppInfo
{
    private static readonly string VersionText = ResolveVersion();

    /// <summary>形如 1.1.0 的显示版本。</summary>
    public static string Version => VersionText;

    /// <summary>形如 V1.1.0 的展示文本。</summary>
    public static string DisplayVersion => "V" + VersionText;

    /// <summary>程序集版本，如 1.1.0.0。</summary>
    public static Version AssemblyVersion =>
        (Assembly.GetEntryAssembly() ?? typeof(AppInfo).Assembly).GetName().Version ?? new Version(1, 0, 0, 0);

    private static string ResolveVersion()
    {
        Assembly assembly = Assembly.GetEntryAssembly() ?? typeof(AppInfo).Assembly;

        string? informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;

        if (!string.IsNullOrWhiteSpace(informational))
        {
            // 去掉 SourceLink 追加的 +commit 后缀
            int plus = informational.IndexOf('+');
            return plus > 0 ? informational[..plus] : informational;
        }

        Version? version = assembly.GetName().Version;
        return version is null
            ? "1.0.0"
            : $"{version.Major}.{version.Minor}.{version.Build}";
    }
}
