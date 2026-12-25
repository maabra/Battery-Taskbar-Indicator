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

        var styleMessages = RemapLegacyStyles(root);
        messages.AddRange(styleMessages);

        return messages;
    }

    /// <summary>
    /// Legacy icon styles that were removed because they were redundant
    /// ("Segmented" read as cell-signal bars; "BadgeOutline" as an empty square tile).
    /// Rewrites them in-place in the JSON tree so old configs/themes keep loading.
    /// </summary>
    private static List<string> RemapLegacyStyles(JsonNode? node)
    {
        var messages = new List<string>();
        if (node is null) return messages;

        if (node is JsonObject obj)
        {
            // Snapshot first: a JsonObject cannot be modified while it is being enumerated.
            foreach (var (key, child) in obj.ToList())
            {
                // Config files are camelCase, theme files PascalCase.
                if ((key.Equals("style", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("defaultStyle", StringComparison.OrdinalIgnoreCase))
                    && child is JsonValue cv && cv.TryGetValue<string>(out var style)
                    && LegacyStyleMap.TryGetValue(style, out var replacement))
                {
                    obj[key] = replacement;
                    messages.Add($"Icon style '{style}' was removed as redundant; remapped to '{replacement}'.");
                }
                else
                {
                    messages.AddRange(RemapLegacyStyles(child));
                }
            }
        }
        else if (node is JsonArray arr)
        {
            foreach (var child in arr)
                messages.AddRange(RemapLegacyStyles(child));
        }

        return messages;
    }

    private static readonly Dictionary<string, string> LegacyStyleMap = new(StringComparer.Ordinal)
    {
        ["Segmented"] = "SolidBar",
        ["BadgeOutline"] = "Badge"
    };
}
