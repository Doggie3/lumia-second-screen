using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LumiaSecondScreen;

internal sealed class AppSettings
{
    public string Token { get; set; } = "";
    public string SourceKind { get; set; } = "screen";
    public string SourceIdentity { get; set; } = "";
    public int Orientation { get; set; } = (int)OrientationMode.FollowPhone;
    public int Fps { get; set; } = 15;
    public int Quality { get; set; } = 62;
    public bool ShowCursor { get; set; } = true;
    public bool InputEnabled { get; set; } = false;
    public bool UsePythonRelay { get; set; } = true;
    public string RelayPython { get; set; } = "";
    public int DisplayScale { get; set; } = 150;
    public string VirtualDisplayDeviceName { get; set; } = "";

    [JsonIgnore]
    public static string FilePath => Path.Combine(AppContext.BaseDirectory, "config.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public static AppSettings Load()
    {
        AppSettings settings;
        try
        {
            settings = File.Exists(FilePath)
                ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions) ?? new AppSettings()
                : new AppSettings();
        }
        catch
        {
            settings = new AppSettings();
        }
        if (string.IsNullOrWhiteSpace(settings.Token) || settings.Token.Length < 6)
        {
            settings.Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();
        }
        settings.Fps = Math.Clamp(settings.Fps, 5, 30);
        settings.Quality = Math.Clamp(settings.Quality, 35, 95);
        settings.DisplayScale = Math.Clamp(settings.DisplayScale, 100, 250);
        if (!Enum.IsDefined(typeof(OrientationMode), settings.Orientation))
        {
            settings.Orientation = (int)OrientationMode.FollowPhone;
        }
        return settings;
    }

    public void Save()
    {
        try
        {
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch
        {
            // Settings persistence should never stop the display from working.
        }
    }
}
