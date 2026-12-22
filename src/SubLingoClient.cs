using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace SubLingo.SubtitleEdit;

/// <param name="Lines">Same length as the input. Null = not translated.</param>
/// <param name="Error">Why it stopped early. Null when everything was translated or the user stopped it.</param>
/// <param name="OutOfLines">The daily free lines or the credits ran out.</param>
internal sealed record TranslationResult(string?[] Lines, string? Error = null, bool OutOfLines = false)
{
    public int Done => Lines.Count(l => l is not null);
    public bool IsComplete => Done == Lines.Length;
}

/// <summary>Sends lines to sublingo.cc in small blocks and puts the answers back in order.</summary>
internal sealed class SubLingoClient(HttpClient http, string endpoint, string reference)
{
    public const string DefaultEndpoint = "https://sublingo.cc/api/translate";
    public const string DefaultReference = "subtitle-edit";
    public const int BlockSize = 30;

    /// <summary>What the service uses. Anything above it would be dropped without a word, so it is refused here.</summary>
    public const int FreeGlossary = 20;
    public const int PaidGlossary = 200;
    private const int GlossaryTermLength = 80;

    private const int Parallel = 4;
    private const int Attempts = 3;

    private static readonly string[] OutOfLinesCodes = ["FREE_QUOTA", "CREDITS_EMPTY", "PLUGIN_DAILY_CAP"];

    /// <summary>Wait before a retry. Replaced in tests.</summary>
    public Func<int, CancellationToken, Task> Wait { get; init; } =
        (attempt, token) => Task.Delay(TimeSpan.FromSeconds(attempt * 3), token);

