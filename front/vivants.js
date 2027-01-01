// Elements vivants : personnages, creatures, ennemis, lumieres, sons, effets, textes, zones. Ce qu'Arcane MP fait vivre sans modele pose.
import * as THREE from 'three';
import { mergeGeometries } from 'three/addons/utils/BufferGeometryUtils.js';
import { $, el, api, avis, essayer, nomDe, nombre, pluriel, versScene, versJeu, angles, quaternion, O } from './commun.js';
import * as M from './matieres.js';
import Mouvement from '../src/web/ressource/server/mouvement.js';
import { PERSONNES, BETES, ENNEMIS, LUEURS } from './catalogue.js';

export const GENRES = {
  personnage: { nom: 'Personnages', un: 'Personnage', kind: 'characters', modele: '~personnage', marche: true, liste: PERSONNES },
  creature: { nom: 'Créatures et animaux', un: 'Créature', kind: 'beasts', modele: '~creature', marche: true, liste: BETES },
  ennemi: { nom: 'Ennemis et alliés', un: 'Combattant', kind: 'npcs', modele: '~ennemi', marche: true, liste: ENNEMIS },
  lumiere: { nom: 'Lumières', un: 'Lumière', kind: 'lights', modele: '~lampe', haut: 2 },
  son: { nom: 'Sons', un: 'Son', kind: 'sounds', modele: '~son', haut: 1.2 },
  effet: { nom: 'Effets magiques', un: 'Effet', kind: 'effects', modele: '~effet', haut: 0.3 },
  autre: { nom: 'Textes, zones, murs invisibles' },
  texte: { un: 'Texte', kind: 'labels', modele: '~texte', haut: 2 },
  zone: { un: 'Zone', kind: 'zones', modele: '~zone-boite', taille: true },
  mur: { un: 'Mur invisible', kind: 'barriers', modele: '~mur', taille: true },
  point: { un: 'Point nommé', kind: 'points', modele: '~point' },
};
const AUTRES = [
  { id: 'texte', nom: 'Texte flottant', dit: 'Un panneau que les joueurs lisent en approchant' }, { id: 'zone-boite', nom: 'Zone carrée', dit: 'Dangereuse ou suivie par tes scripts' }, { id: 'zone-boule', nom: 'Zone ronde', dit: 'Dangereuse ou suivie par tes scripts' },
  { id: 'mur', nom: 'Mur invisible', dit: 'Bloque les joueurs, les sorts, ou les deux' }, { id: 'point', nom: 'Point nommé', dit: "Une destination pour la commande tp et tes scripts" },
];
const ALLURES = { walk: ['Marche', 150], jog: ['Trot', 350], sprint: ['Course', 600] }, BOUCLES = { pingpong: 'Aller-retour', loop: 'En boucle', once: 'Une fois' };
const DEBOUT = 90; // Arcane MP place un corps par son centre, 90 cm au-dessus du sol
const MAX_POINTS = 63; // 64 avec le depart

// ---------------------------------------------------------------- silhouettes

