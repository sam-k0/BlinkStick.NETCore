using System;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using BlinkStickNETCore;

namespace BlinkStickLinux;

public partial class MainWindow : Window
{
    private readonly ConfigWriter configWriter;
    private readonly BlinkStickFlex blinkstick = new();
    private AnimMode _animMode = AnimMode.Off;
    private Thread? _animThread;
    private volatile bool _animRunning;
    private byte[]? _lastPattern;  // last pattern written, to skip redundant USB writes
    private DateTime _animStart = DateTime.Now;
    private double[] _intensity;   // shared per-LED intensity buffer (0..1)
    private Color _currentColor;   // snapshot of the spectrum color for the loop
    private bool _isApplyingConfig; // suppress auto-apply/save while restoring config
    private readonly object _writeLock = new(); // serializes LED writes across threads

    public MainWindow() : this(null)
    {
    }

    public MainWindow(ConfigWriter? config)
    {
        configWriter = config ?? new ConfigWriter();
        InitializeComponent();

        _intensity = new double[blinkstick.GetNumLeds()];
        Array.Fill(_intensity, 1.0);

        _currentColor = colorSpectrum.Color;
        colorSpectrum.ColorChanged += (s, e) =>
        {
            if (_isApplyingConfig)
            {
                return;
            }
            _currentColor = e.NewColor;
        };
        // Only write color on-release
        colorSpectrum.AddHandler(
            InputElement.PointerReleasedEvent,
            new EventHandler<PointerReleasedEventArgs>(Spectrum_PointerReleased),
            RoutingStrategies.Bubble,
            handledEventsToo: true);

        turnOffSwitch.IsChecked = configWriter.loadedConfig.TurnOffOnExit == true;
        turnOffSwitch.IsCheckedChanged += (s, e) => SaveTurnOff(turnOffSwitch.IsChecked == true);

        // Restoring goes through App's tray handlers, which set the state
        // back to Normal and re-show the window.
        PropertyChanged += (s, e) =>
        {
            if (e.Property != WindowStateProperty)
            {
                return;
            }
            if (e.NewValue is WindowState state)
            {
                if (state == WindowState.Minimized)
                {
                    ShowInTaskbar = false;
                    Hide();
                }
                else if (state == WindowState.Normal)
                {
                    ShowInTaskbar = true;
                    Activate();
                }
            }
        };

        // Load config
        Console.WriteLine("Loading config");

        ApplyConfig();

        // Restore the saved animation mode (defaults to Off).
        var savedMode = configWriter.loadedConfig.AnimMode switch
        {
            "Sinewave" => AnimMode.Sinewave,
            "Droplet" => AnimMode.Droplet,
            "Wave" => AnimMode.Wave,
            _ => AnimMode.Off,
        };
        SetAnimMode(savedMode, persist: false);
    }


    private void ApplyColor(Color c)
    {
        try
        {
            lock (_writeLock)
            {
                blinkstick.SetColorAll(0, [c.R, c.G, c.B]);
            }
            SetStatus("Color applied.");
        }
        catch (Exception ex)
        {
            SetStatus($"Could not set color: {ex.Message}");
        }
    }

    private void SaveStartupColor(Color c)
    {
        var config = configWriter.loadedConfig;
        if (config == null)
        {
            return;
        }
        config.StartupColor = new Tuple<int, int, int>(c.R, c.G, c.B);
        try
        {
            configWriter.Save(config);
        }
        catch (Exception ex)
        {
            SetStatus($"Could not save config: {ex.Message}");
        }
    }

