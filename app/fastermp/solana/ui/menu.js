'use strict';
// Solana Cheat: the page. The game script (client.luau) opens it with the server's state and carries every click:
// what concerns the player alone it does itself, the rest goes to the server, whose answer comes back as a toast.

const LANGS = ['fr', 'en', 'es', 'it', 'ru'];
const LI = Math.max(0, LANGS.indexOf(window.SOLANA_LANG));
const TXT = {
  'tab.player': ['Joueur', 'Player', 'Jugador', 'Giocatore', 'Игрок'],
  'tab.vehicles': ['Véhicules', 'Vehicles', 'Vehículos', 'Veicoli', 'Транспорт'],
  'tab.weapons': ['Armes', 'Weapons', 'Armas', 'Armi', 'Оружие'],
  'tab.money': ['Argent', 'Money', 'Dinero', 'Soldi', 'Деньги'],
  'tab.world': ['Monde', 'World', 'Mundo', 'Mondo', 'Мир'],
  'tab.players': ['Joueurs', 'Players', 'Jugadores', 'Giocatori', 'Игроки'],
  'h.health': ['Santé', 'Health', 'Salud', 'Salute', 'Здоровье'],
  'h.police': ['Police', 'Police', 'Policía', 'Polizia', 'Полиция'],
  'h.move': ['Déplacement', 'Movement', 'Movimiento', 'Movimento', 'Перемещение'],
  'h.mycar': ['Mon véhicule', 'My vehicle', 'Mi vehículo', 'Il mio veicolo', 'Мой транспорт'],
  'h.spawn': ['Faire apparaître', 'Spawn', 'Aparecer', 'Fai apparire', 'Создать'],
  'h.give': ['Recevoir', 'Get', 'Recibir', 'Ricevi', 'Получить'],
  'h.to': ['Pour', 'For', 'Para', 'Per', 'Кому'],
  'h.time': ['Heure', 'Time', 'Hora', 'Ora', 'Время'],
  'h.weather': ['Météo', 'Weather', 'Clima', 'Meteo', 'Погода'],
  'h.traffic': ['Circulation', 'Traffic', 'Tráfico', 'Traffico', 'Трафик'],
  heal: ['Soigner', 'Heal', 'Curar', 'Cura', 'Вылечить'],
  revive: ['Réanimer', 'Revive', 'Revivir', 'Rianima', 'Воскресить'],
  god: ['Invincible', 'Invincible', 'Invencible', 'Invincibile', 'Бессмертие'],
  clearwanted: ['Effacer la recherche', 'Clear wanted level', 'Borrar búsqueda', 'Azzera ricercato', 'Сбросить розыск'],
  never: ['Jamais recherché', 'Never wanted', 'Nunca buscado', 'Mai ricercato', 'Без розыска'],
  noclip: ['Vol libre', 'Noclip', 'Vuelo libre', 'Volo libero', 'Полёт'],
  waypoint: ['Aller au repère', 'Go to waypoint', 'Ir al marcador', 'Vai al segnalino', 'К метке'],
  repair: ['Réparer', 'Repair', 'Reparar', 'Ripara', 'Починить'],
  flip: ['Remettre sur ses roues', 'Flip upright', 'Enderezar', 'Raddrizza', 'Перевернуть'],
  delcar: ['Supprimer', 'Delete', 'Eliminar', 'Elimina', 'Удалить'],
  search: ['Rechercher un véhicule…', 'Search a vehicle…', 'Buscar un vehículo…', 'Cerca un veicolo…', 'Поиск транспорта…'],
  all: ['Toutes', 'All', 'Todas', 'Tutte', 'Все'],
  allWeapons: ['Toutes les armes', 'All weapons', 'Todas las armas', 'Tutte le armi', 'Всё оружие'],
  ammo: ['Munitions pleines', 'Full ammo', 'Munición llena', 'Munizioni piene', 'Полный боезапас'],
  me: ['Moi', 'Me', 'Yo', 'Io', 'Я'],
  wallet: ['Portefeuille', 'Wallet', 'Cartera', 'Portafoglio', 'Кошелёк'],
  noOnline: ['L\u2019argent vient du mode Online de FasterMP, qui ne tourne pas sur ce serveur.', 'Money comes from FasterMP\u2019s Online mode, which this server does not run.', 'El dinero viene del modo Online de FasterMP, que este servidor no ejecuta.', 'I soldi vengono dalla modalità Online di FasterMP, che questo server non esegue.', 'Деньги — из режима Online FasterMP, который на этом сервере не запущен.'],
  moneyNote: ['Un seul compte sur un serveur FasterMP : pas de banque à part.', 'A FasterMP server has one wallet: no separate bank.', 'Un servidor FasterMP tiene una sola cartera: no hay banco aparte.', 'Un server FasterMP ha un solo portafoglio: niente banca separata.', 'На сервере FasterMP один кошелёк: банка нет.'],
  cops: ['Police dans les rues', 'Police on the streets', 'Policía en las calles', 'Polizia per strada', 'Полиция на улицах'],
  on: ['Oui', 'On', 'Sí', 'Sì', 'Вкл'],
  off: ['Non', 'Off', 'No', 'No', 'Выкл'],
  goto: ['Aller vers', 'Go to', 'Ir a', 'Vai da', 'К нему'],
  give10k: ['+10 000 $', '+$10,000', '+10 000 $', '+10.000 $', '+10 000 $'],
  alone: ['Personne d\u2019autre sur le serveur.', 'Nobody else on the server.', 'Nadie más en el servidor.', 'Nessun altro sul server.', 'На сервере больше никого.'],
  close: ['Fermer', 'Close', 'Cerrar', 'Chiudi', 'Закрыть'],
  // what the server says back
  'said.car': ['Véhicule en route.', 'Vehicle on its way.', 'Vehículo en camino.', 'Veicolo in arrivo.', 'Транспорт создан.'],
  'said.car_failed': ['Ce véhicule n\u2019a pas pu apparaître.', 'That vehicle could not be spawned.', 'Ese vehículo no pudo aparecer.', 'Il veicolo non è apparso.', 'Не удалось создать транспорт.'],
  'said.delcar': ['Véhicule supprimé.', 'Vehicle deleted.', 'Vehículo eliminado.', 'Veicolo eliminato.', 'Транспорт удалён.'],
  'said.no_car': ['Monte d\u2019abord dans un véhicule.', 'Get in a vehicle first.', 'Sube primero a un vehículo.', 'Sali prima su un veicolo.', 'Сначала сядьте в транспорт.'],
  'said.weapon': ['Reçu : %s', 'Received: %s', 'Recibido: %s', 'Ricevuto: %s', 'Получено: %s'],
  'said.weapons_queued': ['%s armes arrivent, une toutes les 3 s.', '%s weapons coming, one every 3 s.', 'Llegan %s armas, una cada 3 s.', 'Arrivano %s armi, una ogni 3 s.', '%s ед. оружия, по одной каждые 3 с.'],
  'said.money': ['+%s $ versés.', '+$%s paid.', '+%s $ pagados.', '+%s $ versati.', 'Начислено %s $.'],
  'said.money_in': ['Tu as reçu %s $.', 'You received $%s.', 'Recibiste %s $.', 'Hai ricevuto %s $.', 'Вы получили %s $.'],
  'said.no_online': ['Le mode Online de FasterMP ne tourne pas ici.', 'FasterMP\u2019s Online mode is not running here.', 'El modo Online de FasterMP no se ejecuta aquí.', 'La modalità Online di FasterMP non è attiva qui.', 'Режим Online FasterMP здесь не запущен.'],
  'said.money_failed': ['Le versement a échoué.', 'The payment failed.', 'El pago falló.', 'Il pagamento non è riuscito.', 'Платёж не прошёл.'],
  'said.done': ['C\u2019est fait.', 'Done.', 'Hecho.', 'Fatto.', 'Готово.'],
  'said.refused': ['Réservé à l\u2019hôte.', 'For the host only.', 'Solo para el anfitrión.', 'Solo per l\u2019host.', 'Только для хоста.'],
  'said.no_waypoint': ['Pose d\u2019abord un repère sur la carte.', 'Set a waypoint on the map first.', 'Pon primero un marcador en el mapa.', 'Metti prima un segnalino sulla mappa.', 'Сначала поставьте метку на карте.'],
  failed: ['Impossible pour l\u2019instant.', 'Not possible right now.', 'No es posible ahora.', 'Non possibile ora.', 'Сейчас невозможно.'],
};
const WEAPON = {
  pistol: ['Pistolet', 'Pistol', 'Pistola', 'Pistola', 'Пистолет'], rifle: ['Fusil', 'Rifle', 'Rifle', 'Fucile', 'Винтовка'],
  bat: ['Batte', 'Bat', 'Bate', 'Mazza', 'Бита'], 'golf-club': ['Club de golf', 'Golf club', 'Palo de golf', 'Mazza da golf', 'Клюшка'],
  sledgehammer: ['Masse', 'Sledgehammer', 'Mazo', 'Mazza pesante', 'Кувалда'], machete: ['Machette', 'Machete', 'Machete', 'Machete', 'Мачете'],
  'hunting-knife': ['Couteau de chasse', 'Hunting knife', 'Cuchillo de caza', 'Coltello da caccia', 'Охотничий нож'], crowbar: ['Pied-de-biche', 'Crowbar', 'Palanca', 'Piede di porco', 'Лом'],
  molotov: ['Cocktail Molotov', 'Molotov', 'Molotov', 'Molotov', 'Коктейль Молотова'], 'sticky-bomb': ['Bombe collante', 'Sticky bomb', 'Bomba lapa', 'Bomba adesiva', 'Липкая бомба'],
  'frag-grenade': ['Grenade', 'Frag grenade', 'Granada', 'Granata', 'Граната'], 'flash-grenade': ['Grenade aveuglante', 'Flashbang', 'Granada cegadora', 'Granata stordente', 'Светошумовая'],
  flashlight: ['Lampe torche', 'Flashlight', 'Linterna', 'Torcia', 'Фонарик'], binoculars: ['Jumelles', 'Binoculars', 'Prismáticos', 'Binocolo', 'Бинокль'],
  'fishing-rod': ['Canne à pêche', 'Fishing rod', 'Caña de pescar', 'Canna da pesca', 'Удочка'],
};
const CATEGORY = {
  'Super': ['Supersportives', 'Super', 'Superdeportivos', 'Supercar', 'Суперкары'], 'Sports': ['Sportives', 'Sports', 'Deportivos', 'Sportive', 'Спорткары'],
  'Sports Classics': ['Sportives classiques', 'Sports classics', 'Clásicos deportivos', 'Sportive classiche', 'Классика'], 'Muscle': ['Muscle cars', 'Muscle', 'Muscle', 'Muscle car', 'Маслкары'],
  'Coupes & Sedans': ['Coupés et berlines', 'Coupes & sedans', 'Cupés y sedanes', 'Coupé e berline', 'Купе и седаны'], 'SUVs & Pickups': ['SUV et pick-up', 'SUVs & pickups', 'SUV y pickups', 'SUV e pick-up', 'Внедорожники'],
  'Off-Road': ['Tout-terrain', 'Off-road', 'Todoterreno', 'Fuoristrada', 'Бездорожье'], 'Vans & Buses': ['Fourgons et bus', 'Vans & buses', 'Furgonetas y buses', 'Furgoni e bus', 'Фургоны и автобусы'],
  'Motorcycles & Bicycles': ['Motos et vélos', 'Bikes', 'Motos y bicis', 'Moto e bici', 'Мото и велосипеды'], 'Industrial & Utility': ['Utilitaires', 'Industrial', 'Industriales', 'Industriali', 'Спецтехника'],
  'Police & Service': ['Police et services', 'Police & service', 'Policía y servicio', 'Polizia e servizi', 'Полиция и службы'], 'Emergency & Military': ['Secours et armée', 'Emergency & military', 'Emergencia y militar', 'Emergenza e militari', 'Экстренные и военные'],
  'Boats': ['Bateaux', 'Boats', 'Barcos', 'Barche', 'Лодки'], 'Planes': ['Avions', 'Planes', 'Aviones', 'Aerei', 'Самолёты'], 'Helicopters': ['Hélicoptères', 'Helicopters', 'Helicópteros', 'Elicotteri', 'Вертолёты'],
};
const WEATHERS = {
  sunny: ['Soleil', 'Sunny', 'Soleado', 'Sole', 'Солнце'], clear: ['Dégagé', 'Clear', 'Despejado', 'Sereno', 'Ясно'], clouds: ['Nuages', 'Clouds', 'Nubes', 'Nuvole', 'Облака'],
  overcast: ['Couvert', 'Overcast', 'Cubierto', 'Coperto', 'Пасмурно'], fog: ['Brouillard', 'Fog', 'Niebla', 'Nebbia', 'Туман'], drizzle: ['Bruine', 'Drizzle', 'Llovizna', 'Pioviggine', 'Морось'],
  rain: ['Pluie', 'Rain', 'Lluvia', 'Pioggia', 'Дождь'], thunder: ['Orage', 'Thunder', 'Tormenta', 'Temporale', 'Гроза'], hurricane: ['Ouragan', 'Hurricane', 'Huracán', 'Uragano', 'Ураган'],
  cycle: ['Changeante', 'Changing', 'Cambiante', 'Variabile', 'Меняется'],
};
const pick = v => (v && (v[LI] ?? v[1])) || '';
const T = (k, arg) => { const s = pick(TXT[k]) || k; return arg == null ? s : s.replace('%s', arg); };
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
const money = n => Number(n).toLocaleString(LANGS[LI] === 'en' ? 'en-US' : LANGS[LI]);
const cash = n => LANGS[LI] === 'en' ? '$' + money(n) : money(n) + ' $';
const title = n => n.replace(/\b[a-z]/g, c => c.toUpperCase());

