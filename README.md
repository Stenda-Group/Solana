<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="brand/solana-dark.png">
    <img src="brand/solana-light.png" alt="Solana" width="190">
  </picture>
</p>

<h1 align="center">Solana</h1>

<p align="center"><b>One launcher for the GTA VI PC ports, with multiplayer built in.</b><br>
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
| 🌐 **Multiplayer** | Solo or multiplayer from the home page; host, join a friend or any public server in one click, on FasterMP. |
| 👥 **Friends** | Sign in with Discord or a Solana account, add friends, see who is playing and on which port. |
| 💾 **Saves** | The same saves on every port, with each save's progress at a glance. |
| 🎛️ **Settings** | Each port's own settings, graphics, controls and mods, in one place. |
| 🔄 **Always current** | Solana updates itself when you open it, or when you ask from its settings. |

## Ports

<p align="center"><img src="docs/ports.png" alt="The Ports tab" width="92%"></p>

| Port | In short | Multiplayer |
|---|---|---|
| [LarpCity](https://git.larpcity.xyz/larpcity/larp) | The most followed port, a full package | ✅ |
| [VODKA](https://git.vodka.build/skuza/vodka) | Focused on frame rate: NVIDIA RTX, AMD Radeon experimental | ✅ |
| [LarpMoreBetter](https://git.gtahub.st/larp-more-better/larp-more-better) | The advances of several ports in one, with its own launcher and presets | ✅ new |
| [Clancy](https://github.com/ka1qux/clancy-larp) | NVIDIA, AMD and Intel, with its own launcher | ✅ new |
| [Funk Larp](https://github.com/funkyraptorzz/funk-larp) | Tuned on a GeForce RTX | ✅ new |
| [Jaxe](https://github.com/JaxeMaster/Jaxe) | Tuned for AMD Radeon RX 6000 and newer, with its own launcher | not yet |
| [BaysideVI](https://github.com/Micuks/BaysideVI) | VODKA with fixes for the AMD Radeon RX 9000 | ✅ new |

Solana tells you, for each port, whether it works with your card. *New*: multiplayer has just been opened on
these ports and is still being tried out.

## Multiplayer

Multiplayer plays on **[FasterMP](https://github.com/traidy2222/FasterMP)** (GPL-3.0-or-later). Solana downloads
the project's official files, checks them against the digests GitHub publishes, puts the mod into your port and,
when you host, runs FasterMP's server on your PC for as long as the game lasts. It changes none of them.

- **Solo or multiplayer, from the home page.** *Multiplayer* starts the game with FasterMP and no server chosen:
  you pick one in its browser (F8).
- **Host or join in one click.** Host a game seen by your friends, by everyone (it is then on FasterMP's public
  list) or by no one. A friend joins from their list and their game connects by itself at start; a friend without
  Solana types the invite code Solana shows into FasterMP's console (F9).
- **Every public server, in Solana.** *Games › Public* is FasterMP's own public list, the one its F8 browser shows:
  players, mode, tags, and *Join*, which hands the choice to the game through the door FasterMP keeps for launchers.
- **Solana Cheat with friends.** On servers running this version of the Solana resource, press F7, type
  `/solana` or choose F3 › Solana Cheat. Guests can request shared vehicles and the weapons the host offers them.
  Admins keep the full menu, including money (the FasterMP Online wallet), health, teleport, time and weather.
- **On other servers**, open Multiplayer › Solana Cheat in the launcher, find a vehicle or weapon, copy the command
  and paste it into the game chat (T, Ctrl+V, Enter). The launcher shows the full catalogue offline. The server
  decides which [commands](https://github.com/traidy2222/FasterMP/blob/main/docs/players/commands.md) it accepts.
  By default `/car` allows one shared vehicle per player and `/weapon` is for admins. Wait three seconds between
  requests of the same kind. Request weapons on foot in free roam.
- **No port to open.** FasterMP's server asks the router, or is introduced to each player by FasterMP's own
  service; the games then talk straight to the host.
- **Free roam, shared.** People, traffic, police and wanted level are the server's, the same for every player, up
  to eight. Story missions are not played together: no multiplayer of this game does that yet.
- **Solo stays solo.** FasterMP steps aside when you press Play, and comes back for a multiplayer game. What it
  sends, and to whom, is in [its own privacy notes](https://github.com/traidy2222/FasterMP/blob/main/docs/players/privacy.md).
- **Your saves are left alone.** A multiplayer game starts in a folder of its own, on Solana's reference save.
- **Discord status.** While you play, Discord shows *Grand Theft Auto VI*, the chapter and the hero you play
  (« Chapitre III - Joue avec Jason ») and the port (« VODKA 0.7.1 - Launcher Solana »); in a multiplayer game
  « Multijoueur » over « Launcher Solana ». On by default, off in the settings; only when the Discord app is open
  on the PC.
- **Something went wrong?** *Send my logs* sends Solana's logs to its team, so a failed game can be understood
  without exchanging files.

### Hosting Solana Cheat

Solana installs the menu each time it hosts. The generated resource is in
`%LOCALAPPDATA%\Solana\fastermp\server\resources\solana` on the host's PC.
Keep the standard `car` and `weapons` resources running for guests.
The guest menu uses the player's own commands and reads the weapon choices from FasterMP's
F3 list. The launcher leaves the host's [equipment policy](https://github.com/traidy2222/FasterMP/blob/main/docs/hosting/admin.md#optional-equipment)
unchanged. Only the host can choose to share equipment with everyone. Changing the policy does not grant admin rights.

## Saves

<p align="center"><img src="docs/saves.png" alt="The Saves tab" width="92%"></p>

- **The same saves on every port.** Before a port starts it receives the newer saves of the others; when the
  game closes, the others receive its own. A replaced save is kept aside, never lost.
- **See where you are.** Each save shows its title, date, time played and story and whole-game progress.
- **Profiles.** Keep several sets of saves (one per playthrough, say) and choose which one a port starts on.
- **Import and copy.** Bring in a save from a file, or copy a whole profile from another port.

## Settings for each port

<p align="center"><img src="docs/graphics.png" alt="A port's graphics settings" width="92%"></p>

- **Graphics.** Frame generation (DLSS through NGX or Streamline, MFG Unlocker, XeSS where supported), advice for
  your card, and every setting the port offers, described by the port itself and searchable.
- **Controls.** Rebind any key or mouse button, add a second one, or remove it.
- **Mods.** Add, switch off and remove `.dll` and `.asi` mods.
- **Launch.** Game folder, Xbox Series X or S preset, intro videos, ultrawide, data profile.
- **Health.** Shaders prepared before you play (VODKA, BaysideVI, LarpCity, Funk Larp), with their state on the
  home page; what this PC has that the ports depend on (driver, page file, memory, disk, programs in the way); and,
  when the game stops on an error, what its last lines say about the cause.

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
checks it. The app is in `app/`, the Discord card's game plugin in `plugin/` (`tools\build-presence.ps1`). Solana's site and its API are not part of this repository.

## License

Solana's source is published to be read, not reused: **all rights reserved**. You may read it and use the
official builds for yourself; copying, redistributing, publishing modified versions or reusing its code or
design needs our written permission. See [LICENSE](LICENSE). Third-party components keep their own licences.

## Credits

The ports are the work of their authors, linked above. Multiplayer is [FasterMP](https://github.com/traidy2222/FasterMP)
(GPL-3.0-or-later), by traidy2222 and its contributors: Solana installs and starts it, and holds none of its code.
Solana Cheat's vehicle list comes from [Kerosene](https://github.com/ACDevkit/Kerosene) (MIT).
The plugin that tells the Discord card which hero you play loads through
[ViceHook](https://github.com/0x000NULL/vicehook) (MIT).
