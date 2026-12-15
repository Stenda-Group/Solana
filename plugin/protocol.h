// SolanaOnline: UDP packet format (little-endian, packed).
// The same format is written in app/Protocol.cs: change both together.
#pragma once
#include <cstdint>

constexpr uint32_t PROTOCOL_MAGIC = 0x4E4F444C;  // "LDON"
constexpr uint8_t PROTOCOL_VERSION = 5;  // 5 (0.5.2): poses and world records carry their velocity, poses the aim
constexpr uint8_t PACKET_HELLO = 1;    // player name, character and colour, once a second
constexpr uint8_t PACKET_POSE = 2;     // position and heading, 20 times a second
constexpr uint8_t PACKET_BYE = 3;      // leaving (the plugin unloads)
constexpr uint8_t PACKET_QUERY = 4;    // "who hosts here?", from the app's server list (no payload)
constexpr uint8_t PACKET_INFO = 5;     // a host's answer, with the seq of the query
constexpr uint8_t PACKET_CHAT = 6;     // a line typed in the in-game console
constexpr uint8_t PACKET_STATE = 7;    // weapon in hand and wanted level, 4 times a second
constexpr uint8_t PACKET_SHOT = 8;     // one shot, and where it went
constexpr uint8_t PACKET_PUNCH = 9;    // from a host to who asked to join: opens the host's router and firewall to them (no payload)
constexpr uint8_t PACKET_HIT = 10;     // health lost to a hit on a copy in the sender's game: the receiver's character, or one of its people
constexpr uint8_t PACKET_PING = 12;    // once a second both ways: round trip, the two clocks, the game's id for the session logs
constexpr uint8_t PACKET_WORLD = 11;   // host to guest: the people and vehicles around the guest, 10 times a second
constexpr uint8_t PACKET_DUEL = 13;    // a duel step (DUEL_*), sent again until acknowledged
constexpr uint8_t PACKET_ACK = 14;     // "got it": the id of a chat line, a duel or a heist step
constexpr uint8_t PACKET_HEIST = 15;   // a heist step (HEIST_*), sent again until acknowledged
constexpr uint8_t PACKET_LOOK = 16;    // a vehicle's parts (paint, rims, tints...), so that copies look the same (since 0.5.4; ignored before)
constexpr uint8_t POSE_IN_VEHICLE = 1;
constexpr uint8_t POSE_DEAD = 2;       // the player is dead or dying
constexpr uint8_t POSE_IN_YOUR_CAR = 4; // sitting in the receiver's own vehicle (x..z: where); the seat in POSE_SEAT bits
constexpr uint8_t POSE_WRECKED = 8;     // their vehicle is destroyed
constexpr uint8_t POSE_SEAT_SHIFT = 4;  // bits 4-7: seat + 2 (1 = the driver's seat -1)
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
    float vx, vy, vz;     // m/s, GET_ENTITY_SPEED_VECTOR of the player or its vehicle: the receiver moves the copy by it
    float ax, ay, az;     // where the weapon points, while MOTION_AIM
    uint8_t motion;       // MOTION_* bits
};
constexpr uint8_t MOTION_AIM = 1;  // weapon raised (aim camera, or a shot in the last moments)
// Since 0.5.6 (ignored before): what the body must be seen doing, sent from the moment it starts.
constexpr uint8_t MOTION_ENTERING = 2;  // getting into a vehicle; the seat in the POSE_SEAT bits of flags
constexpr uint8_t MOTION_RAGDOLL = 4;   // fallen, knocked down
constexpr uint8_t MOTION_YOUR_CAR = 8;  // with MOTION_ENTERING: the vehicle is the receiver's own
struct ChatPacket {
    char text[CHAT_MAX];  // UTF-8, zero-terminated
};
// PACKET_CHAT since 0.5.0: the id asks for an ACK, and the line is sent again until it comes (an older plugin
// reads the text alone and answers nothing).
struct SayPacket {
    ChatPacket chat;
    uint16_t id;
    uint16_t reserved;
};
struct DuelPacket {
    uint16_t id;
    uint8_t op;           // DUEL_*
    uint8_t a, b;         // INVITE: -; ANSWER: a yes; START: a first to, b arena radius / 2; SCORE: a host, b guest;
    uint8_t reserved;     // END: a winner (0 host, 1 guest, 2 draw), b why; FORFEIT: b why
    uint16_t reserved2;
    float x, y, z;        // START: the arena's centre
};
constexpr uint8_t DUEL_INVITE = 1, DUEL_ANSWER = 2, DUEL_START = 3, DUEL_DOWN = 4, DUEL_SCORE = 5, DUEL_END = 6, DUEL_FORFEIT = 7;
struct HeistPacket {
    uint16_t id;
    uint8_t op;           // HEIST_*
    uint8_t ok;           // END: 1 got away with the take
    int32_t amount;       // LOOT: cash taken; END: the heist's take, both players
    float x, y, z;        // START: the store
};
constexpr uint8_t HEIST_START = 1, HEIST_LOOT = 2, HEIST_END = 3;
struct AckPacket {
    uint16_t id;
    uint16_t reserved;
};
struct StatePacket {
    uint32_t weapon;      // WEAPONSPEC_* key of the weapon in hand, 0 for bare hands
    uint8_t wanted;       // GET_PLAYER_WANTED_LEVEL, 0 to 5
    uint8_t flags;        // STATE_* bits
    uint8_t hour, minute; // the sender's game clock: the guest takes the host's
};
constexpr uint8_t STATE_CHEATS = 1;  // from the host: the partner may open ViceMenu (F4)
// Since 0.5.0 the host's weather follows a StatePacket (an older plugin reads the first 8 bytes only).
struct WeatherState {
    uint32_t from, to;    // the two weather types (hashes) and the blend between them, 0 to 1
    float blend;
};
struct ShotPacket {
    uint32_t weapon;
    float x, y, z;        // where the shot went (80 m along the camera when nothing is aimed at)
};
struct HitPacket {
    uint32_t amount;      // health lost
    uint32_t weapon;      // what hit, as far as the sender knows (0: unknown)
    uint16_t target;      // 0: the receiver's character; HIT_YOUR_CAR: its vehicle; else one of the host's people or vehicles (WorldEntity.id)
    uint16_t reserved;
};
constexpr uint16_t HIT_YOUR_CAR = 0xFFFF;
constexpr uint16_t HIT_TAKEN = 1;  // in reserved, amount 0: the sender drives off in its copy of this parked car, which is the sender's from now
                                   // (target: one of the host's vehicles, or since 0.5.6 HIT_YOUR_CAR, the receiver's own parked car)