const app = document.getElementById('app'), toast = document.getElementById('toast');
let state = null, tab = 'player', category = '', query = '', toastTimer = 0;

function say(text, bad) {
  toast.textContent = text;
  toast.className = bad ? 'bad' : '';
  toast.hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { toast.hidden = true; }, 3200);
}

async function post(path, body) {
  try {
    const r = await fetch('/' + path, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body || {}) });
    return await r.json();
  } catch { return { ok: false }; }
}

async function act(body) {
  const r = await post('act', body);
  if (r && r.ok === false) say(r.why && TXT['said.' + r.why] ? T('said.' + r.why) : T('failed'), true);
  return r;
}

const btn = (label, data, cls = '') => `<button class="b ${cls}" ${Object.entries(data).map(([k, v]) => `data-${k}="${esc(v)}"`).join(' ')}>${esc(label)}</button>`;
const toggle = id => btn(T(id), { act: id, toggle: 1 }, state.flags?.[id] ? 'on' : '');

function playerTab() {
  return `<h2>${T('h.health')}</h2><div class="grid">${btn(T('heal'), { act: 'heal' })}${btn(T('revive'), { act: 'revive' })}${toggle('god')}</div>
    <h2>${T('h.police')}</h2><div class="grid">${btn(T('clearwanted'), { act: 'clearwanted' })}${toggle('never')}</div>
    <h2>${T('h.move')}</h2><div class="grid">${btn(T('waypoint'), { act: 'waypoint' })}${toggle('noclip')}</div>`;
}

