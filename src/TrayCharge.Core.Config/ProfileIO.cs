using System.Text.Json;
using System.Text.Json.Nodes;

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
        var file = new FileInfo(filePath);
        if (!file.Exists) throw new FileNotFoundException("Profile file was not found.", filePath);
        if (file.Length > FullConfigIO.MaxImportBytes) throw new InvalidDataException("Profile file exceeds the 5 MB import limit.");

        var root = JsonNode.Parse(File.ReadAllText(filePath)) as JsonObject
            ?? throw new InvalidDataException("Profile root must be a JSON object.");
        if (!root.ContainsKey("appearance") && !root.ContainsKey("groups"))
            throw new InvalidDataException("This file is not a TrayCharge profile.");
        ConfigMigrator.Migrate(root);
        var profile = root.Deserialize<TrayProfile>(ConfigStore.JsonOptions)
            ?? throw new InvalidDataException("Invalid profile JSON.");

        target.Appearance = profile.Appearance ?? new();
        target.Groups = profile.Groups ?? new();
        return ConfigRepairer.Repair(target, fileExists, fontExists);
    }
}