    private void Spectrum_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_isApplyingConfig)
        {
            return;
        }
        var c = colorSpectrum.Color;
        ApplyColor(c);
        SaveStartupColor(c);
    }

    private void Preset_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag })
        {
            return;
        }

        var parts = tag.Split(',');
        byte r = byte.Parse(parts[0]);
        byte g = byte.Parse(parts[1]);
        byte b = byte.Parse(parts[2]);

        // Reflect the preset in the picker, then apply + persist it.
        var c = MakeColor(r, g, b);
        colorSpectrum.Color = c;
        _currentColor = c; // keep the animation loop in sync
        ApplyColor(c);
        SaveStartupColor(c);
    }

    private static Color MakeColor(byte r, byte g, byte b) => Color.FromArgb(255, r, g, b);

    private static string Hex(byte r, byte g, byte b) => $"#{r:X2}{g:X2}{b:X2}";

    private static Color Contrast(Color c)
    {
        double lum = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
        return lum > 0.6 ? Color.FromUInt32(0xFF1A1A1A) : Color.FromUInt32(0xFFFFFFFF);
    }

    private void SaveTurnOff(bool on)
    {
        var config = configWriter.loadedConfig;
        if (config == null)
        {
            return;
        }
        config.TurnOffOnExit = on;
        try
        {
            configWriter.Save(config);
        }
        catch (Exception ex)
        {
            SetStatus($"Could not save config: {ex.Message}");
        }
    }

    private void SetStatus(string message)
    {
        // Foreground is left to the theme (SecondaryTextBrush) so it adapts to
        // light/dark automatically.
        statusText.Text = message;
    }

    private void Off_Click(object? sender, RoutedEventArgs e) => SetAnimMode(AnimMode.Off, persist: true);
    private void Sinewave_Click(object? sender, RoutedEventArgs e) => SetAnimMode(AnimMode.Sinewave, persist: true);
    private void Droplet_Click(object? sender, RoutedEventArgs e) => SetAnimMode(AnimMode.Droplet, persist: true);
    private void Wave_Click(object? sender, RoutedEventArgs e) => SetAnimMode(AnimMode.Wave, persist: true);

    private static string AnimModeName(AnimMode mode) => mode switch
    {
        AnimMode.Sinewave => "Sinewave",
        AnimMode.Droplet => "Droplet",
        AnimMode.Wave => "Wave",
        _ => "Off",
    };

    private void SetAnimMode(AnimMode mode, bool persist)
    {
        if (_animMode == mode && !persist)
            return;

        _animMode = mode;
        UpdateAnimSelection();

        if (persist)
            SaveAnimMode(mode);

        if (mode == AnimMode.Off)
        {
            StopAnimThread();
            RenderAnimFrame(0);
            return;
        }

        // Set the clock *before* starting the thread to avoid a race
        _animStart = DateTime.Now;
        StartAnimThread();
    }

    // Start the animation loop on its own background thread so the HID writes
    // and pattern math never block the UI thread.
    private void StartAnimThread()
    {
        if (_animThread is not null)
        {
            return;
        }

        _animRunning = true;
        _animThread = new Thread(AnimLoop)
        {
            IsBackground = true,
            Name = "AnimationLoop",
        };
        _animThread.Start();
    }

    // Signal the loop to stop and wait for it to wind down.
    private void StopAnimThread()
    {
        _animRunning = false;
        var thread = _animThread;
        _animThread = null;
        thread?.Join(200);
        _lastPattern = null;
    }

    // The background loop body: render a frame every ~28 ms until stopped.
    private void AnimLoop()
    {
        var frameInterval = TimeSpan.FromMilliseconds(28);
        var next = DateTime.Now;
        while (_animRunning)
        {
            RenderAnimFrame((DateTime.Now - _animStart).TotalSeconds);
            next += frameInterval;
            // Sleep for the remainder of the frame (or a bit) so we don't spin.
            var delay = next - DateTime.Now;
            if (delay > TimeSpan.Zero)
            {
                Thread.Sleep(delay);
            }
            else if (!_animRunning)
            {
                break;
            }
            else
            {
                next = DateTime.Now; // fell behind; resync
            }
        }
    }

    // Compute the pattern from the current mode/time and write it to the LEDs.
    // Runs on the animation thread (or the UI thread for the Off frame); reads
    // only thread-safe state and serializes the HID writes.
    private void RenderAnimFrame(double time)
    {
        var c = _currentColor;
        var pattern = AnimationPatterns.Pattern(_animMode, time, blinkstick.GetNumLeds(), (c.R, c.G, c.B), _intensity);

        // Skip the USB write if nothing changed.
        if (Equals(pattern, _lastPattern))
        {
            return;
        }
        _lastPattern = pattern;

        try
        {
            lock (_writeLock)
            {
                for (int i = 0; i < blinkstick.GetNumLeds(); i++)
                {
                    blinkstick.SetColor(0, i, new[] { pattern[i * 3], pattern[i * 3 + 1], pattern[i * 3 + 2] });
                }
            }
        }
        catch (Exception ex)
        {
            // Surface on the UI thread; the loop itself keeps running.
            Dispatcher.UIThread.Post(() => SetStatus($"Could not set color: {ex.Message}"));
        }
    }

    // Highlight the selected mode's button with a white outline.
    private void UpdateAnimSelection()
    {
        SetSelected(offButton, _animMode == AnimMode.Off);
        SetSelected(sinewaveButton, _animMode == AnimMode.Sinewave);
        SetSelected(dropletButton, _animMode == AnimMode.Droplet);
        SetSelected(waveButton, _animMode == AnimMode.Wave);
    }

    private static void SetSelected(Button b, bool selected)
    {
        b.BorderBrush = selected ? Brushes.White : Brushes.Transparent;
        b.BorderThickness = new Thickness(2);
    }

    private void SaveAnimMode(AnimMode mode)
    {
        var config = configWriter.loadedConfig;
        if (config == null)
        {
            return;
        }
        config.AnimMode = AnimModeName(mode);
        try
        {
            configWriter.Save(config);
        }
        catch (Exception ex)
        {
            SetStatus($"Could not save config: {ex.Message}");
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if(_animMode != AnimMode.Off) // if anim was on, just set to full
        {
            _animMode = AnimMode.Off;
            SetAnimMode(_animMode, false);
        }

        StopAnimThread();

        // Turn off the LEDs on exit if requested
        if (configWriter.loadedConfig.TurnOffOnExit == true)
        {
            try
            {
                lock (_writeLock)
                {
                    blinkstick.SetColorAll(0, new byte[] { 0, 0, 0 });
                }
            }
            catch
            {
                // Best-effort on exit; don't block shutdown.
            }
        }
        
 
        blinkstick.Shutdown();
    }

    private void ApplyConfig()
    {
        Console.WriteLine("Applying config");
        var loadedConfig = configWriter.loadedConfig;
        if (loadedConfig == null)
        {
            Console.WriteLine("No config found, using default values");
            return;
        }
        if (loadedConfig.StartupColor == null)
        {
            Console.WriteLine("No startup color found, using default values");
            return;
        }

        // Reflect the startup color in the picker so the preview matches. The
        // guard suppresses the auto-apply/save handler while we do this, so
        // restoring the config doesn't trigger a disk write.
        var startup = MakeColor((byte)loadedConfig.StartupColor.Item1, (byte)loadedConfig.StartupColor.Item2, (byte)loadedConfig.StartupColor.Item3);
        _isApplyingConfig = true;
        try
        {
            colorSpectrum.Color = startup;
            _currentColor = startup; // keep the animation loop in sync
            ApplyColor(startup);
        }
        finally
        {
            _isApplyingConfig = false;
        }
    }
}
