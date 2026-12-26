// SolanaWide.asi: LarpMoreBetter 0.9's interface (HUD, pause menu, map) over the whole of an ultrawide screen.
// LarpMoreBetter 0.8 had a switch for it (LARP_EXPERIMENTAL_VIRTUAL_HUD); the 0.9 refuses to start with it, although its
// larp.exe still reads the interface's size from one place: the "boot cells" of its .nvbc section, that the runtime fills
// before it loads the mods and that the game reads once it starts. This mod changes three of them in between:
//   hud        the interface's size: 3840x2160, centred, becomes as wide as the screen (5160x2160 at 3440x1440)
//   pool_x     the memory set aside for its surfaces
//   hud_bounds the game then no longer narrows it back to 16:9
// and puts the map's cursor back where it points. Anything not as expected: nothing is touched, the log says what.
// "hud_placement" must stay on "centered" in lmb.toml: "screen edges" moves the radar a second time.
#include <windows.h>

#include <algorithm>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <string>

namespace {

std::wstring g_log;
void say(const char* format, ...) {
    if (FILE* f = _wfopen(g_log.c_str(), L"a")) {
        va_list args;
        va_start(args, format);
        vfprintf(f, format, args);
        va_end(args);
        fputc('\n', f);
        fclose(f);
    }
}

uint8_t* g_base;
uint32_t g_out[2], g_stage[2];

// ---- the cells: 35 of 32 bytes from 0x40, each a name (16), its value (8) and its highest value (8) ----
uint64_t* cell(uint8_t* boot, const char* name, uint64_t* most = nullptr) {
    for (int i = 0; i < 35; i++) {
        uint8_t* at = boot + 0x40 + i * 32;
        if (strncmp((char*)at, name, 16)) continue;
        if (most) *most = *(uint64_t*)(at + 24);
        return (uint64_t*)(at + 16);
    }
    return nullptr;
}

uint8_t* section(uint8_t* base, const char* name, uint32_t atLeast) {
    auto nt = (IMAGE_NT_HEADERS64*)(base + ((IMAGE_DOS_HEADER*)base)->e_lfanew);
    auto s = IMAGE_FIRST_SECTION(nt);
    for (int i = 0; i < nt->FileHeader.NumberOfSections; i++)
        if (!strncmp((char*)s[i].Name, name, 8) && s[i].Misc.VirtualSize >= atLeast) return base + s[i].VirtualAddress;
    return nullptr;
}

// Two surfaces of the interface and two of the screen, RGBA8 in 64 KB tiles of 128x128, rounded up to 2 MB.
uint64_t poolBytes(const uint32_t ui[2], const uint32_t out[2]) {
    auto surface = [](const uint32_t s[2]) { return uint64_t((s[0] + 127) / 128) * ((s[1] + 127) / 128) * 65536; };
    uint64_t total = 2 * surface(ui) + 2 * surface(out), step = 2 << 20;
    return (total + step - 1) / step * step;
}

// ---- the map's cursor (game 1.0.2.1) ----
constexpr uint32_t SET_CURSOR = 0x23246D0, BIND_CALL = 0x592E7E, MAP_VTABLE = 0x61BAE50, CURSOR = 0x140;
const uint8_t SET_CURSOR_BYTES[] = {0x56, 0x57, 0x53, 0x48, 0x83, 0xEC, 0x50};
const uint8_t BIND_BEFORE[] = {0x48, 0x89, 0xF9, 0x4C, 0x89, 0xDA, 0xE8};

using SetCursor = void (*)(uint8_t* map, float* where);
using Bind = uint64_t (*)(float* source, void*, uint64_t type, void*, void*);
SetCursor g_setCursor;
Bind g_bind;
uint8_t* g_map;

float unit(float v) { return std::clamp(v, 0.0f, 1.0f); }

// The runtime takes the mouse's place over the 16:9 middle of the screen: over all of it, as the map now is.
void mouseOnMap(float* where) {
    static bool mouse = false;
    static POINT last{};
    POINT at;
    RECT r;
    DWORD process = 0;
    HWND window = GetForegroundWindow();
    GetWindowThreadProcessId(window, &process);
    if (process != GetCurrentProcessId() || !GetCursorPos(&at) || !ScreenToClient(window, &at) || !GetClientRect(window, &r) || r.right <= 0 || r.bottom <= 0) return;
    float x = float(at.x) / r.right, y = float(at.y) / r.bottom;
    float middle = g_out[1] * 16.0f / 9.0f / g_out[0];
    float away = std::max(std::fabs(where[0] - unit(0.5f + (x - 0.5f) / middle)), std::fabs(where[1] - unit(y)));
    bool moved = at.x != last.x || at.y != last.y;
    last = at;
    // Exactly the mouse's place: the runtime put it there. A mouse on the move may already be a little further.
    mouse = away < 0.001f || (mouse && moved && away < 0.2f);
    if (mouse) where[0] = unit(x), where[1] = unit(y);
}

void setCursor(uint8_t* map, float* where) {
    g_map = map;
    mouseOnMap(where);
    g_setCursor(map, where);
}

bool isMap(uint8_t* map) {
    __try { return map && *(uint8_t**)map == g_base + MAP_VTABLE; }
    __except (EXCEPTION_EXECUTE_HANDLER) { return false; }
}

// The cursor's place is kept in the interface's pixels, its picture is laid out on the 3840x2160 middle.
uint64_t bind(float* source, void* b, uint64_t type, void* d, void* e) {
    static thread_local float moved;
    if (g_map && (uint8_t*)source == g_map + CURSOR && (type & 0xFF) == 7 && isMap(g_map)) {
        moved = *source - (g_stage[0] - 3840.0f) / 2;
        source = &moved;
    }
    return g_bind(source, b, type, d, e);
}

uint8_t* nearPage(uint8_t* base) {
    auto nt = (IMAGE_NT_HEADERS64*)(base + ((IMAGE_DOS_HEADER*)base)->e_lfanew);
    uint8_t* end = base + nt->OptionalHeader.SizeOfImage;
    for (int64_t step = 0x10000; step < 0x60000000; step += 0x10000)
        for (uint8_t* at : {(uint8_t*)(((uintptr_t)end + step) & ~0xFFFFull), (uint8_t*)(((uintptr_t)base - step) & ~0xFFFFull)})
            if (auto page = (uint8_t*)VirtualAlloc(at, 4096, MEM_RESERVE | MEM_COMMIT, PAGE_EXECUTE_READWRITE)) return page;
    return nullptr;
}

void jump(uint8_t* at, const void* to) {  // jmp [rip]
    const uint8_t code[] = {0xFF, 0x25, 0, 0, 0, 0};
    memcpy(at, code, 6);
    memcpy(at + 6, &to, 8);
}

bool put(uint8_t* at, uint8_t op, uint8_t* to, size_t pad) {  // call or jmp rel32, then NOPs
    DWORD old;
    if (!VirtualProtect(at, 5 + pad, PAGE_EXECUTE_READWRITE, &old)) return false;
    int32_t rel = int32_t(to - (at + 5));
    at[0] = op;
    memcpy(at + 1, &rel, 4);
    memset(at + 5, 0x90, pad);
    VirtualProtect(at, 5 + pad, old, &old);
    FlushInstructionCache(GetCurrentProcess(), at, 5 + pad);
    return true;
}

bool followCursor(uint8_t* base) {
    uint8_t *set = base + SET_CURSOR, *call = base + BIND_CALL;
    if (memcmp(set, SET_CURSOR_BYTES, sizeof SET_CURSOR_BYTES) || memcmp(call - 6, BIND_BEFORE, sizeof BIND_BEFORE)) return false;
    uint8_t* page = nearPage(base);
    if (!page) return false;
    // 0: to setCursor; 32: to bind; 64: the first instructions of the game's own, then the rest of it.
    jump(page, (void*)&setCursor);
    jump(page + 32, (void*)&bind);
    memcpy(page + 64, set, sizeof SET_CURSOR_BYTES);
    jump(page + 64 + sizeof SET_CURSOR_BYTES, set + sizeof SET_CURSOR_BYTES);
    g_setCursor = (SetCursor)(page + 64);
    g_bind = (Bind)(call + 5 + *(int32_t*)(call + 1));
    return put(call, 0xE8, page + 32, 0) && put(set, 0xE9, page, sizeof SET_CURSOR_BYTES - 5);
}

}  // namespace

