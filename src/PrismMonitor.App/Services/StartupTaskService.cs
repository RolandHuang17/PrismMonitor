using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using Microsoft.Win32;

namespace PrismMonitor.App.Services;

public static class StartupTaskService
{
    private const string TaskName = "PrismMonitor_AutoStart";

    public static bool IsElevated()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static bool IsSystemTaskbarLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var val = key?.GetValue("SystemUsesLightTheme");
            return val is int i && i == 1;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsSystemAppsLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var val = key?.GetValue("AppsUseLightTheme");
            return val is int i && i == 1;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsAutoStartTaskRegistered()
    {
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe", $"/Query /TN \"{TaskName}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(3000);
            return p?.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public static (bool Success, string Message) SetAutoStartTask(bool enable)
    {
        try
        {
            if (!enable)
            {
                var delPsi = new ProcessStartInfo("schtasks.exe", $"/Delete /TN \"{TaskName}\" /F")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true
                };
                using var dp = Process.Start(delPsi);
                dp?.WaitForExit(4000);
                return (true, "已关闭高权限开机自启任务");
            }

            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                return (false, "无法定位当前程序路径");

            string args = $"/Create /TN \"{TaskName}\" /TR \"\\\"{exePath}\\\"\" /SC ONLOGON /RL HIGHEST /F";
            var psi = new ProcessStartInfo("schtasks.exe", args)
            {
                CreateNoWindow = true,
                UseShellExecute = !IsElevated(),
                Verb = IsElevated() ? string.Empty : "runas"
            };
            if (IsElevated())
            {
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
            }

            using var p = Process.Start(psi);
            p?.WaitForExit(6000);
            if (p?.ExitCode == 0)
                return (true, "已配置高权限无弹窗开机自启");

            return (false, "创建计划任务失败，请以管理员身份重试");
        }
        catch (Exception ex)
        {
            return (false, $"操作取消或失败: {ex.Message}");
        }
    }

    public static void RelaunchAsAdmin()
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath)) return;

        try
        {
            var psi = new ProcessStartInfo(exePath)
            {
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(psi);
            System.Windows.Application.Current?.Shutdown();
        }
        catch
        {
            // User declined UAC prompt
        }
    }

    public static void InstallPawnIoViaWinget()
    {
        try
        {
            var psi = new ProcessStartInfo("powershell.exe",
                "-NoProfile -Command \"winget install --id namazso.PawnIO --exact --accept-source-agreements --accept-package-agreements; Write-Host '安装完成后请按任意键关闭，并重启 PrismMonitor'; Read-Host\"")
            {
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(psi);
        }
        catch
        {
            // User cancelled UAC
        }
    }
}
