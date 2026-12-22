using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace SubLingo.SubtitleEdit;

/// <summary>
/// Remembers translated blocks for a week, so that running a batch again after it stopped
/// goes on where it was instead of using lines for the same text twice.
/// </summary>
internal sealed class FinishedBlocks
{
    private readonly string _folder;

    private FinishedBlocks(string folder) => _folder = folder;

    /// <param name="dataFolder">The folder Subtitle Edit gives the plugin. Empty in older versions.</param>
    /// <returns>Null when nothing can be stored. The translation then simply works without it.</returns>
    public static FinishedBlocks? Open(string dataFolder)
    {
        if (dataFolder.Length == 0)
        {
            return null;
        }

        try
        {
            var folder = Path.Combine(dataFolder, "finished");
            Directory.CreateDirectory(folder);
            foreach (var file in Directory.GetFiles(folder))
            {
                if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-7))
                {
                    File.Delete(file);
                }
            }

            return new FinishedBlocks(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The same text with the same language and glossary gets the same id.</summary>
    public static string Id(string language, IEnumerable<(string Source, string Target)> glossary, IEnumerable<string> texts)
    {
        var all = new JsonArray(language, Strings(glossary.SelectMany(g => new[] { g.Source, g.Target })), Strings(texts));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(all.ToJsonString())));
    }

    public JsonNode? Find(string id)
    {
        try
        {
            var file = PathOf(id);
            return File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file)) as JsonObject : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    public void Save(string id, IEnumerable<string> translated)
    {
        try
        {
            // Written under another name first: a crash must not leave half a block behind.
            var partial = PathOf(id) + ".tmp";
            File.WriteAllText(partial, new JsonObject { ["translated"] = Strings(translated) }.ToJsonString());
            File.Move(partial, PathOf(id), overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Only costs the shortcut on the next run.
        }
    }

    private string PathOf(string id) => Path.Combine(_folder, id + ".json");

    private static JsonArray Strings(IEnumerable<string> values) => new(values.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());
}