function assembler(...parts) {
  const l = parts.map(([g, couleur, p = [0, 0, 0], r = [0, 0, 0], s = [1, 1, 1]]) => {
    g.applyMatrix4(new THREE.Matrix4().compose(new THREE.Vector3(...p), new THREE.Quaternion().setFromEuler(new THREE.Euler(...r)), new THREE.Vector3(...s)));
    if (!g.index) g.setIndex([...Array(g.attributes.position.count).keys()]);
    const c = new THREE.Color(couleur).convertLinearToSRGB(), n = g.attributes.position.count, a = new Uint8Array(n * 4);
    for (let i = 0; i < n; i++) a.set([c.r * 255, c.g * 255, c.b * 255, 255], i * 4);
    g.setAttribute('color', new THREE.BufferAttribute(a, 4, true)); return g;
  });
  const g = mergeGeometries(l); g.computeBoundingBox(); g.computeBoundingSphere(); g.addGroup(0, g.index.count, 0);
  return { geo: g, sections: [{ i: 0, m: null, d: 0, n: g.index.count }], boite: g.boundingBox, infos: null, d: 0, dn: 1 };
}
const Q = Math.PI / 2, fleche = (c, x) => [new THREE.ConeGeometry(0.13, 0.34, 4), c, [x, 0.03, 0], [0, 0, -Q], [1, 1, 0.25]];
const homme = (c, clair) => assembler([new THREE.CylinderGeometry(0.17, 0.31, 1.32, 18), c, [0, 0.66, 0]], [new THREE.SphereGeometry(0.21, 18, 12), c, [0, 1.3, 0], [0, 0, 0], [0.85, 0.7, 1.05]], [new THREE.SphereGeometry(0.125, 18, 14), clair, [0, 1.6, 0]], [new THREE.ConeGeometry(0.035, 0.1, 8), clair, [0.14, 1.59, 0], [0, 0, -Q]], fleche(clair, 0.52));
const cadre = (c, e = 0.018) => { const l = []; for (const a of [-0.5, 0.5]) for (const b of [0, 1]) { l.push([new THREE.BoxGeometry(1 + e, e, e), c, [0, b, a]], [new THREE.BoxGeometry(e, e, 1 + e), c, [a, b, 0]]); } for (const a of [-0.5, 0.5]) for (const b of [-0.5, 0.5]) l.push([new THREE.BoxGeometry(e, 1 + e, e), c, [a, 0.5, b]]); return l; };
const FORMES = {
  '~personnage': () => homme(0x2f8f6b, 0xd9efe4), '~ennemi': () => homme(0xa63d2f, 0xf6d9d2),
  '~creature': () => assembler([new THREE.SphereGeometry(0.3, 18, 12), 0x8a6a34, [0, 0.42, 0], [0, 0, 0], [1.4, 0.8, 0.8]], [new THREE.SphereGeometry(0.17, 16, 12), 0xb08d50, [0.46, 0.66, 0]], fleche(0xf0e2c5, 0.8)),
  '~lampe': () => assembler([new THREE.SphereGeometry(0.1, 18, 14), 0xffe19a], ...[[1, 0, 0], [-1, 0, 0], [0, 1, 0], [0, -1, 0], [0, 0, 1], [0, 0, -1]].map((d) => [new THREE.BoxGeometry(0.02 + Math.abs(d[0]) * 0.1, 0.02 + Math.abs(d[1]) * 0.1, 0.02 + Math.abs(d[2]) * 0.1), 0xe0a526, d.map((v) => v * 0.2)])),
  '~projecteur': () => assembler([new THREE.CylinderGeometry(0.17, 0.07, 0.3, 20, 1, true), 0xe0a526, [0.05, 0, 0], [0, 0, -Q]], [new THREE.SphereGeometry(0.08, 14, 10), 0xffe19a, [0.05, 0, 0]], [new THREE.ConeGeometry(0.03, 0.16, 8), 0xe0a526, [0.34, 0, 0], [0, 0, -Q]]),
  '~son': () => assembler([new THREE.BoxGeometry(0.1, 0.14, 0.14), 0x3f7fb5, [-0.1, 0, 0]], [new THREE.CylinderGeometry(0.16, 0.06, 0.14, 16), 0x3f7fb5, [0.01, 0, 0], [0, 0, -Q]], ...[0.16, 0.24].map((r) => [new THREE.TorusGeometry(r, 0.012, 6, 14, Math.PI * 0.7), 0x9cc5e5, [0.08, 0, 0], [0, 0, -Math.PI * 0.35]])),
  '~effet': () => assembler([new THREE.OctahedronGeometry(0.14), 0x9a5fb0], [new THREE.TorusGeometry(0.22, 0.012, 6, 28), 0xd3b1df, [0, 0, 0], [Q, 0, 0]], [new THREE.TorusGeometry(0.22, 0.012, 6, 28), 0xd3b1df, [0, 0, 0], [0, 0.6, 0]]),
  '~texte': () => assembler([new THREE.BoxGeometry(0.03, 0.3, 0.9), 0xfbfaf6], [new THREE.BoxGeometry(0.035, 0.03, 0.6), 0x22302c, [0, 0.05, 0]], [new THREE.BoxGeometry(0.035, 0.03, 0.42), 0x22302c, [0, -0.05, 0]]),
  '~point': () => assembler([new THREE.SphereGeometry(0.14, 18, 12), 0x66737f, [0, 0.62, 0]], [new THREE.ConeGeometry(0.1, 0.5, 16), 0x66737f, [0, 0.27, 0], [Math.PI, 0, 0]], fleche(0xc9d1d6, 0.4)),
  '~zone-boite': () => assembler(...cadre(0x6b7a2f)),
  '~zone-boule': () => assembler(...[[0, 0, 0], [Q, 0, 0], [0, Q, 0]].map((r) => [new THREE.TorusGeometry(0.5, 0.008, 6, 48), 0x6b7a2f, [0, 0, 0], r])),
  '~mur': () => assembler([new THREE.BoxGeometry(1, 1, 1), 0xa63d2f, [0, 0.5, 0]]),
};
for (const g of Object.keys(FORMES)) { const f = FORMES[g]; let p; FORMES[g] = () => (p ??= Promise.resolve().then(() => { const r = f(); for (const a of ['uv']) r.geo.deleteAttribute(a); r.cle = g; return r; })); }
export const formeDe = (modele) => (FORMES[modele] ?? FORMES['~point'])();
const mur = new THREE.MeshBasicMaterial({ color: 0xa63d2f, transparent: true, opacity: 0.32, side: THREE.DoubleSide, depthWrite: false });
export const matiereDe = (modele) => (modele === '~mur' ? mur : M.neutre);

// ---------------------------------------------------------------- pour l'editeur

