namespace SubLingo.SubtitleEdit;

/// <summary>One file in Subtitle Edit's Batch convert: no window, all lines, saved settings.</summary>
internal static class BatchRunner
{
    public static async Task<PluginResponse> RunAsync(PluginRequest request, SubLingoClient client)
    {
        if (request.Settings is not { } settings)
        {
            return PluginResponse.Error("Choose a target language first: click Configure next to the plugin.");
        }

        if (request.Paragraphs is not { } paragraphs)
        {
            return PluginResponse.Error("This plugin needs Subtitle Edit 5.4 or newer.");
        }

        var indices = SubtitleLines.Pick(paragraphs, []);
        if (indices.Count == 0)
        {
            return PluginResponse.Unchanged("No lines to translate.");
        }

        var texts = indices.Select(i => SubtitleLines.ToApi(SubtitleLines.TextOf(paragraphs[i]))).ToList();
        var saved = FinishedBlocks.Open(request.DataFolder);
        var result = await client.TranslateAsync(texts, settings, request.Format, batch: true, saved: saved);

        // A half-translated file would look finished in the output folder, so report it as failed instead.
        return result.IsComplete
            ? PluginResponse.Translated(
                $"Translated {texts.Count} lines to {settings.TargetLanguage}.",
                request.Format,
                SubtitleLines.Apply(paragraphs, indices, result.Lines, settings.Mode),
                null)
            : PluginResponse.Error(
                $"Not translated, stopped after {result.Done} of {texts.Count} lines. {result.Error}" +
                (saved is not null && result.Done > 0 ? " Run it again later: the finished lines are remembered for 7 days and not counted twice." : ""));
    }
}
