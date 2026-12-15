// SolanaOnline: two-player co-op for GTA VI (Xbox Series build 1.0.2.1) under larp and its forks.
//
// ViceHook plugin (.asi). Step 1: each game sends its player's position and heading to the other over
// direct UDP (no third-party server); on the other side a ped follows them, smoothed, with the player's
// name above its head. F6 opens a console: chat with the partner, and a few commands.
//
// Settings: SolanaOnline.ini beside SolanaOnline.asi (written by Solana), or the file named by
// the SOLANA_INI environment variable (two instances on one PC). Log: Solana.log beside the .ini.
#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>

#include <atomic>
#include <cmath>
#include <cstdarg>
#include <cstddef>
#include <cstdio>
#include <cstring>
#include <deque>
#include <mutex>
#include <string>
#include <algorithm>
#include <unordered_map>
#include <vector>

#include "natives.h"
#include "protocol.h"
#include "rendezvous.h"

namespace {

HMODULE g_module;

// ---------------------------------------------------------------------------
// Settings and log
// ---------------------------------------------------------------------------
struct Settings {
    std::string name = "Player";
    bool host = true;
    std::string address = "127.0.0.1";  // the host, when joining
    int port = 27350;                   // the host's port
    int localPort = 0;                  // the joiner's local port (0: any)
    uint64_t model = 0;                 // the character the partner sees for you (0: Jason hosts, Lucia joins)
    uint32_t color = 0xFFFFFFFF;        // your name's colour on the partner's screen
    bool nameTag = true;
    bool guestCheats = false;           // host: the partner may open ViceMenu (F4)
    int delayMs = 100;                  // render delay, to interpolate between packets
    std::string language = "en";
} S;

// The game's two leads (player_story000_00 and _01), told apart on screen: a Jason save plays _01.
constexpr uint64_t LUCIA = 0x6B13B6B43F959856ull, JASON = 0xFBF1DAE41545B75Dull;

std::wstring g_dir;  // folder of the .ini and the log
std::mutex g_logLock;

// The in-game console's lines (F6). Any thread may print; lock order: g_peerLock, then g_consoleLock.
constexpr uint32_t C_GREY = 0x8A93A3FF, C_WHITE = 0xFFFFFFFF, C_ORANGE = 0xFF7A1AFF, C_RED = 0xF5364CFF, C_GREEN = 0x3DDC84FF;
struct Line {
    std::string text;
    uint32_t color;
};
std::mutex g_consoleLock;
std::deque<Line> g_lines;

void consolePrint(std::string text, uint32_t color) {
    std::lock_guard<std::mutex> l(g_consoleLock);
    g_lines.push_back({std::move(text), color});
    while (g_lines.size() > 80) g_lines.pop_front();
}

// ---------------------------------------------------------------------------
// The session log: SolanaSession.log, one per game played together, for the app to send to Solana's server when
// the player agreed ("Help improve multiplayer"). Its first line names the game (an id drawn by the host, the same
// on both PCs) and this PC's role; then "S <wall ms> {...}" once a second (network and frame measures) and
// "E <wall ms> text" for each line of the log. Wall clock: the two PCs' files are lined up by it, corrected by the
// offset the pings measure. No address is written: IPv4 addresses are masked.
// ---------------------------------------------------------------------------
std::atomic<uint64_t> g_session{0};
uint64_t g_sessionFile = 0;  // the session the file was started for (under g_logLock)

uint64_t wallMs() {
    FILETIME f;
    GetSystemTimeAsFileTime(&f);
    return ((((uint64_t)f.dwHighDateTime << 32) | f.dwLowDateTime) - 116444736000000000ull) / 10000;
}

// "a.b.c.d" (with or without a port) becomes "x.x.x.x".
std::string maskAddresses(std::string s) {
    for (size_t i = 0; i < s.size(); ++i) {
        if (!isdigit((unsigned char)s[i]) || (i > 0 && (isalnum((unsigned char)s[i - 1]) || s[i - 1] == '.'))) continue;
        size_t j = i;
        int groups = 0;
        while (groups < 4) {
            size_t k = j;
            while (k < s.size() && k - j < 3 && isdigit((unsigned char)s[k])) ++k;
            if (k == j) break;
            ++groups;
            j = k;
            if (groups < 4) { if (j < s.size() && s[j] == '.') ++j; else break; }
        }
        if (groups == 4) { s.replace(i, j - i, "x.x.x.x"); i += 6; }
    }
    return s;
}

void sessionWrite(char kind, const char* text) {  // g_logLock held
    uint64_t id = g_session;
    if (!id) return;
    std::wstring path = g_dir + L"\\SolanaSession.log";
    if (id != g_sessionFile) {  // a new game: a new file, the last one's having been sent or not
        FILE* f = _wfopen(path.c_str(), L"w");
        if (!f) return;
        fprintf(f, "# session %016llx role %s\n", (unsigned long long)id, S.host ? "host" : "guest");
        fclose(f);
        g_sessionFile = id;
    }
    FILE* f = _wfopen(path.c_str(), L"a");
    if (!f) return;
    fprintf(f, "%c %llu %s\n", kind, (unsigned long long)wallMs(), maskAddresses(text).c_str());
    fclose(f);
}

void logf(const char* fmt, ...) {
    char line[512];
    va_list a;
    va_start(a, fmt);
    vsnprintf(line, sizeof(line), fmt, a);
    va_end(a);
    SYSTEMTIME t;
    GetLocalTime(&t);
    std::lock_guard<std::mutex> l(g_logLock);
    FILE* f = _wfopen((g_dir + L"\\Solana.log").c_str(), L"a");
    if (!f) return;
    fprintf(f, "%02d:%02d:%02d.%03d %s\n", t.wHour, t.wMinute, t.wSecond, t.wMilliseconds, line);
    fclose(f);
    sessionWrite('E', line);
    consolePrint(line, C_GREY);  // the log is the console's background noise
}

void sessionStats(const char* json) {
    std::lock_guard<std::mutex> l(g_logLock);
    sessionWrite('S', json);
}

std::string readString(const std::wstring& ini, const wchar_t* key, const char* def) {
    wchar_t w[256];
    std::wstring d(def, def + strlen(def));
    GetPrivateProfileStringW(L"leonida", key, d.c_str(), w, 256, ini.c_str());
    char u[512];
    WideCharToMultiByte(CP_UTF8, 0, w, -1, u, sizeof(u), nullptr, nullptr);
    return u;
}

void loadSettings() {
    wchar_t path[MAX_PATH];
    std::wstring ini;
    DWORD n = GetEnvironmentVariableW(L"SOLANA_INI", path, MAX_PATH);
    if (n > 0 && n < MAX_PATH) {
        ini = path;
    } else {
        GetModuleFileNameW(g_module, path, MAX_PATH);
        ini = path;
        ini = ini.substr(0, ini.find_last_of(L"\\/")) + L"\\SolanaOnline.ini";
    }
    g_dir = ini.substr(0, ini.find_last_of(L"\\/"));

    S.name = readString(ini, L"name", "Player");
    if (S.name.size() > NAME_MAX - 1) S.name.resize(NAME_MAX - 1);
    S.host = readString(ini, L"mode", "host") != "join";
    S.address = readString(ini, L"address", "127.0.0.1");
    S.port = GetPrivateProfileIntW(L"leonida", L"port", 27350, ini.c_str());
    S.localPort = GetPrivateProfileIntW(L"leonida", L"local_port", 0, ini.c_str());
    S.nameTag = GetPrivateProfileIntW(L"leonida", L"name_tag", 1, ini.c_str()) != 0;
    S.guestCheats = GetPrivateProfileIntW(L"leonida", L"guest_cheats", 0, ini.c_str()) != 0;
    S.delayMs = GetPrivateProfileIntW(L"leonida", L"delay_ms", 100, ini.c_str());
    S.language = readString(ini, L"language", "en");
    S.model = _strtoui64(readString(ini, L"character", "0").c_str(), nullptr, 0);
    if (!S.model) S.model = S.host ? JASON : LUCIA;
    S.color = (uint32_t)_strtoui64(readString(ini, L"color", "0xFFFFFFFF").c_str(), nullptr, 0) | 0xFF;
    logf("settings: %s, name \"%s\", %s:%d, character 0x%016llX, colour %08X, language %s (%ls)", S.host ? "host" : "join",
         S.name.c_str(), S.address.c_str(), S.port, (unsigned long long)S.model, S.color, S.language.c_str(), ini.c_str());
}

// ---------------------------------------------------------------------------
// HUD texts (the five languages of the app)
// ---------------------------------------------------------------------------
enum Text { T_WAITING, T_CALLING, T_CONNECTED, T_PARTNER, T_HINT, T_HELP, T_UNKNOWN, T_NOBODY, T_TAG_ON, T_TAG_OFF, T_KEY, T_CHEATS_ON, T_CHEATS_OFF, T_WORLD_ON, T_WORLD_OFF, T_ACCOMPLICE, T_COUNT };
const char* const TEXTS[][T_COUNT] = {
    // en
    {"hosting on port %d - waiting for your partner", "calling %s:%d", "connected", "Partner",
     "Enter: message your partner · /help · Esc: close",
     "/tp go to your partner · /status · /tag name above the head · /clear · /wanted 0-5 · /duel · /no · F3 duel",
     "unknown command: %s", "no partner connected", "name above the head: shown", "name above the head: hidden",
     "F6: console", "the host lets you use the F4 menu", "F4 menu: the host has not allowed it",
     "shared world: you see the host's people and traffic", "too far from the host: your own town", "accomplice: the police are after you too"},
    // fr
    {"h\xC3\xB4te sur le port %d - en attente de ton partenaire", "appel de %s:%d", "connect\xC3\xA9", "Partenaire",
     "Entrée : message au partenaire · /help · Échap : fermer",
     "/tp rejoindre le partenaire · /status état · /tag nom au-dessus de la tête · /clear effacer · /wanted 0-5 · /duel · /no · F3 duel",
     "commande inconnue : %s", "aucun partenaire connecté", "nom au-dessus de la tête : affiché",
     "nom au-dessus de la tête : masqué", "F6 : console",
     "l’hôte t’autorise le menu F4", "menu F4 : l’hôte ne te l’a pas autorisé",
     "monde partagé : tu vois les passants et la circulation de l’hôte", "trop loin de l’hôte : ta propre ville", "complice : la police te recherche aussi"},
    // es
    {"anfitri\xC3\xB3n en el puerto %d - esperando a tu compa\xC3\xB1" "ero", "llamando a %s:%d", "conectado", "Compa\xC3\xB1" "ero",
     "Intro: mensaje a tu compañero · /help · Esc: cerrar",
     "/tp ir con tu compañero · /status estado · /tag nombre sobre la cabeza · /clear borrar · /wanted 0-5 · /duel · /no · F3 duel",
     "comando desconocido: %s", "ningún compañero conectado", "nombre sobre la cabeza: visible",
     "nombre sobre la cabeza: oculto", "F6: consola",
     "el anfitrión te permite el menú F4", "menú F4: el anfitrión no lo ha permitido",
     "mundo compartido: ves la gente y el tráfico del anfitrión", "demasiado lejos del anfitrión: tu propia ciudad", "cómplice: la policía también te busca"},
    // it
    {"host sulla porta %d - in attesa del tuo compagno", "chiamata a %s:%d", "connesso", "Compagno",
     "Invio: messaggio al compagno · /help · Esc: chiudi",
     "/tp raggiungi il compagno · /status stato · /tag nome sopra la testa · /clear cancella · /wanted 0-5 · /duel · /no · F3 duel",
     "comando sconosciuto: %s", "nessun compagno connesso", "nome sopra la testa: visibile",
     "nome sopra la testa: nascosto", "F6: console",
     "l’host ti consente il menu F4", "menu F4: l’host non lo ha consentito",
     "mondo condiviso: vedi i passanti e il traffico dell’host", "troppo lontano dall’host: la tua città", "complice: la polizia cerca anche te"},
    // ru
    {"\xD1\x85\xD0\xBE\xD1\x81\xD1\x82, \xD0\xBF\xD0\xBE\xD1\x80\xD1\x82 %d - \xD0\xBE\xD0\xB6\xD0\xB8\xD0\xB4\xD0\xB0\xD0\xBD\xD0\xB8\xD0\xB5 "
     "\xD0\xBF\xD0\xB0\xD1\x80\xD1\x82\xD0\xBD\xD1\x91\xD1\x80\xD0\xB0",
     "\xD0\xB2\xD1\x8B\xD0\xB7\xD0\xBE\xD0\xB2 %s:%d", "\xD0\xBF\xD0\xBE\xD0\xB4\xD0\xBA\xD0\xBB\xD1\x8E\xD1\x87\xD0\xB5\xD0\xBD\xD0\xBE",
     "\xD0\x9F\xD0\xB0\xD1\x80\xD1\x82\xD0\xBD\xD1\x91\xD1\x80",
     "Enter: сообщение партнёру · /help · Esc: закрыть",
     "/tp к партнёру · /status состояние · /tag имя над головой · /clear очистить · /wanted 0-5 · /duel · /no · F3 duel",
     "неизвестная команда: %s", "партнёр не подключён", "имя над головой: показано", "имя над головой: скрыто",
     "F6: консоль", "хост разрешил тебе меню F4", "меню F4: хост не разрешил",
     "общий мир: ты видишь прохожих и транспорт хоста", "слишком далеко от хоста: твой собственный город", "сообщник: полиция ищет и тебя"},
};

const char* tr(Text t) {
    int i = S.language == "fr" ? 1 : S.language == "es" ? 2 : S.language == "it" ? 3 : S.language == "ru" ? 4 : 0;
    return TEXTS[i][t];
}

// ---------------------------------------------------------------------------
// Network (receiving on a thread of its own; sending from the script)
// ---------------------------------------------------------------------------
double nowMs() {
    static LARGE_INTEGER f = [] { LARGE_INTEGER x; QueryPerformanceFrequency(&x); return x; }();
    LARGE_INTEGER c;
    QueryPerformanceCounter(&c);
    return c.QuadPart * 1000.0 / f.QuadPart;
}

struct Snapshot {
    double peerTime;  // the peer's clock (ms)
    float x, y, z, heading;
    uint8_t flags;
    uint64_t vehicle;
    float pitch, roll;
    float vx, vy, vz;  // m/s, measured in their game
    float ax, ay, az;  // where they aim
    uint8_t motion;
};

struct Peer {
    uint32_t weapon = 0;  // their weapon in hand, 0 bare hands
    int wanted = 0;
    int hour = -1, minute = 0;  // their game clock, -1 until it comes
    std::deque<ShotPacket> shots;  // for the fiber to fire
    std::deque<HitPacket> hits;    // health our character lost in their game, for the fiber to take
    bool known = false;
    sockaddr_in address{};
    std::string name;
    uint64_t model = 0;
    uint32_t color = 0xFFFFFFFF;
    double lastPacket = 0;  // local clock
    double offset = 0;      // local clock - peer clock (the fastest packet's)
    std::deque<Snapshot> poses;
    // Measures for the session log, counted since the last stats line (sessionTick).
    uint32_t rx = 0, rxBytes = 0, lost = 0, late = 0;
    uint16_t lastSeq = 0;
    bool seqKnown = false;
    double lastArrival = 0, maxGap = 0;       // ms between two packets, the longest
    double lastPose = 0, jitterSum = 0;       // poses come every 50 ms: how far from that, on average
    uint32_t jitterN = 0, worldIn = 0, hitsIn = 0;
    // Pings: the last one received, to echo it back, and what they measured.
    uint32_t pingSent = 0;
    double pingAt = 0;
    int rtt = -1, clock = 0;                  // ms; clock: their wall clock minus ours
    std::deque<uint16_t> acks, seen;          // reliable ids to acknowledge, and the last ones taken (once only)
    std::deque<DuelPacket> duels;             // duel steps, for the fiber
    std::deque<HeistPacket> heists;           // heist steps, for the fiber
    WeatherState weather{};                   // the host's, for the guest
} g_peer;

// A reliable packet's id, the first time it comes (receive thread, g_peerLock held). Acknowledged every time.
bool firstTime(uint16_t id) {
    g_peer.acks.push_back(id);
    for (uint16_t s : g_peer.seen)
        if (s == id) return false;
    g_peer.seen.push_back(id);
    while (g_peer.seen.size() > 128) g_peer.seen.pop_front();
    return true;
}
std::atomic<double> g_lastFrame{0};  // the script's last frame: in the pause menu it stops, the receive thread pings
void feedPush(const std::string& text, uint32_t color);
void acked(uint16_t id);
void send(const void* payload, size_t size, uint8_t type);
std::atomic<uint32_t> g_tx{0}, g_txBytes{0}, g_hitsOut{0};
std::mutex g_peerLock;

SOCKET g_sock = INVALID_SOCKET;
std::atomic<bool> g_running{false};
std::atomic<bool> g_threadDone{false};
HANDLE g_thread = nullptr;
sockaddr_in g_hostAddress{};  // when joining
uint16_t g_seq = 0;
const double PEER_TIMEOUT_MS = 5000;

bool openNetwork() {
    WSADATA w;
    if (WSAStartup(MAKEWORD(2, 2), &w) != 0) return false;
    g_sock = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP);
    if (g_sock == INVALID_SOCKET) return false;
    sockaddr_in local{};
    local.sin_family = AF_INET;
    local.sin_addr.s_addr = htonl(INADDR_ANY);
    local.sin_port = htons((u_short)(S.host ? S.port : S.localPort));
    if (bind(g_sock, (sockaddr*)&local, sizeof(local)) != 0) {
        logf("port %d already in use (error %d)", ntohs(local.sin_port), WSAGetLastError());
        return false;
    }
    DWORD timeout = 250;
    setsockopt(g_sock, SOL_SOCKET, SO_RCVTIMEO, (const char*)&timeout, sizeof(timeout));
    if (!S.host) {
        addrinfo hint{}, *res = nullptr;
        hint.ai_family = AF_INET;
        hint.ai_socktype = SOCK_DGRAM;
        char port[8];
        snprintf(port, sizeof(port), "%d", S.port);
        if (getaddrinfo(S.address.c_str(), port, &hint, &res) != 0 || !res) {
            logf("host address not found: %s", S.address.c_str());
            return false;
        }
        memcpy(&g_hostAddress, res->ai_addr, sizeof(g_hostAddress));
        freeaddrinfo(res);
    }
    return true;
}

bool sameAddress(const sockaddr_in& a, const sockaddr_in& b) {
    return a.sin_addr.s_addr == b.sin_addr.s_addr && a.sin_port == b.sin_port;
}

void answerQuery(const sockaddr_in& to, uint16_t seq) {
    InfoPacket info{};
    strncpy(info.name, S.name.c_str(), NAME_MAX - 1);
    info.maxPlayers = 2;
    {
        std::lock_guard<std::mutex> l(g_peerLock);
        info.players = (uint8_t)(g_peer.known && nowMs() - g_peer.lastPacket <= PEER_TIMEOUT_MS ? 2 : 1);
    }
    char buf[sizeof(PacketHeader) + sizeof(InfoPacket)];
    PacketHeader h{PROTOCOL_MAGIC, PROTOCOL_VERSION, PACKET_INFO, seq};
    memcpy(buf, &h, sizeof(h));
    memcpy(buf + sizeof(h), &info, sizeof(info));
    sendto(g_sock, buf, sizeof(buf), 0, (const sockaddr*)&to, sizeof(to));
}

// ---------------------------------------------------------------------------
// Meeting through home routers, with no port to open (rendezvous.h). The app reads SolanaOnline.net, written
// here: this socket's public address and whether the partner is there. For a host it writes SolanaOnline.peer:
// the public address of who asked to join. A packet sent there opens this side's router and firewall to them.
// shortcut: routers that give each destination another port (some mobile links) are not passed, open the port then.
// ---------------------------------------------------------------------------
const char* const STUN_HOSTS[][2] = {{"stun.l.google.com", "19302"}, {"stun.cloudflare.com", "3478"}};
sockaddr_in g_stun[2]{};
int g_stunCount = -1;  // -1: names not looked up yet
int g_stunTurn = 0;    // stays on the server that answered
std::string g_public, g_written;
sockaddr_in g_knock{};
bool g_knocking = false;
double g_nextStun = 0, g_nextFiles = 0, g_nextPunch = 0;

void rendezvousTick() {
    double t = nowMs();
    if (g_stunCount < 0) {
        g_stunCount = 0;
        for (auto& host : STUN_HOSTS) {
            addrinfo hint{}, *res = nullptr;
            hint.ai_family = AF_INET;
            hint.ai_socktype = SOCK_DGRAM;
            if (getaddrinfo(host[0], host[1], &hint, &res) == 0 && res) memcpy(&g_stun[g_stunCount++], res->ai_addr, sizeof(sockaddr_in));
            if (res) freeaddrinfo(res);
        }
        if (!g_stunCount) logf("no STUN server found: the public address stays unknown");
    }
    if (g_stunCount > 0 && t >= g_nextStun) {
        if (g_public.empty()) ++g_stunTurn;
        unsigned char ask[20], id[12];
        for (auto& b : id) b = (unsigned char)rand();
        stunRequest(ask, id);
        const sockaddr_in& to = g_stun[g_stunTurn % g_stunCount];
        sendto(g_sock, (const char*)ask, sizeof(ask), 0, (const sockaddr*)&to, sizeof(to));
        g_nextStun = t + (g_public.empty() ? 2000 : 15000);  // then it keeps the router's door open
    }
    bool linked;
    {
        std::lock_guard<std::mutex> l(g_peerLock);
        linked = g_peer.known && t - g_peer.lastPacket <= PEER_TIMEOUT_MS;
    }
    if (t >= g_nextFiles) {
        g_nextFiles = t + 1000;
        std::string now = "public=" + g_public + "\npartner=" + (linked ? "1" : "0") + "\n";
        if (now != g_written)
            if (FILE* f = _wfopen((g_dir + L"\\SolanaOnline.net").c_str(), L"w")) {
                fputs(now.c_str(), f);
                fclose(f);
                g_written = now;
            }
        if (S.host) {
            char text[64] = "";
            if (FILE* f = _wfopen((g_dir + L"\\SolanaOnline.peer").c_str(), L"r")) {
                fgets(text, sizeof(text), f);
                fclose(f);
            }
            unsigned char ip[4];
            int port = 0;
            sockaddr_in to{};
            bool asked = parseEndpoint(text, ip, port);
            if (asked) {
                to.sin_family = AF_INET;
                memcpy(&to.sin_addr, ip, 4);
                to.sin_port = htons((u_short)port);
                if (!g_knocking || !sameAddress(to, g_knock)) logf("someone asks to join from %d.%d.%d.%d:%d: opening the way", ip[0], ip[1], ip[2], ip[3], port);
                g_knock = to;
            }
            g_knocking = asked;
        }
    }
    if (S.host && g_knocking && !linked && t >= g_nextPunch) {
        PacketHeader h{PROTOCOL_MAGIC, PROTOCOL_VERSION, PACKET_PUNCH, 0};
        sendto(g_sock, (const char*)&h, sizeof(h), 0, (const sockaddr*)&g_knock, sizeof(g_knock));
        g_nextPunch = t + 500;
    }
}

