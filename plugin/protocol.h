// LeonidaOnline: UDP packet format (little-endian, packed).
// The same format is written in app/Protocol.cs: change both together.
#pragma once
#include <cstdint>

constexpr uint32_t PROTOCOL_MAGIC = 0x4E4F444C;  // "LDON"
constexpr uint8_t PROTOCOL_VERSION = 2;
constexpr uint8_t PACKET_HELLO = 1;    // player name, character and colour, once a second
constexpr uint8_t PACKET_POSE = 2;     // position and heading, 20 times a second
constexpr uint8_t PACKET_BYE = 3;      // leaving (the plugin unloads)
constexpr uint8_t PACKET_QUERY = 4;    // "who hosts here?", from the app's server list (no payload)
constexpr uint8_t PACKET_INFO = 5;     // a host's answer, with the seq of the query
constexpr uint8_t PACKET_CHAT = 6;     // a line typed in the in-game console
constexpr uint8_t PACKET_STATE = 7;    // weapon in hand and wanted level, 4 times a second
constexpr uint8_t PACKET_SHOT = 8;     // one shot, and where it went
constexpr uint8_t PACKET_PUNCH = 9;    // from a host to who asked to join: opens the host's router and firewall to them (no payload)
constexpr uint8_t POSE_IN_VEHICLE = 1;
constexpr int NAME_MAX = 32;
constexpr int CHAT_MAX = 96;

#pragma pack(push, 1)
struct PacketHeader {
    uint32_t magic;
    uint8_t version;
    uint8_t type;
    uint16_t seq;
};
struct HelloPacket {
    char name[NAME_MAX];  // UTF-8, zero-terminated
    uint64_t model;       // the character this player chose (64-bit model key)
    uint32_t color;       // their name's colour, 0xRRGGBBAA
};
struct PosePacket {
    uint32_t timeMs;      // sender's clock
    float x, y, z;        // GET_ENTITY_COORDS of the player
    float heading;        // GET_ENTITY_HEADING, degrees
    uint8_t flags;
    uint64_t vehicle;     // in a vehicle: its model key, and x..heading are the vehicle's; else 0
    float pitch, roll;    // the vehicle's GET_ENTITY_ROTATION (order 2), degrees
};
struct ChatPacket {
    char text[CHAT_MAX];  // UTF-8, zero-terminated
};
struct StatePacket {
    uint32_t weapon;      // WEAPONSPEC_* key of the weapon in hand, 0 for bare hands
    uint8_t wanted;       // GET_PLAYER_WANTED_LEVEL, 0 to 5
    uint8_t flags;        // STATE_* bits
    uint8_t hour, minute; // the sender's game clock: the guest takes the host's
};
constexpr uint8_t STATE_CHEATS = 1;  // from the host: the partner may open ViceMenu (F4)
struct ShotPacket {
    uint32_t weapon;
    float x, y, z;        // where the shot went (80 m along the camera when nothing is aimed at)
};
struct InfoPacket {
    char name[NAME_MAX];  // the host's name
    uint8_t players;      // in the session, host included
    uint8_t maxPlayers;
    uint8_t flags;
};
#pragma pack(pop)
static_assert(sizeof(PacketHeader) == 8 && sizeof(HelloPacket) == 44 && sizeof(PosePacket) == 37 && sizeof(InfoPacket) == 35 && sizeof(ChatPacket) == 96 &&
              sizeof(StatePacket) == 8 && sizeof(ShotPacket) == 16, "protocol layout");
