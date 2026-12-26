<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="brand/solana-dark.png">
    <img src="brand/solana-light.png" alt="Solana" width="190">
  </picture>
</p>

<h1 align="center">Solana</h1>

<p align="center"><b>One launcher for the GTA VI PC ports.</b><br>
Pick a port, press Play. One file, no install, five languages.</p>

<p align="center">
  <a href="https://stenda.fr/apps/solana/"><img alt="Download" src="https://img.shields.io/badge/download-Solana.exe-ff2e88?style=for-the-badge"></a>
  <img alt="Windows" src="https://img.shields.io/badge/Windows-10%20%7C%2011-ffb347?style=for-the-badge">
  <img alt="Languages" src="https://img.shields.io/badge/EN%20·%20FR%20·%20ES%20·%20IT%20·%20RU-a24bff?style=for-the-badge">
</p>

<p align="center">
  <img src="docs/home.png" alt="Solana's home page" width="92%">
</p>

## What it does

| | |
|---|---|
| ▶️ **Play** | Finds the ports already on your PC and starts the one you choose. |
| 📦 **Install and update** | Downloads a port in one click and keeps it up to date. |
| 🎯 **Made for your PC** | Reads your graphics card and tells you which ports suit it. |
| 👥 **Friends** | Sign in with Discord or a Solana account, add friends, see who is playing and on which port. |
| 💾 **Saves** | The same saves on every port, with each save's progress at a glance. |
| 🎛️ **Settings** | Each port's own settings, graphics and mods, in one place. |
| 🔄 **Always current** | Solana updates itself when you open it, or when you ask from its settings. |

## Ports

<p align="center"><img src="docs/ports.png" alt="The Ports tab" width="92%"></p>

| Port | In short | Card |
|---|---|---|
| [LarpMoreBetter](https://github.com/larp-more-better/larp-more-better) | The advances of several ports in one, with its own launcher and presets | NVIDIA RTX; Radeon and Arc experimental |
| [Vodka Continued](https://git.gtahub.st/ClemEsBot1/vodka-continued) | A continuation of VODKA | NVIDIA RTX; Radeon experimental |
| [Tequila](https://github.com/recompdev/tequila) | Another continuation of VODKA | NVIDIA RTX only |
| [BaysideVI](https://github.com/Micuks/BaysideVI) | VODKA with fixes for the AMD Radeon RX 9000 | Radeon RX 9000; older Radeon experimental |
| [PengVIn](https://radicle.network/nodes/seed.radicle.xyz/rad:z2K8fticzSEZb5PF9YDFk2GHY3V3b) | The Linux port | Linux only: listed with its link, not installed by Solana |

Solana tells you, for each port, whether it works with your card.

LarpMoreBetter 0.9 prepares the game itself: *Native Setup* in its launcher, about 65 GB on an NTFS drive, shaders
made again. Solana says so before it installs that version, never moves a 0.8 to it by itself, and shows the version
the game really runs on until the setup is done.

## Saves

<p align="center"><img src="docs/saves.png" alt="The Saves tab" width="92%"></p>

- **The same saves on every port.** Before a port starts it receives the newer saves of the others; when the
  game closes, the others receive its own. A replaced save is kept aside, never lost.
- **See where you are.** Each save shows its title, date, time played and story and whole-game progress.
- **Import and copy.** Bring in a save from a folder, or copy the saves of another port.

## Settings for each port

<p align="center"><img src="docs/graphics.png" alt="A port's graphics settings" width="92%"></p>

- **Graphics.** Frame generation (DLSS through NGX or Streamline, MFG Unlocker, XeSS where supported), advice for
  your card, and every setting the port offers, described by the port itself and searchable.
- **Mods.** Add, switch off and remove `.dll` and `.asi` mods.
- **Launch.** Game folder, Xbox Series X, Series S or PS5 Pro preset, intro videos, output size and ultrawide.
  On LarpMoreBetter 0.9 a small plugin spreads the HUD, the pause menu and the map over a wide screen.
- **Health.** Shaders prepared before you play (Vodka Continued, Tequila, BaysideVI), with their state on the
  home page; what this PC has that the ports depend on (driver, page file, memory, disk, programs in the way); and,
  when the game stops on an error, what its last lines say about the cause.
- **Discord status.** While you play, Discord shows *Grand Theft Auto VI*, the chapter and the hero you play and the
  port (« Vodka Continued 1.1.1 - Launcher Solana »). On by default, off in the settings.

## Get started

1. **[Download `Solana.exe`](https://stenda.fr/apps/solana/)** and double-click it.
2. No port yet? Take the one Solana recommends and press **Install**, then show it your game folder.
3. Press **Play**.

> Windows may say the app is from an unknown publisher: click *More info* → *Run anyway*.

## Good to know

- **The game is not included and never downloaded.** You need your own game files.
- Ports come straight from their authors' releases and are checked before anything is installed.
- An account is optional: you can play without signing in.
- Not affiliated with Rockstar Games, Take-Two Interactive or the port projects.

## For developers

.NET 9 SDK on Windows. `tools\build.ps1` builds `dist\Solana.exe`, and `dist\Solana.exe --self-test report.txt`
checks it. The app is in `app/`, the game plugins (Discord card, LarpMoreBetter ultrawide) in `plugin/` (`tools\build-presence.ps1`). Solana's site and its API are not part of this repository.

## License

Solana's source is published to be read, not reused: **all rights reserved**. You may read it and use the
official builds for yourself; copying, redistributing, publishing modified versions or reusing its code or
design needs our written permission. See [LICENSE](LICENSE). Third-party components keep their own licences.

## Credits

The ports are the work of their authors, linked above.
The plugin that tells the Discord card which hero you play loads through
[ViceHook](https://github.com/0x000NULL/vicehook) (MIT).
