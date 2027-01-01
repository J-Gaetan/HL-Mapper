
// Touche F des scenes : une invite pres du point choisi dans l'Atelier.
let points = [];
let proche = null;
Events.on("resourceStart", (resource) => { if (resource === "__NAME__") Events.emitServer("__NAME__:scenes"); });
Events.on("__NAME__:touches", (liste) => { points = Array.isArray(liste) ? liste : JSON.parse(liste); if (proche) { proche = null; Hud.hidePrompt(); } });
setInterval(() => {
  if (!points.length && !proche) return;
  const p = LocalPlayer.getPosition();
  let ici = null, loin = Infinity;
  if (p) for (const s of points) { const d = Math.hypot(p.x - s.x, p.y - s.y, p.z - s.z); if (d <= s.rayon && d < loin) { loin = d; ici = s; } }
  if (ici === proche) return;
  if (ici) Hud.showPrompt(Key.getLabel("f"), ici.texte, ici.x, ici.y, ici.z + 100);
  else Hud.hidePrompt();
  proche = ici;
}, 200);
Key.bind("f", () => { if (proche) Events.emitServer("__NAME__:agir", proche.nom); });

// Portes du jeu dont la carte fixe l'etat : en passant a cote, on donne au serveur leur vrai chemin.
let cherchees = [];
Events.on("__NAME__:verrous", (liste) => { cherchees = JSON.parse(liste); });
setInterval(() => {
  const p = cherchees.length && LocalPlayer.getPosition();
  if (!p) return;
  const pres = cherchees.filter((v) => Math.hypot(p.x - v.x, p.y - v.y, p.z - v.z) < 2500);
  if (!pres.length) return;
  for (const door of Doors.list(3000)) {
    if (!door.path || !pres.some((v) => v.nom === door.name)) continue;
    Events.emitServer("__NAME__:porte", { nom: door.name, chemin: door.path });
    cherchees = cherchees.filter((v) => v.nom !== door.name);
  }
}, 3000);
