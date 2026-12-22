using System.Diagnostics;
using System.Drawing;
using System.Text;

namespace LumiaSecondScreen;

internal static class WindowCatalog
{
    private static readonly HashSet<string> IgnoredClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow", "EdgeUiInputTopWndClass",
        "ApplicationManager_ImmersiveShellWindow", "MultitaskingViewFrame",
        "ForegroundStaging", "XamlExplorerHostIslandWindow", "SysShadow",
    };

    public static List<WindowInfo> GetWindows()
    {
        var windows = new List<WindowInfo>();
        uint ownPid = (uint)Environment.ProcessId;

        NativeMethods.EnumWindows((hWnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hWnd) || NativeMethods.IsIconic(hWnd))
            {
                return true;
            }

            if (NativeMethods.DwmGetWindowAttribute(hWnd, NativeMethods.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0
                && cloaked != 0)
            {
                return true;
            }

            int textLength = NativeMethods.GetWindowTextLength(hWnd);
            if (textLength <= 0)
            {
                return true;
            }

            var titleBuilder = new StringBuilder(textLength + 2);
            NativeMethods.GetWindowText(hWnd, titleBuilder, titleBuilder.Capacity);
            string title = titleBuilder.ToString().Trim();
            if (title.Length == 0)
            {
                return true;
            }

            var classBuilder = new StringBuilder(256);
            NativeMethods.GetClassName(hWnd, classBuilder, classBuilder.Capacity);
            string className = classBuilder.ToString();
            if (IgnoredClasses.Contains(className))
            {
                return true;
            }

            long exStyle = NativeMethods.GetWindowLongPtr(hWnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0 && (exStyle & NativeMethods.WS_EX_APPWINDOW) == 0)
            {
                return true;
            }

            NativeMethods.GetWindowThreadProcessId(hWnd, out uint pid);
            if (pid == ownPid)
            {
                return true;
            }

            if (!NativeMethods.GetWindowRect(hWnd, out var rect))
            {
                return true;
            }

            var bounds = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
            if (bounds.Width < 160 || bounds.Height < 100)
            {
                return true;
            }

            string processName;
            try
            {
                processName = Process.GetProcessById((int)pid).ProcessName + ".exe";
            }
            catch
            {
                processName = "Unknown";
            }

            windows.Add(new WindowInfo
            {
                Handle = hWnd,
                Title = title,
                ProcessName = processName,
                Bounds = bounds,
            });
            return true;
        }, IntPtr.Zero);

        return windows;
    }

    public static string MakeIdentity(WindowInfo window) => $"{window.ProcessName}|{window.Title}";
}
