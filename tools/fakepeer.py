# Faux partenaire pour essayer le monde partagé avec un seul jeu.
#   py fakepeer.py guest SECONDS [hit]   : rejoint l'hôte 127.0.0.1:27350, enregistre les listes WORLD dans world.jsonl
#                                          ("hit" : au bout de 8 s, un coup de 1000 sur le premier passant vivant)
#   py fakepeer.py host SECONDS          : écoute 127.0.0.1:27351, rejoue world.jsonl vers l'invité, note ses HIT
import json, math, socket, struct, sys, time

MAGIC, VER = 0x4E4F444C, 3
HELLO, POSE, BYE, STATE, HIT, WORLD = 1, 2, 3, 7, 10, 11
LUCIA = 0x6B13B6B43F959856
ENT = struct.Struct('<HBBQffffffIHbB')
here = __import__('os').path.dirname(__import__('os').path.abspath(__file__))
rec_path = __import__('os').path.join(here, 'world.jsonl')
seq = 0
t0 = time.monotonic()
def now_ms(): return int((time.monotonic() - t0) * 1000) & 0xFFFFFFFF

def pkt(kind, payload=b''):
    global seq
    seq = (seq + 1) & 0xFFFF
    return struct.pack('<IBBH', MAGIC, VER, kind, seq) + payload

def hello(): return pkt(HELLO, struct.pack('<32sQI', b'Faux partenaire', LUCIA, 0x33CCFFFF))
def pose(x, y, z, h): return pkt(POSE, struct.pack('<IffffBQff', now_ms(), x, y, z, h, 0, 0, 0.0, 0.0))
def state(): return pkt(STATE, struct.pack('<IBBBB', 0, 0, 0, 12, 0))

def parse_world(data):
    t, count, part, parts, _ = struct.unpack_from('<IBBBB', data, 0)
    ents = [ENT.unpack_from(data, 8 + i * ENT.size) for i in range(count)]
    return t, part, parts, ents

def guest(seconds, do_hit):
    s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    s.settimeout(0.02)
    host = ('127.0.0.1', 27350)
    pos = None
    out = open(rec_path, 'w')
    end = time.monotonic() + seconds
    nxt = {'hello': 0, 'pose': 0, 'state': 0}
    lists = 0; records = 0; hit_sent = False; ids = {}
    while time.monotonic() < end:
        t = time.monotonic()
        if t >= nxt['hello']: s.sendto(hello(), host); nxt['hello'] = t + 1
        if t >= nxt['state']: s.sendto(state(), host); nxt['state'] = t + 0.25
        if pos and t >= nxt['pose']:
            s.sendto(pose(pos[0] + 2.5, pos[1], pos[2], pos[3]), host); nxt['pose'] = t + 0.05
        if do_hit and not hit_sent and t > end - seconds + 8 and ids:
            alive = [i for i, e in ids.items() if e[1] == 1 and not (e[2] & 1)]
            if alive:
                target = min(alive, key=lambda i: (ids[i][4] - pos[0]) ** 2 + (ids[i][5] - pos[1]) ** 2)
                s.sendto(pkt(HIT, struct.pack('<IIHH', 1000, 0, target, 0)), host)
                print('HIT sent to #%d model %016X' % (target, ids[target][3])); hit_sent = True
        try:
            data, _ = s.recvfrom(2048)
        except socket.timeout:
            continue
        except ConnectionResetError:
            continue
        if len(data) < 8: continue
        magic, ver, kind, _ = struct.unpack_from('<IBBH', data)
        if magic != MAGIC: continue
        if ver != VER: print('version', ver); continue
        if kind == POSE:
            _, x, y, z, h = struct.unpack_from('<Iffff', data, 8); pos = (x, y, z, h)
        elif kind == HIT:
            print('HIT on us', struct.unpack_from('<IIHH', data, 8))
        elif kind == WORLD:
            tm, part, parts, ents = parse_world(data[8:])
            lists += part == 0; records += len(ents)
            for e in ents: ids[e[0]] = e
            out.write(json.dumps({'t': tm, 'part': part, 'parts': parts, 'ents': ents, 'host': pos}) + '\n')
    s.sendto(pkt(BYE), host)
    peds = [e for e in ids.values() if e[1] == 1]; vehs = [e for e in ids.values() if e[1] == 2]
    print('lists %d, records %d, distinct peds %d (dead %d, seated %d), vehicles %d' % (
        lists, records, len(peds), sum(1 for e in peds if e[2] & 1), sum(1 for e in peds if e[11]), len(vehs)))
    for e in list(ids.values())[:6]: print('  #%d kind %d flags %d model %016X at %.1f %.1f %.1f veh %d seat %d weapon %08X' % (
        e[0], e[1], e[2], e[3], e[4], e[5], e[6], e[11], e[12], e[10]))

def host(seconds):
    rec = [json.loads(l) for l in open(rec_path)]
    s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    s.bind(('127.0.0.1', 27351)); s.settimeout(0.01)
    guest_addr = None; hp = rec[0]['host']
    end = time.monotonic() + seconds; i = 0; nxt = 0; nh = 0; hits = 0
    base_rec = rec[0]['t']; base_now = time.monotonic()
    while time.monotonic() < end:
        try:
            data, addr = s.recvfrom(2048)
            magic, ver, kind, _ = struct.unpack_from('<IBBH', data)
            if magic == MAGIC and ver == VER:
                if guest_addr is None: print('guest arrived', addr)
                guest_addr = addr
                if kind == HIT:
                    hits += 1; print('HIT from guest', struct.unpack_from('<IIHH', data, 8))
        except (socket.timeout, ConnectionResetError):
            pass
        if not guest_addr: continue
        t = time.monotonic()
        if t >= nh:
            s.sendto(hello(), guest_addr); s.sendto(state(), guest_addr); nh = t + 0.25
        # rejoue la liste à son rythme d'origine, en boucle, avec l'heure d'aujourd'hui
        while i < len(rec) and (rec[i]['t'] - base_rec) / 1000 <= t - base_now:
            r = rec[i]; i += 1
            hp = r['host'] or hp
            body = struct.pack('<IBBBB', now_ms(), len(r['ents']), r['part'], r['parts'], 0) + b''.join(ENT.pack(*e) for e in r['ents'])
            s.sendto(pkt(WORLD, body), guest_addr)
        if i >= len(rec): i = 0; base_rec = rec[0]['t']; base_now = t
        if t >= nxt and hp:
            s.sendto(pose(hp[0] + 2.5, hp[1], hp[2], hp[3]), guest_addr); nxt = t + 0.05
    print('done, hits received', hits)

if __name__ == '__main__':
    mode, secs = sys.argv[1], float(sys.argv[2])
    guest(secs, 'hit' in sys.argv[3:]) if mode == 'guest' else host(secs)