std::atomic<bool> g_cheatsAllowed{false};  // guest: the host's word on ViceMenu, false until it comes
void receiveWorld(const char* data, int size, double t);
// Vehicle parts received (PACKET_LOOK), by vehicle (LOOK_MY_CAR: the partner's own car), under g_peerLock.
struct LookIn {
    std::vector<uint32_t> parts;
    uint32_t version = 0;  // bumped when they change, so the fiber puts them on again
};
std::unordered_map<uint16_t, LookIn> g_looksIn;
void queueWorldHit(const HitPacket& p);
DWORD WINAPI receiveThread(LPVOID) {
    char buf[1500];
    while (g_running) {
        rendezvousTick();
        // In the pause menu the script stops, and so would our packets: the partner would think us gone after 5 s.
        // A ping from here keeps the link (no native called on this thread). Our character simply stands still there.
        static double nextPausePing = 0;
        double tick = nowMs();
        if (g_lastFrame > 0 && tick - g_lastFrame > 1500 && tick >= nextPausePing) {
            nextPausePing = tick + 1000;
            PingPacket pg{};
            pg.sent = (uint32_t)wallMs();
            pg.session = g_session;
            send(&pg, sizeof(pg), PACKET_PING);
        }
        sockaddr_in from{};
        int len = sizeof(from);
        int n = recvfrom(g_sock, buf, sizeof(buf), 0, (sockaddr*)&from, &len);
        if (n < (int)sizeof(PacketHeader)) continue;
        if ((unsigned char)buf[0] == 0x01 && buf[1] == 0x01) {  // a STUN answer, taken from the servers asked only
            bool known = false;
            for (int i = 0; i < g_stunCount; ++i) known = known || sameAddress(from, g_stun[i]);
            std::string seen = known ? stunParse((const unsigned char*)buf, n) : "";
            if (!seen.empty() && seen != g_public) {
                g_public = seen;
                logf("public address: %s", seen.c_str());
            }
            continue;
        }
        PacketHeader h;
        memcpy(&h, buf, sizeof(h));
        if (h.magic != PROTOCOL_MAGIC || h.version != PROTOCOL_VERSION) continue;
        if (h.type == PACKET_QUERY) {  // the app's server list: only a host answers, and to anyone
            if (S.host) answerQuery(from, h.seq);
            continue;
        }
        if (!S.host && !sameAddress(from, g_hostAddress)) continue;  // a joiner only listens to its host
        double t = nowMs();
        std::lock_guard<std::mutex> l(g_peerLock);
        bool samePeer = g_peer.known && sameAddress(from, g_peer.address);
        bool free = !g_peer.known || t - g_peer.lastPacket > PEER_TIMEOUT_MS;
        if (!samePeer) {
            if (!free || h.type != PACKET_HELLO) continue;  // one seat for now
            g_peer = Peer{};
            g_peer.known = true;
            g_looksIn.clear();
            if (S.host) {  // a new game: a new id, that the pings hand to the guest
                uint64_t id = 0;
                while (!id) id = ((uint64_t)rand() << 48) ^ ((uint64_t)rand() << 32) ^ ((uint64_t)rand() << 16) ^ (uint64_t)rand() ^ wallMs();
                g_session = id;
            }
            g_peer.address = from;
            g_peer.offset = 1e18;
            char ip[32];
            inet_ntop(AF_INET, &from.sin_addr, ip, sizeof(ip));
            logf("partner arrived from %s:%d", ip, ntohs(from.sin_port));
        }
        g_peer.lastPacket = t;
        ++g_peer.rx;
        g_peer.rxBytes += (uint32_t)n;
        if (g_peer.seqKnown) {
            int16_t step = (int16_t)(h.seq - g_peer.lastSeq);
            if (step > 1 && step < 1000) g_peer.lost += step - 1;  // a gap in the numbers: packets that never came
            else if (step <= 0) ++g_peer.late;                    // came after a later one
        }
        if (!g_peer.seqKnown || (int16_t)(h.seq - g_peer.lastSeq) > 0) g_peer.lastSeq = h.seq;
        g_peer.seqKnown = true;
        if (g_peer.lastArrival > 0) g_peer.maxGap = std::max(g_peer.maxGap, t - g_peer.lastArrival);
        g_peer.lastArrival = t;
        if (h.type == PACKET_PING && n >= (int)(sizeof(PacketHeader) + sizeof(PingPacket))) {
            PingPacket p;
            memcpy(&p, buf + sizeof(PacketHeader), sizeof(p));
            uint32_t now = (uint32_t)wallMs();
            if (p.echo) {
                int rtt = (int)(now - p.echo - p.hold);
                if (rtt >= 0 && rtt < 10000) {
                    g_peer.rtt = rtt;
                    g_peer.clock = (int)(p.sent + rtt / 2 - now);
                }
            }
            g_peer.pingSent = p.sent;
            g_peer.pingAt = t;
            if (!S.host && p.session && p.session != g_session) g_session = p.session;  // the host's game names it
        }
        if (h.type == PACKET_HELLO && n >= (int)(sizeof(PacketHeader) + sizeof(HelloPacket))) {
            HelloPacket p;
            memcpy(&p, buf + sizeof(PacketHeader), sizeof(p));
            p.name[NAME_MAX - 1] = 0;
            if (g_peer.name != p.name || g_peer.model != p.model)
                logf("partner is \"%s\", character 0x%016llX", p.name, (unsigned long long)p.model);
            g_peer.name = p.name;
            g_peer.model = p.model;
            g_peer.color = p.color | 0xFF;  // never invisible
        } else if (h.type == PACKET_POSE && n >= (int)(sizeof(PacketHeader) + sizeof(PosePacket))) {
            PosePacket p;
            memcpy(&p, buf + sizeof(PacketHeader), sizeof(p));
            if (!std::isfinite(p.x) || !std::isfinite(p.y) || !std::isfinite(p.z) || !std::isfinite(p.heading) ||
                !std::isfinite(p.pitch) || !std::isfinite(p.roll) || !std::isfinite(p.vx) || !std::isfinite(p.vy) ||
                !std::isfinite(p.vz) || !std::isfinite(p.ax) || !std::isfinite(p.ay) || !std::isfinite(p.az)) continue;
            double d = t - p.timeMs;
            if (d < g_peer.offset) g_peer.offset = d;
            if (g_peer.lastPose > 0) { g_peer.jitterSum += std::fabs(t - g_peer.lastPose - 50.0); ++g_peer.jitterN; }
            g_peer.lastPose = t;
            if (!g_peer.poses.empty() && p.timeMs <= g_peer.poses.back().peerTime) continue;  // old or duplicate
            g_peer.poses.push_back({(double)p.timeMs, p.x, p.y, p.z, p.heading, p.flags, p.vehicle, p.pitch, p.roll,
                                    p.vx, p.vy, p.vz, p.ax, p.ay, p.az, p.motion});
            while (g_peer.poses.size() > 64) g_peer.poses.pop_front();
        } else if (h.type == PACKET_CHAT && n >= (int)(sizeof(PacketHeader) + sizeof(ChatPacket))) {
            ChatPacket p;
            memcpy(&p, buf + sizeof(PacketHeader), sizeof(p));
            p.text[CHAT_MAX - 1] = 0;
            for (char* c = p.text; *c; ++c)
                if ((unsigned char)*c < 0x20) *c = ' ';  // one line, whatever they sent
            if (!p.text[0]) continue;
            if (n >= (int)(sizeof(PacketHeader) + sizeof(SayPacket))) {
                uint16_t id;
                memcpy(&id, buf + sizeof(PacketHeader) + offsetof(SayPacket, id), sizeof(id));
                if (!firstTime(id)) continue;
            }
            std::string said = (g_peer.name.empty() ? tr(T_PARTNER) : g_peer.name) + ": " + p.text;
            consolePrint(said, g_peer.color);
            feedPush(said, g_peer.color);  // seen with the console closed too
        } else if (h.type == PACKET_DUEL && n >= (int)(sizeof(PacketHeader) + sizeof(DuelPacket))) {
            DuelPacket p;
            memcpy(&p, buf + sizeof(PacketHeader), sizeof(p));
            if (!std::isfinite(p.x) || !std::isfinite(p.y) || !std::isfinite(p.z)) continue;
            if (firstTime(p.id) && g_peer.duels.size() < 16) g_peer.duels.push_back(p);
        } else if (h.type == PACKET_HEIST && n >= (int)(sizeof(PacketHeader) + sizeof(HeistPacket))) {
            HeistPacket p;
            memcpy(&p, buf + sizeof(PacketHeader), sizeof(p));
            if (!std::isfinite(p.x) || !std::isfinite(p.y) || !std::isfinite(p.z)) continue;
            if (firstTime(p.id) && g_peer.heists.size() < 16) g_peer.heists.push_back(p);
        } else if (h.type == PACKET_ACK && n >= (int)(sizeof(PacketHeader) + sizeof(AckPacket))) {
            AckPacket p;
            memcpy(&p, buf + sizeof(PacketHeader), sizeof(p));
            acked(p.id);
        } else if (h.type == PACKET_STATE && n >= (int)(sizeof(PacketHeader) + sizeof(StatePacket))) {
            StatePacket p;
            memcpy(&p, buf + sizeof(PacketHeader), sizeof(p));
            g_peer.weapon = p.weapon;
            g_peer.wanted = p.wanted > 5 ? 5 : p.wanted;
            if (p.hour < 24 && p.minute < 60) g_peer.hour = p.hour, g_peer.minute = p.minute;
            if (n >= (int)(sizeof(PacketHeader) + sizeof(StatePacket) + sizeof(WeatherState))) {
                WeatherState w;
                memcpy(&w, buf + sizeof(PacketHeader) + sizeof(StatePacket), sizeof(w));
                if (std::isfinite(w.blend) && w.blend >= 0 && w.blend <= 1) g_peer.weather = w;
            }
            bool allowed = (p.flags & STATE_CHEATS) != 0;
            if (!S.host && allowed != g_cheatsAllowed) {
                g_cheatsAllowed = allowed;
                showNotification(tr(allowed ? T_CHEATS_ON : T_CHEATS_OFF));
                logf("the host %s the F4 menu", allowed ? "allows" : "forbids");
            }
        } else if (h.type == PACKET_SHOT && n >= (int)(sizeof(PacketHeader) + sizeof(ShotPacket))) {
            ShotPacket p;
            memcpy(&p, buf + sizeof(PacketHeader), sizeof(p));
            if (!std::isfinite(p.x) || !std::isfinite(p.y) || !std::isfinite(p.z)) continue;
            if (g_peer.shots.size() < 8) g_peer.shots.push_back(p);
        } else if (h.type == PACKET_HIT && n >= (int)(sizeof(PacketHeader) + sizeof(HitPacket))) {
            HitPacket p;
            memcpy(&p, buf + sizeof(PacketHeader), sizeof(p));
            if (p.reserved == HIT_TAKEN && S.host && p.target != 0 && p.target != HIT_YOUR_CAR) { queueWorldHit(p); continue; }
            if (p.amount == 0 || p.amount > 1000) continue;
            ++g_peer.hitsIn;
            if (p.target == 0 || p.target == HIT_YOUR_CAR) { if (g_peer.hits.size() < 16) g_peer.hits.push_back(p); }
            else queueWorldHit(p);
        } else if (h.type == PACKET_LOOK && n >= (int)(sizeof(PacketHeader) + 4)) {
            LookPacket p{};
            memcpy(&p, buf + sizeof(PacketHeader), std::min((size_t)(n - (int)sizeof(PacketHeader)), sizeof(p)));
            if (p.count > LOOK_MAX || n < (int)(sizeof(PacketHeader) + 4 + 4 * p.count)) continue;
            if (g_looksIn.size() > 600) g_looksIn.clear();  // the host's numbers only grow: forget the old ones now and then
            LookIn& L = g_looksIn[p.id];
            std::vector<uint32_t> parts(p.parts, p.parts + p.count);
            if (parts != L.parts) { L.parts.swap(parts); ++L.version; }
        } else if (h.type == PACKET_WORLD) {
            receiveWorld(buf + sizeof(PacketHeader), n - (int)sizeof(PacketHeader), t);
        } else if (h.type == PACKET_BYE) {
            logf("partner left");
            g_peer.lastPacket = 0;
        }
    }
    g_threadDone = true;
    return 0;
}

void send(const void* payload, size_t size, uint8_t type) {
    sockaddr_in to;
    if (S.host) {
        std::lock_guard<std::mutex> l(g_peerLock);
        if (!g_peer.known) return;
        to = g_peer.address;
    } else {
        to = g_hostAddress;
    }
    char buf[1500];
    if (size > sizeof(buf) - sizeof(PacketHeader)) return;
    PacketHeader h{PROTOCOL_MAGIC, PROTOCOL_VERSION, type, g_seq++};
    memcpy(buf, &h, sizeof(h));
    if (size) memcpy(buf + sizeof(h), payload, size);
    sendto(g_sock, buf, (int)(sizeof(h) + size), 0, (sockaddr*)&to, sizeof(to));
    ++g_tx;
    g_txBytes += (uint32_t)(sizeof(h) + size);
    if (type == PACKET_HIT) ++g_hitsOut;
}

// ---------------------------------------------------------------------------
// The partner's pose at render time
// ---------------------------------------------------------------------------
// This build gives headings and rotations in radians (ViceHook's README, LuzLink's notes), maybe degrees elsewhere:
// a value past 2π can only be degrees. shortcut: a heading under 6.3 degrees is taken for radians, a few frames off.
float lerpAngle(float a, float b, float t) {
    float turn = std::fabs(a) > 6.3f || std::fabs(b) > 6.3f ? 360.f : 6.2831853f;
    float d = std::fmod(b - a + turn * 1.5f, turn) - turn / 2;
    return a + d * t;
}
float rad(float a) { return std::fabs(a) > 6.3f ? a * 3.14159265f / 180.f : a; }

struct View {
    bool present = false;  // a partner who talks
    bool posed = false;    // and a position to show
    std::string name;
    uint64_t model = 0;
    uint32_t color = 0xFFFFFFFF;
    float x, y, z, heading, pitch = 0, roll = 0;
    float vx = 0, vy = 0, vz = 0;  // m/s, as measured in their game around the moment shown
    float ax = 0, ay = 0, az = 0;  // where they aim, while aiming
    bool aiming = false;
    bool entering = false, enterYours = false, ragdoll = false;  // MOTION_*, from their latest pose
    int enterSeat = -1;
    bool late = false;             // no pose yet for the moment shown: carried on, or held
    uint8_t flags = 0;
    uint64_t vehicle = 0;
    uint32_t weapon = 0;
    int wanted = 0;
};

View partnerView() {
    View v;
    double t = nowMs();
    std::lock_guard<std::mutex> l(g_peerLock);
    if (!g_peer.known || t - g_peer.lastPacket > PEER_TIMEOUT_MS) return v;
    v.present = true;
    v.name = g_peer.name.empty() ? tr(T_PARTNER) : g_peer.name;
    v.model = g_peer.model;
    v.color = g_peer.color;
    v.weapon = g_peer.weapon;
    v.wanted = g_peer.wanted;
    auto& q = g_peer.poses;
    if (q.empty()) return v;
    double target = t - g_peer.offset - S.delayMs;  // in the peer's clock
    const Snapshot* a = nullptr;
    const Snapshot* b = nullptr;
    for (size_t i = 0; i + 1 < q.size(); ++i)
        if (q[i].peerTime <= target && target <= q[i + 1].peerTime) { a = &q[i]; b = &q[i + 1]; }
    if (a && b) {
        float k = (float)((target - a->peerTime) / (b->peerTime - a->peerTime));
        v.vx = a->vx + (b->vx - a->vx) * k; v.vy = a->vy + (b->vy - a->vy) * k; v.vz = a->vz + (b->vz - a->vz) * k;
        v.x = a->x + (b->x - a->x) * k;
        v.y = a->y + (b->y - a->y) * k;
        v.z = a->z + (b->z - a->z) * k;
        v.heading = lerpAngle(a->heading, b->heading, k);
        v.pitch = lerpAngle(a->pitch, b->pitch, k);
        v.roll = lerpAngle(a->roll, b->roll, k);
        v.flags = b->flags;
        v.vehicle = b->vehicle;
    } else if (target > q.back().peerTime && q.size() >= 2) {
        // Late packet: carry on at their last speed, half a second at most (a stop then a jump is what one sees).
        v.late = true;
        const Snapshot& d = q.back();
        float s = (float)(std::min(target - d.peerTime, 500.0) / 1000.0);
        v.vx = d.vx; v.vy = d.vy; v.vz = d.vz;
        v.x = d.x + d.vx * s;
        v.y = d.y + d.vy * s;
        v.z = d.z + d.vz * s;
        v.heading = d.heading;
        v.pitch = d.pitch; v.roll = d.roll;
        v.flags = d.flags;
        v.vehicle = d.vehicle;
    } else {
        const Snapshot& d = target > q.back().peerTime ? q.back() : q.front();
        v.x = d.x; v.y = d.y; v.z = d.z; v.heading = d.heading; v.flags = d.flags;
        v.pitch = d.pitch; v.roll = d.roll; v.vehicle = d.vehicle;
    }
    // The aim, from the latest pose: raised the render delay early, which nobody sees.
    const Snapshot& last = q.back();
    v.aiming = (last.motion & MOTION_AIM) != 0;
    v.ax = last.ax; v.ay = last.ay; v.az = last.az;
    // What they start doing, from the latest pose too: the body starts with them, not a render delay later.
    v.entering = (last.motion & MOTION_ENTERING) != 0;
    v.enterYours = (last.motion & MOTION_YOUR_CAR) != 0;
    v.enterSeat = ((last.flags >> POSE_SEAT_SHIFT) & 15) - 2;
    v.ragdoll = (last.motion & MOTION_RAGDOLL) != 0;
    v.posed = true;
    return v;
}

// ---------------------------------------------------------------------------
// The script (a ViceHook fiber on the game's script thread)
// ---------------------------------------------------------------------------
std::atomic<bool> g_teleportAsked{false};

Ped g_body;
uint64_t g_bodyModel = 0;
bool g_bodyVisible = false;
bool g_walking = false;
double g_nextSpawnTry = 0;
Vehicle g_car;
uint64_t g_carModel = 0;
bool g_seated = false;
bool g_riding = false;     // the body sits in OUR vehicle (the partner rides with us)
uint32_t g_bodyWeapon = 0;
bool g_bodyHunted = false;  // in the player's relationship group, for the police  // what the body holds, as last asked
double g_nextArmTry = 0;

// The partner's weapon in the body's hands. Given the way the game's weapon cheats give one (ViceHook's giveWeapon),
// then drawn; bare hands put it away.
void arm(const View& v) {
    if (!g_body.valid() || !g_bodyVisible || g_seated || g_riding || v.weapon == g_bodyWeapon || nowMs() < g_nextArmTry) return;
    if (v.weapon) {
        if (!giveWeapon(g_body, v.weapon)) {
            logf("the game refused the partner's weapon 0x%08X; retrying in 5 s", v.weapon);
            g_nextArmTry = nowMs() + 5000;
            return;
        }
        WEAPON::SET_CURRENT_PED_WEAPON(g_body, v.weapon, TRUE, 0, FALSE, FALSE, 0);
        logf("partner holds weapon 0x%08X", v.weapon);
    } else {
        WEAPON::SET_CURRENT_PED_WEAPON(g_body, WEAPON::_GET_DEFAULT_UNARMED_WEAPON_HASH(g_body), TRUE, 0, FALSE, FALSE, 0);
        vh::invoke<void>(0x21C39C1303337791ull, g_body, 2, TRUE);  // _HIDE_PED_WEAPONS: alone, the above leaves it in hand (ReVIvedMP's notes)
        logf("partner put their weapon away");
    }
    g_bodyWeapon = v.weapon;
}

// While both are wanted (each by their own crimes, or one as the other's accomplice), this game's police go after
// the partner's character too: it joins the player's relationship group, the one they hunt, and leaves it once
// either is clear. A partner wanted alone is left alone here: their police are in their own game.
void hunted(Ped me, const View& v) {
    if (!g_body.valid()) return;
    bool want = PLAYER::GET_PLAYER_WANTED_LEVEL(me) > 0 && v.wanted > 0;
    if (want == g_bodyHunted) return;
    PED::SET_PED_RELATIONSHIP_GROUP_HASH(g_body, want ? PED::GET_PED_RELATIONSHIP_GROUP_HASH(me)
                                                      : PED::GET_PED_RELATIONSHIP_GROUP_DEFAULT_HASH(g_body));
    g_bodyHunted = want;
    logf(want ? "police hunt the partner's character too" : "police leave the partner's character");
}

// The partner's shots, fired from the body towards where theirs went: tracer, sound and impact, no damage.
// shortcut: no damage, as the people they hit live in their world, not in ours; the same in both would need them synced
void fireShots() {
    std::deque<ShotPacket> shots;
    {
        std::lock_guard<std::mutex> l(g_peerLock);
        shots.swap(g_peer.shots);
    }
    if (!g_body.valid() || !g_bodyVisible) return;
    Vector3 at = ENTITY::GET_ENTITY_COORDS(g_body, FALSE);
    float h = rad(ENTITY::GET_ENTITY_HEADING(g_body));
    for (const ShotPacket& s : shots) {
        Vector3 from = at, to;
        from.x += -std::sin(h) * 0.6f; from.y += std::cos(h) * 0.6f; from.z += 0.45f;  // in front of the chest
        to.x = s.x; to.y = s.y; to.z = s.z;
        MISC::SHOOT_SINGLE_BULLET_BETWEEN_COORDS(from, to, 0, TRUE, s.weapon, g_body, TRUE, -1.0f, FALSE);
    }
}
double g_nextCarTry = 0;

// The 64-bit model key (natives.h types GET_ENTITY_MODEL as 32-bit).
uint64_t modelOf(Entity e) { return vh::invoke<uint64_t>(0x6DEF2C9A2589560Cull, e); }

float dist2(const Vector3& a, float x, float y) { return (a.x - x) * (a.x - x) + (a.y - y) * (a.y - y); }

// GET_ENTITY_SPEED_VECTOR(entity, FALSE): world velocity, m/s (natives.h types its first argument as a vector).
Vector3 speedOf(Entity e) { return vh::invoke<Vector3>(0x95BE623A0D24F67Eull, e, FALSE); }

// DELETE_ENTITY takes the reference by address, as in GTA V. If the game keeps it anyway, it is hidden.
void removeEntity(Entity& e) {
    if (e.valid() && ENTITY::DOES_ENTITY_EXIST(e)) {
        ENTITY::SET_ENTITY_AS_MISSION_ENTITY(e, TRUE, TRUE);
        Entity copy = e;
        ENTITY::DELETE_ENTITY(reinterpret_cast<Any>(&copy));
        if (ENTITY::DOES_ENTITY_EXIST(e)) {
            ENTITY::SET_ENTITY_VISIBLE(e, FALSE);
            ENTITY::SET_ENTITY_COLLISION(e, FALSE, FALSE, FALSE);
            ENTITY::SET_ENTITY_AS_NO_LONGER_NEEDED(reinterpret_cast<Any>(&copy));  // the game may clear it later
            logf("the game kept an entity it was asked to delete: hidden instead");
        }
    }
    e = Entity{};
}

// ---- spawning without stopping the mod ------------------------------------
// ViceHook's spawn waits, frame after frame, in the calling script until the game has streamed the model in. Called
// from scriptMain, the whole mod stood still meanwhile: no pose sent (the guest's body jerked in the host's game,
// silences of 400-600 ms), the copies frozen, the partner's car "full bug" the moment they got in (14/12/2026).
// A second script of ours does that waiting. Both run as fibers on the game's script thread, one after the other,
// so these queues need no lock.
struct SpawnJob {
    uint16_t id;      // the copy's (the host's number), or JOB_PARTNER_CAR
    uint8_t kind;     // WORLD_PED or WORLD_VEHICLE
    uint64_t model;
    Vector3 pos;
    float heading;
    Entity e;
    bool ok;
};
constexpr uint16_t JOB_PARTNER_CAR = 0;  // the host's numbers start at 1
std::deque<SpawnJob> g_spawnTodo, g_spawnDone;
int g_spawnBusy = 0;  // taken by the spawner, not done yet

void spawnerMain() {
    for (;;) {
        if (!g_spawnTodo.empty()) {
            SpawnJob j = g_spawnTodo.front();
            g_spawnTodo.pop_front();
            ++g_spawnBusy;
            j.ok = j.kind == WORLD_VEHICLE ? spawnVehicle(j.model, j.pos, j.heading, &j.e) : spawnPed(j.model, j.pos, j.heading, &j.e);
            --g_spawnBusy;
            g_spawnDone.push_back(j);
        }
        WAIT(0);
    }
}

bool spawnQueued(uint16_t id) {
    for (const SpawnJob& j : g_spawnTodo) if (j.id == id) return true;
    return false;
}

bool g_carWrecked = false;
uint64_t g_carWanted = 0;  // the model the partner drives now, 0 on foot: a spawned car of another model is not kept
bool g_carAsked = false;   // the partner's car is with the spawner
uint32_t g_carLookVersion = 0;  // of the parts put on the partner's car (applyLooks)
int g_carHealth = -1;     // the partner car's health as last read (vehicleHit)
float g_carBody = 1; // the partner's car blew up in their game, and so did our copy

// Our own player, if sitting in the partner's car (riding with them): out of it before it goes.
void stepOutOf(Vehicle car) {
    Ped me = PLAYER::PLAYER_PED_ID();
    if (!PED::IS_PED_IN_ANY_VEHICLE(me, FALSE, FALSE, FALSE) || PED::GET_VEHICLE_PED_IS_USING(me, FALSE) != car) return;
    Vector3 at = ENTITY::GET_ENTITY_COORDS(car, FALSE);
    float h = rad(ENTITY::GET_ENTITY_HEADING(car));
    at.x += std::cos(h) * 2.2f; at.y += std::sin(h) * 2.2f;  // beside the car, on the right
    ENTITY::SET_ENTITY_COORDS(me, at, FALSE, FALSE, FALSE, FALSE, 0.0f);
    logf("the partner's car went: we stepped out of it");
}

Vehicle g_myCar;             // the car we last sent poses of: the partner keeps a copy of it, parked where we left it
Vehicle g_boardCar;          // the body's getting in: the car, the seat, and when its task was given (0: none)
int g_boardSeat = -1;
double g_boardAt = 0;
bool g_boardGaveUp = false;  // that task ran out: no other until the partner stops getting in
double g_enterSeen = -1e9;   // when the partner was last seen getting in
double g_leaveAt = 0;        // the body's getting out: when its task was given (0: none)
double g_outSince = 0;       // since when the body is out of the seat it should be in (0: it is in)

bool inCar(Ped p, Vehicle car) {
    return PED::IS_PED_IN_ANY_VEHICLE(p, FALSE, FALSE, FALSE) && PED::GET_VEHICLE_PED_IS_USING(p, FALSE) == car;
}

// Out of a seat at once. Moving a seated ped by SET_ENTITY_COORDS takes it out (the game has a KEEP_VEHICLE variant).
void seatOut(const Vector3& at) {
    if (!g_body.valid()) return;
    ENTITY::SET_ENTITY_COORDS(g_body, at, FALSE, FALSE, FALSE, FALSE, 0.0f);
    if (PED::IS_PED_IN_ANY_VEHICLE(g_body, FALSE, FALSE, FALSE)) {
        // Still seated: a fresh body on foot, follow() makes it at once.
        logf("partner body stuck in the vehicle: making a new one");
        removeEntity(g_body);
        g_bodyVisible = g_walking = false;
    }
}

// The partner is out of their car: it stays where they left it, as in their game. Removed with them (until 0.5.5),
// it vanished under the eyes of whoever stood by, was only ever seen with its owner in it, and came back from
// nowhere when they got in again (15/12/2026).
void parkCar() {
    g_carWanted = 0;  // a car still with the spawner goes when it comes
    g_leaveAt = g_outSince = g_boardAt = 0;
    if (!g_car.valid() || !g_seated) return;
    g_seated = false;
    if (ENTITY::DOES_ENTITY_EXIST(g_car) && !g_carWrecked) {
        VEHICLE::SET_VEHICLE_INDIVIDUAL_DOORS_LOCKED(g_car, 0, 1);  // nobody at the wheel: one may take it (takeOver)
        VEHICLE::SET_VEHICLE_ENGINE_ON(g_car, FALSE, TRUE, FALSE);
    }
    logf("partner left their vehicle: it stays parked");
}

// The partner's car goes for good: they left the game, or drive another one.
void removeCar() {
    g_carWanted = 0;
    g_leaveAt = g_outSince = g_boardAt = 0;
    if (!g_car.valid()) return;
    stepOutOf(g_car);
    // Out of the seat first: hidden with the car, the body would stay in it, invisible, with its name floating.
    if (g_seated && ENTITY::DOES_ENTITY_EXIST(g_car)) {
        Vector3 at = ENTITY::GET_ENTITY_COORDS(g_car, FALSE);
        at.z += 1.0f;
        seatOut(at);
    }
    removeEntity(g_car);
    g_seated = g_carWrecked = false;
    logf("the partner's vehicle is gone");
}

// The body gets out as the real one did (after LuzLink's puppet, MIT): the game's own task opens the door. Three
// seconds at most, and at once when the partner is already away from the car. True while it climbs out.
bool climbingOut(Vehicle car, const Vector3& pos) {
    double t = nowMs();
    bool inside = PED::IS_PED_IN_ANY_VEHICLE(g_body, FALSE, FALSE, FALSE);
    if (inside && ENTITY::DOES_ENTITY_EXIST(car) && dist2(ENTITY::GET_ENTITY_COORDS(car, FALSE), pos.x, pos.y) < 8.f * 8.f) {
        if (g_leaveAt == 0) {
            TASK::TASK_LEAVE_VEHICLE(g_body, car, 0, Entity{}, 0, 0);
            g_leaveAt = t;
        }
        if (t - g_leaveAt < 3000) return true;
    }
    if (inside) seatOut(pos);
    g_leaveAt = 0;
    return false;
}

