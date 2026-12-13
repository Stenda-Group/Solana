// ViceMenu: the cheat menu bundled with ViceHook.
//
// F4 opens it. Numpad 8/2 move, 4/6 change a value, 5 selects, 0 goes back
// (NumLock on: with it off the numpad sends the arrow keys, which the game's
// d-pad uses); ViceMenu.ini's [keys] changes them. On a pad, RB + d-pad right
// opens it; the d-pad moves and changes values, A selects, B goes back, and
// those buttons don't reach the game while it is open. Toggles are re-applied
// while on, because the game's own scripts set the same state back. Settings,
// positions, favourites and the garage are kept in ViceMenu.ini beside the .asi.
#include <windows.h>
#include <winhttp.h>

#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstdarg>
#include <cstdio>
#include <cstring>
#include <functional>
#include <iterator>
#include <map>
#include <set>
#include <string>
#include <vector>

#include "../sdk/inc/natives.h"
#include "lang_zh.h"
#include "settings.h"
#include "spawnlist.h"
#include "storylist.h"
#include "weaponlist.h"

#pragma comment(lib, "winhttp.lib")

namespace {

// ---------------------------------------------------------------------------
// Language: English, or zh-CN from lang_zh.h (keyed by the English text; a missing entry stays English). Log lines
// and the self-test stay English, so logs stay searchable.
// ---------------------------------------------------------------------------
int g_langChoice;  // 0 auto (the Windows display language), 1 English, 2 Chinese
bool g_zh;

const char* tr(const char* en) {
    static const std::map<std::string, const char*> table(std::begin(kZh), std::end(kZh));
    if (!g_zh) return en;
    auto it = table.find(en);
    return it == table.end() ? en : it->second;
}

// printf with a translated format: one whole sentence per message, so word order can change with the language.
std::string trf(const char* fmt, ...) {
    char b[512];
    va_list a;
    va_start(a, fmt);
    vsnprintf(b, sizeof(b), tr(fmt), a);
    va_end(a);
    return b;
}

void pickLanguage() {
    g_zh = g_langChoice == 2 || (g_langChoice == 0 && PRIMARYLANGID(GetUserDefaultUILanguage()) == LANG_CHINESE);
}

// ---------------------------------------------------------------------------
// Helpers
// ---------------------------------------------------------------------------
uint32_t joaat(const char* s) {
    uint32_t h = 0;
    for (; *s; s++) {
        h += static_cast<uint8_t>(tolower(static_cast<uint8_t>(*s)));
        h += h << 10;
        h ^= h >> 6;
    }
    h += h << 3;
    h ^= h >> 11;
    h += h << 15;
    return h;
}

Vector3 vec(float x, float y, float z) { return Vector3{x, y, z, 0}; }

// Shown in the menu's language, logged in English.
void notifyText(const std::string& shown, const std::string& logged) {
    showNotification(shown.c_str());
    logLine(("ViceMenu: " + logged).c_str());
}
void notify(const char* en) { notifyText(tr(en), en); }
void notifyf(const char* fmt, ...) {
    char en[512], shown[512];
    va_list a;
    va_start(a, fmt);
    vsnprintf(en, sizeof(en), fmt, a);
    va_end(a);
    va_start(a, fmt);
    vsnprintf(shown, sizeof(shown), tr(fmt), a);
    va_end(a);
    notifyText(shown, en);
}

Ped me() { return PLAYER::PLAYER_PED_ID(); }

Vehicle myVehicle() { return PED::GET_VEHICLE_PED_IS_USING(me(), FALSE); }

// What moves when the player moves: the vehicle when driving.
Entity mover() {
    Vehicle v = myVehicle();
    return v.valid() ? v : me();
}

void teleport(Entity e, Vector3 p) { ENTITY::SET_ENTITY_COORDS(e, p, FALSE, FALSE, FALSE, FALSE, -1.0f); }

bool groundZ(Vector3 at, float* z) {
    Vector3 normal;
    float found = 0;
    at.z = 1000.f;
    // The native writes through plain pointers (float*, vector*).
    if (!MISC::GET_GROUND_Z_AND_NORMAL_FOR_3D_COORD(at, reinterpret_cast<Any>(&found), reinterpret_cast<Any>(&normal)))
        return false;
    *z = found;
    return true;
}

bool keyDown(int vk) {
    HWND fg = GetForegroundWindow();
    DWORD pid = 0;
    GetWindowThreadProcessId(fg, &pid);
    return pid == GetCurrentProcessId() && GetAsyncKeyState(vk) < 0;
}

// ---------------------------------------------------------------------------
// State of the features
// ---------------------------------------------------------------------------
struct {
    bool god, neverWanted, policeIgnore, everyoneIgnore, noRagdoll, invisible, stamina, fastRun, freeze;
    int runRate = 2;  // index into kRates
    bool infAmmo;
    bool vehGod, vehAutoRepair, seatbelt, vehInvisible;
    bool noclip;
    bool clockFrozen, clockSync;
    int timeScale;  // index into kScales
    int weather;
    bool holdWeather;
    int traffic = 4, peds = 4;  // index into kDensity; 4 = 1.0 (normal)
    bool noCops, noTrains, noBoats;
    bool showCoords, showSpeed;
    int savedWanted = -1;
    int wanted;  // choice for "Set wanted level"
    bool superJump, explosiveAmmo, oneShot;
    int power;   // index into kPower; 0 = normal
    bool fleePeds;
    int gravity; // SET_GRAVITY_LEVEL 0..3
    bool enterSpawned = true;
    int look[std::size(kLooks)];  // option per looks slot
} S;

const float kRates[] = {1.25f, 1.5f, 2.0f, 2.5f, 3.0f};
const float kScales[] = {1.0f, 0.75f, 0.5f, 0.25f};
const float kDensity[] = {0.0f, 0.25f, 0.5f, 0.75f, 1.0f, 1.5f, 2.0f};
const float kPower[] = {1.0f, 2.0f, 5.0f, 10.0f, 25.0f, 50.0f};
const char* kGravity[] = {"Normal", "Low", "Very low", "None"};
const float kRain[] = {0.0f, 0.25f, 0.5f, 1.0f};
const float kWind[] = {0.0f, 3.0f, 8.0f, 12.0f};
int g_rain, g_wind;
const char* kWeathers[] = {"sunny", "am_clear", "highpressure", "am_mixed", "fog", "am_fog", "am_heavyrain",
                           "am_thunder_storm", "am_thunder_lightning_au", "am_tropical_storm", "hurricane"};
const char* kWeatherNames[] = {"Sunny", "Clear", "High pressure", "Mixed", "Fog", "Heavy fog", "Heavy rain",
                               "Thunderstorm", "Lightning", "Tropical storm", "Hurricane"};
const char* kLoadouts[] = {"LOADOUT_CHEAT_BASIC_WEAPONS", "LOADOUT_CHEAT_GUNSLINGER_WEAPONS",
                           "LOADOUT_CHEAT_HEAVY_WEAPONS", "LOADOUT_CHEAT_STEALTH_WEAPONS"};
const char* kLoadoutNames[] = {"Basic", "Gunslinger", "Heavy", "Stealth"};
int g_loadout;

Vector3 g_slots[3];
bool g_slotSet[3];

// Spawn favourites and the last spawned (model keys), and the garage: vehicles with the looks set on them here.
std::vector<uint64_t> g_favs, g_recent;
bool g_dirtyPages;  // search, favourites, recent, garage: built again at the next input pass
constexpr size_t kMaxFavs = 100, kMaxRecent = 20, kMaxGarage = 10;
constexpr int kLookSlots = static_cast<int>(std::size(kLooks));
struct GarageCar {
    uint64_t key;
    int look[kLookSlots];  // option per slot, -1 = not set here
};
std::vector<GarageCar> g_garage;
Vehicle g_lookVeh;            // the vehicle the looks below were set on
int g_lookSet[kLookSlots];    // option set through Looks on g_lookVeh, -1 = none

bool g_checkUpdates;  // off unless turned on: then one request to GitHub per launch (README: "Update check")

// Keys: keyboard bindings from [keys]; the pad's are fixed.
enum Key { K_NONE, K_OPEN, K_UP, K_DOWN, K_LEFT, K_RIGHT, K_SELECT, K_BACK, K_FAV, K_COUNT };
const char* const kKeyIni[K_COUNT] = {"", "open", "up", "down", "left", "right", "select", "back", "favourite"};
const int kKeyDefault[K_COUNT] = {0, VK_F4, VK_NUMPAD8, VK_NUMPAD2, VK_NUMPAD4, VK_NUMPAD6, VK_NUMPAD5, VK_NUMPAD0, VK_MULTIPLY};
int g_keys[K_COUNT] = {0, VK_F4, VK_NUMPAD8, VK_NUMPAD2, VK_NUMPAD4, VK_NUMPAD6, VK_NUMPAD5, VK_NUMPAD0, VK_MULTIPLY};

// ---------------------------------------------------------------------------
// Actions
// ---------------------------------------------------------------------------
void heal() {
    Ped p = me();
    ENTITY::SET_ENTITY_HEALTH(p, ENTITY::GET_ENTITY_MAX_HEALTH(p, FALSE), Entity{}, FALSE, FALSE);
    for (int i = 0; i < 6; i++) {  // the six per-ped vitals {current, max}
        float max = PED::VI_GET_PED_VITAL_MAX(p, i);
        if (max > 0) PED::VI_SET_PED_VITAL(p, max, i);
    }
}

void clearWanted() {
    PLAYER::CLEAR_PLAYER_WANTED_LEVEL(me());
}

void setWanted(int level) {
    clearWanted();
    if (level > 0) PLAYER::VI_RAISE_PLAYER_WANTED_LEVEL(me(), level);
}

// A push up (and forward): no velocity getter exists, so the direction comes from the heading.
void launch(Entity e, float forward, float up) {
    Vector3 f = ENTITY::GET_ENTITY_FORWARD_VECTOR(e);
    ENTITY::SET_ENTITY_VELOCITY(e, vec(f.x * forward, f.y * forward, up));
}

void enterNearestVehicle() {
    Vector3 p = ENTITY::GET_ENTITY_COORDS(me(), FALSE);
    Vehicle v = VEHICLE::GET_CLOSEST_VEHICLE(p, 50.f, 0, 70);
    if (!v.valid()) return notify("No vehicle within 50 m");
    PED::SET_PED_INTO_VEHICLE(me(), v, -1);
}

Ped otherCharacter() { return PLAYER::VI_GET_SECONDARY_PLAYER_PED(); }

void bringOtherCharacter() {
    Ped o = otherCharacter();
    if (!o.valid()) return notify("The other character is not available");
    teleport(o, ENTITY::GET_OFFSET_FROM_ENTITY_IN_WORLD_COORDS(me(), vec(0, 2.5f, 0)));
    notify("Brought the other character");
}

void goToOtherCharacter() {
    Ped o = otherCharacter();
    if (!o.valid()) return notify("The other character is not available");
    Vector3 p = ENTITY::GET_ENTITY_COORDS(o, FALSE);
    if (p.z < -100.f || p.z > 3000.f) return notify("The other character is parked off the map");
    teleport(mover(), ENTITY::GET_OFFSET_FROM_ENTITY_IN_WORLD_COORDS(o, vec(0, -2.5f, 0)));
}

void vehicleDoors(bool open) {
    Vehicle v = myVehicle();
    if (!v.valid()) return notify("Not in a vehicle");
    if (!open) return VEHICLE::SET_VEHICLE_DOORS_SHUT(v, FALSE);
    for (int d = 0; d < 6; d++) VEHICLE::SET_VEHICLE_DOOR_OPEN(v, d, FALSE, FALSE);
}

void fixTyres() {
    Vehicle v = myVehicle();
    if (!v.valid()) return notify("Not in a vehicle");
    for (int t = 0; t < 8; t++) VEHICLE::SET_VEHICLE_TYRE_FIXED(v, t);
}

void repairVehicle() {
    Vehicle v = myVehicle();
    if (!v.valid()) return notify("Not in a vehicle");
    VEHICLE::SET_VEHICLE_FIXED(v);
    VEHICLE::SET_VEHICLE_ENGINE_HEALTH(v, 1000.f);
    VEHICLE::SET_VEHICLE_BODY_HEALTH(v, 1000.f);
    VEHICLE::SET_VEHICLE_PETROL_TANK_HEALTH(v, 1000.f);
    VEHICLE::SET_VEHICLE_DIRT_LEVEL(v, 0.f);
}

void flipVehicle() {
    Vehicle v = myVehicle();
    if (!v.valid()) return notify("Not in a vehicle");
    Vector3 r = ENTITY::GET_ENTITY_ROTATION(v, 2);
    ENTITY::SET_ENTITY_ROTATION(v, vec(0, 0, r.z), 2, TRUE);
}

void boost(float add) {
    Vehicle v = myVehicle();
    if (!v.valid()) return notify("Not in a vehicle");
    float speed = add == 0 ? 0 : ENTITY::GET_ENTITY_SPEED(v) + add;
    VEHICLE::SET_VEHICLE_FORWARD_SPEED(v, speed, FALSE);
}

void step(float fwd, float up) {
    Entity e = mover();
    Vector3 p = ENTITY::GET_OFFSET_FROM_ENTITY_IN_WORLD_COORDS(e, vec(0, fwd, up));
    teleport(e, p);
}

// Teleport to the map waypoint: wait above it, then lower onto the ground once its collision has streamed in.
// The game streams collision around the player: held at 800 m it never loaded (VIctory, 2026-12-10), held at 150 m
// it loaded in about 3 s. Under larp the ground native faults while it isn't loaded (issue #9), so it is only asked
// once HAS_COLLISION_LOADED_AROUND_ENTITY says so (in game it answered false, then true, exactly as the ground native).
struct {
    int phase;  // 0 idle, 1 waiting for ground
    bool landed;  // the last one found the ground
    Vector3 dest;
    ULONGLONG until;
} g_tp;

float holdZ(Vector3 d) { return std::max(150.f, d.z + 50.f); }  // above most ground; inside a hill is fine, held

void teleportToward(Vector3 dest) {
    g_tp.dest = dest;
    g_tp.phase = 1;
    g_tp.landed = false;
    g_tp.until = GetTickCount64() + 8000;
    teleport(mover(), vec(g_tp.dest.x, g_tp.dest.y, holdZ(dest)));
}

void startWaypointTeleport() {
    if (!HUD::IS_WAYPOINT_ACTIVE()) return notify("No waypoint set");
    teleportToward(MAP::_GET_WAYPOINT_COORDS());
}

void tickWaypointTeleport() {
    if (g_tp.phase != 1) return;
    Entity e = mover();
    Vector3 d = g_tp.dest;
    STREAMING::REQUEST_COLLISION_AT_COORD(vec(d.x, d.y, holdZ(d)));
    float z = 0;
    if (ENTITY::HAS_COLLISION_LOADED_AROUND_ENTITY(e) && groundZ(d, &z)) {
        teleport(e, vec(d.x, d.y, z + 1.0f));
        g_tp.phase = 0;
        g_tp.landed = true;
        notify("Teleported to the waypoint");
    } else if (GetTickCount64() > g_tp.until) {
        // No ground found: the waypoint's own height, if it has one, else stay up high.
        g_tp.phase = 0;
        if (d.z > 1.f) {
            teleport(e, vec(d.x, d.y, d.z + 1.0f));
            notify("Ground did not load: placed at the waypoint height");
        } else {
            notify("Ground did not load: left above the waypoint");
        }
    } else {
        teleport(e, vec(d.x, d.y, holdZ(d)));  // hold position while the area loads
    }
}

// Spawning: 5 m in front of the player; vehicles face the player's way, peds face the player.
enum SpawnKind { SPAWN_VEHICLE, SPAWN_OBJECT, SPAWN_PED };
Entity spawnModel(int kind, const SpawnModel& m) {
    Ped p = me();
    Vector3 at = ENTITY::GET_OFFSET_FROM_ENTITY_IN_WORLD_COORDS(p, vec(0, 5, 0));
    float h = ENTITY::GET_ENTITY_HEADING(p);
    Entity e{};
    BOOL ok = kind == SPAWN_VEHICLE ? spawnVehicle(m.key, at, h, &e)
              : kind == SPAWN_PED   ? spawnPed(m.key, at, h + 180.f, &e)
                                    : spawnObject(m.key, at, &e);
    if (!ok) {
        notifyf("The game refused %s (ViceHook.log says why)", m.name);
        return Entity{};
    }
    if (kind == SPAWN_VEHICLE && S.enterSpawned) PED::SET_PED_INTO_VEHICLE(p, e, -1);
    notifyf("Spawned %s", m.name);
    g_recent.erase(std::remove(g_recent.begin(), g_recent.end(), m.key), g_recent.end());
    g_recent.insert(g_recent.begin(), m.key);
    if (g_recent.size() > kMaxRecent) g_recent.resize(kMaxRecent);
    g_dirtyPages = true;
    return e;
}

// Every spawn list, with the kind each spawns as.
template <typename F> void forEachModel(F f) {
    auto shelf = [&](const SpawnShelf& s, int kind) {
        for (int g = 0; g < s.count; g++)
            for (int i = 0; i < s.groups[g].count; i++) f(s.groups[g].models[i], kind);
    };
    shelf(kVehicles, SPAWN_VEHICLE);
    shelf(kPeds, SPAWN_PED);
    for (auto& s : kProps) shelf(s, SPAWN_OBJECT);
}

const SpawnModel* findByKey(uint64_t key, int* kind) {
    const SpawnModel* found = nullptr;
    forEachModel([&](const SpawnModel& m, int k) {
        if (!found && m.key == key) found = &m, *kind = k;
    });
    return found;
}

bool isFav(uint64_t key) { return std::find(g_favs.begin(), g_favs.end(), key) != g_favs.end(); }

const SpawnModel* findModel(const char* name) {
    auto in = [name](const SpawnShelf& s) -> const SpawnModel* {
        for (int g = 0; g < s.count; g++)
            for (int i = 0; i < s.groups[g].count; i++)
                if (!strcmp(s.groups[g].models[i].name, name)) return &s.groups[g].models[i];
        return nullptr;
    };
    if (auto m = in(kVehicles)) return m;
    if (auto m = in(kPeds)) return m;
    for (auto& s : kProps)
        if (auto m = in(s)) return m;
    return nullptr;
}

// Vehicle looks are recipes, one per part slot (ids: the save editor's vehparts.json). Adding one replaces the
// slot's current one: seen in game 2026-12-10 (VIctory), the paint changed with each add and nothing was removed.
// There is no read-back: 0x5F92584040AFFA8B(vehicle, slot) answered -1 for every slot tried.
void addLook(Vehicle v, int slot, int option) {
    _UNNAMED::_0xF8D9720AB9633C40(v, static_cast<int>(kLooks[slot].ids[option]));
}

bool sameEntity(Entity a, Entity b) { return a.a == b.a && a.b == b.b; }

// The game can't read looks back, so the garage keeps the ones set here, on the vehicle they were set on.
bool applyLook(int slot, int option) {
    Vehicle v = myVehicle();
    if (!v.valid()) { notify("Get in a vehicle first"); return false; }
    if (!sameEntity(v, g_lookVeh)) {
        g_lookVeh = v;
        std::fill(std::begin(g_lookSet), std::end(g_lookSet), -1);
    }
    addLook(v, slot, option);
    g_lookSet[slot] = option;
    return true;
}

// The 64-bit model key (the natives header's GET_ENTITY_MODEL is typed 32-bit).
uint64_t modelKey(Entity e) { return vh::invoke<uint64_t>(0x6DEF2C9A2589560Cull, e); }

void saveVehicle() {
    Vehicle v = myVehicle();
    if (!v.valid()) return notify("Get in a vehicle first");
    int kind = -1;
    uint64_t key = modelKey(v);
    const SpawnModel* m = findByKey(key, &kind);
    if (!m || kind != SPAWN_VEHICLE) return notify("This vehicle is not in the spawn list, so it can't be saved");
    if (g_garage.size() >= kMaxGarage) return notifyf("The garage is full (%d): forget one first", int(kMaxGarage));
    GarageCar c{key, {}};
    for (int i = 0; i < kLookSlots; i++) c.look[i] = sameEntity(v, g_lookVeh) ? g_lookSet[i] : -1;
    g_garage.push_back(c);
    int looks = 0;
    for (int l : c.look) looks += l >= 0;
    notifyf("Saved %s with %d looks set here", m->name, looks);
}

Entity spawnSaved(const GarageCar& c) {
    int kind = -1;
    const SpawnModel* m = findByKey(c.key, &kind);
    if (!m) return Entity{};
    Entity e = spawnModel(SPAWN_VEHICLE, *m);
    if (!e.valid()) return e;
    for (int i = 0; i < kLookSlots; i++)
        if (c.look[i] >= 0 && c.look[i] < kLooks[i].count) addLook(e, i, c.look[i]);
    g_lookVeh = e;
    std::copy(std::begin(c.look), std::end(c.look), std::begin(g_lookSet));
    return e;
}

// Story cash is an inventory item, currency_cash, not a ped value.
int64_t cashBalance() {
    int inv = INVENTORY::_INVENTORY_GET_INVENTORY_ID_FROM_PED(me());
    return INVENTORY::_INVENTORY_GET_INVENTORY_ITEM_COUNT_WITH_ITEMID(inv, 0x7C407083, TRUE);
}

void setWeather(int i) {
    MISC::SET_WEATHER_TYPE(joaat(kWeathers[i]), TRUE, FALSE, TRUE, 0.0f, FALSE, FALSE);
}

void addHours(int h) {
    int hour = ((CLOCK::GET_CLOCK_HOURS() + h) % 24 + 24) % 24;
    CLOCK::SET_CLOCK_TIME(hour, CLOCK::GET_CLOCK_MINUTES(), 0, FALSE);
    notifyf("Time %02d:%02d", hour, CLOCK::GET_CLOCK_MINUTES());
}

// ---------------------------------------------------------------------------
// Held features: re-applied while on
// ---------------------------------------------------------------------------
ULONGLONG g_lastSlow;

void tickNoclip() {
    Entity e = mover();
    ENTITY::FREEZE_ENTITY_POSITION(e, TRUE);
    ENTITY::SET_ENTITY_COLLISION(e, FALSE, FALSE, FALSE);
    Vector3 p = ENTITY::GET_ENTITY_COORDS(e, FALSE);
    Vector3 c = CAM::GET_GAMEPLAY_CAM_COORD();
    // The camera looks at the player, so camera -> player is the view direction
    // (no need to know whether camera angles are degrees or radians here).
    float dx = p.x - c.x, dy = p.y - c.y, dz = p.z - c.z;
    float len = sqrtf(dx * dx + dy * dy + dz * dz);
    if (len < 0.01f) return;
    dx /= len, dy /= len, dz /= len;
    float speed = (keyDown(VK_SHIFT) ? 60.f : 15.f) * MISC::GET_FRAME_TIME();
    float f = (keyDown('W') ? 1.f : 0.f) - (keyDown('S') ? 1.f : 0.f);
    float u = (keyDown(VK_SPACE) ? 1.f : 0.f) - (keyDown(VK_CONTROL) ? 1.f : 0.f);
    if (f == 0 && u == 0) return;
    teleport(e, vec(p.x + dx * f * speed, p.y + dy * f * speed, p.z + dz * f * speed + u * speed));
}

void stopNoclip() {
    Entity e = mover();
    ENTITY::FREEZE_ENTITY_POSITION(e, FALSE);
    ENTITY::SET_ENTITY_COLLISION(e, TRUE, TRUE, FALSE);
}

bool g_jumpBoosted;
void tickSuperJump(Ped p) {
    bool jumping = PED::IS_PED_JUMPING(p);
    if (jumping && !g_jumpBoosted) launch(p, 8.f, 16.f);
    g_jumpBoosted = jumping;
}

// Explosive bullets / one-shot kills: act on what the player aims at while shooting.
void tickAimedShots(Ped p) {
    if (!PED::IS_PED_SHOOTING(p)) return;
    Entity target;
    if (!PLAYER::GET_ENTITY_PLAYER_IS_FREE_AIMING_AT(PLAYER::GET_PLAYER_INDEX(), reinterpret_cast<Any>(&target)) ||
        !target.valid())
        return;
    if (S.oneShot && ENTITY::IS_ENTITY_A_PED(target)) ENTITY::SET_ENTITY_HEALTH(target, 0, p, FALSE, FALSE);
    if (S.explosiveAmmo) FIRE::ADD_EXPLOSION(ENTITY::GET_ENTITY_COORDS(target, FALSE), 2, 1.0f, TRUE, FALSE, 0.5f);
}

void tickHeld() {
    Ped p = me();
    if (!p.valid()) return;
    ULONGLONG now = GetTickCount64();
    // Every frame.
    if (S.fastRun) PED::SET_PED_MOVE_RATE_OVERRIDE(p, kRates[S.runRate]);
    if (S.noclip) tickNoclip();
    if (S.traffic != 4) {
        VEHICLE::SET_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME(kDensity[S.traffic]);
        VEHICLE::SET_RANDOM_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME(kDensity[S.traffic]);
        VEHICLE::SET_PARKED_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME(kDensity[S.traffic]);
    }
    if (S.peds != 4) {
        PED::SET_PED_DENSITY_MULTIPLIER_THIS_FRAME(kDensity[S.peds]);
        PED::SET_SCENARIO_PED_DENSITY_MULTIPLIER_THIS_FRAME(kDensity[S.peds]);
    }
    if (S.timeScale) MISC::SET_TIME_SCALE(kScales[S.timeScale]);
    if (S.neverWanted) {
        PLAYER::CLEAR_PLAYER_WANTED_LEVEL(p);
        PLAYER::_SET_DISABLE_PLAYER_WANTED_LEVEL(p, TRUE);
    }
    if (S.fleePeds) PLAYER::SET_ALL_RANDOM_PEDS_FLEE_THIS_FRAME(p);
    if (S.superJump) tickSuperJump(p);
    if (S.explosiveAmmo || S.oneShot) tickAimedShots(p);
    if (S.power) {
        Vehicle v = myVehicle();
        if (v.valid()) VEHICLE::SET_VEHICLE_CHEAT_POWER_INCREASE(v, kPower[S.power]);
    }
    tickWaypointTeleport();

    // Every 500 ms: the game's scripts set these back now and then.
    if (now - g_lastSlow < 500) return;
    g_lastSlow = now;
    if (S.god) {
        ENTITY::SET_ENTITY_INVINCIBLE(p, TRUE);
        ENTITY::SET_ENTITY_CAN_BE_DAMAGED(p, FALSE);
    }
    if (S.neverWanted) PLAYER::SET_MAX_WANTED_LEVEL(0);
    if (S.policeIgnore) PLAYER::SET_POLICE_IGNORE_PLAYER(p, TRUE);
    if (S.everyoneIgnore) PLAYER::SET_EVERYONE_IGNORE_PLAYER(p, TRUE);
    if (S.noRagdoll) PED::SET_PED_CAN_RAGDOLL(p, FALSE);
    if (S.invisible) ENTITY::SET_ENTITY_VISIBLE(p, FALSE);
    if (S.stamina) PED::_RESTORE_PED_STAMINA(p, 100.f);
    if (S.freeze) ENTITY::FREEZE_ENTITY_POSITION(p, TRUE);
    if (S.infAmmo) WEAPON::SET_PED_INFINITE_AMMO_CLIP(p, TRUE);
    if (S.seatbelt) PED::SET_PED_CAN_BE_KNOCKED_OFF_VEHICLE(p, 1);
    Vehicle v = myVehicle();
    if (v.valid()) {
        if (S.vehGod) {
            ENTITY::SET_ENTITY_INVINCIBLE(v, TRUE);
            VEHICLE::SET_VEHICLE_CAN_BE_VISIBLY_DAMAGED(v, FALSE);
            VEHICLE::SET_VEHICLE_TYRES_CAN_BURST(v, FALSE);
        }
        if (S.vehAutoRepair) repairVehicle();
        if (S.vehInvisible) ENTITY::SET_ENTITY_VISIBLE(v, FALSE);
    }
    if (S.clockSync) {
        SYSTEMTIME t;
        GetLocalTime(&t);
        CLOCK::SET_CLOCK_TIME(t.wHour, t.wMinute, t.wSecond, FALSE);
    }
    if (S.holdWeather) setWeather(S.weather);
    if (S.noCops) PED::SET_CREATE_RANDOM_COPS(FALSE);
    if (S.noTrains) VEHICLE::SET_RANDOM_TRAINS(FALSE);
    if (S.noBoats) VEHICLE::SET_RANDOM_BOATS(FALSE);
}

// ---------------------------------------------------------------------------
// Menu model
// ---------------------------------------------------------------------------
struct Item {
    std::string label;
    bool* flag = nullptr;                   // toggle
    std::function<void(bool)> onToggle;     // called when a toggle changes
    int* value = nullptr;                   // choice: index into options
    std::vector<std::string> options;
    std::function<void(int)> onChoice;      // called when the choice changes
    std::function<void()> action;           // select
    int page = -1;                          // select opens this page
    uint64_t model = 0;                     // a spawn list entry: its model key (for favourites)
};

struct Page {
    std::string title;
    std::vector<Item> items;
};

std::vector<Page> g_pages;
std::vector<int> g_stack{0};
std::vector<int> g_cursor;
bool g_open;
bool g_rebuildAll;     // the language changed: every page is built again at the next input pass
bool g_offersDirty;    // the Story page's missions on offer: the flow is asked again then
bool g_queryChanged;   // the search text changed: the cursor goes to the first result
std::string g_query;   // the spawn search text
HMODULE g_module;

// Builders translate their label; a label that is not in the table (a model name, a number) stays as it is.
Item action(const std::string& l, std::function<void()> f) { Item i; i.label = tr(l.c_str()); i.action = std::move(f); return i; }
Item toggle(const std::string& l, bool* b, std::function<void(bool)> f = nullptr) {
    Item i; i.label = tr(l.c_str()); i.flag = b; i.onToggle = std::move(f); return i;
}
Item choice(const std::string& l, int* v, std::vector<std::string> o, std::function<void(int)> f = nullptr) {
    Item i; i.label = tr(l.c_str()); i.value = v; i.options = std::move(o); i.onChoice = std::move(f); return i;
}
Item link(const std::string& l, int page) { Item i; i.label = tr(l.c_str()); i.page = page; return i; }
Item info(const std::string& l) { Item i; i.label = tr(l.c_str()); return i; }  // a line to read: select does nothing
Item spawnItem(const SpawnModel* m, int kind) {
    Item i; i.label = m->name; i.model = m->key; i.action = [m, kind] { spawnModel(kind, *m); }; return i;
}

std::vector<std::string> names(const char* const* a, size_t n) {
    std::vector<std::string> o;
    for (size_t k = 0; k < n; k++) o.push_back(tr(a[k]));
    return o;
}
template <size_t N> std::vector<std::string> floats(const float (&a)[N], const char* fmt) {
    std::vector<std::string> o;
    for (float f : a) { char b[16]; snprintf(b, sizeof(b), fmt, f); o.push_back(b); }
    return o;
}

enum { MAIN, PLAYER_P, WEAPONS_P, VEHICLE_P, TELEPORT_P, TIME_P, WEATHER_P, WORLD_P, MISC_P, SPAWN_P, LOOKS_P,
       SEARCH_P, FAV_P, RECENT_P, GARAGE_P, FORGET_P, STORY_P, OFFER_P, ARM_P, kFixedPages };

int addPage(Page p) {
    g_pages.push_back(std::move(p));
    return static_cast<int>(g_pages.size()) - 1;
}

// One page per spawn group, one per shelf linking to them.
int shelfPage(const SpawnShelf& s, int kind) {
    Page shelf{s.title, {}};
    for (int g = 0; g < s.count; g++) {
        Page group{s.groups[g].title, {}};
        for (int i = 0; i < s.groups[g].count; i++) group.items.push_back(spawnItem(&s.groups[g].models[i], kind));
        shelf.items.push_back(link(s.groups[g].title, addPage(std::move(group))));
    }
    return addPage(std::move(shelf));
}

// ---------------------------------------------------------------------------
// Pages built again while the menu runs: search, favourites, recent, garage, story
// ---------------------------------------------------------------------------
constexpr int kMaxResults = 200;

void buildSearch() {
    Page& p = g_pages[SEARCH_P];
    p.title = tr("Search");
    p.items.clear();
    p.items.push_back(info(trf("Type a name: %s_", g_query.c_str())));
    if (g_query.empty()) {
        p.items.push_back(info("Letters, digits and - (for _); Backspace deletes"));
        return;
    }
    int found = 0;
    forEachModel([&](const SpawnModel& m, int kind) {
        if (vm::matchesQuery(m.name, g_query) && found++ < kMaxResults) p.items.push_back(spawnItem(&m, kind));
    });
    if (!found) p.items.push_back(info("Nothing found"));
    else if (found > kMaxResults) p.items.push_back(info(trf("%d more: type more of the name", found - kMaxResults)));
}

void buildKeyPage(int page, const char* title, const std::vector<uint64_t>& keys, const char* empty) {
    Page& p = g_pages[page];
    p.title = tr(title);
    p.items.clear();
    for (uint64_t k : keys) {
        int kind = 0;
        if (const SpawnModel* m = findByKey(k, &kind)) p.items.push_back(spawnItem(m, kind));
    }
    if (p.items.empty()) p.items.push_back(info(empty));
}

std::string garageLabel(const GarageCar& c) {
    int kind = 0, looks = 0;
    const SpawnModel* m = findByKey(c.key, &kind);
    for (int l : c.look) looks += l >= 0;
    return trf("%s (%d looks)", m ? m->name : vm::hex64(c.key).c_str(), looks);
}

void buildGarage() {
    Page& p = g_pages[GARAGE_P];
    p.title = tr("Garage (saved vehicles)");
    p.items.clear();
    p.items.push_back(action("Save this vehicle (with the looks set here)", [] { saveVehicle(); g_dirtyPages = true; }));
    for (size_t i = 0; i < g_garage.size(); i++)
        p.items.push_back(action(garageLabel(g_garage[i]), [i] { if (i < g_garage.size()) spawnSaved(g_garage[i]); }));
    if (!g_garage.empty()) p.items.push_back(link("Forget a saved vehicle", FORGET_P));
    Page& f = g_pages[FORGET_P];
    f.title = tr("Forget a saved vehicle");
    f.items.clear();
    for (size_t i = 0; i < g_garage.size(); i++)
        f.items.push_back(action(garageLabel(g_garage[i]), [i] {
            if (i >= g_garage.size()) return;
            g_garage.erase(g_garage.begin() + static_cast<ptrdiff_t>(i));
            notify("Forgotten");
            g_dirtyPages = true;
        }));
    if (f.items.empty()) f.items.push_back(info("The garage is empty"));
}

constexpr uint32_t kStoryBuild = 1794606036;  // the build the flow commands know (1.0.2.1)

std::string flowText(const char* line, bool* ok = nullptr) {
    static char out[65536];
    int r = flowRun(line, out, sizeof(out));
    if (ok) *ok = r != 0;
    return out;
}

// The flow's answer, as the console prints it (English): its first lines as notifications, all of it in the log.
void notifyLines(const std::string& text, int max) {
    size_t at = 0;
    for (int n = 0; at < text.size(); n++) {
        size_t nl = text.find('\n', at);
        std::string line = text.substr(at, nl == std::string::npos ? std::string::npos : nl - at);
        at = nl == std::string::npos ? text.size() : nl + 1;
        if (n < max) notifyText(line, line);
        else logLine(("ViceMenu: " + line).c_str());
    }
}

void flowNode(const char* verb, uint32_t node, int lines) {
    char l[40];
    snprintf(l, sizeof(l), "%s 0x%08X", verb, node);
    notifyLines(flowText(l), lines);
}

void buildStory() {
    Page& p = g_pages[STORY_P];
    p.title = tr("Story");
    p.items.clear();
    Page& a = g_pages[ARM_P];
    a.title = tr("Arm a mission that starts by itself");
    a.items.clear();
    if (getGameVersion() != kStoryBuild) {
        p.items.push_back(info("The story tools know game build 1.0.2.1 only"));
        a.items.push_back(info("The story tools know game build 1.0.2.1 only"));
        return;
    }
    p.items.push_back(action("Flow status", [] { notifyLines(flowText(""), 3); }));
    p.items.push_back(action("Missions on offer: pass one", [] { g_offersDirty = true; g_stack.push_back(OFFER_P); }));
    p.items.push_back(link("Arm a mission that starts by itself", ARM_P));
    p.items.push_back(action("Show armed missions", [] { notifyLines(flowText("arm"), 3); }));
    p.items.push_back(action("Clear armed missions", [] { notifyLines(flowText("arm clear"), 1); }));
    p.items.push_back(info("Save first: a pass can't be undone"));
    p.items.push_back(info("Pass only missions on offer, never one in progress"));
    for (const StoryMission& m : kStory)
        if (m.selfStart)
            a.items.push_back(action(trf("Chapter %d: %s", m.chapter, m.title), [&m] { flowNode("arm", m.node, 2); }));
}

// Missions whose node is active now, from `flow active`, to pass with `flow pass` (an idle offer only).
void buildOffers() {
    Page& p = g_pages[OFFER_P];
    p.title = tr("Missions on offer");
    p.items.clear();
    bool ok = false;
    std::string out = flowText("active 5000", &ok);
    std::set<uint32_t> active;
    for (size_t at = out.find("0x"); at != std::string::npos; at = out.find("0x", at + 2))
        active.insert(static_cast<uint32_t>(strtoul(out.substr(at + 2, 8).c_str(), nullptr, 16)));
    for (const StoryMission& m : kStory)
        if (active.count(m.node))
            p.items.push_back(action(trf("Pass: %s (chapter %d)", m.title, m.chapter), [&m] {
                flowNode("pass", m.node, 3);
                g_offersDirty = true;
            }));
    if (p.items.empty()) p.items.push_back(info(ok ? "No named mission is on offer" : "The flow did not answer (ViceHook.log says why)"));
}

void buildDynamic() {
    buildSearch();
    buildKeyPage(FAV_P, "Favourites", g_favs, "No favourites yet: Num * or Y on a spawn list entry adds one");
    buildKeyPage(RECENT_P, "Recently spawned", g_recent, "Nothing spawned yet");
    buildGarage();
}

void clampCursors() {
    g_cursor.resize(g_pages.size(), 0);
    for (size_t p = 0; p < g_pages.size(); p++)
        g_cursor[p] = std::max(0, std::min(g_cursor[p], static_cast<int>(g_pages[p].items.size()) - 1));
}

void startUpdateCheck();

void build() {
    g_pages.assign(kFixedPages, Page{});
    g_pages[MAIN] = {tr("ViceMenu"), {link("Player", PLAYER_P), link("Weapons", WEAPONS_P), link("Vehicle", VEHICLE_P),
                                  link("Spawn", SPAWN_P), link("Story", STORY_P), link("Teleport", TELEPORT_P), link("Time", TIME_P),
                                  link("Weather", WEATHER_P), link("World", WORLD_P), link("Misc", MISC_P)}};
    g_pages[PLAYER_P] = {tr("Player"), {
        toggle("God mode", &S.god, [](bool on) {
            if (!on) { ENTITY::SET_ENTITY_INVINCIBLE(me(), FALSE); ENTITY::SET_ENTITY_CAN_BE_DAMAGED(me(), TRUE); }
        }),
        action("Heal and restore vitals", [] { heal(); notify("Healed"); }),
        toggle("Never wanted", &S.neverWanted, [](bool on) {
            if (on) { S.savedWanted = PLAYER::GET_MAX_WANTED_LEVEL(); PLAYER::SET_MAX_WANTED_LEVEL(0); clearWanted(); }
            else {
                PLAYER::_SET_DISABLE_PLAYER_WANTED_LEVEL(me(), FALSE);
                PLAYER::SET_MAX_WANTED_LEVEL(S.savedWanted > 0 ? S.savedWanted : 5);
            }
        }),
        action("Clear wanted level", [] { clearWanted(); notify("Wanted level cleared"); }),
        choice("Wanted level to set", &S.wanted, {"0", "1", "2", "3", "4", "5"}),
        action("Set wanted level", [] {
            setWanted(S.wanted);
            notifyf("Wanted level %d", PLAYER::GET_PLAYER_WANTED_LEVEL(me()));
        }),
        toggle("Police ignore you", &S.policeIgnore, [](bool on) { if (!on) PLAYER::SET_POLICE_IGNORE_PLAYER(me(), FALSE); }),
        toggle("Everyone ignores you", &S.everyoneIgnore, [](bool on) { if (!on) PLAYER::SET_EVERYONE_IGNORE_PLAYER(me(), FALSE); }),
        toggle("No ragdoll", &S.noRagdoll, [](bool on) { if (!on) PED::SET_PED_CAN_RAGDOLL(me(), TRUE); }),
        toggle("Invisible", &S.invisible, [](bool on) { if (!on) ENTITY::SET_ENTITY_VISIBLE(me(), TRUE); }),
        toggle("Unlimited stamina", &S.stamina),
        toggle("Fast run", &S.fastRun, [](bool on) { if (!on) PED::SET_PED_MOVE_RATE_OVERRIDE(me(), 1.0f); }),
        choice("Run speed", &S.runRate, floats(kRates, "x%.2f")),
        toggle("Freeze in place", &S.freeze, [](bool on) { if (!on) ENTITY::FREEZE_ENTITY_POSITION(me(), FALSE); }),
        toggle("Super jump", &S.superJump),
        action("Launch up", [] { launch(me(), 0.f, 25.f); }),
        action("Bring the other character here", [] { bringOtherCharacter(); }),
        action("Show cash", [] { notifyf("Cash: $%lld", static_cast<long long>(cashBalance())); }),
        action("Add cash (story cheat, +$250,000)", [] {
            int64_t before = cashBalance();
            if (!addStoryCash()) return notify("The cash cheat did not run (ViceHook.log says why)");
            for (int i = 0; i < 40 && cashBalance() == before; i++) WAIT(50);  // it lands a few frames later
            notifyf("Cash: $%lld -> $%lld", static_cast<long long>(before), static_cast<long long>(cashBalance()));
        }),
    }};
    g_pages[WEAPONS_P] = {tr("Weapons"), {
        toggle("Explosive bullets (aimed target)", &S.explosiveAmmo),
        toggle("One-shot kills (aimed target)", &S.oneShot),
        toggle("Infinite ammo (no reload)", &S.infAmmo, [](bool on) { if (!on) WEAPON::SET_PED_INFINITE_AMMO_CLIP(me(), FALSE); }),
        choice("Weapon set", &g_loadout, names(kLoadoutNames, 4)),
        action("Give weapon set", [] {
            WEAPON::_GIVE_WEAPON_COLLECTION_TO_PED(me(), joaat(kLoadouts[g_loadout]), joaat("loadout"));
            notifyf("Gave the %s set", tr(kLoadoutNames[g_loadout]));
        }),
    }};
    {
        Page give{tr("Give one weapon"), {}};
        for (auto& g : kWeapons) {
            Page group{tr(g.title), {}};
            for (int i = 0; i < g.count; i++) {
                const GiveWeapon* w = &g.weapons[i];
                group.items.push_back(action(w->name, [w] {
                    if (giveWeapon(me(), w->key)) notifyf("Gave %s", w->name);
                    else notifyf("The game refused %s (ViceHook.log says why)", w->name);
                }));
            }
            give.items.push_back(link(g.title, addPage(std::move(group))));
        }
        g_pages[WEAPONS_P].items.push_back(link("Give one weapon", addPage(std::move(give))));
    }
    g_pages[VEHICLE_P] = {tr("Vehicle"), {
        link("Looks", LOOKS_P),
        link("Garage (saved vehicles)", GARAGE_P),
        action("Repair and clean", [] { repairVehicle(); if (myVehicle().valid()) notify("Vehicle repaired"); }),
        toggle("Indestructible", &S.vehGod, [](bool on) {
            Vehicle v = myVehicle();
            if (!on && v.valid()) {
                ENTITY::SET_ENTITY_INVINCIBLE(v, FALSE);
                VEHICLE::SET_VEHICLE_CAN_BE_VISIBLY_DAMAGED(v, TRUE);
                VEHICLE::SET_VEHICLE_TYRES_CAN_BURST(v, TRUE);
            }
        }),
        toggle("Auto repair", &S.vehAutoRepair),
        choice("Engine power", &S.power, floats(kPower, "x%.0f"), [](int i) {
            Vehicle v = myVehicle();
            if (i == 0 && v.valid()) VEHICLE::SET_VEHICLE_CHEAT_POWER_INCREASE(v, 1.0f);
        }),
        action("Speed boost", [] { boost(15.f); }),
        action("Jump", [] {
            Vehicle v = myVehicle();
            if (v.valid()) launch(v, ENTITY::GET_ENTITY_SPEED(v), 9.f);
        }),
        action("Fix tyres", [] { fixTyres(); }),
        action("Open all doors", [] { vehicleDoors(true); }),
        action("Close all doors", [] { vehicleDoors(false); }),
        action("Lock doors", [] {
            Vehicle v = myVehicle();
            if (v.valid()) { VEHICLE::SET_VEHICLE_DOORS_LOCKED(v, 2); notify("Doors locked"); }
        }),
        action("Unlock doors", [] {
            Vehicle v = myVehicle();
            if (v.valid()) { VEHICLE::SET_VEHICLE_DOORS_LOCKED(v, 1); notify("Doors unlocked"); }
        }),
        action("Lights on", [] { Vehicle v = myVehicle(); if (v.valid()) VEHICLE::SET_VEHICLE_LIGHTS(v, 3); }),
        action("Lights normal", [] { Vehicle v = myVehicle(); if (v.valid()) VEHICLE::SET_VEHICLE_LIGHTS(v, 0); }),
        action("Stop", [] { boost(0.f); }),
        action("Flip upright", [] { flipVehicle(); }),
        action("Engine on", [] {
            Vehicle v = myVehicle();
            if (v.valid()) VEHICLE::SET_VEHICLE_ENGINE_ON(v, TRUE, TRUE, FALSE);
        }),
        toggle("Seatbelt (never fall off)", &S.seatbelt, [](bool on) { if (!on) PED::SET_PED_CAN_BE_KNOCKED_OFF_VEHICLE(me(), 0); }),
        toggle("Invisible vehicle", &S.vehInvisible, [](bool on) {
            Vehicle v = myVehicle();
            if (!on && v.valid()) ENTITY::SET_ENTITY_VISIBLE(v, TRUE);
        }),
        action("Explode", [] {
            Vehicle v = myVehicle();
            if (v.valid()) VEHICLE::EXPLODE_VEHICLE(v, TRUE, FALSE, Entity{});
        }),
    }};
    g_pages[TELEPORT_P] = {tr("Teleport"), {
        action("To map waypoint", [] { startWaypointTeleport(); }),
        action("Into the nearest vehicle", [] { enterNearestVehicle(); }),
        action("To the other character", [] { goToOtherCharacter(); }),
        action("Forward 5 m", [] { step(5, 0); }),
        action("Up 5 m", [] { step(0, 5); }),
        action("Down 5 m", [] { step(0, -5); }),
        toggle("No-clip (W/S, Space/Ctrl, Shift)", &S.noclip, [](bool on) { if (!on) stopNoclip(); }),
    }};
    for (int i = 0; i < 3; i++) {
        g_pages[TELEPORT_P].items.push_back(action(trf("Save position %d", i + 1), [i] {
            g_slots[i] = ENTITY::GET_ENTITY_COORDS(mover(), FALSE);
            g_slotSet[i] = true;
            notifyf("Saved position %d", i + 1);
        }));
        g_pages[TELEPORT_P].items.push_back(action(trf("Go to position %d", i + 1), [i] {
            if (!g_slotSet[i]) return notifyf("Position %d is empty", i + 1);
            teleport(mover(), g_slots[i]);
        }));
    }
    g_pages[TIME_P] = {tr("Time"), {
        action("Hour +1", [] { addHours(1); }),
        action("Hour -1", [] { addHours(-1); }),
        action("Morning (07:00)", [] { CLOCK::SET_CLOCK_TIME(7, 0, 0, FALSE); }),
        action("Noon (12:00)", [] { CLOCK::SET_CLOCK_TIME(12, 0, 0, FALSE); }),
        action("Evening (19:00)", [] { CLOCK::SET_CLOCK_TIME(19, 0, 0, FALSE); }),
        action("Midnight (00:00)", [] { CLOCK::SET_CLOCK_TIME(0, 0, 0, FALSE); }),
        toggle("Freeze clock", &S.clockFrozen, [](bool on) { CLOCK::PAUSE_CLOCK(on ? TRUE : FALSE, FALSE); }),
        toggle("Follow PC clock", &S.clockSync),
        choice("Game speed", &S.timeScale, floats(kScales, "x%.2f"), [](int i) { if (i == 0) MISC::SET_TIME_SCALE(1.0f); }),
    }};
    g_pages[WEATHER_P] = {tr("Weather"), {
        choice("Weather", &S.weather, names(kWeatherNames, 11)),
        action("Apply", [] { setWeather(S.weather); notifyf("Weather: %s", tr(kWeatherNames[S.weather])); }),
        toggle("Keep this weather", &S.holdWeather),
        action("Back to normal weather", [] { S.holdWeather = false; MISC::CLEAR_WEATHER_TYPE_PERSIST(); }),
        choice("Rain", &g_rain, floats(kRain, "%.2f"), [](int i) { MISC::SET_RAIN(kRain[i]); }),
        choice("Wind speed", &g_wind, floats(kWind, "%.0f m/s"), [](int i) { MISC::SET_WIND_SPEED(kWind[i]); }),
    }};
    g_pages[WORLD_P] = {tr("World"), {
        choice("Traffic", &S.traffic, floats(kDensity, "x%.2f")),
        choice("Pedestrians", &S.peds, floats(kDensity, "x%.2f")),
        toggle("No random police", &S.noCops, [](bool on) { if (!on) PED::SET_CREATE_RANDOM_COPS(TRUE); }),
        toggle("No random trains", &S.noTrains, [](bool on) { if (!on) VEHICLE::SET_RANDOM_TRAINS(TRUE); }),
        toggle("No random boats", &S.noBoats, [](bool on) { if (!on) VEHICLE::SET_RANDOM_BOATS(TRUE); }),
        toggle("Pedestrians flee", &S.fleePeds),
        choice("Gravity", &S.gravity, names(kGravity, 4), [](int i) { MISC::SET_GRAVITY_LEVEL(i); }),
        action("Clear the area (50 m)", [] { MISC::CLEAR_AREA(ENTITY::GET_ENTITY_COORDS(me(), FALSE), 50.f, 0); }),
        action("Explosion ahead", [] {
            Vector3 p = ENTITY::GET_OFFSET_FROM_ENTITY_IN_WORLD_COORDS(me(), vec(0, 12, 0));
            FIRE::ADD_EXPLOSION(p, 2, 1.0f, TRUE, FALSE, 1.0f);
        }),
    }};
    g_pages[MISC_P] = {tr("Misc"), {
        toggle("Show position", &S.showCoords),
        toggle("Speedometer", &S.showSpeed),
        action("Clear screen effects", [] { GRAPHICS::CLEAR_TIMECYCLE_MODIFIER(); }),
        action("Next radio track", [] { AUDIO::SKIP_RADIO_FORWARD(); }),
        action("Stop camera shake", [] { CAM::STOP_GAMEPLAY_CAM_SHAKING(TRUE); }),
        action("Log position", [] {
            Vector3 p = ENTITY::GET_ENTITY_COORDS(mover(), FALSE);
            notifyf("Position %.2f %.2f %.2f", p.x, p.y, p.z);
        }),
        choice("Language", &g_langChoice, {tr("Automatic"), "English", "中文 (简体)"}, [](int) { g_rebuildAll = true; }),
        toggle("Check for a new version at start", &g_checkUpdates, [](bool on) { if (on) startUpdateCheck(); }),
    }};
    g_pages[SPAWN_P] = {tr("Spawn"), {
        action("Search", [] { g_query.clear(); g_dirtyPages = true; g_stack.push_back(SEARCH_P); }),
        link("Favourites", FAV_P),
        link("Recently spawned", RECENT_P),
        toggle("Put me in spawned vehicles", &S.enterSpawned),
        link("Vehicles", shelfPage(kVehicles, SPAWN_VEHICLE)),
        link("Peds", shelfPage(kPeds, SPAWN_PED)),
    }};
    {
        Page props{tr("Props"), {}};
        for (auto& s : kProps) props.items.push_back(link(s.title, shelfPage(s, SPAWN_OBJECT)));
        g_pages[SPAWN_P].items.push_back(link("Props", addPage(std::move(props))));
    }
    for (int i = 0; i < static_cast<int>(std::size(kLooks)); i++) {
        std::vector<std::string> o;
        for (int k = 1; k <= kLooks[i].count; k++)   // the colour's name where the game's data gives one, else its number
            o.push_back(kLooks[i].names && kLooks[i].names[k - 1] ? kLooks[i].names[k - 1] : std::to_string(k));
        g_pages[LOOKS_P].items.push_back(choice(kLooks[i].title, &S.look[i], o, [i](int k) { applyLook(i, k); }));
    }
    g_pages[LOOKS_P].title = tr("Looks");
    if (!g_pages[OFFER_P].items.size()) g_pages[OFFER_P] = {tr("Missions on offer"), {info("Open it from the Story page")}};
    buildStory();
    buildDynamic();
    g_cursor.assign(g_pages.size(), 0);
}

// The language changed: build every page again, keeping where the menu is.
void rebuildAll() {
    std::vector<int> stack = g_stack, cursor = g_cursor;
    pickLanguage();
    build();
    if (cursor.size() == g_cursor.size()) g_cursor = cursor;
    g_stack = stack;
    clampCursors();
}

// ---------------------------------------------------------------------------
// ViceMenu.ini beside the .asi: read at start, written (temp file, then renamed) within 2 s of a change
// ---------------------------------------------------------------------------
std::wstring besideMe(const wchar_t* file) {
    wchar_t path[MAX_PATH];
    GetModuleFileNameW(g_module, path, MAX_PATH);  // ViceHook reports the mods folder, not its temp copy
    std::wstring p = path;
    return p.substr(0, p.find_last_of(L"\\/")) + L"\\" + file;
}

struct Saved { const char* key; bool* b; int* i; int n; };
std::vector<Saved> savedFields() {  // freeze and no-clip always start off
    return {
        {"god", &S.god}, {"neverWanted", &S.neverWanted}, {"policeIgnore", &S.policeIgnore},
        {"everyoneIgnore", &S.everyoneIgnore}, {"noRagdoll", &S.noRagdoll}, {"invisible", &S.invisible},
        {"stamina", &S.stamina}, {"fastRun", &S.fastRun}, {"runRate", nullptr, &S.runRate, int(std::size(kRates))},
        {"superJump", &S.superJump}, {"wanted", nullptr, &S.wanted, 6},
        {"explosiveAmmo", &S.explosiveAmmo}, {"oneShot", &S.oneShot}, {"infAmmo", &S.infAmmo},
        {"weaponSet", nullptr, &g_loadout, int(std::size(kLoadouts))},
        {"vehGod", &S.vehGod}, {"vehAutoRepair", &S.vehAutoRepair}, {"power", nullptr, &S.power, int(std::size(kPower))},
        {"seatbelt", &S.seatbelt}, {"vehInvisible", &S.vehInvisible}, {"enterSpawned", &S.enterSpawned},
        {"clockFrozen", &S.clockFrozen}, {"clockSync", &S.clockSync}, {"timeScale", nullptr, &S.timeScale, int(std::size(kScales))},
        {"weather", nullptr, &S.weather, int(std::size(kWeathers))}, {"holdWeather", &S.holdWeather},
        {"rain", nullptr, &g_rain, int(std::size(kRain))}, {"wind", nullptr, &g_wind, int(std::size(kWind))},
        {"traffic", nullptr, &S.traffic, int(std::size(kDensity))}, {"peds", nullptr, &S.peds, int(std::size(kDensity))},
        {"noCops", &S.noCops}, {"noTrains", &S.noTrains}, {"noBoats", &S.noBoats}, {"fleePeds", &S.fleePeds},
        {"gravity", nullptr, &S.gravity, int(std::size(kGravity))},
        {"showCoords", &S.showCoords}, {"showSpeed", &S.showSpeed},
    };
}
const char* const kLangIni[] = {"auto", "en", "zh-CN"};

std::string joinKeys(const std::vector<uint64_t>& keys) {
    std::string s;
    for (uint64_t k : keys) s += (s.empty() ? "" : ",") + vm::hex64(k);
    return s;
}

std::string settingsText() {
    vm::Ini ini;
    ini.set("menu", "language", kLangIni[g_langChoice]);
    ini.set("menu", "checkUpdates", g_checkUpdates ? "1" : "0");
    for (auto& f : savedFields()) ini.set("menu", f.key, f.b ? (*f.b ? "1" : "0") : std::to_string(*f.i));
    for (int i = 0; i < 3; i++)
        if (g_slotSet[i]) {
            char b[96];
            snprintf(b, sizeof(b), "%.3f %.3f %.3f", g_slots[i].x, g_slots[i].y, g_slots[i].z);
            ini.set("positions", "p" + std::to_string(i + 1), b);
        }
    for (int k = K_OPEN; k < K_COUNT; k++) ini.set("keys", kKeyIni[k], vm::vkName(g_keys[k]));
    ini.set("spawn", "favourites", joinKeys(g_favs));
    ini.set("spawn", "recent", joinKeys(g_recent));
    for (size_t i = 0; i < g_garage.size(); i++) {
        std::string v = vm::hex64(g_garage[i].key);
        for (int l : g_garage[i].look) v += " " + std::to_string(l);
        ini.set("garage", "car" + std::to_string(i + 1), v);
    }
    return "; ViceMenu's settings, written by ViceMenu (README: \"Settings\"). A line it can't read keeps its default.\n" +
           ini.text();
}

std::string g_lastSaved;  // what the file holds now
int g_iniBad;             // values in it ViceMenu could not read

void loadSettings() {
    std::string text;
    if (FILE* f = _wfopen(besideMe(L"ViceMenu.ini").c_str(), L"rb")) {
        char b[4096];
        for (size_t n; (n = fread(b, 1, sizeof(b), f)) > 0 && text.size() < (1u << 20);) text.append(b, n);
        fclose(f);
    } else {
        return;  // first start: every default
    }
    g_lastSaved = text;
    vm::Ini ini = vm::Ini::parse(text);
    int bad = ini.bad;
    auto badIf = [&](const std::string* v, bool ok) { if (v && !ok) bad++; };
    if (const std::string* v = ini.get("menu", "language")) {
        int found = -1;
        for (int i = 0; i < 3; i++)
            if (_stricmp(v->c_str(), kLangIni[i]) == 0) found = i;
        badIf(v, found >= 0);
        if (found >= 0) g_langChoice = found;
    }
    const std::string* up = ini.get("menu", "checkUpdates");
    g_checkUpdates = vm::boolOr(up, false);
    badIf(up, vm::boolOr(up, true) == vm::boolOr(up, false));
    for (auto& f : savedFields()) {
        const std::string* v = ini.get("menu", f.key);
        if (f.b) {
            badIf(v, vm::boolOr(v, true) == vm::boolOr(v, false));
            *f.b = vm::boolOr(v, *f.b);
        } else {
            badIf(v, vm::choiceOr(v, f.n, -1) >= 0);
            *f.i = vm::choiceOr(v, f.n, *f.i);
        }
    }
    for (int i = 0; i < 3; i++) {
        const std::string* v = ini.get("positions", "p" + std::to_string(i + 1));
        Vector3 p{};
        bool ok = v && sscanf(v->c_str(), "%f %f %f", &p.x, &p.y, &p.z) == 3 && std::isfinite(p.x) &&
                  std::isfinite(p.y) && std::isfinite(p.z);
        badIf(v, ok);
        if (ok) g_slots[i] = p, g_slotSet[i] = true;
    }
    for (int k = K_OPEN; k < K_COUNT; k++) {
        const std::string* v = ini.get("keys", kKeyIni[k]);
        int vk = v ? vm::vkFromName(*v) : 0;
        badIf(v, vk != 0);
        if (vk) g_keys[k] = vk;
    }
    g_favs = vm::keyList(ini.get("spawn", "favourites"), kMaxFavs);
    g_recent = vm::keyList(ini.get("spawn", "recent"), kMaxRecent);
    for (size_t i = 1; i <= kMaxGarage; i++) {
        const std::string* v = ini.get("garage", "car" + std::to_string(i));
        if (!v) continue;
        GarageCar c{};
        size_t sp = v->find(' ');
        bool ok = vm::parseU64(v->substr(0, sp), &c.key);
        std::string rest = sp == std::string::npos ? "" : v->substr(sp + 1);
        for (int s = 0, at = 0; s < kLookSlots; s++) {  // a missing or bad look is "not set"
            int n = 0, used = 0;
            c.look[s] = -1;
            if (sscanf(rest.c_str() + at, "%d%n", &n, &used) == 1) {
                at += used;
                if (n >= 0 && n < kLooks[s].count) c.look[s] = n;
            }
        }
        badIf(v, ok);
        if (ok) g_garage.push_back(c);
    }
    g_iniBad = bad;
}

ULONGLONG g_nextSave;
bool g_saveFailed;

void saveSettings(bool now) {
    if (!now && GetTickCount64() < g_nextSave) return;
    g_nextSave = GetTickCount64() + 2000;
    std::string t = settingsText();
    if (t == g_lastSaved) return;
    std::wstring path = besideMe(L"ViceMenu.ini"), tmp = path + L".tmp";
    FILE* f = _wfopen(tmp.c_str(), L"wb");
    bool ok = f && fwrite(t.data(), 1, t.size(), f) == t.size();
    if (f) ok = fclose(f) == 0 && ok;
    if (ok && MoveFileExW(tmp.c_str(), path.c_str(), MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH)) {
        g_lastSaved = t;
        return;
    }
    DeleteFileW(tmp.c_str());
    g_lastSaved = t;  // don't try again on every pass; the next change tries again
    if (!g_saveFailed) logLine("ViceMenu: ViceMenu.ini could not be written (Windows error); settings are not kept");
    g_saveFailed = true;
}

// Restored toggles and choices that act when set (clock freeze, gravity, rain, wind, ...): once the player exists.
void applyRestored() {
    for (int pg : {PLAYER_P, WEAPONS_P, VEHICLE_P, TELEPORT_P, TIME_P, WEATHER_P, WORLD_P})
        for (auto& it : g_pages[pg].items) {
            if (it.flag && *it.flag && it.onToggle) it.onToggle(true);
            if (it.value && *it.value && it.onChoice) it.onChoice(*it.value);
        }
}

// ---------------------------------------------------------------------------
// Update check: off unless turned on; then one HTTPS request per launch to GitHub's latest-release API (no data
// sent but the request itself and the User-Agent "ViceHook"). shortcut: a hot reload while the request runs would
// unload this code under the thread; the 5 s timeouts keep that window short.
// ---------------------------------------------------------------------------
std::atomic<int> g_latest{0};  // 0 not known yet, -1 no answer, else 0xMMmmpp
bool g_updateStarted, g_updateShown;

DWORD WINAPI updateThread(void*) {
    int version = -1;
    std::string body;
    HINTERNET s = WinHttpOpen(L"ViceHook", WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY, WINHTTP_NO_PROXY_NAME, WINHTTP_NO_PROXY_BYPASS, 0);
    if (s) WinHttpSetTimeouts(s, 5000, 5000, 5000, 5000);
    HINTERNET c = s ? WinHttpConnect(s, L"api.github.com", INTERNET_DEFAULT_HTTPS_PORT, 0) : nullptr;
    HINTERNET r = c ? WinHttpOpenRequest(c, L"GET", L"/repos/0x000NULL/vicehook/releases/latest", nullptr,
                                         WINHTTP_NO_REFERER, WINHTTP_DEFAULT_ACCEPT_TYPES, WINHTTP_FLAG_SECURE)
                    : nullptr;
    if (r && WinHttpSendRequest(r, L"Accept: application/vnd.github+json\r\n", static_cast<DWORD>(-1), nullptr, 0, 0, 0) &&
        WinHttpReceiveResponse(r, nullptr)) {
        char b[4096];
        DWORD n = 0;
        while (body.size() < (256u << 10) && WinHttpReadData(r, b, sizeof(b), &n) && n) body.append(b, n);
    }
    for (HINTERNET h : {r, c, s})
        if (h) WinHttpCloseHandle(h);
    size_t at = body.find("\"tag_name\"");
    if (at != std::string::npos) at = body.find('"', body.find(':', at));
    int a = 0, b = 0, p = 0;
    if (at != std::string::npos && sscanf(body.c_str() + at + 1, "v%d.%d.%d", &a, &b, &p) == 3) version = (a << 16) | (b << 8) | p;
    g_latest = version;
    return 0;
}

void startUpdateCheck() {
    if (g_updateStarted) return;
    g_updateStarted = true;
    logLine("ViceMenu: update check: asking GitHub for the latest ViceHook release");
    if (HANDLE t = CreateThread(nullptr, 0, updateThread, nullptr, 0, nullptr)) CloseHandle(t);
}

void tickUpdate() {
    int v = g_latest;
    if (!v || g_updateShown) return;
    g_updateShown = true;
    uint32_t mine = getHookVersion();
    if (v < 0) return logLine("ViceMenu: update check: no answer from GitHub");
    if (static_cast<uint32_t>(v) <= mine) return logLine("ViceMenu: update check: this is the latest ViceHook");
    notifyf("ViceHook %d.%d.%d is out (this is %d.%d.%d): github.com/0x000NULL/vicehook/releases", v >> 16, (v >> 8) & 0xFF,
            v & 0xFF, mine >> 16, (mine >> 8) & 0xFF, mine & 0xFF);
}

// ---------------------------------------------------------------------------
// Input
// ---------------------------------------------------------------------------
volatile LONG g_pressed[K_COUNT];
volatile LONG g_held[K_COUNT];

Key keyOf(DWORD vk) {
    for (int k = K_OPEN; k < K_COUNT; k++)
        if (g_keys[k] == static_cast<int>(vk)) return static_cast<Key>(k);
    switch (vk) {
        case VK_GAMEPAD_DPAD_UP: return K_UP;
        case VK_GAMEPAD_DPAD_DOWN: return K_DOWN;
        case VK_GAMEPAD_DPAD_LEFT: return K_LEFT;
        case VK_GAMEPAD_DPAD_RIGHT: return K_RIGHT;
        case VK_GAMEPAD_A: return K_SELECT;
        case VK_GAMEPAD_B: return K_BACK;
        case VK_GAMEPAD_Y: return K_FAV;
        default: return K_NONE;
    }
}

bool g_rbHeld;

bool searching() { return g_open && g_stack.back() == SEARCH_P; }

void onKey(DWORD vk, WORD, BYTE, BOOL, BOOL, BOOL, BOOL isUpNow) {
    if (vk == VK_GAMEPAD_RIGHT_SHOULDER) g_rbHeld = !isUpNow;
    if (searching() && !isUpNow) {  // typing into the search field
        if (vk == VK_BACK && !g_query.empty()) {
            g_query.pop_back();
            g_dirtyPages = g_queryChanged = true;
            return;
        }
        if (char c = vm::searchChar(static_cast<int>(vk))) {
            if (g_query.size() < 40) g_query += c;
            g_dirtyPages = g_queryChanged = true;
            return;
        }
    }
    Key k = keyOf(vk);
    if (k == K_RIGHT && vk == VK_GAMEPAD_DPAD_RIGHT && g_rbHeld) k = K_OPEN;  // RB + d-pad right
    if (k == K_NONE) return;
    g_held[k] = !isUpNow;
    if (!isUpNow) InterlockedIncrement(&g_pressed[k]);
}

ULONGLONG g_repeatAt[K_COUNT];
bool take(Key k) {
    if (InterlockedExchange(&g_pressed[k], 0)) {
        g_repeatAt[k] = GetTickCount64() + 350;
        return true;
    }
    // Auto-repeat for held navigation keys.
    if (g_held[k] && k >= K_UP && k <= K_RIGHT && GetTickCount64() >= g_repeatAt[k]) {
        g_repeatAt[k] = GetTickCount64() + 70;
        return true;
    }
    return false;
}

// Pages are only built again here, before any item is used: never from inside an item's own callback.
void refreshPages() {
    if (g_rebuildAll) {
        g_rebuildAll = false;
        rebuildAll();
    }
    if (g_dirtyPages) {
        g_dirtyPages = false;
        buildDynamic();
        clampCursors();
        if (g_queryChanged) g_cursor[SEARCH_P] = g_pages[SEARCH_P].items.size() > 1 ? 1 : 0;
        g_queryChanged = false;
    }
    if (g_offersDirty) {
        g_offersDirty = false;
        buildOffers();
        clampCursors();
    }
}

// LeonidaOnline patch: in a co-op game the guest opens the menu only when the host allows it.
bool partnerAllows() {
    HMODULE m = GetModuleHandleW(L"LeonidaOnline.asi");
    auto ask = m ? reinterpret_cast<BOOL (*)()>(GetProcAddress(m, "leonidaAllowsCheats")) : nullptr;
    return !ask || ask();
}

void handleInput() {
    refreshPages();
    bool allowed = partnerAllows();
    if (take(K_OPEN) && (g_open || allowed)) {
        g_open = !g_open;
        if (!g_open) saveSettings(true);
    }
    if (g_open && !allowed) {  // taken back while open
        g_open = false;
        saveSettings(true);
    }
    if (!g_open) {  // presses made while closed (the d-pad is in use by the game) don't count later
        for (auto& p : g_pressed) InterlockedExchange(&p, 0);
        return;
    }
    Page& page = g_pages[g_stack.back()];
    int& cur = g_cursor[g_stack.back()];
    int n = static_cast<int>(page.items.size());
    if (take(K_UP)) cur = (cur + n - 1) % n;
    if (take(K_DOWN)) cur = (cur + 1) % n;
    Item& it = page.items[cur];
    int dir = take(K_RIGHT) ? 1 : take(K_LEFT) ? -1 : 0;
    if (dir && it.value) {
        int m = static_cast<int>(it.options.size());
        *it.value = (*it.value + dir + m) % m;
        if (it.onChoice) it.onChoice(*it.value);
    }
    if (take(K_FAV) && it.model) {
        bool had = isFav(it.model);
        if (had) g_favs.erase(std::remove(g_favs.begin(), g_favs.end(), it.model), g_favs.end());
        else if (g_favs.size() < kMaxFavs) g_favs.push_back(it.model);
        notifyf(had ? "Removed %s from favourites" : "Added %s to favourites", it.label.c_str());
        g_dirtyPages = true;
    }
    if (take(K_SELECT)) {
        if (it.page >= 0) g_stack.push_back(it.page);
        else if (it.flag) {
            *it.flag = !*it.flag;
            if (it.onToggle) it.onToggle(*it.flag);
        } else if (it.action) it.action();
        else if (it.value && it.onChoice) it.onChoice(*it.value);
    }
    if (take(K_BACK)) {
        if (g_stack.size() > 1) g_stack.pop_back();
        else g_open = false, saveSettings(true);
    }
}

// ---------------------------------------------------------------------------
// Drawing
// ---------------------------------------------------------------------------
constexpr uint32_t kPanel = 0x0E1118E8, kRow = 0x00000000, kSel = 0xFF3E9AFF, kText = 0xF2F2F7FF,
                   kDim = 0x9AA0B4FF, kOn = 0x2EE6D6FF, kHeader = 0x1A1030F5;
constexpr float X = 0.025f, Y = 0.10f, W = 0.21f, HEAD = 0.06f, ROW = 0.032f, TS = 0.019f;
constexpr int kRows = 14;

std::string keyLabel(Key k) { return vm::vkLabel(g_keys[k]); }

// Two keys for the footer: "Num 8/2" when both are numpad keys, else "UP/DOWN".
std::string keyPair(Key a, Key b) {
    std::string x = keyLabel(a), y = keyLabel(b);
    return x.rfind("Num ", 0) == 0 && y.rfind("Num ", 0) == 0 ? x + "/" + y.substr(4) : x + "/" + y;
}

void draw() {
    Page& page = g_pages[g_stack.back()];
    int cur = g_cursor[g_stack.back()];
    int n = static_cast<int>(page.items.size());
    int first = std::max(0, std::min(cur - kRows / 2, n - kRows));
    int shown = std::min(n, kRows);

    drawRect(X, Y, W, HEAD, kHeader);
    drawRect(X, Y + HEAD - 0.004f, W, 0.004f, kSel);
    drawText("VICEMENU", X + W / 2, Y + 0.006f, 0.030f, kSel, 1);
    char count[32];
    snprintf(count, sizeof(count), "%d / %d", cur + 1, n);
    drawRect(X, Y + HEAD, W, ROW, 0x07080CF0);
    drawText(page.title.c_str(), X + 0.008f, Y + HEAD + 0.005f, TS, kOn, 0);
    drawText(count, X + W - 0.008f, Y + HEAD + 0.005f, TS, kDim, 2);

    float y = Y + HEAD + ROW;
    drawRect(X, y, W, ROW * shown, kPanel);
    for (int i = first; i < first + shown; i++, y += ROW) {
        Item& it = page.items[i];
        bool sel = i == cur;
        if (sel) drawRect(X, y, W, ROW, kSel);
        uint32_t tc = sel ? 0x0E1118FF : kText;
        drawText(it.label.c_str(), X + 0.008f, y + 0.005f, TS, tc, 0);
        std::string right;
        uint32_t rc = sel ? 0x0E1118FF : kDim;
        if (it.page >= 0) right = ">";
        else if (it.flag) { right = *it.flag ? tr("ON") : tr("OFF"); if (*it.flag && !sel) rc = kOn; }
        else if (it.value) right = "< " + it.options[*it.value] + " >";
        else if (it.model && isFav(it.model)) { right = "*"; if (!sel) rc = kOn; }
        if (!right.empty()) drawText(right.c_str(), X + W - 0.008f, y + 0.005f, TS, rc, 2);
    }
    std::vector<std::string> foot = {
        trf("%s or d-pad: move   %s: change", keyPair(K_UP, K_DOWN).c_str(), keyPair(K_LEFT, K_RIGHT).c_str()),
        trf("%s or A: select   %s or B: back", keyLabel(K_SELECT).c_str(), keyLabel(K_BACK).c_str())};
    if (n && page.items[cur].model) foot.push_back(trf("%s or Y: favourite", keyLabel(K_FAV).c_str()));
    drawRect(X, y, W, 0.006f + 0.02f * foot.size(), 0x07080CF0);
    for (size_t i = 0; i < foot.size(); i++) drawText(foot[i].c_str(), X + W / 2, y + 0.004f + 0.02f * i, 0.014f, kDim, 1);
}

void drawHud() {
    if (S.showCoords) {
        Entity e = mover();
        Vector3 p = ENTITY::GET_ENTITY_COORDS(e, FALSE);
        char b[96];
        snprintf(b, sizeof(b), "X %.1f  Y %.1f  Z %.1f", p.x, p.y, p.z);
        drawRect(0.40f, 0.005f, 0.20f, 0.03f, 0x0E1118D0);
        drawText(b, 0.50f, 0.009f, 0.018f, kText, 1);
    }
    if (S.showSpeed) {
        char b[48];
        snprintf(b, sizeof(b), "%.0f km/h", ENTITY::GET_ENTITY_SPEED(mover()) * 3.6f);
        drawRect(0.86f, 0.86f, 0.12f, 0.05f, 0x0E1118D0);
        drawText(b, 0.92f, 0.866f, 0.030f, kOn, 1);
    }
}

// With ViceMenu.selftest beside the .asi: once in the world, check reads and
// writes by reading them back, open the menu for a while, log PASS/FAIL.
bool selftestAsked() { return GetFileAttributesW(besideMe(L"ViceMenu.selftest").c_str()) != INVALID_FILE_ATTRIBUTES; }

void check(const char* what, bool ok, const char* detail) {
    char b[256];
    snprintf(b, sizeof(b), "selftest %s: %s (%s)", ok ? "PASS" : "FAIL", what, detail);
    logLine(b);
}

void selftest() {
    logLine("selftest: waiting for the player ped");
    for (int i = 0; !me().valid(); i++) {
        if (i % 20 == 0) logLine("selftest: no player ped yet");
        WAIT(500);
    }
    logLine("selftest: player ped found, checking in 15 s");
    WAIT(15000);  // let the world settle after loading
    char d[160];
    Ped p = me();
    Vector3 pos = ENTITY::GET_ENTITY_COORDS(p, FALSE);
    snprintf(d, sizeof(d), "ped %016llx:%016llx at %.1f %.1f %.1f", (unsigned long long)p.a, (unsigned long long)p.b,
             pos.x, pos.y, pos.z);
    check("player ped and position", p.valid() && (pos.x != 0 || pos.y != 0), d);
    int hp = ENTITY::GET_ENTITY_HEALTH(p), max = ENTITY::GET_ENTITY_MAX_HEALTH(p, FALSE);
    snprintf(d, sizeof(d), "health %d / %d", hp, max);
    check("health", max > 0, d);
    int h0 = CLOCK::GET_CLOCK_HOURS();
    addHours(1);
    WAIT(100);
    int h1 = CLOCK::GET_CLOCK_HOURS();
    snprintf(d, sizeof(d), "%d -> %d", h0, h1);
    check("clock +1 hour", h1 == (h0 + 1) % 24, d);
    Entity m = mover();
    Vector3 a = ENTITY::GET_ENTITY_COORDS(m, FALSE);
    step(0, 5);
    WAIT(50);
    Vector3 b = ENTITY::GET_ENTITY_COORDS(m, FALSE);
    snprintf(d, sizeof(d), "z %.2f -> %.2f", a.z, b.z);
    check("teleport up 5 m", b.z - a.z > 4.f && b.z - a.z < 7.f, d);  // the offset native measures from the entity root
    S.god = true;
    heal();
    snprintf(d, sizeof(d), "health %d / %d", ENTITY::GET_ENTITY_HEALTH(p), ENTITY::GET_ENTITY_MAX_HEALTH(p, FALSE));
    check("heal", ENTITY::GET_ENTITY_HEALTH(p) >= hp, d);
    snprintf(d, sizeof(d), "%d", PLAYER::GET_MAX_WANTED_LEVEL());
    check("max wanted level read", true, d);
    snprintf(d, sizeof(d), "%s", HUD::IS_WAYPOINT_ACTIVE() ? "set" : "not set");
    check("waypoint query", true, d);
    // The waypoint teleport's ground wait (issue #9), toward a point 300 m away: no native sets a waypoint.
    Vector3 from = ENTITY::GET_ENTITY_COORDS(m, FALSE);
    teleportToward(vec(from.x + 300.f, from.y + 300.f, 0.f));
    for (ULONGLONG end = GetTickCount64() + 10000; g_tp.phase == 1 && GetTickCount64() < end; WAIT(0))
        tickWaypointTeleport();
    Vector3 to = ENTITY::GET_ENTITY_COORDS(m, FALSE);
    float dx = to.x - g_tp.dest.x, dy = to.y - g_tp.dest.y;
    snprintf(d, sizeof(d), "at %.1f %.1f %.1f, toward %.1f %.1f", to.x, to.y, to.z, g_tp.dest.x, g_tp.dest.y);
    check("waypoint teleport", g_tp.phase == 0 && dx * dx + dy * dy < 9.f, d);
    check("waypoint teleport found the ground", g_tp.landed, d);
    snprintf(d, sizeof(d), "$%lld", static_cast<long long>(cashBalance()));
    check("cash balance read", true, d);
    int64_t cash0 = cashBalance();
    BOOL ran = addStoryCash();
    for (int i = 0; ran && i < 40 && cashBalance() == cash0; i++) WAIT(50);  // the transaction lands a few frames later
    snprintf(d, sizeof(d), "ran %d, $%lld -> $%lld", ran, static_cast<long long>(cash0), static_cast<long long>(cashBalance()));
    check("cash cheat", ran && cashBalance() > cash0, d);
    for (const char* n : {"prop_am_gurney_01a", "a_f_m_aa_corporate_formal_mixed_high_00", "banshee"}) {
        const SpawnModel* sm = findModel(n);
        int kind = !sm ? -1 : n[0] == 'p' ? SPAWN_OBJECT : n[0] == 'a' ? SPAWN_PED : SPAWN_VEHICLE;
        Entity e = sm ? spawnModel(kind, *sm) : Entity{};
        snprintf(d, sizeof(d), "%s %016llx:%016llx", n, (unsigned long long)e.a, (unsigned long long)e.b);
        check(kind == SPAWN_OBJECT ? "spawn prop" : kind == SPAWN_PED ? "spawn ped" : "spawn vehicle", e.valid(), d);
    }
    WAIT(500);  // the spawned car (we are in it) settles
    check("looks: in the spawned vehicle to paint it", myVehicle().valid() && applyLook(0, 1), "paint 1 option 2");
    // 0.6.0: settings, search, garage, story.
    std::string t = settingsText();
    vm::Ini back = vm::Ini::parse(t);
    snprintf(d, sizeof(d), "%zu rows, %d bad", back.rows.size(), back.bad);
    check("settings text reads back", back.bad == 0 && back.rows.size() > 30, d);
    saveSettings(true);
    std::string onDisk;
    if (FILE* f = _wfopen(besideMe(L"ViceMenu.ini").c_str(), L"rb")) {
        char buf[4096];
        for (size_t got; (got = fread(buf, 1, sizeof(buf), f)) > 0;) onDisk.append(buf, got);
        fclose(f);
    }
    snprintf(d, sizeof(d), "%zu bytes on disk, %zu expected", onDisk.size(), t.size());
    check("ViceMenu.ini written", onDisk == t, d);
    g_query = "banshee";
    buildSearch();
    const SpawnModel* banshee = findModel("banshee");
    bool hit = false;
    for (auto& it : g_pages[SEARCH_P].items) hit |= banshee && it.model == banshee->key;
    snprintf(d, sizeof(d), "%zu rows for \"banshee\"", g_pages[SEARCH_P].items.size());
    check("search", hit, d);
    g_query.clear();
    buildSearch();
    size_t cars = g_garage.size();
    saveVehicle();
    bool saved = g_garage.size() == cars + 1 && g_garage.back().look[0] == 1;
    Entity again = saved ? spawnSaved(g_garage.back()) : Entity{};
    snprintf(d, sizeof(d), "saved %d, spawned %016llx:%016llx", saved, (unsigned long long)again.a, (unsigned long long)again.b);
    check("garage: save the painted vehicle and spawn it again with its looks", saved && again.valid(), d);
    if (saved) g_garage.pop_back();
    BOOL gave = giveWeapon(me(), 0x63701876);  // WEAPONSPEC_PISTOL_SERVICE_DEFAULT, the Duke 1922
    WAIT(100);
    snprintf(d, sizeof(d), "gave %d, HAS_PED_GOT_WEAPON %d", gave, WEAPON::HAS_PED_GOT_WEAPON(me(), 0x63701876, 0, FALSE));
    check("give one weapon (Duke 1922)", gave, d);
    if (getGameVersion() == kStoryBuild) {
        bool ok = false;
        std::string status = flowText("", &ok);
        snprintf(d, sizeof(d), "%.150s", status.substr(0, status.find('\n')).c_str());
        check("story: flow status", ok && !status.empty(), d);
    }
    g_open = true;
    g_stack = {0, PLAYER_P};
    logLine("selftest: menu open on the Player page for 60 s; paint 1 changes every 8 s");
    ULONGLONG until = GetTickCount64() + 60000, nextPaint = GetTickCount64() + 8000;
    for (int k = 2; GetTickCount64() < until;) {
        if (GetTickCount64() >= nextPaint && myVehicle().valid()) {
            snprintf(d, sizeof(d), "selftest: paint 1 option %d", k % kLooks[0].count + 1);
            applyLook(0, k % kLooks[0].count);
            logLine(d);
            k++, nextPaint += 8000;
        }
        tickHeld();
        draw();
        drawHud();
        WAIT(0);
    }
    // Each 0.6.0 page for 10 s, for pictures: the search for "banshee", the garage, the story page, then the main
    // page in Chinese (the language is put back after).
    struct Show { const char* what; std::vector<int> stack; std::function<void()> before; };
    std::vector<Show> shows = {
        {"search \"banshee\"", {0, SPAWN_P, SEARCH_P}, [] { g_query = "banshee"; g_dirtyPages = g_queryChanged = true; }},
        {"garage", {0, VEHICLE_P, GARAGE_P}, nullptr},
        {"story", {0, STORY_P}, nullptr},
        {"zh-CN main page", {0}, [] { g_langChoice = 2; g_rebuildAll = true; }},
    };
    int lang = g_langChoice;
    for (auto& sh : shows) {
        if (sh.before) sh.before();
        refreshPages();
        g_stack = sh.stack;
        snprintf(d, sizeof(d), "selftest: showing %s for 10 s", sh.what);
        logLine(d);
        const Page& pg = g_pages[g_stack.back()];  // what the page holds, for the log (pictures can't see the overlay)
        std::string rows = pg.title + " (" + std::to_string(pg.items.size()) + "):";
        for (size_t i = 0; i < pg.items.size() && i < 4; i++) rows += " | " + pg.items[i].label;
        logLine(("selftest: page " + rows).c_str());
        for (ULONGLONG end = GetTickCount64() + 10000; GetTickCount64() < end; WAIT(0)) {
            tickHeld();
            draw();
            drawHud();
        }
    }
    g_langChoice = lang;
    g_query.clear();
    g_rebuildAll = g_dirtyPages = true;
    refreshPages();
    g_stack = {0};
    g_open = false;
    logLine("selftest: done");
}

void scriptMain() {
    loadSettings();
    pickLanguage();
    build();
    char hello[160];
    snprintf(hello, sizeof(hello), "ViceMenu ready on game build %u, %s; ViceMenu.ini: %d values not read", getGameVersion(),
             g_zh ? "zh-CN" : "English", g_iniBad);
    logLine(hello);
    if (selftestAsked()) selftest();
    uint32_t v = getHookVersion();
    notifyf("ViceHook %d.%d.%d loaded: %s (or RB + d-pad right) opens ViceMenu", v >> 16, (v >> 8) & 0xFF, v & 0xFF,
            keyLabel(K_OPEN).c_str());
    if (g_iniBad) notifyf("ViceMenu.ini: %d values not understood, left at their defaults", g_iniBad);
    if (g_checkUpdates) startUpdateCheck();
    bool restored = false;
    for (;;) {
        if (!restored && me().valid()) {
            applyRestored();
            restored = true;
        }
        handleInput();
        tickHeld();
        tickUpdate();
        if (g_open) {
            draw();
            blockGameInput(VH_BLOCK_PAD_NAV | (searching() ? VH_BLOCK_KEYBOARD : 0));
        }
        drawHud();
        saveSettings(false);
        WAIT(0);
    }
}

}  // namespace

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) {
        g_module = module;
        scriptRegister(module, scriptMain);
        keyboardHandlerRegister(onKey);
    } else if (reason == DLL_PROCESS_DETACH) {
        scriptUnregister(module);
        keyboardHandlerUnregister(onKey);
    }
    return TRUE;
}
