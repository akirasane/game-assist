![GameAssist](assets/logo.png)

# GameAssist

A light always-on-top overlay for Windows showing FPS, 1% low, frame time, CPU, GPU, VRAM and RAM.
Nothing is injected into games.

**[Download the latest release](https://github.com/akirasane/game-assist/releases/latest)** (Windows x64)

## Install

1. Install the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64).
2. Download `GameAssist-<version>-Setup.exe` from the latest release and run it. It is not code-signed, so
   Windows SmartScreen warns first: choose "More info", then "Run anyway".
3. Start GameAssist from the Start menu and approve the admin prompt (needed to read frame events).

Uninstall from Windows "Installed apps". Your settings in `%APPDATA%\GameAssist` are kept.

## Use

| Key | Action |
|-----|--------|
| `Ctrl+Shift+F9` | Always show / never show in the app in front (use it for windowed games) |
| `Ctrl+Shift+F10` | Show or hide the overlay |
| `Ctrl+Shift+F11` | Move the overlay |

The tray icon has layout (full, strip, mini, FPS only), corner, size, panel opacity, readouts and "Start with Windows".
Below 30 FPS the overlay turns orange.

## Updates

GameAssist looks for a new GitHub release at start and every 6 hours. When there is one, the tray menu shows
"Update to x.y.z"; choosing it downloads the zip, checks its SHA-256, replaces the files and restarts.
Nothing is installed until you choose it.

## Limits

- True exclusive fullscreen hides every ordinary window. Use borderless in those games.
- CPU temperature needs the [PawnIO](https://pawnio.eu) driver.

## Build from source

Put [PresentMon 2.6.1 x64](https://github.com/GameTechDev/PresentMon/releases/tag/v2.6.1) at
`vendor\PresentMon.exe`, then run `.\install.ps1` as administrator.

Self-test: `dotnet build -c Release`, then `dotnet bin\Release\net10.0-windows\GameAssist.dll --selftest`.

Every push to `main` that passes the self-test publishes a new release: `Setup.exe` for installing and a zip that
the in-app updater uses. Pushes that change only `*.md` files are skipped.

The icon and banner are drawn by `powershell -File assets\logo.ps1`.

## Third party

- [PresentMon](https://github.com/GameTechDev/PresentMon) by Intel, MIT license (included in releases).
- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor), MPL 2.0.
- [Anton](https://github.com/googlefonts/AntonFont) and [JetBrains Mono](https://github.com/JetBrains/JetBrainsMono) fonts, SIL Open Font License.
