// Genere par HL Map Bridge. Applique map.json : masque des objets du jeu et place tout le reste.
const fs = require("fs");
const path = require("path");

const ROOT = path.join(__dirname, "..");
const read = (file) => JSON.parse(fs.readFileSync(path.join(ROOT, file), "utf8"));
const NAME = read("package.json").name;
let MAP = read("map.json");
const AREA = MAP.area && MAP.area !== "Overland" ? MAP.area : "";
const PER_TICK = 100;
/** Modeles importes : le serveur distribue ceux qu'il a trouves en lancant la ressource, et n'en prend de nouveaux qu'au lancement suivant. */
const packs = () => { try { return (read("modeles.json").paquets || []).join("|"); } catch { return ""; } };
const SERVED = packs();
const VERSION = "__VERSION__"; // marque de ces programmes : l'Atelier sait ainsi lesquels tournent
const waitingPacks = () => packs() !== SERVED && packs() !== "";

const live = new Map(); // id -> { item, kind, handle }
const npcIds = new Map(); // id reseau d'un PNJ -> id dans la map
const hiddenLayers = new Set();
const hiddenByUs = [];
const errors = [];
let stopped = false;

const keyOf = (item) => `${NAME}:${item.id}`;
const at = (item) => ({ x: item.position.x, y: item.position.y, z: item.position.z });

function enterArea(entity) {
  if (AREA) entity.setVirtualWorld(0, AREA);
  return entity;
}

function walk(entity, item) {
  if (!item.path) return;
  const options = { loop: item.path.loop };
  if (item.path.speed) options.speed = item.path.speed;
  else options.gait = item.path.gait;
  entity.moveAlong(item.path.points, options);
}

const MAKERS = {
  objects(item) {
    const options = {
      ...at(item), pitch: item.rotation.pitch, yaw: item.rotation.yaw, roll: item.rotation.roll,
      scale: item.scale, collision: item.collision !== false, streamRange: item.streamRange,
    };
    if (item.material) options.material = item.material;
    if (item.materials) options.materials = item.materials;
    if (item.options) Object.assign(options, item.options);
    const object = WorldObject.create(keyOf(item), item.model, options);
    if (object && item.world) object.setVirtualWorld(item.world, AREA); else if (object) enterArea(object);
    return object;
  },
  lights: (item) => Light.create(keyOf(item), item.kind, { ...at(item), ...item.rotation, ...item.options, map: AREA }),
  labels: (item) => TextLabel.create(item.position.x, item.position.y, item.position.z, item.text, item.options),
  zones: (item) => Zone.create(keyOf(item), item.shape, item.hazard ? { map: AREA, hazard: item.hazard } : { map: AREA }),
  barriers: (item) => Collider.create(keyOf(item), item.shape, { blocks: item.blocks, map: AREA }),
  npcs(item) {
    const npc = NPC.create(item.gameId, { ...at(item), yaw: item.yaw, disposition: item.disposition });
    if (!npc) return undefined;
    enterArea(npc);
    if (item.scale !== 1) npc.setScale(item.scale);
    if (item.health) npc.setMaxHealth(item.health);
    if (item.frozen) {
      npc.combatEnabled = false;
      npc.movementFrozen = true;
    } else {
      npc.home = new Vector3(item.position.x, item.position.y, item.position.z);
      npc.idle = item.idle;
      walk(npc, item);
    }
    npcIds.set(npc.id, item.id);
    return npc;
  },
  beasts(item) {
    const options = { ...at(item), yaw: item.yaw, scale: item.scale };
    if (item.label) options.name = item.label;
    const beast = enterArea(Beast.create(item.gameId, options));
    beast.wild = item.disposition === "hostile";
    if (item.capturable) beast.capturable = true;
    if (item.frozen) beast.aiPaused = true;
    else {
      beast.idle = item.idle === "native" ? "relax" : item.idle;
      walk(beast, item);
    }
    return beast;
  },
  // Un son dure tant que son porteur existe : un objet minuscule le garde, et les joueurs qui arrivent plus tard l'entendent aussi.
  sounds(item) {
    const holder = WorldObject.create(keyOf(item), "/Engine/BasicShapes/Cube.Cube", { ...at(item), scale: 0.001, collision: false, streamRange: item.range, sound: item.sound });
    return holder && enterArea(holder);
  },
  effects(item) {
    const effect = Fx.create(keyOf(item), item.model, { ...at(item), ...item.rotation, scale: item.scale, streamRange: item.range });
    return effect && enterArea(effect);
  },
  characters(item) {
    const options = { ...at(item), yaw: item.yaw, scale: item.scale };
    if (item.label) options.label = item.label;
    const character = Character.create(keyOf(item), item.gameId, options);
    if (!character) return undefined;
    enterArea(character);
    walk(character, item);
    return character;
  },
};

