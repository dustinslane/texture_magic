using System.IO;
using System.Text.Json;
using System.Windows.Media;

namespace TextureMagic;

public class SettingsStorage
{
    public Color BackgroundColor { get; set; }

    public static void Save(SettingsStorage settingsStorage)
    {
        File.WriteAllText("settings.json", JsonSerializer.Serialize(settingsStorage));
    }

    public static SettingsStorage Load()
    {
        if (!File.Exists("settings.json"))
            return new SettingsStorage();

        var data = File.ReadAllText("settings.json");

        return JsonSerializer.Deserialize<SettingsStorage>(data) ?? new SettingsStorage();
    }
}
