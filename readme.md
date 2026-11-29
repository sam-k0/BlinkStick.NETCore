## BlinkStick Utilities

- **BlinkStickNETCore**: cross-platform .NET library for BlinkStick devices (Flex, Mini, Strip)
- **BlinkStickLinux**: Linux GUI built on Avalonia for controlling a BlinkStickFlex
- **BlinkStickCLI**: small console app for controlling BlinkStick devices

## BlinkStickNETCore

```csharp
using BlinkStickNETCore;

BlinkStickFlex bs = new BlinkStickFlex(); // get your device

bs.SetColor(0, 0, [0xFF, 0x00, 0x00]);   // set the first LED to red

var num = bs.GetNumLeds();
for (int i = 0; i < num; i++)
    bs.SetColor(0, i, [0xFF, 0x00, 0x00]); // set every LED to red
```

## Dependencies

- **.NET 10** SDK — needed to build and run all three projects
- **flatpak-builder** (optional) — only for building the BlinkStickLinux flatpak
- **HID access** — on Linux the device needs root or a udev rule; without it the apps still start but device calls fail

The core library's only external dependency is `HidApi.Net`.

## Building

```bash
# library
dotnet build BlinkStickNETCore -c Release

# CLI
dotnet build BlinkStickCLI -c Release

# Linux GUI
dotnet run --project BlinkStickLinux

# flatpak (builds from the manifest and installs it)
flatpak-builder --force-clean --install --user .flatpak-builder eu.samk0.BlinkStickLinux.yaml
```

The `.github/workflows/flatpak.yml` workflow builds the flatpak bundle and publishes it as a GitHub release when a tag starting with `v` is pushed.
