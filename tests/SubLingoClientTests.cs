using System.Net;
using System.Text.Json.Nodes;
using Xunit;

namespace SubLingo.SubtitleEdit.Tests;

public class SubLingoClientTests
{
    private static readonly PluginSettings Spanish = new() { Language = "Spanish" };

    private static Task<TranslationResult> Run(FakeService service, string[] texts, PluginSettings? settings = null, string?[]? earlier = null, CancellationToken stop = default) =>
        service.Client().TranslateAsync(texts, settings ?? Spanish, "SubRip", batch: false, earlier, stop: stop);

    [Fact]
    public async Task Answers_come_back_in_order_and_the_job_is_counted_once()
    {
        var service = new FakeService();
        var texts = Requests.Lines(95);
        var result = await Run(service, texts);
        Assert.True(result.IsComplete);
        Assert.Null(result.Error);
        Assert.Equal(texts.Select(t => "T:" + t), result.Lines);
        Assert.Equal(new[] { 5, 30, 30, 30 }, service.Calls.Select(c => c.Texts.Length).Order());
        Assert.All(service.Calls, c => Assert.Equal("subtitle-edit", c.Headers["x-sl-ref"]));
        Assert.All(service.Calls, c => Assert.Equal("Spanish", c.To));
        Assert.All(service.Calls, c => Assert.False(c.Headers.ContainsKey("x-sublingo-key")));
        var job = Assert.Single(service.Calls, c => c.Headers.ContainsKey("x-sl-job"));
        Assert.Equal("95", job.Headers["x-sl-lines"]);
        Assert.Equal("srt", job.Headers["x-sl-fmt"]);
        Assert.Equal("Line 1", job.Texts[0]);
    }

    [Fact]
    public async Task A_typed_language_the_key_and_the_glossary_are_sent()
    {
        var service = new FakeService();
        await Run(service, ["a"], new PluginSettings
        {
            Language = "Spanish",
            OtherLanguage = " Brazilian Portuguese ",
            CreditKey = " KEY-1 ",
            Glossary = "Ryouiki Tenkai = Domain Expansion\r\n# note\r\n\r\nGojo\nA -> B",
        });
        var call = Assert.Single(service.Calls);
        Assert.Equal("Brazilian Portuguese", call.To);
        Assert.Equal("KEY-1", call.Headers["x-sublingo-key"]);
        Assert.Equal(
            """[{"source":"Ryouiki Tenkai","target":"Domain Expansion"},{"source":"Gojo","target":""},{"source":"A","target":"B"}]""",
            call.Body["glossary"]!.ToJsonString());
    }

    [Fact]
    public async Task Running_out_of_lines_keeps_what_is_done_and_continue_sends_only_the_rest()
    {
        var service = new FakeService { Respond = (call, _) => call.Texts[0] == "Line 91" ? FakeService.OutOfLines() : null };
        var texts = Requests.Lines(200);
        var first = await Run(service, texts);
        Assert.False(first.IsComplete);
        Assert.True(first.OutOfLines);
        Assert.Contains("free lines are used up", first.Error);
        Assert.True(first.Done >= 90);
        Assert.Null(first.Lines[90]);
        Assert.Single(service.Calls, c => c.Texts[0] == "Line 91"); // no point in retrying

        var sent = service.Calls.Count;
        service.Respond = (_, _) => null;
        var second = await Run(service, texts, earlier: first.Lines);
        Assert.True(second.IsComplete);
        Assert.Equal(texts.Select(t => "T:" + t), second.Lines);
        Assert.Equal(200 - first.Done, service.Calls.Skip(sent).Sum(c => c.Texts.Length));
    }

    [Fact]
    public async Task A_passing_problem_is_retried()
    {
        var service = new FakeService
        {
            Respond = (_, number) => number switch
            {
                1 => FakeService.Json(HttpStatusCode.InternalServerError, new JsonObject { ["error"] = "Incomplete translation." }),
                2 => throw new HttpRequestException("connection reset"),
                _ => null,
            },
        };
        var result = await Run(service, ["a"]);
        Assert.True(result.IsComplete);
        Assert.Equal(3, service.Calls.Count);
    }