function vehiclesTab() {
  const all = window.SOLANA_VEHICLES || [];
  const cats = [...new Set(all.map(v => v[0]))];
  const q = query.trim().toLowerCase();
  const shown = all.filter(v => (!category || v[0] === category) && (!q || v[1].toLowerCase().includes(q)));
  return `<h2>${T('h.mycar')}</h2><div class="grid">${btn(T('repair'), { act: 'repair' })}${btn(T('flip'), { act: 'flip' })}${btn(T('delcar'), { act: 'delcar', server: 1 })}</div>
    <h2>${T('h.spawn')}</h2><input id="q" placeholder="${esc(T('search'))}" value="${esc(query)}" spellcheck="false">
    <div class="chips" style="margin-top:8px">${btn(T('all'), { cat: '' }, category ? '' : 'sel')}${cats.map(c => btn(pick(CATEGORY[c]) || c, { cat: c }, category === c ? 'sel' : '')).join('')}</div>
    <div class="grid" style="margin-top:10px">${shown.map(v => btn(title(v[1]), { car: v[2] })).join('')}</div>`;
}

function weaponsTab() {
  return `<div class="grid" style="margin-top:8px">${btn(T('allWeapons'), { weapon: 'all' }, 'wide')}${(state.weapons || []).map(w => btn(pick(WEAPON[w]) || w, { weapon: w })).join('')}
    ${btn(T('ammo'), { act: 'ammo' }, 'wide')}</div>`;
}

