using System.Diagnostics;
using System.Text.RegularExpressions;

namespace LumiaSecondScreen;

internal sealed record VirtualDisplayInstallResult(bool Success, string Message);

/// <summary>Runs the bundled, signed VDD installer with a UAC prompt and reports its result.</summary>
internal static class VirtualDisplayInstaller
{
    public static string ResourceDirectory => Path.Combine(AppContext.BaseDirectory, "virtual-display");
    public static string ScriptPath => Path.Combine(ResourceDirectory, "install-virtual-display.ps1");
    public static string LogPath => Path.Combine(Path.GetTempPath(), "lumia-vdd-install.log");

    public static async Task<VirtualDisplayInstallResult> InstallAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(ScriptPath))
        {
            return new VirtualDisplayInstallResult(false, "缺少虚拟显示安装脚本：" + ScriptPath);
        }
        try { File.Delete(LogPath); } catch { }

        string powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var startInfo = new ProcessStartInfo
        {
            FileName = powershell,
            Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + ScriptPath + "\"",
            WorkingDirectory = ResourceDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        try
        {
            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("无法启动 Windows PowerShell 安装器");
            var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            string output = await stdout.ConfigureAwait(false);
            string errorOutput = await stderr.ConfigureAwait(false);

            if (process.ExitCode == 0)
            {
                return new VirtualDisplayInstallResult(true, "虚拟显示驱动已安装");
            }

            string log = File.Exists(LogPath) ? File.ReadAllText(LogPath) : output + "\n" + errorOutput;
            string message = ExtractMessage(log);
            if (message.Length == 0)
            {
                message = process.ExitCode == 1223
                    ? "你取消了管理员确认（UAC）。"
                    : "安装器返回退出码 " + process.ExitCode + "。";
            }
            return new VirtualDisplayInstallResult(false, message);
        }
        catch (OperationCanceledException)
        {
            return new VirtualDisplayInstallResult(false, "安装已取消。");
        }
        catch (Exception ex)
        {
            return new VirtualDisplayInstallResult(false, ex.Message);
        }
    }

    private static string ExtractMessage(string log)
    {
        if (string.IsNullOrEmpty(log)) return "";
        var match = Regex.Match(log, @"LUMIA_VDD_ERROR=(.+)");
        if (match.Success) return match.Groups[1].Value.Trim();
        match = Regex.Match(log, @"LUMIA_VDD_WARNING=(.+)");
        return match.Success ? match.Groups[1].Value.Trim() : "";
    }
}
