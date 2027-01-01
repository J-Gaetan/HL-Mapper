
// ---------------------------------------------------------------- scenes : une piece, plusieurs etats

const plat = (t) => String(t).normalize("NFD").replace(/[\u0300-\u036f]/g, "").toLowerCase(); // « depart » vaut « Départ »
const PETIT = 0.001; // plus petite taille admise par Arcane MP : l'objet reste charge, mais ne se voit plus
const NUAGE = "/Game/VFX/UI/Patronus/VFX_NS_Patronus_Spawn.VFX_NS_Patronus_Spawn";
const SCENES = new Map();
let ecrireRotation = null;
let scenesPretes = false; // vrai quand tous les objets de la carte sont places

/** La doc ne precise pas comment les rotations sont rangees : un objet temoin, dont on connait l'angle, le dit. */
function etalonner(pres) {
  const angle = { pitch: 20, yaw: 50, roll: 80 }, q = Mouvement.depuisAngles(angle);
  const formes = [
    (r) => { const a = Mouvement.rotator(r); return new Vector3(a.pitch, a.yaw, a.roll); },
    (r) => new Quaternion(r[3], r[0], r[1], r[2]),
    (r) => { const a = Mouvement.rotator(r); return new Vector3(a.roll, a.pitch, a.yaw); },
  ];
  ecrireRotation = formes[0];
  try {
    const temoin = WorldObject.create(`${NAME}:temoin`, pres.model, { x: pres.position.x, y: pres.position.y, z: pres.position.z - 5000, ...angle, scale: PETIT, collision: false, streamRange: 100 });
    if (!temoin) return;
    const lire = () => { const r = temoin.rotation; return [r.x, r.y, r.z, r.w]; };
    const attendu = lire();
    const juste = formes.find((f) => {
      temoin.rotation = new Quaternion(1, 0, 0, 0);
      temoin.rotation = f(q);
      const lu = lire();
      return Math.abs(lu.reduce((s, v, i) => s + v * attendu[i], 0)) > 0.9995;
    });
    if (juste) ecrireRotation = juste;
    else console.warn("Sens des rotations non reconnu : verifie l'orientation des objets pendant une transition.");
    temoin.destroy();
  } catch (error) { console.warn("Etalonnage des rotations impossible :", String(error)); }
}

function poserGroupe(g, pose, taille) {
  const tourne = pose.slice(3, 7).some((v, i) => Math.abs(v - g.actuel[i + 3]) > 1e-6), change = taille !== g.taille || pose.slice(7).some((v, i) => Math.abs(v - g.actuel[i + 7]) > 1e-6);
  g.actuel = pose; g.taille = taille;
  for (const m of g.membres) {
    const objet = live.get(m.id)?.handle;
    if (!objet) continue;
    const p = Mouvement.composer(pose, m.place);
    objet.position = new Vector3(p[0], p[1], p[2]);
    if (tourne) objet.rotation = ecrireRotation(p.slice(3, 7));
    if (change) objet.setScale(Object.fromEntries(["x", "y", "z"].map((a, i) => { const v = p[7 + i] * taille; return [a, Math.abs(v) < PETIT ? Math.sign(p[7 + i]) * PETIT : v]; })));
  }
}

/** Un objet recree (couche masquee puis reaffichee) reprend la place que sa scene lui donne. */
function apresPose(id) {
  if (!scenesPretes) { apresPosePorte(id); return; }
  for (const s of SCENES.values()) for (const g of s.groupes) if (g.membres.some((m) => m.id === id)) {
    const { actuel, taille } = g;
    g.actuel = [0, 0, 0, 2, 2, 2, 2, 0, 0, 0]; g.taille = -1; // force la remise en place complete
    poserGroupe(g, actuel, taille);
  }
  apresPosePorte(id);
}

// ---------------------------------------------------------------- elements vivants : personnages, creatures, lumieres, sons, effets

