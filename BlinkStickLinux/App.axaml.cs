using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;

namespace BlinkStickLinux;

public class App : Application
{
    // Single config instance shared by the app (for the theme) and the main
    // window (for color/toggle settings).
    public static ConfigWriter Config { get; } = new();

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // Apply the saved light/dark/system preference before any window is
        // created, so the first frame is already in the right variant.
        ApplyTheme(Config.loadedConfig?.Theme);

        // Safety net: a GUI action (a failed config save, a missing device, etc.)
        // should never take the whole app down. Log it and keep running; the
        // individual handlers surface a friendly message in the window.
        Dispatcher.UIThread.UnhandledException += (s, e) =>
        {
            Console.Error.WriteLine("Unhandled exception: " + e.Exception);
            e.Handled = true;
        };

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow(Config);
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Sets the app-wide light/dark theme variant. "Light"/"Dark" force that
    /// variant; anything else (including null) falls back to "System" so the
    /// app follows the OS preference.
    /// </summary>
    public void ApplyTheme(string? theme)
    {
        RequestedThemeVariant = theme?.ToLowerInvariant() switch
        {
            "light" => ThemeVariant.Light,
            "dark" => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
    }
}
