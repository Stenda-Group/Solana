# Faux partenaire pour essayer le monde partagé avec un seul jeu.
#   py fakepeer.py guest SECONDS [hit] [drive] [ride] [hitcar] [quiet]
#       rejoint l'hôte 127.0.0.1:27350 et enregistre les listes WORLD dans world.jsonl.
#       hit : au bout de 8 s, un coup de 1000 sur le passant vivant le plus proche
#       drive : tourne en voiture autour de l'endroit où était l'hôte (12 m, 6 m/s)
#       ride : se déclare assis dans la voiture de l'hôte (siège 0, passager avant)
#       hitcar : au bout de 8 s, un coup de 300 sur la voiture de l'hôte ; quiet : sans détailler les HIT reçus
#   police (guest) : rejoue vers l'hôte la police enregistrée dans police.jsonl
#   wanted=N (guest ou host) : le faux partenaire est recherché au niveau N ; en host, il relève les policiers
#   que l'invité lui envoie (listes WORLD de l'invité)
#   py fakepeer.py host SECONDS          : écoute 127.0.0.1:27351, rejoue world.jsonl vers l'invité, note ses HIT
#   chat (guest) : répond « reçu : … » à chaque ligne de chat (avec accusé de réception)
#   duel (guest) : défie l'hôte au bout de 6 s, accepte toute invitation ; en duel, lui retire 40 de vie
#   far          : reste immobile à 15 m au nord de l'hôte (pour voir l'étiquette)
#   heist        : braque un magasin à côté de l'hôte au bout de 8 s, prend 300 $ puis 450 $, s'en sort à 25 s
#   toutes les 1,5 s et se déclare à terre toutes les 9 s (pour voir le score bouger)
#   lossy (guest) : perd une pose sur dix ; le guest répond aux pings et écrit son journal de partie dans
#   fake_session.log, au format de SolanaSession.log (pour essayer net_report.php avec deux côtés)
import json, math, random, socket, struct, sys, time

MAGIC, VER = 0x4E4F444C, 5
WANTED = 0  # wanted=N sur la ligne de commande : le faux partenaire se dit recherché
HELLO, POSE, BYE, CHAT, STATE, HIT, WORLD, PING, DUEL, ACK, HEIST = 1, 2, 3, 6, 7, 10, 11, 12, 13, 14, 15
DUEL_S = struct.Struct('<HBBBBHfff')
HEIST_S = struct.Struct('<HBBifff')
rid = random.randrange(65536)
def reliable_id():
    global rid
    rid = (rid + 1) & 0xFFFF
    return rid
def duel_pkt(op, a=0, b=0): return pkt(DUEL, DUEL_S.pack(reliable_id(), op, a, b, 0, 0, 0, 0, 0))
def heist_pkt(op, amount=0, ok=0, x=0, y=0, z=0): return pkt(HEIST, HEIST_S.pack(reliable_id(), op, ok, amount, x, y, z))
def say(text): return pkt(CHAT, text.encode()[:95].ljust(96, b'\0') + struct.pack('<HH', reliable_id(), 0))
PING_S = struct.Struct('<IIIIQ')
def wall(): return int(time.time() * 1000)
LUCIA = 0x6B13B6B43F959856
ENT = struct.Struct('<HBBQffffffIHbBfff')  # + velocity (protocol 5)
def ent_pack(e): return ENT.pack(*(list(e) + [0.0, 0.0, 0.0])[:17])  # records saved before protocol 5 have none
here = __import__('os').path.dirname(__import__('os').path.abspath(__file__))
rec_path = __import__('os').path.join(here, 'world.jsonl')
police_path = __import__('os').path.join(here, 'police.jsonl')  # la police d'un invité, enregistrée par host
seq = 0
t0 = time.monotonic()
def now_ms(): return int((time.monotonic() - t0) * 1000) & 0xFFFFFFFF

def pkt(kind, payload=b''):
    global seq
    seq = (seq + 1) & 0xFFFF
    return struct.pack('<IBBH', MAGIC, VER, kind, seq) + payload

def hello(): return pkt(HELLO, struct.pack('<32sQI', b'Faux partenaire', LUCIA, 0x33CCFFFF))
CAR = 0x98DF87F7F6F8963D  # une voiture garée relevée en jeu le 14/12/2026
def pose(x, y, z, h, flags=0, car=0, vx=0.0, vy=0.0): return pkt(POSE, struct.pack('<IffffBQffffffffB', now_ms(), x, y, z, h, flags, car, 0.0, 0.0, vx, vy, 0.0, 0.0, 0.0, 0.0, 0))
def state(): return pkt(STATE, struct.pack('<IBBBB', 0, WANTED, 0, 12, 0))

def parse_world(data):
    t, count, part, parts, _ = struct.unpack_from('<IBBBB', data, 0)
    ents = [ENT.unpack_from(data, 8 + i * ENT.size) for i in range(count)]
    return t, part, parts, ents

