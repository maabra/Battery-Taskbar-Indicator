using System.Text.Json;
using System.Text.Json.Nodes;

namespace TrayCharge.Core.Config;

/// <summary>Full application configuration import/export, distinct from appearance/layout profiles.</summary>
public static class FullConfigIO
{
    public const int MaxImportBytes = 5 * 1024 * 1024;

    public static void Export(string filePath, AppConfig config)
    {
        var json = JsonSerializer.Serialize(ConfigStore.Clone(config), ConfigStore.JsonOptions);
        File.WriteAllText(filePath, json);
    }

    public static List<string> Import(
        string filePath,
        AppConfig target,
        Func<string, bool>? fileExists = null,
        Func<string, bool>? fontExists = null,
        ISet<string>? knownDeviceIds = null)
    {
        var file = new FileInfo(filePath);
        if (!file.Exists) throw new FileNotFoundException("Configuration file was not found.", filePath);
        if (file.Length > MaxImportBytes) throw new InvalidDataException("Configuration file exceeds the 5 MB import limit.");

        var root = JsonNode.Parse(File.ReadAllText(filePath)) as JsonObject
            ?? throw new InvalidDataException("Configuration root must be a JSON object.");
        var schemaVersion = root["schemaVersion"]?.GetValue<int>() ?? 0;
        if (schemaVersion > AppConfig.CurrentSchemaVersion)
            throw new InvalidDataException($"Configuration schema {schemaVersion} is newer than this app supports ({AppConfig.CurrentSchemaVersion}).");

        var messages = ConfigMigrator.Migrate(root);
        var imported = root.Deserialize<AppConfig>(ConfigStore.JsonOptions)
            ?? throw new InvalidDataException("Configuration could not be read.");
        messages.AddRange(ConfigRepairer.Repair(imported, fileExists, fontExists, knownDeviceIds));

        target.SchemaVersion = imported.SchemaVersion;
        target.General = imported.General;
        target.Devices = imported.Devices;
        target.Groups = imported.Groups;
        target.Appearance = imported.Appearance;
        target.Alerts = imported.Alerts;
        return messages;
    }
}