const collect = () => Object.keys(MAKERS).flatMap((kind) => (MAP[kind] || []).map((item) => ({ kind, item })));
let ALL = collect();
let BY_ID = new Map(ALL.map((entry) => [entry.item.id, entry]));

function place({ kind, item }) {
  if (stopped || live.has(item.id) || hiddenLayers.has(item.layer)) return;
  try {
    const handle = MAKERS[kind](item);
    if (!handle) throw new Error("refuse par le serveur");
    live.set(item.id, { item, kind, handle });
    if (typeof apresPose === "function") apresPose(item.id); // une couche reaffichee reprend l'etat de sa scene
  } catch (error) {
    errors.push(item.name);
    console.error(`"${item.name}" (${kind}) n'a pas pu etre place :`, String(error));
  }
}

function placeAll(entries, done) {
  const queue = entries.slice(), map = MAP;
  const step = () => {
    if (stopped || map !== MAP) return; // la carte a ete rechargee entre-temps
    for (const entry of queue.splice(0, PER_TICK)) place(entry);
    if (queue.length) setTimeout(step, 20);
    else if (done) done();
  };
  step();
}

function setLayer(layer, visible) {
  const entries = ALL.filter((entry) => entry.item.layer === layer);
  if (!entries.length) return false;
  if (visible) {
    hiddenLayers.delete(layer);
    placeAll(entries);
    return true;
  }
  hiddenLayers.add(layer);
  for (const { item } of entries) {
    const current = live.get(item.id);
    if (!current) continue;
    live.delete(item.id);
    try { current.handle.destroy(); } catch { /* deja detruit */ }
  }
  return true;
}

const layers = () => [...new Set(ALL.map((entry) => entry.item.layer))];
const find = (name) => ALL.find((entry) => entry.item.name === name || entry.item.id === name);
const point = (name) => (MAP.points || []).find((p) => p.name === name || p.id === name) || null;

// Pour tes scripts : Exports.get("<ressource>", "map"), en declarant la dependance dans leur package.json.
const API = {
  name: NAME,
  points: () => (MAP.points || []).slice(),
  point,
  layers,
  setLayer,
  isLayerVisible: (layer) => !hiddenLayers.has(layer),
  all: (kind) => (MAP[kind] || []).slice(),
  // L'entite Arcane MP elle-meme (WorldObject, NPC, Zone, Light...), ou undefined si elle n'est pas en jeu.
  get: (name) => { const entry = find(name); return entry && live.get(entry.item.id)?.handle; },
  info: (name) => find(name)?.item || null,
  zoneKey: (name) => { const entry = find(name); return entry ? keyOf(entry.item) : null; },
};
if (typeof sceneApi === "function") Object.assign(API, sceneApi()); // ajoute par l'Atelier quand la carte a des scenes
Exports.register("map", API);

function hideAll() {
  let refused = 0;
  for (const key of MAP.hide) {
    if (LevelObjects.isHidden(key)) continue;
    if (LevelObjects.hide(key)) hiddenByUs.push(key);
    else refused++;
  }
  if (refused) console.warn(`${refused} objets du jeu n'ont pas pu etre masques.`);
}
const summary = () => `${live.size}/${ALL.length} elements places, ${hiddenByUs.length} objets du jeu masques.`;
// L'Atelier lit etat.json pour son voyant : ce que le serveur a place, s'il tourne encore, et qui doit se reconnecter.
const players = () => { try { return PlayerManager.getAll().map((p) => p.id); } catch { return []; } };
let state = {};
try {
  state = read("etat.json");
  // Compte rendu d'une version d'avant : s'il est plus recent que les modeles, ils etaient deja distribues.
  if (state.servis === undefined && state.attente === false && fs.statSync(path.join(ROOT, "etat.json")).mtimeMs >= fs.statSync(path.join(ROOT, "modeles.json")).mtimeMs) state.servis = SERVED;
} catch { /* premier lancement */ }
/** Joueurs entres avant que le serveur ne distribue ces modeles : leur jeu ne les a pas. */
const late = new Set(SERVED === "" ? [] : state.servis === SERVED ? (state.avant || []) : players());
function note(extra) {
  state = { ...state, ...extra, version: VERSION, servis: SERVED, avant: [...late], vu: Date.now() };
  try { fs.writeFileSync(path.join(ROOT, "etat.json"), JSON.stringify(state)); } catch { /* dossier protege : l'Atelier s'en passera */ }
}
function report() {
  console.log(summary());
  if (waitingPacks()) console.warn(`De nouveaux modeles attendent : tape ensure ${NAME}, puis reconnecte-toi au jeu, dans cet ordre.`);
  note({ envoi: MAP.envoi, places: live.size, total: ALL.length, masques: hiddenByUs.length, voulus: MAP.hide.length, scenes: (MAP.scenes || []).length, attente: waitingPacks(), erreurs: errors.slice(0, 20) });
}

