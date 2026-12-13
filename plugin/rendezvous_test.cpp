// Self-check of rendezvous.h, then one real question to a STUN server. Built and run by tools\build-online.ps1.
#include <winsock2.h>
#include <ws2tcpip.h>
// assert() is compiled out of a release build: this one always checks.
#define CHECK(x) if (!(x)) { printf("FAILED: %s\n", #x); return 1; }
#include "rendezvous.h"

int main() {
    // RFC 5769, 2.2: the sample IPv4 response carries 192.0.2.1:32853.
    const unsigned char sample[] = {0x01, 0x01, 0x00, 0x0c, 0x21, 0x12, 0xa4, 0x42, 0xb7, 0xe7, 0xa7, 0x01, 0xbc, 0x34, 0xd6, 0x86, 0xfa, 0x87, 0xdf, 0xae,
                                    0x00, 0x20, 0x00, 0x08, 0x00, 0x01, 0xa1, 0x47, 0xe1, 0x12, 0xa6, 0x43};
    CHECK(stunParse(sample, sizeof(sample)) == "192.0.2.1:32853");
    CHECK(stunParse(sample, 19).empty() && stunParse((const unsigned char*)"LDON\2\1\0\0............", 20).empty());
    unsigned char ip[4];
    int port = 0;
    CHECK(parseEndpoint("88.1.2.3:27350\r\n", ip, port) && ip[0] == 88 && ip[3] == 3 && port == 27350);
    CHECK(!parseEndpoint("88.1.2.3", ip, port) && !parseEndpoint("88.1.2.300:5", ip, port) && !parseEndpoint("1.2.3.4:5x", ip, port));

    WSADATA w;
    WSAStartup(MAKEWORD(2, 2), &w);
    SOCKET s = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP);
    DWORD timeout = 3000;
    setsockopt(s, SOL_SOCKET, SO_RCVTIMEO, (const char*)&timeout, sizeof(timeout));
    addrinfo hint{}, *res = nullptr;
    hint.ai_family = AF_INET;
    hint.ai_socktype = SOCK_DGRAM;
    if (getaddrinfo("stun.l.google.com", "19302", &hint, &res) != 0 || !res) { puts("self-check OK; no network for the live question"); return 0; }
    unsigned char ask[20], id[12] = {1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12}, answer[512];
    stunRequest(ask, id);
    sendto(s, (const char*)ask, 20, 0, res->ai_addr, (int)res->ai_addrlen);
    int n = recv(s, (char*)answer, sizeof(answer), 0);
    std::string mine = n > 0 ? stunParse(answer, n) : "";
    int dot = (int)mine.find('.');
    printf("self-check OK; live answer: %s\n", mine.empty() ? "none" : ("x" + mine.substr(dot < 0 ? 0 : dot, 0) + ".… port " + mine.substr(mine.find(':') + 1)).c_str());
    return mine.empty() ? 2 : 0;
}
