using System.Text.Json.Nodes;

namespace SubLingo.SubtitleEdit;

internal enum OutputMode
{
    Replace,
    OriginalOnTop,
    TranslationOnTop,
}

/// <summary>The user's choices. Subtitle Edit stores them and hands them back on the next run.</summary>
internal sealed record PluginSettings
{
    public string Language { get; init; } = "English";

    /// <summary>A language typed by the user. Wins over <see cref="Language"/> when not empty.</summary>
    public string OtherLanguage { get; init; } = "";

    public OutputMode Mode { get; init; } = OutputMode.Replace;
    public string Glossary { get; init; } = "";
    public string CreditKey { get; init; } = "";

    public string TargetLanguage => OtherLanguage.Trim() is { Length: > 0 } other ? other : Language;

    public static PluginSettings? FromJson(JsonNode? node)
    {
        if (node is not JsonObject json)
        {
            return null;
        }

        var defaults = new PluginSettings();
        return new PluginSettings
        {
            Language = Text("language") is { Length: > 0 } language ? language : defaults.Language,
            OtherLanguage = Text("otherLanguage"),
            Mode = Enum.TryParse<OutputMode>(Text("mode"), out var mode) ? mode : defaults.Mode,
            Glossary = Text("glossary"),
            CreditKey = Text("creditKey"),
        };

        string Text(string name) => json[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : "";
    }

    public JsonObject ToJson() => new()
    {
        ["language"] = Language,
        ["otherLanguage"] = OtherLanguage,
        ["mode"] = Mode.ToString(),
        ["glossary"] = Glossary,
        ["creditKey"] = CreditKey,
    };
}

internal static class Languages
{
    public static readonly string[] Names =
    [
        "Arabic", "Chinese (Simplified)", "Chinese (Traditional)", "Czech", "Dutch", "English", "Filipino", "French",
        "German", "Greek", "Hebrew", "Hindi", "Hungarian", "Indonesian", "Italian", "Japanese", "Korean", "Malay",
        "Persian", "Polish", "Portuguese", "Romanian", "Russian", "Spanish", "Swedish", "Tamil", "Thai", "Turkish",
        "Ukrainian", "Vietnamese",
    ];

    /// <summary>First-run target: the language Subtitle Edit itself is shown in, when it is one we list.</summary>
    public static string FromUiLanguage(string uiLanguage) => uiLanguage switch
    {
        "ChineseSimplified" => "Chinese (Simplified)",
        "ChineseTraditional" => "Chinese (Traditional)",
        "Portuguese (Brazil)" => "Portuguese",
        _ => Names.Contains(uiLanguage) ? uiLanguage : "English",
    };
}