// Rechargement a chaud : quand l'Atelier renvoie la carte, seul ce qui a change est refait. Aucun joueur n'est deconnecte.
const FILE = path.join(ROOT, "map.json");
const stamp = () => { try { const s = fs.statSync(FILE); return `${s.mtimeMs}|${s.size}`; } catch { return ""; } };
let applied = stamp();
let watching = null;
let beating = null;
function reload() {
  let next;
  try { next = read("map.json"); } catch (error) { console.error("map.json illisible, la carte reste comme avant :", String(error)); return false; }
  if ((next.area || "Overland") !== (MAP.area || "Overland")) { console.warn(`Cette carte change de region : tape ensure ${NAME} dans la console.`); return false; }
  if (typeof fermerScenes === "function") fermerScenes(); // les objets des scenes et les portes repartent de leur place de depart
  if (typeof fermerPortes === "function") fermerPortes();
  const moved = new Set([...(MAP.scenes || []).flatMap((s) => s.groupes.flatMap((g) => g.membres.map((m) => m.id))), ...(MAP.portes || []).flatMap((p) => p.battants.flatMap((b) => b.membres.map((m) => m.id)))]);
  const before = new Map(ALL.map((entry) => [entry.item.id, JSON.stringify([entry.kind, entry.item])]));
  MAP = next;
  ALL = collect();
  BY_ID = new Map(ALL.map((entry) => [entry.item.id, entry]));
  errors.length = 0;
  for (const [id, current] of [...live]) {
    const entry = BY_ID.get(id);
    if (entry && !moved.has(id) && before.get(id) === JSON.stringify([entry.kind, entry.item])) { current.item = entry.item; continue; }
    live.delete(id);
    try { current.handle.destroy(); } catch { /* deja detruit */ }
  }
  const wanted = new Set(MAP.hide);
  for (const key of hiddenByUs.splice(0)) if (wanted.has(key)) hiddenByUs.push(key); else LevelObjects.show(key);
  hideAll();
  placeAll(ALL, () => setTimeout(report, 1500));
  if (typeof ouvrirScenes === "function") ouvrirScenes();
  if (typeof ouvrirPortes === "function") ouvrirPortes();
  return true;
}

Events.on("resourceStart", (resource) => {
  if (resource !== NAME) return;
  hideAll();
  placeAll(ALL, () => setTimeout(report, 1500));
  if (typeof ouvrirScenes === "function") ouvrirScenes();
  if (typeof ouvrirPortes === "function") ouvrirPortes();
  watching = setInterval(() => { const now = stamp(); if (now && now !== applied) { applied = now; reload(); } }, 1000);
  const here = players();
  for (const id of late) if (!here.includes(id)) late.delete(id); // partis depuis, ou serveur relance
  note({ arret: false });
  beating = setInterval(() => note({ attente: waitingPacks() }), 15000);
});

Events.on("resourceStop", (resource) => {
  if (resource !== NAME) return;
  stopped = true;
  clearInterval(watching);
  clearInterval(beating);
  note({ arret: true });
  if (typeof fermerScenes === "function") fermerScenes();
  if (typeof fermerPortes === "function") fermerPortes();
  for (const key of hiddenByUs) LevelObjects.show(key);
});

Events.on("npcDied", (npcId) => {
  const id = npcIds.get(npcId);
  if (id === undefined) return;
  npcIds.delete(npcId);
  live.delete(id);
  const entry = BY_ID.get(id);
  if (entry?.item.respawn > 0) setTimeout(() => place(entry), entry.item.respawn * 1000);
});

// ---------------------------------------------------------------- commandes en jeu : /<ressource> ...

