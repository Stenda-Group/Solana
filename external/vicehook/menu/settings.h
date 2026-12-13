// ViceMenu's saved settings (ViceMenu.ini), key names and spawn search, kept apart from menu.cpp so
// tests/settingstest.cpp can check them without the game.
#pragma once
#include <windows.h>

#include <cctype>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <string>
#include <vector>

namespace vm {

// A small ini: [section] then key=value lines, ; or # comments. Unknown and malformed lines are counted in
// `bad` and skipped, so a damaged file never stops the menu: every value it lacks keeps its default.
struct Ini {
    struct Row { std::string section, key, value; };
    std::vector<Row> rows;
    int bad = 0;

    static std::string trim(const std::string& s) {
        size_t a = s.find_first_not_of(" \t\r\n"), b = s.find_last_not_of(" \t\r\n");
        return a == std::string::npos ? "" : s.substr(a, b - a + 1);
    }

    static Ini parse(const std::string& text) {
        Ini ini;
        std::string section;
        size_t at = 0;
        while (at <= text.size()) {
            size_t nl = text.find('\n', at);
            std::string line = trim(text.substr(at, nl == std::string::npos ? std::string::npos : nl - at));
            at = nl == std::string::npos ? text.size() + 1 : nl + 1;
            if (line.empty() || line[0] == ';' || line[0] == '#') continue;
            if (line[0] == '[') {
                if (line.back() != ']' || line.size() < 3) { ini.bad++; section = "?"; continue; }
                section = trim(line.substr(1, line.size() - 2));
                continue;
            }
            size_t eq = line.find('=');
            if (eq == std::string::npos || eq == 0) { ini.bad++; continue; }
            ini.rows.push_back({section, trim(line.substr(0, eq)), trim(line.substr(eq + 1))});
        }
        return ini;
    }

    const std::string* get(const std::string& section, const std::string& key) const {
        const std::string* found = nullptr;  // the last one wins, as a hand edit appended below expects
        for (auto& r : rows)
            if (r.section == section && _stricmp(r.key.c_str(), key.c_str()) == 0) found = &r.value;
        return found;
    }

    void set(const std::string& section, const std::string& key, const std::string& value) {
        rows.push_back({section, key, value});
    }

