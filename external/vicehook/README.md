# ViceHook: GTA VI script hook, .asi loader and trainer

![ViceHook: script hook and .asi loader for GTA VI story mode under VIctory, with a full cheat menu](assets/social-preview.png)

[![Release](https://img.shields.io/github/v/release/0x000NULL/vicehook?color=ff3e9a)](https://github.com/0x000NULL/vicehook/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/0x000NULL/vicehook/total?color=2ee6d6)](https://github.com/0x000NULL/vicehook/releases)
[![License: MIT](https://img.shields.io/badge/license-MIT-30363d)](LICENSE)

**[Download the latest release](https://github.com/0x000NULL/vicehook/releases/latest)** · drop two files into
`%LOCALAPPDATA%\victory\mods` · press **F4** (or RB + d-pad right) in game.

Project page, changelog and a checksummed mirror of every release: **[projects.ethanaldrich.net/vicehook](https://projects.ethanaldrich.net/vicehook/)** · how the GTA VI script VM works: [NATIVES.txt](https://projects.ethanaldrich.net/vicehook/NATIVES.txt.html)

GTA VI mods that run on ViceHook: **[gta6mods.sh](https://gta6mods.sh)** ([ViceHook's page there](https://gta6mods.sh/m/vicehook))

[中文说明](README.zh-CN.md)

**Also for GTA VI**, by the same author:

- [vicerpf](https://github.com/0x000NULL/vicerpf): an OpenIV-style tool for GTA VI's RPF9 archives: list, extract, search, mount, convert and repack. [Project page](https://projects.ethanaldrich.net/vicerpf/)
- [GTA VI save editor](https://projects.ethanaldrich.net/gta6-save-editor/): edit GTA VI story saves in your browser, nothing to install.
- Formats, decoded: [NATIVES.txt](https://projects.ethanaldrich.net/vicehook/NATIVES.txt.html) (GTA VI's natives and script VM), [RPF9 archives](https://projects.ethanaldrich.net/vicerpf/FORMAT.txt.html), [save files](https://projects.ethanaldrich.net/gta6-save-editor/FORMAT.txt.html)

A script hook, `.asi` plugin loader and trainer (mod menu) for GTA VI story mode running under
[VIctory](https://github.com/trustno1-coder/VIctory-NVIDIA), in the spirit of
Script Hook V for GTA V. Plugins register a script, loop with `WAIT`, and call the game's
natives. **ViceMenu**, a full cheat menu, ships with it. For plugin authors and researchers, it also has
an in-game native console, a tracer for the game's own native calls, and hot reload.

Target: the Xbox Series build v1.0.2.1 (`game_scarlett_master.exe`, PE timestamp
`1794606036`) under VIctory-NVIDIA. Offline story mode only; nothing here touches online play.

## Install

1. Run the game under VIctory-NVIDIA once, so `%LOCALAPPDATA%\victory` exists.
2. Copy `ViceHook.dll` and `ViceMenu.asi` (and any other `.asi` plugins) into
   `%LOCALAPPDATA%\victory\mods` (make the `mods` folder if it isn't there).
   VIctory loads every DLL in that folder at start; ViceHook then loads the `.asi`
   files beside it.
3. Start the game as usual. Press **F4** in game.

To uninstall, delete the two files. ViceHook writes `ViceHook.log` in the same folder:
look there first if something doesn't work.

### Other layers

Layers built on VIctory work the same way: copy the same files into that layer's `mods` folder.
ViceHook finds the game by its own debug record (`game_scarlett_master.pdb`), whatever the layer
names the module, and `ViceHook.log` says which module it found.

| Layer | Mods folder | Tested |
|---|---|---|
| VIctory, VIctory-NVIDIA | `%LOCALAPPDATA%\victory\mods` | yes |
| foxhound and other VIctory forks | `%LOCALAPPDATA%\victory\mods` | no |
| darner | `%DARNER_HOME%\mods`, else `%LOCALAPPDATA%\darner\mods` | no |
| [larp](https://git.larpcity.xyz/larpcity/larp) | `<larp folder>\mods`, `<larp.exe folder>\mods` or `%LOCALAPPDATA%\larp\mods` | yes |
| GIMZZY's larp build (a fork of larp) | the same as larp | by ACDevkit |

larp loads every `.dll` and `.asi` in its mods folders itself, but leaves the `.asi` files beside
`ViceHook.dll` to ViceHook, so they load once. Builds of larp from before that change load them twice.
Where the layer loads `SDL3.dll` and reads its controllers through it (larp builds that ship `bin\SDL3.dll`, such
as 57b0877, and Nerr), ViceHook reads the pads the layer reads since 0.6.0, from the layer's own reads (PlayStation
pads included), so pad buttons reach ViceMenu and plugins and the menu keeps the d-pad, A and B from the game as with
Xbox pads (from ACDevkit's PR #6, tested by them with a DualSense under larp 57b0877). larp dd35cab, tested here,
loads no `SDL3.dll` but the system's XInput, which ViceHook reads anyway.

Under darner, the **Gamepad** input mode's Sony fallback and **DualSense (Native)** read the controller
directly, not through XInput: ViceMenu's pad buttons and its input blocking don't see that controller
there. The keyboard works. darner uses F1 for its own settings menu.

## ViceMenu

| Keyboard | Xbox pad | |
|---|---|---|
| F4 | RB + d-pad right | open / close |
| Num 8 / Num 2 | d-pad up / down | move |
| Num 4 / Num 6 | d-pad left / right | change a value |
| Num 5 | A | select |
| Num 0 | B | back |
| Num * | Y | add or remove a spawn favourite |

The keyboard keys can be changed in `ViceMenu.ini` (below). On the Search page, letters and digits type into the
search field (and don't reach the game).

Keep NumLock on: with it off the numpad sends the arrow keys, which VIctory maps to the d-pad. While
the menu is open, the pad's d-pad, A and B don't reach the game (the sticks still do). That works for
Xbox pads, which VIctory reads through XInput, and under larp for every pad larp reads through SDL 3, but not for
PlayStation or other HID pads under VIctory.

- **Player**: god mode, heal (health and all six vitals), never wanted, clear or set the
  wanted level, police ignore you, everyone ignores you, no ragdoll, invisible, unlimited
  stamina, fast run with a speed choice, freeze, super jump, launch up, bring the other
  protagonist to you, show cash, add cash (the game's own `playercash` cheat: +$250,000, but the carried cash
  stops at $20,000).
- **Weapons**: explosive bullets and one-shot kills (on the target you aim at), infinite ammo
  (no reload), the cheat weapon sets (basic, gunslinger, heavy, stealth), and **give one weapon**: 117 weapons by
  category (pistols to golf clubs), named as the game names them, given the way the game's own weapon cheats give
  them (`giveWeapon` below).
- **Vehicle**: **Looks** (paint 1-5, window tint, neon, wheels; options named where the game's data names them:
  9 of 11 colours in each paint slot, such as Harbor Grey and Mahogany, all 20 window tints such as Limo Tint and
  Murdered Out, and the 4 neon colours; the wheel options stay numbered, as they are sets of wheel positions),
  repair and clean, indestructible, auto repair, engine power (up to x50), speed
  boost, stop, jump, flip upright, fix tyres, open / close all doors, lock / unlock, lights,
  engine on, seatbelt, invisible vehicle, explode.
- **Spawn**: every base vehicle (325, by class), props (about 13,500, by category and pack) and peds (about
  1,000: ambient, service, gangs, story characters, the two leads), 5 m in front of you; spawned vehicles seat you
  in them unless you turn that off. **Search** across all of them: type part of a name (letters, digits, `-` for
  `_`; words separated by a space must all match), up to 200 results. **Favourites** (Num * or Y on any spawn
  entry adds or removes it, marked `*`) and **Recently spawned** (the last 20).
- **Garage**: save the vehicle you sit in with the Looks you set on it here (the game can't read looks back, so
  only those are kept), up to 10; spawn one again with its looks, or forget it.
- **Story** (build 1.0.2.1): the flow status; the named missions on offer now, each with "Pass" (as the console's
  `flow pass`: for a mission on offer, never one in progress; save first); arm a mission that starts by itself (as
  `flow arm`: it is passed the moment it comes on, before it can start), show or clear the armed ones. 182 missions
  are named, from the save editor's story data; `flow jump` stays in the console (a live jump loses story data the
  save editor's offline skip keeps).
- **Teleport**: to the map waypoint (waits up to 8 s 150 m above it, where the game streams the ground in, else
  uses the waypoint's height), into the nearest vehicle,
  to the other protagonist, forward / up / down, three saved positions, no-clip (W/S along the
  camera, Space/Ctrl up and down, Shift faster).
- **Time**: hour ±1, presets, freeze clock, follow the PC clock, game speed (slow motion).
- **Weather**: eleven weather types, keep the weather, back to normal, rain, wind speed.
- **World**: traffic and pedestrian density, no random police / trains / boats, pedestrians
  flee, gravity, clear the area, explosion ahead.
- **Misc**: show position, speedometer, clear screen effects, next radio track, stop camera
  shake, log position, language (automatic, English, Simplified Chinese), check for a new version at start.

### Settings (ViceMenu.ini)

ViceMenu keeps its settings in `ViceMenu.ini` beside `ViceMenu.asi`: every toggle and choice (but freeze and no-clip,
which always start off), the three saved positions, the keys, favourites, recently spawned, the garage, the language
and the update check. It is written within 2 s of a change and when the menu closes (to a temporary file, then
renamed over the old one), and read at start; restored toggles act once you are in the world. A value ViceMenu can't
read keeps its default, and ViceMenu says how many it skipped. Delete the file to start over.

```ini
[menu]
language=auto            ; auto (the Windows display language), en or zh-CN
checkUpdates=0           ; 1: ask GitHub for the latest release at start (below)
god=1
runRate=2                ; choices are the option's index, 0 = the first
[keys]                   ; F1..F24, NUMPAD0..NUMPAD9, A..Z, 0..9, RETURN, ESCAPE, SPACE, TAB, BACK, INSERT,
open=F4                  ; DELETE, HOME, END, PRIOR, NEXT, UP, DOWN, LEFT, RIGHT, MULTIPLY, ADD, SUBTRACT,
up=NUMPAD8               ; DIVIDE, DECIMAL, or 0xNN (a Windows virtual-key code)
down=NUMPAD2
left=NUMPAD4
right=NUMPAD6
select=NUMPAD5
back=NUMPAD0
favourite=MULTIPLY
```

Laptops without a numpad: bind the keys to others, such as `up=UP`, `down=DOWN`, `left=LEFT`, `right=RIGHT`,
`select=RETURN`, `back=BACK` (the game may also use some of them). The pad's buttons are fixed.

### Language

ViceMenu follows the Windows display language: Simplified Chinese where it is Chinese, else English (Misc → Language
or `language=` changes it). The Chinese texts in [menu/lang_zh.h](menu/lang_zh.h) are machine-made: corrections from
native speakers are welcome. YorangSama's [vicehook-zh](https://github.com/YorangSama/vicehook-zh) fork has its own
translation. Model and colour names stay as the game names them; log lines stay English.

### Update check

Off unless you turn it on (Misc, or `checkUpdates=1`). Then, once per start, ViceMenu asks GitHub's API for the
latest release (`GET https://api.github.com/repos/0x000NULL/vicehook/releases/latest`, User-Agent `ViceHook`; nothing
else is sent) and shows a notice when a newer ViceHook is out. A failed check stays quiet (one line in the log).

Toggles are re-applied while on, because the game's own scripts set the same state back.
All of it was tried in game on 2026-11-30, as were the console, tracer, hot reload and notifications below.
ViceMenu's self-test (an empty `ViceMenu.selftest` file beside it) passed under larp on 2026-12-10, waypoint teleport
included: there the ground check faults while the area loads, and the cutoff below stops it after 3 calls.
Spawning was tried in game on 2026-12-01: objects and vehicles through `spawnObject`/`spawnVehicle` and the
console, and peds with the same calls `spawnPed` makes, from a test plugin. Spawn, Looks and cash (0.5.0) were tried
in game under VIctory on 2026-12-10: the self-test spawned a prop, a ped and a banshee from the lists, the banshee's
paint changed with each Looks option (orange, green, blue), and the cash cheat took the carried cash from $146 to
$20,000. Under larp the same self-test passed in full (cash $5,919 to $20,000, the paint changing too).

0.6.0 was run in game on 2026-12-10 under VIctory and under larp dd35cab, with ViceMenu's self-test: settings
written and read back (and restored after a restart), search, favourites' and the garage's pages, the garage spawning a
saved, painted banshee, giving one weapon (the Duke 1922, `HAS_PED_GOT_WEAPON` true and in the HUD), the story flow's
status, the zh-CN pages, and the waypoint teleport landing on the ground (under larp in 0.15 s with no native fault,
where 0.3.2 crashed: issue #9; under VIctory a point the old 800 m wait never loaded now lands). The cheat weapon sets
gave no RPG or grenade in that test, and their names are in no game file: they may give nothing; "Give one weapon"
is the way to get a weapon. SDL pads and Wine drawing were not run here (see above).

0.5.1 (2026-12-10) only adds those paint names: built and checked with `selftest.exe` against the exe, not run in
game. The names come from the game's vehicle_metadata (premix, paint, albedo palette; colour keys are joaat of the
name), found by the [save editor](https://projects.ethanaldrich.net/gta6-save-editor/)'s research; two are whole strings of the game's English text, seven were matched by
hash with a colour family and shade that agree.

Rims: the wheel options in Looks are sets of wheel positions, not rim styles
(docs/MONEY-LOOKS-MOVEMENT.md has where the rims likely are).
GTA VI creates entities through async natives that return a task object. How that was worked out is in
[docs/SPAWNING.md](docs/SPAWNING.md). A model key is the low 64 bits of MurmurHash3 x64_128 (seed 0) of the
lowercase model name; `tools/spawnlist.py` builds the menu's lists from the game's file index with it.

## Native console

Press **`** (the key left of 1) in game. Type a native's name and its arguments; the result shows
below, and every call and result also goes to `ViceConsole.log`. That leaves a record you can use to
name the 4,700 natives that are still unnamed. While the console is open, keys don't reach the game
or plugins.

```
SET_CLOCK_TIME 12 0 0
GET_ENTITY_COORDS me false          -> $1 = (123.40, -456.70, 21.03)
SET_ENTITY_COORDS me $1 false false false false -1.0
GET_ENTITY_MODEL veh                -> $2 = 0x6B13B6B43F959856   (model keys are 64-bit)
GET_GROUND_Z_AND_NORMAL_FOR_3D_COORD here &0 &1
```

Arguments can be numbers, `true`/`false`, `"text"` (its hash), `me`, `veh` (your vehicle), `here` (your
position), `x y z` for a vector, `$1 $2 ...` for earlier results, and `&0`…`&7` for zeroed buffers, which
are shown after the call (for natives that write through a pointer). Tab completes a name, and the
native's parameter types and confidence show as you type. Also: `find TEXT`, `info NAME`,
`call 0xID cells...` (any id, raw cells), `peek ADDR|$n [bytes]`, `# note`, `help`.
`overlayshot` saves the overlay's next frame (menus, notifications) as `ViceOverlay.png` beside `ViceHook.dll`, also
while the game is not in front (since 0.6.0): a capture of the game window doesn't show the overlay.
`spawn object|vehicle|ped KEY` creates one 3 m in front of you (`KEY` is a 64-bit model key, such as one from
`GET_ENTITY_MODEL veh`). `tasktypes [token]`, `pin` and `unpin` are for the spawning research.
`cash` runs the story cheat `playercash` (since 0.5.0; build 1.0.2.1 only), as ViceMenu's "Add cash" does.

`flow` reads and drives the story flow (since 0.4.0). Build 1.0.2.1 only: on any other build it answers
`flow only knows build 1.0.2.1` and does nothing. Node ids and ports are written `0x%08X`; a NODE is read as hex
with or without `0x`, as the listings print it; the other numbers (N, PORT, KIND, CODE, the `jump` and `arm`
options) are decimal, or hex with `0x`.

- `flow` status, `flow active [N]` and `flow finished [N]` list node ids (300 by default; a cut list ends in
  `(listed N of M: give a larger N)`), `flow node NODE` shows an active node's entry (its object, the object's
  type, its first 8 qwords). Every `flow` command first prints the program and runner it found; when it finds more
  than one runner, it uses the one with the most active nodes.
- `flow post NODE PORT [KIND]` posts a node event to the runner, as a node does when it completes (KIND 0, the
  default, completes the node; PORT is the joaat of an output name, such as `completed` 0x362E5B2F). It applies on
  the runner's next tick. Refused when the node is not active, while a `flow jump` is watched, while the runner is
  paused (below), and when the current script thread doesn't run the story program (try again).
- `flow guid NODE` shows an active content node's content GUID (32 hex digits, file order), its content name hash
  (known for the story chain to chapter 2 only), node type and the codes it takes, its stored result and whether
  it waits for one.
- `flow pass NODE [CODE]` gives an active content node the content result `CODE` (default 0: `completed`, or
  `option1`; 1..4: `option2`..`option5` where the node type has them), as a mission end does: the content's own
  result handler switches the content off, stores the result, adds its tokens and queues the port, and the
  completion listeners run. For the chain nodes it then sends the pass's Discovery bit and stats-bus messages
  (one of them a frame later). It refuses, changing nothing, unless the node is a content node waiting for its
  result, the code is valid for its type, exactly one flow runner is found, no `flow jump` is watched, the flow
  controller is not busy, the runner is not paused and the console runs on the story script thread. Use it only
  while that mission has not been started (an idle offer): a mission in progress pauses the runner, which is
  refused, but beyond that nothing checks this, and on a running mission it switches the content off under the
  mission's script. The port applies on the runner's next tick (check with `flow active`).
- `flow arm NODE [NODE...] [code=N]` gives each node the pass `flow pass NODE N` gives (code 0 by default), on the
  first frame it is active and waiting for its result while the runner ticks, no `flow jump` is watched and the
  controller is idle; until then it waits, and is checked again on every frame. That is the way to pass a mission
  that starts by itself the moment its node comes on: arm it before the pass that leads to it. A node that turns
  out not to take such a pass (not a content node, or a code its type doesn't take) is dropped with the reason.
  `flow arm` lists the armed nodes and `flow arm clear` drops them. The runner found when arming is re-checked
  every frame (no heap scan): arm again after loading a save.
- The runner is paused (runner object +0x20 = 0) while the game holds it. In the live tests of 2026-12-02 that was
  for as long as a mission was in progress, also one that started by itself the moment its node came on; `pass`
  and `post` then answer `the runner is paused (a mission is probably in progress)`. Such a mission has to be
  passed before it starts. `flow start` would force the runner on under the running mission (the game then
  stopped autosaving): don't.
- Tested in game on 2026-12-02: `flow pass NODE 0` on the story chain's content nodes from Lab Fees up to and
  including `mtl_wake` (the first chapter 2 mission), with `flow post NODE 0xAA19692E` (the joaat of `received`)
  for texts the game did not deliver, took a Lab Fees save to the start of chapter 2; the game autosaved that
  state and loaded it again. The flow's timers only run once the player has control after a load (a key press
  ends the load-in camera).
- Tested in game on 2026-12-10 (0.4.0): under VIctory, from the 'Recalibration' autosave, `flow arm 9FD70CAD
  553AED00 A03CE927` then `flow pass 0xC86B8CD3` (Tourist Trap): the three missions that start by themselves (Home
  Sweet Home, Discharge Time, `mtl_wake`) were each passed on the frame they came on, none started, and the game
  autosaved the chapter 2 entry 4.7 minutes after the first pass. `flow jump 33EE17F7` then reached Girls' Trip in
  192 frames (the flow running again, its content on offer). Under larp: `flow`, `flow ctl` and `flow arm` on an
  offered mission.
- `flow jump` and the save after it (2026-12-10, 0.5.0 build, from the chapter 2 autosave to Girls' Trip): the game's
  autosave queued with `_QUEUE_SAVEGAME_OPERATION 0` afterwards loaded again cleanly. Compared with the [save editor](https://projects.ethanaldrich.net/gta6-save-editor/)'s
  offline skip to the same node, it has the same story %, completions and Discovery bits, but it also dropped 22
  older finished flow ids, reset 22 per-mission stat rows (`6c7628d0`) to 0, and the carried cash was $0 (it may be the story step the
  jump lands on that takes it). The editor's
  offline skip keeps all of those, so it stays the way to skip the story.
- If a script call made by `flow` faults or does not return, or the VM allocator faults, every later `flow` script
  call is refused until the game is restarted: the game's script thread is left mid-call and can't be repaired
  from outside.
- `flow ctl` shows the flow controller (busy byte, IsRunning, current context); `flow stop` and `flow start`
  stop and start the flow. Neither is refused while the runner is paused or a jump is watched.
- `flow jump NODE [NODE...] [flags=30] [restart=1] [timeout=18000]` stops the flow and runs the game's own flow
  jump to those nodes. It runs over many frames; the outcome is printed when the controller is no longer busy
  (or after `timeout` frames); every 600 frames while it runs, a line shows what the job waits on (the
  applier's RequiresUpdate and the content service's lookup queue). A jump that ends with the flow stopped gets
  `StartFlow` when it ended at once or ran with restart=1. It refuses (and calls `StartFlow`) if a garbage
  collection runs while it builds the target set. It runs only on the story script thread, and is refused when
  the content store is not loaded (the job would stall), while an earlier jump is still watched, and while the
  controller is busy. Keep the game unpaused while it runs (its ticker most likely skips a paused game).

For scripted tests, put console lines in `ViceConsole.run` beside `ViceHook.dll`: they run each time the
file changes, even with the console closed, and `wait MS` pauses between them. The output goes to
`ViceConsole.log`.

## Native call tracer

From the console:

- `trace NAME`, `trace PREFIX*` or `trace 0xID` logs the game scripts' own calls to those natives to
  `ViceTrace.log`: each distinct call with its decoded arguments, its result and the calling script thread.
  Calls from ViceHook and plugins are left out.
- `trace count 10` counts calls to every native for 10 seconds. Doing something in game during the
  count (opening a door, starting a car) shows which natives it uses.
- `trace find V1 V2 ...` (since 0.4.0; values are decimal or hex with `0x`) hooks every native
  and logs to `ViceTrace.log` each game script call that has one of these values in the low 32 bits of an
  argument or of the result, or in the u32 an argument points to after the call: each distinct argument list
  once per native, at most 6,000 lines. `@FILE` reads whitespace-separated values from a file beside
  `ViceHook.dll`. It replaces a running trace.
- `untrace` stops tracing.

This is the quickest way to work out what an unnamed native does.

## Hot reload

**Insert** (or `reload` in the console) unloads every plugin and loads them again. Plugins load from
copies in `%TEMP%\ViceHook`, so you can rebuild an `.asi` straight into the mods folder while the
game runs, then press Insert. `GetModuleFileName` still gives a plugin its path in the mods folder.
A plugin that starts its own threads must stop them in `DLL_PROCESS_DETACH`.

## Writing plugins

The SDK is `sdk/inc` plus `ViceHook.lib` (both in the release zip under `SDK/`).

```cpp
#include "natives.h"   // includes main.h, types.h, nativecaller.h

void scriptMain() {
    for (;;) {
        Ped me = PLAYER::PLAYER_PED_ID();
        Vector3 p = ENTITY::GET_ENTITY_COORDS(me, FALSE);
        char text[64];
        snprintf(text, sizeof(text), "%.1f %.1f %.1f", p.x, p.y, p.z);
        drawRect(0.40f, 0.01f, 0.20f, 0.03f, 0x101418E0);
        drawText(text, 0.50f, 0.014f, 0.018f, 0xFFFFFFFF, 1);
        WAIT(0);
    }
}

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) scriptRegister(module, scriptMain);
    if (reason == DLL_PROCESS_DETACH) scriptUnregister(module);
    return TRUE;
}
```

Build it as a DLL named `*.asi`, x64, linked against `ViceHook.lib`.

| Export | |
|---|---|
| `scriptRegister(module, main)` / `scriptUnregister(module)` | a script's main runs as a fiber on the game's script update thread |
| `scriptWait(ms)` / `WAIT(ms)` | give the frame back; resume after `ms` (0 = next frame) |
| `nativeInit(id)`, `nativePush64(cell)`, `nativeCall()` | call a native by its 64-bit id; `natives.h` wraps all 6,829 |
| `nativeExists(id)` | whether the id was found in the running game |
| `keyboardHandlerRegister(h)` / `Unregister` | key transitions while the game has focus (Script Hook V's signature); pad buttons (XInput, and SDL 3 under larp) arrive as `VK_GAMEPAD_*` |
| `flowRun(line, out, cap)` | the console's `flow` command (`line` is what follows `flow`); output lines in `out`; 1 when none is an error; build 1.0.2.1, script thread only; since 0.6.0 |
| `getPadState(&pad)` | every pad merged (XInput, and the layer's SDL 3 gamepads under larp): buttons, sticks, triggers, in `XINPUT_GAMEPAD`'s layout; script thread only; since 0.6.0 |
| `blockGameInput(VH_BLOCK_KEYBOARD \| VH_BLOCK_PAD_NAV)` | keep keys, or the pad's d-pad, A and B, from the game this frame (call it every frame) |
| `drawRect`, `drawText` | the 2D overlay: coordinates 0..1 of the window, colours `0xRRGGBBAA`; draw every frame |
| `createTexture(path)`, `drawImage(id, x, y, w, h, opacity)` | PNG/JPEG/BMP images on the overlay; `h <= 0` keeps the aspect ratio |
| `showNotification(text)` | a message in the corner for a few seconds |
| `spawnObject(key, pos, &out)`, `spawnVehicle(key, pos, heading, &out)`, `spawnPed(key, pos, heading, &out)` | create an object, vehicle or ped from a 64-bit model key; waits a few frames, so call it from a script fiber |
| `giveWeapon(ped, key)` | give one weapon (key = joaat of the `WEAPONSPEC_*` name), as the game's weapon cheats do; waits a few frames, script fiber only; since 0.6.0 |
| `addStoryCash()` | run the story cheat `playercash` (since 0.5.0; build 1.0.2.1); from a script fiber |
| `getGameVersion()`, `getHookVersion()`, `getGameBase()`, `logLine()` | |

### How the GTA VI script VM differs from GTA V

- Natives have no name hashes. Each native's handler carries its own 64-bit id, which it
  writes out when called with a negative argument count. ViceHook reads those ids from the
  game's code at start and binds natives by id, so no addresses are hard-coded: 6,820 of the
  6,829 known ids bind on 1.0.2.1.
- Arguments and results are 8-byte cells. An entity is a 16-byte reference (two cells, `Entity`
  in `types.h`), not an int handle. A `Vector3` is two cells (x and y in one, z in the next).
- Headings are radians. Model keys are 64-bit.
- There is no global array; shared script state lives in module statics.
- There are no script drawing natives (the UI is data-bound), hence ViceHook's own overlay: a
  click-through layered window over the game, drawn with Direct2D. VIctory runs borderless, so
  it shows; it is hidden while nothing is drawn. Where Direct2D has no DC target (Wine; a DXVK `dxgi.dll` without
  `DXGID3D10CreateDevice`), the same picture is painted in software, text with GDI (since 0.6.0, from Woovie's
  PR #8, tested by them under Wine).

Names in `natives.h` come from the GTA VI NativeDB (see [NOTICE.md](NOTICE.md)). Each wrapper
carries the entry's confidence: `verified-*` names are checked in game, `corroborated` ones
match the code layout, `guide` names are unchecked. Argument meanings marked `Any` are unknown.

## Building

Visual Studio 2022 (MSVC, x64) and CMake 3.21+. MinHook is fetched at configure time.

```
cmake -S . -B build -G "Visual Studio 17 2022" -A x64
cmake --build build --config Release
cmake --install build --config Release --prefix dist
```

Offline tests, no game needed:

- `build\Release\selftest.exe [path to game_scarlett_master.exe]` tests the console's argument parser and the
  tracer's hook on a stand-in handler. Given the exe, it also checks the native scan against your dump and the
  natives, code and VM offsets `flow` relies on (it only maps the file; no game code runs).
- `build\Release\reloadtest.exe build\Release\testplugin.asi` tests plugin loading from copies, the paths
  plugins see, and hot reload.
- `build\Release\overlaytest.exe <image> out.png` renders rectangles, text, images and notifications
  through the overlay's paint code into a PNG.
- `build\Release\settingstest.exe` tests ViceMenu's ini reading and writing, key names and search matching.
- `python tools/langcheck.py` checks that the zh-CN table has every menu text, with the same format specifiers.

CI (GitHub Actions, `.github/workflows/build.yml`) builds and runs all of these on every push and pull request.
`pwsh tools/release.ps1 X.Y.Z` builds, tests and packs a release (`-Publish` also tags it and makes the GitHub
release). [CONTRIBUTING.md](CONTRIBUTING.md) has what a pull request needs.

`python tools/gen_natives.py` regenerates `sdk/inc/natives.h` and `src/native_table.inc` from `data/`.
`python tools/storylist.py STORYFLOW.json` regenerates `menu/storylist.h` from the save editor's story data.

A file named `ViceMenu.selftest` beside `ViceMenu.asi` makes the menu check itself once you're
in the world: it reads and writes the clock and position back, heals, teleports toward a point 300 m away,
spawns a prop, a ped and a vehicle, paints the vehicle, writes and reads `ViceMenu.ini`, searches, saves the vehicle
to the garage and spawns it again, asks the story flow for its status, opens the menu for a minute and logs
PASS/FAIL lines to `ViceHook.log`.

## How it works

1. VIctory loads `ViceHook.dll` from its `mods` folder before the game starts.
2. ViceHook waits for the layer to map the game (the largest module whose debug record names
   `game_scarlett_master.pdb`, or that is named `victory-image-*` / `darner-image-*` / `larp-image-*`), then scans its
   exception table for native handlers and reads each one's id. The game's TLS slot (the layer redirects the game's
   `gs:[0x58]` loads to it) is found the same way it is used, not assumed: it differs between runs.
3. It detours the handler of `PLAYER_PED_ID`, which nearly every game script calls every frame
   (about 100,000 call sites in 722 programs), and once per game frame (`GET_FRAME_COUNT`
   changes) ticks the plugin scripts there: on the game's update path, with a game script thread
   current. A tick polls the keyboard, switches to each script fiber whose wait is over, and
   publishes the frame's draw list to the overlay. Ticks always happen inside the same game
   script thread (the one calling on most frames, re-elected if it ends), because many ped and
   entity flags are owned by the script thread that set them: one set under another thread
   could not be cleared.
4. It loads every `.asi` beside it (from copies in `%TEMP%\ViceHook`, for hot reload). Each one
   registers its scripts from `DllMain`.

Every native call is guarded: a fault is caught, logged once per native, and returns zeros. A native that faults
3 plugin calls in a row is not called again until the game restarts (it returns zeros at once, and the log says
so): each fault leaves the game mid-call, and hundreds of them end the game (issue #9). Console calls are exempt.

## Credits

- ACDevkit: darner support (#3); reading larp's SDL 3 pads and `getPadState` (#6, brought in for 0.6.0).
- Woovie: drawing in software where Direct2D has no DC target, for Wine (#8, brought in for 0.6.0).
- Geckomacabre: the money, vehicle looks and movement research notes (#10).
- YorangSama: the first zh-CN translation (#2), continued in vicehook-zh.
- sdelectron: the waypoint crash report under larp (#9).

## Licence

MIT for ViceHook's code ([LICENSE](LICENSE)). The native database and `natives.h` are CC BY
4.0. See [NOTICE.md](NOTICE.md). Not affiliated with Rockstar Games, Take-Two, VIctory or
Script Hook V.
