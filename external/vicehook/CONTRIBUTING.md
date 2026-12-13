# Contributing to ViceHook

Thanks for helping. Pull requests and issues are welcome; these notes save a round of review.

## Building and testing

Visual Studio 2022 (Desktop C++), CMake 3.21 or newer, Python 3:

```
cmake -S . -B build -G "Visual Studio 17 2022" -A x64
cmake --build build --config Release
build\Release\selftest.exe [path\to\game_scarlett_master.exe]   # console parser, tracer, fault cutoff; with the exe: the native scan
build\Release\settingstest.exe                                    # ViceMenu.ini, key names, search
build\Release\reloadtest.exe build\Release\testplugin.asi         # plugin loading and hot reload
build\Release\overlaytest.exe assets\social-preview.png out.png   # the overlay's drawing
python tools/langcheck.py                                         # the zh-CN table covers every menu text
```

CI runs the same on every push and pull request. Anything that needs the game is checked in game with ViceMenu's
self-test: an empty `ViceMenu.selftest` file beside `ViceMenu.asi` makes it log PASS/FAIL lines to `ViceHook.log`.
Say in the pull request what you ran in game, on which layer and build.

## Pull requests

- **One topic per pull request.** A layer's support, an input change and an overlay change are three pull requests,
  even when they came from one session: each is reviewed and reverted on its own.
- **A new layer** gets a row in the README's "Other layers" table (mods folder, tested or not).
- **New exports** in `sdk/inc/main.h` say which thread they may be called from (most are script thread only) and
  since which version, so plugins for older builds can look them up with `GetProcAddress`.
- **No calls from the script thread that can wait** on a lock the layer holds (SDL's joystick lock, for one): the
  game's watchdog ends the game when its frame waits on the script thread.
- **Menu texts** go through `tr()` / `notifyf()` as whole sentences (not pieces glued together), with an entry in
  `menu/lang_zh.h`; `tools/langcheck.py` checks it. Log lines stay English.
- **Pages are never rebuilt inside an item's own callback**: set a flag and rebuild at the start of the next input
  pass (`refreshPages()` in `menu/menu.cpp`).
- Don't load a system DLL by bare name to probe it on Windows: a game-folder proxy (ReShade, DXVK, Streamline) would
  load early.
- Generated files (`menu/spawnlist.h`, `menu/storylist.h`, `src/native_table.inc`, `sdk/inc/natives.h`) are
  committed; change their generator in `tools/` and say what it was run on.

## Issues

Use the bug report template: the ViceHook version, the layer and its version, the game build and the whole
`ViceHook.log` answer most questions before they are asked.

## Licence

Contributions are under the repository's MIT licence. NativeDB data is CC BY 4.0 (see NOTICE.md).
