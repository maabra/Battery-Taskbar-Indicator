using System.Text.Json;

namespace TrayCharge.Core.Config;

public sealed class TrayProfile
{
    public int SchemaVersion { get; set; } = AppConfig.CurrentSchemaVersion;
    public AppearanceConfig Appearance { get; set; } = new();
    public List<TrayGroup> Groups { get; set; } = new();
}

public static class ProfileIO
{
    public static void Export(string filePath, AppConfig config)
    {
        var profile = new TrayProfile
        {
            SchemaVersion = AppConfig.CurrentSchemaVersion,
            Appearance = ConfigStore.Clone(config).Appearance,
            Groups = ConfigStore.Clone(config).Groups
        };
        var json = JsonSerializer.Serialize(profile, ConfigStore.JsonOptions);
        File.WriteAllText(filePath, json);
    }

    public static List<string> Import(string filePath, AppConfig target, Func<string, bool>? fileExists = null, Func<string, bool>? fontExists = null)
    {
        var json = File.ReadAllText(filePath);
        var profile = JsonSerializer.Deserialize<TrayProfile>(json, ConfigStore.JsonOptions)
            ?? throw new InvalidDataException("Invalid profile JSON.");

        target.Appearance = profile.Appearance ?? new();
        target.Groups = profile.Groups ?? new();
        return ConfigRepairer.Repair(target, fileExists, fontExists);
    }
}
