// ViceMenu's ini, key names and spawn search (menu/settings.h), without the game: build/Release/settingstest.exe
#include <cstdio>

#include "../menu/settings.h"

static int g_fail;
static void check(bool ok, const char* what) {
    printf("%s %s\n", ok ? "pass" : "FAIL", what);
    if (!ok) g_fail++;
}

int main() {
    using namespace vm;
    // A damaged file: bad lines are counted and skipped, good lines still read, the last duplicate wins.
    Ini ini = Ini::parse("; comment\r\n[menu]\r\ngod=1\r\nrunRate=9\r\nthis line is junk\r\n=nokey\r\n[keys\r\n"
                         "open=F5\r\n[menu]\r\ngod=0\r\nweather=3\r\n[spawn]\r\nfavourites=0x0000000000000001, junk,0xAB\r\n");
    check(ini.bad == 3, "three bad lines counted");
    check(boolOr(ini.get("menu", "god"), true) == false, "last duplicate wins");
    check(choiceOr(ini.get("menu", "runRate"), 5, 2) == 2, "out-of-range choice falls back to its default");
    check(choiceOr(ini.get("menu", "weather"), 11, 0) == 3, "in-range choice read");
    check(choiceOr(ini.get("menu", "missing"), 4, 1) == 1, "missing choice keeps its default");
    check(ini.get("?", "open") && *ini.get("?", "open") == "F5", "rows under a broken header go to section ?");
    auto keys = keyList(ini.get("spawn", "favourites"), 50);
    check(keys.size() == 2 && keys[0] == 1 && keys[1] == 0xAB, "key list skips junk");
    long long n;
    check(!parseInt("12abc", &n) && parseInt("0x1F", &n) && n == 31 && parseInt("-3", &n) && n == -3, "whole numbers only");

    // Written, then read back the same.
    Ini out;
    out.set("menu", "god", "1");
    out.set("menu", "look", "2");
    out.set("keys", "open", "F4");
    Ini back = Ini::parse(out.text());
    check(back.bad == 0 && back.rows.size() == 3 && *back.get("keys", "open") == "F4" && *back.get("menu", "look") == "2",
          "round trip");

    // Key names.
    check(vkFromName("F4") == VK_F4 && vkFromName("f24") == VK_F24 && vkFromName("F25") == 0, "F keys");
    check(vkFromName("numpad8") == VK_NUMPAD8 && vkFromName("NUMPAD") == 0, "numpad keys");
    check(vkFromName("x") == 'X' && vkFromName("7") == '7' && vkFromName("Return") == VK_RETURN, "letters, digits, names");
    check(vkFromName("0x6A") == VK_MULTIPLY && vkFromName("0x1FF") == 0 && vkFromName("banana") == 0, "hex and junk");
    bool round = true;
    for (int vk = 1; vk < 255; vk++)
        if (vkFromName(vkName(vk)) != vk) round = false, printf("  vk 0x%02X -> %s\n", vk, vkName(vk).c_str());
    check(round, "every key name reads back as its key");
    check(vkLabel(VK_NUMPAD5) == "Num 5" && vkLabel(VK_MULTIPLY) == "Num *" && vkLabel(VK_F4) == "F4", "screen labels");

    // Search.
    check(matchesQuery("banshee", "BAN"), "substring, any case");
    check(matchesQuery("prop_am_gurney_01a", "gurney 01") && !matchesQuery("prop_am_gurney_01a", "gurney 02"),
          "every word must match");
    check(!matchesQuery("banshee", "") && !matchesQuery("banshee", "   "), "an empty query matches nothing");
    check(searchChar('A') == 'a' && searchChar('5') == '5' && searchChar(VK_OEM_MINUS) == '_' && searchChar(VK_F1) == 0,
          "typed characters");

    printf(g_fail ? "FAIL: %d\n" : "PASS\n", g_fail);
    return g_fail ? 1 : 0;
}
