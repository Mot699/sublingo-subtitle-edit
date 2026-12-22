using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SubLingo.SubtitleEdit;

/// <summary>Chooses which lines to send and writes the translations back.</summary>
internal static partial class SubtitleLines
{
    [GeneratedRegex(@"\\p[1-9]")]
    private static partial Regex Drawing();

    [GeneratedRegex(@"\{\\[^}]*\}|<[^>]+>|\\[Nnh]")]
    private static partial Regex Tags();

    [GeneratedRegex(@"^(?:\{\\[^}]*\})+")]
    private static partial Regex LeadingOverride();

    /// <summary>Comments, drawings and lines without a single letter (numbers, music notes) are left alone.</summary>
    public static bool IsTranslatable(string text, bool isComment) =>
        !isComment && !Drawing().IsMatch(text) && Tags().Replace(text, " ").EnumerateRunes().Any(Rune.IsLetter);

    /// <summary>Indices of the lines to translate, in order.</summary>
    /// <param name="selected">Empty means all lines.</param>
    /// <param name="toEnd">Go on from the first selected line to the end of the file.</param>
    public static List<int> Pick(JsonArray paragraphs, IReadOnlyList<int> selected, bool toEnd = false)
    {
        var start = selected.Count == 0 ? 0 : Math.Max(0, selected.Min());
        IEnumerable<int> candidates = selected.Count == 0 || toEnd
            ? Enumerable.Range(start, Math.Max(0, paragraphs.Count - start))
            : selected.Where(i => i >= 0 && i < paragraphs.Count);
        return candidates.Where(i => IsTranslatable(TextOf(paragraphs[i]), IsComment(paragraphs[i]))).ToList();
    }

    public static string TextOf(JsonNode? paragraph) =>
        paragraph?["text"] is JsonValue value && value.TryGetValue<string>(out var text) ? text : "";

    public static string ToApi(string text) => text.Replace("\r\n", "\n");

    /// <summary>A copy of the lines with every finished translation applied. Only the text changes.</summary>
    public static JsonArray Apply(JsonArray paragraphs, IReadOnlyList<int> indices, IReadOnlyList<string?> translated, OutputMode mode)
    {
        var copy = (JsonArray)paragraphs.DeepClone();
        for (var n = 0; n < indices.Count; n++)
        {
            if (translated[n] is not { } line)
            {
                continue;
            }

            var paragraph = copy[indices[n]]!;
            paragraph["text"] = Combine(TextOf(paragraph), line, mode);
        }

        return copy;
    }

    /// <summary>Line numbers that have no translation yet, as shown in Subtitle Edit: "61-90, 121".</summary>
    public static string Missing(IReadOnlyList<int> indices, IReadOnlyList<string?> translated)
    {
        var ranges = new List<string>();
        for (var n = 0; n < indices.Count; n++)
        {
            if (translated[n] is not null)
            {
                continue;
            }

            var first = n;
            while (n + 1 < indices.Count && translated[n + 1] is null)
            {
                n++;
            }

            ranges.Add(first == n ? $"{indices[n] + 1}" : $"{indices[first] + 1}-{indices[n] + 1}");
        }

        return string.Join(", ", ranges);
    }

    private static string Combine(string original, string translated, OutputMode mode)
    {
        var newLine = original.Contains("\r\n") ? "\r\n" : original.Contains('\n') ? "\n" : Environment.NewLine;
        translated = translated.Replace("\r\n", "\n").Replace("\n", newLine);
        return mode switch
        {
            OutputMode.OriginalOnTop => Stack(original, translated, newLine),
            OutputMode.TranslationOnTop => Stack(translated, original, newLine),
            _ => translated,
        };
    }

    /// <summary>Two texts in one line. An override such as {\an8} at the start is only needed once.</summary>
    private static string Stack(string top, string bottom, string newLine)
    {
        var lead = LeadingOverride().Match(top).Value;
        if (lead.Length > 0 && bottom.StartsWith(lead, StringComparison.Ordinal))
        {
            bottom = bottom[lead.Length..];
        }

        return top + newLine + bottom;
    }

    private static bool IsComment(JsonNode? paragraph) =>
        paragraph?["isComment"] is JsonValue value && value.TryGetValue<bool>(out var comment) && comment;
}
