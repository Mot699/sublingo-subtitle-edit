using System.Text.Json.Nodes;
using Xunit;

namespace SubLingo.SubtitleEdit.Tests;

public class PluginTests
{
    private static readonly PluginSettings French = new() { Language = "French", CreditKey = "K", Glossary = "a = b", Mode = OutputMode.OriginalOnTop };

    [Fact]
    public async Task Batch_translates_every_line_with_the_saved_settings()
    {
        var service = new FakeService();
        // A selection must not matter in a batch.
        var request = Requests.Make("batch", ["One", "2", "Three"], [0], French with { Mode = OutputMode.Replace });
        var json = JsonNode.Parse((await BatchRunner.RunAsync(request, service.Client())).ToJson())!;
        Assert.Equal("ok", (string)json["status"]!);
        Assert.Equal("SubRip", (string)json["subtitle"]!["format"]!);
        Assert.Equal(new[] { "T:One", "2", "T:Three" }, json["subtitle"]!["paragraphs"]!.AsArray().Select(SubtitleLines.TextOf));
        Assert.Equal("French", service.Calls[0].To);
        Assert.Equal("se-batch", service.Calls[0].Headers["x-sl-mode"]);
    }

    [Fact]
    public async Task Batch_never_returns_a_half_translated_file()
    {
        var service = new FakeService { Respond = (call, _) => call.Texts[0] == "Line 31" ? FakeService.OutOfLines() : null };
        var response = await BatchRunner.RunAsync(Requests.Make("batch", Requests.Lines(60), settings: French), service.Client());
        Assert.Equal("error", response.Status);
        Assert.Null(response.Paragraphs);
        Assert.Contains("30 of 60", response.Message);
        Assert.Contains("free lines are used up", response.Message);
    }

    [Fact]
    public async Task Running_a_batch_again_goes_on_where_it_stopped()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var service = new FakeService { Respond = (call, _) => call.Texts[0] == "Line 31" ? FakeService.OutOfLines() : null };
            PluginRequest Request(PluginSettings settings) => Requests.Make("batch", Requests.Lines(60), settings: settings, dataFolder: folder);
            var settings = French with { Mode = OutputMode.Replace };
            var stopped = await BatchRunner.RunAsync(Request(settings), service.Client());
            Assert.Equal("error", stopped.Status);
            Assert.Contains("not counted twice", stopped.Message);

            service.Respond = (_, _) => null;
            service.Calls.Clear();
            var finished = await BatchRunner.RunAsync(Request(settings), service.Client());
            Assert.Equal("Line 31", Assert.Single(service.Calls).Texts[0]);
            Assert.Equal(Requests.Lines(60).Select(t => "T:" + t), finished.Paragraphs!.Select(SubtitleLines.TextOf));

            // Another language is another job.
            service.Calls.Clear();
            await BatchRunner.RunAsync(Request(settings with { Language = "German" }), service.Client());
            Assert.Equal(2, service.Calls.Count);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task A_batch_file_without_words_is_left_alone()
    {
        var service = new FakeService();
        var response = await BatchRunner.RunAsync(Requests.Make("batch", ["1", "♪"], settings: French), service.Client());
        Assert.Equal("ok", response.Status);
        Assert.Null(response.Paragraphs);
        Assert.Empty(service.Calls);
    }

    [Fact]
    public async Task Batch_without_settings_asks_for_them()
    {
        var service = new FakeService();
        var response = await BatchRunner.RunAsync(Requests.Make("batch", ["a"]), service.Client());
        Assert.Equal("error", response.Status);
        Assert.Contains("Configure", response.Message);
        Assert.Empty(service.Calls);
    }

    [Fact]
    public void Settings_survive_a_round_trip_through_Subtitle_Edit()
    {
        var saved = JsonNode.Parse(PluginResponse.SettingsOnly(French).ToJson())!;
        Assert.Null(saved["subtitle"]);
        Assert.Equal(French, PluginSettings.FromJson(saved["settings"]));
        Assert.Null(PluginSettings.FromJson(null));
        Assert.Equal(new PluginSettings(), PluginSettings.FromJson(new JsonObject { ["mode"] = "gone", ["language"] = 5 }));
    }

    [Fact]
    public void Older_versions_without_paragraphs_get_a_clear_message()
    {
        var request = PluginRequest.Parse("""{"requestType":"run","responseFilePath":"r.json","theme":"Dark","subtitle":{"subRip":"1"}}""");
        Assert.Null(request.Paragraphs);
        Assert.Null(request.Settings);
        Assert.Empty(request.SelectedIndices);
        Assert.True(request.IsDark);
    }

    [Theory]
    [InlineData("Spanish", "Spanish")]
    [InlineData("ChineseSimplified", "Chinese (Simplified)")]
    [InlineData("Portuguese (Brazil)", "Portuguese")]
    [InlineData("Central Kurdish", "English")]
    public void The_first_target_follows_the_interface_language(string ui, string expected) =>
        Assert.Equal(expected, Languages.FromUiLanguage(ui));

    [Fact]
    public void The_manifest_matches_the_program()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "plugin.json")))
        {
            root = Directory.GetParent(root)!.FullName;
        }

        var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "plugin.json")))!;
        Assert.Equal(typeof(PluginRequest).Assembly.GetName().Version!.ToString(3), (string)manifest["version"]!);
        Assert.Equal("SubLingo.exe", (string)manifest["executables"]!["windows"]!);
    }
}
