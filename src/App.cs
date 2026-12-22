using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace SubLingo.SubtitleEdit;

internal sealed class App : Application
{
    public static PluginRequest? Request { get; set; }

    /// <summary>Set by the window when it closes with a result.</summary>
    public static PluginResponse Response { get; set; } = PluginResponse.Cancelled();

    public override void Initialize()
    {
        Name = "SubLingo"; // Shown in the macOS menu bar.
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (Request is { } request)
        {
            RequestedThemeVariant = request.IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                var window = new MainWindow(request, SubLingoClient.Create(), response => Response = response);
                if (Color.TryParse(request.BackgroundColor, out var background))
                {
                    window.Background = new SolidColorBrush(background);
                }

                desktop.MainWindow = window;
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