// The body gets in as the real one does (after LuzLink's boarding, MIT): the game's own task walks it to the door and
// opens it, six seconds at most. Not when the car already drives, is far, or its seat is taken: then the caller
// puts it in the seat, as before. True while it gets in.
bool boarding(Vehicle car, int seat, float speed) {
    double t = nowMs();
    if (g_boardGaveUp || speed >= 1.5f || !ENTITY::DOES_ENTITY_EXIST(car) || ENTITY::IS_ENTITY_DEAD(car)) return false;
    Vector3 a = ENTITY::GET_ENTITY_COORDS(g_body, FALSE), c = ENTITY::GET_ENTITY_COORDS(car, FALSE);
    if (dist2(a, c.x, c.y) > 7.5f * 7.5f || std::fabs(a.z - c.z) > 4.f) return false;
    Ped there = VEHICLE::GET_PED_IN_VEHICLE_SEAT(car, seat);
    if (there.valid() && there != g_body && PED::IS_PED_A_PLAYER(there)) return false;  // never pulls a player out
    if (g_boardAt == 0 || g_boardCar != car || g_boardSeat != seat) {
        TASK::CLEAR_PED_TASKS(g_body, FALSE, FALSE);
        ENTITY::FREEZE_ENTITY_POSITION(g_body, FALSE);
        g_walking = false;
        if (car == g_car) VEHICLE::SET_VEHICLE_INDIVIDUAL_DOORS_LOCKED(car, 0, 1);  // its own door, locked while it drove
        TASK::TASK_ENTER_VEHICLE(g_body, car, 6000, seat, 2.0f, 1);
        g_boardCar = car; g_boardSeat = seat; g_boardAt = t;
        logf("the partner's body gets into a vehicle (seat %d)", seat);
        return true;
    }
    if (t - g_boardAt > 6000) {  // the task ran out: it cannot hold the body outside
        TASK::CLEAR_PED_TASKS_IMMEDIATELY(g_body, FALSE, FALSE);
        g_boardAt = 0;
        g_boardGaveUp = true;
        return false;
    }
    return true;
}

void hideBody() {
    removeCar();
    if (!g_body.valid() || !g_bodyVisible) return;
    ENTITY::SET_ENTITY_VISIBLE(g_body, FALSE);
    ENTITY::SET_ENTITY_COLLISION(g_body, FALSE, FALSE, FALSE);
    g_bodyVisible = false;
    logf("partner body hidden");
}

// The body is not invincible: what it loses goes to the real partner, and it is healed at once (bodyHits).
// SET_ENTITY_MAX_HEALTH does nothing here (the max stayed 200 whatever was asked, 14/12/2026), so a shot that takes
// more than a full health kills the body: the hit goes all the same, and a new body is made.
bool g_bodyDead = false;
double g_bodyShownAt = 0;  // hits are not counted in the first moments (bodyHits)

void prepareBody(Ped p) {
    PED::SET_BLOCKING_OF_NON_TEMPORARY_EVENTS(p, TRUE);
    PED::SET_PED_CAN_RAGDOLL(p, FALSE);
    PED::SET_PED_CAN_RAGDOLL_FROM_PLAYER_IMPACT(p, FALSE);
    // Frozen: left to the game's physics, the body fell a little between two frames and trembled where it stood.
    // shortcut: a hot reload (Insert) leaves the previous body standing there until the game restarts; ViceHook
    // tells a plugin nothing when it unloads it. Delete it there once it does.
    ENTITY::FREEZE_ENTITY_POSITION(p, TRUE);
}

uint32_t g_snaps = 0;  // copied cars put back in place since the last stats line: a jump the player sees

// A copied vehicle follows the real one by its speed, not by being put there: it stays a physical car, that one can
// bump into and ride in. After ReVIvedMP's design (ideas only, GPL): the real one's speed plus half a second to close
// the gap (6 m/s at most), and it turns by its rate of turn, never by setting its heading each frame (that jerked
// the car and killed its speed: the copies seen jumping on 14/12/2026). Pitch and roll are the game's physics.
// More than 10 m off (a teleport, a crash undone), it is put back in place.
struct Steer {
    float lastH = 0;
    double lastT = 0;
    bool started = false;
};

float clampf(float x, float lo, float hi) { return std::fmax(lo, std::fmin(hi, x)); }

void steer(Entity car, Steer& s, const Vector3& pos, float pitch, float roll, float heading, float vx, float vy, float vz, double t) {
    heading = rad(heading);
    Vector3 at = ENTITY::GET_ENTITY_COORDS(car, FALSE), vel;
    float dx = pos.x - at.x, dy = pos.y - at.y, dz = pos.z - at.z, speed = std::hypot(vx, vy);
    // The real one's rate of turn, from the heading shown last frame and this one.
    float turn = s.lastT > 0 && t > s.lastT ? std::remainder(heading - s.lastH, 6.2831853f) / (float)((t - s.lastT) / 1000.0) : 0.f;
    s.lastH = heading;
    s.lastT = t;
    if (!s.started) { VEHICLE::SET_VEHICLE_HANDBRAKE(car, FALSE); s.started = true; }  // no driving task holds it
    if (dx * dx + dy * dy + dz * dz > 100.f) {
        Vector3 rot;
        rot.x = pitch; rot.y = roll; rot.z = heading;
        vel.x = vx; vel.y = vy; vel.z = vz;
        ENTITY::SET_ENTITY_COORDS_NO_OFFSET(car, pos, FALSE, FALSE, FALSE, -1.0f);
        ENTITY::SET_ENTITY_ROTATION(car, rot, 2, TRUE);
        ENTITY::SET_ENTITY_VELOCITY(car, vel);
        ++g_snaps;
        return;
    }
    // Standing where it should: left alone (a stopped car held by its speed is a block nobody can push).
    if (speed < 0.3f && dx * dx + dy * dy < 1.5f * 1.5f) return;
    float cap = speed < 0.3f ? 2.f : 6.f;
    vel.x = vx + clampf(dx * 2.f, -cap, cap);
    vel.y = vy + clampf(dy * 2.f, -cap, cap);
    vel.z = vz + (std::fabs(dz) > 1.f ? clampf(dz, -2.f, 2.f) : 0.f);  // its wheels on its own ground, unless well off
    ENTITY::SET_ENTITY_VELOCITY(car, vel);
    float cur = rad(ENTITY::GET_ENTITY_HEADING(car)), err = std::remainder(heading - cur, 6.2831853f);
    if (std::fabs(err) < 0.6f) {
        Vector3 spin;
        spin.x = 0; spin.y = 0; spin.z = clampf(turn + err * 4.f, -4.f, 4.f);
        ENTITY::SET_ENTITY_ANGULAR_VELOCITY(car, spin);
    } else ENTITY::SET_ENTITY_HEADING(car, cur + err * 0.5f);
}
Steer g_carSteer;

// Health a copied vehicle lost since it was last read. It cannot be healed: SET_ENTITY_HEALTH does nothing on a
// vehicle (600 asked, 1000 read back; 14/12/2026). So the copy keeps its dents and, wrecked here first, is made
// again while the real one lives. Bullets wear the body only (8 on a roof: body 1 -> 0.96, health still 1000), a
// crash the health: the larger of the two counts, the body in thousandths, as damageVehicle takes it back.
int vehicleHit(Vehicle car, int& last, float& lastBody) {
    int h = ENTITY::GET_ENTITY_HEALTH(car), full = std::max(1, ENTITY::GET_ENTITY_MAX_HEALTH(car, FALSE));
    float body = VEHICLE::GET_VEHICLE_BODY_HEALTH(car);
    int lost = last < 0 ? 0 : std::max(last - h, (int)((lastBody - body) * full));
    last = h;
    lastBody = body;
    return std::max(0, lost);
}

// A hit on a real vehicle, sent from the other game: its body takes it, and at 0 the vehicle blows up.
// The engine is left alone: SET_VEHICLE_ENGINE_HEALTH does not take the scale its GET reads (0.5 set on a new
// car killed it within 3 s, 700 read back as 1; 14/12/2026), while the body's set and get agree.
void damageVehicle(Vehicle car, int amount, Entity by) {
    if (!car.valid() || !ENTITY::DOES_ENTITY_EXIST(car) || ENTITY::IS_ENTITY_DEAD(car)) return;
    int full = std::max(1, ENTITY::GET_ENTITY_MAX_HEALTH(car, FALSE));
    float body = VEHICLE::GET_VEHICLE_BODY_HEALTH(car), left = body - (float)amount / full;
    if (left <= 0.f) {
        VEHICLE::EXPLODE_VEHICLE(car, TRUE, FALSE, by);
        logf("a vehicle took %d in the partner's game: destroyed", amount);
        return;
    }
    VEHICLE::SET_VEHICLE_BODY_HEALTH(car, left);
    logf("a vehicle took %d in the partner's game: body %.2f -> %.2f", amount, body, left);
}

void ownCar(Vehicle c, uint64_t model);
Vehicle adoptCopy(uint64_t model, const Vector3& pos);  // with the copies, below
Vehicle nearCopy(const Vector3& pos);

// The spawner's answer for the partner's car.
void partnerCarMade(SpawnJob& j) {
    g_carAsked = false;
    if (!j.ok) {
        logf("the game refused the partner's vehicle 0x%016llX; retrying in 5 s", (unsigned long long)j.model);
        g_nextCarTry = nowMs() + 5000;
        return;
    }
    if (g_car.valid() || j.model != g_carWanted) { removeEntity(j.e); return; }  // out of it, or in another one by now
    ownCar(j.e, j.model);
    logf("partner vehicle created (model 0x%016llX)", (unsigned long long)j.model);
}

// This vehicle is the partner's car from now: one just made, or one that stood here already (a copy of the host's,
// our own car they took), which then neither vanishes nor comes back from nowhere.
void ownCar(Vehicle c, uint64_t model) {
    g_car = c;
    g_carSteer = Steer{};
    g_carModel = model;
    g_carHealth = -1;
    g_carWrecked = g_seated = false;
    g_carLookVersion = 0;  // its parts go on again (applyLooks)
    // Only its owner's game says what happens to it. Here it is a copy, pushed about by steer() among our own traffic,
    // which is not quite where theirs is: it took hits that never were, burned and blew up with both players in it
    // while the real one drove on (14/12/2026). As ViceMenu's vehicle god mode does it.
    // shortcut: our own shots at the partner's car no longer hurt it; upgrade by sending them as PACKET_SHOT hits.
    ENTITY::SET_ENTITY_INVINCIBLE(c, TRUE);
    VEHICLE::SET_VEHICLE_CAN_BE_VISIBLY_DAMAGED(c, FALSE);
    VEHICLE::SET_VEHICLE_TYRES_CAN_BURST(c, FALSE);
}

// In a vehicle: the same model, driven by the partner's poses, with the body at the wheel.
void drive(const View& v, const Vector3& pos) {
    if (g_car.valid() && (!ENTITY::DOES_ENTITY_EXIST(g_car) || g_carModel != v.vehicle)) removeCar();
    if (!g_car.valid()) {
        g_carWanted = v.vehicle;
        // The car they got into may stand here already, as a copy of one of theirs: that one, then.
        Vehicle here = adoptCopy(v.vehicle, pos);
        if (here.valid()) {
            ownCar(here, v.vehicle);
            logf("the partner drives a vehicle that stood here: kept as their car");
        } else {
            // Asked of the spawner (above); partnerCarMade takes it. Meanwhile the body stays as it is.
            if (nowMs() >= g_nextCarTry && !g_carAsked) {
                g_spawnTodo.push_front({JOB_PARTNER_CAR, WORLD_VEHICLE, v.vehicle, pos, v.heading, Entity{}, false});
                g_carAsked = true;
            }
            return;
        }
    }
    if (!g_seated) {
        if (!inCar(g_body, g_car)) {
            if (boarding(g_car, -1, std::hypot(v.vx, v.vy))) return;  // the car waits for it, as the real one did
            if (g_boardAt > 0) TASK::CLEAR_PED_TASKS_IMMEDIATELY(g_body, FALSE, FALSE);  // or the task holds it outside
            else if (g_walking) TASK::CLEAR_PED_TASKS(g_body, FALSE, FALSE);
            ENTITY::FREEZE_ENTITY_POSITION(g_body, FALSE);
            PED::SET_PED_INTO_VEHICLE(g_body, g_car, -1);
        }
        g_walking = false;
        g_seated = true;
        g_boardAt = g_outSince = 0;
        VEHICLE::SET_VEHICLE_ENGINE_ON(g_car, TRUE, TRUE, FALSE);
        // The driver's door stays shut: a player opening it would pull the partner's body out of the seat.
        VEHICLE::SET_VEHICLE_INDIVIDUAL_DOORS_LOCKED(g_car, 0, 2);
        PED::SET_PED_CAN_BE_KNOCKED_OFF_VEHICLE(g_body, 1);  // never (LuzLink's value)
    }
    // Pulled out of the seat in this game only (a bike has no door to lock): the partner still drove it in theirs, and
    // was left invisible here (15/12/2026). Only the partner's game says who drives their car: the body goes back
    // to the wheel, and whoever took its seat moves over.
    if (!inCar(g_body, g_car)) {
        double t = nowMs();
        if (g_outSince == 0) g_outSince = t;
        if (t - g_outSince > 4000 || (t - g_outSince > 1200 && !PED::IS_PED_BEING_JACKED(g_body))) {
            Ped me = PLAYER::PLAYER_PED_ID();
            if (VEHICLE::GET_PED_IN_VEHICLE_SEAT(g_car, -1) == me) {
                if (VEHICLE::GET_VEHICLE_MAX_NUMBER_OF_PASSENGERS(g_car) > 0 && VEHICLE::IS_VEHICLE_SEAT_FREE(g_car, 0)) PED::SET_PED_INTO_VEHICLE(me, g_car, 0);
                else stepOutOf(g_car);
            }
            TASK::CLEAR_PED_TASKS_IMMEDIATELY(g_body, FALSE, FALSE);
            ENTITY::FREEZE_ENTITY_POSITION(g_body, FALSE);
            ENTITY::SET_ENTITY_VISIBLE(g_body, TRUE);
            PED::SET_PED_INTO_VEHICLE(g_body, g_car, -1);
            g_outSince = 0;
            logf("the partner's body was out of its seat in this game only: put back at the wheel");
        }
    } else g_outSince = 0;
    if ((v.flags & POSE_WRECKED) && !g_carWrecked) {  // blew up in their game
        ENTITY::SET_ENTITY_INVINCIBLE(g_car, FALSE);
        VEHICLE::EXPLODE_VEHICLE(g_car, TRUE, FALSE, Entity{});
        g_carWrecked = true;
        logf("the partner's vehicle blew up");
    }
    if (g_carWrecked) return;
    steer(g_car, g_carSteer, pos, v.pitch, v.roll, v.heading, v.vx, v.vy, v.vz, nowMs());
    // Hits on it go to the real one (from the host's game: all of them; from the guest's: the guest's own).
    bool mine = ENTITY::HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY(g_car, PLAYER::PLAYER_PED_ID(), TRUE, FALSE);
    int lost = vehicleHit(g_car, g_carHealth, g_carBody);
    if (lost > 0 && (S.host || mine)) {
        HitPacket hp{};
        hp.amount = (uint32_t)std::min(lost, 1000);
        hp.target = HIT_YOUR_CAR;
        send(&hp, sizeof(hp), PACKET_HIT);
    }
    ENTITY::CLEAR_ENTITY_LAST_DAMAGE_ENTITY(g_car);
}

// The partner sits in our own vehicle: the body takes that seat.
void rideWith(Vehicle mine, int seat) {
    if (g_seated) {  // straight from their own car's seat
        Vector3 at = ENTITY::GET_ENTITY_COORDS(g_body, FALSE);
        at.z += 1.0f;
        seatOut(at);
        parkCar();
        if (!g_body.valid()) return;
    }
    static double nextTry = 0;
    if (ENTITY::IS_ENTITY_DEAD(mine) || nowMs() < nextTry) return;  // a wreck takes no one; a refused seat waits
    if (inCar(g_body, mine)) {
        if (!g_riding) logf("partner rides with us (seat %d)", seat);
        g_riding = true;
        g_boardAt = 0;
        return;
    }
    // Through the door, as they do it (nobody saw them open it: they were just in the seat, 15/12/2026).
    if (boarding(mine, seat, ENTITY::GET_ENTITY_SPEED(mine))) return;
    nextTry = nowMs() + 1000;
    if (g_boardAt > 0) TASK::CLEAR_PED_TASKS_IMMEDIATELY(g_body, FALSE, FALSE);
    else if (g_walking) TASK::CLEAR_PED_TASKS(g_body, FALSE, FALSE);
    g_walking = false;
    g_boardAt = 0;
    ENTITY::FREEZE_ENTITY_POSITION(g_body, FALSE);
    PED::SET_PED_INTO_VEHICLE(g_body, mine, seat);
    if (!g_riding) logf("partner rides with us (seat %d)", seat);
    g_riding = true;
}

// True while the body still climbs out of our vehicle.
bool stopRiding(const Vector3& pos) {
    if (!g_riding) return false;
    if (g_body.valid()) {
        Vehicle in = PED::IS_PED_IN_ANY_VEHICLE(g_body, FALSE, FALSE, FALSE) ? PED::GET_VEHICLE_PED_IS_USING(g_body, FALSE) : Vehicle{};
        if (in.valid() && climbingOut(in, pos)) return true;
    }
    g_riding = false;
    logf("partner got out of our vehicle");
    return false;
}

// ---------------------------------------------------------------------------
// On foot: the game's own legs, steered by the real one's speed. After LuzLink's puppet (MIT): its correction
// (reconcile), its gait curve and its aiming walk, with their measured constants.
// The old way froze the body and put it back in place each time it fell 2 m behind: at a run it fell behind at
// once, and the partner was seen jumping from place to place (14/12/2026, first test between two houses).
// ---------------------------------------------------------------------------
struct Walk {
    double lastApply = 0, lastOrder = 0, aimOrderAt = 0;
    float gait = 0, lastPace = 0;
    Vector3 lastGoal{}, aimGoal{}, aimTo{};
    bool ordered = false, aimOrdered = false, aimStanding = false;
    double aimSince = -1;  // when the weapon went up (-1: down)
};
Walk g_bodyWalk;

// The move blend ratio for a speed across the ground (m/s): 0 still, 1 walk, 2 run, 3 sprint, blended in between.
float gaitFor(float s) {
    if (s < 0.25f) return 0;
    if (s < 1.6f) return s / 1.6f;
    if (s < 4.5f) return 1 + (s - 1.6f) / 2.9f;
    return std::fmin(3.f, 2 + (s - 4.5f) / 2.5f);
}
// The game's heading (radians, 0 north, anticlockwise) of a direction across the ground.
float headingTo(float dx, float dy) { return std::atan2(-dx, dy); }
float turnTowards(float from, float to, float maxStep) {
    float d = std::remainder(to - from, 6.2831853f);
    return from + std::fmax(-maxStep, std::fmin(maxStep, d));
}

// The weapon arms towards AIM (SET_IK_TARGET: 4 right arm, 3 left, 1 head), held every frame, faded by the game.
// shortcut: one grip for every weapon (LuzLink's pistol one); a long gun's is nearer the shoulder, by weapon class.
void aimArms(Ped p, const Vector3& at, const Vector3& aim) {
    float cx = at.x, cy = at.y, cz = at.z + 0.45f;  // the chest
    float dx = aim.x - cx, dy = aim.y - cy, dz = aim.z - cz, l = std::sqrt(dx * dx + dy * dy + dz * dz);
    if (l < 0.5f) return;
    dx /= l; dy /= l; dz = std::fmax(-0.85f, std::fmin(0.85f, dz / l));
    float fl = std::sqrt(dx * dx + dy * dy), rx = fl > 0 ? dy / fl : 0, ry = fl > 0 ? -dx / fl : 0;  // to the right
    Vector3 right, left, head;
    right.x = cx + dx * 0.58f + rx * 0.08f; right.y = cy + dy * 0.58f + ry * 0.08f; right.z = cz + dz * 0.58f;
    left.x = right.x - rx * 0.05f; left.y = right.y - ry * 0.05f; left.z = right.z - 0.04f;
    head.x = cx + dx * 6.f; head.y = cy + dy * 6.f; head.z = cz + dz * 6.f + 0.2f;
    PED::SET_PED_CAN_ARM_IK(p, TRUE);
    PED::SET_IK_TARGET(p, 4, Entity{}, -1, right, 0, 150, 200);
    PED::SET_IK_TARGET(p, 3, Entity{}, -1, left, 0, 150, 200);
    PED::SET_PED_CAN_HEAD_IK(p, TRUE);
    PED::SET_IK_TARGET(p, 1, Entity{}, -1, head, 0, 200, 200);
}

// Moves P towards POS, the real one being there at speed V (m/s), facing HEADING (radians); aiming at AIM if AIMING.
void walk(Ped p, Walk& w, const Vector3& pos, float vx, float vy, float vz, float heading, bool aiming, const Vector3& aim, double t) {
    float dt = w.lastApply > 0 ? (float)std::min(0.1, (t - w.lastApply) / 1000.0) : 0.f;
    w.lastApply = t;
    Vector3 at = ENTITY::GET_ENTITY_COORDS(p, FALSE), vel;
    float mx = pos.x - at.x, my = pos.y - at.y, mz = pos.z - at.z;
    float speed = std::sqrt(vx * vx + vy * vy), miss = std::sqrt(mx * mx + my * my + mz * mz);
    vel.x = vx; vel.y = vy; vel.z = vz;
    // Far off (a teleport, a respawn, a fall): put there.
    if (miss > 6.f + 0.75f * std::fmin(speed, 8.f)) {
        ENTITY::SET_ENTITY_COORDS_NO_OFFSET(p, pos, FALSE, FALSE, FALSE, -1.0f);
        ENTITY::SET_ENTITY_VELOCITY(p, vel);
        ENTITY::SET_ENTITY_HEADING(p, heading);
        w.ordered = w.aimOrdered = false;
        ++g_snaps;
        return;
    }
    // Beyond 2.5 m, the excess melts away (exponential, whatever the frame rate); within, speed alone closes the gap.
    if (miss >= 2.5f) {
        float f = -std::expm1(-4.2f * dt) * (miss - 2.5f) / miss;
        at.x += mx * f; at.y += my * f; at.z += mz * f;
        ENTITY::SET_ENTITY_COORDS_NO_OFFSET(p, at, TRUE, TRUE, FALSE, -1.0f);
        mx -= mx * f; my -= my * f; mz -= mz * f;
    }
    float n = std::sqrt(mx * mx + my * my + mz * mz), cap = std::fmin(8.f, 3.f + n), k = n * 2.5f > cap ? cap / n : 2.5f;
    Vector3 go;
    go.x = vx + mx * k; go.y = vy + my * k; go.z = vz + mz * k;
    float missXY = std::sqrt(mx * mx + my * my), goXY = std::sqrt(go.x * go.x + go.y * go.y);
    bool moving = speed > 0.4f, steer = false;
    float face = heading;
    if (moving || missXY > 0.6f || std::fabs(mz) > 0.45f) {
        // Its feet on its own ground: the game's gravity, unless the real one is well above or below (stairs, a drop).
        if (std::fabs(mz) <= 0.75f) go.z = speedOf(p).z;
        if (moving) {
            steer = true;
            if (speed > 1.f && goXY > 0.8f) face = turnTowards(face, headingTo(go.x, go.y), 0.87f);
        } else if (goXY > 1.2f) { face = headingTo(go.x, go.y); steer = true; }
        // The legs move it; speed is forced only when it lags (forcing it always made the feet skate).
        if (!moving || missXY >= 1.35f || std::fabs(mz) > 0.75f || aiming) ENTITY::SET_ENTITY_VELOCITY(p, go);
        float dx = goXY > 0.05f ? go.x / goXY : -std::sin(face), dy = goXY > 0.05f ? go.y / goXY : std::cos(face);
        if (!aiming) {
            float ahead = std::fmax(2.4f, goXY * 1.35f), pace = std::fmax(1.f, std::fmin(3.f, gaitFor(goXY)));
            Vector3 to;
            to.x = pos.x + dx * ahead; to.y = pos.y + dy * ahead; to.z = pos.z;
            float shift = std::hypot(to.x - w.lastGoal.x, to.y - w.lastGoal.y);
            if (!w.ordered || t - w.lastOrder >= 900 || (t - w.lastOrder >= 250 && (std::fabs(pace - w.lastPace) > 0.65f || shift > 2.2f))) {
                TASK::TASK_GO_TO_COORD_ANY_MEANS(p, to, pace, Entity{}, FALSE, 0, 0.f);
                w.lastOrder = t; w.lastGoal = to; w.lastPace = pace;
                w.ordered = true; w.aimOrdered = false;
            }
        } else {
            // The walk task that aims: about 1.5 s to raise the weapon, so renewed only when it must be.
            float age = (float)(t - w.aimOrderAt);
            float ox = w.aimTo.x - at.x, oy = w.aimTo.y - at.y, nx = aim.x - at.x, ny = aim.y - at.y;
            float ol = std::hypot(ox, oy), nl = std::hypot(nx, ny);
            bool swung = ol > 0.1f && nl > 0.1f && (ox * nx + oy * ny) / (ol * nl) < std::cos(0.35f);
            bool stale = !w.aimOrdered || w.aimStanding || age >= 4000 || (age >= 500 && (std::hypot(w.aimGoal.x - at.x, w.aimGoal.y - at.y) < 0.6f || swung));
            if (stale) {
                Vector3 goal;
                goal.x = pos.x + vx * 1.6f; goal.y = pos.y + vy * 1.6f; goal.z = pos.z;
                if (std::hypot(goal.x - at.x, goal.y - at.y) < 1.5f && nl > 0.1f) {  // it only aims while it walks
                    goal.x = at.x + nx / nl * 1.5f; goal.y = at.y + ny / nl * 1.5f;
                }
                TASK::TASK_GO_TO_COORD_WHILE_AIMING_AT_COORD(p, goal, aim, std::fmax(1.f, std::fmin(2.f, gaitFor(goXY))), 0.25f, 0, 0, 0u, Entity{});
                w.aimGoal = goal; w.aimTo = aim; w.aimOrderAt = t;
                w.aimOrdered = true; w.aimStanding = w.ordered = false;
            }
        }
    }
    if (aiming && !steer) {
        // Standing aim, ReVIvedMP's way: the aiming walk towards a point 4 m out at blend 0, which never arrives, so
        // the weapon stays up (a goal where it stands ends the task, and the weapon drops). Renewed only when the aim
        // moves 1.5 m, or every 3 s: renewed every 0.4 s, the weapon never came up.
        float nx = aim.x - at.x, ny = aim.y - at.y, nl = std::hypot(nx, ny), age = (float)(t - w.aimOrderAt);
        float moved = std::sqrt((aim.x - w.aimTo.x) * (aim.x - w.aimTo.x) + (aim.y - w.aimTo.y) * (aim.y - w.aimTo.y) + (aim.z - w.aimTo.z) * (aim.z - w.aimTo.z));
        if (nl > 0.5f && (!w.aimOrdered || !w.aimStanding || age >= 3000 || (age >= 350 && moved > 1.5f))) {
            Vector3 goal;
            goal.x = at.x + nx / nl * 4.f; goal.y = at.y + ny / nl * 4.f; goal.z = at.z;
            TASK::TASK_GO_TO_COORD_WHILE_AIMING_AT_COORD(p, goal, aim, 0.f, 0.25f, 0, 0, 0u, Entity{});
            w.aimGoal = goal; w.aimTo = aim; w.aimOrderAt = t;
            w.aimOrdered = w.aimStanding = true; w.ordered = false;
        }
    } else if (!steer && (w.ordered || w.aimOrdered)) {  // arrived: it stands, with no task left to walk on
        TASK::TASK_STAND_STILL(p, 500);
        w.ordered = w.aimOrdered = false;
    }
    float want = steer ? std::fmax(moving ? 1.f : 0.f, gaitFor(goXY)) : 0.f;
    w.gait += (want - w.gait) * std::fmin(1.f, dt * 5.f);
    TASK::SET_PED_DESIRED_MOVE_BLEND_RATIO(p, w.gait);
    if (aiming && std::hypot(aim.x - at.x, aim.y - at.y) > 0.5f) face = headingTo(aim.x - at.x, aim.y - at.y);
    PED::SET_PED_DESIRED_HEADING(p, face);
    float cur = rad(ENTITY::GET_ENTITY_HEADING(p));
    if (aiming || std::fabs(std::remainder(face - cur, 6.2831853f)) > 1.15f)
        ENTITY::SET_ENTITY_HEADING(p, turnTowards(cur, face, dt * (steer ? 8.f : 4.f)));
    // While the aiming task raises the weapon (about 1.5 s), the arms point it already.
    if (!aiming) w.aimSince = -1;
    else if (w.aimSince < 0) w.aimSince = t;
    if (aiming && t - w.aimSince < 1500) aimArms(p, at, aim);
}