const MARCHEURS = new Set(["characters", "beasts", "npcs"]);
const hexa = (c) => [1, 3, 5].map((i) => parseInt(String(c || "#ffffff").slice(i, i + 2), 16));
function fondre(s, v, de, vers, duree, fin) {
  // Une lumiere passe d'un reglage a l'autre en douceur : force, portee, couleur et place.
  const t0 = Date.now(), n = (o, k, d) => (Number.isFinite(o.options[k]) ? o.options[k] : d);
  clearInterval(v.fondu);
  const c0 = hexa(de.options.color), c1 = hexa(vers.options.color);
  const pas = () => {
    const k = duree > 0 ? Math.min(1, (Date.now() - t0) / 1000 / duree) : 1, m = (a, b) => a + (b - a) * k;
    v.handle?.set({
      x: m(de.position.x, vers.position.x), y: m(de.position.y, vers.position.y), z: m(de.position.z, vers.position.z),
      intensity: m(n(de, "intensity", 8), n(vers, "intensity", 8)), radius: Math.max(1, m(n(de, "radius", 1000), n(vers, "radius", 1000))),
      temperature: k < 1 && n(de, "temperature", 0) && n(vers, "temperature", 0) ? m(de.options.temperature, vers.options.temperature) : n(vers, "temperature", 0),
      color: "#" + c0.map((a, i) => Math.round(m(a, c1[i])).toString(16).padStart(2, "0")).join(""),
    });
    if (k < 1) return;
    clearInterval(v.fondu); v.fondu = null;
    fin?.();
  };
  v.fondu = setInterval(pas, 60);
  pas();
}
function retirerVivant(v) {
  clearInterval(v.fondu); v.fondu = null;
  if (v.handle) { npcIds.delete(v.handle.id); try { v.handle.destroy(); } catch { /* deja parti */ } }
  v.handle = null; v.item = null;
}
function creerVivant(v, item) {
  retirerVivant(v);
  try { v.handle = MAKERS[v.kind](item) || null; v.item = v.handle ? item : null; if (!v.handle) throw new Error("refuse par le serveur"); } catch (error) { errors.push(item.name); console.error(`"${item.name}" (${v.kind}) n'a pas pu etre place :`, String(error)); }
}
/** Met un element vivant dans l'etat voulu : il arrive, s'en va, marche jusqu'a sa nouvelle place ou change de lumiere. */
function allerVivant(s, v, cible, duree, net) {
  const item = v.etats[cible], avant = v.item;
  if (JSON.stringify(item) === JSON.stringify(avant)) return;
  const eteinte = (i) => ({ ...i, options: { ...i.options, intensity: 0 } });
  if (v.kind === "lights" && !net && duree > 0) {
    if (!item) { if (avant) fondre(s, v, avant, eteinte(avant), duree, () => retirerVivant(v)); return; }
    if (!avant || avant.kind !== item.kind) { creerVivant(v, eteinte(item)); if (!v.handle) return; v.item = item; fondre(s, v, eteinte(item), item, duree); return; }
    v.item = item; fondre(s, v, avant, item, duree); return;
  }
  if (!item) return retirerVivant(v);
  const meme = avant && ["gameId", "label", "scale", "disposition", "frozen", "capturable", "health"].every((k) => avant[k] === item[k]);
  if (meme && MARCHEURS.has(v.kind) && !net && !item.frozen && v.handle) {
    // Il marche, au lieu de disparaitre d'un endroit pour apparaitre a l'autre.
    try {
      v.item = item;
      if (item.path) { walk(v.handle, item); return; }
      const but = { x: item.position.x, y: item.position.y, z: item.position.z };
      if (v.kind === "characters") { v.handle.moveAlong([{ ...but, yaw: item.yaw, wait: 1 }], { loop: "once", gait: "walk" }); return; }
      v.handle.moveTo(but.x, but.y, but.z, { gait: "walk" }); return;
    } catch { /* ce corps ne sait pas marcher : on le remplace */ }
  }
  creerVivant(v, item);
}