    /// <summary>The live service. Both environment variables exist for testing only.</summary>
    public static SubLingoClient Create()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
        var version = typeof(SubLingoClient).Assembly.GetName().Version?.ToString(3) ?? "0";
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SubLingo-SubtitleEdit/" + version);
        return new SubLingoClient(
            http,
            Environment.GetEnvironmentVariable("SUBLINGO_API") is { Length: > 0 } api ? api : DefaultEndpoint,
            Environment.GetEnvironmentVariable("SUBLINGO_REF") is { Length: > 0 } name ? name : DefaultReference);
    }

    /// <summary>Something in the settings that has to be corrected before any line is used. Null when all is well.</summary>
    public static string? Problem(PluginSettings settings)
    {
        var key = settings.CreditKey.Trim();
        if (key.Any(c => c is <= ' ' or > '~'))
        {
            return "The credit key contains characters that don't belong in a key. Copy it again from your purchase email.";
        }

        var glossary = ParseGlossary(settings.Glossary);
        if (key.Length == 0 && glossary.Count > FreeGlossary)
        {
            return $"There are {glossary.Count} names and terms. Without a credit key up to {FreeGlossary} can be used, with one up to {PaidGlossary}.";
        }

        if (glossary.Count > PaidGlossary)
        {
            return $"There are {glossary.Count} names and terms. Up to {PaidGlossary} can be used.";
        }

        var tooLong = glossary.FindIndex(g => g.Source.Length > GlossaryTermLength || g.Target.Length > GlossaryTermLength);
        return tooLong < 0
            ? null
            : $"Entry {tooLong + 1} in names and terms is too long. A name or term can have up to {GlossaryTermLength} characters.";
    }

    /// <param name="earlier">Lines from a run that stopped early. Finished blocks are not sent again.</param>
    /// <param name="progress">Called with the number of finished lines, from any thread.</param>
    /// <param name="saved">Blocks finished in earlier runs.</param>
    /// <param name="stop">
    /// Stops sending. The service has already counted the blocks on their way, so their answers are still awaited and kept.
    /// </param>
    public async Task<TranslationResult> TranslateAsync(
        IReadOnlyList<string> texts,
        PluginSettings settings,
        string format,
        bool batch,
        string?[]? earlier = null,
        Action<int>? progress = null,
        FinishedBlocks? saved = null,
        CancellationToken stop = default)
    {
        var lines = earlier is { } kept && kept.Length == texts.Count ? (string?[])kept.Clone() : new string?[texts.Count];
        if (Problem(settings) is { } wrong)
        {
            return new TranslationResult(lines, wrong);
        }

        var key = settings.CreditKey.Trim();
        var blocks = new Queue<int>(
            Enumerable.Range(0, (texts.Count + BlockSize - 1) / BlockSize)
                .Where(b => Block(b).Any(i => lines[i] is null)));
        var glossary = ParseGlossary(settings.Glossary);
        var gate = new object();
        BlockFailure? failure = null;

        await Task.WhenAll(Enumerable.Range(0, Math.Min(Parallel, blocks.Count)).Select(_ => WorkAsync()));

        return failure is null
            ? new TranslationResult(lines)
            : new TranslationResult(lines, failure.Message, failure.OutOfLines);

        IEnumerable<int> Block(int b) => Enumerable.Range(b * BlockSize, Math.Min(BlockSize, texts.Count - b * BlockSize));

        async Task WorkAsync()
        {
            while (true)
            {
                int block;
                lock (gate)
                {
                    if (failure is not null || stop.IsCancellationRequested || !blocks.TryDequeue(out block))
                    {
                        return;
                    }
                }

                var indices = Block(block).ToList();
                try
                {
                    var answer = await FindOrSendAsync(indices.Select(i => texts[i]).ToList(), block == 0);
                    int done;
                    lock (gate)
                    {
                        for (var n = 0; n < indices.Count; n++)
                        {
                            lines[indices[n]] = answer[n];
                        }

                        done = lines.Count(l => l is not null);
                    }

                    progress?.Invoke(done);
                }
                catch (BlockFailure e)
                {
                    lock (gate)
                    {
                        // After a stop, a passing problem is no news: the block is simply not done.
                        if (!e.CanRetry || !stop.IsCancellationRequested)
                        {
                            failure ??= e;
                        }
                    }

                    return;
                }
            }
        }

        async Task<IReadOnlyList<string>> FindOrSendAsync(IReadOnlyList<string> block, bool first)
        {
            if (saved is null)
            {
                return await SendAsync(block, first);
            }

            var id = FinishedBlocks.Id(settings.TargetLanguage, glossary, block);
            if (Answer(saved.Find(id), block.Count) is { } known)
            {
                return known;
            }

            var answer = await SendAsync(block, first);
            saved.Save(id, answer);
            return answer;
        }

        async Task<IReadOnlyList<string>> SendAsync(IReadOnlyList<string> block, bool first)
        {
            for (var attempt = 1; ; attempt++)
            {
                BlockFailure problem;
                try
                {
                    using var request = BuildRequest(block, first);
                    using var response = await http.SendAsync(request);
                    var body = await response.Content.ReadAsStringAsync();
                    var json = TryParse(body);
                    if (response.IsSuccessStatusCode && Answer(json, block.Count) is { } answer)
                    {
                        return answer;
                    }

                    var code = Text(json?["code"]);
                    var error = Text(json?["error"]);
                    var broken = response.StatusCode >= HttpStatusCode.InternalServerError;
                    problem = error.Length == 0 && broken
                        ? Unclear($"sublingo.cc sent an unexpected answer (HTTP {(int)response.StatusCode}).")
                        : new BlockFailure(error.Length > 0 ? error : $"sublingo.cc sent an unexpected answer (HTTP {(int)response.StatusCode}).")
                        {
                            OutOfLines = OutOfLinesCodes.Contains(code),
                            // An answer with a code is final (out of lines, bad key, paused).
                            // Without one the service has given the lines back, or never saw the request.
                            CanRetry = code.Length == 0 && (broken || response.StatusCode == HttpStatusCode.TooManyRequests),
                        };
                }
                catch (HttpRequestException e) when (e.HttpRequestError is
                    HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError)
                {
                    problem = new BlockFailure("Could not reach sublingo.cc. Check the internet connection. (" + e.Message + ")") { CanRetry = true };
                }
                catch (HttpRequestException e)
                {
                    problem = Unclear("The connection to sublingo.cc was lost. (" + e.Message + ")");
                }
                catch (OperationCanceledException)
                {
                    problem = Unclear("sublingo.cc did not answer in time.");
                }

                if (!problem.CanRetry || attempt == Attempts || stop.IsCancellationRequested)
                {
                    throw problem;
                }

                try
                {
                    await Wait(attempt, stop);
                }
                catch (OperationCanceledException)
                {
                    throw problem;
                }
            }
        }

        // The service may have counted the lines although no answer came back.
        // Trying again by itself is fine with free lines, but must not spend someone's credits twice.
        BlockFailure Unclear(string message) => key.Length == 0
            ? new BlockFailure(message) { CanRetry = true }
            : new BlockFailure(message + " The lines sent last may already have been taken from your credits.");

        HttpRequestMessage BuildRequest(IReadOnlyList<string> block, bool first)
        {
            var body = new JsonObject
            {
                ["texts"] = new JsonArray(block.Select(t => (JsonNode?)JsonValue.Create(t)).ToArray()),
                ["from"] = "",
                ["to"] = settings.TargetLanguage,
            };
            if (glossary.Count > 0)
            {
                body["glossary"] = new JsonArray(glossary
                    .Select(g => (JsonNode?)new JsonObject { ["source"] = g.Source, ["target"] = g.Target }).ToArray());
            }

            var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
            };
            request.Headers.Add("x-sl-ref", reference);
            if (key.Length > 0)
            {
                request.Headers.Add("x-sublingo-key", key);
            }

            if (first)
            {
                // One anonymous count per job: size and format only, never the text or the file name.
                request.Headers.Add("x-sl-job", "1");
                request.Headers.Add("x-sl-fmt", FormatCode(format));
                request.Headers.Add("x-sl-mode", batch ? "se-batch" : "se");
                request.Headers.Add("x-sl-lines", texts.Count.ToString());
                request.Headers.Add("x-sl-path", "/subtitle-edit");
                request.Headers.Add("x-sl-land", "/subtitle-edit");
            }

            return request;
        }
    }

    /// <summary>One "source = translation" per line. A source alone keeps the word as it is.</summary>
    public static List<(string Source, string Target)> ParseGlossary(string text)
    {
        var entries = new List<(string, string)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var parts = line.Split(["=", "->", "→", "\t"], 2, StringSplitOptions.TrimEntries);
            if (parts[0].Length > 0 && seen.Add(parts[0]))
            {
                entries.Add((parts[0], parts.Length > 1 ? parts[1] : ""));
            }
        }

        return entries;
    }

    private static string FormatCode(string format) => format switch
    {
        "SubRip" => "srt",
        "Advanced Sub Station Alpha" => "ass",
        "Sub Station Alpha" => "ssa",
        "WebVTT" => "vtt",
        _ => "other",
    };

    private static JsonNode? TryParse(string body)
    {
        try
        {
            return JsonNode.Parse(body) as JsonObject;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private static List<string>? Answer(JsonNode? json, int expected)
    {
        if (json?["translated"] is not JsonArray array || array.Count != expected)
        {
            return null;
        }

        var lines = array.Select(n => Text(n)).ToList();
        return lines.All(l => l.Length > 0) ? lines : null;
    }

    private static string Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : "";

    private sealed class BlockFailure(string message) : Exception(message)
    {
        public bool OutOfLines { get; init; }
        public bool CanRetry { get; init; }
    }
}
