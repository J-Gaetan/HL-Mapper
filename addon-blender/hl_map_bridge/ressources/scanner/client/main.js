// Decoupe la zone en cubes, car LevelObjects.near rend au plus 500 objets par appel.
const LIMIT = 500;
const SMALLEST = 100;
const PART = 150;
let current = 0;

const vec = (v) => ({ x: v.x, y: v.y, z: v.z });

function pack(o) {
  return {
    key: o.key,
    class: o.class,
    mesh: o.mesh,
    position: vec(o.position),
    rotation: { pitch: o.rotation.pitch, yaw: o.rotation.yaw, roll: o.rotation.roll },
    scale: vec(o.scale),
    bounds: o.bounds ? { center: vec(o.bounds.center), extent: vec(o.bounds.extent) } : null,
  };
}

function wanted(o, center, radius) {
  if (!o.position || !o.rotation || !o.scale) return false;
  // Un conteneur d'instances est ignore : chacune de ses copies est relevee a part.
  if (o.instance === undefined && o.instanced && o.instanced.length > 0) return false;
  const d = Math.hypot(o.position.x - center.x, o.position.y - center.y, o.position.z - center.z);
  return d <= radius;
}

// PNJ planifies par le jeu et points d'interaction (touche F), en simple repere.
function landmarks(center, radius) {
  const infos = [];
  try {
    for (const npc of World.scheduledEntities()) {
      const p = npc.position;
      if (!p || Math.hypot(p.x - center.x, p.y - center.y, p.z - center.z) > radius) continue;
      infos.push({ type: "pnj", name: `${npc.name} (${npc.type})`, position: vec(p) });
    }
    for (const i of LevelObjects.interactions({ center, radius: Math.min(20000, radius), limit: 500 })) {
      infos.push({ type: "interaction", name: `${i.action || "?"} (${i.class})`, position: vec(i.position) });
    }
  } catch (error) {
    console.warn("Reperes incomplets :", String(error));
  }
  return infos;
}

Events.on("hlmap:scan", (request) => {
  const { id, radius, center } = request;
  const run = ++current;
  const seen = new Set();
  let batch = [];
  let truncated = false;
  const todo = [{ c: center, h: radius }];

  const flush = () => {
    if (batch.length) Events.emitServer("hlmap:scanPart", { id, objects: batch });
    batch = [];
  };

  const step = () => {
    if (run !== current) return;
    try {
      for (let i = 0; i < 4 && todo.length; i++) {
        const { c, h } = todo.pop();
        const found = LevelObjects.near({
          center: c, radius: Math.min(20000, h * Math.sqrt(3)), instances: true, limit: LIMIT,
        });
        for (const o of found) {
          if (seen.has(o.key) || !wanted(o, center, radius)) continue;
          seen.add(o.key);
          batch.push(pack(o));
          if (batch.length >= PART) flush();
        }
        if (found.length < LIMIT) continue;
        if (h <= SMALLEST) { truncated = true; continue; }
        const q = h / 2;
        for (const x of [-q, q]) for (const y of [-q, q]) for (const z of [-q, q]) {
          todo.push({ c: { x: c.x + x, y: c.y + y, z: c.z + z }, h: q });
        }
      }
    } catch (error) {
      Events.emitServer("hlmap:scanDone", { id, error: String((error && error.stack) || error) });
      return;
    }
    if (todo.length) { setTimeout(step, 15); return; }
    flush();
    Events.emitServer("hlmap:scanDone", { id, truncated, infos: landmarks(center, radius) });
  };
  step();
});
