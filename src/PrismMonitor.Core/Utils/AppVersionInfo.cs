using System.Reflection;

namespace PrismMonitor.Core.Utils;

public static class AppVersionInfo
{
    public const string GitHubUrl = "https://github.com/RolandHuang17/PrismMonitor";

    public static string Version { get; } = ResolveVersion();
    public static string DisplayVersion => $"v{Version}";

    private static string ResolveVersion()
    {
        var asm = typeof(AppVersionInfo).Assembly;
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            int plusIdx = info.IndexOf('+');
            return plusIdx > 0 ? info[..plusIdx] : info;
        }

        return asm.GetName().Version?.ToString(3) ?? "1.2.0";
    }
}
