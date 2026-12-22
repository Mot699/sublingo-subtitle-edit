using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace SubLingo.SubtitleEdit.Tests;

/// <summary>Stands in for sublingo.cc. Answers "T:" + text unless told otherwise.</summary>
internal sealed class FakeService : HttpMessageHandler
{
    public sealed record Call(string[] Texts, string To, Dictionary<string, string> Headers, JsonNode Body);

    private readonly object _gate = new();
    public List<Call> Calls { get; } = [];

    /// <summary>Gets the call and its number (from 1). Return null for the normal answer.</summary>
    public Func<Call, int, HttpResponseMessage?> Respond { get; set; } = (_, _) => null;

    /// <summary>Holds answers back until the task is done.</summary>
    public Task Ready { get; set; } = Task.CompletedTask;

    public SubLingoClient Client() => new(new HttpClient(this), "https://example.test/api/translate", "subtitle-edit")
    {
        Wait = (_, _) => Task.CompletedTask,
    };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(token))!;
        var call = new Call(
            body["texts"]!.AsArray().Select(t => (string)t!).ToArray(),
            (string)body["to"]!,
            request.Headers.ToDictionary(h => h.Key.ToLowerInvariant(), h => string.Join(",", h.Value)),
            body);
        int number;
        lock (_gate)
        {
            Calls.Add(call);
            number = Calls.Count;
        }

        await Ready.WaitAsync(token);
        return Respond(call, number) ?? Json(HttpStatusCode.OK, new JsonObject
        {
            ["translated"] = new JsonArray(call.Texts.Select(t => (JsonNode?)JsonValue.Create("T:" + t)).ToArray()),
        });
    }

    public static HttpResponseMessage Json(HttpStatusCode status, JsonObject body) =>
        new(status) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };

    public static HttpResponseMessage OutOfLines() =>
        Json(HttpStatusCode.TooManyRequests, new JsonObject { ["error"] = "Today's 2,000 free lines are used up.", ["code"] = "FREE_QUOTA" });
}

internal static class Requests
{
    public static PluginRequest Make(string type, IEnumerable<string> texts, int[]? selected = null, PluginSettings? settings = null, string dataFolder = "") =>
        PluginRequest.Parse(new JsonObject
        {
            ["apiVersion"] = 1,
            ["requestType"] = type,
            ["responseFilePath"] = "response.json",
            ["pluginDataDirectory"] = dataFolder,
            ["uiLanguage"] = "English",
            ["themeColors"] = new JsonObject { ["isDark"] = true, ["backgroundColor"] = "#FF212121" },
            ["subtitle"] = new JsonObject
            {
                ["format"] = "SubRip",
                ["paragraphs"] = new JsonArray(texts.Select((t, i) => (JsonNode?)new JsonObject
                {
                    ["startMs"] = i * 2000,
                    ["endMs"] = i * 2000 + 1500,
                    ["text"] = t,
                    ["style"] = "Default",
                    ["somethingNew"] = i,
                }).ToArray()),
            },
            ["selectedIndices"] = new JsonArray((selected ?? []).Select(i => (JsonNode?)i).ToArray()),
            ["settings"] = settings?.ToJson(),
        }.ToJsonString());

    public static string[] Lines(int count) => Enumerable.Range(1, count).Select(i => "Line " + i).ToArray();
}
