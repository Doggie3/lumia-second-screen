using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace LumiaSecondScreen;

/// <summary>Captures a monitor or a top-level window, letterboxes it and encodes a JPEG.</summary>
internal sealed class CaptureEngine : IDisposable
{
    private readonly object _gate = new();
    private readonly ImageCodecInfo _jpegCodec;
    private Bitmap? _sourceBitmap;
    private Graphics? _sourceGraphics;
    private Bitmap? _outputBitmap;
    private Graphics? _outputGraphics;
    private CaptureSettings _settings = new(CaptureSourceKind.PrimaryScreen, IntPtr.Zero, "", OrientationMode.FollowPhone, false, 15, 62, true, false);
    private Rectangle _lastSourceRect;
    private int _lastOutputWidth = 720;
    private int _lastOutputHeight = 1280;
    private bool _lastLandscape;
    private bool _disposed;

    public CaptureEngine()
    {
        _jpegCodec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
    }

    public Rectangle LastSourceRect
    {
        get { lock (_gate) return _lastSourceRect; }
    }

    public (int Width, int Height, bool Landscape) LastOutputGeometry
    {
        get { lock (_gate) return (_lastOutputWidth, _lastOutputHeight, _lastLandscape); }
    }

    public void UpdateSettings(CaptureSettings settings)
    {
        lock (_gate) _settings = settings;
    }