function moneyTab() {
  if (!state.online) return `<div class="note" style="margin-top:8px">${T('noOnline')}</div>`;
  const options = (state.players || []).map(p => `<option value="${p.id}" ${p.id === state.me ? 'selected' : ''}>${esc(p.id === state.me ? T('me') + ' · ' + p.name : p.name)}</option>`).join('');
  return `<h2>${T('h.to')}</h2><select id="to">${options}</select>
    <h2>${T('h.give')}</h2><div class="grid">${[1000, 10000, 100000, 1000000].map(n => btn('+' + cash(n), { money: n })).join('')}</div>
    <p class="muted">${T('moneyNote')}</p>`;
}

function worldTab() {
  return `<h2>${T('h.time')}</h2><div class="chips">${['06:00', '09:00', '12:00', '15:00', '18:00', '21:00', '00:00', '03:00'].map(h => btn(h, { time: h }, state.time === h ? 'sel' : '')).join('')}</div>
    <h2>${T('h.weather')}</h2><div class="chips">${Object.keys(WEATHERS).map(w => btn(pick(WEATHERS[w]), { weather: w }, state.weather === w ? 'sel' : '')).join('')}</div>
    <h2>${T('cops')}</h2><div class="grid">${btn(T('on'), { cops: 1 })}${btn(T('off'), { cops: 0 })}</div>
    <h2>${T('h.traffic')}</h2><div class="chips">${[0, 0.3, 0.6, 1].map(n => btn(Math.round(n * 100) + ' %', { traffic: n })).join('')}</div>`;
}

