
// Touche F des scenes : une invite pres du point choisi dans l'Atelier.
let points = [];
let proche = null;
Events.on("resourceStart", (resource) => { if (resource === "__NAME__") Events.emitServer("__NAME__:scenes"); });
Events.on("__NAME__:touches", (liste) => { points = Array.isArray(liste) ? liste : JSON.parse(liste); if (proche) { proche = null; Hud.hidePrompt(); } });
setInterval(() => {
  if (!points.length && !proche) return;
  const p = LocalPlayer.getPosition();
  const ici = (p && points.find((s) => Math.hypot(p.x - s.x, p.y - s.y, p.z - s.z) <= s.rayon)) || null;
  if (ici === proche) return;
  if (ici) Hud.showPrompt(Key.getLabel("f"), ici.texte, ici.x, ici.y, ici.z + 100);
  else Hud.hidePrompt();
  proche = ici;
}, 200);
Key.bind("f", () => { if (proche) Events.emitServer("__NAME__:agir", proche.nom); });