    public CaptureResult Capture()
    {
        lock (_gate)
        {
            if (_disposed) return new CaptureResult { Error = "采集器已关闭" };
            var settings = _settings;
            try
            {
                Rectangle rect;
                if (settings.SourceKind == CaptureSourceKind.PrimaryScreen)
                {
                    rect = DisplayCatalog.PrimaryBounds;
                    if (rect.Width <= 0 || rect.Height <= 0) return new CaptureResult { Error = "没有可用的主屏幕" };
                }
                else if (settings.SourceKind == CaptureSourceKind.ExtendedDisplay)
                {
                    var display = DisplayCatalog.Find(settings.DisplayDeviceName);
                    if (display is null)
                    {
                        return new CaptureResult { Error = "扩展显示器已断开，请在电脑端刷新来源后重新选择" };
                    }
                    rect = display.Bounds;
                    if (rect.Width <= 0 || rect.Height <= 0) return new CaptureResult { Error = "扩展显示器尺寸无效" };
                }
                else
                {
                    if (settings.WindowHandle == IntPtr.Zero || !NativeMethods.IsWindow(settings.WindowHandle))
                    {
                        return new CaptureResult { Error = "所选窗口已关闭，请刷新来源后重新选择" };
                    }
                    if (NativeMethods.IsIconic(settings.WindowHandle))
                    {
                        return new CaptureResult { Error = "所选窗口已最小化，请先恢复它" };
                    }
                    if (!NativeMethods.GetWindowRect(settings.WindowHandle, out var r))
                    {
                        return new CaptureResult { Error = "无法读取所选窗口的位置" };
                    }
                    rect = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                    if (rect.Width <= 0 || rect.Height <= 0)
                    {
                        return new CaptureResult { Error = "所选窗口尺寸无效" };
                    }
                }

                _lastSourceRect = rect;
                EnsureSource(rect.Width, rect.Height);

                if (settings.SourceKind != CaptureSourceKind.Window)
                {
                    _sourceGraphics!.CopyFromScreen(rect.Left, rect.Top, 0, 0, rect.Size, CopyPixelOperation.SourceCopy);
                }
                else
                {
                    _sourceGraphics!.Clear(Color.Black);
                    IntPtr hdc = _sourceGraphics.GetHdc();
                    bool printed;
                    try
                    {
                        printed = NativeMethods.PrintWindow(settings.WindowHandle, hdc, NativeMethods.PW_RENDERFULLCONTENT);
                    }
                    finally
                    {
                        _sourceGraphics.ReleaseHdc(hdc);
                    }

                    // Some hardware-rendered windows return a blank surface from PrintWindow.
                    // A visible on-screen copy is a useful fallback (it cannot capture occluded content).
                    if (!printed || IsBlank(_sourceBitmap!))
                    {
                        var virtualScreen = SystemInformation.VirtualScreen;
                        var visible = Rectangle.Intersect(rect, virtualScreen);
                        if (visible.Width > 0 && visible.Height > 0)
                        {
                            _sourceGraphics.Clear(Color.Black);
                            _sourceGraphics.CopyFromScreen(
                                visible.Left, visible.Top,
                                visible.Left - rect.Left, visible.Top - rect.Top,
                                visible.Size, CopyPixelOperation.SourceCopy);
                        }
                    }
                }

                if (settings.ShowCursor)
                {
                    DrawPointer(_sourceGraphics!, rect);
                }

                bool landscape = settings.Orientation switch
                {
                    OrientationMode.Portrait => false,
                    OrientationMode.Landscape => true,
                    _ => settings.ClientLandscape,
                };
                int outWidth = landscape ? 1280 : 720;
                int outHeight = landscape ? 720 : 1280;
                // The virtual display is already the "zoomed" source (for example
                // 411x731 at 175%). Upscaling it to 720x1280 here only made the
                // JPEG several times larger over the phone's slow Wi-Fi; let the
                // phone scale it to its screen instead.
                if (settings.SourceKind == CaptureSourceKind.ExtendedDisplay && !landscape &&
                    rect.Width <= 720 && rect.Height <= 1280)
                {
                    const int smoothWidth = 300;
                    if (rect.Width > smoothWidth)
                    {
                        double factor = (double)smoothWidth / rect.Width;
                        outWidth = smoothWidth;
                        outHeight = Math.Max(1, (int)Math.Round(rect.Height * factor));
                    }
                    else
                    {
                        outWidth = rect.Width;
                        outHeight = rect.Height;
                    }
                }
                EnsureOutput(outWidth, outHeight);

                float scale = Math.Min((float)outWidth / rect.Width, (float)outHeight / rect.Height);
                int destWidth = Math.Max(1, (int)Math.Round(rect.Width * scale));
                int destHeight = Math.Max(1, (int)Math.Round(rect.Height * scale));
                int dx = (outWidth - destWidth) / 2;
                int dy = (outHeight - destHeight) / 2;

                _outputGraphics!.Clear(Color.Black);
                _outputGraphics.DrawImage(_sourceBitmap!, new Rectangle(dx, dy, destWidth, destHeight),
                    0, 0, _sourceBitmap!.Width, _sourceBitmap.Height, GraphicsUnit.Pixel);

                using var stream = new MemoryStream(256 * 1024);
                using var encoderParams = new EncoderParameters(1);
                encoderParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, settings.JpegQuality);
                _outputBitmap!.Save(stream, _jpegCodec, encoderParams);

                _lastOutputWidth = outWidth;
                _lastOutputHeight = outHeight;
                _lastLandscape = landscape;
                return new CaptureResult
                {
                    Frame = new CaptureFrame
                    {
                        Jpeg = stream.ToArray(),
                        SourceRect = rect,
                        OutputWidth = outWidth,
                        OutputHeight = outHeight,
                        Landscape = landscape,
                    },
                };
            }
            catch (ExternalException ex)
            {
                return new CaptureResult { Error = "抓取画面失败：" + ex.Message };
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException)
            {
                return new CaptureResult { Error = "抓取画面失败：" + ex.Message };
            }
        }
    }

    private void EnsureSource(int width, int height)
    {
        if (_sourceBitmap is not null && _sourceBitmap.Width == width && _sourceBitmap.Height == height)
        {
            return;
        }
        _sourceGraphics?.Dispose();
        _sourceBitmap?.Dispose();
        _sourceGraphics = null;
        _sourceBitmap = null;

        _sourceBitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        _sourceGraphics = Graphics.FromImage(_sourceBitmap);
        _sourceGraphics.CompositingMode = CompositingMode.SourceCopy;
        _sourceGraphics.InterpolationMode = InterpolationMode.NearestNeighbor;
        _sourceGraphics.PixelOffsetMode = PixelOffsetMode.Half;
    }

    private void EnsureOutput(int width, int height)
    {
        if (_outputBitmap is not null && _outputBitmap.Width == width && _outputBitmap.Height == height)
        {
            return;
        }
        _outputGraphics?.Dispose();
        _outputBitmap?.Dispose();
        _outputGraphics = null;
        _outputBitmap = null;

        _outputBitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        _outputGraphics = Graphics.FromImage(_outputBitmap);
        _outputGraphics.CompositingMode = CompositingMode.SourceCopy;
        _outputGraphics.CompositingQuality = CompositingQuality.HighSpeed;
        _outputGraphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        _outputGraphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        _outputGraphics.SmoothingMode = SmoothingMode.None;
    }

    private static bool IsBlank(Bitmap bitmap)
    {
        for (int gy = 1; gy <= 5; gy++)
        {
            for (int gx = 1; gx <= 7; gx++)
            {
                Color c = bitmap.GetPixel(bitmap.Width * gx / 8, bitmap.Height * gy / 6);
                if (c.R != 0 || c.G != 0 || c.B != 0) return false;
            }
        }
        return true;
    }

    private static void DrawPointer(Graphics graphics, Rectangle sourceRect)
    {
        if (!NativeMethods.GetCursorPos(out var cursor)) return;
        int px = cursor.X - sourceRect.Left;
        int py = cursor.Y - sourceRect.Top;
        if (px < 0 || py < 0 || px >= sourceRect.Width || py >= sourceRect.Height) return;
        var savedCompositing = graphics.CompositingMode;
        graphics.CompositingMode = CompositingMode.SourceOver;
        try
        {
            Cursors.Default.Draw(graphics, new Rectangle(px, py, 32, 32));
        }
        finally
        {
            graphics.CompositingMode = savedCompositing;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _sourceGraphics?.Dispose();
            _sourceBitmap?.Dispose();
            _outputGraphics?.Dispose();
            _outputBitmap?.Dispose();
        }
    }
}