constexpr int WORLD_PER_PACKET = 20;  // 8 + 8 + 20 x 56 = 1136 bytes: under the 1200 a VPN tunnel carries whole
struct WorldHeader {
    uint32_t timeMs;      // host's clock
    uint8_t count;        // WorldEntity records that follow
    uint8_t part, parts;  // this packet's place in this round of the list
    uint8_t reserved;
};
struct WorldEntity {
    uint16_t id;          // the host's number for it, kept while it lives
    uint8_t kind;         // WORLD_PED or WORLD_VEHICLE
    uint8_t flags;        // WORLD_* bits
    uint64_t model;       // 64-bit model key
    float x, y, z, heading;
    float pitch, roll;    // vehicles: GET_ENTITY_ROTATION (order 2)
    uint32_t weapon;      // peds: WEAPONSPEC_* key in hand, 0 bare hands
    uint16_t vehicle;     // peds: the id of the vehicle it sits in, 0 on foot
    int8_t seat;          // and its seat (-1 the driver)
    uint8_t reserved;
    float vx, vy, vz;     // m/s, GET_ENTITY_SPEED_VECTOR
};
constexpr uint8_t WORLD_PED = 1, WORLD_VEHICLE = 2;
// Ignored by a 0.4.0 plugin (an unknown type), so it needs no new protocol version.
struct PingPacket {
    uint32_t sent;     // the sender's wall clock, ms (low 32 bits of Unix time in ms)
    uint32_t echo;     // the last "sent" it received from us, 0 before any
    uint32_t hold;     // ms between receiving that one and sending this
    uint32_t reserved;
    uint64_t session;  // the game's id, drawn by the host: the logs of both PCs are filed under it
};
constexpr uint8_t WORLD_DEAD = 1, WORLD_SHOOTING = 2, WORLD_SIREN = 4;
constexpr uint8_t WORLD_AT_SENDER = 8;     // fighting the sender's own player
constexpr uint8_t WORLD_AT_RECEIVER = 16;  // fighting the receiver's character (its body in the sender's game)
// The host sends its people and traffic; the guest, near the host, only the police after it (they live in its game).
// PACKET_LOOK: every part a vehicle has (ViceHook getVehicleParts), sent again every few seconds (UDP may lose it).
constexpr int LOOK_MAX = 60;
struct LookPacket {
    uint16_t id;          // LOOK_MY_CAR: the sender's own car; else one of the host's vehicles (WorldEntity.id)
    uint8_t count;        // parts that follow
    uint8_t reserved;
    uint32_t parts[LOOK_MAX];
};
constexpr uint16_t LOOK_MY_CAR = 0;
struct InfoPacket {
    char name[NAME_MAX];  // the host's name
    uint8_t players;      // in the session, host included
    uint8_t maxPlayers;
    uint8_t flags;
};
#pragma pack(pop)
static_assert(sizeof(PacketHeader) == 8 && sizeof(HelloPacket) == 44 && sizeof(PosePacket) == 62 && sizeof(InfoPacket) == 35 && sizeof(ChatPacket) == 96 &&
              sizeof(StatePacket) == 8 && sizeof(ShotPacket) == 16 && sizeof(HitPacket) == 12 &&
              sizeof(WorldHeader) == 8 && sizeof(WorldEntity) == 56 && sizeof(PingPacket) == 24 && sizeof(SayPacket) == 100 &&
              sizeof(DuelPacket) == 20 && sizeof(HeistPacket) == 20 && sizeof(AckPacket) == 4 && sizeof(WeatherState) == 12 && sizeof(LookPacket) == 244, "protocol layout");
