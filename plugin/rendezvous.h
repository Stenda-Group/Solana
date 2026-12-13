// Meeting through home routers without opening a port: this socket's public address, asked to a STUN server
// (RFC 5389), and the "ip:port" texts exchanged with the app. Pure functions: rendezvous_test.cpp runs them.
#pragma once
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>

constexpr uint32_t STUN_COOKIE = 0x2112A442;

// A binding request: 20 bytes, the 12 last ones chosen by the caller.
inline void stunRequest(unsigned char out[20], const unsigned char id[12]) {
    const unsigned char head[8] = {0x00, 0x01, 0x00, 0x00, 0x21, 0x12, 0xA4, 0x42};
    memcpy(out, head, 8);
    memcpy(out + 8, id, 12);
}

// The address a STUN answer carries, as "a.b.c.d:port"; empty when it is not one.
inline std::string stunParse(const unsigned char* p, int n) {
    if (n < 20 || p[0] != 0x01 || p[1] != 0x01 || p[4] != 0x21 || p[5] != 0x12 || p[6] != 0xA4 || p[7] != 0x42) return "";
    int end = 20 + ((p[2] << 8) | p[3]);
    if (end > n) end = n;
    std::string plain;
    for (int i = 20; i + 4 <= end;) {
        int type = (p[i] << 8) | p[i + 1], len = (p[i + 2] << 8) | p[i + 3];
        const unsigned char* v = p + i + 4;
        if (i + 4 + len > end) break;
        if ((type == 0x0020 || type == 0x0001) && len >= 8 && v[1] == 0x01) {
            bool x = type == 0x0020;  // XOR-MAPPED-ADDRESS: the cookie is mixed in
            int port = ((v[2] << 8) | v[3]) ^ (x ? 0x2112 : 0);
            char text[32];
            snprintf(text, sizeof(text), "%d.%d.%d.%d:%d", v[4] ^ (x ? 0x21 : 0), v[5] ^ (x ? 0x12 : 0), v[6] ^ (x ? 0xA4 : 0), v[7] ^ (x ? 0x42 : 0), port);
            if (x) return text;
            plain = text;
        }
        i += 4 + ((len + 3) & ~3);
    }
    return plain;
}

// "a.b.c.d:port" -> the four bytes and the port; false for anything else.
inline bool parseEndpoint(const char* text, unsigned char ip[4], int& port) {
    int a, b, c, d, p, used = 0;
    if (sscanf(text, "%d.%d.%d.%d:%d%n", &a, &b, &c, &d, &p, &used) != 5) return false;
    while (text[used] == '\r' || text[used] == '\n' || text[used] == ' ') ++used;
    if (text[used] || a < 0 || a > 255 || b < 0 || b > 255 || c < 0 || c > 255 || d < 0 || d > 255 || p < 1 || p > 65535) return false;
    ip[0] = (unsigned char)a, ip[1] = (unsigned char)b, ip[2] = (unsigned char)c, ip[3] = (unsigned char)d;
    port = p;
    return true;
}