void follow(const View& v) {
    Vector3 pos;
    pos.x = v.x; pos.y = v.y; pos.z = v.z;
    if (!v.model) return;  // their HELLO says who they play: within a second
    if (g_body.valid() && !ENTITY::DOES_ENTITY_EXIST(g_body)) {
        logf("the game removed the partner body: making it again");
        g_body = Ped{};
        g_bodyVisible = false;
    }
    if (g_body.valid() && g_bodyModel != v.model) {
        logf("partner changed character");
        if (g_seated) { seatOut(ENTITY::GET_ENTITY_COORDS(g_body, FALSE)); parkCar(); }
        removeEntity(g_body);
        g_bodyVisible = g_walking = false;
    }
    // Dead in their game: the body falls where it stands, and is made again once they are back.
    if (v.flags & POSE_DEAD) {
        if (g_body.valid() && !g_bodyDead) {
            if (g_seated) {
                Vector3 at = ENTITY::GET_ENTITY_COORDS(g_body, FALSE);
                at.z += 1.0f;
                seatOut(at);
                parkCar();
                if (!g_body.valid()) return;
            }
            ENTITY::FREEZE_ENTITY_POSITION(g_body, FALSE);
            PED::SET_PED_CAN_RAGDOLL(g_body, TRUE);
            ENTITY::SET_ENTITY_HEALTH(g_body, 0, Entity{}, FALSE, FALSE);
            g_bodyDead = true;
            g_walking = g_riding = false;
            logf("partner died");
        }
        return;
    }
    if (g_bodyDead || (g_body.valid() && PED::IS_PED_DEAD_OR_DYING(g_body, TRUE))) {
        logf("partner is back: a new body");
        removeEntity(g_body);
        g_bodyDead = g_bodyVisible = g_walking = g_riding = false;
    }
    if (!g_body.valid()) {
        if (nowMs() < g_nextSpawnTry) return;
        Ped p;
        if (spawnPed(v.model, pos, v.heading, &p)) {
            g_body = p;
            g_bodyModel = v.model;
            g_bodyVisible = g_walking = false;  // the game creates it invisible: the block below shows it
            g_bodyWeapon = 0;
            g_bodyHunted = false;
            prepareBody(p);
            logf("partner body created (model 0x%016llX)", (unsigned long long)v.model);
        } else {
            logf("the game refused to create the body (see ViceHook.log); retrying in 5 s");
            g_nextSpawnTry = nowMs() + 5000;
            return;
        }
    }
    if (!g_bodyVisible) {
        ENTITY::SET_ENTITY_VISIBLE(g_body, TRUE);
        ENTITY::SET_ENTITY_COLLISION(g_body, TRUE, TRUE, TRUE);
        g_bodyVisible = true;
        g_bodyShownAt = nowMs();
        logf("partner body shown");
    }
    if (v.flags & POSE_IN_YOUR_CAR) {  // riding in our vehicle; if we have just left it, shown where they are
        Ped me = PLAYER::PLAYER_PED_ID();
        Vehicle mine = PED::IS_PED_IN_ANY_VEHICLE(me, FALSE, FALSE, FALSE) ? PED::GET_VEHICLE_PED_IS_USING(me, FALSE) : Vehicle{};
        // Out of it ourselves: they still sit in our parked car, the one they have a copy of.
        if (!mine.valid() && g_myCar.valid() && ENTITY::DOES_ENTITY_EXIST(g_myCar)) mine = g_myCar;
        if (mine.valid()) { rideWith(mine, ((v.flags >> POSE_SEAT_SHIFT) & 15) - 2); return; }
    }
    double now = nowMs();
    if (stopRiding(pos)) return;
    if (!g_body.valid()) return;
    if (v.vehicle) { drive(v, pos); return; }
    if (g_seated) {  // out of their car, through its door
        if (climbingOut(g_car, pos)) return;
        parkCar();
        if (!g_body.valid()) return;
    }
    // Their parked car goes once they are far from it: their own game lets go of it too.
    if (g_car.valid() && (!ENTITY::DOES_ENTITY_EXIST(g_car) || dist2(ENTITY::GET_ENTITY_COORDS(g_car, FALSE), pos.x, pos.y) > 250.f * 250.f)) removeCar();
    // Getting into a vehicle, from the moment they start: the body walks to the door with them.
    if (v.entering) g_enterSeen = now;
    else if (now - g_enterSeen > 700) {
        if (g_boardAt > 0) { TASK::CLEAR_PED_TASKS(g_body, FALSE, FALSE); g_boardAt = 0; }  // they gave up
        g_boardGaveUp = false;
    }
    if (v.entering && v.enterSeat >= -1) {
        Ped me = PLAYER::PLAYER_PED_ID();
        Vehicle car;
        if (v.enterYours) {  // ours: the one we sit in, or our parked one
            car = PED::IS_PED_IN_ANY_VEHICLE(me, FALSE, FALSE, FALSE) ? PED::GET_VEHICLE_PED_IS_USING(me, FALSE) : g_myCar;
        } else {  // theirs, if it is parked by them, else a copy of one of the host's standing there
            bool theirs = g_car.valid() && ENTITY::DOES_ENTITY_EXIST(g_car) && dist2(ENTITY::GET_ENTITY_COORDS(g_car, FALSE), pos.x, pos.y) < 7.5f * 7.5f;
            car = theirs ? g_car : nearCopy(pos);
        }
        if (car.valid() && boarding(car, v.enterSeat, ENTITY::GET_ENTITY_SPEED(car))) return;
    }
    if (g_boardAt > 0) return;  // between "getting in" and "seated": its task goes on
    // Fallen in their game: this body falls too, by the game's own physics, and gets up as they do.
    static bool fallen = false;
    static double downSince = 0;
    bool down = PED::IS_PED_RAGDOLL(g_body) || TASK::IS_PED_GETTING_UP(g_body);
    if (v.ragdoll != fallen) {
        fallen = v.ragdoll;
        PED::SET_PED_CAN_RAGDOLL(g_body, v.ragdoll);
        // After LuzLink (MIT): the game's request for a fall, 16 cells, at least 350 ms and at most 750. SET_PED_TO_RAGDOLL
        // does not exist in this build. shortcut: never seen in game by us nor recorded by LuzLink; without it the
        // body only stands still while they are down.
        if (v.ragdoll && nativeExists(0x54B629567F80CD9Aull)) {
            ENTITY::FREEZE_ENTITY_POSITION(g_body, FALSE);
            alignas(16) uint64_t ask[16] = {0x4349E22Bull | (350ull << 32), 750};
            BOOL ok = vh::invoke<BOOL>(0x54B629567F80CD9Aull, g_body, reinterpret_cast<Any>(ask));
            logf("the partner fell: the game %s the body's fall", ok ? "took" : "refused");
        }
    }
    if (!down) downSince = 0;
    else if (downSince == 0) downSince = now;
    if (v.ragdoll || (down && now - downSince < 5000)) {
        g_bodyShownAt = now;  // shortcut: what the fall costs the body is not a hit on the partner, nor is a shot meanwhile (bodyHits)
        if (g_walking) { TASK::CLEAR_PED_TASKS(g_body, FALSE, FALSE); g_walking = false; }
        if (dist2(ENTITY::GET_ENTITY_COORDS(g_body, FALSE), pos.x, pos.y) > 6.f * 6.f) ENTITY::SET_ENTITY_COORDS_NO_OFFSET(g_body, pos, FALSE, FALSE, FALSE, -1.0f);
        return;
    }
    // Far away the ground under it may not be loaded: there it is only put in place, frozen, as before.
    Vector3 me = ENTITY::GET_ENTITY_COORDS(PLAYER::PLAYER_PED_ID(), FALSE);
    if (dist2(me, pos.x, pos.y) > 150.f * 150.f) {
        if (g_walking) { TASK::CLEAR_PED_TASKS(g_body, FALSE, FALSE); g_walking = false; }
        ENTITY::FREEZE_ENTITY_POSITION(g_body, TRUE);
        ENTITY::SET_ENTITY_COORDS_NO_OFFSET(g_body, pos, FALSE, FALSE, FALSE, -1.0f);
        ENTITY::SET_ENTITY_HEADING(g_body, v.heading);
        return;
    }
    if (!g_walking) { ENTITY::FREEZE_ENTITY_POSITION(g_body, FALSE); g_bodyWalk = Walk{}; g_walking = true; }
    Vector3 aim;
    aim.x = v.ax; aim.y = v.ay; aim.z = v.az;
    walk(g_body, g_bodyWalk, pos, v.vx, v.vy, v.vz, rad(v.heading), v.aiming && v.weapon, aim, nowMs());
}

// Window width over height, so the card keeps its shape on an ultrawide screen (16:9 until the game has focus).
float aspect() {
    static float a = 16.0f / 9.0f;
    HWND w = GetForegroundWindow();
    DWORD pid = 0;
    RECT r;
    if (w && GetWindowThreadProcessId(w, &pid) && pid == GetCurrentProcessId() && GetClientRect(w, &r) && r.bottom > 0)
        a = (float)r.right / (float)r.bottom;
    return a;
}

uint32_t fade(uint32_t rgba, float alpha) {
    return (rgba & 0xFFFFFF00) | (uint32_t)((rgba & 0xFF) * (alpha < 0 ? 0 : alpha > 1 ? 1 : alpha));
}

// Is the partner's head seen from the camera? A ray from the camera to it, through walls, vehicles and peds (ours
// included), but not through the partner or the car they sit in. Asked every 100 ms, the answer kept in between.
// shortcut: GET_SHAPE_TEST_RESULT's out-parameters are read as GTA V's (BOOL*, Vector3*, Vector3*, Entity*);
// if the game ever answers otherwise, the tag simply stays shown.
bool tagVisible(const Vector3& head) {
    static double next = 0;
    static bool seen = true;
    double t = nowMs();
    if (t < next) return seen;
    next = t + 100;
    Vector3 cam = CAM::GET_FINAL_RENDERED_CAM_COORD();
    int probe = vh::invoke<int>(0x5CE1AA79C886F927ull, cam, head, 1 | 2 | 4 | 8 | 16, g_seated ? g_car : g_body, 7);
    alignas(16) uint8_t hit[16] = {}, end[32] = {}, normal[32] = {}, entity[32] = {};
    uint32_t status = vh::invoke<uint32_t>(0xAEF704E212175383ull, probe, reinterpret_cast<Any>(hit), reinterpret_cast<Any>(end),
                                           reinterpret_cast<Any>(normal), reinterpret_cast<Any>(entity), FALSE);
    seen = status != 2 || hit[0] == 0;  // 2: done, as in GTA V
    return seen;
}

// A box with rounded corners, from rectangles only: three bands per corner arc, none overlapping (a see-through
// colour would show the seams). r is a height; k turns heights into widths.
void box(float x, float y, float w, float h, float r, uint32_t c, float k, int steps = 3) {
    drawRect(x, y + r, w, h - 2 * r, c);
    for (int j = 0; j < steps; ++j) {
        float band = r / steps, dy = r - (j + 0.5f) * band;
        float in = r * k * (1 - std::sqrt(1 - (dy / r) * (dy / r)));
        drawRect(x + in, y + j * band, w - 2 * in, band, c);
        drawRect(x + in, y + h - (j + 1) * band, w - 2 * in, band, c);
    }
}

uint32_t mix(uint32_t a, uint32_t b, float t) {
    uint32_t c = 0;
    for (int sh = 0; sh <= 24; sh += 8) {
        int from = (a >> sh) & 0xFF, to = (b >> sh) & 0xFF;
        c |= (uint32_t)(from + (to - from) * t) << sh;
    }
    return c;
}

// The in-game console: open state and the line being typed live on the script thread (fiber and key handler).
bool g_consoleOpen = false;
std::string g_input, g_lastSent;
std::deque<std::string> g_typed;  // lines to run, from the key handler to the fiber
double g_openedAt = 0;

// Cuts a UTF-8 string to at most n bytes, never inside a character.
std::string clip(const std::string& t, size_t n) {
    if (t.size() <= n) return t;
    while (n && ((unsigned char)t[n] & 0xC0) == 0x80) --n;
    return t.substr(0, n) + "…";
}

void drawConsole(float k) {
    if (!g_consoleOpen) return;
    blockGameInput(VH_BLOCK_KEYBOARD);  // lapses each frame: the game gets its keys back once closed
    double t = nowMs();
    float in = (float)((t - g_openedAt) / 160.0);
    if (in > 1) in = 1;
    float x = 0.014f * k, y = 0.082f - (1 - in) * 0.012f, w = 0.58f * k, h = 0.335f, r = 0.008f;
    box(x - 0.0012f * k, y - 0.0012f, w + 0.0024f * k, h + 0.0024f, r + 0.0012f, fade(0xFFFFFF0E, in), k);  // hairline edge
    box(x, y, w, h, r, fade(0x0B0D12E8, in), k);
    drawText("CONSOLE", x + 0.014f * k, y + 0.011f, 0.0115f, fade(C_ORANGE, in), 0);
    drawText(tr(T_HINT), x + w - 0.014f * k, y + 0.0125f, 0.0095f, fade(C_GREY, in), 2);
    drawRect(x + 0.014f * k, y + 0.031f, w - 0.028f * k, 0.0012f, fade(0xFFFFFF14, in));

    // shortcut: the overlay cannot measure text, so long lines are cut at a byte count that fits this width
    const int rows = 15;
    const float lh = 0.0168f;
    {
        std::lock_guard<std::mutex> l(g_consoleLock);
        size_t first = g_lines.size() > rows ? g_lines.size() - rows : 0;
        for (size_t i = first; i < g_lines.size(); ++i)
            drawText(clip(g_lines[i].text, 92).c_str(), x + 0.014f * k, y + 0.038f + (i - first) * lh, 0.0122f,
                     fade(g_lines[i].color, in), 0);
    }
    float iy = y + h - 0.036f;
    box(x + 0.010f * k, iy, w - 0.020f * k, 0.026f, 0.006f, fade(0xFFFFFF12, in), k);
    std::string shown = "> " + g_input + (std::fmod(t, 1000.0) < 520 ? "|" : " ");
    drawText(clip(shown, 92).c_str(), x + 0.018f * k, iy + 0.0065f, 0.013f, fade(C_WHITE, in), 0);
}

// ---------------------------------------------------------------------------
// Reliable messages: chat lines and duel steps go again every 300 ms until the partner says it got them (ACK).
// ---------------------------------------------------------------------------
struct Outgoing {
    uint8_t type;
    uint16_t id;
    std::vector<char> body;
    double next;
    int tries;
};
std::mutex g_outLock;
std::deque<Outgoing> g_outbox;
uint16_t g_nextId = (uint16_t)GetTickCount();

// The body holds its own id at idAt, written here.
void sendReliable(const void* body, size_t size, uint8_t type, size_t idAt) {
    Outgoing o{type, g_nextId++, std::vector<char>((const char*)body, (const char*)body + size), 0, 0};
    memcpy(o.body.data() + idAt, &o.id, sizeof(o.id));
    std::lock_guard<std::mutex> l(g_outLock);
    g_outbox.push_back(std::move(o));
}

void pumpOutbox(double t) {  // script thread
    std::vector<Outgoing> due;
    {
        std::lock_guard<std::mutex> l(g_outLock);
        for (auto it = g_outbox.begin(); it != g_outbox.end();) {
            if (it->tries >= 25) { it = g_outbox.erase(it); continue; }  // 7.5 s: the partner is gone
            if (t >= it->next) { it->next = t + 300; ++it->tries; due.push_back(*it); }
            ++it;
        }
    }
    for (const Outgoing& o : due) send(o.body.data(), o.body.size(), o.type);
    std::deque<uint16_t> acks;
    {
        std::lock_guard<std::mutex> l(g_peerLock);
        acks.swap(g_peer.acks);
    }
    for (uint16_t id : acks) {
        AckPacket a{id, 0};
        send(&a, sizeof(a), PACKET_ACK);
    }
}

void acked(uint16_t id) {  // receive thread
    std::lock_guard<std::mutex> l(g_outLock);
    for (auto it = g_outbox.begin(); it != g_outbox.end(); ++it)
        if (it->id == id) { g_outbox.erase(it); return; }
}

// ---------------------------------------------------------------------------
// The chat on screen with the console closed: the last lines, a few seconds each, under the card.
// ---------------------------------------------------------------------------
struct FeedLine {
    std::string text;
    uint32_t color;
    double at;
};
std::deque<FeedLine> g_feed;  // under g_consoleLock

void feedPush(const std::string& text, uint32_t color) {
    std::lock_guard<std::mutex> l(g_consoleLock);
    g_feed.push_back({text, color, nowMs()});
    while (g_feed.size() > 8) g_feed.pop_front();
}

void drawFeed(float k);
// ---------------------------------------------------------------------------
// Duels: one against one, first to N downs. The host keeps the score and the clock; each player tells of their
// own downs. Jason and Lucia must never really die (the hospital ends the duel): a hit that would take them under
// DOWN_AT counts a down instead, and they get up again at one of their own spots of the arena, away from the other.
// Idea from Vice Link's duels; the code is Solana's own.
// ---------------------------------------------------------------------------
enum Text2 { D_SENT, D_ASKS, D_KEYS, D_REFUSED, D_EXPIRED, D_FIGHT, D_FIRST_TO, D_WIN, D_LOSE, D_DRAW, D_WHY_SCORE, D_WHY_FORFEIT,
             D_WHY_ARENA, D_WHY_TIME, D_WHY_LEFT, D_BACK, D_BUSY, D_COUNT_ };
const char* const TEXTS2[][D_COUNT_] = {
    {"duel invitation sent to %s", "%s challenges you to a duel", "F3 accept · Ctrl+F3 refuse", "%s refused the duel",
     "the duel invitation expired", "FIGHT", "first to %d", "VICTORY", "DEFEAT", "DRAW", "score reached", "forfeit",
     "left the arena", "time is up", "partner left", "back to the arena: %d s", "a duel is already on"},
    {"invitation au duel envoyée à %s", "%s te défie en duel", "F3 accepter · Ctrl+F3 refuser", "%s a refusé le duel",
     "l’invitation au duel a expiré", "COMBAT", "premier à %d", "VICTOIRE", "DÉFAITE", "MATCH NUL", "score atteint", "abandon",
     "sortie de l’arène", "temps écoulé", "partenaire parti", "reviens dans l’arène : %d s", "un duel est déjà en cours"},
    {"invitación a duelo enviada a %s", "%s te reta a un duelo", "F3 aceptar · Ctrl+F3 rechazar", "%s rechazó el duelo",
     "la invitación al duelo caducó", "¡A LUCHAR!", "el primero a %d", "VICTORIA", "DERROTA", "EMPATE", "marcador alcanzado",
     "abandono", "salida de la arena", "tiempo agotado", "el compañero se fue", "vuelve a la arena: %d s", "ya hay un duelo en curso"},
    {"invito al duello inviato a %s", "%s ti sfida a duello", "F3 accetta · Ctrl+F3 rifiuta", "%s ha rifiutato il duello",
     "l’invito al duello è scaduto", "COMBATTI", "primo a %d", "VITTORIA", "SCONFITTA", "PAREGGIO", "punteggio raggiunto",
     "abbandono", "uscita dall’arena", "tempo scaduto", "il compagno è uscito", "torna nell’arena: %d s", "un duello è già in corso"},
    {"приглашение на дуэль отправлено: %s", "%s вызывает тебя на дуэль", "F3 принять · Ctrl+F3 отказаться",
     "%s отказался от дуэли", "приглашение на дуэль истекло", "БОЙ", "до %d побед", "ПОБЕДА", "ПОРАЖЕНИЕ", "НИЧЬЯ",
     "счёт достигнут", "сдача", "выход с арены", "время вышло", "партнёр ушёл", "вернись на арену: %d с", "дуэль уже идёт"},
};
const char* tr2(Text2 t) {
    int i = S.language == "fr" ? 1 : S.language == "es" ? 2 : S.language == "it" ? 3 : S.language == "ru" ? 4 : 0;
    return TEXTS2[i][t];
}

enum Phase { DUEL_OFF, DUEL_ASKING, DUEL_ASKED, DUEL_COUNT, DUEL_FIGHT };  // ordered: COUNT and FIGHT are "in a duel"
enum Winner : uint8_t { WIN_HOST = 0, WIN_GUEST = 1, WIN_DRAW = 2 };
enum Why : uint8_t { WHY_SCORE, WHY_FORFEIT, WHY_ARENA, WHY_TIME, WHY_LEFT };
constexpr double DUEL_INVITE_MS = 20000, DUEL_COUNT_MS = 3000, DUEL_LIMIT_MS = 10 * 60000, DUEL_OUT_MS = 10000, DUEL_SHIELD_MS = 3000;
constexpr float DUEL_RADIUS = 60.f;
constexpr int DUEL_FIRST_TO = 5;

struct Duel {
    Phase phase = DUEL_OFF;
    double since = 0;
    float cx = 0, cy = 0, cz = 0, radius = DUEL_RADIUS;
    int firstTo = DUEL_FIRST_TO, hostScore = 0, guestScore = 0;
    double fightAt = 0, endAt = 0, outSince = 0, shield = 0, nextSpot = 0;
    bool dead = false;
    std::vector<Vector3> spots;          // where we stood on foot in the arena: where we get up again
    std::string result, detail;
    uint32_t resultColor = C_WHITE;
    double resultUntil = 0;
} g_duel;
std::atomic<int> g_duelKey{0};  // from the key handler: 1 F3, 2 Ctrl+F3

void setWanted(Ped me, int level);

void duelSend(uint8_t op, uint8_t a = 0, uint8_t b = 0, float x = 0, float y = 0, float z = 0) {
    DuelPacket p{};
    p.op = op; p.a = a; p.b = b; p.x = x; p.y = y; p.z = z;
    sendReliable(&p, sizeof(p), PACKET_DUEL, offsetof(DuelPacket, id));
}

void duelSay(const std::string& text, uint32_t color) {
    consolePrint(text, color);
    feedPush(text, color);
}

void duelBegin(Ped me, float x, float y, float z, int firstTo, float radius) {
    Duel& d = g_duel;
    d.phase = DUEL_COUNT;
    d.since = nowMs();
    d.cx = x; d.cy = y; d.cz = z;
    d.firstTo = firstTo < 1 ? 1 : firstTo;
    d.radius = radius < 20 ? 20 : radius;
    d.hostScore = d.guestScore = 0;
    d.fightAt = d.since + DUEL_COUNT_MS;
    d.endAt = d.fightAt + DUEL_LIMIT_MS;
    d.outSince = d.shield = d.nextSpot = 0;
    d.dead = false;
    d.spots.clear();
    d.resultUntil = 0;
    Vector3 at = ENTITY::GET_ENTITY_COORDS(me, FALSE);
    float dz = at.z - z;
    if (dist2(at, x, y) + dz * dz > d.radius * d.radius * 0.8f) {  // far: brought to the arena, a little aside
        Vector3 to;
        to.x = x + (S.host ? -4.f : 4.f); to.y = y; to.z = z;
        ENTITY::SET_ENTITY_COORDS_NO_OFFSET(me, to, FALSE, FALSE, FALSE, -1.0f);
    }
    ENTITY::FREEZE_ENTITY_POSITION(me, TRUE);
    setWanted(me, 0);
    PLAYER::SET_MAX_WANTED_LEVEL(0);
    WEAPON::SET_PED_INFINITE_AMMO_CLIP(me, TRUE);
    int full = ENTITY::GET_ENTITY_MAX_HEALTH(me, FALSE);
    ENTITY::SET_ENTITY_HEALTH(me, full, Entity{}, FALSE, FALSE);
    logf("duel: started, first to %d, arena %.0f m", d.firstTo, d.radius);
}

void duelFinish(Ped me, uint8_t winner, uint8_t why) {
    Duel& d = g_duel;
    if (d.phase < DUEL_COUNT) return;
    ENTITY::FREEZE_ENTITY_POSITION(me, FALSE);
    PLAYER::SET_MAX_WANTED_LEVEL(5);
    WEAPON::SET_PED_INFINITE_AMMO_CLIP(me, FALSE);
    uint8_t mine = S.host ? WIN_HOST : WIN_GUEST;
    d.result = tr2(winner == WIN_DRAW ? D_DRAW : winner == mine ? D_WIN : D_LOSE);
    d.resultColor = winner == WIN_DRAW ? C_WHITE : winner == mine ? C_GREEN : C_RED;
    static const Text2 whys[] = {D_WHY_SCORE, D_WHY_FORFEIT, D_WHY_ARENA, D_WHY_TIME, D_WHY_LEFT};
    int me_ = S.host ? d.hostScore : d.guestScore, them = S.host ? d.guestScore : d.hostScore;
    char b[160];
    snprintf(b, sizeof(b), "%d - %d · %s", me_, them, tr2(whys[why < 5 ? why : 0]));
    d.detail = b;
    d.resultUntil = nowMs() + 6000;
    d.phase = DUEL_OFF;
    duelSay("Duel : " + d.result + " (" + d.detail + ")", d.resultColor);
    logf("duel: over, %s (%s)", winner == WIN_DRAW ? "draw" : winner == mine ? "won" : "lost", d.detail.c_str());
}

// Host only: the end, for both.
void duelEnd(Ped me, uint8_t winner, uint8_t why) {
    if (g_duel.phase < DUEL_COUNT) return;
    duelSend(DUEL_END, winner, why);
    duelFinish(me, winner, why);
}

