using System.Text.Json;
using System.Text.Json.Nodes;

namespace McpDynatrace.Services;

internal static class GrailPayload
{
    private static readonly HashSet<string> DropKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "types",
        "dt.entity.container_group",
        "dt.kubernetes.node.system_uuid",
        "dt.process_group.id",
    };

    public static string Thin(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return json;
        }

        try
        {
            var node = JsonNode.Parse(json);
            if (node is not JsonObject root)
            {
                return json;
            }

            ThinObject(root);
            return root.ToJsonString();
        }
        catch (JsonException)
        {
            return json;
        }
    }

    private static void ThinObject(JsonObject obj)
    {
        foreach (var key in obj.Select(p => p.Key).ToList())
        {
            if (DropKeys.Contains(key) || obj[key] is null || obj[key]!.GetValueKind() == JsonValueKind.Null)
            {
                obj.Remove(key);
                continue;
            }

            if (key.Equals("metadata", StringComparison.OrdinalIgnoreCase) && obj[key] is JsonObject metadata)
            {
                ThinMetadata(metadata);
                if (metadata.Count == 0)
                {
                    obj.Remove(key);
                }

                continue;
            }

            ThinNode(obj[key]);
        }
    }

    private static void ThinMetadata(JsonObject metadata)
    {
        JsonNode? scanned = null;
        JsonNode? notifications = metadata["notifications"]?.DeepClone();
        if (metadata["grail"] is JsonObject grail)
        {
            scanned = grail["scannedRecords"]?.DeepClone() ?? grail["scannedBytes"]?.DeepClone();
            notifications ??= grail["notifications"]?.DeepClone();
        }

        metadata.Clear();
        if (scanned is not null)
        {
            metadata["scannedRecords"] = scanned;
        }

        if (notifications is not null)
        {
            metadata["notifications"] = notifications;
        }
    }

    private static void ThinNode(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                ThinObject(obj);
                break;
            case JsonArray array:
                foreach (var item in array)
                {
                    ThinNode(item);
                }

                break;
        }
    }
}
