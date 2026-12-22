using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;

namespace SubLingo.SubtitleEdit.Tests;

/// <summary>Drives the real window without a screen. Set SCREENSHOTS to a folder to keep pictures of it.</summary>
public class WindowTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(WindowTests));

    private static Task OnScreen(Func<Task> test) => Session.Dispatch(async () =>
    {
        await test();
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task Translate_all_lines_and_hand_them_back() => OnScreen(async () =>
    {
        var (window, results) = Open(Requests.Make("run", Requests.Lines(65)), new FakeService());
        Snap(window, "options");
        Click(window, "Translate");
        await Until(() => results.Count == 1);
        Assert.Equal("ok", results[0].Status);
        Assert.Equal("T:Line 65", SubtitleLines.TextOf(results[0].Paragraphs![64]));
        Assert.Equal("English", results[0].Settings!.Language);
    });

    [Fact]
    public Task Out_of_lines_offers_keep_buy_and_continue() => OnScreen(async () =>
    {
        var service = new FakeService { Respond = (call, _) => call.Texts[0] == "Line 61" ? FakeService.OutOfLines() : null };
        var (window, results) = Open(Requests.Make("run", Requests.Lines(65)), service);
        Click(window, "Translate");
        await Until(() => Visible(window, "Continue"));
        Snap(window, "out-of-lines");
        Assert.True(Visible(window, "Keep 60 translated lines"));
        Assert.True(window.GetVisualDescendants().OfType<HyperlinkButton>().Single().IsVisible);
        Assert.Empty(results);

        service.Respond = (_, _) => null;
        var sent = service.Calls.Count;
        Click(window, "Continue");
        await Until(() => results.Count == 1);
        Assert.Equal(sent + 1, service.Calls.Count);
        Assert.Equal("T:Line 1", SubtitleLines.TextOf(results[0].Paragraphs![0]));
        Assert.Equal("T:Line 65", SubtitleLines.TextOf(results[0].Paragraphs![64]));
    });

    [Fact]
    public Task Keeping_a_partial_result_leaves_the_rest_as_it_was() => OnScreen(async () =>
    {
        var service = new FakeService { Respond = (call, _) => call.Texts[0] == "Line 31" ? FakeService.OutOfLines() : null };
        var (window, results) = Open(Requests.Make("run", Requests.Lines(40)), service);
        Click(window, "Translate");
        await Until(() => Visible(window, "Keep 30 translated lines"));
        Click(window, "Keep 30 translated lines");
        await Until(() => results.Count == 1);
        Assert.Equal("T:Line 30", SubtitleLines.TextOf(results[0].Paragraphs![29]));
        Assert.Equal("Line 31", SubtitleLines.TextOf(results[0].Paragraphs![30]));
        Assert.Contains("Not translated: 31-", results[0].Message);
    });

    [Fact]
    public Task Closing_the_window_never_loses_translated_lines_without_asking() => OnScreen(async () =>
    {
        var ready = new TaskCompletionSource();
        var service = new FakeService { Ready = ready.Task };
        var (window, results) = Open(Requests.Make("run", Requests.Lines(200)), service);
        Click(window, "Translate");
        await Until(() => service.Calls.Count == 4);
        window.Close();
        Assert.True(window.IsVisible);
        Assert.False(Button(window, "Stopping…")!.IsEnabled);

        ready.SetResult();
        await Until(() => Visible(window, "Keep 120 translated lines"));
        Snap(window, "stopped");
        Assert.Contains("Still missing: 121-200", Status(window));
        Assert.False(Button(window, "Discard")!.IsCancel);
        window.Close();
        Assert.True(window.IsVisible);
        Assert.Contains("not in your subtitle yet", Status(window));
        Assert.Empty(results);

        Click(window, "Discard");
        await Until(() => results.Count == 1);
        Assert.Null(results[0].Paragraphs);
        Assert.NotNull(results[0].Settings);
        Assert.False(window.IsVisible);
        Assert.Equal(4, service.Calls.Count);
    });

    [Theory]
    [InlineData("run", "Translate")]
    [InlineData("configure", "Save")]
    public Task A_glossary_that_is_too_long_is_reported_before_anything_happens(string type, string button) => OnScreen(() =>
    {
        var service = new FakeService();
        var glossary = string.Join("\n", Enumerable.Range(1, 21).Select(i => "Name " + i));
        var (window, results) = Open(Requests.Make(type, ["a"], settings: new PluginSettings { Glossary = glossary }), service);
        Click(window, button);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("There are 21 names", Status(window));
        Assert.Empty(service.Calls);
        Assert.Empty(results);
        window.Close();
        Assert.False(window.IsVisible);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Failing_before_the_first_line_lets_the_user_change_the_options() => OnScreen(async () =>
    {
        var service = new FakeService { Respond = (_, _) => FakeService.OutOfLines() };
        var (window, results) = Open(Requests.Make("run", Requests.Lines(5)), service);
        Click(window, "Translate");
        await Until(() => service.Calls.Count == 1 && Visible(window, "Translate") && Button(window, "Translate")!.IsEnabled);
        Assert.Contains("free lines are used up", Status(window));
        // Without a selection there is only one choice of lines, so that box stays disabled.
        Assert.All(window.GetVisualDescendants().OfType<ComboBox>(), c => Assert.Equal(c.ItemCount > 1, c.IsEffectivelyEnabled));
        Assert.Empty(results);
    });

    [Theory]
    [InlineData(0, new[] { "Line 3", "Line 4" })]
    [InlineData(1, new[] { "Line 3", "Line 4", "Line 5" })]
    public Task A_selection_can_be_translated_alone_or_to_the_end(int scope, string[] expected) => OnScreen(async () =>
    {
        var service = new FakeService();
        var (window, results) = Open(Requests.Make("run", Requests.Lines(5), [2, 3]), service);
        var choice = window.GetVisualDescendants().OfType<ComboBox>().Single(c => c.ItemCount == 2);
        Assert.Equal("The 2 selected lines", choice.SelectedItem);
        choice.SelectedIndex = scope;
        Click(window, "Translate");
        await Until(() => results.Count == 1);
        Assert.Equal(expected, service.Calls.Single().Texts);
    });

    [Fact]
    public Task Batch_settings_are_saved_without_touching_a_subtitle() => OnScreen(async () =>
    {
        var service = new FakeService();
        var (window, results) = Open(Requests.Make("configure", []), service);
        Snap(window, "batch-settings");
        Click(window, "Save");
        await Until(() => results.Count == 1);
        Assert.Equal("ok", results[0].Status);
        Assert.Null(results[0].Paragraphs);
        Assert.NotNull(results[0].Settings);
        Assert.Empty(service.Calls);
    });

    private static (MainWindow Window, List<PluginResponse> Results) Open(PluginRequest request, FakeService service)
    {
        var results = new List<PluginResponse>();
        var window = new MainWindow(request, service.Client(), results.Add);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, results);
    }

    private static Button? Button(Window window, string label) =>
        window.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => (b.Content as string) == label);

    private static string Status(Window window) => window.GetVisualDescendants().OfType<SelectableTextBlock>().Single().Text ?? "";

    private static bool Visible(Window window, string label) => Button(window, label) is { IsVisible: true };

    private static void Click(Window window, string label) =>
        Button(window, label)!.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(done(), "Timed out.");
    }

    private static void Snap(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("SCREENSHOTS") is not { Length: > 0 } folder)
        {
            return;
        }

        Directory.CreateDirectory(folder);
        window.CaptureRenderedFrame()!.Save(Path.Combine(folder, name + ".png"));
    }
}