const waiting = new Set();
const COMMANDS = {
  infos(player) {
    const counts = Object.keys(MAKERS).filter((k) => (MAP[k] || []).length).map((k) => `${MAP[k].length} ${k}`);
    player.sendChat(`${NAME} : ${counts.join(", ") || "aucun element"}, ${MAP.hide.length} masques, ${errors.length} erreurs.`);
  },
  couches(player) {
    player.sendChat(layers().map((l) => `${l} ${hiddenLayers.has(l) ? "(masquee)" : "(visible)"}`).join(", ") || "Aucune couche.");
  },
  couche(player, args) {
    const state = args[args.length - 1];
    const layer = args.slice(0, -1).join(" ");
    if (state !== "on" && state !== "off") return player.sendChat(`/${NAME} couche <nom> on|off`);
    player.sendChat(setLayer(layer, state === "on") ? `Couche ${layer} : ${state}.` : `Couche inconnue : ${layer}.`);
  },
  recharger(player) { player.sendChat(reload() ? "Carte rechargee." : "Rien de recharge : regarde la console du serveur."); },
  points(player) {
    player.sendChat((MAP.points || []).map((p) => p.name).join(", ") || "Aucun point.");
  },
  tp(player, args) {
    const target = point(args.join(" ")) || find(args.join(" "))?.item;
    const to = target && (target.position || target.shape?.center);
    if (!to) return player.sendChat("Point ou element inconnu.");
    player.teleport(to.x, to.y, to.z);
  },
  debug(player) {
    const shapes = [];
    for (const z of MAP.zones || []) shapes.push({ id: z.id, color: { r: 0.2, g: 0.9, b: 0.4 }, shape: z.shape });
    for (const b of MAP.barriers || []) shapes.push({ id: b.id, color: { r: 1, g: 0.3, b: 0.2 }, shape: b.shape });
    for (const { item } of ALL) {
      if (!item.path) continue;
      const pts = item.path.points;
      const last = item.path.loop === "loop" ? pts.length : pts.length - 1;
      for (let i = 0; i < last; i++) {
        const { x, y, z } = pts[i];
        const b = pts[(i + 1) % pts.length];
        if (Math.hypot(b.x - x, b.y - y, b.z - z) < 1) continue;
        shapes.push({ id: `${item.id}-${i}`, color: { r: 0.3, g: 0.6, b: 1 },
          shape: { type: "line", from: { x, y, z }, to: { x: b.x, y: b.y, z: b.z } } });
      }
    }
    if (shapes.length > 1000) player.sendChat("Plus de 1000 formes : seules les 1000 premieres sont dessinees.");
    player.emit(`${NAME}:debug`, JSON.stringify(shapes.slice(0, 1000)));
  },
  check(player) {
    const ids = [...live.values()].filter((e) => e.kind === "objects").map((e) => e.handle.id);
    waiting.add(player.id);
    player.emit(`${NAME}:check`, JSON.stringify(ids));
  },
};

Events.on("chatCommand", (player, message, command, args) => {
  if (command.toLowerCase() !== NAME) return;
  if (!player.accountId || !read("config.json").admins.includes(player.accountId)) {
    console.log(`Commande refusee a ${player.nickname}. Pour l'autoriser, ajoute "${player.accountId}" dans ${NAME}/config.json.`);
    return player.sendChat("Commande reservee aux admins de cette map.");
  }
  const name = String(args[0] || "").toLowerCase();
  if (Object.hasOwn(COMMANDS, name)) return COMMANDS[name](player, args.slice(1));
  player.sendChat(`/${NAME} ${Object.keys(COMMANDS).join(" | ")}`);
});

Events.onClient(`${NAME}:checked`, (player, result) => {
  if (!waiting.delete(player.id) || !result || !Array.isArray(result.failed)) return;
  const failed = new Set(result.failed);
  const models = new Set([...live.values()].filter((e) => failed.has(e.handle.id)).map((e) => e.item.model));
  player.sendChat(`${NAME} : ${Number(result.live)} visibles, ${failed.size} en erreur, ${Number(result.far)} pas encore charges.`);
  for (const model of models) console.warn(`Modele introuvable chez ${player.nickname} : ${model}`);
  if (waitingPacks()) player.sendChat(`De nouveaux modeles attendent : tape ensure ${NAME} dans la console du serveur, puis reconnecte-toi.`);
  else if ([...models].some((m) => m.startsWith("/Game/Mods/"))) player.sendChat("Ton jeu n'a pas encore recu les modeles importes : ferme-le, puis reconnecte-toi.");
});

Events.on("playerDisconnect", (player) => {
  waiting.delete(player.id);
  if (late.delete(player.id)) note({});
});
