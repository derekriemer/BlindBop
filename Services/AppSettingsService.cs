using System.IO;
using System.Text.Json;
using BlindBop.Models;

namespace BlindBop.Services;

public sealed class AppSettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _settingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "BlindBop",
        "settings.json");

    public ConnectionSettings Load()
    {
        if (!File.Exists(_settingsPath))
        {
            return new ConnectionSettings();
        }

        try
        {
            var json = File.ReadAllText(_settingsPath);
            return JsonSerializer.Deserialize<ConnectionSettings>(json) ?? new ConnectionSettings();
        }
        catch
        {
            return new ConnectionSettings();
        }
    }

    public void Save(ConnectionSettings settings)
    {
        var savedSettings = new ConnectionSettings
        {
            Host = settings.Host,
            Port = settings.Port,
            Password = string.Empty,
            Remember = settings.Remember
        };

        Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
        File.WriteAllText(_settingsPath, JsonSerializer.Serialize(savedSettings, JsonOptions));
    }
}