    [Fact]
    public async Task A_lasting_problem_is_reported_after_three_attempts()
    {
        var service = new FakeService { Respond = (_, _) => new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent("<html>") } };
        var result = await Run(service, ["a"]);
        Assert.Equal(3, service.Calls.Count);
        Assert.Contains("HTTP 502", result.Error);
        Assert.False(result.OutOfLines);
    }

    [Theory]
    [InlineData(503, "DAILY_CAP", false)]
    [InlineData(401, "CREDITS_NOT_FOUND", false)]
    [InlineData(429, "PLUGIN_DAILY_CAP", true)]
    [InlineData(429, "CREDITS_EMPTY", true)]
    public async Task Final_answers_are_shown_and_not_retried(int status, string code, bool outOfLines)
    {
        var service = new FakeService { Respond = (_, _) => FakeService.Json((HttpStatusCode)status, new JsonObject { ["error"] = "Why.", ["code"] = code }) };
        var result = await Run(service, ["a"]);
        Assert.Single(service.Calls);
        Assert.Equal("Why.", result.Error);
        Assert.Equal(outOfLines, result.OutOfLines);
    }

    [Fact]
    public async Task A_wrong_number_of_lines_is_never_applied()
    {
        var service = new FakeService { Respond = (_, _) => FakeService.Json(HttpStatusCode.OK, new JsonObject { ["translated"] = new JsonArray("x") }) };
        var result = await Run(service, ["a", "b"]);
        Assert.Equal(0, result.Done);
        Assert.Contains("unexpected answer", result.Error);
    }

    [Fact]
    public async Task Stop_keeps_finished_lines_and_is_not_an_error()
    {
        using var stop = new CancellationTokenSource();
        var service = new FakeService();
        service.Respond = (_, number) =>
        {
            if (number == 3)
            {
                stop.Cancel();
            }

            return null;
        };
        var result = await Run(service, Requests.Lines(3000), stop: stop.Token);
        Assert.Null(result.Error);
        Assert.False(result.IsComplete);
        Assert.True(service.Calls.Count < 20);
        Assert.Equal(service.Calls.Sum(c => c.Texts.Length), result.Done);
    }

    [Fact]
    public async Task Lines_already_sent_when_stopping_are_waited_for_and_kept()
    {
        using var stop = new CancellationTokenSource();
        var ready = new TaskCompletionSource();
        var service = new FakeService { Ready = ready.Task };
        var running = Run(service, Requests.Lines(3000), stop: stop.Token);
        for (var i = 0; i < 500 && service.Calls.Count < 4; i++)
        {
            await Task.Delay(10);
        }

        stop.Cancel();
        await Task.Delay(50);
        Assert.False(running.IsCompleted);
        ready.SetResult();
        var result = await running;
        Assert.Equal(4, service.Calls.Count);
        Assert.Equal(120, result.Done);
        Assert.Null(result.Error);
    }

    // A lost answer may already have been counted, so only free lines are sent again without asking.
    [Theory]
    [InlineData("", false, 3)]
    [InlineData("KEY-1", false, 1)]
    [InlineData("KEY-1", true, 3)]
    public async Task Credits_are_never_risked_twice(string key, bool neverSent, int attempts)
    {
        var service = new FakeService
        {
            Respond = (_, _) => throw new HttpRequestException(neverSent ? HttpRequestError.NameResolutionError : HttpRequestError.ResponseEnded, "gone"),
        };
        var result = await Run(service, ["a"], Spanish with { CreditKey = key });
        Assert.Equal(attempts, service.Calls.Count);
        Assert.Equal(attempts == 1, result.Error!.Contains("may already have been taken"));
    }

    [Theory]
    [InlineData("", 20, true)]
    [InlineData("", 21, false)]
    [InlineData("KEY-1", 200, true)]
    [InlineData("KEY-1", 201, false)]
    public async Task A_glossary_the_service_would_cut_is_refused_before_sending(string key, int entries, bool accepted)
    {
        var service = new FakeService();
        var glossary = string.Join("\n", Enumerable.Range(1, entries).Select(i => $"Name {i} = N{i}").Append("name 1 = again"));
        var result = await Run(service, ["a"], Spanish with { CreditKey = key, Glossary = glossary });
        Assert.Equal(accepted, result.IsComplete);
        Assert.Equal(accepted ? 1 : 0, service.Calls.Count);
        if (!accepted)
        {
            Assert.Contains($"There are {entries} names", result.Error);
        }
    }

    [Fact]
    public async Task A_term_the_service_would_cut_is_refused_before_sending()
    {
        var service = new FakeService();
        var result = await Run(service, ["a"], Spanish with { Glossary = "a = b\n" + new string('x', 81) });
        Assert.Empty(service.Calls);
        Assert.Contains("Entry 2", result.Error);
    }

    [Fact]
    public async Task A_key_with_stray_characters_is_refused_before_sending()
    {
        var service = new FakeService();
        var result = await Run(service, ["a"], Spanish with { CreditKey = "ключ" });
        Assert.Empty(service.Calls);
        Assert.Contains("credit key", result.Error);
    }
}