let nuages = 0;
/** Effet ou son pose sur la ligne de temps. g : l'objet qui le porte, sinon une place fixe. */
function jouerEffet(s, e) {
  const g = e.g === undefined ? null : s.groupes[e.g], objet = g && live.get(g.membres[0]?.id)?.handle, [x, y, z] = [e.x, e.y, e.z].map((v, i) => v + (g ? g.actuel[i] : 0));
  try {
    if (e.son) { Audio.playSoundAt(e.son, x, y, z, { range: e.portee || 5000, duration: 30, ...(AREA ? { map: AREA } : {}) }); return; }
    const effet = Fx.create(`${NAME}:ligne:${nuages++ % 200}`, e.modele, { x, y, z, scale: e.echelle || 1, ttl: e.duree || 3 });
    if (!effet) return;
    enterArea(effet);
    if (objet && e.suit) effet.attachTo(objet, { x: e.x, y: e.y, z: e.z });
  } catch (error) { console.warn(`Ligne de temps, ${e.son || e.modele} refuse :`, String(error)); }
}
function allerScene(nom, etat, net) {
  const s = SCENES.get(plat(nom));
  if (!s) return false;
  const cible = typeof etat === "number" ? etat : s.etats.findIndex((e) => plat(e.nom) === plat(etat));
  if (!s.etats[cible] || stopped || !scenesPretes) return false;
  if (cible === s.courant && !s.minuterie) return true;
  clearInterval(s.minuterie); clearTimeout(s.retour); s.minuterie = s.retour = null;
  if (cible === 0 && s.etats[0].envers === false) net = true; // retour d'un coup, au choix
  const venant = s.courant;
  s.courant = cible;
  // Le retour au depart rejoue a l'envers la ligne de temps de l'etat qu'on quitte.
  const envers = !net && cible === 0 && !!s.etats[venant].ligne, quelle = envers ? venant : cible;
  const ligne = net ? null : s.etats[quelle].ligne || null, dansT = (debut, fin) => (envers ? [ligne.duree - fin, ligne.duree - debut] : [debut, fin]);
  const aVenir = []; // ce qui part a un instant de la ligne
  for (const v of s.vivants) {
    const l = ligne && v.pistes?.[quelle];
    if (!l) { allerVivant(s, v, cible, net ? 0 : ligne ? ligne.duree : s.etats[cible].duree, net); continue; }
    const [a, b] = dansT(l.debut, l.fin); aVenir.push({ t: a, f: () => allerVivant(s, v, cible, Math.max(0, b - a), false) });
  }
  if (ligne) for (const e of ligne.effets || []) aVenir.push({ t: envers ? ligne.duree - e.t : e.t, f: () => jouerEffet(s, e) });
  const bruit = ligne ? "" : s.etats[cible].son;
  if (bruit && !net) try { Audio.playSoundAt(bruit, s.centre.x, s.centre.y, s.centre.z, { range: 5000, duration: 30, ...(AREA ? { map: AREA } : {}) }); } catch (error) { console.warn(`Son refuse : ${bruit}`, String(error)); }
  const r = s.etats[cible], bouge = [];
  for (const g of s.groupes) {
    const but = g.poses[cible], vb = but[10], va = g.taille > 0.5 ? 1 : 0;
    const l = ligne && g.pistes?.[quelle];
    if (!l?.points?.length && g.actuel.every((v, i) => Math.abs(v - but[i]) < 1e-4) && g.taille === vb) continue;
    if (l) {
      const ici = { p: g.actuel.slice(), v: g.taille }, la = { p: but.slice(0, 10), v: vb }, [, fini] = dansT(l.debut, l.fin);
      bouge.push({ g, b: la.p, vb, courbe: envers ? Mouvement.piste(la, ici, l) : Mouvement.piste(ici, la, l), fin: fini }); continue;
    }
    if (!va && !vb) { poserGroupe(g, but.slice(0, 10), 0); continue; }
    bouge.push({ g, a: g.actuel.slice(), va, b: but.slice(0, 10), vb, style: net ? "net" : g.styles?.[cible] || r.style, retard: g.retards?.[cible] || 0 });
  }
  const debuts = Mouvement.departs(bouge.map((m) => (m.va ? m.a : m.b)), net || ligne ? 0 : r.etale, r.ordre);
  bouge.forEach((m, i) => { m.debut = debuts[i] + (net ? 0 : m.retard); });
  if (r.nuage && !net && !ligne) for (const m of bouge.filter((x) => x.va !== x.vb).slice(0, 12)) {
    const [x, y, z] = m.vb ? m.b : m.a;
    try { Fx.create(`${NAME}:nuage:${nuages++ % 60}`, NUAGE, { x, y, z, ttl: 3 }); } catch { /* effet refuse : la transition continue */ }
  }
  const depart = Date.now(), pas = Math.min(120, Math.max(33, bouge.length / 3)); // moins d'envois quand beaucoup d'objets bougent
  const avancer = () => {
    const t = (Date.now() - depart) / 1000;
    let reste = !!ligne && t < ligne.duree;
    for (const x of aVenir) if (!x.fait && (t >= x.t || !reste)) { x.fait = true; x.f(); }
    for (const m of bouge) {
      if (m.fini) continue;
      if (m.courbe) {
        m.fini = t >= m.fin;
        if (m.fini) { poserGroupe(m.g, m.b, m.vb); continue; }
        const e = Mouvement.surPiste(m.courbe, envers ? ligne.duree - t : t);
        poserGroupe(m.g, e.pose, e.taille); reste = true; continue;
      }
      const k = r.duree > 0 ? Math.min(1, Math.max(0, (t - m.debut) / r.duree)) : t >= m.debut ? 1 : 0;
      if (k > 0 || m.style !== "net") { const e = Mouvement.etape(m.a, m.va, m.b, m.vb, k, m.style, r.hauteur); poserGroupe(m.g, e.pose, e.taille); }
      m.fini = k >= 1 || (m.style === "net" && k > 0);
      if (m.fini) poserGroupe(m.g, m.b, m.vb); else reste = true;
    }
    if (reste) return;
    clearInterval(s.minuterie); s.minuterie = null;
    const apres = s.declencheur?.retour;
    if (s.declencheur?.type === "auto") s.retour = setTimeout(() => allerScene(nom, (cible + 1) % s.etats.length), Math.max(1, s.etats[cible].tenir || 60) * 1000);
    else if (s.declencheur?.type !== "heure" && cible !== 0 && apres > 0) s.retour = setTimeout(() => allerScene(nom, 0), apres * 1000);
  };
  s.minuterie = setInterval(avancer, pas);
  avancer();
  return true;
}

