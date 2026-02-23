using System.IO;
using System.Text.Json;
using StudyMute.Core.Models;

namespace StudyMute.Infrastructure.Services;

public sealed record AppSettings(
    IList<AppProfile> MusicProfiles,
    IList<AppProfile> StudyProfiles,
    double            VolumeFadePercent,
    double            FadeDurationMs,
    bool              IsDarkMode = false
);

public sealed class SettingsService
{
    private readonly string _settingsFilePath;

    public SettingsService()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string appDir       = Path.Combine(localAppData, "StudyMute");
        _settingsFilePath   = Path.Combine(appDir, "settings.json");

        if (!Directory.Exists(appDir))
            Directory.CreateDirectory(appDir);
    }

    public void SaveSettings(AppSettings settings)
    {
        try
        {
            string json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_settingsFilePath, json);
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Failed to save settings to {Path}", _settingsFilePath);
        }
    }

    public AppSettings? LoadSettings()
    {
        try
        {
            if (File.Exists(_settingsFilePath))
            {
                string json = File.ReadAllText(_settingsFilePath);
                return JsonSerializer.Deserialize<AppSettings>(json);
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Failed to load settings from {Path}", _settingsFilePath);
        }
        return null; // Return null if file missing or parse failed
    }
}
