# Solana

Launcher and two-player co-op for the community PC ports: one window to install a port, keep it up to date,
tell whether it suits your graphics card, play, and join a friend.

- **Ports**: LarpCity, VODKA, VIctory Bogdy, Clancy and Funk Larp, each read from its own GitHub releases and
  checked against its published SHA-256. Solana never downloads the game: you point it at your own copy.
- **Multiplayer**: host or join a two-player game (LarpCity and VODKA), server list, friends, favourites.
- **Account**: name and password, or Discord. Friends show who is in game, and on which port.
- **Languages**: French, English, Spanish, Italian, Russian.

## Layout

| Folder | What it is |
|---|---|
| `app/` | The Windows app (.NET 9, WinForms + WebView2), one self-contained `Solana.exe` |
| `app/wwwroot/` | Its interface (plain HTML, CSS, JS) |
| `plugin/`, `external/vicehook/`, `mods/` | The multiplayer plugin, the hook it loads through (MIT), and their built files |
| `server/` | The site and the PHP API behind accounts, friends and the server list (`https://stenda.fr/apps/solana/`) |
| `tools/` | Build, release and test scripts |

## Build and check

```powershell
powershell -ExecutionPolicy Bypass -File tools\build.ps1
dist\Solana.exe --self-test report.txt
```

`SOLANA_TEST_PORT=<a port folder>` adds the checks that read a real port (on copies); `SOLANA_TEST_NET=1` adds
the ones that download and install every port in a throw-away folder.

The server has its own notes in `server/tools/` (`deployer.sh`, `test_api.php`); `server/api/config.php` and
`server/tools/deploy.local` are secrets and are never committed.