void duelScored(Ped me) {  // host: after a down, the score to the guest and maybe the end
    Duel& d = g_duel;
    duelSend(DUEL_SCORE, (uint8_t)d.hostScore, (uint8_t)d.guestScore);
    if (d.hostScore >= d.firstTo) duelEnd(me, WIN_HOST, WHY_SCORE);
    else if (d.guestScore >= d.firstTo) duelEnd(me, WIN_GUEST, WHY_SCORE);
}

// We are down: a point for the other.
void duelPoint(Ped me) {
    if (S.host) { ++g_duel.guestScore; duelScored(me); }
    else duelSend(DUEL_DOWN);
}

// And up again, full health, at one of our spots of the arena away from them.
void duelGetUp(Ped me, const View& v) {
    Duel& d = g_duel;
    if (d.phase != DUEL_FIGHT) return;
    int full = ENTITY::GET_ENTITY_MAX_HEALTH(me, FALSE);
    ENTITY::SET_ENTITY_HEALTH(me, full, Entity{}, FALSE, FALSE);
    const Vector3* best = nullptr;
    float far2 = -1;
    for (const Vector3& s : d.spots) {
        float f = v.posed ? dist2(s, v.x, v.y) : 0;
        if (f > far2) far2 = f, best = &s;
        if (f > 15.f * 15.f && (rand() & 1)) break;  // any spot far enough, not always the same
    }
    if (best) ENTITY::SET_ENTITY_COORDS_NO_OFFSET(me, *best, FALSE, FALSE, FALSE, -1.0f);
    d.shield = nowMs() + DUEL_SHIELD_MS;
    logf("duel: down, score %d - %d (host - guest)", d.hostScore, d.guestScore);
}

void duelChallenge(Ped me, const View& v) {
    Duel& d = g_duel;
    if (!v.present) { consolePrint(tr(T_NOBODY), C_RED); return; }
    if (d.phase == DUEL_ASKED) {  // they asked first: this is a yes
        if (S.host) {
            Vector3 at = ENTITY::GET_ENTITY_COORDS(me, FALSE);
            float x = at.x, y = at.y, z = at.z;
            if (v.posed && dist2(at, v.x, v.y) < DUEL_RADIUS * DUEL_RADIUS) x = (x + v.x) / 2, y = (y + v.y) / 2, z = (z + v.z) / 2;
            duelSend(DUEL_START, (uint8_t)DUEL_FIRST_TO, (uint8_t)(DUEL_RADIUS / 2), x, y, z);
            duelBegin(me, x, y, z, DUEL_FIRST_TO, DUEL_RADIUS);
        } else {
            duelSend(DUEL_ANSWER, 1);
            d.since = nowMs();  // the host's START comes now
        }
        return;
    }
    if (d.phase != DUEL_OFF) { consolePrint(tr2(D_BUSY), C_RED); return; }
    duelSend(DUEL_INVITE);
    d.phase = DUEL_ASKING;
    d.since = nowMs();
    char b[120];
    snprintf(b, sizeof(b), tr2(D_SENT), v.name.c_str());
    duelSay(b, C_ORANGE);
}

// Ctrl+F3 or /no: refuse an invitation, take back ours, or give up the duel.
void duelRefuse(Ped me) {
    Duel& d = g_duel;
    if (d.phase == DUEL_ASKED || d.phase == DUEL_ASKING) {
        duelSend(DUEL_ANSWER, 0);
        d.phase = DUEL_OFF;
    } else if (d.phase >= DUEL_COUNT) {
        if (S.host) duelEnd(me, WIN_GUEST, WHY_FORFEIT);
        else duelSend(DUEL_FORFEIT, 0, WHY_FORFEIT);
    }
}

void duelReceive(Ped me, const View& v, const DuelPacket& p) {
    Duel& d = g_duel;
    char b[160];
    switch (p.op) {
        case DUEL_INVITE:
            if (d.phase == DUEL_OFF) {
                d.phase = DUEL_ASKED;
                d.since = nowMs();
                snprintf(b, sizeof(b), tr2(D_ASKS), v.name.c_str());
                duelSay(b, C_ORANGE);
            } else if (d.phase == DUEL_ASKING) {  // both asked at once: on with it
                d.phase = DUEL_ASKED;
                if (S.host) duelChallenge(me, v);
            }
            break;
        case DUEL_ANSWER:
            if (p.a && S.host && d.phase == DUEL_ASKING) { d.phase = DUEL_ASKED; duelChallenge(me, v); }
            else if (!p.a && (d.phase == DUEL_ASKING || d.phase == DUEL_ASKED)) {
                d.phase = DUEL_OFF;
                snprintf(b, sizeof(b), tr2(D_REFUSED), v.name.c_str());
                duelSay(b, C_GREY);
            }
            break;
        case DUEL_START:
            if (!S.host && d.phase < DUEL_COUNT) duelBegin(me, p.x, p.y, p.z, p.a, p.b * 2.f);
            break;
        case DUEL_DOWN:
            if (S.host && d.phase == DUEL_FIGHT) { ++d.hostScore; duelScored(me); }
            break;
        case DUEL_SCORE:
            if (!S.host) d.hostScore = p.a, d.guestScore = p.b;
            break;
        case DUEL_END:
            if (!S.host) duelFinish(me, p.a, p.b);
            break;
        case DUEL_FORFEIT:
            if (S.host) duelEnd(me, WIN_HOST, p.b);
            break;
    }
}

// Every frame, on the script thread.
void duelTick(Ped me, const View& v, double t) {
    Duel& d = g_duel;
    std::deque<DuelPacket> in;
    {
        std::lock_guard<std::mutex> l(g_peerLock);
        in.swap(g_peer.duels);
    }
    for (const DuelPacket& p : in) duelReceive(me, v, p);
    int key = g_duelKey.exchange(0);
    if (key == 1) duelChallenge(me, v);
    else if (key == 2) duelRefuse(me);

    if (d.phase == DUEL_ASKING || d.phase == DUEL_ASKED) {
        if (!v.present || t - d.since > DUEL_INVITE_MS) { d.phase = DUEL_OFF; duelSay(tr2(D_EXPIRED), C_GREY); }
        return;
    }
    if (d.phase < DUEL_COUNT) return;
    if (!v.present) { duelFinish(me, S.host ? WIN_HOST : WIN_GUEST, WHY_LEFT); return; }
    if (PLAYER::GET_PLAYER_WANTED_LEVEL(me) > 0) setWanted(me, 0);
    if (d.phase == DUEL_COUNT) {
        if (t < d.fightAt) return;
        ENTITY::FREEZE_ENTITY_POSITION(me, FALSE);
        d.phase = DUEL_FIGHT;
    }
    // A real death (a fall, a car): counted, and back to the arena once up again.
    bool dead = PED::IS_PED_DEAD_OR_DYING(me, TRUE);
    if (dead && !d.dead) duelPoint(me);
    if (!dead && d.dead) duelGetUp(me, v);
    d.dead = dead;
    if (dead || d.phase != DUEL_FIGHT) return;
    Vector3 at = ENTITY::GET_ENTITY_COORDS(me, FALSE);
    float dz = at.z - d.cz;
    bool inside = dist2(at, d.cx, d.cy) + dz * dz < d.radius * d.radius;
    bool driving = PED::IS_PED_IN_ANY_VEHICLE(me, FALSE, FALSE, FALSE);
    if (inside && !driving && t >= d.nextSpot) {
        d.nextSpot = t + 1000;
        bool known = false;
        for (const Vector3& s : d.spots) known = known || dist2(s, at.x, at.y) < 9.f;
        if (!known && d.spots.size() < 48) d.spots.push_back(at);
    }
    if (inside && !driving) d.outSince = 0;
    else if (d.outSince == 0) d.outSince = t;
    else if (t - d.outSince > DUEL_OUT_MS) {
        d.outSince = 0;
        if (S.host) duelEnd(me, WIN_GUEST, WHY_ARENA);
        else duelSend(DUEL_FORFEIT, 0, WHY_ARENA);
    }
    if (S.host && t >= d.endAt)
        duelEnd(me, d.hostScore > d.guestScore ? WIN_HOST : d.guestScore > d.hostScore ? WIN_GUEST : WIN_DRAW, WHY_TIME);
}

bool inDuel() { return g_duel.phase >= DUEL_COUNT; }

void drawDuel(float k, const View& v) {
    Duel& d = g_duel;
    double t = nowMs();
    char b[160];
    if (d.phase == DUEL_ASKED) {  // the invitation card, with its 20 s running out
        float w = 0.30f * k, h = 0.072f, x = 0.5f - w / 2, y = 0.11f;
        box(x, y, w, h, 0.008f, 0x0B0D12E8, k);
        drawText("DUEL", x + 0.014f * k, y + 0.010f, 0.0115f, C_ORANGE, 0);
        snprintf(b, sizeof(b), tr2(D_ASKS), v.name.c_str());
        drawText(b, x + 0.014f * k, y + 0.028f, 0.0145f, C_WHITE, 0);
        drawText(tr2(D_KEYS), x + 0.014f * k, y + 0.050f, 0.0105f, C_GREY, 0);
        float left = 1 - (float)((t - d.since) / DUEL_INVITE_MS);
        drawRect(x, y + h - 0.0025f, w * (left < 0 ? 0 : left), 0.0025f, C_ORANGE);
    }
    if (d.phase == DUEL_COUNT) {
        int n = (int)std::ceil((d.fightAt - t) / 1000.0);
        snprintf(b, sizeof(b), "%d", n < 1 ? 1 : n);
        drawText(b, 0.5f + 0.002f * k, 0.352f, 0.09f, 0x000000A0, 1);
        drawText(b, 0.5f, 0.35f, 0.09f, C_WHITE, 1);
        snprintf(b, sizeof(b), tr2(D_FIRST_TO), d.firstTo);
        drawText(b, 0.5f, 0.46f, 0.016f, C_GREY, 1);
    }
    if (d.phase == DUEL_FIGHT) {
        if (t - d.fightAt < 900) drawText(tr2(D_FIGHT), 0.5f, 0.36f, 0.06f, C_ORANGE, 1);
        int mine = S.host ? d.hostScore : d.guestScore, theirs = S.host ? d.guestScore : d.hostScore;
        float w = 0.26f * k, x = 0.5f - w / 2, y = 0.014f;
        box(x, y, w, 0.040f, 0.007f, 0x0B0D12E0, k);
        drawText(S.name.c_str(), x + 0.012f * k, y + 0.012f, 0.0125f, C_WHITE, 0);
        drawText(v.name.c_str(), x + w - 0.012f * k, y + 0.012f, 0.0125f, C_WHITE, 2);
        snprintf(b, sizeof(b), "%d - %d", mine, theirs);
        drawText(b, 0.5f, y + 0.007f, 0.022f, C_ORANGE, 1);
        int left = (int)((d.endAt - t) / 1000);
        snprintf(b, sizeof(b), "%d:%02d · ", left / 60, left % 60);
        std::string sub = b;
        snprintf(b, sizeof(b), tr2(D_FIRST_TO), d.firstTo);
        sub += b;
        drawText(sub.c_str(), 0.5f, y + 0.045f, 0.0095f, C_GREY, 1);
        if (d.outSince > 0) {
            snprintf(b, sizeof(b), tr2(D_BACK), (int)std::ceil((DUEL_OUT_MS - (t - d.outSince)) / 1000.0));
            drawText(b, 0.5f, 0.30f, 0.02f, C_RED, 1);
        }
    }
    if (t < d.resultUntil) {
        float a = (float)((d.resultUntil - t) / 500.0);
        drawText(d.result.c_str(), 0.5f, 0.33f, 0.06f, fade(d.resultColor, a), 1);
        drawText(d.detail.c_str(), 0.5f, 0.41f, 0.018f, fade(C_WHITE, a), 1);
    }
}

// ---------------------------------------------------------------------------
// Co-op heists. A store robbery runs in the robber's own game (the store's script plays for its local player
// only), so each game robs its own clerk. Solana tells the partner where, shares the stars (the accomplice rule
// of shareWorld) and keeps the team's take on both screens.
// shortcut: the take is a tally, not money moved from one game to the other (no native nor ViceHook export
// writes an arbitrary cash amount); give each their half once ViceHook can set the cash.
// Idea from LuzLink's store robberies (MIT); the code is Solana's own.
// ---------------------------------------------------------------------------
enum Text3 { H_STARTED, H_YOU, H_LOOT, H_YOU_LOOT, H_DONE, H_TEAM, H_FAILED, H_TAKE, J_JOINED, J_LEFT, H_COUNT_ };
const char* const TEXTS3[][H_COUNT_] = {
    {"%s is robbing a store · %s", "robbery under way: get away to keep the take", "%s took $%d", "+$%d",
     "HEIST DONE", "$%d for the team", "the heist failed", "take $%d", "%s joined the game", "%s left the game"},
    {"%s braque un magasin · %s", "braquage en cours : échappe-toi pour garder le butin", "%s a pris %d $", "+%d $",
     "BRAQUAGE RÉUSSI", "%d $ pour l’équipe", "le braquage a échoué", "butin %d $", "%s a rejoint la partie", "%s a quitté la partie"},
    {"%s atraca una tienda · %s", "atraco en curso: escapa para quedarte el botín", "%s se llevó %d $", "+%d $",
     "GOLPE LOGRADO", "%d $ para el equipo", "el atraco fracasó", "botín %d $", "%s se unió a la partida", "%s dejó la partida"},
    {"%s sta rapinando un negozio · %s", "rapina in corso: scappa per tenerti il bottino", "%s ha preso %d $", "+%d $",
     "COLPO RIUSCITO", "%d $ per la squadra", "la rapina è fallita", "bottino %d $", "%s è entrato in partita", "%s ha lasciato la partita"},
    {"%s грабит магазин · %s", "ограбление: уйди от погони, чтобы сохранить добычу", "%s взял %d $", "+%d $",
     "ОГРАБЛЕНИЕ УДАЛОСЬ", "%d $ на команду", "ограбление провалилось", "добыча %d $", "%s присоединился к игре", "%s покинул игру"},
};
const char* tr3(Text3 t) {
    int i = S.language == "fr" ? 1 : S.language == "es" ? 2 : S.language == "it" ? 3 : S.language == "ru" ? 4 : 0;
    return TEXTS3[i][t];
}

// A line under the session bar, for four seconds: who came, who left, who robs what.
struct Notice { std::string text; uint32_t color = C_WHITE; double at = -1e9; } g_notice;
void notice(const std::string& text, uint32_t color) { g_notice = {text, color, nowMs()}; }

struct Heist {
    bool on = false;                     // I am robbing a store
    double since = 0, lastThreat = 0, calmSince = 0, nextLook = 0;
    int64_t wallet = -1;                 // my cash when last read
    int take = 0;                        // this heist's take, both players
    int team = 0;                        // the session's take
    bool partnerOn = false;              // the partner is robbing one
    std::string banner, sub;
    uint32_t bannerColor = C_WHITE;
    double bannerUntil = 0;
} g_heist;

constexpr double HEIST_QUIET_MS = 15000;   // no threat for that long and no star: got away
constexpr double HEIST_CALM_MS = 4000;
constexpr double HEIST_MAX_MS = 10 * 60000.0;
constexpr int HEIST_MAX_LOOT = 50000;      // more at once is not a till

void heistSend(uint8_t op, int amount = 0, uint8_t ok = 0, float x = 0, float y = 0, float z = 0) {
    HeistPacket p{};
    p.op = op; p.amount = amount; p.ok = ok; p.x = x; p.y = y; p.z = z;
    sendReliable(&p, sizeof(p), PACKET_HEIST, offsetof(HeistPacket, id));
}

// The cash item of the player's inventory (currency_cash), as LuzLink reads it; -1 when the game won't say.
int64_t walletOf(Ped me) {
    uint32_t inv = (uint32_t)INVENTORY::_INVENTORY_GET_INVENTORY_ID_FROM_PED(me);
    if (inv == 0) return -1;
    int n = INVENTORY::_INVENTORY_GET_INVENTORY_ITEM_COUNT_WITH_ITEMID((int)inv, 0x7C407083, TRUE);
    return n >= 0 ? n : -1;
}

void heistBanner(bool ok, int take) {
    char b[96];
    g_heist.banner = ok ? tr3(H_DONE) : tr3(H_FAILED);
    g_heist.bannerColor = ok ? C_GREEN : C_RED;
    snprintf(b, sizeof(b), tr3(H_TEAM), take);
    g_heist.sub = ok && take > 0 ? b : "";
    g_heist.bannerUntil = nowMs() + 6000;
}

void heistEnd(bool ok) {
    Heist& h = g_heist;
    if (!h.on) return;
    h.on = false;
    if (!ok) h.team -= h.take;  // a take you did not get away with is not the team's
    heistSend(HEIST_END, h.take, ok ? 1 : 0);
    heistBanner(ok, h.take);
    logf("heist %s, take $%d (team $%d)", ok ? "done" : "failed", h.take, h.team);
}

// Am I threatening a store's staff? Aiming at a ped who works there (a scenario or already scared), inside.
bool threateningStaff(Ped me, const Vector3& p) {
    if (INTERIOR::GET_INTERIOR_FROM_ENTITY(me) == 0) return false;
    alignas(16) Entity target{};
    if (!PLAYER::GET_ENTITY_PLAYER_IS_FREE_AIMING_AT(PLAYER::GET_PLAYER_INDEX(), reinterpret_cast<Any>(&target))) return false;
    if (!target.valid() || target == me || target == g_body || !ENTITY::DOES_ENTITY_EXIST(target) ||
        !ENTITY::IS_ENTITY_A_PED(target) || PED::IS_PED_DEAD_OR_DYING(target, TRUE))
        return false;
    Vector3 q = ENTITY::GET_ENTITY_COORDS(target, FALSE);
    float dx = q.x - p.x, dy = q.y - p.y, dz = q.z - p.z;
    if (dx * dx + dy * dy + dz * dz > 16.f * 16.f) return false;
    return PED::IS_PED_USING_ANY_SCENARIO(target, FALSE) || PED::_IS_PED_INTIMIDATED(target);
}

// Every frame, on the script thread.
void heistTick(Ped me, const View& v, double t) {
    Heist& h = g_heist;
    std::deque<HeistPacket> in;
    {
        std::lock_guard<std::mutex> l(g_peerLock);
        in.swap(g_peer.heists);
    }
    char b[160];
    for (const HeistPacket& p : in) {
        if (p.op == HEIST_START) {
            h.partnerOn = true;
            Vector3 at = ENTITY::GET_ENTITY_COORDS(me, FALSE);
            float dx = p.x - at.x, dy = p.y - at.y;
            char where[24];
            snprintf(where, sizeof(where), "%.0f m", std::sqrt(dx * dx + dy * dy));
            snprintf(b, sizeof(b), tr3(H_STARTED), v.name.c_str(), where);
            notice(b, C_ORANGE);
            feedPush(b, C_ORANGE);
        } else if (p.op == HEIST_LOOT && p.amount > 0 && p.amount <= HEIST_MAX_LOOT) {
            h.team += p.amount;
            if (h.on) h.take += p.amount;
            snprintf(b, sizeof(b), tr3(H_LOOT), v.name.c_str(), p.amount);
            feedPush(b, C_GREEN);
        } else if (p.op == HEIST_END) {
            h.partnerOn = false;
            int take = p.amount < 0 ? 0 : p.amount;
            if (!p.ok) h.team -= std::min(take, h.team);
            if (!h.on) heistBanner(p.ok != 0, take);
        }
    }
    if (g_sock == INVALID_SOCKET || t < h.nextLook) return;
    h.nextLook = t + 200;
    Vector3 p = ENTITY::GET_ENTITY_COORDS(me, FALSE);
    bool dead = PED::IS_PED_DEAD_OR_DYING(me, TRUE);
    if (!dead && !inDuel() && threateningStaff(me, p)) {
        if (!h.on) {
            h.on = true;
            h.since = t;
            h.calmSince = 0;
            h.take = 0;
            h.wallet = walletOf(me);
            heistSend(HEIST_START, 0, 0, p.x, p.y, p.z);
            notice(tr3(H_YOU), C_ORANGE);
            logf("heist started, cash $%lld", (long long)h.wallet);
        }
        h.lastThreat = t;
    }
    if (!h.on) return;
    int64_t w = walletOf(me);
    if (w >= 0 && h.wallet >= 0 && w - h.wallet >= 25 && w - h.wallet <= HEIST_MAX_LOOT) {
        int got = (int)(w - h.wallet);
        h.take += got;
        h.team += got;
        heistSend(HEIST_LOOT, got);
        snprintf(b, sizeof(b), tr3(H_YOU_LOOT), got);
        feedPush(b, C_GREEN);
    }
    if (w >= 0) h.wallet = w;
    if (dead) { heistEnd(false); return; }
    bool calm = PLAYER::GET_PLAYER_WANTED_LEVEL(me) == 0 && t - h.lastThreat > HEIST_QUIET_MS;
    if (!calm) h.calmSince = 0;
    else if (h.calmSince == 0) h.calmSince = t;
    if ((calm && t - h.calmSince > HEIST_CALM_MS) || t - h.since > HEIST_MAX_MS) {
        if (h.take > 0) heistEnd(true);
        else { h.on = false; heistSend(HEIST_END, 0, 0); }  // threatened, took nothing: no banner
    }
}

// ---------------------------------------------------------------------------
// The in-game look: dark pills, white text, the partner's colour as the only accent. Layout ideas from
// ReVIvedMP's tags and session bar (GPL, nothing of their code is here).
// ---------------------------------------------------------------------------
constexpr uint32_t C_PILL = 0x0B0F14B0, C_MUTED = 0xB4BEC8FF;

// The width of a text of height `size`, as a fraction of the window: measured once per string with GDI in
// Segoe UI Semibold, the font ViceHook draws with. Script thread only.
float textW(const std::string& s, float size, float k) {
    static std::unordered_map<std::string, float> cache;
    static HDC dc = nullptr;
    auto it = cache.find(s);
    if (it != cache.end()) return it->second * size * k;
    if (!dc) {
        dc = CreateCompatibleDC(nullptr);
        SelectObject(dc, CreateFontW(-100, 0, 0, 0, FW_SEMIBOLD, FALSE, FALSE, FALSE, DEFAULT_CHARSET, OUT_TT_PRECIS,
                                     CLIP_DEFAULT_PRECIS, ANTIALIASED_QUALITY, DEFAULT_PITCH | FF_SWISS, L"Segoe UI"));
    }
    std::wstring w(MultiByteToWideChar(CP_UTF8, 0, s.c_str(), (int)s.size(), nullptr, 0), L'\0');
    MultiByteToWideChar(CP_UTF8, 0, s.c_str(), (int)s.size(), w.data(), (int)w.size());
    SIZE ext{};
    float per = GetTextExtentPoint32W(dc, w.c_str(), (int)w.size(), &ext) ? ext.cx / 100.f : 0.5f * (float)w.size();
    if (cache.size() > 512) cache.clear();
    cache[s] = per;
    return per * size * k;
}

void pill(float x, float y, float w, float h, uint32_t c, float k) { box(x, y, w, h, h / 2, c, k, 5); }

// A text's top for it to sit in the middle of a band of height h starting at y.
float mid(float y, float h, float size) { return y + h / 2 - size * 0.68f; }

// A pill made of parts laid out left to right, centred on cx: a coloured dot, then texts with dot separators.
struct Part { std::string text; uint32_t color; float size; };
float partsWidth(const std::vector<Part>& parts, float h, float k, bool dot) {
    float pad = h * 0.45f * k, gap = h * 0.42f * k, w = 2 * pad;
    if (dot) w += h * 0.30f * k + gap;
    for (size_t i = 0; i < parts.size(); ++i) w += textW(parts[i].text, parts[i].size, k) + (i ? 2 * gap : 0);
    return w;
}
void drawParts(const std::vector<Part>& parts, float cx, float y, float h, uint32_t dotColor, float a, float k) {
    bool dot = dotColor != 0;
    float pad = h * 0.45f * k, gap = h * 0.42f * k, w = partsWidth(parts, h, k, dot), x = cx - w / 2 + pad;
    pill(cx - w / 2, y, w, h, fade(C_PILL, a), k);
    if (dot) {
        float d = h * 0.30f;
        pill(x, y + (h - d) / 2, d * k, d, fade(dotColor, a), k);
        x += d * k + gap;
    }
    for (size_t i = 0; i < parts.size(); ++i) {
        if (i) {  // a small dot between two parts
            float d = h * 0.12f;
            drawRect(x + gap - d * k / 2, y + (h - d) / 2, d * k, d, fade(0xB4BEC8B0, a));
            x += 2 * gap;
        }
        drawText(parts[i].text.c_str(), x, mid(y, h, parts[i].size), parts[i].size, fade(parts[i].color, a), 0);
        x += textW(parts[i].text, parts[i].size, k);
    }
}

std::string metresText(float d) {
    char b[24];
    if (d < 1000) snprintf(b, sizeof(b), "%.0f m", d);
    else snprintf(b, sizeof(b), "%.1f km", d / 1000);
    return b;
}

