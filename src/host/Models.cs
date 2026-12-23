using System.Drawing;

namespace LumiaSecondScreen;

internal enum OrientationMode
{
    FollowPhone = 0,
    Portrait = 1,
    Landscape = 2,
}

internal enum CaptureSourceKind
{
    PrimaryScreen = 0,
    Window = 1,
    ExtendedDisplay = 2,
}

internal enum SourceOptionKind
{
    PrimaryScreen = 0,
    Window = 1,
    ExtendedDisplay = 2,
    InstallVirtualDisplay = 3,
}

internal sealed class WindowInfo
{
    public IntPtr Handle { get; init; }
    public string Title { get; init; } = "";
    public string ProcessName { get; init; } = "";
    public Rectangle Bounds { get; init; }
    public string Key => $"{ProcessName}|{Title}";
}

internal sealed class SourceOption
{
    public SourceOptionKind Kind { get; init; }
    public IntPtr Handle { get; init; }
    public string Key { get; init; } = "";
    public string Title { get; init; } = "";
    public string ProcessName { get; init; } = "";
    public Rectangle Bounds { get; init; }
    public string DisplayDeviceName { get; init; } = "";
    public bool IsWindow => Kind == SourceOptionKind.Window;
    public bool IsExtendedDisplay => Kind == SourceOptionKind.ExtendedDisplay;
    public bool IsInstallOffer => Kind == SourceOptionKind.InstallVirtualDisplay;
    public override string ToString() => IsWindow ? $"{Title}  —  {ProcessName}" : Title;
}

internal sealed record CaptureSettings(
    CaptureSourceKind SourceKind,
    IntPtr WindowHandle,
    string DisplayDeviceName,
    OrientationMode Orientation,
    bool ClientLandscape,
    int MaxFps,
    int JpegQuality,
    bool ShowCursor,
    bool InputEnabled);

internal sealed class CaptureFrame
{
    public byte[] Jpeg { get; init; } = [];
    public Rectangle SourceRect { get; init; }
    public int OutputWidth { get; init; }
    public int OutputHeight { get; init; }
    public bool Landscape { get; init; }
    public double CaptureMilliseconds { get; init; }
}

internal sealed class CaptureResult
{
    public CaptureFrame? Frame { get; init; }
    public string? Error { get; init; }
    public bool Success => Frame is not null;
}

internal sealed class FramePacket
{
    public long Sequence { get; init; }
    public byte[] Jpeg { get; init; } = [];
    public int Width { get; init; }
    public int Height { get; init; }
    public DateTime TimestampUtc { get; init; }
    public double CaptureMilliseconds { get; init; }
}

internal sealed class BridgeStatus
{
    public string App { get; set; } = "LumiaSecondScreen";
    public string Version { get; set; } = "1.0.0";
    public string State { get; set; } = "waiting";
    public int Port { get; set; }
    public int Clients { get; set; }
    public long Sequence { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Landscape { get; set; }
    public string Source { get; set; } = "";
    public double Fps { get; set; }
    public double SnapshotFps { get; set; }
    public long SnapshotRequests { get; set; }
    public double LastCaptureMs { get; set; }
    public bool InputEnabled { get; set; }
    public string? LastError { get; set; }
    public long UptimeSeconds { get; set; }
}

internal sealed record TouchEvent(double X, double Y, string Action);