    std::string text() const {
        std::string out, section = "\x01";
        for (auto& r : rows) {
            if (r.section != section) {
                section = r.section;
                out += (out.empty() ? "[" : "\n[") + section + "]\n";
            }
            out += r.key + "=" + r.value + "\n";
        }
        return out;
    }
};

// Whole decimal or 0x hex numbers only: "12abc" is not 12.
inline bool parseInt(const std::string& s, long long* out) {
    if (s.empty()) return false;
    char* end = nullptr;
    bool hex = s.size() > 2 && s[0] == '0' && (s[1] == 'x' || s[1] == 'X');
    long long v = static_cast<long long>(hex ? strtoull(s.c_str() + 2, &end, 16) : strtoll(s.c_str(), &end, 10));
    if (!end || *end || (hex && s.size() == 2)) return false;
    *out = v;
    return true;
}

inline bool parseU64(const std::string& s, uint64_t* out) {
    if (s.size() < 3 || s[0] != '0' || (s[1] != 'x' && s[1] != 'X')) return false;
    char* end = nullptr;
    uint64_t v = strtoull(s.c_str() + 2, &end, 16);
    if (!end || *end) return false;
    *out = v;
    return true;
}

// A choice index from the ini: the default unless the value is a whole number in [0, n).
inline int choiceOr(const std::string* v, int n, int def) {
    long long i;
    return v && parseInt(*v, &i) && i >= 0 && i < n ? static_cast<int>(i) : def;
}

inline bool boolOr(const std::string* v, bool def) {
    if (!v) return def;
    if (*v == "1" || _stricmp(v->c_str(), "true") == 0 || _stricmp(v->c_str(), "on") == 0) return true;
    if (*v == "0" || _stricmp(v->c_str(), "false") == 0 || _stricmp(v->c_str(), "off") == 0) return false;
    return def;
}

// Comma-separated 0x keys; anything else in the list is skipped.
inline std::vector<uint64_t> keyList(const std::string* v, size_t cap) {
    std::vector<uint64_t> out;
    if (!v) return out;
    size_t at = 0;
    while (at <= v->size() && out.size() < cap) {
        size_t c = v->find(',', at);
        uint64_t k;
        if (parseU64(Ini::trim(v->substr(at, c == std::string::npos ? std::string::npos : c - at)), &k)) out.push_back(k);
        if (c == std::string::npos) break;
        at = c + 1;
    }
    return out;
}

inline std::string hex64(uint64_t k) {
    char b[24];
    snprintf(b, sizeof(b), "0x%016llX", static_cast<unsigned long long>(k));
    return b;
}

// ---------------------------------------------------------------------------
// Key names for [keys]: F1..F24, NUMPAD0..NUMPAD9, A..Z, 0..9, the names below, or 0xNN.
// ---------------------------------------------------------------------------
struct KeyName { const char* name; int vk; };
inline const KeyName kKeyNames[] = {
    {"RETURN", VK_RETURN}, {"ENTER", VK_RETURN}, {"ESCAPE", VK_ESCAPE}, {"SPACE", VK_SPACE}, {"TAB", VK_TAB},
    {"BACK", VK_BACK}, {"INSERT", VK_INSERT}, {"DELETE", VK_DELETE}, {"HOME", VK_HOME}, {"END", VK_END},
    {"PRIOR", VK_PRIOR}, {"PAGEUP", VK_PRIOR}, {"NEXT", VK_NEXT}, {"PAGEDOWN", VK_NEXT}, {"UP", VK_UP},
    {"DOWN", VK_DOWN}, {"LEFT", VK_LEFT}, {"RIGHT", VK_RIGHT}, {"MULTIPLY", VK_MULTIPLY}, {"ADD", VK_ADD},
    {"SUBTRACT", VK_SUBTRACT}, {"DIVIDE", VK_DIVIDE}, {"DECIMAL", VK_DECIMAL},
};

inline int vkFromName(const std::string& raw) {
    std::string s;
    for (char c : raw) s += static_cast<char>(toupper(static_cast<unsigned char>(c)));
    if (s.size() == 1 && (isalnum(static_cast<unsigned char>(s[0])))) return s[0];  // 'A'..'Z', '0'..'9' are their VKs
    long long n = 0;
    if (s.size() > 1 && s[0] == 'F' && parseInt(s.substr(1), &n) && n >= 1 && n <= 24) return VK_F1 + static_cast<int>(n) - 1;
    if (s.size() == 7 && s.compare(0, 6, "NUMPAD") == 0 && isdigit(static_cast<unsigned char>(s[6]))) return VK_NUMPAD0 + (s[6] - '0');
    for (auto& k : kKeyNames)
        if (s == k.name) return k.vk;
    if (s.size() > 2 && s[0] == '0' && s[1] == 'X' && parseInt(raw, &n) && n > 0 && n < 255) return static_cast<int>(n);
    return 0;
}

inline std::string vkName(int vk) {
    if ((vk >= 'A' && vk <= 'Z') || (vk >= '0' && vk <= '9')) return std::string(1, static_cast<char>(vk));
    if (vk >= VK_F1 && vk <= VK_F24) return "F" + std::to_string(vk - VK_F1 + 1);
    if (vk >= VK_NUMPAD0 && vk <= VK_NUMPAD9) return "NUMPAD" + std::to_string(vk - VK_NUMPAD0);
    for (auto& k : kKeyNames)
        if (k.vk == vk) return k.name;
    char b[8];
    snprintf(b, sizeof(b), "0x%02X", vk);
    return b;
}

// For the screen: "Num 8" rather than NUMPAD8, "Num *" rather than MULTIPLY.
inline std::string vkLabel(int vk) {
    if (vk >= VK_NUMPAD0 && vk <= VK_NUMPAD9) return "Num " + std::to_string(vk - VK_NUMPAD0);
    switch (vk) {
        case VK_MULTIPLY: return "Num *";
        case VK_ADD: return "Num +";
        case VK_SUBTRACT: return "Num -";
        case VK_DIVIDE: return "Num /";
        case VK_DECIMAL: return "Num .";
        case VK_RETURN: return "Enter";
        case VK_ESCAPE: return "Esc";
        case VK_BACK: return "Backspace";
        default: return vkName(vk);
    }
}

// ---------------------------------------------------------------------------
// Spawn search: every word of the query (split on spaces) is in the name, any case.
// ---------------------------------------------------------------------------
inline bool matchesQuery(const char* name, const std::string& query) {
    std::string n;
    for (const char* p = name; *p; p++) n += static_cast<char>(tolower(static_cast<unsigned char>(*p)));
    bool any = false;
    size_t at = 0;
    while (at < query.size()) {
        size_t sp = query.find(' ', at);
        std::string w = query.substr(at, sp == std::string::npos ? std::string::npos : sp - at);
        at = sp == std::string::npos ? query.size() : sp + 1;
        if (w.empty()) continue;
        for (auto& c : w) c = static_cast<char>(tolower(static_cast<unsigned char>(c)));
        if (n.find(w) == std::string::npos) return false;
        any = true;
    }
    return any;
}

// The character a key types into the search field: model names are lower case, digits and underscores.
inline char searchChar(int vk) {
    if (vk >= 'A' && vk <= 'Z') return static_cast<char>(vk - 'A' + 'a');
    if (vk >= '0' && vk <= '9') return static_cast<char>(vk);
    if (vk == VK_OEM_MINUS) return '_';
    if (vk == VK_SPACE) return ' ';
    return 0;
}

}  // namespace vm
