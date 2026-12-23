using System.Diagnostics;

namespace LumiaSecondScreen;

/// <summary>
/// Enables/disables the already-installed VDD monitor as a DisplayConfig
/// target. The driver stays installed; only its active display state changes.
/// </summary>
internal static class VirtualDisplayPowerService
{
    public static string ScriptPath =>
        Path.Combine(AppContext.BaseDirectory, "virtual-display", "virtual-display-power.ps1");

    public static string Set(bool enable, Action<string>? log = null)
    {
        if (!File.Exists(ScriptPath)) return "";
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{ScriptPath}\" -Action {(enable ? "enable" : "disable")}",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = AppContext.BaseDirectory,
            };
            using var process = Process.Start(startInfo);
            if (process is null) return "";
            string stdout = process.StandardOutput.ReadToEnd();
            string stderr = process.StandardError.ReadToEnd();
            if (!process.WaitForExit(8000))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                log?.Invoke("虚拟屏电源脚本超时");
                return "";
            }
            string result = "";
            foreach (string line in (stdout + "\n" + stderr).Split('\n'))
            {
                string trimmed = line.Trim();
                if (trimmed.StartsWith("LUMIA_VDD_POWER", StringComparison.Ordinal)) result = trimmed;
            }
            if (result.Length == 0 && !string.IsNullOrWhiteSpace(stderr))
                log?.Invoke("虚拟屏电源脚本：" + stderr.Trim());
            if (enable && result.StartsWith("LUMIA_VDD_POWER=enabled:", StringComparison.Ordinal))
            {
                string gdiDevice = result.Substring(result.LastIndexOf(':') + 1);
                for (int attempt = 0; attempt < 30; attempt++)
                {
                    if (DisplayCatalog.GetScreens().Any(screen =>
                        string.Equals(screen.DeviceName, gdiDevice, StringComparison.OrdinalIgnoreCase))) break;
                    Thread.Sleep(100);
                }
            }
            return result;
        }
        catch (Exception ex)
        {
            log?.Invoke("虚拟屏电源脚本异常：" + ex.Message);
            return "";
        }
    }
}
