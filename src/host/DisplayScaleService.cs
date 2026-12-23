using System.Diagnostics;

namespace LumiaSecondScreen;

internal sealed record DisplayScaleResult(bool Success, string Message);

/// <summary>
/// Emulates a larger Windows UI on the virtual display by selecting a smaller
/// real mode (its DPI scale is capped at 100%); the capture engine upscales it.
/// </summary>
internal static class DisplayScaleService
{
    public static string ScriptPath => Path.Combine(AppContext.BaseDirectory, "virtual-display", "set-display-scale.ps1");

    public static async Task<DisplayScaleResult> SetAsync(string deviceName, int scale, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(deviceName)) return new DisplayScaleResult(false, "没有目标显示器。");
        if (!File.Exists(ScriptPath)) return new DisplayScaleResult(false, "缺少缩放脚本：" + ScriptPath);

        var startInfo = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + ScriptPath +
                "\" -DeviceName \"" + deviceName + "\" -Scale " + scale,
            WorkingDirectory = Path.GetDirectoryName(ScriptPath) ?? AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        try
        {
            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("无法启动缩放脚本");
            var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            string output = await stdout.ConfigureAwait(false);
            string error = await stderr.ConfigureAwait(false);
            if (process.ExitCode == 0)
            {
                return new DisplayScaleResult(true, "");
            }
            foreach (var line in (output + "\n" + error).Split('\n'))
            {
                string trimmed = line.Trim();
                if (trimmed.StartsWith("LUMIA_SCALE_ERROR=", StringComparison.Ordinal))
                {
                    return new DisplayScaleResult(false, trimmed.Substring("LUMIA_SCALE_ERROR=".Length));
                }
            }
            string detail = output.Trim();
            if (detail.Length == 0) detail = error.Trim();
            if (detail.Length > 300) detail = detail.Substring(0, 300);
            return new DisplayScaleResult(false, detail.Length > 0 ? detail : "缩放脚本返回退出码 " + process.ExitCode + "。");
        }
        catch (OperationCanceledException)
        {
            return new DisplayScaleResult(false, "缩放已取消。");
        }
        catch (Exception ex)
        {
            return new DisplayScaleResult(false, ex.Message);
        }
    }
}
