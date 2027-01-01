// ---------------------------------------------------------------- portes : celles de la carte s'ouvrent avec F, celles du jeu gardent l'etat voulu

const PORTES = new Map(); // id -> porte, avec sa position actuelle : angle en degres, positif du cote de p.n
const DUREE_PORTE = 0.8;
let verrous = [];

function poserPorte(p, angle) {
  p.angleActuel = angle;
  for (const b of p.battants) {
    const a = (angle * b.s * Math.PI) / 360, gond = [b.gond[0], b.gond[1], b.gond[2], 0, 0, Math.sin(a), Math.cos(a), 1, 1, 1];
    for (const m of b.membres) {
      const objet = live.get(m.id)?.handle;
      if (!objet) continue;
      const t = Mouvement.composer(gond, m.place);
      objet.position = new Vector3(t[0], t[1], t[2]);
      objet.rotation = ecrireRotation(t.slice(3, 7));
    }
  }
}
function bougerPorte(p, ouverte, sens = 1) {
  const but = ouverte ? p.angle * sens : 0, de = p.angleActuel;
  clearInterval(p.minuterie); clearTimeout(p.attente); p.minuterie = p.attente = null;
  p.ouverte = ouverte;
  const bruit = p.sons?.[ouverte ? 0 : 1];
  if (bruit && but !== de) try { Audio.playSoundAt(bruit, p.x, p.y, p.z, { range: 2500, duration: 10, ...(AREA ? { map: AREA } : {}) }); } catch (error) { p.sons = []; console.warn(`Son de porte refuse : ${bruit}`, String(error)); }
  const debut = Date.now();
  p.minuterie = setInterval(() => {
    const k = Math.min(1, (Date.now() - debut) / 1000 / DUREE_PORTE);
    poserPorte(p, de + (but - de) * k * k * (3 - 2 * k));
    if (k < 1) return;
    clearInterval(p.minuterie); p.minuterie = null;
    if (ouverte && p.retour > 0) p.attente = setTimeout(() => bougerPorte(p, false), p.retour * 1000);
  }, 40);
  annoncerTouches();
}
/** Le joueur pousse la porte devant lui, sauf si elle ne s'ouvre que d'un cote. */
function actionnerPorte(player, p) {
  const ou = player.position;
  if (p.minuterie || !ou || Math.hypot(ou.x - p.x, ou.y - p.y, ou.z - p.z) > p.rayon + 150) return;
  const devant = (ou.x - p.x) * p.n[0] + (ou.y - p.y) * p.n[1] > 0;
  bougerPorte(p, !p.ouverte, p.cote === "un" ? 1 : p.cote === "autre" ? -1 : devant ? -1 : 1);
}
const invitesPortes = () => [...PORTES.values()].map((p) => ({ nom: `porte:${p.id}`, texte: p.ouverte ? "Fermer la porte" : "Ouvrir la porte", x: p.x, y: p.y, z: p.z - 40, rayon: p.rayon }));

function ouvrirPortes() {
  PORTES.clear();
  for (const p of MAP.portes || []) PORTES.set(p.id, { ...p, ouverte: false, angleActuel: 0, minuterie: null, attente: null });
  const premier = (MAP.objects || [])[0];
  if (PORTES.size && premier && !ecrireRotation) etalonner(premier);
  verrous = (MAP.verrous || []).map((v) => ({ ...v, tenu: null }));
  for (const v of verrous) tenirVerrou(v, v.selecteur);
  annoncerTouches();
  if (verrous.length) for (const player of abonnes.values()) try { player.emit(`${NAME}:verrous`, listeVerrous()); } catch { /* il vient de partir */ }
}
const listeVerrous = () => JSON.stringify(verrous.map((v) => ({ nom: v.acteur, x: v.x, y: v.y, z: v.z })));
function tenirVerrou(v, selecteur) {
  try {
    if (v.tenu && v.tenu !== selecteur) Doors.clear(v.tenu);
    Doors.set(selecteur, v.etat); v.tenu = selecteur;
  } catch (error) { if (!v.dit) { v.dit = true; errors.push(v.nom); console.error(`Porte "${v.nom}" :`, String(error)); } }
}
function fermerPortes() {
  for (const p of PORTES.values()) { clearInterval(p.minuterie); clearTimeout(p.attente); }
  PORTES.clear();
  for (const v of verrous) if (v.tenu) try { Doors.clear(v.tenu); } catch { /* deja rendue */ }
  verrous = [];
}
/** Une porte recreee reprend l'ouverture qu'elle avait. */
function apresPosePorte(id) { for (const p of PORTES.values()) if (p.angleActuel && p.battants.some((b) => b.membres.some((m) => m.id === id))) poserPorte(p, p.angleActuel); }

// Le jeu donne parfois un autre chemin a une porte : le premier joueur qui passe a cote donne le bon, et on le verifie.
Events.onClient(`${NAME}:porte`, (player, vu) => {
  const v = vu && verrous.find((x) => x.acteur === vu.nom), ou = player.position;
  if (!v || typeof vu.chemin !== "string" || v.tenu === vu.chemin || !ou || Math.hypot(ou.x - v.x, ou.y - v.y) > 5000) return;
  if (vu.chemin.length < 400 && vu.chemin.endsWith(`.${v.acteur}`) && vu.chemin.toLowerCase().includes(v.court.toLowerCase())) tenirVerrou(v, vu.chemin);
});
