using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SubLingo.SubtitleEdit;

/// <summary>
/// The request Subtitle Edit writes for the plugin. Kept as raw JSON so that every paragraph field,
/// including ones added by later Subtitle Edit versions, goes back unchanged.
/// Contract: https://github.com/SubtitleEdit/subtitleedit/blob/main/docs/plugin.md
/// </summary>
internal sealed class PluginRequest
{
    private static readonly JsonNodeOptions NodeOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly JsonObject _json;

    private PluginRequest(JsonObject json) => _json = json;

    public static PluginRequest Load(string path) => Parse(File.ReadAllText(path));

    public static PluginRequest Parse(string json)
    {
        if (JsonNode.Parse(json, NodeOptions) is not JsonObject root)
        {
            throw new InvalidDataException("The request is not a JSON object.");
        }

        var request = new PluginRequest(root);
        if (request.ResponseFilePath.Length == 0)
        {
            throw new InvalidDataException("The request has no responseFilePath.");
        }

        return request;
    }

    public string RequestType => Text(_json["requestType"], "run");
    public string ResponseFilePath => Text(_json["responseFilePath"]);

    /// <summary>A folder that stays, only for this plugin.</summary>
    public string DataFolder => Text(_json["pluginDataDirectory"]);

    public string UiLanguage => Text(_json["uiLanguage"]);
    public string Format => Text(_json["subtitle"]?["format"]);

    /// <summary>Null when Subtitle Edit is too old to send the lines themselves.</summary>
    public JsonArray? Paragraphs => _json["subtitle"]?["paragraphs"] as JsonArray;

    /// <summary>
    /// Subtitle Edit asks "selected lines or all lines" before it starts the plugin.
    /// Empty means all lines.
    /// </summary>
    public IReadOnlyList<int> SelectedIndices =>
        (_json["selectedIndices"] as JsonArray)?.Select(n => (int)n!).Order().ToList() ?? [];

    public PluginSettings? Settings => PluginSettings.FromJson(_json["settings"]);

    public bool IsDark =>
        _json["themeColors"]?["isDark"] is JsonValue value && value.TryGetValue<bool>(out var dark)
            ? dark
            : Text(_json["theme"]).Equals("Dark", StringComparison.OrdinalIgnoreCase);

    public string BackgroundColor => Text(_json["themeColors"]?["backgroundColor"]);

    private static string Text(JsonNode? node, string fallback = "") =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : fallback;
}

/// <summary>What the plugin hands back to Subtitle Edit.</summary>
internal sealed class PluginResponse
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string Status { get; private init; } = "cancelled";
    public string Message { get; private init; } = "";
    public JsonArray? Paragraphs { get; private init; }
    public string Format { get; private init; } = "";
    public PluginSettings? Settings { get; private init; }

    public static PluginResponse Cancelled() => new();

    public static PluginResponse Error(string message) => new() { Status = "error", Message = message };

    public static PluginResponse Unchanged(string message) => new() { Status = "ok", Message = message };

    public static PluginResponse SettingsOnly(PluginSettings settings) => new() { Status = "ok", Settings = settings };

    public static PluginResponse Translated(string message, string format, JsonArray paragraphs, PluginSettings? settings) =>
        new() { Status = "ok", Message = message, Format = format, Paragraphs = paragraphs, Settings = settings };

    public string ToJson()
    {
        var json = new JsonObject { ["apiVersion"] = 1, ["status"] = Status };
        if (Message.Length > 0)
        {
            json["message"] = Message;
        }

        if (Paragraphs is not null)
        {
            json["subtitle"] = new JsonObject { ["format"] = Format, ["paragraphs"] = Paragraphs.DeepClone() };
            json["undoDescription"] = "SubLingo Translate";
        }

        if (Settings is not null)
        {
            json["settings"] = Settings.ToJson();
            json["settingsVersion"] = 1;
        }

        return json.ToJsonString(WriteOptions);
    }

    public void Save(string path) => File.WriteAllText(path, ToJson());
}