function sceneApi() {
  return {
    scenes: () => [...SCENES.values()].map((s) => ({ nom: s.nom, etats: s.etats.map((e) => e.nom), etat: s.etats[s.courant].nom })),
    scene: (nom) => { const s = SCENES.get(plat(nom)); return s ? s.etats[s.courant].nom : null; },
    setScene: (nom, etat, net) => allerScene(nom, etat, !!net),
  };
}

COMMANDS.scene = (player, args) => {
  const liste = () => player.sendChat([...SCENES.values()].map((s) => `${s.nom} : ${s.etats.map((e, i) => (i === s.courant ? `[${e.nom}]` : e.nom)).join(", ")}`).join(" / ") || "Aucune scene.");
  if (!args.length) return liste();
  const texte = plat(args.join(" ")), s = [...SCENES.values()].filter((x) => texte.startsWith(plat(x.nom))).sort((a, b) => b.nom.length - a.nom.length)[0];
  if (!s) return liste();
  const etat = texte.slice(plat(s.nom).length).trim();
  if (!allerScene(s.nom, etat || (s.courant + 1) % s.etats.length)) return player.sendChat(`/${NAME} scene ${s.nom} ${s.etats.map((e) => e.nom).join(" | ")}`);
  player.sendChat(`${s.nom} : ${s.etats[s.courant].nom}.`);
};