function playersTab() {
  const others = (state.players || []).filter(p => p.id !== state.me);
  if (!others.length) return `<p class="muted" style="margin-top:12px">${T('alone')}</p>`;
  return `<div class="list">${others.map(p => `<div class="row"><b class="grow">${esc(p.name)}</b>${btn(T('goto'), { go: p.id })}${state.online ? btn(T('give10k'), { money: 10000, target: p.id }) : ''}</div>`).join('')}</div>`;
}

const TABS = { player: playerTab, vehicles: vehiclesTab, weapons: weaponsTab, money: moneyTab, world: worldTab, players: playersTab };

function draw() {
  if (!state) return;
  const scroll = app.querySelector('main')?.scrollTop || 0;
  const wallet = state.online && typeof state.wallet === 'number' ? `<span class="wallet">${cash(state.wallet)}</span>` : '';
  app.innerHTML = `<header><h1>Solana Cheat</h1><span class="grow"></span>${wallet}<button class="close" data-close="1" title="${esc(T('close'))}">✕</button></header>
    <nav>${Object.keys(TABS).map(k => `<button class="${tab === k ? 'on' : ''}" data-tab="${k}">${T('tab.' + k)}</button>`).join('')}</nav>
    <main>${TABS[tab]()}</main>`;
  app.querySelector('main').scrollTop = scroll;
}

app.addEventListener('input', e => {
  if (e.target.id !== 'q') return;
  query = e.target.value;
  const at = e.target.selectionStart;
  draw();
  const q = document.getElementById('q');
  q.focus();
  q.setSelectionRange(at, at);
});

app.addEventListener('click', async e => {
  const b = e.target.closest('button');
  if (!b) return;
  const d = b.dataset;
  if (d.close) return post('close');
  if (d.tab) { tab = d.tab; draw(); app.querySelector('main').scrollTop = 0; return; }
  if (d.cat != null) { category = d.cat; draw(); return; }
  if (d.toggle) {
    const on = !state.flags?.[d.act];
    const r = await act({ id: d.act, on });
    if (r && r.ok !== false) { state.flags = { ...state.flags, [d.act]: on }; draw(); }
    return;
  }
  if (d.act) {
    if (d.server) return act({ id: d.act });
    const r = await act({ id: d.act });
    if (r && r.ok !== false) say(T('said.done'));
    return;
  }
  if (d.car) return act({ id: 'car', a: d.car });
  if (d.weapon) return act({ id: 'weapon', a: d.weapon });
  if (d.money) {
    const target = d.target ? Number(d.target) : Number(document.getElementById('to')?.value || state.me);
    await act({ id: 'money', a: Number(d.money), b: target });
    setTimeout(() => post('refresh'), 600);  // the wallet in the header
    return;
  }
  if (d.time) { state.time = d.time; draw(); return act({ id: 'time', a: d.time }); }
  if (d.weather) { state.weather = d.weather; draw(); return act({ id: 'weather', a: d.weather }); }
  if (d.cops != null) return act({ id: 'cops', a: d.cops === '1' });
  if (d.traffic != null) return act({ id: 'traffic', a: Number(d.traffic) });
  if (d.go) return act({ id: 'goto', target: Number(d.go) });
});

document.addEventListener('keydown', e => { if (e.key === 'Escape' && !app.hidden) { e.preventDefault(); post('close'); } });

window.addEventListener('message', ({ data }) => {
  if (!data || typeof data.action !== 'string') return;
  if (data.action === 'solana:show' || data.action === 'solana:state') {
    state = data.state || {};
    app.hidden = false;
    draw();
  } else if (data.action === 'solana:hide') {
    app.hidden = true;
  } else if (data.action === 'solana:said') {
    const code = String(data.code || '');
    let extra = data.extra;
    if (code === 'weapon') extra = pick(WEAPON[extra]) || extra;
    if (code === 'money' || code === 'money_in') extra = money(extra);
    say(T('said.' + code, extra), /failed|refused|no_/.test(code));
  }
});
