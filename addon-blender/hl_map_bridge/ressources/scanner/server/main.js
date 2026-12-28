// Scanner : /hlscan <rayon en metres> <nom>, puis fichier scans/<nom>.json a importer dans Blender.
const fs = require("fs");
const path = require("path");

const ROOT = path.join(__dirname, "..");
const SCANS = path.join(ROOT, "scans");
const MAX_OBJECTS = 40000;
const INFO_RANGE = 50000;
const running = new Map();

function admins() {
  try {
    const list = JSON.parse(fs.readFileSync(path.join(ROOT, "config.json"), "utf8")).admins;
    return Array.isArray(list) ? list : [];
  } catch (error) {
    console.error("config.json illisible :", String(error));
    return [];
  }
}

function isAdmin(player) {
  return Boolean(player.accountId) && admins().includes(player.accountId);
}

function refuse(player) {
  console.log(`Acces refuse a ${player.nickname}. Pour l'autoriser, ajoute "${player.accountId}" dans admins (hlmap-scanner/config.json).`);
  player.sendChat("Acces refuse : ton identifiant est dans la console du serveur, ajoute-le dans hlmap-scanner/config.json.");
}

// Camps et rencontres du jeu a moins de 500 m, pour les voir dans Blender.
function encounters(center) {
  const near = (e) => Math.hypot(e.x - center.x, e.y - center.y, e.z - center.z) <= INFO_RANGE;
  const out = [];
  try {
    for (const c of Camps.getAll().filter(near)) {
      out.push({ type: "camp", name: c.id, position: { x: c.x, y: c.y, z: c.z }, radius: c.triggerRadius });
    }
    for (const e of WorldEvents.getAll().filter(near)) {
      out.push({ type: "rencontre", name: `${e.kinds.join(", ")} (${e.id})`, position: { x: e.x, y: e.y, z: e.z }, radius: 10000 });
    }
  } catch (error) {
    console.warn("Camps et rencontres non lus :", String(error));
  }
  return out;
}

Events.on("chatCommand", (player, message, command, args) => {
  if (command.toLowerCase() === "hlpos") {
    const here = player.location();
    if (here && isAdmin(player)) player.sendChat(`x ${here.x.toFixed(1)}, y ${here.y.toFixed(1)}, z ${here.z.toFixed(1)}, yaw ${here.yaw.toFixed(1)}, ${here.areaId}`);
    return;
  }
  if (command.toLowerCase() !== "hlscan") return;
  if (!isAdmin(player)) return refuse(player);
  const metres = Math.min(200, Math.max(2, Number(args[0]) || 30));
  const name = String(args[1] || "zone").replace(/[^A-Za-z0-9_-]/g, "").slice(0, 40) || "zone";
  const at = player.location();
  if (!at) return player.sendChat("Attends que le monde soit charge.");
  const id = `${player.id}-${Date.now()}`;
  running.set(player.id, {
    id, name, metres, area: at.areaId, center: { x: at.x, y: at.y, z: at.z }, objects: new Map(),
  });
  player.emit("hlmap:scan", JSON.stringify({ id, radius: metres * 100, center: { x: at.x, y: at.y, z: at.z } }));
  player.sendChat(`Scan de ${metres} m en cours, ne bouge pas...`);
});

const isNumber = (v) => typeof v === "number" && Number.isFinite(v);
const isVec = (v) => Boolean(v) && isNumber(v.x) && isNumber(v.y) && isNumber(v.z);
const isRot = (v) => Boolean(v) && isNumber(v.pitch) && isNumber(v.yaw) && isNumber(v.roll);
const vec = (v) => ({ x: v.x, y: v.y, z: v.z });

Events.onClient("hlmap:scanPart", (player, payload) => {
  const scan = running.get(player.id);
  if (!scan || !payload || payload.id !== scan.id || !Array.isArray(payload.objects)) return;
  for (const o of payload.objects) {
    if (scan.objects.size >= MAX_OBJECTS) break;
    if (!o || typeof o.key !== "string" || o.key.length > 512) continue;
    if (!isVec(o.position) || !isRot(o.rotation) || !isVec(o.scale)) continue;
    scan.objects.set(o.key, {
      key: o.key,
      class: String(o.class || "").slice(0, 200),
      mesh: typeof o.mesh === "string" ? o.mesh.slice(0, 400) : null,
      position: vec(o.position),
      rotation: { pitch: o.rotation.pitch, yaw: o.rotation.yaw, roll: o.rotation.roll },
      scale: vec(o.scale),
      bounds: o.bounds && isVec(o.bounds.center) && isVec(o.bounds.extent)
        ? { center: vec(o.bounds.center), extent: vec(o.bounds.extent) } : null,
    });
  }
});

Events.onClient("hlmap:scanDone", (player, payload) => {
  const scan = running.get(player.id);
  if (!scan || !payload || payload.id !== scan.id) return;
  running.delete(player.id);
  if (payload.error) {
    console.error("Scan echoue :", String(payload.error).slice(0, 500));
    player.sendChat("Le scan a echoue, regarde la console du serveur.");
    return;
  }
  const infos = scan.area === "Overland" ? encounters(scan.center) : [];
  for (const i of Array.isArray(payload.infos) ? payload.infos.slice(0, 2000) : []) {
    if (!i || !isVec(i.position) || (i.type !== "pnj" && i.type !== "interaction")) continue;
    infos.push({ type: i.type, name: String(i.name || "").slice(0, 200), position: vec(i.position), radius: 0 });
  }
  fs.mkdirSync(SCANS, { recursive: true });
  const file = path.join(SCANS, `${scan.name}.json`);
  fs.writeFileSync(file, JSON.stringify({
    format: 1, name: scan.name, area: scan.area, center: scan.center, radius: scan.metres * 100,
    truncated: Boolean(payload.truncated) || scan.objects.size >= MAX_OBJECTS,
    objects: [...scan.objects.values()], infos,
  }));
  console.log(`Scan "${scan.name}" : ${scan.objects.size} objets dans ${file}`);
  player.sendChat(`Scan termine : ${scan.objects.size} objets, ${infos.length} reperes (${scan.name}.json).`);
});

Events.on("playerDisconnected", (player) => running.delete(player.id));
