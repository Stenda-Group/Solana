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
| 🌐 **Multiplayer** | Host a game or join a friend's in one click, on FasterMP, with no port to open. |
| 👥 **Friends** | Sign in with Discord or a Solana account, add friends, see who is playing and on which port. |
| 💾 **Saves** | The same saves on every port, with each save's progress at a glance. |
| 🎛️ **Settings** | Each port's own settings, graphics, controls and mods, in one place. |
| 🔄 **Always current** | Solana updates itself when you open it, or when you ask from its settings. |

## Ports

<p align="center"><img src="docs/ports.png" alt="The Ports tab" width="92%"></p>

| Port | In short | Multiplayer |
|---|---|---|
| [LarpCity](https://git.larpcity.xyz/larpcity/larp) | The most followed port, a full package | ✅ |
| [VODKA](https://github.com/skuza-oss/vodka) | Focused on frame rate: NVIDIA RTX, AMD Radeon experimental | ✅ |
| [Clancy](https://github.com/ka1qux/clancy-larp) | NVIDIA, AMD and Intel, with its own launcher | ✅ new |
| [Funk Larp](https://github.com/funkyraptorzz/funk-larp) | Tuned on a GeForce RTX | ✅ new |
| [Darner](https://git.gtahub.st/TrustNo1/Darner) | A single program built for smoothness, needs a card with ray tracing | not yet |
| [Jaxe](https://github.com/JaxeMaster/Jaxe) | Tuned for AMD Radeon RX 6000 and newer, with its own launcher | not yet |
| [BaysideVI](https://github.com/Micuks/BaysideVI) | VODKA with fixes for the AMD Radeon RX 9000 | ✅ new |

Solana tells you, for each port, whether it works with your card. *New*: multiplayer has just been opened on
these ports and is still being tried out.

## Multiplayer

<p align="center"><img src="docs/multiplayer.png" alt="The Multiplayer tab" width="92%"></p>

Multiplayer plays on **[FasterMP](https://github.com/traidy2222/FasterMP)** (GPL-3.0-or-later). Solana downloads
the project's official files, checks them against the digests GitHub publishes, puts the mod into your port and,
when you host, runs FasterMP's server on your PC for as long as the game lasts. It changes none of them.

- **Host or join in one click.** Host a game seen by your friends, by everyone on Solana or by no one. A friend
  joins from their list and their game connects by itself at start; a friend without Solana types the invite code
  Solana shows into FasterMP's console (F9).
- **No port to open.** FasterMP's server asks the router, or is introduced to each player by FasterMP's own
  service; the games then talk straight to the host.
- **Free roam, shared.** People, traffic, police and wanted level are the server's, the same for every player, up
  to eight. Story missions are not played together: no multiplayer of this game does that yet.
- **Solo stays solo.** FasterMP steps aside when you press Play, and comes back for a multiplayer game. What it
  sends, and to whom, is in [its own privacy notes](https://github.com/traidy2222/FasterMP/blob/main/docs/players/privacy.md).
- **Your saves are left alone.** A multiplayer game starts in a folder of its own, on Solana's reference save.

### Solana's first mod

The two-player mod of Solana's earlier versions is still there: *Host a game › Engine › Solana*. A game hosted on
it is joined on it, whatever the guest's own choice.

- **Host or join.** Host a game seen by your friends, by everyone or by no one, or join one from your friends'
  list, the public list, your local network, your favourites or your history — or simply type the host's address.
- **No port to open.** The two games meet through Solana's server and open the way themselves, whatever the
  routers in between. *Open to the internet* and game VPNs such as Radmin VPN work too. When two routers will not
  let the games talk straight at all, the game goes through a relay instead: the host's Solana opens a free
  Cloudflare tunnel (Cloudflare's `cloudflared`, fetched once), and the guest's Solana carries the game through it.
- **Tested before you play.** Joining first checks that the host's game answers from your PC, and tells you why
  if it does not, before the game starts.
- **One world for both.** The host's game decides: the people and traffic around the guest are the host's, so
  both see the same passer-by, the same car, the same police. Shoot someone and they fall in both games; players
  can hurt each other too. Far from the host (beyond about 150 m), the guest gets their own town back until they
  come closer again: a single game only brings to life the streets around its own player.
- **Cars that really drive.** The other player's car, and every car of the host's traffic, is a real car in your
  game: it rolls at its real speed, you can bump into it, and shots and crashes on it reach the real one — wreck it
  and it blows up in both games. Get in on the passenger side of your partner's car and you ride with them.
- **Each their own wanted level.** A crime only raises its author's stars, and only they see them; the other
  player sees the police coming after them. Stay in their car or within about 12 m while the police chase them and
  you are an accomplice: your stars rise to theirs, and the police go after both of you.
- **Both players on the same save.** Every multiplayer game starts on Solana's reference save, a 100 % game,
  for the host and for the guest alike. It is played in a folder of its own: your own saves are never touched.
- **See each other.** Over your partner's head, a small tag with their colour, name and distance: smaller far away,
  dimmed behind a wall, and pinned to the edge of the screen, on their side, when they are out of view. At the top,
  a bar says who plays with whom, the ping and the distance, for a few seconds whenever it changes.
- **Rob stores together.** Threaten a store's staff with a weapon and your partner is told where. Each player robs
  in their own game; the stars are shared as for any crime, and the team's take is counted on both screens until
  you get away (no stars for a few seconds), or lost if you die. The money stays with the one who took it.
- **Chat.** F6 opens the console: type to your partner. Their lines also show for a few seconds at the top left
  while the console is closed, and every line is sent again until the other game has it.
- **Duels.** F3 (or `/duel`) challenges your partner; F3 on their side accepts, Ctrl+F3 (or `/no`) refuses or gives
  up. Both are brought to the same arena (60 m), a 3-2-1 countdown, then the first to 5 downs wins, within ten
  minutes. A down is not a death: you get up again at once, elsewhere in the arena, with full health. No police
  during a duel, and 10 s out of the arena, or in a car, lose it.
- **Your player.** Pick your character (Lucia, Jason or a passer-by) and the colour of your name. The ViceMenu
  cheat menu is optional, and the host decides whether the guest may open it.
- **Discord status.** While you play, Discord shows *Grand Theft Auto VI*, the chapter and the hero you play
  (« Chapitre III - Joue avec Jason ») and the port (« VODKA 0.7.1 - Launcher Solana »); in a multiplayer game
  « Multijoueur - 2 joueurs » over « Launcher Solana ». On by default, off in the settings; only when the Discord app
  is open on the PC.
- **Something went wrong?** *Send my logs* sends Solana's logs to its team, so a failed game can be understood
  without exchanging files. *Help improve multiplayer* (off by default) goes further: during a game for two, both
  PCs send their network measures and multiplayer log, IP addresses masked, kept 14 days, so a game can be read
  from both sides at once.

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
- **Health.** Shaders prepared before you play (VODKA, BaysideVI, LarpCity, Funk Larp, Darner), with their state on the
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
checks it. The app is in `app/`, the multiplayer plugin in `plugin/`. Solana's site and its API are not part of this repository.

## License

Solana's source is published to be read, not reused: **all rights reserved**. You may read it and use the
official builds for yourself; copying, redistributing, publishing modified versions or reusing its code or
design needs our written permission. See [LICENSE](LICENSE). Third-party components keep their own licences.

## Credits

The ports are the work of their authors, linked above. Multiplayer is [FasterMP](https://github.com/traidy2222/FasterMP)
(GPL-3.0-or-later), by traidy2222 and its contributors: Solana installs and starts it, and holds none of its code.
Solana's first mod loads through
[ViceHook](https://github.com/0x000NULL/vicehook) (MIT). Some of its tuning comes from the notes of
[LuzLink](https://github.com/acuteflower/luzlink) (MIT), as does the store robbery; the relay and the duels follow
ideas from [Vice Link](https://git.gtahub.st/NextMP/ViceLink), the name tags and session bar from
[ReVIvedMP](https://github.com/ReVIvedMP/ReVIved-MP) (no code taken from either).
