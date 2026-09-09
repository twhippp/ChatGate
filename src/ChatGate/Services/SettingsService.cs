using System.Text.Json;
using ChatGate.Models;

namespace ChatGate.Services;

public static class SettingsService
{
    private static readonly string SettingsDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ChatGate");
    private static readonly string SettingsFile = Path.Combine(SettingsDir, "settings.json");

    private static readonly JsonSerializerOptions CamelCaseOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly JsonSerializerOptions SnakeCaseOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFile))
            {
                string json = File.ReadAllText(SettingsFile);

                var camel = JsonSerializer.Deserialize<AppSettings>(json, CamelCaseOpts);
                if (camel != null && !IsDefault(camel)) return camel;

                var snake = JsonSerializer.Deserialize<AppSettings>(json, SnakeCaseOpts);
                if (snake != null && !IsDefault(snake))
                {
                    Save(snake);
                    return snake;
                }

                if (camel != null) return camel;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Settings] Load error: {ex.Message}");
        }
        return new AppSettings();
    }

    private static bool IsDefault(AppSettings s) =>
        s.TwitchChannel == "piratesoftware" && s.YtHandle == "" && s.KickChannel == "";

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(SettingsDir);
            string json = JsonSerializer.Serialize(settings, CamelCaseOpts);
            File.WriteAllText(SettingsFile, json);
        }
        catch { }
    }
}
