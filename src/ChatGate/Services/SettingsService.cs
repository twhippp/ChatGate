using System.Text.Json;
using ChatGate.Models;

namespace ChatGate.Services;

public static class SettingsService
{
    private static readonly string SettingsDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ChatGate");

    // The legacy 0.4.1-beta Python app owns settings.json and resets keys it does not
    // recognise, so this app reads that file once and then keeps its own.
    private static readonly string SettingsFile = Path.Combine(SettingsDir, "chatgate.json");
    private static readonly string LegacyFile = Path.Combine(SettingsDir, "settings.json");

    private static readonly JsonSerializerOptions OurJson = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly JsonSerializerOptions LegacyJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFile) &&
                Parse(File.ReadAllText(SettingsFile)) is { } own)
                return own;

            if (File.Exists(LegacyFile) &&
                ParseLegacy(File.ReadAllText(LegacyFile)) is { } migrated)
            {
                Save(migrated);
                return migrated;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Settings] Load error: {ex.Message}");
        }

        return new AppSettings();
    }

    public static AppSettings? Parse(string json) => Deserialize(json, OurJson);

    // settings.json has two shapes: 0.4.1-beta wrote snake_case, and the C# builds that
    // came before chatgate.json wrote camelCase into the same file. Reading a camelCase
    // file as snake_case yields all defaults, which would silently reset the streamer.
    public static AppSettings? ParseLegacy(string json) =>
        LooksCamelCase(json) ? Parse(json) : Deserialize(json, LegacyJson);

    private static bool LooksCamelCase(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;

            foreach (JsonProperty property in doc.RootElement.EnumerateObject())
            {
                // snake_case keys are all lower case; camelCase keys carry a capital.
                if (property.Name.Any(char.IsUpper)) return true;
            }
        }
        catch (JsonException)
        {
            // Broken JSON is left to the parse that follows.
        }

        return false;
    }

    public static string ToJson(AppSettings settings) => JsonSerializer.Serialize(settings, OurJson);

    private static AppSettings? Deserialize(string json, JsonSerializerOptions options)
    {
        try { return JsonSerializer.Deserialize<AppSettings>(json, options); }
        catch (JsonException) { return null; }
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(SettingsDir);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(settings, OurJson));
        }
        catch { }
    }
}
