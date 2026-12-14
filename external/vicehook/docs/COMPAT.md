# Compatibility

ViceHook works with every Xbox compatibility layer that runs GTA VI's Xbox Series build 1.0.2.1
(`game_scarlett_master.exe`, PE timestamp 1794606036) on a PC: VIctory and its forks (VIctory-NVIDIA, foxhound),
darner, and larp and its forks (LarpCity, VODKA, GIMZZY's, Nerr). It finds the game by the game's own PDB name,
whatever the layer calls the module, and `ViceHook.log` says what it found. vicerpf's mod loader (`vicerpf_mods.dll`)
works under the same layers. A later build (an Xbox update or a PC release): [NEW-BUILD.md](NEW-BUILD.md).

## Runs

| Date | Layer | ViceHook | Result | Evidence |
|---|---|---|---|---|
| 2026-12-13 | larp (LarpCity) 3384f9f, built from [its source](https://github.com/larpcity/larp) | v0.9.1 branch (an early build, which still reported 0.9.0) | self-test 55 PASS, 0 FAIL; vicerpf: the rebuilt `common.rpf` opened and the game went on to the world | [compat/larp-20261213.txt](compat/larp-20261213.txt) |
| 2026-12-12 | VIctory-NVIDIA, larp | 0.9.0 | full self-test, every check PASS but the known ones | README, Building |
| 2026-12-11 | VODKA v0.5.5 (8c65543) | 0.6.0 | self-test passed in full, waypoint teleport included | README, Other layers |
| 2026-12-10 and 11 | VIctory-NVIDIA, larp dd35cab | 0.6.0 to 0.8.0 | self-test passed in full (0.8.0 under larp: all but the cash cheat) | README, Building |

## How the 2026-12-13 run was made

The layer was built from its own source repository, at the commit in its row. It was started on a copy of story saves
(never the real ones), in a normal window, with this in its mods folder: the ViceHook build named in the row, an
empty `ViceMenu.selftest`, the Garage Lua mod in `scripts\garage`, and vicerpf's mod loader with one rebuilt archive,
`rpf\common.rpf`, whose `data\version.txt` has a changed `VERSION_NUMBER` (`930.048.020-VICERPF-LAYER-TEST`, built
with `vicerpf mod pack`).

- **ViceHook**: ViceMenu's full self-test, which runs once the player is in the world (README, Building): reads and
  writes, spawning, teleports, the garage, the story flow, the menu and its keys. Its last line is the result:
  `selftest: done: N PASS, M FAIL; ViceHook x.y.z release <commit>; game build ...; layer ...` (`dev` in place of
  `release` for a build of your own; before 0.9.1, `ViceHook x.y.z` alone).
- **vicerpf**: `vicerpf_mods.log` shows the game's `G:\common.rpf` opened as the rebuilt copy, and the game then
  mounts its other archives and reaches the world: a rebuilt archive the game refused would stop it in System Init.

The evidence file holds every self-test line and the lines both logs say about the game image, the natives, the
engine patterns, the hooks and each open of `common.rpf`, with local paths replaced.

## Add a run

Run the self-test (an empty `ViceMenu.selftest` beside `ViceMenu.asi`, on a copy of your save) and open a
**Compatibility report** issue with its last line and `ViceHook.log`.
