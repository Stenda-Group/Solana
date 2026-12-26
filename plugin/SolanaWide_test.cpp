// Checks SolanaWide.asi against a real larp.exe, mapped but never run:  SolanaWide_test <SolanaWide.asi> <larp.exe>
#include <windows.h>

#include <cstdint>
#include <cstdio>
#include <cstring>

int failed = 0;
void check(const char* what, bool ok) { printf("%s %s\n", ok ? "ok  " : "FAIL", what); failed += !ok; }

int wmain(int, wchar_t** argv) {
    auto mod = LoadLibraryW(argv[1]);
    auto base = (uint8_t*)LoadLibraryExW(argv[2], nullptr, DONT_RESOLVE_DLL_REFERENCES);
    auto run = (bool (*)(uint8_t*))GetProcAddress(mod, "SolanaWide");
    if (!base || !run) return printf("FAIL load %lu\n", GetLastError()), 1;
    uint8_t* boot = base + 0xB06D000;
    auto at = [&](int i) { return (uint64_t*)(boot + 80 + i * 32); };
    check("cells not filled: untouched", !run(base) && *at(0) == 0);
    *(uint32_t*)(boot + 40) = 1;
    auto fill = [&](uint32_t w, uint32_t h, uint64_t wide) { *at(0) = 2160ull << 32 | 3840; *at(1) = uint64_t(h) << 32 | w; *at(2) = wide; *at(5) = 106 << 20; *at(7) = 0; };
    fill(2560, 1440, 0);
    check("16:9: untouched", !run(base) && *at(0) == (2160ull << 32 | 3840) && *at(7) == 0);
    fill(3440, 1440, 1);
    uint8_t *set = base + 0x23246D0, *call = base + 0x592E7E, *stub = call + 5 + *(int32_t*)(call + 1);
    check("3440x1440: done", run(base));
    check("interface 5160x2160", *at(0) == (2160ull << 32 | 5160));
    check("pool 128 MB", *at(5) == 128 << 20);
    check("bounds opened, screen unchanged", *at(7) == 1 && *at(1) == (1440ull << 32 | 3440));
    uint8_t *page = set + 5 + *(int32_t*)(set + 1), *thunk = call + 5 + *(int32_t*)(call + 1);
    const uint8_t old[] = {0x56, 0x57, 0x53, 0x48, 0x83, 0xEC, 0x50};
    check("cursor hook placed", set[0] == 0xE9 && set[5] == 0x90 && set[6] == 0x90 && page[0] == 0xFF && page[1] == 0x25 && call[0] == 0xE8 && thunk == page + 32);
    check("the game's own is kept", !memcmp(page + 64, old, 7) && *(uint8_t**)(page + 64 + 7 + 6) == set + 7);

    // The two hooks, run: the game's side is replaced by a stand-in.
    static float got[2]; static float seen;
    auto patch = [](uint8_t* p, void* to) { DWORD o; VirtualProtect(p, 14, PAGE_EXECUTE_READWRITE, &o); p[0] = 0xFF; p[1] = 0x25; memset(p + 2, 0, 4); memcpy(p + 6, &to, 8); };
    patch(page + 64, (void*)+[](uint8_t*, float* w) { got[0] = w[0]; got[1] = w[1]; });
    patch(stub, (void*)+[](float* s, void*, uint64_t, void*, void* e) -> uint64_t { seen = *s; return (uint64_t)e; });
    static uint8_t map[0x400]; *(uint8_t**)map = base + 0x61BAE50;
    float where[2] = {0.3f, 0.6f};
    ((void (*)(uint8_t*, float*))set)(map, where);
    check("a stick's cursor goes through unchanged", got[0] == 0.3f && got[1] == 0.6f);
    auto bind = (uint64_t (*)(float*, void*, uint64_t, void*, void*))thunk;
    auto x = (float*)(map + 0x140); x[0] = 2580; x[1] = 1080;
    bind(x, nullptr, 7, nullptr, (void*)5);
    check("the middle of the screen is the middle of the picture", seen == 1920);
    check("height unchanged, all five arguments passed", bind(x + 1, nullptr, 7, nullptr, (void*)5) == 5 && seen == 1080);
    float other = 42; bind(&other, nullptr, 7, nullptr, nullptr);
    check("other values unchanged", seen == 42);
    check("a second time: untouched", !run(base));
    puts(failed ? "FAILED" : "ALL OK");
    return failed;
}