// The whole of it, on a game image; exported for the check (SolanaWide_test.cpp).
extern "C" __declspec(dllexport) bool SolanaWide(uint8_t* base) {
    uint8_t* boot = section(base, ".nvbc", 0x40 + 35 * 32);
    if (!boot || memcmp(boot, "NVIBC001", 8)) return say("not LarpMoreBetter 0.9: nothing done"), false;
    if (*(uint32_t*)(boot + 0x28) != 1) return say("its cells are not filled yet: nothing done"), false;
    uint64_t most = 0, *hud = cell(boot, "hud"), *output = cell(boot, "output"), *display = cell(boot, "display"),
             *pool = cell(boot, "pool_x", &most), *bounds = cell(boot, "hud_bounds");
    if (!hud || !output || !display || !pool || !bounds) return say("its cells have changed: nothing done"), false;
    memcpy(g_out, output, 8);
    if (*display != 1 || uint64_t(g_out[0]) * 9 <= uint64_t(g_out[1]) * 16) return say("%ux%u is not ultrawide: nothing done", g_out[0], g_out[1]), false;
    if (*hud != (2160ull << 32 | 3840)) return say("the interface already has a size of its own: nothing done"), false;
    g_stage[0] = uint32_t(std::lround(2160.0 * g_out[0] / g_out[1])), g_stage[1] = 2160;
    uint64_t bytes = poolBytes(g_stage, g_out);
    if (g_stage[0] > 16384 || bytes > most) return say("%ux%u is too wide: nothing done", g_out[0], g_out[1]), false;
    g_base = base;
    bool cursor = followCursor(base);
    *hud = uint64_t(g_stage[1]) << 32 | g_stage[0];
    *pool = bytes;
    *bounds = 1;
    say("screen %ux%u: interface %ux%u, %llu MB; map cursor %s", g_out[0], g_out[1], g_stage[0], g_stage[1], bytes >> 20, cursor ? "followed" : "NOT followed (another build of the game)");
    return true;
}

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) {
        DisableThreadLibraryCalls(module);
        wchar_t path[1024];
        GetModuleFileNameW(module, path, 1024);
        g_log = path;
        g_log.replace(g_log.rfind(L'.'), std::wstring::npos, L".log");
        DeleteFileW(g_log.c_str());
        SolanaWide((uint8_t*)GetModuleHandleW(nullptr));
    }
    return TRUE;
}