// The tag over the partner's head: a pill with their colour, name and distance, a small pointer under it.
// Smaller and fainter far away, dimmed when a wall is in between, pinned to the screen's edge when off screen.
void drawTag(const View& v, const Vector3& me, float k) {
    static float cx = -1, cy = -1;
    Vector3 head;
    head.x = v.x; head.y = v.y; head.z = v.z + 0.98f;  // v is the body's centre, a metre above the ground
    // Over the body as it stands in this game, not over the pose: their car here is steered towards the pose, not put
    // on it, so drawn at the pose the tag trailed the car by metres and sat beside the head (15/12/2026).
    if (g_body.valid() && ENTITY::DOES_ENTITY_EXIST(g_body)) {
        head = ENTITY::GET_ENTITY_COORDS(g_body, FALSE);
        head.z += PED::IS_PED_IN_ANY_VEHICLE(g_body, FALSE, FALSE, FALSE) ? 0.80f : 0.98f;
    }
    float mx = v.x - me.x, my = v.y - me.y, mz = v.z - me.z, d = std::sqrt(mx * mx + my * my + mz * mz);
    float s = std::min(1.f, std::max(0.6f, 1.1f - d / 200)), a = std::min(1.f, std::max(0.55f, 1 - std::max(0.f, d - 150) / 350));
    if (v.flags & POSE_DEAD) a *= 0.5f;
    float sx = -1, sy = -1;
    bool on = GRAPHICS::GET_SCREEN_COORD_FROM_WORLD_COORD(head, reinterpret_cast<Any>(&sx), reinterpret_cast<Any>(&sy)) &&
              sx >= 0.02f && sx <= 0.98f && sy >= 0.05f && sy <= 0.97f;
    float ang = 0;
    if (!on) {  // where they are, around the screen's centre: ahead on top, behind at the bottom
        Vector3 cam = CAM::GET_FINAL_RENDERED_CAM_COORD(), r = CAM::GET_GAMEPLAY_CAM_ROT(2);
        float yaw = rad(r.z), dx = v.x - cam.x, dy = v.y - cam.y;
        ang = std::atan2(dx * std::cos(yaw) + dy * std::sin(yaw), -dx * std::sin(yaw) + dy * std::cos(yaw));
        sx = 0.5f + 0.5f * std::sin(ang);
        sy = 0.5f - 0.5f * std::cos(ang);
        s = 0.85f;
    } else if (!tagVisible(head)) {
        a *= 0.5f;
    }
    // On screen it sits on the head, frame for frame (smoothed, it lagged behind a moving body); only the pointer
    // around the screen's edge glides.
    if (on || cx < 0 || std::fabs(sx - cx) > 0.25f || std::fabs(sy - cy) > 0.25f) cx = sx, cy = sy;
    else cx += (sx - cx) * 0.6f, cy += (sy - cy) * 0.6f;

    float h = 0.0265f * s;
    std::vector<Part> parts = {{v.name, C_WHITE, 0.0165f * s}, {metresText(d), C_MUTED, 0.0132f * s}};
    float w = partsWidth(parts, h, k, true), x = cx, y;
    if (on) {
        float tip = 0.0058f * s;  // the pointer: a few bands narrowing down to the head
        y = cy - tip - h - 0.0008f;
        for (int i = 0; i < 4; ++i)
            drawRect(cx - tip * k * (1 - i / 4.f), y + h + tip * i / 4, 2 * tip * k * (1 - i / 4.f), tip / 4, fade((v.color & 0xFFFFFF00) | 0xE6, a));
    } else {
        x = std::min(1 - w / 2 - 0.02f * k, std::max(w / 2 + 0.02f * k, cx));
        y = std::min(0.93f, std::max(0.11f, cy)) - h / 2;  // clear of the session bar and its notice
        float px = x + std::sin(ang) * (w / 2 + 0.010f * k), py = y + h / 2 - std::cos(ang) * (h / 2 + 0.010f), dd = 0.008f;
        pill(px - dd * k / 2, py - dd / 2, dd * k, dd, fade(v.color | 0xFF, a), k);  // a dot on the side they are
    }
    drawParts(parts, x, y, h, v.color | 0xFF, a, k);
}

void drawFeed(float k) {  // the last chat lines and events, top left, each on its pill
    if (g_consoleOpen) return;
    const double life = 12000;
    const float size = 0.0128f, h = 0.024f, x = 0.014f * k, pad = 0.009f * k;
    double t = nowMs();
    std::lock_guard<std::mutex> l(g_consoleLock);
    while (!g_feed.empty() && t - g_feed.front().at > life) g_feed.pop_front();
    size_t first = g_feed.size() > 6 ? g_feed.size() - 6 : 0;
    float y = 0.07f;  // under what other tools draw in the corner (frame counters)
    for (size_t i = first; i < g_feed.size(); ++i, y += h + 0.004f) {
        float a = std::min(1.f, (float)((life - (t - g_feed[i].at)) / 1000.0));  // fades out in its last second
        std::string s = clip(g_feed[i].text, 110);
        pill(x, y, textW(s, size, k) + 2 * pad, h, fade(C_PILL, a), k);
        drawText(s.c_str(), x + pad, mid(y, h, size), size, fade(g_feed[i].color | 0xFF, a), 0);
    }
}

int pingOf() {
    std::lock_guard<std::mutex> l(g_peerLock);
    return g_peer.rtt;
}

void draw(const View& v, const Vector3& me) {
    static double born = nowMs(), linkedAt = -1e9, barUntil = born + 12000;
    static bool wasPresent = false;
    static std::string lastNews, lastName;
    double t = nowMs();
    char b[160];
    if (v.present && !wasPresent) {
        linkedAt = t;
        snprintf(b, sizeof(b), tr3(J_JOINED), v.name.c_str());
        notice(b, C_GREEN);
    } else if (!v.present && wasPresent) {
        snprintf(b, sizeof(b), tr3(J_LEFT), lastName.c_str());
        notice(b, C_GREY);
    }
    wasPresent = v.present;
    if (v.present) lastName = v.name;
    // The bar shows for a few seconds when something changes (and while the console is open), never all the time:
    // anything drawn keeps ViceHook's overlay window over the game and repainted, which costs frames.
    std::string news = std::to_string(v.present) + v.name + std::to_string(g_heist.on || g_heist.partnerOn);
    if (news != lastNews) barUntil = std::max(barUntil, t + 6000), lastNews = news;
    if (g_heist.on || g_heist.partnerOn) barUntil = std::max(barUntil, t + 1000);  // kept up during a heist

    float k = 1.0f / aspect();  // a height unit, as a width
    float in = (float)((t - born) / 420.0);  // slides down and fades in, once, when the script starts
    if (in > 1) in = 1;
    float ease = 1 - (1 - in) * (1 - in) * (1 - in);
    float vis = g_consoleOpen ? 1.f : (float)((barUntil - t) / 400.0);  // fades out in its last 0.4 s
    ease *= vis > 1 ? 1 : vis < 0 ? 0 : vis;
    bool duelBar = g_duel.phase == DUEL_FIGHT;  // the duel's score takes the top of the screen
    float h = 0.0285f, y = 0.012f - (1 - ease) * 0.03f;
    if (ease > 0.01f && !duelBar) {
        std::vector<Part> parts = {{"SOLANA", C_WHITE, 0.0118f}};
        if (!v.present) {
            if (S.host) snprintf(b, sizeof(b), tr(T_WAITING), S.port);
            else snprintf(b, sizeof(b), tr(T_CALLING), S.address.c_str(), S.port);
            std::string status = b;
            size_t c = status.find(" - ");  // "hosting on port N" / "waiting for…"
            parts.push_back({status.substr(0, c), C_WHITE, 0.0132f});
            if (c != std::string::npos) parts.push_back({status.substr(c + 3), C_MUTED, 0.0120f});
        } else {
            parts.push_back({S.name + "  &  " + v.name, C_WHITE, 0.0132f});
            int ping = pingOf();
            if (ping >= 0) parts.push_back({std::to_string(ping) + " ms", C_MUTED, 0.0120f});
            if (v.posed) {
                float dx = v.x - me.x, dy = v.y - me.y, dz = v.z - me.z;
                parts.push_back({metresText(std::sqrt(dx * dx + dy * dy + dz * dz)), C_MUTED, 0.0120f});
            }
            if (g_heist.on || g_heist.partnerOn || g_heist.team > 0) {
                snprintf(b, sizeof(b), tr3(H_TAKE), g_heist.team);
                parts.push_back({b, (g_heist.on || g_heist.partnerOn) ? C_ORANGE : C_GREEN, 0.0120f});
            }
        }
        drawParts(parts, 0.5f, y, h, v.present ? C_GREEN : C_ORANGE, ease, k);
        float flash = 1 - (float)((t - linkedAt) / 700.0);  // the bar lights up when the partner arrives
        if (flash > 0) {
            float w = partsWidth(parts, h, k, true);
            pill(0.5f - w / 2, y, w, h, fade(0x3DDC8460, flash), k);
        }
        float hint = 1 - (float)((t - born - 10000) / 2000.0);  // under the bar, for the first twelve seconds
        if (hint > 0 && !g_consoleOpen) drawText(tr(T_KEY), 0.5f, y + h + 0.006f, 0.0098f, fade(C_MUTED, hint > 1 ? ease : hint), 1);
    }
    float na = std::min(1.f, (float)((4000 - (t - g_notice.at)) / 400.0));  // the notice: four seconds, faded out
    if (na > 0 && !duelBar) {
        float ny = (ease > 0.01f ? y + h : 0.012f) + 0.008f + (t - born < 12000 && ease > 0.01f ? 0.016f : 0);
        drawParts({{g_notice.text, C_WHITE, 0.0128f}}, 0.5f, ny, 0.026f, g_notice.color, na, k);
    }
    if (t < g_heist.bannerUntil) {  // the end of a heist, like the end of a duel
        float a = (float)((g_heist.bannerUntil - t) / 500.0);
        drawText(g_heist.banner.c_str(), 0.5f + 0.002f * k, 0.332f, 0.05f, fade(0x000000A0, a), 1);
        drawText(g_heist.banner.c_str(), 0.5f, 0.33f, 0.05f, fade(g_heist.bannerColor, a), 1);
        if (!g_heist.sub.empty()) drawText(g_heist.sub.c_str(), 0.5f, 0.40f, 0.02f, fade(C_WHITE, a), 1);
    }
    if (S.nameTag && v.posed && g_bodyVisible) drawTag(v, me, k);
    drawFeed(k);
    drawDuel(k, v);
    drawConsole(k);  // last: above the name tag
}

void setWanted(Ped me, int level);

void runLine(const std::string& line, const View& v) {
    char out[192];
    if (line[0] != '/') {  // a message
        if (!v.present) { consolePrint(tr(T_NOBODY), C_RED); return; }
        static double lastSaid = -1e9;
        if (nowMs() - lastSaid < 500) return;  // a held Enter is not a flood
        lastSaid = nowMs();
        SayPacket c{};
        std::string text = clip(line, CHAT_MAX - 4);  // cut on a character, never inside one
        strncpy(c.chat.text, text.c_str(), CHAT_MAX - 1);
        sendReliable(&c, sizeof(c), PACKET_CHAT, offsetof(SayPacket, id));
        consolePrint(S.name + ": " + line, S.color);
        feedPush(S.name + ": " + line, S.color);
        return;
    }
    std::string cmd = line.substr(0, line.find(' '));
    for (char& c : cmd) c = (char)tolower((unsigned char)c);
    if (cmd == "/help") {
        consolePrint(tr(T_HELP), C_WHITE);
    } else if (cmd == "/tp") {
        if (v.posed) g_teleportAsked = true;
        else consolePrint(tr(T_NOBODY), C_RED);
    } else if (cmd == "/tag") {
        S.nameTag = !S.nameTag;
        consolePrint(tr(S.nameTag ? T_TAG_ON : T_TAG_OFF), C_WHITE);
    } else if (cmd == "/wanted" && (S.host || g_cheatsAllowed)) {  // a cheat: allowed like the F4 menu
        int n = atoi(line.c_str() + cmd.size());
        setWanted(PLAYER::PLAYER_PED_ID(), n < 0 ? 0 : n > 5 ? 5 : n);
    } else if (cmd == "/duel") {
        duelChallenge(PLAYER::PLAYER_PED_ID(), v);
    } else if (cmd == "/no") {
        duelRefuse(PLAYER::PLAYER_PED_ID());
    } else if (cmd == "/clear") {
        std::lock_guard<std::mutex> l(g_consoleLock);
        g_lines.clear();
    } else if (cmd == "/status") {
        if (!v.present) { consolePrint(tr(T_NOBODY), C_WHITE); return; }
        Vector3 me = ENTITY::GET_ENTITY_COORDS(PLAYER::PLAYER_PED_ID(), FALSE);
        float dx = v.x - me.x, dy = v.y - me.y, dz = v.z - me.z;
        snprintf(out, sizeof(out), "%s · %s · %.0f m · %s", v.name.c_str(), tr(T_CONNECTED), std::sqrt(dx * dx + dy * dy + dz * dz),
                 S.host ? "HOST" : "CLIENT");
        consolePrint(out, C_WHITE);
    } else {
        snprintf(out, sizeof(out), tr(T_UNKNOWN), cmd.c_str());
        consolePrint(out, C_RED);
    }
}

// Wanted levels are each player's own: a crime raises only its author's, and the partner does not see it (only the
// police it brings, in the shared world). An accomplice shares it: while the police are after one, the other in the
// same vehicle or within ACCOMPLICE_M rises to that level, and the police of both games then hunt both (hunted).
// Each game decides for its own player only, from the partner's level and where they are. The clock stays the host's.
bool isCopy(const Entity& e);
constexpr float ACCOMPLICE_M = 12.f;
bool g_clockTaken = false;

void setWanted(Ped me, int level) {
    PLAYER::CLEAR_PLAYER_WANTED_LEVEL(me);
    if (level > 0) PLAYER::VI_RAISE_PLAYER_WANTED_LEVEL(me, level);  // as ViceMenu sets it
}

bool together(Ped me, const View& v) {
    if (!v.posed) return false;
    if (g_riding) return true;  // they sit in our car
    if (g_car.valid() && PED::IS_PED_IN_ANY_VEHICLE(me, FALSE, FALSE, FALSE) && PED::GET_VEHICLE_PED_IS_USING(me, FALSE) == g_car)
        return true;  // we sit in theirs
    Vector3 at = ENTITY::GET_ENTITY_COORDS(me, FALSE);
    float dz = at.z - v.z;
    return dist2(at, v.x, v.y) + dz * dz < ACCOMPLICE_M * ACCOMPLICE_M;
}

void shareWorld(Ped me, const View& v) {
    int theirs, hour, minute;
    {
        std::lock_guard<std::mutex> l(g_peerLock);
        if (!g_peer.known || nowMs() - g_peer.lastPacket > PEER_TIMEOUT_MS) {
            g_clockTaken = false;
            return;
        }
        theirs = g_peer.wanted, hour = g_peer.hour, minute = g_peer.minute;
    }
    int mine = PLAYER::GET_PLAYER_WANTED_LEVEL(me);
    // Raised once per rise of theirs, never again for the same level: lost police stay lost (else, together, each
    // one's lost stars came back from the other's within a second, for ever). And not in the 5 s after losing ours.
    static int raisedFor = 0, lastMine = 0;
    static double calmUntil = 0;
    double now = nowMs();
    if (lastMine > 0 && mine == 0) calmUntil = now + 5000;
    lastMine = mine;
    if (theirs == 0) raisedFor = 0;
    if (theirs > mine && theirs > raisedFor && now >= calmUntil && !inDuel() && !PED::IS_PED_DEAD_OR_DYING(me, TRUE) && together(me, v)) {
        raisedFor = theirs;
        setWanted(me, theirs);
        logf("accomplice: wanted level %d, as the partner's", theirs);
        if (mine == 0) showNotification(tr(T_ACCOMPLICE));
    }
    if (S.host) return;
    WeatherState w;
    {
        std::lock_guard<std::mutex> l(g_peerLock);
        w = g_peer.weather;
    }
    static WeatherState applied{};
    if (w.from && w.to && (w.from != applied.from || w.to != applied.to || std::fabs(w.blend - applied.blend) > 0.02f)) {
        if (w.from != applied.from || w.to != applied.to) logf("weather set to the host's: 0x%08X > 0x%08X", w.from, w.to);
        applied = w;
        MISC::SET_CURR_WEATHER_STATE(w.from, w.to, w.blend, TRUE);
    }
    if (hour >= 0) {
        int gap = std::abs((CLOCK::GET_CLOCK_HOURS() * 60 + CLOCK::GET_CLOCK_MINUTES()) - (hour * 60 + minute));
        if (std::min(gap, 1440 - gap) > 2) {  // a few minutes of drift between packets is no reason to jump
            CLOCK::SET_CLOCK_TIME(hour, minute, 0, FALSE);
            if (!g_clockTaken) logf("clock set to the host's: %02d:%02d", hour, minute);
            g_clockTaken = true;
        }
    }
}

// The health a hit took from a copy, which is then healed (or 0). A copy killed outright counts its whole health.
int healHit(Entity e, bool& died) {
    int full = ENTITY::GET_ENTITY_MAX_HEALTH(e, FALSE), h = ENTITY::GET_ENTITY_HEALTH(e);
    died = PED::IS_PED_DEAD_OR_DYING(e, TRUE) || h <= 0;
    if (!died && h >= full) return 0;
    if (!died) ENTITY::SET_ENTITY_HEALTH(e, full, Entity{}, FALSE, FALSE);
    return died ? full : full - h;
}

// ---------------------------------------------------------------------------
// The shared world: the host's game decides
// ---------------------------------------------------------------------------
// The host lists the people and vehicles its game simulates around the guest and sends them 10 times a second. The
// guest's game stops making its own while near the host, and shows copies that follow the host's. A hit on a copy
// goes to the host, whose game applies it to the real one; its death comes back in the next list.
// shortcut: a single game only simulates around its own player, so beyond WORLD_SHARED of the host the guest gets
// its own town back; sharing two distant places would need a server simulating both
const float WORLD_RANGE = 120.f;   // host: what is sent, around the guest
const float WORLD_SHARED = 160.f;  // guest: closer than this to the host, the host's people replace ours
const int WORLD_MAX = 160;         // records in one round of the list (parked cars only every fifth round)
const double WORLD_DELAY_MS = 150; // copies are shown this late, so that two lists frame the moment shown


// GET_PED_NEARBY_PEDS / GET_PED_NEARBY_VEHICLES (read in game on 14/12/2026): unlike GTA V's, they do not fill the
// caller's array. The game makes a script array of its own and writes its address in the first cell given. That
// array is [0] a vtable, [1] count (low 32 bits) and capacity (high), [2] element size (16), [3], [4], then the
// 16-byte handles from cell 5. The script heap's garbage collector frees it: it is read at once, never kept.
int nearby(Ped me, bool vehicles, Entity* out, int cap) {
    alignas(16) uint64_t cell[2] = {};
    if (vehicles) PED::GET_PED_NEARBY_VEHICLES(me, reinterpret_cast<Any>(cell));
    else PED::GET_PED_NEARBY_PEDS(me, reinterpret_cast<Any>(cell), -1);
    const uint64_t* arr = reinterpret_cast<const uint64_t*>(cell[0]);
    MEMORY_BASIC_INFORMATION mi{};
    if (!arr || !VirtualQuery(arr, &mi, sizeof(mi)) || mi.State != MEM_COMMIT || (mi.Protect & (PAGE_NOACCESS | PAGE_GUARD)))
        return 0;
    uint32_t count = (uint32_t)arr[1];
    if (arr[2] != 16 || count > 512) return 0;  // not the layout read in game: nothing rather than garbage
    // The whole array must sit in the readable region found.
    if ((const char*)(arr + 5 + 2 * (size_t)count) > (const char*)mi.BaseAddress + mi.RegionSize) return 0;
    int n = 0;
    for (uint32_t i = 0; i < count && n < cap; ++i) {
        Entity e;
        e.a = arr[5 + 2 * i];
        e.b = arr[6 + 2 * i];
        if (e.valid()) out[n++] = e;
    }
    return n;
}

// ---- host ------------------------------------------------------------------
// What happened to the shared world since the last "world:" line of the log (worldReport).
int g_dMade = 0, g_dDropped = 0, g_dRefused = 0, g_dRemoved = 0, g_dLooks = 0, g_dListed = 0, g_dParked = 0, g_dLooksSent = 0;
int g_dPeds = 0, g_dVehicles = 0;  // what the game's own list of things nearby held, last round

struct Tracked {
    Entity e;
    uint16_t id;
    double seen;
    double lookSent = 0;  // when its parts last went (PACKET_LOOK)
};
std::vector<Tracked> g_tracked;
uint16_t g_nextWorldId = 1;
std::mutex g_hitLock;
std::deque<HitPacket> g_worldHits;  // the guest's hits on our people, for the fiber

uint16_t worldId(const Entity& e, double t) {
    for (Tracked& k : g_tracked)
        if (k.e == e) { k.seen = t; return k.id; }
    uint16_t id = g_nextWorldId++;
    if (g_nextWorldId == 0) g_nextWorldId = 1;
    g_tracked.push_back({e, id, t, 0});
    return id;
}

uint32_t weaponOf(Ped p) {
    alignas(8) uint64_t w = 0;
    if (!WEAPON::GET_CURRENT_PED_WEAPON(p, reinterpret_cast<Any>(&w), 0, FALSE)) return 0;
    uint32_t held = (uint32_t)w;
    return held == WEAPON::_GET_DEFAULT_UNARMED_WEAPON_HASH(p) ? 0 : held;
}

// The police's relationship group: GTA V's hash of "COP". GET_HASH_KEY("COP") gives another value in GTA VI
// (0xCDD87022), but the officer who came for a wanted player was in this one (14/12/2026).
constexpr Hash COP_GROUP = 0xA49E591C;

bool isPolice(Entity e) {
    if (ENTITY::IS_ENTITY_A_VEHICLE(e)) {
        if (VEHICLE::IS_VEHICLE_SIREN_ON(e)) return true;
        Ped d = VEHICLE::GET_PED_IN_VEHICLE_SEAT(e, -1);
        return d.valid() && PED::GET_PED_RELATIONSHIP_GROUP_HASH(d) == COP_GROUP;
    }
    return PED::GET_PED_RELATIONSHIP_GROUP_HASH(e) == COP_GROUP;
}

// The host sends what lives around it; the guest only its police while it is wanted (policeOnly): its people and
// traffic are the host's, but the police after it are its game's, and the host must see them come for it.
void sendWorld(Ped me, const View& v, bool policeOnly) {
    double t = nowMs();
    Vector3 at = ENTITY::GET_ENTITY_COORDS(me, FALSE);
    if (std::sqrt(dist2(at, v.x, v.y)) > WORLD_SHARED + 40.f) return;  // each on their own
    static Entity found[256];
    int n = nearby(me, false, found, 128);
    g_dPeds = n;
    n += nearby(me, true, found + n, 128);
    g_dVehicles = n - g_dPeds;
    static WorldEntity recs[WORLD_MAX];
    int count = 0;
    // Our own vehicle and whoever sits in it travel with our pose (the guest's copy of it): not twice.
    Vehicle mine = PED::IS_PED_IN_ANY_VEHICLE(me, FALSE, FALSE, FALSE) ? PED::GET_VEHICLE_PED_IS_USING(me, FALSE) : Vehicle{};
    Ped aboard[9];
    for (int st = -1; st < 8; ++st) aboard[st + 1] = mine.valid() ? VEHICLE::GET_PED_IN_VEHICLE_SEAT(mine, st) : Ped{};
    // Nearest to the guest first: when the list is full, what is cut is the farthest, and the same from one round to
    // the next (cut in the game's own order, a car near the guest came and went: it popped in and out).
    static int round = 0;
    bool withParked = !policeOnly && ++round % 5 == 0;  // parked cars do not move: twice a second is enough
    struct Near { Entity e; float d2; };
    static std::vector<Near> order;
    order.clear();
    for (int i = 0; i < n; ++i) {
        if (!found[i].valid() || !ENTITY::DOES_ENTITY_EXIST(found[i])) continue;
        order.push_back({found[i], dist2(ENTITY::GET_ENTITY_COORDS(found[i], FALSE), v.x, v.y)});
    }
    std::sort(order.begin(), order.end(), [](const Near& a, const Near& b) { return a.d2 < b.d2; });
    int parkedSent = 0;
    for (size_t i = 0; i < order.size() && count < WORLD_MAX; ++i) {
        Entity e = order[i].e;
        if (e == me || e == g_body || e == g_car) continue;
        if (order[i].d2 > WORLD_RANGE * WORLD_RANGE) break;  // sorted: the rest is farther
        if (mine.valid() && (e == mine || std::find(aboard, aboard + 9, e) != aboard + 9)) continue;
        if (isCopy(e) || ENTITY::IS_ENTITY_A_MISSION_ENTITY(e)) continue;  // the story's and ours: each game its own
        if (policeOnly && !isPolice(e)) continue;
        bool isVeh = ENTITY::IS_ENTITY_A_VEHICLE(e);
        // Parked cars go too, nearer (each game parked its own: the guest drove into cars the host could not see,
        // 14/12/2026). One the guest takes is handed over (HIT_TAKEN) and leaves the host's street.
        bool parked = isVeh && !VEHICLE::GET_PED_IN_VEHICLE_SEAT(e, -1).valid() && VEHICLE::GET_VEHICLE_NUMBER_OF_PASSENGERS(e) == 0 &&
                      ENTITY::GET_ENTITY_SPEED(e) < 1.0f;
        // Our own car, the one the partner already has as "our car" (it stays parked there since 0.5.6): not twice.
        // One we never drove with them around goes as any parked car: it was only seen once we sat in it (15/12/2026).
        if (parked && (!withParked || e == g_myCar)) continue;
        // People indoors stay each game's own (shop staff, the heists): sent, the guest had two clerks in one shop.
        if (!isVeh && !policeOnly && INTERIOR::GET_INTERIOR_FROM_ENTITY(e) != 0) continue;
        Vector3 p = ENTITY::GET_ENTITY_COORDS(e, FALSE);
        if (parked) ++parkedSent;
        WorldEntity& r = recs[count];
        r = WorldEntity{};
        r.id = worldId(e, t);
        r.kind = isVeh ? WORLD_VEHICLE : WORLD_PED;
        r.model = modelOf(e);
        r.x = p.x; r.y = p.y; r.z = p.z;
        r.heading = ENTITY::GET_ENTITY_HEADING(e);
        Vector3 sp = speedOf(e);
        r.vx = sp.x; r.vy = sp.y; r.vz = sp.z;
        if (isVeh) {
            Vector3 rot = ENTITY::GET_ENTITY_ROTATION(e, 2);
            r.pitch = rot.x; r.roll = rot.y;
            if (ENTITY::IS_ENTITY_DEAD(e)) r.flags |= WORLD_DEAD;
            if (VEHICLE::IS_VEHICLE_SIREN_ON(e)) r.flags |= WORLD_SIREN;
        } else {
            if (PED::IS_PED_DEAD_OR_DYING(e, TRUE)) r.flags |= WORLD_DEAD;
            else {
                r.weapon = weaponOf(e);
                if (r.weapon && PED::IS_PED_SHOOTING(e)) r.flags |= WORLD_SHOOTING;
                if (PED::IS_PED_IN_COMBAT(e, me)) r.flags |= WORLD_AT_SENDER;  // whom it fights: the copy aims there
                else if (g_body.valid() && PED::IS_PED_IN_COMBAT(e, g_body)) r.flags |= WORLD_AT_RECEIVER;
            }
            if (PED::IS_PED_IN_ANY_VEHICLE(e, FALSE, FALSE, FALSE)) {
                Vehicle car = PED::GET_VEHICLE_PED_IS_USING(e, FALSE);
                if (car.valid() && car != g_car) {
                    r.vehicle = worldId(car, t);
                    r.seat = -2;
                    for (int s = -1; s < 8; ++s)
                        if (VEHICLE::GET_PED_IN_VEHICLE_SEAT(car, s) == e) { r.seat = (int8_t)s; break; }
                }
            }
        }
        ++count;
    }
    // Forget what has not been seen for 10 s: its id is not reused, so a late hit finds nothing rather than another.
    for (size_t i = 0; i < g_tracked.size();)
        if (t - g_tracked[i].seen > 10000) g_tracked.erase(g_tracked.begin() + i); else ++i;
    g_dListed = count;
    if (withParked) g_dParked = parkedSent;
    int parts = (count + WORLD_PER_PACKET - 1) / WORLD_PER_PACKET;
    if (parts == 0) parts = 1;  // an empty list still says "nothing around you"
    for (int part = 0; part < parts; ++part) {
        char buf[sizeof(WorldHeader) + sizeof(WorldEntity) * WORLD_PER_PACKET];
        WorldHeader h{};
        h.timeMs = (uint32_t)t;
        int first = part * WORLD_PER_PACKET;
        h.count = (uint8_t)std::min(WORLD_PER_PACKET, count - first);
        h.part = (uint8_t)part; h.parts = (uint8_t)parts;
        memcpy(buf, &h, sizeof(h));
        memcpy(buf + sizeof(h), recs + first, sizeof(WorldEntity) * h.count);
        send(buf, sizeof(h) + sizeof(WorldEntity) * h.count, PACKET_WORLD);
    }
}

