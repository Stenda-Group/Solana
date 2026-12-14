<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="brand/solana-dark.png">
    <img src="brand/solana-light.png" alt="Solana" width="190">
  </picture>
</p>

<h1 align="center">Solana</h1>

<p align="center"><b>One launcher for the GTA VI PC ports, with two-player co-op built in.</b><br>
Pick a port, press Play, invite a friend. One file, no install, five languages.</p>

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
| 🌐 **Multiplayer** | Host or join a two-player co-op game: friends' games, public games, favourites. |
| 👥 **Friends** | Sign in with Discord or a Solana account, add friends, see who is playing and on which port. |
| 💾 **Saves** | The same saves on every port: the most recent one wins. |
| 🎛️ **Settings** | Each port's own settings, graphics, controls and mods. |
| 🔄 **Always current** | Solana updates itself when you open it. |

## Ports

| Port | In short | Multiplayer |
|---|---|---|
| [LarpCity](https://github.com/larpcity/larp) | The most followed port, a full package | ✅ |
| [VODKA](https://github.com/skuza-oss/vodka) | Focused on frame rate: NVIDIA RTX, AMD Radeon experimental | ✅ |
| [Clancy](https://github.com/ka1qux/clancy-larp) | NVIDIA, AMD and Intel, with its own launcher | ✅ new |
| [Funk Larp](https://github.com/funkyraptorzz/funk-larp) | Tuned on a GeForce RTX | ✅ new |
| [VIctory Bogdy](https://github.com/ByBogdy/victory-bogdy) | Made for AMD Radeon cards | ✅ new |

Solana tells you, for each port, whether it works with your card. *New*: multiplayer has just been opened on
these ports and is still being tried out.

## Get started

1. **[Download `Solana.exe`](https://stenda.fr/apps/solana/)** and double-click it.
2. No port yet? Take the one Solana recommends and press **Install**, then show it your game folder.
3. Press **Play**. To play with a friend, open **Multiplayer** and host a game, or join theirs.

> Windows may say the app is from an unknown publisher: click *More info* → *Run anyway*.

## Good to know

- **The game is not included and never downloaded.** You need your own game files.
- Ports come straight from their authors' GitHub releases and are checked before anything is installed.
- An account is optional: you can play, and join a game by its address, without signing in.
- Not affiliated with Rockstar Games, Take-Two Interactive or the port projects.

## For developers

.NET 9 SDK on Windows. `tools\build.ps1` builds `dist\Solana.exe`, and `dist\Solana.exe --self-test report.txt`
checks it. The app is in `app/`, the multiplayer plugin in `plugin/`. Solana's site and its API are not part of this repository.

## Credits

The ports are the work of their authors, linked above. Multiplayer loads through
[ViceHook](https://github.com/0x000NULL/vicehook) (MIT).
