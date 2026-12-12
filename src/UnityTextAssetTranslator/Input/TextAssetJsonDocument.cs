using System.Text.Json;
using System.Text.Json.Nodes;

namespace UnityTextAssetTranslator.Input;

public sealed class TextAssetJsonDocument
{
    private readonly JsonObject _root;

    private TextAssetJsonDocument(JsonObject root, string name, string script)
    {
        _root = root;
        Name = name;
        Script = script;
    }

    public string Name { get; }
    public string Script { get; }

    public static TextAssetJsonDocument Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException exception)
        {
            throw new TextAssetJsonException("TextAsset JSON is malformed.", exception);
        }

        if (node is not JsonObject root ||
            root["m_Name"] is not JsonValue nameValue ||
            !nameValue.TryGetValue<string>(out var name) ||
            string.IsNullOrWhiteSpace(name) ||
            root["m_Script"] is not JsonValue scriptValue ||
            !scriptValue.TryGetValue<string>(out var script))
        {
            throw new TextAssetJsonException("TextAsset JSON must contain string fields 'm_Name' and 'm_Script'.");
        }

        return new TextAssetJsonDocument(root, name, script);
    }

    public string WithScript(string script)
    {
        ArgumentNullException.ThrowIfNull(script);
        _root["m_Script"] = script;
        return _root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }
}
