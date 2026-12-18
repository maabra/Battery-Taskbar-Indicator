using System.Text.Json.Nodes;

namespace TrayCharge.Core.Config;

public static class ConfigMigrator
{
    public static List<string> Migrate(JsonObject root)
    {
        var messages = new List<string>();
        var version = 0;

        if (root.TryGetPropertyValue("schemaVersion", out var vNode) && vNode is JsonValue v && v.TryGetValue<int>(out var parsed))
        {
            version = parsed;
        }

        if (version < 1)
        {
            // v0 (no schemaVersion) -> v1
            root["schemaVersion"] = 1;
            if (!root.ContainsKey("appearance"))
                root["appearance"] = new JsonObject();
            if (!root.ContainsKey("alerts"))
                root["alerts"] = new JsonObject();
            if (!root.ContainsKey("general"))
                root["general"] = new JsonObject();
            if (!root.ContainsKey("groups"))
                root["groups"] = new JsonArray();
            if (!root.ContainsKey("devices"))
                root["devices"] = new JsonObject();

            messages.Add("Migrated config schema from v0 to v1.");
            version = 1;
        }

        return messages;
    }
}
