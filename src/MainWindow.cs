using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace SubLingo.SubtitleEdit;

/// <summary>Options, progress, and what to do when a translation stops halfway.</summary>
internal sealed class MainWindow : Window
{
    private static readonly (OutputMode Mode, string Label)[] Modes =
    [
        (OutputMode.Replace, "Replace the text"),
        (OutputMode.OriginalOnTop, "Keep both, original on top"),
        (OutputMode.TranslationOnTop, "Keep both, translation on top"),
    ];

    private readonly PluginRequest _request;
    private readonly SubLingoClient _client;
    private readonly Action<PluginResponse> _finish;
    private readonly bool _configureOnly;

    private readonly ComboBox _language = new() { ItemsSource = Languages.Names, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _otherLanguage = new();
    private readonly ComboBox _scope = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _mode = new() { ItemsSource = Modes.Select(m => m.Label).ToArray(), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _glossary = new() { AcceptsReturn = true, Height = 84, TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _creditKey = new();
    private readonly StackPanel _options = new() { Spacing = 10 };
    private readonly ProgressBar _progress = new() { Minimum = 0, IsVisible = false };
    private readonly SelectableTextBlock _status = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly HyperlinkButton _buy = new()
    {
        Content = "Get 10,000 lines for $5",
        NavigateUri = new Uri("https://sublingo.cc/credits?ref=quota-subtitle-edit"),
        Padding = new Thickness(0),
        IsVisible = false,
    };

    private readonly Button _start = new() { IsDefault = true };
    private readonly Button _keep = new() { IsVisible = false };
    private readonly Button _cancel = new() { Content = "Cancel", IsCancel = true };

    // Set once a translation has been started; kept so that "Continue" only sends what is missing.
    private List<int> _indices = [];
    private string?[]? _lines;
    private CancellationTokenSource? _running;
    private bool _finished;

    public MainWindow(PluginRequest request, SubLingoClient client, Action<PluginResponse> finish)
    {
        _request = request;
        _client = client;
        _finish = finish;
        _configureOnly = request.RequestType == "configure";

        Title = _configureOnly ? "SubLingo Translate: Batch convert settings" : "SubLingo Translate";
        Width = 500;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        ShowSettings(request.Settings ?? new PluginSettings { Language = Languages.FromUiLanguage(request.UiLanguage) });
        _start.Content = _configureOnly ? "Save" : "Translate";
        _start.Click += async (_, _) => await StartAsync();
        _keep.Click += (_, _) => Finish(_lines!);
        _cancel.Click += (_, _) => Cancel();
        Closing += OnClosing;
        Content = BuildLayout();
    }

    private Control BuildLayout()
    {
        _options.Children.Add(Row("Translate to", _language));
        _options.Children.Add(Row("Other language", _otherLanguage, "Optional. Overrides the list, e.g. Brazilian Portuguese."));
        if (!_configureOnly)
        {
            // Subtitle Edit has already asked "selected or all", so only offer what it can't: going on to the end.
            var selected = _request.SelectedIndices.Count;
            _scope.ItemsSource = selected == 0
                ? new[] { "All lines" }
                : new[] { selected == 1 ? "The selected line" : $"The {selected} selected lines", "From the first selected line to the end" };
            _scope.SelectedIndex = 0;
            _scope.IsEnabled = selected > 0;
            _options.Children.Add(Row("Lines", _scope));
        }

        _options.Children.Add(Row("Result", _mode));
        _options.Children.Add(Row("Names and terms", _glossary, $"One per line: source = translation. A word on its own stays as it is. Up to {SubLingoClient.FreeGlossary}, or {SubLingoClient.PaidGlossary} with a credit key."));

        return new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 12,
            Children =
            {
                _options,
                Row("Credit key", _creditKey, "Optional. Without one, 2,000 lines a day are free, within 10,000 a day for all users of this plugin together."),
                _progress,
                _status,
                _buy,
                Hint("The text of the lines is sent to sublingo.cc for translation. The file name and timing are not."),
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { _keep, _start, _cancel },
                },
            },
        };
    }

    private static Control Row(string label, Control input, string? hint = null)
    {
        var right = new StackPanel { Spacing = 3, Children = { input } };
        if (hint is not null)
        {
            right.Children.Add(Hint(hint));
        }

        var name = new TextBlock { Text = label, Margin = new Thickness(0, 6, 12, 0), VerticalAlignment = VerticalAlignment.Top };
        Grid.SetColumn(right, 1);
        return new Grid { ColumnDefinitions = new ColumnDefinitions("130,*"), Children = { name, right } };
    }

    private static TextBlock Hint(string text) => new() { Text = text, FontSize = 12, Opacity = 0.75, TextWrapping = TextWrapping.Wrap };

    private void ShowSettings(PluginSettings settings)
    {
        _language.SelectedItem = Languages.Names.Contains(settings.Language) ? settings.Language : "English";
        _otherLanguage.Text = settings.OtherLanguage;
        _mode.SelectedIndex = Array.FindIndex(Modes, m => m.Mode == settings.Mode);
        _glossary.Text = settings.Glossary;
        _creditKey.Text = settings.CreditKey;
    }

    private PluginSettings ReadSettings() => new()
    {
        Language = _language.SelectedItem as string ?? "English",
        OtherLanguage = _otherLanguage.Text ?? "",
        Mode = Modes[Math.Max(0, _mode.SelectedIndex)].Mode,
        Glossary = _glossary.Text ?? "",
        CreditKey = _creditKey.Text ?? "",
    };

    private async Task StartAsync()
    {
        var settings = ReadSettings();
        if (SubLingoClient.Problem(settings) is { } problem)
        {
            ShowStatus(problem);
            return;
        }

        if (_configureOnly)
        {
            CloseWith(PluginResponse.SettingsOnly(settings));
            return;
        }

        var paragraphs = _request.Paragraphs!;
        if (_lines is null)
        {
            _indices = SubtitleLines.Pick(paragraphs, _request.SelectedIndices, toEnd: _scope.SelectedIndex == 1);
            if (_indices.Count == 0)
            {
                ShowStatus("There is nothing to translate in these lines. Comments, drawings and lines without words are skipped.");
                return;
            }
        }

        var texts = _indices.Select(i => SubtitleLines.ToApi(SubtitleLines.TextOf(paragraphs[i]))).ToList();
        SetRunning(true);
        ShowProgress(_lines?.Count(l => l is not null) ?? 0);
        using var running = new CancellationTokenSource();
        _running = running;
        TranslationResult result;
        try
        {
            result = await _client.TranslateAsync(
                texts, settings, _request.Format, batch: false, _lines,
                done => Dispatcher.UIThread.Post(() =>
                {
                    // Blocks finish on different threads, so reports can arrive late or out of order.
                    if (_running is not null && done > _progress.Value)
                    {
                        ShowProgress(done);
                    }
                }),
                stop: running.Token);
        }
        finally
        {
            _running = null;
        }

        SetRunning(false);
        if (result.IsComplete)
        {
            Finish(result.Lines);
            return;
        }

        // Stopped halfway. The options stay locked, so everything finished so far still fits together.
        _lines = result.Lines;
        _buy.IsVisible = result.OutOfLines;
        var reason = result.Error ?? "Stopped.";
        if (result.Done == 0)
        {
            _lines = null;
            _start.Content = "Translate";
            ShowStatus(reason);
            return;
        }

        _options.IsEnabled = false;
        _start.Content = "Continue";
        _keep.Content = $"Keep {result.Done} translated lines";
        _keep.IsVisible = true;
        _cancel.Content = "Discard";
        _cancel.IsCancel = false; // Esc must not throw away lines that are already paid for.
        ShowStatus($"{reason} {result.Done} of {texts.Count} lines are translated. Still missing: {SubtitleLines.Missing(_indices, result.Lines)}.");
    }

    private void ShowProgress(int done)
    {
        _progress.Maximum = _indices.Count;
        _progress.Value = done;
        if (_running is not { IsCancellationRequested: true })
        {
            ShowStatus($"Translating: {done} of {_indices.Count} lines");
        }
    }

    private void SetRunning(bool running)
    {
        _options.IsEnabled = !running;
        _creditKey.IsEnabled = !running;
        _start.IsEnabled = !running;
        _progress.IsVisible = running;
        _keep.IsVisible = false;
        _buy.IsVisible = false;
        _cancel.Content = running ? "Stop" : "Cancel";
        _cancel.IsEnabled = true;
        _cancel.IsCancel = true;
    }

    private void ShowStatus(string text)
    {
        _status.Text = text;
        _status.IsVisible = true;
    }

    private void Cancel()
    {
        if (_running is not null)
        {
            Stop();
        }
        else if (_lines is not null)
        {
            // "Discard". The settings are still saved: a credit key may have been entered just now.
            CloseWith(PluginResponse.SettingsOnly(ReadSettings()));
        }
        else
        {
            Close();
        }
    }

    private void Stop()
    {
        _running!.Cancel();
        _cancel.IsEnabled = false;
        _cancel.Content = "Stopping…";
        ShowStatus("Stopping. Waiting for the lines that were already sent, so that they are not lost. This can take a minute.");
    }

    /// <summary>Closing the window by its frame must not lose translated lines without asking.</summary>
    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_finished || e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown)
        {
            return;
        }

        if (_running is { } running)
        {
            e.Cancel = true;
            if (!running.IsCancellationRequested)
            {
                Stop();
            }
        }
        else if (_lines is not null)
        {
            e.Cancel = true;
            ShowStatus($"{_lines.Count(l => l is not null)} translated lines are not in your subtitle yet. Choose Keep, Continue or Discard.");
        }
    }

    private void Finish(string?[] lines)
    {
        var settings = ReadSettings();
        var done = lines.Count(l => l is not null);
        var missing = SubtitleLines.Missing(_indices, lines);
        CloseWith(PluginResponse.Translated(
            $"Translated {done} lines to {settings.TargetLanguage}." + (missing.Length > 0 ? $" Not translated: {missing}." : ""),
            _request.Format,
            SubtitleLines.Apply(_request.Paragraphs!, _indices, lines, settings.Mode),
            settings));
    }

    private void CloseWith(PluginResponse response)
    {
        _finished = true;
        _finish(response);
        Close();
    }
}
