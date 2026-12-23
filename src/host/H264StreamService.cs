using System.Diagnostics;
using System.Drawing;
using System.Net.Sockets;

namespace LumiaSecondScreen;

/// <summary>
/// Live H.264 over HTTP for the WinRT phone viewer. One FFmpeg process is
/// started per connected client and captures the current virtual display.
/// </summary>
internal sealed class H264StreamService
{
    private readonly Func<CaptureSettings> _settingsProvider;
    private readonly Action<string>? _log;
    private readonly SemaphoreSlim _oneClient = new(1, 1);

    public H264StreamService(Func<CaptureSettings> settingsProvider, Action<string>? log)
    {
        _settingsProvider = settingsProvider;
        _log = log;
    }

    public static string FfmpegPath => Path.Combine(AppContext.BaseDirectory, "h264", "ffmpeg.exe");

    public async Task ServeAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        if (!File.Exists(FfmpegPath))
        {
            await WriteErrorAsync(stream, 503, "h264 unavailable: missing h264\\ffmpeg.exe", cancellationToken).ConfigureAwait(false);
            return;
        }
        var settings = _settingsProvider();
        Rectangle rect;
        if (settings.SourceKind == CaptureSourceKind.ExtendedDisplay)
        {
            var display = DisplayCatalog.Find(settings.DisplayDeviceName);
            if (display is null)
            {
                await WriteErrorAsync(stream, 503, "h264 source display disconnected", cancellationToken).ConfigureAwait(false);
                return;
            }
            rect = display.Bounds;
        }
        else if (settings.SourceKind == CaptureSourceKind.PrimaryScreen)
        {
            rect = DisplayCatalog.PrimaryBounds;
        }
        else
        {
            await WriteErrorAsync(stream, 400, "h264 source must be a screen; window capture uses MJPEG", cancellationToken).ConfigureAwait(false);
            return;
        }
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            await WriteErrorAsync(stream, 503, "h264 source bounds invalid", cancellationToken).ConfigureAwait(false);
            return;
        }

        await _oneClient.WaitAsync(cancellationToken).ConfigureAwait(false);
        Process? process = null;
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = FfmpegPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = AppContext.BaseDirectory,
            };
            foreach (string arg in BuildArguments(rect, settings.ShowCursor)) startInfo.ArgumentList.Add(arg);

            process = new Process { StartInfo = startInfo };
            process.ErrorDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data)) _log?.Invoke("H264 FFmpeg: " + e.Data);
            };
            process.Start();
            process.BeginErrorReadLine();

            byte[] headers = System.Text.Encoding.ASCII.GetBytes(
                "HTTP/1.1 200 OK\r\nContent-Type: video/h264\r\n" +
                "Cache-Control: no-store, no-cache, must-revalidate\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(headers, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await process.StandardOutput.BaseStream.CopyToAsync(stream, 32768, cancellationToken).ConfigureAwait(false);
            }
            catch (IOException)
            {
                // The phone closed the stream; the finally block reaps FFmpeg.
            }
            catch (OperationCanceledException) { }
        }
        finally
        {
            if (process is not null)
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }
                    await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch { }
                process.Dispose();
            }
            _oneClient.Release();
        }
    }

    private static IEnumerable<string> BuildArguments(Rectangle rect, bool showCursor)
    {
        return new[]
        {
            "-hide_banner", "-loglevel", "warning", "-nostdin",
            "-f", "gdigrab", "-framerate", "28", "-draw_mouse", showCursor ? "1" : "0",
            "-offset_x", rect.Left.ToString(), "-offset_y", rect.Top.ToString(),
            "-video_size", rect.Width + "x" + rect.Height, "-i", "desktop", "-an",
            "-c:v", "h264_nvenc", "-preset", "p1", "-tune", "ll",
            "-g", "10", "-bf", "0", "-profile:v", "high", "-level", "3.1",
            "-b:v", "500k", "-maxrate", "700k", "-bufsize", "700k",
            "-pix_fmt", "yuv420p", "-bsf:v", "h264_metadata=aud=insert",
            "-f", "h264", "pipe:1",
        };
    }

    private static async Task WriteErrorAsync(NetworkStream stream, int status, string message, CancellationToken cancellationToken)
    {
        byte[] body = System.Text.Encoding.UTF8.GetBytes(message);
        byte[] headers = System.Text.Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status} Error\r\nContent-Type: text/plain; charset=utf-8\r\n" +
            $"Content-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(headers, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }
}
