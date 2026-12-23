using System.Drawing;

namespace LumiaSecondScreen;

/// <summary>Enumerates Windows displays, including an installed virtual extended display.</summary>
internal static class DisplayCatalog
{
    public static Screen[] GetScreens()
    {
        try { return Screen.AllScreens; }
        catch { return []; }
    }

    public static Screen? Find(string deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName)) return null;
        return GetScreens().FirstOrDefault(screen =>
            string.Equals(screen.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase));
    }

    public static Rectangle PrimaryBounds
    {
        get
        {
            try { return Screen.PrimaryScreen?.Bounds ?? SystemInformation.VirtualScreen; }
            catch { return SystemInformation.VirtualScreen; }
        }
    }

    public static string ShortName(string deviceName) =>
        string.IsNullOrWhiteSpace(deviceName) ? "显示器" : deviceName.Replace(@"\\.\", "", StringComparison.Ordinal);
}
