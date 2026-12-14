// SolanaPresence.asi: tells Solana which hero the player is playing, for the Discord card ("Playing as Jason").
// Every two seconds it reads the model of the player's character and writes "jason", "lucia" or nothing into
// SolanaPresence.txt beside it, only when that changes. The app reads the file; nothing else is done in the game.
// Loaded by ViceHook in solo and in multiplayer alike, installed by Solana while "Discord presence" is on.
#include <windows.h>

#include <string>

#include "natives.h"

namespace {

// The heroes' models (checked in game on 11/12/2026): player_story000_01 is Jason, player_story000_00 Lucia.
// 64-bit model keys: natives.h types GET_ENTITY_MODEL as 32-bit, which cuts them (as in SolanaOnline.cpp's modelOf).
constexpr uint64_t JASON = 0xFBF1DAE41545B75Dull, LUCIA = 0x6B13B6B43F959856ull;

std::wstring g_file;
enum Who { NOBODY, ON_JASON, ON_LUCIA };
int g_written = -1;

void write(Who who) {
    if (who == g_written) return;
    if (FILE* f = _wfopen(g_file.c_str(), L"w")) {
        fputs(who == ON_JASON ? "jason" : who == ON_LUCIA ? "lucia" : "", f);
        fclose(f);
        g_written = who;
    }
}

void scriptMain() {
    for (;;) {
        uint64_t model = vh::invoke<uint64_t>(0x6DEF2C9A2589560Cull, PLAYER::PLAYER_PED_ID());  // GET_ENTITY_MODEL
        write(model == JASON ? ON_JASON : model == LUCIA ? ON_LUCIA : NOBODY);
        WAIT(2000);
    }
}

}  // namespace

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) {
        wchar_t path[MAX_PATH];
        GetModuleFileNameW(module, path, MAX_PATH);
        g_file = path;
        g_file = g_file.substr(0, g_file.find_last_of(L"\\/")) + L"\\SolanaPresence.txt";
        write(NOBODY);  // the last game's hero is not this one's
        scriptRegister(module, scriptMain);
    } else if (reason == DLL_PROCESS_DETACH) {
        scriptUnregister(module);
        write(NOBODY);
    }
    return TRUE;
}