// The partner's hits on what we sent (for the guest: its police): applied to the real one, as done by their character.
void applyWorldHits() {
    std::deque<HitPacket> hits;
    {
        std::lock_guard<std::mutex> l(g_hitLock);
        hits.swap(g_worldHits);
    }
    for (const HitPacket& hp : hits) {
        for (const Tracked& k : g_tracked) {
            if (k.id != hp.target) continue;
            if (!ENTITY::DOES_ENTITY_EXIST(k.e)) break;
            if (hp.reserved == HIT_TAKEN) {  // the guest drives off in it: theirs now, our copy of it comes from their pose
                if (ENTITY::IS_ENTITY_A_VEHICLE(k.e) && !VEHICLE::GET_PED_IN_VEHICLE_SEAT(k.e, -1).valid()) {
                    // Kept as the copy of their car (removed and made again until 0.5.5: it blinked).
                    if (g_car.valid() && g_car != k.e && !g_seated) removeCar();
                    if (!g_car.valid()) ownCar(k.e, modelOf(k.e));
                    else if (g_car != k.e) { Entity gone = k.e; removeEntity(gone); }
                    logf("the partner took one of our parked cars (#%u)", hp.target);
                }
                break;
            }
            if (ENTITY::IS_ENTITY_A_VEHICLE(k.e)) { damageVehicle(k.e, (int)hp.amount, g_body); break; }
            if (!ENTITY::IS_ENTITY_A_PED(k.e) || PED::IS_PED_DEAD_OR_DYING(k.e, TRUE)) break;
            int h = ENTITY::GET_ENTITY_HEALTH(k.e);
            ENTITY::SET_ENTITY_HEALTH(k.e, h > (int)hp.amount ? h - (int)hp.amount : 0, g_body, FALSE, FALSE);
            logf("partner hit one of our people (#%u): health %d -> %d", hp.target, h, ENTITY::GET_ENTITY_HEALTH(k.e));
            break;
        }
    }
}

void queueWorldHit(const HitPacket& p) {  // receive thread
    std::lock_guard<std::mutex> l(g_hitLock);
    if (g_worldHits.size() < 64) g_worldHits.push_back(p);
}

// ---- guest -----------------------------------------------------------------
struct CopySnap {
    double time;  // host clock
    float x, y, z, heading, pitch, roll;
    float vx = 0, vy = 0, vz = 0;  // filled for the pose shown: m/s between the two lists around it
};
struct Copy {
    uint16_t id = 0;
    uint8_t kind = 0, flags = 0;
    uint64_t model = 0;
    uint32_t weapon = 0;
    uint16_t vehicle = 0;
    int8_t seat = -1;
    double seen = 0;  // local clock
    std::deque<CopySnap> snaps;
    // the fiber's side
    Entity e;
    bool dead = false, walking = false, seated = false, siren = false, taken = false;
    bool pending = false;  // with the spawner
    double fadeFrom = -1;  // when it was made: it fades in rather than popping up
    uint32_t lookVersion = 0;  // of the parts put on it (g_looksIn)
    uint32_t armed = 0;
    float vx = 0, vy = 0;
    double nextTask = 0, nextShot = 0, downAt = 0;
    int health = -1;  // a vehicle's, as last read (vehicleHit)
    float body = 1;
    Steer steer;      // a vehicle's driving
    Walk walk;        // a person's legs
};
std::vector<Copy> g_copies;   // the fiber's own list
std::vector<uint16_t> g_takenIds;  // the host's cars we drove off in: their copies are ours, never made again
std::vector<WorldEntity> g_worldIn;  // received, for the fiber (under g_peerLock)
std::vector<uint32_t> g_worldInTimes;  // each record's list time (host clock)
double g_worldOffset = 1e18;  // local clock - host clock, the fastest list's
double g_lastWorld = 0;
bool g_worldOn = false;

void receiveWorld(const char* data, int size, double t) {  // receive thread, g_peerLock held
    if (size < (int)sizeof(WorldHeader)) return;
    WorldHeader h;
    memcpy(&h, data, sizeof(h));
    if (h.count > WORLD_PER_PACKET || size < (int)(sizeof(h) + h.count * sizeof(WorldEntity))) return;
    double d = t - h.timeMs;
    if (d < g_worldOffset) g_worldOffset = d;
    g_lastWorld = t;
    g_peer.worldIn += h.count;
    for (int i = 0; i < h.count; ++i) {
        WorldEntity r;
        memcpy(&r, data + sizeof(h) + i * sizeof(WorldEntity), sizeof(r));
        if (!std::isfinite(r.x) || !std::isfinite(r.y) || !std::isfinite(r.z) || !std::isfinite(r.heading) ||
            !std::isfinite(r.pitch) || !std::isfinite(r.roll) || !std::isfinite(r.vx) || !std::isfinite(r.vy) ||
            !std::isfinite(r.vz) || r.id == 0) continue;
        g_worldIn.push_back(r);
        g_worldInTimes.push_back(h.timeMs);
    }
}

Copy* copyOf(uint16_t id) {
    for (Copy& c : g_copies) if (c.id == id) return &c;
    return nullptr;
}

void dropCopy(Copy& c) {
    if (c.e.valid()) removeEntity(c.e);
    c.health = -1;
}

void dropAllCopies() {
    for (Copy& c : g_copies) dropCopy(c);
    g_copies.clear();
}

bool isCopy(const Entity& e) {
    for (const Copy& c : g_copies) if (c.e == e) return true;
    return false;
}

uint16_t g_adoptedId = 0;
double g_adoptedAt = 0;
// How far the copies stand from where the partner's list puts them, since the last "world:" line.
double g_gapSum = 0;
float g_gapMax = 0;
int g_gapN = 0;

// The copied vehicle standing nearest to a place, within 6 m: the one the partner gets into there.
Copy* copyAt(const Vector3& pos, uint64_t model) {
    Copy* best = nullptr;
    float bestD = 6.f * 6.f;
    for (Copy& c : g_copies) {
        if (c.kind != WORLD_VEHICLE || !c.e.valid() || c.dead || c.taken || (model && c.model != model) || !ENTITY::DOES_ENTITY_EXIST(c.e)) continue;
        float d = dist2(ENTITY::GET_ENTITY_COORDS(c.e, FALSE), pos.x, pos.y);
        if (d < bestD) { bestD = d; best = &c; }
    }
    return best;
}

Vehicle nearCopy(const Vector3& pos) {
    Copy* c = copyAt(pos, 0);
    return c ? Vehicle(c->e) : Vehicle{};
}

// The partner drives off in a vehicle we show as a copy of one of theirs: it is their car from now (drive), no longer
// a copy on their list. Until 0.5.5 the copy went and another car was made in its place.
Vehicle adoptCopy(uint64_t model, const Vector3& pos) {
    Copy* c = copyAt(pos, model);
    if (!c) return Vehicle{};
    Vehicle car = c->e;
    ENTITY::RESET_ENTITY_ALPHA(car);
    c->taken = true;  // forgotten by updateCopies, not deleted
    g_adoptedId = c->id;  // a list on its way may still name it: not made twice
    g_adoptedAt = nowMs();
    return car;
}

// The copy's pose at render time, from the host's lists.
bool copyPose(const Copy& c, double target, CopySnap& out) {
    const auto& q = c.snaps;
    if (q.empty()) return false;
    for (size_t i = 0; i + 1 < q.size(); ++i)
        if (q[i].time <= target && target <= q[i + 1].time) {
            const CopySnap &a = q[i], &b = q[i + 1];
            float k = b.time > a.time ? (float)((target - a.time) / (b.time - a.time)) : 1.f;
            out = {target, a.x + (b.x - a.x) * k, a.y + (b.y - a.y) * k, a.z + (b.z - a.z) * k,
                   lerpAngle(a.heading, b.heading, k), lerpAngle(a.pitch, b.pitch, k), lerpAngle(a.roll, b.roll, k),
                   a.vx + (b.vx - a.vx) * k, a.vy + (b.vy - a.vy) * k, a.vz + (b.vz - a.vz) * k};
            return true;
        }
    if (target < q.front().time) { out = q.front(); return true; }
    // Past the last list (a late packet): it drives on at its speed for half a second, then waits. Stopped at once,
    // it jumped ahead when the next list came.
    out = q.back();
    float s = (float)(std::min(target - out.time, 500.0) / 1000.0);
    out.x += out.vx * s; out.y += out.vy * s; out.z += out.vz * s;
    if (target - out.time > 500.0) out.vx = out.vy = out.vz = 0;
    return true;
}

void prepareCopy(Copy& c) {
    if (c.kind == WORLD_PED) {
        PED::SET_BLOCKING_OF_NON_TEMPORARY_EVENTS(c.e, TRUE);  // the host's game decides what they do
        PED::SET_PED_CAN_RAGDOLL(c.e, FALSE);
        PED::SET_PED_CAN_RAGDOLL_FROM_PLAYER_IMPACT(c.e, FALSE);
        ENTITY::FREEZE_ENTITY_POSITION(c.e, TRUE);
    } else {
        VEHICLE::SET_VEHICLE_ENGINE_ON(c.e, TRUE, TRUE, FALSE);  // physical: steered by its speed (steer)
    }
    ENTITY::SET_ENTITY_VISIBLE(c.e, TRUE);
    ENTITY::SET_ENTITY_COLLISION(c.e, TRUE, TRUE, TRUE);
}

void showCopy(Copy& c, const CopySnap& s, Ped me, double t) {
    Vector3 pos;
    pos.x = s.x; pos.y = s.y; pos.z = s.z;
    if (c.kind == WORLD_VEHICLE) {
        if (c.dead) return;
        if (VEHICLE::GET_PED_IN_VEHICLE_SEAT(c.e, -1) == me) {  // we drive off in it: ours now, and gone from the host's street
            HitPacket hp{};
            hp.target = c.id;
            hp.reserved = HIT_TAKEN;
            for (int k = 0; k < 3; ++k) send(&hp, sizeof(hp), PACKET_HIT);  // shortcut: sent three times, not acknowledged
            c.taken = true;
            g_takenIds.push_back(c.id);
            logf("we took one of the host's cars (#%u)", c.id);
            return;
        }
        steer(c.e, c.steer, pos, s.pitch, s.roll, s.heading, s.vx, s.vy, s.vz, t);
        bool siren = (c.flags & WORLD_SIREN) != 0;
        if (siren != c.siren) {
            // shortcut: GTA VI has no known native that switches a siren on; this one makes traffic give way, and
            // may light it. Replace once SET_VEHICLE_SIREN is found (tracer, a police car in pursuit).
            VEHICLE::SET_VEHICLE_ACT_AS_IF_HAS_SIREN_ON(c.e, siren);
            AUDIO::SET_SIREN_WITH_NO_DRIVER(c.e, siren);
            c.siren = siren;
        }
        return;
    }
    if (c.dead) return;
    if (c.vehicle) {  // seated: the vehicle carries it
        Copy* car = copyOf(c.vehicle);
        if (!c.seated && car && car->e.valid()) {
            if (c.walking) { TASK::CLEAR_PED_TASKS(c.e, FALSE, FALSE); c.walking = false; }
            ENTITY::FREEZE_ENTITY_POSITION(c.e, FALSE);
            PED::SET_PED_INTO_VEHICLE(c.e, car->e, c.seat >= -1 ? c.seat : -2);
            c.seated = true;
        }
        return;
    }
    if (c.seated) {  // out of the car: moved out of the seat by SET_ENTITY_COORDS
        ENTITY::SET_ENTITY_COORDS(c.e, pos, FALSE, FALSE, FALSE, FALSE, 0.0f);
        c.seated = false;
    }
    // The real one's weapon, and whom it fights: us, or the partner (their body here); anyone else, straight ahead.
    if (c.weapon != c.armed && t >= c.nextShot) {
        if (c.weapon && giveWeapon(c.e, c.weapon)) WEAPON::SET_CURRENT_PED_WEAPON(c.e, c.weapon, TRUE, 0, FALSE, FALSE, 0);
        c.armed = c.weapon;
    }
    Vector3 at = ENTITY::GET_ENTITY_COORDS(c.e, FALSE), to = at;
    bool shooting = (c.flags & WORLD_SHOOTING) && c.armed;
    if (shooting) {
        Entity foe = (c.flags & WORLD_AT_RECEIVER) ? Entity(me) : (c.flags & WORLD_AT_SENDER) && g_body.valid() ? Entity(g_body) : Entity{};
        if (foe.valid()) to = ENTITY::GET_ENTITY_COORDS(foe, FALSE);
        float h = rad(s.heading);
        if (!foe.valid() || std::hypot(to.x - at.x, to.y - at.y) < 1.f) { to.x = at.x - std::sin(h) * 30.f; to.y = at.y + std::cos(h) * 30.f; to.z = at.z; }
    }
    // On its legs, as the partner's body (walk); raising its weapon while it shoots.
    if (!c.walking) { ENTITY::FREEZE_ENTITY_POSITION(c.e, FALSE); c.walk = Walk{}; c.walking = true; }
    walk(c.e, c.walk, pos, s.vx, s.vy, s.vz, rad(s.heading), shooting, to, t);
    // Its shots: tracer and sound only, its hits come as HIT packets.
    if (shooting && t >= c.nextShot) {
        Vector3 from = at;
        float dx = to.x - at.x, dy = to.y - at.y, l = std::hypot(dx, dy);
        if (l > 0.1f) { from.x += dx / l * 0.6f; from.y += dy / l * 0.6f; }
        from.z += 0.45f;
        MISC::SHOOT_SINGLE_BULLET_BETWEEN_COORDS(from, to, 0, TRUE, c.armed, c.e, TRUE, -1.0f, FALSE);
        c.nextShot = t + 250;
    }
}

// Our hits on a copy go to the host; the copy itself keeps its health.
// A copy killed outright here stays down until the host says whether the real one died; if not, it is made again.
void copyHits(Copy& c, Ped me, double t) {
    if (c.dead || !c.e.valid()) return;
    if (c.downAt > 0) {
        if (t - c.downAt > 1500) { dropCopy(c); c.downAt = 0; }  // the real one lived
        return;
    }
    if (c.kind == WORLD_VEHICLE) {  // our share of the damage goes to the real one
        bool mine = ENTITY::HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY(c.e, me, TRUE, FALSE);
        int lost = vehicleHit(c.e, c.health, c.body);
        if (lost > 0 && mine) {
            HitPacket hp{};
            hp.amount = (uint32_t)std::min(lost, 1000);
            hp.target = c.id;
            send(&hp, sizeof(hp), PACKET_HIT);
        }
        ENTITY::CLEAR_ENTITY_LAST_DAMAGE_ENTITY(c.e);
        if (ENTITY::IS_ENTITY_DEAD(c.e)) c.downAt = t;  // wrecked here first: the host's word decides
        return;
    }
    bool mine = ENTITY::HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY(c.e, me, TRUE, FALSE), died;
    int lost = healHit(c.e, died);
    if (lost <= 0) return;
    if (mine) {
        HitPacket hp{};
        hp.amount = (uint32_t)lost;
        hp.target = c.id;
        send(&hp, sizeof(hp), PACKET_HIT);
    }
    ENTITY::CLEAR_ENTITY_LAST_DAMAGE_ENTITY(c.e);
    if (died) c.downAt = t;
}

void updateCopies(Ped me, double t, const std::vector<WorldEntity>& in, const std::vector<uint32_t>& times, double offset);

// The host: the guest's police, while it sends any, as copies here (no sweep: our town is the real one).
void hostCopies(Ped me) {
    double t = nowMs();
    std::vector<WorldEntity> in;
    std::vector<uint32_t> times;
    double offset;
    {
        std::lock_guard<std::mutex> l(g_peerLock);
        in.swap(g_worldIn);
        times.swap(g_worldInTimes);
        offset = g_worldOffset;
    }
    updateCopies(me, t, in, times, offset);
}

void guestWorld(Ped me, const View& v) {
    double t = nowMs();
    std::vector<WorldEntity> in;
    std::vector<uint32_t> times;
    double offset, last;
    {
        std::lock_guard<std::mutex> l(g_peerLock);
        in.swap(g_worldIn);
        times.swap(g_worldInTimes);
        offset = g_worldOffset, last = g_lastWorld;
    }
    Vector3 at = ENTITY::GET_ENTITY_COORDS(me, FALSE);
    // Once shared, it stays so through a hitch: off only 30 m further, or after 8 s without a list.
    float apart = std::sqrt(dist2(at, v.x, v.y));
    bool on = g_worldOn ? v.posed && t - last < 8000 && apart < WORLD_SHARED + 30.f : v.posed && t - last < 1500 && apart < WORLD_SHARED;
    if (on != g_worldOn) {
        g_worldOn = on;
        // The *_THIS_FRAME multipliers below last one engine frame, and the script runs at ~20 a second: our town
        // came back between two. These caps stay set until changed (LuzLink's notes).
        vh::invoke<void>(0x5500241FDEFFE663ull, on ? 0.0f : 1.0f);  // vehicle density cap
        vh::invoke<void>(0x370CEFE995818886ull, on ? 0.0f : 1.0f);  // ambient ped density cap
        if (!on) dropAllCopies();
        logf(on ? "near the host: its people and traffic replace ours" : "away from the host: our own town again");
        if (v.posed) showNotification(tr(on ? T_WORLD_ON : T_WORLD_OFF));
    }
    if (!on) return;
    // Our own town stops filling up, and what it made around us goes.
    PED::SET_PED_DENSITY_MULTIPLIER_THIS_FRAME(0.0f);
    PED::SET_SCENARIO_PED_DENSITY_MULTIPLIER_THIS_FRAME(0.0f);
    VEHICLE::SET_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME(0.0f);
    VEHICLE::SET_RANDOM_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME(0.0f);
    VEHICLE::SET_PARKED_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME(0.0f);
    static double nextSweep = 0;
    if (t >= nextSweep) {
        nextSweep = t + 500;
        static Entity found[256];
        int n = nearby(me, false, found, 128);
        n += nearby(me, true, found + n, 128);
        Vehicle mine = PED::IS_PED_IN_ANY_VEHICLE(me, FALSE, FALSE, FALSE) ? PED::GET_VEHICLE_PED_IS_USING(me, FALSE) : Vehicle{};
        bool wanted = PLAYER::GET_PLAYER_WANTED_LEVEL(me) > 0;
        for (int i = 0; i < n; ++i) {
            Entity e = found[i];
            if (e == me || e == mine || e == g_body || e == g_car || isCopy(e) || ENTITY::IS_ENTITY_A_MISSION_ENTITY(e)) continue;
            // Never the other hero, nor shopkeepers and people at work (an interior, a scenario): they are the story's.
            if (!ENTITY::IS_ENTITY_A_VEHICLE(e) && (PED::IS_PED_A_PLAYER(e) || e == PLAYER::VI_GET_SECONDARY_PLAYER_PED() ||
                                                    INTERIOR::GET_INTERIOR_FROM_ENTITY(e) != 0))
                continue;  // people outdoors at a scenario go too: the host sends its own, and the guest had both
            if (wanted && isPolice(e)) continue;  // the police after us are ours to keep (and sent to the host)
            // People and cars all go, parked ones within the host's parked range (it sends its own) but our own last car.
            // GET_ENTITY_POPULATION_TYPE is not GTA V's here (4, 5, 6 and 8 seen on 14/12/2026): the mission flag decides.
            if (ENTITY::IS_ENTITY_A_VEHICLE(e)) {
                if (e == PLAYER::GET_PLAYERS_LAST_VEHICLE() || e == g_myCar) continue;  // the car we came in, or took from the host
            } else if (mine.valid() && PED::IS_PED_IN_ANY_VEHICLE(e, FALSE, FALSE, FALSE) && PED::GET_VEHICLE_PED_IS_USING(e, FALSE) == mine) {
                continue;  // someone in our own car
            }
            removeEntity(e);
            ++g_dRemoved;
        }
    }
    updateCopies(me, t, in, times, offset);
}

// What the spawner made since the last frame: each goes to its copy, or away if nobody wants it any more.
void collectSpawns(double t) {
    while (!g_spawnDone.empty()) {
        SpawnJob j = g_spawnDone.front();
        g_spawnDone.pop_front();
        if (j.id == JOB_PARTNER_CAR) { partnerCarMade(j); continue; }
        Copy* c = copyOf(j.id);
        if (c && !spawnQueued(j.id)) c->pending = false;
        if (!j.ok) { ++g_dRefused; if (c) c->seen = 0; continue; }  // dropped; the next list brings it back
        if (!c || c->taken || c->e.valid() || c->model != j.model) { removeEntity(j.e); continue; }
        c->e = j.e;
        c->downAt = 0;
        c->dead = c->walking = c->seated = false;
        c->armed = 0;
        prepareCopy(*c);
        if (!c->e.valid()) continue;
        ENTITY::SET_ENTITY_ALPHA(c->e, 40, FALSE);
        c->fadeFrom = t;
        ++g_dMade;
        c->lookVersion = 0;
    }
}

// ---- vehicle looks (PACKET_LOOK) ------------------------------------------
// The same model is not the same car: paint, rims and tints are parts (ViceHook getVehicleParts), drawn by each game
// on its own, so a copy wore other colours than the real car (14/12/2026). Each side sends the parts of its own car,
// the host those of the vehicles it shares; the receiver puts them all on (addVehiclePart replaces within a slot).

void sendLook(uint16_t id, Vehicle car) {
    LookPacket p{};
    int n = getVehicleParts(car, p.parts, LOOK_MAX);
    if (n < 0) return;  // ViceHook.log says why
    p.id = id;
    p.count = (uint8_t)std::min(n, LOOK_MAX);
    send(&p, 4 + 4 * p.count, PACKET_LOOK);
    ++g_dLooksSent;
}

void lookTick(Ped me, double t) {
    static double nextMine = 0, nextShared = 0;
    if (t >= nextMine) {  // our own car, every 2 s while in it: the partner may have come later, or lost one
        nextMine = t + 2000;
        if (PED::IS_PED_IN_ANY_VEHICLE(me, FALSE, FALSE, FALSE)) sendLook(LOOK_MY_CAR, PED::GET_VEHICLE_PED_IS_USING(me, FALSE));
    }
    if (!S.host || t < nextShared) return;
    nextShared = t + 100;
    // One shared vehicle every 100 ms: one never sent first, then the one sent longest ago (again after 5 s).
    Tracked* pick = nullptr;
    for (Tracked& k : g_tracked)
        if (t - k.seen < 1000 && t - k.lookSent > 5000 && (!pick || k.lookSent < pick->lookSent) &&
            ENTITY::DOES_ENTITY_EXIST(k.e) && ENTITY::IS_ENTITY_A_VEHICLE(k.e))
            pick = &k;
    if (!pick) return;
    pick->lookSent = t;
    sendLook(pick->id, pick->e);
}

// One car a frame gets the parts it lacks.
void applyLooks() {
    auto latest = [](uint16_t id, std::vector<uint32_t>& parts, uint32_t& version) {
        std::lock_guard<std::mutex> l(g_peerLock);
        auto it = g_looksIn.find(id);
        if (it == g_looksIn.end()) return false;
        parts = it->second.parts;
        version = it->second.version;
        return true;
    };
    std::vector<uint32_t> parts;
    uint32_t version = 0;
    if (g_car.valid() && latest(LOOK_MY_CAR, parts, version) && version != g_carLookVersion) {
        for (uint32_t part : parts) addVehiclePart(g_car, part);
        g_carLookVersion = version;
        ++g_dLooks;
        return;
    }
    for (Copy& c : g_copies) {
        if (c.kind != WORLD_VEHICLE || !c.e.valid() || c.dead || !latest(c.id, parts, version) || version == c.lookVersion) continue;
        for (uint32_t part : parts) addVehiclePart(c.e, part);
        c.lookVersion = version;
        ++g_dLooks;
        return;
    }
}

// A line every 10 s while a world is shared: what the report of a game (net_report.php) needs to tell why two screens
// differ, without anyone watching the game.
void worldReport(double t) {
    static double next = 0;
    if (t < next) return;
    next = t + 10000;
    if (S.host) {
        if (g_dListed || g_dLooksSent)
            logf("world: %d listed for the partner (%d parked) of the %d people and %d vehicles the game names around us, %d looks sent, %d copies of theirs",
                 g_dListed, g_dParked, g_dPeds, g_dVehicles, g_dLooksSent, (int)g_copies.size());
        g_dListed = 0;
    } else if (g_worldOn) {
        int waiting = 0, cars = 0;
        for (const Copy& c : g_copies) {
            if (!c.e.valid()) ++waiting;
            if (c.kind == WORLD_VEHICLE) ++cars;
        }
        logf("world: %d copies (%d vehicles, %d not made yet), +%d made, -%d dropped, %d refused by the game, %d of ours removed, %d looks put on, %.1f m off on average and %.1f at most",
             (int)g_copies.size(), cars, waiting, g_dMade, g_dDropped, g_dRefused, g_dRemoved, g_dLooks, g_gapN ? g_gapSum / g_gapN : 0.0, g_gapMax);
    }
    g_gapSum = 0; g_gapMax = 0; g_gapN = 0;
    g_dMade = g_dDropped = g_dRefused = g_dRemoved = g_dLooks = g_dLooksSent = 0;
}