/** x : ce que l'editeur prete. */
export function creerVivants(x) {
  const { scene, camera, modifs, copie } = x, r1 = (v) => +v.toFixed(1);
  const groupe = new THREE.Group(); scene.add(groupe);
  const existe = (e) => e?.vif && !e.masque;
  const FACE = quaternion(0, -90, 0); // les modeles animes du jeu regardent vers Y, les personnages vers X
  const piece = (t, m) => ({ modele: m.modele, habits: '', g: 'vivants', t: Mouvement.composer(t, Mouvement.composer([0, 0, 0, ...FACE, 1, 1, 1], [...(m.t ?? [0, 0, 0]).slice(0, 3), 0, 0, 0, 1, 1, 1, 1])) });

  /** Modeles qui representent un element dans l'editeur. */
  const figures = new Map(), exactes = new Set(); // exactes : ceux dont le jeu a le corps entier
  async function modelesDe(genre, r) {
    if (r?.modele) return [{ modele: r.modele }];
    if (genre !== 'personnage' || !r?.corps) return [];
    if (!figures.has(r.id)) figures.set(r.id, api(`figure?id=${r.id}&corps=${r.corps}&tenue=${r.tenue}`).then((f) => { if (f.exact) exactes.add(r.id); return f.modeles.map((modele, i) => ({ modele, t: f.tete && i === f.modeles.length - 1 ? [...f.tete, 0, 0, 0, 1, 1, 1, 1] : undefined })); }, () => []));
    return figures.get(r.id);
  }
  /** Garde les modeles qui s'ouvrent vraiment : sinon la silhouette suffit. */
  async function lisibles(l) { const ok = await Promise.all(l.map((m) => x.forme(m.modele).then((f) => !!f.geo, () => false))); return l.filter((_, i) => ok[i]); }
  const silhouette = (genre, r) => (r.sorte === 'spot' ? '~projecteur' : r.id === 'zone-boule' ? '~zone-boule' : GENRES[genre].modele);
  async function apparence(e, genre, r) {
    const l = await lisibles(await modelesDe(genre, r));
    if (l.length) { e.modele = ''; e.pieces = l.map((m) => piece(e.t, m)); } else { e.modele = silhouette(genre, r); e.pieces = undefined; }
    if (genre === 'personnage') e.approche = !r.modele && !exactes.has(r.id);
    return e;
  }

  const DEFAUTS = {
    personnage: (r) => ({ ref: r.id, nom: '', trajet: null }),
    creature: (r) => ({ ref: r.id, nom: '', attitude: 'friendly', repos: 'wander', immobile: false, capturable: false, trajet: null }),
    ennemi: (r) => ({ ref: r.id, attitude: 'hostile', repos: 'native', immobile: false, vie: 0, retour: 0, trajet: null }),
    lumiere: (r) => ({ sorte: r.sorte, couleur: r.couleur, force: r.force, portee: r.portee, angle: r.angle ?? 50, ombres: false }),
    son: (r) => ({ ref: nomDe(r.id), portee: 2000 }),
    effet: (r) => ({ ref: r.id, portee: 10000 }),
    texte: () => ({ texte: 'Mon texte', taille: 22, portee: 3000 }),
    zone: (r) => ({ forme: r.id === 'zone-boule' ? 'boule' : 'boite', degats: 0 }),
    mur: () => ({ joueurs: true, sorts: false }),
    point: () => ({}),
  };
  const lisible = (nom) => nom.replace(/^VFX_NS_/i, '').replace(/^(Play|Stop)_/i, '').replace(/_/g, ' ').trim();
  const genreDe = (genre, r) => (genre === 'autre' ? r.id.split('-')[0] : genre);

  /** Pose un nouvel element devant la camera. */
  async function creer(genre, r, ou) {
    genre = genreDe(genre, r);
    const G = GENRES[genre], p = ou?.clone() ?? x.devant(); p.y += G.haut ?? 0;
    const lacet = Math.atan2(camera.position.z - p.z, camera.position.x - p.x) * 180 / Math.PI; // il regarde vers toi
    const taille = genre === 'mur' ? [0.2, 4, 3] : genre === 'zone' ? (r.id === 'zone-boule' ? [6, 6, 6] : [6, 6, 3]) : [1, 1, 1];
    const [X, Y, Z] = versJeu(p, new THREE.Quaternion(), new THREE.Vector3(1, 1, 1));
    const t = [X, Y, Z, ...(r.sorte === 'spot' ? quaternion(-90, 0, 0) : genre === 'zone' ? quaternion(0, 0, 0) : quaternion(0, lacet, 0)), ...taille];
    const e = { modele: silhouette(genre, r), habits: '', classe: G.un, nom: r.nom ?? lisible(nomDe(r.id)), n: '', g: 'vivants', t, collision: true, couche: 'Base', vif: { genre, ...DEFAUTS[genre](r) } };
    await apparence(e, genre, r);
    x.ajouter([e]);
  }
  /** Change ce qu'est un element, sans toucher a sa place, son trajet ni ses autres reglages. */
  async function changerPour(id, r) {
    const e = copie(x.fiche(id)); if (!e?.vif) return;
    const g = e.vif.genre;
    if (g === 'lumiere') Object.assign(e.vif, DEFAUTS.lumiere(r), { ombres: e.vif.ombres }); else e.vif.ref = DEFAUTS[g](r).ref;
    e.nom = r.nom ?? lisible(nomDe(r.id));
    await apparence(e, g, r); if (g === 'lumiere') e.modele = r.sorte === 'spot' ? '~projecteur' : '~lampe';
    x.modifier([id], () => modifs.set(id, e)); x.choisir([id]);
  }

  // ------------------------------------------------------------- onglet

  let changer = null, demande = 0;
  const bandeau = () => { const B = $('changervif'); B.textContent = ''; B.hidden = !changer; if (changer) B.append(el('span', { textContent: `Choisis ce que devient « ${x.fiche(changer)?.nom ?? '?'} ».` }), el('button', { className: 'fin', textContent: 'Annuler', onclick: () => { changer = null; bandeau(); } })); };
  const prendre = essayer(async (genre, r) => { if (changer) { const id = changer; changer = null; bandeau(); await changerPour(id, r); } else await creer(genre, r); $('c').focus(); });
  const lister = essayer(async () => {
    const genre = $('genrevif').value, L = $('vivants'), mots = $('qvif').value.toLowerCase().split(/\s+/).filter(Boolean), n = ++demande;
    const va = (r) => mots.every((m) => `${r.nom} ${r.id}`.toLowerCase().includes(m));
    if (genre === 'son' || genre === 'effet') {
      const r = await api(`recherche?genre=${genre === 'son' ? 'sons' : 'effets'}&q=` + encodeURIComponent($('qvif').value)); if (n !== demande) return;
      L.textContent = ''; L.className = 'liste';
      for (const c of r.modeles) L.append(el('button', { className: 'ligne', title: c, onclick: () => prendre(genre, { id: c }) }, el('span', { textContent: lisible(nomDe(c)) }), el('small', { textContent: c.split('/').at(-2) })));
      $('nvif').textContent = `${pluriel(r.total, genre)}${r.total > r.modeles.length ? `, les ${r.modeles.length} premiers sont montrés` : ''}. ${genre === 'son' ? "Les noms sont ceux du jeu : on ne peut pas encore les écouter ici." : 'Le jeu les anime ; ici, un repère montre où ils sont.'}`;
      return;
    }
    L.textContent = ''; L.className = 'liste';
    if (genre === 'lumiere' || genre === 'autre') {
      for (const r of (genre === 'autre' ? AUTRES : LUEURS).filter(va)) { const p = el('i', { className: 'pt' }); p.style.background = r.couleur ?? 'var(--doux)'; L.append(el('button', { className: 'ligne', onclick: () => prendre(genre, r) }, p, el('span', { textContent: r.nom }), el('small', { textContent: r.dit ? '' : `${r.force} cd, ${r.portee / 100} m` }))); if (r.dit) L.append(el('p', { className: 'petit', style: 'padding:0 8px 6px 26px', textContent: r.dit })); }
      $('nvif').textContent = genre === 'autre' ? 'Clique pour en poser un devant toi.' : 'Clique pour en poser une devant toi. Elle éclaire tout de suite dans la vue.'; return;
    }
    let total = 0;
    for (const [titre, l] of Object.entries(GENRES[genre].liste)) {
      const vus = l.filter(va); if (!vus.length) continue; total += vus.length;
      const G = el('div', { className: 'cases plat' }); L.append(el('div', { className: 'groupe', textContent: titre }), G);
      x.grille(G, vus.map((r) => ({ cle: r.id, titre: r.nom, dessiner: async (c, encore) => { const m = await modelesDe(genre, r); const secours = { modele: GENRES[genre].modele, tourne: -Q }; if (encore()) await x.visionneuse.vignetteGroupe(m.length ? m : [secours], c, encore, genre === 'personnage' || /^Boss|Rookwood/.test(r.id) ? 'buste' : '', secours); } })), (id) => prendre(genre, vus.find((r) => r.id === id)), L);
    }
    $('nvif').textContent = `${nombre(total)} au choix. Clique pour en placer un devant toi.`;
  });
  function debuterChangement(id) {
    const g = x.fiche(id).vif.genre; changer = id;
    document.querySelector('[data-p=vivants]').click(); $('genrevif').value = g; $('qvif').value = ''; bandeau(); lister();
  }
  let pause; $('qvif').oninput = () => { clearTimeout(pause); pause = setTimeout(lister, 200); };
  $('genrevif').append(...Object.entries(GENRES).filter(([, g]) => g.nom).map(([k, g]) => el('option', { value: k, textContent: g.nom })));
  $('genrevif').onchange = () => { changer = null; bandeau(); $('qvif').value = ''; lister(); };

  // ------------------------------------------------------------- fiche dans le panneau de droite

  function inspecteur(D, e) {
    const v = e.vif, G = GENRES[v.genre], ecrire = (k, val) => x.editer((f) => { f.vif[k] = val; });
    const boite = (titre, c) => el('label', {}, el('span', { textContent: titre }), c);
    const texte = (titre, k, o = {}) => { const c = el('input', { value: v[k] ?? '', maxLength: 60, ...o }); c.onchange = () => ecrire(k, c.value.trim()); return boite(titre, c); };
    const nb = (titre, k, min, max, pas = 1, f = 1) => { const c = el('input', { type: 'number', min, max, step: pas, value: +(v[k] / f).toFixed(3) }); c.onchange = () => { const n = parseFloat(c.value); if (Number.isFinite(n)) ecrire(k, Math.min(max, Math.max(min, n)) * f); }; return boite(titre, c); };
    const choix = (titre, k, l) => { const c = el('select', {}, ...Object.entries(l).map(([a, b]) => el('option', { value: a, textContent: b, selected: a === v[k] }))); c.onchange = () => ecrire(k, c.value); return boite(titre, c); };
    const coche = (titre, k) => { const c = el('input', { type: 'checkbox', checked: !!v[k] }); c.onchange = () => ecrire(k, c.checked); return el('label', { className: 'c' }, c, el('span', { textContent: titre })); };
    const g2 = (...l) => el('div', { className: 'g2' }, ...l), dit = (t) => el('p', { className: 'petit', textContent: t }), F = el('fieldset', {}, el('legend', { textContent: G.un }));
    const nom = el('input', { value: e.nom, maxLength: 60 }); nom.onchange = () => x.editer((f) => { f.nom = nom.value.trim() || G.un; });
    F.append(boite('Nom dans ta carte', nom));
    if (v.ref) F.append(el('div', { className: 'rang' }, el('button', { textContent: `Changer de ${G.un.toLowerCase()}…`, onclick: () => debuterChangement(e.id) })));
    if (v.genre === 'personnage' && e.approche) F.append(dit('Aperçu approché : en jeu, Arcane MP lui donne sa vraie tenue et sa vraie coiffure.'));
    if (v.genre === 'personnage') F.append(texte('Nom affiché au-dessus de sa tête', 'nom', { placeholder: 'aucun' }));
    if (v.genre === 'creature') F.append(texte('Nom affiché au-dessus de sa tête', 'nom', { placeholder: 'aucun' }), g2(choix('Caractère', 'attitude', { friendly: 'Apprivoisée', hostile: 'Sauvage' }), choix('Sans trajet', 'repos', { wander: 'Se promène', native: 'Se repose', stand: 'Reste sur place' })), coche('Totalement immobile', 'immobile'), coche('Les joueurs peuvent la capturer', 'capturable'));
    if (v.genre === 'ennemi') F.append(g2(choix('Camp', 'attitude', { hostile: 'Ennemi', friendly: 'Allié' }), choix('Sans trajet', 'repos', { native: 'Comme dans le jeu', wander: 'Se promène', stand: 'Monte la garde' }), nb('Vie (0 = du jeu)', 'vie', 0, 1e7, 50), nb('Revient après (s, 0 = non)', 'retour', 0, 86400)), coche('Immobile et ne combat pas', 'immobile'));
    if (v.genre === 'lumiere') {
      const avant = v.couleur, c = el('input', { type: 'color', value: avant }); c.oninput = () => { modifs.get(e.id).vif.couleur = c.value; x.lampes(); }; c.onchange = () => { modifs.get(e.id).vif.couleur = avant; ecrire('couleur', c.value); }; // un seul pas a annuler
      F.append(g2(boite('Couleur', c), nb('Force (1 bougie, 60 réverbère)', 'force', 0, 100000, 1), nb('Portée (m)', 'portee', 0.5, 1000, 0.5, 100), v.sorte === 'spot' ? nb('Ouverture (degrés)', 'angle', 2, 160) : ''), coche('Projette des ombres (plus lourd en jeu)', 'ombres'));
    }
    if (v.genre === 'son') F.append(nb('On l’entend jusqu’à (m)', 'portee', 1, 1000, 1, 100), dit(`Événement du jeu : ${v.ref}. S'il tourne en boucle dans le jeu, il tourne en boucle ici ; sinon il se joue quand un joueur arrive.`));
    if (v.genre === 'effet') F.append(nb('Visible jusqu’à (m)', 'portee', 5, 1500, 5, 100), dit(v.ref));
    if (v.genre === 'texte') { const c = el('textarea', { value: v.texte, rows: 3, maxLength: 240 }); c.onchange = () => ecrire('texte', c.value.trim() || 'Mon texte'); F.append(boite('Texte', c), g2(nb('Taille', 'taille', 8, 120), nb('Lisible jusqu’à (m)', 'portee', 1, 300, 1, 100))); }
    if (v.genre === 'zone') F.append(nb('Dégâts par seconde (0 = sans danger)', 'degats', 0, 10000, 1), dit('Règle sa taille avec l’outil Taille ou les cases au-dessus, en mètres. Tes scripts reçoivent zoneEntered et zoneExited avec son nom.'));
    if (v.genre === 'mur') F.append(coche('Bloque les joueurs et personnages', 'joueurs'), coche('Bloque les sorts', 'sorts'), dit('Règle sa taille avec l’outil Taille, en mètres. Invisible en jeu.'));
    D.append(F);
    if (G.marche && !v.immobile) D.append(trajetFiche(e));
  }

  // ------------------------------------------------------------- trajets

  let trace = null; // { id, saisi, avant } : on dessine un trajet a la souris
  const longueur = (e) => suite(e).reduce((a, s) => a + (s.a ? Math.hypot(...s.b.map((v, i) => v - s.a[i])) : 0), 0);
  function trajetFiche(e) {
    const t = e.vif.trajet, n = t?.points.length ?? 0, F = el('fieldset', {}, el('legend', { textContent: 'Trajet' })), b = (texte, f, o = {}) => el('button', { textContent: texte, onclick: f, ...o });
    const ici = trace?.id === e.id, regler = (k, v) => x.editer((f) => { f.vif.trajet[k] = v; });
    F.append(el('p', { className: 'petit', textContent: ici ? 'Clique au sol pour ajouter un point, glisse un point pour le déplacer. Entrée pour finir.' : n ? `${pluriel(n, 'point')}, ${(longueur(e) / 100).toFixed(0)} m, environ ${suite(e).reduce((a, s) => a + s.d, 0).toFixed(0)} s le tour.` : 'Il reste sur place. Trace un trajet pour le faire marcher.' }));
    F.append(el('div', { className: 'rang' }, b(ici ? 'Terminer' : n ? 'Modifier à la souris' : 'Tracer à la souris', () => (ici ? finir() : tracer(e.id)), { className: ici ? 'fort' : '' }), n ? b('Retirer le dernier', () => retirerPoint(e.id)) : '', n ? b('Effacer', () => { finir(); x.editer((f) => { f.vif.trajet = null; }); }) : '', n ? b(anime ? 'Arrêter' : 'Voir marcher', () => animer(anime ? null : [e.id])) : ''));
    if (n) {
      const liste = (titre, k, l) => { const c = el('select', {}, ...l.map(([a, d]) => el('option', { value: a, textContent: d, selected: t[k] === a }))); c.onchange = () => regler(k, c.value); return el('label', {}, el('span', { textContent: titre }), c); };
      const p = el('input', { type: 'number', min: 0, max: 3600, step: 0.5, value: t.pause }); p.onchange = () => regler('pause', Math.min(3600, Math.max(0, +p.value || 0)));
      F.append(el('div', { className: 'g2' }, liste('Parcours', 'boucle', Object.entries(BOUCLES)), liste('Allure', 'allure', Object.entries(ALLURES).map(([a, d]) => [a, d[0]])), el('label', {}, el('span', { textContent: 'Pause à chaque point (s)' }), p)));
    }
    return F;
  }
  function tracer(id) { animer(null); trace = { id }; x.poignee(false); avis('Clique au sol pour ajouter des points. Entrée ou Échap pour finir.'); x.rafraichirFiche(); dessiner(); }
  function finir() {
    if (!trace) return false;
    const id = trace.id; trace = null; x.poignee(true);
    x.rafraichirFiche(); dessiner(); return !!id;
  }
  const relatif = (e, p) => { const g = versJeu(p, new THREE.Quaternion(), new THREE.Vector3(1, 1, 1)); return [0, 1, 2].map((i) => r1(g[i] - e.t[i])); };
  function ajouterPoint(p) {
    const e = copie(modifs.get(trace.id)); if (!e) return finir();
    e.vif.trajet ??= { points: [], boucle: 'pingpong', allure: 'walk', pause: 0 };
    if (e.vif.trajet.points.length >= MAX_POINTS) { avis(`Un trajet a ${MAX_POINTS} points au plus.`, true); return; }
    e.vif.trajet.points.push(relatif(e, p)); x.modifier([e.id], () => modifs.set(e.id, e));
  }
  function retirerPoint(id = trace?.id) {
    const e = copie(modifs.get(id)); if (!e?.vif.trajet) return;
    e.vif.trajet.points.pop(); if (!e.vif.trajet.points.length) e.vif.trajet = null;
    x.modifier([id], () => modifs.set(id, e));
  }
  const absolus = (e) => [[0, 0, 0], ...(e.vif.trajet?.points ?? [])].map((p) => p.map((v, i) => v + e.t[i]));
  const enScene = (p) => new THREE.Vector3((p[0] - O.x) / 100, (p[2] - O.z) / 100, (p[1] - O.y) / 100);
  /** Point du trajet sous la souris, -1 sinon. */
  function prise(px, py, w, h) {
    const e = trace && modifs.get(trace.id); if (!e) return -1;
    let mieux = -1, d0 = 12; const v = new THREE.Vector3();
    absolus(e).forEach((p, i) => { if (!i) return; v.copy(enScene(p)); v.y += 0.12; v.project(camera); if (v.z > 1) return; const d = Math.hypot((v.x + 1) / 2 * w - px, (1 - v.y) / 2 * h - py); if (d < d0) { d0 = d; mieux = i - 1; } });
    return mieux;
  }
  function saisir(i) { trace.saisi = i; trace.avant = copie(modifs.get(trace.id)); }
  function glisser(p) { const e = modifs.get(trace.id); if (p && e) { e.vif.trajet.points[trace.saisi] = relatif(e, p); dessiner(); } }
  function lacher() { const { id, avant } = trace; trace.saisi = undefined; x.valider([[id, avant]]); }

  function lignes(points, couleur, opacite, dessus) { const g = new THREE.BufferGeometry(); g.setAttribute('position', new THREE.Float32BufferAttribute(points, 3)); const o = new THREE.LineSegments(g, new THREE.LineBasicMaterial({ color: couleur, transparent: true, opacity: opacite, depthTest: !dessus, fog: false })); o.frustumCulled = false; o.raycast = () => {}; o.renderOrder = 4; return o; }
  let pastille;
  function points(l, couleur, taille) {
    if (!pastille) { const c = document.createElement('canvas'); c.width = c.height = 32; const g = c.getContext('2d'); g.beginPath(); g.arc(16, 16, 13, 0, 7); g.fillStyle = '#fff'; g.fill(); pastille = new THREE.CanvasTexture(c); }
    const g = new THREE.BufferGeometry(); g.setAttribute('position', new THREE.Float32BufferAttribute(l, 3));
    const o = new THREE.Points(g, new THREE.PointsMaterial({ map: pastille, color: couleur, size: taille * Math.min(devicePixelRatio, 1.5), sizeAttenuation: false, transparent: true, depthTest: false, depthWrite: false, fog: false })); o.frustumCulled = false; o.raycast = () => {}; o.renderOrder = 6; return o;
  }
  /** Trajets de tous, et portee de ce qui est choisi. */
  function dessiner() {
    for (const o of groupe.children) { o.geometry.dispose(); o.material.dispose(); }
    groupe.clear();
    if (!x.visible()) return;
    const choisis = new Set(x.choix());
    for (const e of modifs.values()) {
      if (!existe(e)) continue;
      const ici = choisis.has(e.id);
      if (e.vif.trajet?.points.length) {
        const l = absolus(e).map((p) => { const v = enScene(p); v.y += 0.12; return v; }), s = [];
        for (let i = 1; i < l.length; i++) s.push(...l[i - 1].toArray(), ...l[i].toArray());
        if (e.vif.trajet.boucle === 'loop') s.push(...l.at(-1).toArray(), ...l[0].toArray());
        groupe.add(lignes(s, ici ? 0x0fbf9f : 0x3d6fd1, ici ? 1 : 0.7, ici));
        if (ici) groupe.add(points(l.slice(1).flatMap((v) => v.toArray()), trace?.id === e.id ? 0xffb020 : 0x0fbf9f, trace?.id === e.id ? 16 : 10));
      }
      if (ici && ['lumiere', 'son'].includes(e.vif.genre)) {
        const c = versScene(e.t)[0], R = e.vif.portee / 100, s = [];
        for (const axe of [0, 1, 2]) for (let i = 0; i < 48; i++) for (const k of [i, i + 1]) { const a = k * Math.PI / 24, u = Math.cos(a) * R, w = Math.sin(a) * R; s.push(c.x + [u, 0, u][axe], c.y + [w, u, 0][axe], c.z + [0, w, w][axe]); }
        groupe.add(lignes(s, e.vif.genre === 'son' ? 0x3f7fb5 : 0xe0a526, 0.55));
      }
    }
    x.actif(300);
  }

  // ------------------------------------------------------------- apercu de la marche

  /** Etapes d'un tour complet, en secondes : { a, b, d } pour marcher, { p, d } pour attendre. */
  function suite(e) {
    const t = e.vif.trajet; if (!t?.points.length) return [];
    let l = absolus(e); if (t.boucle === 'loop') l = [...l, l[0]]; else if (t.boucle === 'pingpong') l = [...l, ...l.slice(0, -1).reverse()];
    const v = ALLURES[t.allure][1], s = [];
    for (let i = 1; i < l.length; i++) { const d = Math.hypot(...l[i].map((c, k) => c - l[i - 1][k])); if (d > 1) s.push({ a: l[i - 1], b: l[i], d: d / v }); if (t.pause) s.push({ p: l[i], d: t.pause }); }
    if (t.boucle === 'once') s.push({ p: l.at(-1), d: 2 });
    return s;
  }
  let anime = null; // Map id -> { etapes, total, yaw }
  function animer(ids) {
    if (anime) { const l = [...anime.keys()]; anime = null; for (const id of l) x.synchroniser(id); x.reposer(); x.rafraichirFiche(); }
    $('marcher').textContent = 'Faire marcher tout le monde';
    if (!ids) return;
    const l = (ids === 'tous' ? [...modifs.keys()] : ids).filter((id) => existe(modifs.get(id)) && modifs.get(id).vif.trajet?.points.length);
    if (!l.length) { avis("Personne n'a de trajet pour le moment."); return; }
    x.choisir([]); finir();
    anime = new Map(l.map((id) => { const e = copie(modifs.get(id)), etapes = suite(e); return [id, { e, etapes, total: etapes.reduce((a, s) => a + s.d, 0), rel: (e.pieces ?? []).map((p) => Mouvement.relatif(e.t, p.t)), cap: angles(e.t)[1] }]; }));
    anime.t0 = performance.now(); $('marcher').textContent = 'Arrêter la marche'; x.rafraichirFiche();
  }
  $('marcher').onclick = () => animer(anime ? null : 'tous');
  function pas(maintenant) {
    if (!anime) return;
    for (const [id, a] of anime) {
      if (!modifs.has(id) || !a.total) continue;
      let t = ((maintenant - anime.t0) / 1000) % a.total, i = 0;
      while (i < a.etapes.length - 1 && t > a.etapes[i].d) t -= a.etapes[i++].d;
      const s = a.etapes[i], k = Math.min(1, t / s.d), p = s.a ? s.a.map((v, j) => v + (s.b[j] - v) * k) : s.p;
      if (s.a && Math.hypot(s.b[0] - s.a[0], s.b[1] - s.a[1]) > 1) { const but = Math.atan2(s.b[1] - s.a[1], s.b[0] - s.a[0]) * 180 / Math.PI, ecart = ((but - a.cap + 540) % 360) - 180; a.cap += ecart * Math.min(1, 0.15); }
      const pose = [...p, ...quaternion(0, a.cap, 0), ...a.e.t.slice(7)];
      x.placer(id, (m) => (m < 0 ? pose : Mouvement.composer(pose, a.rel[m])));
    }
    x.actif(200);
  }

  // ------------------------------------------------------------- lumieres de la vue, et export

  const eclats = new Map(); // reglage passager d'une lumiere pendant l'apercu d'une transition
  /** Lampes posees dans l'editeur, pour l'eclairage de la vue. */
  function lampes() {
    const l = [];
    for (const [id, e] of modifs) {
      if (e.vif?.genre !== 'lumiere') continue;
      const p = eclats.get(id); if (e.masque && !p) continue;
      const v = p ?? { t: e.t, ...e.vif }, [pos, q] = versScene(v.t);
      if (v.force > 0) l.push({ p: pos, couleur: v.couleur, force: v.force, portee: v.portee / 100, dir: v.sorte === 'spot' ? new THREE.Vector3(1, 0, 0).applyQuaternion(q) : null, angle: v.angle });
    }
    return l;
  }
  function eclat(id, a, b, k, t) {
    const v = b ?? a, c = new THREE.Color(a?.couleur ?? v.couleur).lerp(new THREE.Color(b?.couleur ?? v.couleur), k), n = (o, cle) => (o ? o[cle] : cle === 'force' ? 0 : v[cle]);
    eclats.set(id, { ...v, t, couleur: '#' + c.getHexString(), force: n(a, 'force') * (1 - k) + n(b, 'force') * k, portee: n(a, 'portee') * (1 - k) + n(b, 'portee') * k });
  }

  const pos = (e, h = 0) => ({ x: r1(e.t[0]), y: r1(e.t[1]), z: r1(e.t[2] + h) });
  /** L'element au format de la ressource Arcane MP. */
  function element(e) {
    const v = e.vif, G = GENRES[v.genre], [pitch, yaw, roll] = angles(e.t).map((a) => +a.toFixed(2)), s = e.t.slice(7).map(Math.abs), base = { name: e.nom, layer: e.couche || 'Base', position: pos(e) };
    const trajet = v.trajet?.points.length && !v.immobile ? { path: { loop: v.trajet.boucle, gait: v.trajet.allure, points: absolus(e).map((p) => ({ x: r1(p[0]), y: r1(p[1]), z: r1(p[2] + DEBOUT), ...(v.trajet.pause ? { wait: v.trajet.pause } : {}) })) } } : {};
    const corps = { ...base, position: pos(e, DEBOUT), gameId: v.ref, yaw, scale: +s[0].toFixed(3) };
    const boite = () => ({ type: 'box', center: pos(e, s[2] * 50), size: { x: r1(s[0] * 100), y: r1(s[1] * 100), z: r1(s[2] * 100) }, yaw });
    const item = {
      personnage: () => ({ ...corps, label: v.nom, ...trajet }),
      creature: () => ({ ...corps, label: v.nom, disposition: v.attitude, idle: v.repos, frozen: v.immobile, capturable: v.capturable, ...trajet }),
      ennemi: () => ({ ...corps, disposition: v.attitude, idle: v.repos, frozen: v.immobile, health: v.vie, respawn: v.retour, ...trajet }),
      lumiere: () => ({ ...base, kind: v.sorte, rotation: { pitch, yaw, roll }, options: { color: v.couleur, intensity: v.force, radius: v.portee, shadows: v.ombres, drawDistance: Math.max(4000, v.portee * 4), streamRange: Math.min(100000, Math.max(10000, v.portee * 5)), ...(v.sorte === 'spot' ? { outerCone: v.angle / 2, innerCone: +(v.angle * 0.35).toFixed(1) } : {}) } }),
      son: () => ({ ...base, sound: v.ref, range: v.portee }),
      effet: () => ({ ...base, model: v.ref, rotation: { pitch, yaw, roll }, scale: +s[0].toFixed(3), range: v.portee }),
      texte: () => ({ ...base, text: v.texte, options: { fontSize: v.taille, drawDistance: v.portee, style: 'box' } }),
      zone: () => ({ ...base, shape: v.forme === 'boule' ? { type: 'sphere', center: pos(e), radius: r1(Math.max(...s) * 50) } : boite(), ...(v.degats > 0 ? { hazard: { damagePerSecond: v.degats } } : {}) }),
      mur: () => { const blocks = [v.joueurs && 'characters', v.sorts && 'spells'].filter(Boolean); if (!blocks.length) throw new Error(`« ${e.nom} » ne bloque rien : coche au moins une case dans sa fiche.`); return { ...base, shape: boite(), blocks }; },
      point: () => ({ ...base, position: pos(e, DEBOUT), yaw }),
    }[v.genre]();
    return { kind: G.kind, item };
  }

  return { creer, lister, inspecteur, dessiner, tracer, finir, ajouterPoint, retirerPoint, prise, saisir, glisser, lacher, animer, pas, lampes, eclat, eclats, element, debuterChangement, get trace() { return trace; }, get anime() { return !!anime; } };
}