def guest(seconds, opts):
    do_hit = 'hit' in opts; centre = None; start = time.monotonic(); quiet = 'quiet' in opts; hits_in = 0; car_hit = False
    s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    s.settimeout(0.02)
    host = ('127.0.0.1', 27350)
    pos = None
    out = open(rec_path, 'w')
    end = time.monotonic() + seconds
    nxt = {'hello': 0, 'pose': 0, 'state': 0}
    lists = 0; records = 0; hit_sent = False; ids = {}
    png = {'sent': 0, 'at': 0.0, 'session': 0, 'rtt': -1, 'clock': 0, 'rx': 0, 'next': 0.0}
    slog = open(__import__('os').path.join(here, 'fake_session.log'), 'w')
    heist_done = set()
    duel = {'asked': False, 'fight': 0.0, 'next_hit': 0.0, 'next_down': 0.0}
    while time.monotonic() < end:
        t = time.monotonic()
        if 'duel' in opts and pos and not duel['asked'] and t > start + 6:
            duel['asked'] = True; s.sendto(duel_pkt(1), host); print('DUEL invitation sent')
        if 'heist' in opts and pos:
            for at, msg in ((8, heist_pkt(1, 0, 0, pos[0] + 30, pos[1], pos[2])), (13, heist_pkt(2, 300)), (17, heist_pkt(2, 450)), (25, heist_pkt(3, 750, 1))):
                if at not in heist_done and t > start + at:
                    heist_done.add(at); s.sendto(msg, host); print('HEIST step sent at', at)
        if duel['fight'] and t > duel['fight']:
            if t >= duel['next_hit']:
                duel['next_hit'] = t + 1.5; s.sendto(pkt(HIT, struct.pack('<IIHH', 40, 0, 0, 0)), host)
            if t >= duel['next_down']:
                duel['next_down'] = t + 9; s.sendto(duel_pkt(4), host); print('DUEL down sent')
        if t >= png['next']:
            png['next'] = t + 1
            hold = int((t - png['at']) * 1000) if png['sent'] else 0
            s.sendto(pkt(PING, PING_S.pack(wall() & 0xFFFFFFFF, png['sent'], hold, 0, png['session'])), host)
            if png['session']:
                if slog.tell() == 0: slog.write('# session %016x role guest\n' % png['session'])
                slog.write('S %d {"rtt":%d,"clock":%d,"rx":%d,"lost":0,"late":0,"gap":0,"jit":0,"fps":60,"held":0,"snaps":0,"copies":%d,"world":0,"hitsOut":0,"hitsIn":%d,"dist":2,"car":0,"wanted":%d,"theirs":0,"shared":0,"body":1}\n'
                           % (wall(), png['rtt'], png['clock'], png['rx'], len(ids), hits_in, WANTED))
                slog.flush()
            png['rx'] = 0
        if t >= nxt['hello']: s.sendto(hello(), host); nxt['hello'] = t + 1
        if t >= nxt['state']: s.sendto(state(), host); nxt['state'] = t + 0.25
        if pos and t >= nxt['pose']:
            if 'drive' in opts:
                centre = centre or pos
                a = (t - start) * 0.5
                h = math.degrees(a) % 360
                s.sendto(pose(centre[0] + 12 * math.cos(a), centre[1] + 12 * math.sin(a), centre[2], h, 1, CAR), host)
            elif 'ride' in opts:
                s.sendto(pose(pos[0], pos[1], pos[2], pos[3], 4 | ((0 + 2) << 4)), host)
            elif 'far' in opts:  # fixed, 15 m north of where the host first stood: to see the name tag
                centre = centre or pos
                s.sendto(pose(centre[0], centre[1] + 15, centre[2], 180), host)
            else:
                p = pose(pos[0] + 2.5, pos[1], pos[2], pos[3])
                if 'lossy' not in opts or random.random() >= 0.1: s.sendto(p, host)
            nxt['pose'] = t + 0.05
        if 'police' in opts:
            if not hasattr(guest, 'pol'): guest.pol = [json.loads(l) for l in open(police_path)]; guest.pi = 0; guest.pb = (t, guest.pol[0]['t'])
            while guest.pi < len(guest.pol) and (guest.pol[guest.pi]['t'] - guest.pb[1]) / 1000 <= t - guest.pb[0]:
                r = guest.pol[guest.pi]; guest.pi += 1
                body = struct.pack('<IBBBB', now_ms(), len(r['ents']), r['part'], r['parts'], 0) + b''.join(ent_pack(e) for e in r['ents'])
                s.sendto(pkt(WORLD, body), host)
            if guest.pi >= len(guest.pol): guest.pi = 0; guest.pb = (t, guest.pol[0]['t'])
        if 'hitcar' in opts and not car_hit and t > start + 8:
            s.sendto(pkt(HIT, struct.pack('<IIHH', 300, 0, 0xFFFF, 0)), host); print('HIT on the host car sent'); car_hit = True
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
        png['rx'] += 1
        if kind == PING:
            sent, echo, hold, _, session = PING_S.unpack_from(data, 8)
            if echo:
                rtt = ((wall() & 0xFFFFFFFF) - echo - hold) & 0xFFFFFFFF
                if rtt < 10000: png['rtt'] = rtt; png['clock'] = ((sent + rtt // 2 - (wall() & 0xFFFFFFFF) + 2**31) % 2**32) - 2**31
            if session and session != png['session']:
                png['session'] = session; print('session %016x' % session)
                slog.seek(0); slog.truncate()
            png['sent'] = sent; png['at'] = time.monotonic()
        elif kind == POSE:
            _, x, y, z, h = struct.unpack_from('<Iffff', data, 8); pos = (x, y, z, h)
        elif kind == CHAT:
            text = data[8:104].split(b'\0')[0].decode('utf-8', 'replace')
            if len(data) >= 108: s.sendto(pkt(ACK, struct.pack('<HH', struct.unpack_from('<H', data, 104)[0], 0)), host)
            print('CHAT', text)
            if 'chat' in opts: s.sendto(say('reçu : ' + text), host)
        elif kind == DUEL:
            rid_in, op, a, b, _, _, x, y, z = DUEL_S.unpack_from(data, 8)
            s.sendto(pkt(ACK, struct.pack('<HH', rid_in, 0)), host)
            print('DUEL op %d a %d b %d at %.0f %.0f %.0f' % (op, a, b, x, y, z))
            if op == 1 and 'duel' in opts: s.sendto(duel_pkt(2, 1), host)  # oui
            if op == 3: duel['fight'] = t + 3; duel['next_down'] = t + 12
            if op == 6: duel['fight'] = 0.0
        elif kind == HEIST:
            rid_in, op, ok, amount, x, y, z = HEIST_S.unpack_from(data, 8)
            s.sendto(pkt(ACK, struct.pack('<HH', rid_in, 0)), host)
            print('HEIST op %d ok %d amount %d at %.0f %.0f %.0f' % (op, ok, amount, x, y, z))
        elif kind == ACK:
            print('ACK', struct.unpack_from('<H', data, 8)[0])
        elif kind == HIT:
            hits_in += 1
            if not quiet: print('HIT on us', struct.unpack_from('<IIHH', data, 8))
        elif kind == WORLD:
            tm, part, parts, ents = parse_world(data[8:])
            lists += part == 0; records += len(ents)
            for e in ents: ids[e[0]] = e
            out.write(json.dumps({'t': tm, 'part': part, 'parts': parts, 'ents': ents, 'host': pos}) + '\n')
    s.sendto(pkt(BYE), host)
    slog.write('E %d partner left (fake guest closing)\n' % wall()); slog.close()
    print('HIT received', hits_in, '- last rtt', png['rtt'], 'clock', png['clock'])
    peds = [e for e in ids.values() if e[1] == 1]; vehs = [e for e in ids.values() if e[1] == 2]
    print('lists %d, records %d, distinct peds %d (dead %d, seated %d), vehicles %d' % (
        lists, records, len(peds), sum(1 for e in peds if e[2] & 1), sum(1 for e in peds if e[11]), len(vehs)))
    for e in list(ids.values())[:6]: print('  #%d kind %d flags %d model %016X at %.1f %.1f %.1f veh %d seat %d weapon %08X' % (
        e[0], e[1], e[2], e[3], e[4], e[5], e[6], e[11], e[12], e[10]))

def host(seconds):
    rec = [json.loads(l) for l in open(rec_path)]
    s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    s.bind(('127.0.0.1', 27351)); s.settimeout(0.01)
    pol_out = open(police_path, 'w')
    guest_addr = None; hp = rec[0]['host']
    end = time.monotonic() + seconds; i = 0; nxt = 0; nh = 0; hits = 0; police = {}; police_lists = 0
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
                elif kind == WORLD:
                    tm, part, parts, ents = parse_world(data[8:]); police_lists += 1
                    for e in ents: police[e[0]] = e
                    if ents: pol_out.write(json.dumps({'t': tm, 'part': part, 'parts': parts, 'ents': ents}) + '\n')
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
            body = struct.pack('<IBBBB', now_ms(), len(r['ents']), r['part'], r['parts'], 0) + b''.join(ent_pack(e) for e in r['ents'])
            s.sendto(pkt(WORLD, body), guest_addr)
        if i >= len(rec): i = 0; base_rec = rec[0]['t']; base_now = t
        if t >= nxt and hp:
            s.sendto(pose(hp[0] + 2.5, hp[1], hp[2], hp[3]), guest_addr); nxt = t + 0.05
    print('done, hits received', hits)
    print('police lists from the guest %d, distinct %d (peds %d, vehicles %d, fighting the guest %d)' % (
        police_lists, len(police), sum(1 for e in police.values() if e[1] == 1), sum(1 for e in police.values() if e[1] == 2),
        sum(1 for e in police.values() if e[2] & 8)))

if __name__ == '__main__':
    mode, secs = sys.argv[1], float(sys.argv[2])
    for a in sys.argv[3:]:
        if a.startswith('wanted='): WANTED = int(a[7:])
    guest(secs, set(sys.argv[3:])) if mode == 'guest' else host(secs)