// The partner's list into our copies: the host's people and traffic for the guest, the guest's police for the host.
void updateCopies(Ped me, double t, const std::vector<WorldEntity>& in, const std::vector<uint32_t>& times, double offset) {
    double lastList;
    {
        std::lock_guard<std::mutex> l(g_peerLock);
        lastList = g_lastWorld;
    }
    for (size_t i = 0; i < in.size(); ++i) {
        const WorldEntity& r = in[i];
        if (std::find(g_takenIds.begin(), g_takenIds.end(), r.id) != g_takenIds.end()) continue;  // ours now (the host's ids are never reused)
        if (r.id == g_adoptedId && t - g_adoptedAt < 3000) continue;  // just become the partner's own car (adoptCopy)
        Copy* c = copyOf(r.id);
        if (c && c->model != r.model) { dropCopy(*c); c->model = r.model; c->snaps.clear(); c->dead = c->walking = c->seated = false; c->armed = 0; }
        if (!c) {
            g_copies.push_back(Copy{});
            c = &g_copies.back();
            c->id = r.id;
            c->model = r.model;
        }
        c->kind = r.kind;
        c->flags = r.flags;
        c->weapon = r.weapon;
        c->vehicle = r.vehicle;
        c->seat = r.seat;
        c->seen = t;
        if (c->snaps.empty() || times[i] > c->snaps.back().time)
            c->snaps.push_back({(double)times[i], r.x, r.y, r.z, r.heading, r.pitch, r.roll, r.vx, r.vy, r.vz});
        while (c->snaps.size() > 8) c->snaps.pop_front();
    }
    double target = t - offset - WORLD_DELAY_MS;
    for (size_t i = 0; i < g_copies.size();) {
        Copy& c = g_copies[i];
        if (c.taken) { g_copies.erase(g_copies.begin() + i); continue; }  // ours now: forgotten, not deleted
        // Gone from the partner's lists for 1.5 s of lists (parked cars come every 500 ms), or no list at all for 8 s.
        // Not "unseen for 1 s": a one-second hitch of the host's game dropped every copy at once (14/12/2026).
        if (lastList - c.seen > 1500 || t - c.seen > 8000) { dropCopy(c); ++g_dDropped; g_copies.erase(g_copies.begin() + i); continue; }
        ++i;
        CopySnap s;
        if (!copyPose(c, target, s)) continue;
        if (c.e.valid() && !ENTITY::DOES_ENTITY_EXIST(c.e)) c.e = Entity{};
        if (!c.e.valid()) {
            // Four at a time with the three spawners: each takes a few frames, and the nearest come first (the host's
            // order). One at a time left a guest driving with 4 to 20 copies where 40 to 60 stood (14/12/2026).
            if (c.pending || (c.flags & WORLD_DEAD) || g_spawnTodo.size() + g_spawnBusy >= 4) continue;
            if (c.vehicle && !(copyOf(c.vehicle) && copyOf(c.vehicle)->e.valid())) continue;  // its car first
            Vector3 pos;
            pos.x = s.x; pos.y = s.y; pos.z = s.z;
            g_spawnTodo.push_back({c.id, c.kind, c.model, pos, s.heading, Entity{}, false});
            c.pending = true;
            continue;
        }
        if (c.fadeFrom >= 0) {
            double k = (t - c.fadeFrom) / 600.0;
            if (k >= 1) { ENTITY::RESET_ENTITY_ALPHA(c.e); c.fadeFrom = -1; }
            else ENTITY::SET_ENTITY_ALPHA(c.e, 40 + (int)(k * 215), FALSE);
        }
        if ((c.flags & WORLD_DEAD) && !c.dead && c.kind == WORLD_VEHICLE) {  // destroyed in the host's game
            VEHICLE::EXPLODE_VEHICLE(c.e, TRUE, FALSE, Entity{});
            c.dead = true;
        }
        if ((c.flags & WORLD_DEAD) && !c.dead && c.kind == WORLD_PED) {  // died in the host's game
            if (c.walking) TASK::CLEAR_PED_TASKS(c.e, FALSE, FALSE);
            ENTITY::FREEZE_ENTITY_POSITION(c.e, FALSE);
            PED::SET_PED_CAN_RAGDOLL(c.e, TRUE);
            ENTITY::SET_ENTITY_HEALTH(c.e, 0, Entity{}, FALSE, FALSE);
            c.dead = true;
            c.downAt = 0;
        }
        if (c.downAt == 0) showCopy(c, s, me, t);
        if (c.fadeFrom < 0 && !c.dead && !c.seated && !c.taken && c.e.valid()) {  // settled: how far from where it should be
            Vector3 at = ENTITY::GET_ENTITY_COORDS(c.e, FALSE);
            float gap = std::sqrt((at.x - s.x) * (at.x - s.x) + (at.y - s.y) * (at.y - s.y));
            g_gapSum += gap;
            g_gapMax = std::fmax(g_gapMax, gap);
            ++g_gapN;
        }
        copyHits(c, me, t);
    }
}

// Hits on the partner's body. In the host's game everything that hurts it counts (the host's police and people are
// the real ones); in the guest's, only the guest's own hits (its police are not the real ones).
// Hits on the car the body drives go to the real car instead (drive, HIT_YOUR_CAR).
void bodyHits(Ped me) {
    if (!g_body.valid() || !g_bodyVisible || g_bodyDead || g_seated) return;
    if (nowMs() - g_bodyShownAt < 1500) {  // just made or shown: what it takes now is its own placing, not a hit
        int full = ENTITY::GET_ENTITY_MAX_HEALTH(g_body, FALSE);
        if (ENTITY::GET_ENTITY_HEALTH(g_body) < full) ENTITY::SET_ENTITY_HEALTH(g_body, full, Entity{}, FALSE, FALSE);
        return;
    }
    bool mine = ENTITY::HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY(g_body, me, TRUE, FALSE), died;
    int lost = healHit(g_body, died);
    if (lost <= 0) return;
    if ((S.host && !inDuel()) || mine) {  // in a duel, only our own hits count
        HitPacket hp{};
        hp.amount = (uint32_t)lost;
        send(&hp, sizeof(hp), PACKET_HIT);
        logf("partner hit: -%d%s%s", lost, mine ? " (by us)" : "", died ? ", their body killed outright" : "");
    }
    ENTITY::CLEAR_ENTITY_LAST_DAMAGE_ENTITY(g_body);
    if (died) {  // follow() makes a new one, unless the partner really died
        removeEntity(g_body);
        g_bodyVisible = g_walking = false;
    }
}

// What our character lost in the partner's game.
// shortcut: armour is not used up first, as the game would; health only
void takeHits(Ped me) {
    std::deque<HitPacket> hits;
    {
        std::lock_guard<std::mutex> l(g_peerLock);
        hits.swap(g_peer.hits);
    }
    if (hits.empty() || PED::IS_PED_DEAD_OR_DYING(me, TRUE)) return;
    int h = ENTITY::GET_ENTITY_HEALTH(me), lost = 0;
    for (const HitPacket& hp : hits) {
        if (hp.target == HIT_YOUR_CAR && hp.reserved == HIT_TAKEN) {
            // The partner drives off in their copy of our parked car: theirs now. Ours becomes the copy of it, driven
            // by their poses (it neither vanishes nor comes back).
            if (g_myCar.valid() && ENTITY::DOES_ENTITY_EXIST(g_myCar) && !inCar(me, g_myCar)) {
                if (g_car.valid() && g_car != g_myCar) removeCar();
                if (!g_car.valid()) ownCar(g_myCar, modelOf(g_myCar));
                logf("the partner took our parked car");
            }
            g_myCar = Vehicle{};
        } else if (hp.target == HIT_YOUR_CAR) {
            if (PED::IS_PED_IN_ANY_VEHICLE(me, FALSE, FALSE, FALSE)) damageVehicle(PED::GET_VEHICLE_PED_IS_USING(me, FALSE), (int)hp.amount, g_body);
        } else {
            lost += (int)hp.amount;
        }
    }
    if (lost == 0) return;
    if (inDuel()) {
        if (g_duel.phase != DUEL_FIGHT || nowMs() < g_duel.shield) return;  // the countdown, or just up again
        int full = ENTITY::GET_ENTITY_MAX_HEALTH(me, FALSE), downAt = std::max(15, full / 9);  // 20 of 180
        if (h - lost <= downAt) {  // never a real death: Jason and Lucia would wake up at the hospital
            duelPoint(me);
            duelGetUp(me, partnerView());
            return;
        }
    }
    ENTITY::SET_ENTITY_HEALTH(me, h > lost ? h - lost : 0, Entity{}, FALSE, FALSE);
    logf("hit in the partner's game: health %d -> %d", h, ENTITY::GET_ENTITY_HEALTH(me));
}

// Once a second while a partner is there: a ping (round trip, clocks, the game's id) and a line of measures.
void sessionTick(Ped me, const View& v, uint32_t frames, uint32_t lateFrames) {
    PingPacket pg{};
    pg.sent = (uint32_t)wallMs();
    char line[600];
    {
        std::lock_guard<std::mutex> l(g_peerLock);
        pg.echo = g_peer.pingSent;
        pg.hold = g_peer.pingSent ? (uint32_t)(nowMs() - g_peer.pingAt) : 0;
        pg.session = g_session;
        Vector3 at = ENTITY::GET_ENTITY_COORDS(me, FALSE);
        float dz = at.z - v.z;
        snprintf(line, sizeof(line),
                 "{\"rtt\":%d,\"clock\":%d,\"rx\":%u,\"rxB\":%u,\"tx\":%u,\"txB\":%u,\"lost\":%u,\"late\":%u,\"gap\":%.0f,"
                 "\"jit\":%.1f,\"fps\":%u,\"held\":%u,\"snaps\":%u,\"copies\":%u,\"world\":%u,\"hitsOut\":%u,\"hitsIn\":%u,"
                 "\"dist\":%.0f,\"car\":%d,\"wanted\":%d,\"theirs\":%d,\"shared\":%d,\"body\":%d}",
                 g_peer.rtt, g_peer.clock, g_peer.rx, g_peer.rxBytes, g_tx.exchange(0), g_txBytes.exchange(0), g_peer.lost, g_peer.late,
                 g_peer.maxGap, g_peer.jitterN ? g_peer.jitterSum / g_peer.jitterN : 0.0, frames, lateFrames, g_snaps,
                 (unsigned)g_copies.size(), g_peer.worldIn, g_hitsOut.exchange(0), g_peer.hitsIn,
                 v.posed ? std::sqrt(dist2(at, v.x, v.y) + dz * dz) : -1.f, (int)PED::IS_PED_IN_ANY_VEHICLE(me, FALSE, FALSE, FALSE),
                 PLAYER::GET_PLAYER_WANTED_LEVEL(me), g_peer.wanted, (int)g_worldOn, (int)g_bodyVisible);
        g_peer.rx = g_peer.rxBytes = g_peer.lost = g_peer.late = g_peer.jitterN = g_peer.worldIn = g_peer.hitsIn = 0;
        g_peer.maxGap = g_peer.jitterSum = 0;
    }
    g_snaps = 0;
    send(&pg, sizeof(pg), PACKET_PING);
    sessionStats(line);
}

void scriptMain() {
    logf("script started (ViceHook %06X, game %u)", getHookVersion(), getGameVersion());
    double nextPose = 0, nextHello = 0, nextState = 0, nextShot = 0, nextWorld = 0, nextSession = 0, lastShot = -1e9;
    uint32_t frames = 0, lateFrames = 0;
    for (;;) {
        double t = nowMs();
        Ped me = PLAYER::PLAYER_PED_ID();
        Vector3 p = ENTITY::GET_ENTITY_COORDS(me, FALSE);
        // Nothing of the partner until the game is really in play (no loading screen, screen faded in, for 5 s):
        // making the host's people and deleting ours while the guest's game still loaded dropped it to 2 images a
        // second and left it on a black screen (14/12/2026). Once in play, it stays so (a death fades out too).
        // 90 s at most, in case these two natives answer otherwise in this build.
        static double inPlaySince = -1, scriptStart = t;
        static bool ready = false;
        if (!ready) {
            bool inPlay = !DLC::GET_IS_LOADING_SCREEN_ACTIVE() && CAM::IS_SCREEN_FADED_IN();
            if (!inPlay) inPlaySince = -1;
            else if (inPlaySince < 0) inPlaySince = t;
            if ((inPlaySince >= 0 && t - inPlaySince > 5000) || t - scriptStart > 90000) {
                ready = true;
                logf("the game is in play after %.0f s: the partner comes in", (t - scriptStart) / 1000);
            } else {
                if (g_sock != INVALID_SOCKET && t >= nextHello) {  // the partner knows we are coming
                    HelloPacket h{};
                    strncpy(h.name, S.name.c_str(), NAME_MAX - 1);
                    h.model = S.model;
                    h.color = S.color;
                    send(&h, sizeof(h), PACKET_HELLO);
                    nextHello = t + 1000;
                }
                WAIT(0);
                continue;
            }
        }
        if (g_sock != INVALID_SOCKET) {
            if (t >= nextHello) {
                HelloPacket h{};
                strncpy(h.name, S.name.c_str(), NAME_MAX - 1);
                // The character really played, so that each is seen as they see themselves: the one chosen in the
                // settings showed a guest playing Jason as Lucia (14/12/2026). A switch of hero follows within a second.
                uint64_t played = modelOf(me);
                h.model = played ? played : S.model;
                h.color = S.color;
                send(&h, sizeof(h), PACKET_HELLO);
                nextHello = t + 1000;
            }
            uint32_t held = 0;
            {
                alignas(8) uint64_t w = 0;
                if (WEAPON::GET_CURRENT_PED_WEAPON(me, reinterpret_cast<Any>(&w), 0, FALSE)) held = (uint32_t)w;
                if (held == WEAPON::_GET_DEFAULT_UNARMED_WEAPON_HASH(me)) held = 0;
            }
            if (t >= nextState) {
                shareWorld(me, partnerView());
                StatePacket st{};
                st.weapon = held;
                if (S.host && S.guestCheats) st.flags |= STATE_CHEATS;
                st.hour = (uint8_t)CLOCK::GET_CLOCK_HOURS();
                st.minute = (uint8_t)CLOCK::GET_CLOCK_MINUTES();
                int wanted = PLAYER::GET_PLAYER_WANTED_LEVEL(me);
                st.wanted = (uint8_t)(wanted < 0 ? 0 : wanted > 5 ? 5 : wanted);
                struct { StatePacket s; WeatherState w; } full{st, {}};
                if (S.host) {  // the weather: the host's, for the guest to take (shareWorld)
                    alignas(16) uint32_t from[4] = {}, to[4] = {};
                    alignas(16) float blend[4] = {};
                    MISC::GET_CURR_WEATHER_STATE(reinterpret_cast<Any>(from), reinterpret_cast<Any>(to), reinterpret_cast<Any>(blend));
                    full.w.from = from[0] ? from[0] : MISC::GET_PREV_WEATHER_TYPE_HASH_NAME();
                    full.w.to = to[0] ? to[0] : MISC::GET_NEXT_WEATHER_TYPE_HASH_NAME();
                    full.w.blend = blend[0] >= 0 && blend[0] <= 1 ? blend[0] : 0;
                }
                send(&full, sizeof(full), PACKET_STATE);
                nextState = t + 250;
            }
            // Where the camera looks, 80 m out: where shots go and where the weapon points.
            // shortcut: 80 m along the camera, not the point the bullet hit
            Vector3 aimAt;
            {
                Vector3 cam = CAM::GET_FINAL_RENDERED_CAM_COORD(), r = CAM::GET_GAMEPLAY_CAM_ROT(2);
                float pitch = rad(r.x), yaw = rad(r.z);
                aimAt.x = cam.x - std::sin(yaw) * std::cos(pitch) * 80.f;
                aimAt.y = cam.y + std::cos(yaw) * std::cos(pitch) * 80.f;
                aimAt.z = cam.z + std::sin(pitch) * 80.f;
            }
            if (held && t >= nextShot && PED::IS_PED_SHOOTING(me)) {
                ShotPacket sh{};
                sh.weapon = held;
                sh.x = aimAt.x; sh.y = aimAt.y; sh.z = aimAt.z;
                send(&sh, sizeof(sh), PACKET_SHOT);
                nextShot = t + 60;
                lastShot = t;
            }
            if (t >= nextPose) {
                PosePacket ps{};
                ps.timeMs = (uint32_t)t;
                ps.x = p.x; ps.y = p.y; ps.z = p.z;
                ps.heading = ENTITY::GET_ENTITY_HEADING(me);
                Vehicle car = PED::IS_PED_IN_ANY_VEHICLE(me, FALSE, FALSE, FALSE) ? PED::GET_VEHICLE_PED_IS_USING(me, FALSE) : Vehicle{};
                int seat = -2;
                if (car.valid())
                    for (int st = -1; st < 8; ++st)
                        if (VEHICLE::GET_PED_IN_VEHICLE_SEAT(car, st) == me) { seat = st; break; }
                if (car.valid() && car == g_car && seat == -1 && !g_seated && g_boardAt == 0) {
                    // At the wheel of the partner's parked car: ours from now, as when a guest takes one of the host's.
                    // Their game hands its real one over to our poses (takeHits).
                    HitPacket hp{};
                    hp.target = HIT_YOUR_CAR;
                    hp.reserved = HIT_TAKEN;
                    for (int k = 0; k < 3; ++k) send(&hp, sizeof(hp), PACKET_HIT);  // shortcut: sent three times, not acknowledged
                    ENTITY::SET_ENTITY_INVINCIBLE(g_car, FALSE);
                    VEHICLE::SET_VEHICLE_CAN_BE_VISIBLY_DAMAGED(g_car, TRUE);
                    VEHICLE::SET_VEHICLE_TYRES_CAN_BURST(g_car, TRUE);
                    g_car = Vehicle{};
                    g_carModel = g_carWanted = 0;
                    logf("we took the partner's parked car");
                }
                if (car.valid() && car == g_car) {  // riding in the partner's car: their game seats our body in the real one
                    ps.flags = POSE_IN_YOUR_CAR | (uint8_t)(((seat + 2) & 15) << POSE_SEAT_SHIFT);
                    car = Vehicle{};
                } else if (!car.valid()) {
                    // What the body must be seen doing, from the moment it starts (MOTION_*, since 0.5.6).
                    int to = PED::IS_PED_GETTING_INTO_A_VEHICLE(me) ? PED::GET_SEAT_PED_IS_TRYING_TO_ENTER(me) : -9;
                    if (to >= -1 && to <= 12) {
                        ps.motion |= MOTION_ENTERING;
                        ps.flags |= (uint8_t)(((to + 2) & 15) << POSE_SEAT_SHIFT);
                        Vehicle target = PED::GET_VEHICLE_PED_IS_ENTERING(me, FALSE);
                        if (g_car.valid() && target == g_car) ps.motion |= MOTION_YOUR_CAR;
                    } else if (PED::IS_PED_RAGDOLL(me)) ps.motion |= MOTION_RAGDOLL;
                }
                if (car.valid()) {  // the vehicle's pose: the partner's copy of it carries the body
                    // shortcut: a passenger of a third car (a taxi) sends it as its own, so the partner sees a copy of it
                    // driven by our body; send the seat and the driver once a mission needs it
                    Vector3 c = ENTITY::GET_ENTITY_COORDS(car, FALSE), r = ENTITY::GET_ENTITY_ROTATION(car, 2);
                    ps.x = c.x; ps.y = c.y; ps.z = c.z;
                    ps.heading = ENTITY::GET_ENTITY_HEADING(car);
                    ps.pitch = r.x; ps.roll = r.y;
                    ps.vehicle = modelOf(car);
                    ps.flags = POSE_IN_VEHICLE;
                    g_myCar = car;  // the partner has a copy of this one from now, and keeps it where we leave it
                    if (ENTITY::IS_ENTITY_DEAD(car)) ps.flags |= POSE_WRECKED;
                }
                if (PED::IS_PED_DEAD_OR_DYING(me, TRUE)) ps.flags |= POSE_DEAD;
                Vector3 vel = speedOf(car.valid() ? Entity(car) : Entity(me));
                ps.vx = vel.x; ps.vy = vel.y; ps.vz = vel.z;
                if (held && !car.valid() && (CAM::IS_AIM_CAM_ACTIVE() || t - lastShot < 800)) {
                    ps.motion |= MOTION_AIM;
                    ps.ax = aimAt.x; ps.ay = aimAt.y; ps.az = aimAt.z;
                }
                send(&ps, sizeof(ps), PACKET_POSE);
                nextPose = t + 50;  // 20 times a second
            }
        }
        View v = partnerView();
        // Nobody has a copy of our car (no partner, or they let go of it 250 m from us, as follow() does): for them
        // it is a parked car as any other again.
        if (g_myCar.valid() && (!v.present || !ENTITY::DOES_ENTITY_EXIST(g_myCar) || dist2(ENTITY::GET_ENTITY_COORDS(g_myCar, FALSE), p.x, p.y) > 250.f * 250.f))
            g_myCar = Vehicle{};
        g_lastFrame = t;
        pumpOutbox(t);
        duelTick(me, v, t);
        heistTick(me, v, t);
        ++frames;
        if (v.late) ++lateFrames;
        if (t >= nextSession) {
            if (v.present && g_sock != INVALID_SOCKET) sessionTick(me, v, frames, lateFrames);
            frames = lateFrames = 0;
            nextSession = t + 1000;
        }
        if (v.posed) { bodyHits(me); follow(v); arm(v); hunted(me, v); }
        else hideBody();
        takeHits(me);
        collectSpawns(t);
        lookTick(me, t);
        applyLooks();
        worldReport(t);
        if (S.host) {
            if (v.posed && t >= nextWorld) { sendWorld(me, v, false); nextWorld = t + 100; }
            hostCopies(me);
        } else {
            guestWorld(me, v);
            if (g_worldOn && t >= nextWorld && PLAYER::GET_PLAYER_WANTED_LEVEL(me) > 0) { sendWorld(me, v, true); nextWorld = t + 100; }
        }
        applyWorldHits();
        fireShots();
        if (g_teleportAsked.exchange(false) && v.posed) {
            Vector3 to;
            to.x = v.x + 1.5f; to.y = v.y; to.z = v.z;
            ENTITY::SET_ENTITY_COORDS_NO_OFFSET(me, to, FALSE, FALSE, FALSE, -1.0f);
            logf("teleported next to the partner");
        }
        while (!g_typed.empty()) {
            std::string line = g_typed.front();
            g_typed.pop_front();
            runLine(line, v);
        }
        draw(v, p);
        WAIT(0);
    }
}

// Typing in the console: Enter runs the line, Esc closes, Up brings the last line back.
// Modifiers as the key handler saw them: while the console blocks the keyboard, ViceHook makes GetAsyncKeyState
// answer "up" to plugins too, and Shift never seemed held (no / and no digits on an AZERTY keyboard).
BYTE g_mods[256];

void consoleKey(DWORD key) {
    switch (key) {
        case VK_RETURN:
            if (!g_input.empty()) { g_typed.push_back(g_input); g_lastSent = g_input; }
            g_input.clear();
            return;
        case VK_ESCAPE: g_consoleOpen = false; return;
        case VK_UP: g_input = g_lastSent; return;
        case VK_BACK:
            while (!g_input.empty() && ((unsigned char)g_input.back() & 0xC0) == 0x80) g_input.pop_back();
            if (!g_input.empty()) g_input.pop_back();
            return;
    }
    BYTE state[256] = {};
    for (int k : {VK_SHIFT, VK_CONTROL, VK_MENU, VK_LSHIFT, VK_RSHIFT, VK_LCONTROL, VK_RCONTROL, VK_LMENU, VK_RMENU}) state[k] = g_mods[k];
    state[VK_SHIFT] |= state[VK_LSHIFT] | state[VK_RSHIFT];
    state[VK_CONTROL] |= state[VK_LCONTROL] | state[VK_RCONTROL];
    state[VK_MENU] |= state[VK_LMENU] | state[VK_RMENU];
    if (GetKeyState(VK_CAPITAL) & 1) state[VK_CAPITAL] |= 1;
    wchar_t w[8];
    int n = ToUnicode(key, MapVirtualKeyW(key, MAPVK_VK_TO_VSC), state, w, 8, 4);  // 4: keep dead-key state alone
    if (n <= 0) return;
    char b[32];
    int m = WideCharToMultiByte(CP_UTF8, 0, w, n, b, sizeof(b), nullptr, nullptr);
    if (m <= 0 || (unsigned char)b[0] < 0x20 || g_input.size() + m >= CHAT_MAX) return;
    g_input.append(b, m);
}

// F6: the console (larp keeps F7 for its first-person view). Ctrl + F8: go to your partner.
void onKey(DWORD key, WORD, BYTE, BOOL, BOOL, BOOL wasDownBefore, BOOL isUpNow) {
    switch (key) {
        case VK_SHIFT: case VK_LSHIFT: case VK_RSHIFT: case VK_CONTROL: case VK_LCONTROL: case VK_RCONTROL:
        case VK_MENU: case VK_LMENU: case VK_RMENU: g_mods[key] = isUpNow ? 0 : 0x80; return;
    }
    if (isUpNow) return;
    if (key == VK_F6) {
        if (!wasDownBefore) { g_consoleOpen = !g_consoleOpen; g_openedAt = nowMs(); }
        return;
    }
    if (g_consoleOpen) { consoleKey(key); return; }
    if (key == VK_F8 && GetAsyncKeyState(VK_CONTROL) < 0) g_teleportAsked = true;
    if (key == VK_F3 && !wasDownBefore) g_duelKey = g_mods[VK_CONTROL] || g_mods[VK_LCONTROL] || g_mods[VK_RCONTROL] ? 2 : 1;  // duel
    // Only a notice: ViceMenu 0.9.1 itself asks leonidaAllowsCheats before opening and before any of its hotkeys.
    if (key == VK_F4 && !wasDownBefore && !S.host && !g_cheatsAllowed) showNotification(tr(T_CHEATS_OFF));
}

}  // namespace

// Asked by ViceMenu (our patch in external/vicehook/menu/menu.cpp) before it opens: the host always may, the guest
// when the host allowed it. shortcut: a courtesy lock, as each player runs their own game; removing the .asi undoes it
extern "C" __declspec(dllexport) BOOL leonidaAllowsCheats() { return S.host || g_cheatsAllowed; }
// Asked by ViceMenu (same patch) each frame: while our console is open, the keys typed are ours, not the menu's.
extern "C" __declspec(dllexport) BOOL solanaTyping() { return g_consoleOpen; }

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) {
        g_module = module;
        loadSettings();
        _wremove((g_dir + L"\\SolanaOnline.net").c_str());  // the last game's: the app must not read it as this one's
        if (openNetwork()) {
            g_running = true;
            // CreateThread, not std::thread: the CRT pins the DLL for as long as its thread runs, so a hot reload
            // never unloaded the old copy and the new one found the port taken.
            g_thread = CreateThread(nullptr, 0, receiveThread, nullptr, 0, nullptr);
        } else {
            logf("network closed: SolanaOnline will talk to nobody");
        }
        scriptRegister(module, scriptMain);
        for (int i = 0; i < 3; ++i) scriptRegister(module, spawnerMain);  // the waiting for models, apart (spawnerMain)
        keyboardHandlerRegister(onKey);
    } else if (reason == DLL_PROCESS_DETACH) {
        keyboardHandlerUnregister(onKey);
        scriptUnregister(module);
        if (g_sock != INVALID_SOCKET) {
            send(nullptr, 0, PACKET_BYE);
            g_running = false;
            closesocket(g_sock);
            // No join under the loader lock: wait until the thread has left its loop.
            for (int i = 0; i < 100 && !g_threadDone; ++i) Sleep(10);
            Sleep(20);
            if (g_thread) CloseHandle(g_thread);
            g_sock = INVALID_SOCKET;
        }
    }
    return TRUE;
}