const cleZone = (s) => `${NAME}:scene:${s.id}`;
const HEURES = { horloge: null };
/** Selon l'heure du jeu : le deuxieme etat entre les deux heures choisies, le depart sinon. */
function selonHeure() {
  for (const s of SCENES.values()) {
    const d = s.declencheur;
    if (d?.type !== "heure" || s.minuterie) continue;
    const h = World.hour + World.minute / 60, dedans = d.de <= d.a ? h >= d.de && h < d.a : h >= d.de || h < d.a;
    if (dedans !== (s.courant === 1)) allerScene(s.nom, dedans ? 1 : 0);
  }
}
let attente = null;
/** Lit les scenes de map.json et les met en route, au demarrage comme apres un rechargement. */
function ouvrirScenes() {
  SCENES.clear(); scenesPretes = false;
  for (const scene of MAP.scenes || []) SCENES.set(plat(scene.nom), {
    ...scene, courant: 0, minuterie: null, retour: null, dedans: new Set(),
    groupes: scene.groupes.map((g) => ({ ...g, actuel: g.poses[0].slice(0, 10), taille: g.poses[0][10] })),
    vivants: (scene.vivants || []).map((v) => ({ ...v, handle: null, item: null, fondu: null })),
  });
  if (!SCENES.size) return;
  const premier = (MAP.objects || [])[0];
  if (premier && !ecrireRotation) etalonner(premier);
  for (const s of SCENES.values()) {
    const d = s.declencheur;
    if (d?.type === "zone") Zone.create(cleZone(s), { type: "sphere", center: { x: d.x, y: d.y, z: d.z }, radius: d.rayon }, { map: AREA });
    for (const v of s.vivants) allerVivant(s, v, 0, 0, true);
  }
  const debut = Date.now();
  attente = setInterval(() => {
    if (!stopped && live.size + errors.length < ALL.length && Date.now() - debut < 60000) return;
    clearInterval(attente); attente = null;
    scenesPretes = true;
    for (const s of SCENES.values()) {
      if (s.dedans.size) allerScene(s.nom, 1);
      if (s.declencheur?.type === "auto") s.retour = setTimeout(() => allerScene(s.nom, 1), Math.max(1, s.etats[0].tenir || 60) * 1000);
    }
    if ([...SCENES.values()].some((s) => s.declencheur?.type === "heure")) { selonHeure(); HEURES.horloge = setInterval(selonHeure, 5000); }
  }, 200);
  annoncerTouches();
}
function fermerScenes() {
  clearInterval(attente); clearInterval(HEURES.horloge); attente = HEURES.horloge = null;
  for (const s of SCENES.values()) {
    clearInterval(s.minuterie); clearTimeout(s.retour);
    for (const v of s.vivants) retirerVivant(v);
    if (s.declencheur?.type === "zone") Zone.destroy(cleZone(s));
  }
}
Events.on("zoneEntered", (zone, entity) => {
  const s = [...SCENES.values()].find((x) => cleZone(x) === zone.key);
  if (!s || !(entity instanceof Player)) return; // les objets de la scene entrent aussi dans la zone
  s.dedans.add(entity.id);
  if (s.dedans.size === 1) allerScene(s.nom, 1);
});
Events.on("zoneExited", (zone, entity, reason, entityId) => {
  const s = [...SCENES.values()].find((x) => cleZone(x) === zone.key);
  if (!s) return;
  if (!s.dedans.delete(entityId ?? entity?.id)) return;
  if (!s.dedans.size && !(s.declencheur.retour > 0)) allerScene(s.nom, 0);
});

// Touche F : le client montre l'invite, le serveur verifie que le joueur est vraiment la.
const touches = () => JSON.stringify([...[...SCENES.values()].filter((s) => s.declencheur?.type === "touche").map((s) => ({ nom: s.nom, texte: s.declencheur.texte, x: s.declencheur.x, y: s.declencheur.y, z: s.declencheur.z, rayon: s.declencheur.rayon })), ...(typeof invitesPortes === "function" ? invitesPortes() : [])]);
const abonnes = new Map(); // joueurs dont la page cliente est prete
function annoncerTouches() { const t = touches(); for (const player of abonnes.values()) try { player.emit(`${NAME}:touches`, t); } catch { /* il vient de partir */ } }
Events.onClient(`${NAME}:scenes`, (player) => { abonnes.set(player.id, player); player.emit(`${NAME}:touches`, touches()); if (typeof verrous !== "undefined" && verrous.length) player.emit(`${NAME}:verrous`, listeVerrous()); });
Events.on("playerDisconnected", (player) => abonnes.delete(player.id));
Events.onClient(`${NAME}:agir`, (player, nom) => {
  if (String(nom).startsWith("porte:")) { const p = PORTES.get(String(nom).slice(6)); if (p) actionnerPorte(player, p); return; }
  const s = SCENES.get(plat(nom)), d = s?.declencheur, p = player.position;
  if (d?.type !== "touche" || s.minuterie || !p || Math.hypot(p.x - d.x, p.y - d.y, p.z - d.z) > d.rayon + 150) return;
  allerScene(s.nom, (s.courant + 1) % s.etats.length);
});
