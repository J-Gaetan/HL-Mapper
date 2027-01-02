import * as THREE from 'three';
import { TransformControls } from 'three/addons/controls/TransformControls.js';
import { acceleratedRaycast, computeBoundsTree, disposeBoundsTree } from 'three-mesh-bvh';
import { creerVoyant } from './voyant.js';
import { $, el, api, avis, essayer, chercheur, apprendreMots, lire, retenir, deballer, lireHabits, ecrireHabits, materiauxDe, matiereDuMorceau, nomDe, foisDe, avecFois, nombre, pluriel, O, versScene, versJeu, matrice, depuisMatrice, angles, quaternion } from './commun.js';
import * as M from './matieres.js';
import { imagesDuSol, matiereSol, matieresSol, menageSol, preparerSol } from './sol.js';
import { abandonner, annoncer, demander, enAttente, plusTard, quandActif } from './flux.js';
import { creerMonde } from './monde.js';
import Mouvement from '../src/web/ressource/server/mouvement.js';
import { creerScenes } from './scenes.js';
import { creerReperes } from './reperes.js';
import { creerVisionneuse } from './visionneuse.js';
import { creerFichiers } from './fichiers.js';
import { creerVue } from './vue.js';
import { creerVivants, formeDe, matiereDe } from './vivants.js';
import { creerKits } from './kits.js';
import { creerImportes, estAMoi } from './importes.js';
import { creerContour } from './contour.js';
import { creerHitbox, estMur } from './hitbox.js';
import { creerPortes } from './portes.js';
import { bIcone, creerMenus, garnir, ouvrirMenu } from './menus.js';

THREE.BufferGeometry.prototype.computeBoundsTree = computeBoundsTree;
// L'arbre qui accelere les clics ne se construit que pour les modeles reellement vises.
const sphere = new THREE.Sphere(), M4 = new THREE.Matrix4(), I4 = new THREE.Matrix4();
THREE.Mesh.prototype.raycast = function (r, l) {
  const g = this.geometry;
  if (!g.boundsTree && g.index && g.boundingSphere) {
    let touche = false;
    if (this.isInstancedMesh) { for (let i = 0; i < this.count && !touche; i++) { this.getMatrixAt(i, I4); touche = r.ray.intersectsSphere(sphere.copy(g.boundingSphere).applyMatrix4(M4.multiplyMatrices(this.matrixWorld, I4))); } } else touche = r.ray.intersectsSphere(sphere.copy(g.boundingSphere).applyMatrix4(this.matrixWorld));
    if (!touche) return;
    g.computeBoundsTree({ indirect: true });
  }
  acceleratedRaycast.call(this, r, l);
};
THREE.BufferGeometry.prototype.disposeBoundsTree = disposeBoundsTree;

// ---------------------------------------------------------------- scene

const rendu = new THREE.WebGLRenderer({ canvas: $('c'), antialias: true, logarithmicDepthBuffer: true, powerPreference: 'high-performance' });
rendu.setPixelRatio(Math.min(devicePixelRatio, 1.5));
M.preparer(rendu);
const scene = new THREE.Scene();
scene.background = new THREE.Color(0xb9ccd7);
scene.fog = new THREE.Fog(0xb9ccd7, 700, 8000);
const camera = new THREE.PerspectiveCamera(60, 1, 0.1, 15000);
camera.rotation.order = 'YXZ';
const soleil = new THREE.DirectionalLight(0xfff1da, 2.4);
soleil.position.set(60, 100, 35);
const ciel = new THREE.HemisphereLight(0xe8f1f5, 0x7d7361, 1.9);
scene.add(ciel, soleil);
const contour = creerContour(rendu, camera);

// ---------------------------------------------------------------- formes

const formes = new Map(); // cle -> promesse de { geo, sections, boite, infos, d, dn }, la plus recente a la fin
const details = new Map(); // modele -> nombre de niveaux de detail
function charger(cle, demande, sol) {
  let p = formes.get(cle);
  if (p) { formes.delete(cle); formes.set(cle, p); return p; }
  p = demander(demande).then((o) => convertir(o, cle, sol));
  p.then((f) => { p.f = f; }, () => { if (formes.get(cle) === p) formes.delete(cle); });
  formes.set(cle, p);
  return p;
}
/** d : 0 le plus fin, 2 le plus leger. */
const forme = (chemin, d = 0) => { if (chemin[0] === '~') return formeDe(chemin); d = Math.min(d, (details.get(chemin) ?? 9) - 1); return charger(`${d}|${chemin}`, `m${d}|${chemin}`).then((f) => { details.set(chemin, f.dn); return f; }); };
const formeUnique = (u) => charger('u|' + u.id, 'u|' + u.id, u.g === 'terrain');
const formeCollision = (chemin) => charger('x|' + chemin, 'x|' + chemin);

function convertir(octets, cle, sol) {
  const [j, debut] = deballer(octets);
  if (!j.sommets) return { geo: null, sections: [], boite: new THREE.Box3(), infos: j.infos, d: 0, dn: 1 };
  let o = debut;
  const prendre = (T, n) => { const a = new T(octets, o, n); o += Math.ceil(a.byteLength / 4) * 4; return a; };
  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.BufferAttribute(prendre(Float32Array, j.sommets * 3), 3));
  geo.setAttribute('normal', new THREE.BufferAttribute(prendre(Int8Array, j.sommets * 4), 4, true));
  if (j.uv) geo.setAttribute('uv', new THREE.BufferAttribute(prendre(Float32Array, j.sommets * 2), 2));
  if (j.peints) geo.setAttribute('peinture', new THREE.BufferAttribute(prendre(Uint8Array, j.sommets * 4), 4, true));
  geo.setIndex(new THREE.BufferAttribute(prendre(j.petits ? Uint16Array : Uint32Array, j.indices), 1));
  j.sections.forEach((s, i) => geo.addGroup(s.d, s.n, i));
  geo.boundingBox = new THREE.Box3(new THREE.Vector3(...j.boite[0]), new THREE.Vector3(...j.boite[1]));
  geo.boundingSphere = geo.boundingBox.getBoundingSphere(new THREE.Sphere());
  return { geo, sections: j.sections, boite: geo.boundingBox, infos: j.infos, d: j.d, dn: j.dn, cle, sol, peint: !!j.peints };
}
/** Une couleur simple par materiau, pour l'affichage sans texture. Calculee seulement si on en a besoin. */
function colorier(f) {
  if (!f?.geo || f.geo.attributes.color) return;
  const { geo, sections } = f, indices = geo.index.array, couleurs = new Uint8Array(geo.attributes.position.count * 4);
  for (const s of sections) {
    const c = f.sol ? new THREE.Color(0x8d9a6b) : M.teinte(`${nomDe(s.m || '')} ${nomDe(f.cle)}`), [r, v, b] = [c.r * 255, c.g * 255, c.b * 255];
    for (let k = s.d; k < s.d + s.n; k++) { const x = indices[k] * 4; couleurs[x] = r; couleurs[x + 1] = v; couleurs[x + 2] = b; couleurs[x + 3] = 255; }
  }
  geo.setAttribute('color', new THREE.BufferAttribute(couleurs, 4, true));
}

// ---------------------------------------------------------------- affichage : chaque famille se montre ou se cache

const FAMILLES = [
  ['objets', 'Bâtiments et objets', true], ['vegetation', 'Végétation', true], ['roches', 'Rochers', true], ['terrain', 'Terrain', true],
  ['courbes', 'Chemins, clôtures, câbles', true], ['eau', 'Eau', true], ['decals', 'Taches et marques au sol', true], ['vivants', 'Tes personnages, lumières, sons…', true], ['aides', 'Aides invisibles en jeu', false],
];
const CALQUES = [['monde', 'Carte complète au loin', true], ['collisions', 'Hitbox : tout ce qui bloque (YBN)', false], ['limites', 'Limites des niveaux (IMAP)', false], ['fil', 'Fil de fer', false]];
const VUES = {
  'Solides + textures': { rendu: 'textures', solides: true, collisions: false, limites: false, fil: false },
  'Solides seuls': { rendu: 'couleurs', solides: true, collisions: false, limites: false, fil: false },
  'Hitbox seules': { solides: false, collisions: true, limites: false, fil: false },
  'Solides + hitbox': { solides: true, collisions: true, limites: false },
};
const voir = Object.fromEntries([...FAMILLES, ...CALQUES].map(([k, , v]) => [k, v]));
voir.solides = true;
try { const v = JSON.parse(lire('atelier-affichage', '{}')); for (const k in v) if (typeof voir[k] === 'boolean') voir[k] = v[k]; if (v.rendu) $('rendu').value = v.rendu; } catch { /* preferences illisibles */ }
const caches = new Set(); // niveaux masques
let isole = null; // { nom, chemins } : on ne montre que ces niveaux
const niveaux = new Map(); // chemin -> { chemin, nom, lieu, role }
const niveauVisible = (c) => !c || (isole ? isole.chemins.has(c) : !caches.has(c)); // sans niveau : un ajout, qu'on voit toujours
const familleVisible = (g, c) => voir[g] !== false && niveauVisible(c);

/** Choisit les materiaux d'un lot d'instances selon le rendu demande. */
function habiller(im) {
  const u = im.userData, r = $('rendu').value;
  if (u.g === 'aides') { im.material = M.aide; return; }
  if (u.modele?.[0] === '~') { im.material = matiereDe(u.modele); return; }
  u.incomplet = false;
  im.material = u.sections.map((s) => {
    const chemin = matiereDuMorceau(u.f, s, u.habits), fond = M.decrite(chemin)?.fond;
    if (M.inconnu(chemin)) { u.incomplet = true; annoncer([chemin.split('#')[0]]); }
    if (fond === 'rien') return M.vide;
    if (fond === 'decal') return voir.decals && r === 'textures' ? M.texturee(chemin) : M.vide;
    if (r === 'niveaux') return M.matiereNiveau(u.n);
    if (u.g === 'terrain') return r === 'textures' && u.sol ? solDe(im, s.m) : M.neutre;
    if (r === 'textures') return M.texturee(chemin);
    return fond === 'transparent' ? M.verre : M.neutre;
  });
  if (im.material.includes(M.neutre)) colorier(u.f);
}
/** Le sol et ses vraies textures. L'image que le jeu a peinte pour sa copie lointaine en donne la couleur d'ensemble, quand elle arrive. */
function solDe(im, morceau) {
  const u = im.userData, g = im.geometry; if (!morceau.startsWith('~sol|')) return M.neutre;
  if (u.peint === undefined && carte === 'Overland') {
    u.peint = null; const c = g.boundingSphere.center.clone().applyMatrix4(im.matrix), ox = O.x, oy = O.y;
    monde.solPeint(ox + c.x * 100, oy + c.z * 100).then((s) => {
      if (!s || !im.parent) return;
      const p = g.attributes.position, uv = new Float32Array(p.count * 2), v = new THREE.Vector3();
      for (let i = 0; i < p.count; i++) { v.fromBufferAttribute(p, i).applyMatrix4(im.matrix); const X = ox + v.x * 100, Y = oy + v.z * 100; uv[i * 2] = s.u[0] * X + s.u[1] * Y + s.u[2]; uv[i * 2 + 1] = s.v[0] * X + s.v[1] * Y + s.v[2]; }
      g.setAttribute('uv', new THREE.BufferAttribute(uv, 2)); u.peint = s.matiere; habiller(im); actif(300);
    }).catch(() => {});
  }
  return matiereSol(morceau, u.peint, u.peint ? M.descriptions.get(u.peint)?.couleur : null);
}
M.quandDecrit(() => plusTard(() => { monde.completer(); for (const im of tousLots()) if (im.userData.incomplet) habiller(im); }));
function* tousLots() { for (const l of lots) yield* l.groupe.children; for (const p of poses.values()) if (p.im) yield p.im; }
function montrer(im) { im.visible = voir.solides && !im.userData.petit && familleVisible(im.userData.g, im.userData.n); jumeler(im); }

/** Les collisions partagent les positions du modele : deplacer l'un deplace l'autre. */
function jumeler(im) {
  const u = im.userData, veut = voir.collisions && u.b && niveauVisible(u.n) && im.geometry;
  if (u.jumeau) { u.jumeau.visible = !!veut; return; }
  if (!veut || u.attend) return;
  u.attend = true;
  (u.modele ? formeCollision(u.modele) : Promise.resolve({ geo: im.geometry, infos: { genre: 'precise' } })).then((f) => {
    if (!f.geo || !im.parent) return;
    const mat = f.infos.genre === 'simple' ? M.collisionSimple : M.collisionPrecise;
    const j = im.isInstancedMesh ? new THREE.InstancedMesh(f.geo, mat, im.count) : new THREE.Mesh(f.geo, mat);
    if (im.isInstancedMesh) { j.instanceMatrix.array = null; j.instanceMatrix = im.instanceMatrix; j.frustumCulled = false; } else j.applyMatrix4(im.matrix);
    j.raycast = () => {}; u.jumeau = j; j.visible = voir.collisions && niveauVisible(u.n);
    calqueCollisions.add(j);
  }).catch(() => {}).finally(() => { u.attend = false; });
}
function jeter(im) { const j = im.userData.jumeau; if (j) { calqueCollisions.remove(j); im.userData.jumeau = null; } if (im.isInstancedMesh) im.dispose(); }
const calqueCollisions = new THREE.Group(), calqueLimites = new THREE.Group(); scene.add(calqueCollisions, calqueLimites);

function appliquerAffichage(rhabiller) {
  for (const im of tousLots()) { if (rhabiller) habiller(im); montrer(im); }
  for (const m of [M.collisionSimple, M.collisionPrecise]) { m.opacity = voir.solides ? 0.45 : 1; m.transparent = voir.solides; m.needsUpdate = true; }
  M.mettreEnFil(voir.fil); for (const m of matieresSol()) m.wireframe = voir.fil;
  regard2.eclairer();
  limites(); reperes.dessiner(); hitbox.dessiner(voir.collisions); $('hitbox').classList.toggle('actif', voir.collisions); $('hitbox').setAttribute('aria-pressed', voir.collisions); if (rhabiller) monde.rhabiller(); monde.suivre(lots, lointainVisible());
  retenir('atelier-affichage', JSON.stringify({ ...voir, rendu: $('rendu').value }));
  $('isole').style.display = isole ? 'flex' : 'none'; if (isole) $('isole').firstChild.textContent = `Affiché seul : ${isole.nom}`;
}
function basculer(k, v = !voir[k]) { voir[k] = v; if (cochees[k]) cochees[k].checked = v; appliquerAffichage(k === 'decals'); if (!v) nettoyerChoix(); }
function montrerHitbox() { basculer('collisions'); avis(voir.collisions ? 'Hitbox : orange et rouge, les collisions des objets ; violet, les murs invisibles du jeu. Clique dessus pour les masquer.' : 'Hitbox cachées.'); }
function limites() {
  for (const o of calqueLimites.children) { o.geometry?.dispose(); o.material?.map?.dispose(); o.material?.dispose(); }
  calqueLimites.clear();
  if (!voir.limites) return;
  const boites = new Map(), b = new THREE.Box3();
  for (const e of index.values()) for (const r of e.refs) { const n = r.im.userData.n; if (!niveauVisible(n) || !r.im.geometry.boundingBox) continue; if (!boites.has(n)) boites.set(n, new THREE.Box3()); boites.get(n).union(b.copy(r.im.geometry.boundingBox).applyMatrix4(r.mat)); }
  for (const [n, boite] of boites) {
    const c = M.couleurNiveau(n), h = new THREE.Box3Helper(boite, c), t = etiquette(niveaux.get(n)?.nom ?? n, c);
    boite.getCenter(t.position); t.position.y = boite.max.y + 1; calqueLimites.add(h, t);
  }
}
function etiquette(texte, couleur) {
  const c = document.createElement('canvas'), g = c.getContext('2d'), police = '600 26px "Segoe UI", sans-serif';
  g.font = police; c.width = Math.ceil(g.measureText(texte).width) + 24; c.height = 40;
  g.fillStyle = '#' + new THREE.Color(couleur).getHexString(); g.fillRect(0, 0, c.width, 40); g.fillStyle = '#fff'; g.font = police; g.textBaseline = 'middle'; g.fillText(texte, 12, 21);
  const map = new THREE.CanvasTexture(c); map.colorSpace = THREE.SRGBColorSpace;
  const s = new THREE.Sprite(new THREE.SpriteMaterial({ map, depthTest: false, fog: false, sizeAttenuation: false })); s.scale.set(c.width / 900, 40 / 900, 1); s.raycast = () => {};
  return s;
}

// ---------------------------------------------------------------- carte complete, au loin

const monde = creerMonde({ scene, camera, forme, actif: (ms) => actif(ms) });
const lointainVisible = () => voir.monde !== false && !isole && carte === 'Overland' && voir.solides;

// ---------------------------------------------------------------- zones chargees

const lots = [];
const index = new Map(); // cle -> { refs, info, n, g }
const LOIN = new THREE.Matrix4().makeScale(1e-6, 1e-6, 1e-6).setPosition(0, -1e5, 0);
const complets = new Set(); // niveaux entierement charges
let enCours = false, carte = 'Overland', dernier = null, generation = 0;

function instancier(f, liste, u) {
  const im = new THREE.InstancedMesh(f.geo, M.vide, liste.length);
  im.matrixAutoUpdate = false;
  im.userData = { ...u, sections: f.sections, f, d: f.d };
  return im;
}

// ---------------------------------------------------------------- detail selon la distance, comme les LOD du jeu

const FINESSE = [1, 0.45, 0.2]; // reglage « Détail des modèles »
/** 0 a 2 selon la place qu'un objet prend a l'ecran. */
function detailVoulu(rayon, distance, actuel = 9) {
  const r = (rayon / Math.max(0.3, distance - rayon)) * FINESSE[+$('detail').value || 0], marge = (d) => (actuel <= d ? 0.75 : 1); // on ne redescend qu'avec un peu de recul
  return r > 0.045 * marge(0) ? 0 : r > 0.014 * marge(1) ? 1 : 2;
}
const plusGrand = (m) => { const e = m.elements; return Math.sqrt(Math.max(e[0] ** 2 + e[1] ** 2 + e[2] ** 2, e[4] ** 2 + e[5] ** 2 + e[6] ** 2, e[8] ** 2 + e[9] ** 2 + e[10] ** 2)); };
const dernierPoint = new THREE.Vector3(1e9, 0, 0);
function affiner(force) {
  if (!force && camera.position.distanceTo(dernierPoint) < 1.5) return;
  dernierPoint.copy(camera.position);
  if (reperes.visibles.size) reperes.dessiner();
  regard2.allumer(); monde.suivre(lots, lointainVisible());
  const { x, y, z } = camera.position, l = [];
  for (const lot of lots) for (const im of lot.groupe.children) {
    const u = im.userData;
    if (!u.modele || !im.isInstancedMesh) continue;
    const a = im.instanceMatrix.array, c = u.f.geo.boundingSphere, r = c.radius * u.echelle;
    let mieux = 1e12; for (let i = 12; i < a.length; i += 16) { const d = (a[i] - x) ** 2 + (a[i + 1] - y) ** 2 + (a[i + 2] - z) ** 2; if (d < mieux) mieux = d; }
    const loin = Math.sqrt(mieux), petit = r < (loin - r) * (u.petit ? 0.0032 : 0.0026); // moins de quatre pixels : inutile de le dessiner
    if (petit !== !!u.petit) { u.petit = petit; montrer(im); actif(200); }
    if (u.f.dn < 2) continue;
    const d = Math.min(detailVoulu(r + c.center.length() * u.echelle * 0.5, loin, u.d), u.f.dn - 1);
    if (d !== (u.vers ?? u.d)) { u.vers = d; l.push([loin, im, d]); }
  }
  for (const [, im, d] of l.sort((p, q) => p[0] - q[0])) {
    const u = im.userData;
    if (d === u.d) { u.vers = undefined; continue; }
    forme(u.modele, d).then((f) => {
      if (!im.parent || u.vers !== d) return;
      u.vers = undefined; u.f = f; u.d = f.d; u.sections = f.sections; im.geometry = f.geo; habiller(im);
      if (u.cles.some((c) => choisis.has(c))) souligner();
    }).catch(() => { u.vers = undefined; });
  }
}

/** demande : { x, y, rayon } autour d'un point, ou { niveaux } entiers. */
async function lireZone(demande, aller) {
  if (enCours) return;
  enCours = true;
  const gen = generation;
  $('charge').style.display = 'block'; $('charge').textContent = 'Lecture de la zone';
  try {
    const z = await api('zone', { ...demande, carte });
    if (gen !== generation) return;
    annoncer(z.habits.flatMap((h) => materiauxDe(lireHabits(h))));
    if (aller) {
      const h = z.objets.filter((o) => o.m >= 0 && o.g !== 'aides').map((o) => o.t[2]).sort((a, b) => a - b);
      O.set(demande.x, demande.y, h.length ? h[h.length >> 1] : z.uniques[0]?.t[2] ?? 0);
      camera.position.set(-28, 22, -28); camera.lookAt(0, 0, 0);
      toutReposer();
    }
    if (!demande.niveaux) dernier = { x: demande.x, y: demande.y };
    const chemins = z.niveaux.map((n) => n.chemin);
    for (const n of z.niveaux) if (!niveaux.has(n.chemin)) { niveaux.set(n.chemin, n); if (n.role === 'saisons') caches.add(n.chemin); }
    const lot = { reperes: z.reperes.map((r) => ({ ...r, n: chemins[r.n] })), x: demande.x ?? dernier.x, y: demande.y ?? dernier.y, rayon: demande.rayon ?? 0, groupe: new THREE.Group(), cles: new Set(), uniques: [], chemins };
    lots.push(lot); scene.add(lot.groupe);
    if (lointainVisible()) essayer(monde.ouvrir)().then(() => monde.suivre(enCours ? lots.filter((l) => l !== lot) : lots, lointainVisible()));

    const parLot = new Map(), neufs = new Set();
    for (const o of [...z.objets, ...z.decor]) if (!index.has(o.c)) { neufs.add(o.c); lot.cles.add(o.c); index.set(o.c, { refs: [], info: null, n: chemins[o.n], g: o.g }); }
    const ranger = (o, morceau) => {
      if (o.m < 0) return;
      const u = { modele: z.modeles[o.m], habit: o.h < 0 ? '' : z.habits[o.h], g: o.g, n: chemins[o.n], b: o.b, forme: o.f ?? undefined }, k = `${o.m}|${o.h}|${o.g}|${o.n}|${o.b}|${o.f ?? ''}`;
      if (!parLot.has(k)) parLot.set(k, { u, liste: [] });
      parLot.get(k).liste.push([o, morceau]);
    };
    for (const o of z.objets) if (neufs.has(o.c)) { index.get(o.c).info = { c: o.c, k: o.k, modele: o.m < 0 ? '' : z.modeles[o.m], habits: o.h < 0 ? '' : z.habits[o.h], b: o.b, t: o.t }; ranger(o, -1); }
    for (const o of z.decor) if (neufs.has(o.c)) {
      const e = index.get(o.c); e.info ??= { c: o.c, k: o.k, modele: '', habits: '', b: true, t: o.t };
      e.info.pieces ??= []; e.info.pieces.push({ modele: z.modeles[o.m], habits: o.h < 0 ? '' : z.habits[o.h], g: o.g, t: o.t });
      if (e.g === 'aides' && o.g !== 'aides') e.g = o.g;
      ranger(o, e.info.pieces.length - 1);
    }
    const presents = new Set(lots.flatMap((l) => l.uniques));
    const uniques = z.uniques.filter((u) => !presents.has(u.id));
    lot.uniques = uniques.map((u) => u.id);

    let faits = 0, rates = 0, illisibles = 0; const total = parLot.size + uniques.length;
    lot.groupe.matrixAutoUpdate = false;
    const encore = () => gen === generation && lots.includes(lot);
    const suivi = () => { if (++faits % 10 === 0 || faits === total) $('charge').textContent = `Modèles ${faits} / ${total}`; };
    const echec = (e) => { if (!e.abandon) { rates++; if (e.message !== 'illisible') illisibles++; } };
    // Le plus proche d'abord, et chacun avec le detail qui se voit de la.
    const { x: cx, y: cy, z: cz } = camera.position, w = new THREE.Vector3(), taches = [];
    for (const { u, liste } of parLot.values()) {
      const mats = liste.map(([o]) => matrice(o.t));
      let loin = 1e12, echelle = 0; for (const m of mats) { const e = m.elements; loin = Math.min(loin, (e[12] - cx) ** 2 + (e[13] - cy) ** 2 + (e[14] - cz) ** 2); echelle = Math.max(echelle, plusGrand(m)); }
      loin = Math.sqrt(loin);
      taches.push([loin, async () => {
        const f = u.forme ? await formeUnique({ id: u.forme, g: 'courbes' }) : await forme(u.modele, detailVoulu(2 * echelle, loin));
        if (!encore() || !f.geo) return;
        const im = instancier(f, liste, { ...u, habits: lireHabits(u.habit), cles: liste.map(([o]) => o.c), echelle });
        liste.forEach(([o, morceau], i) => { im.setMatrixAt(i, modifs.has(o.c) ? LOIN : mats[i]); index.get(o.c)?.refs.push({ im, i, mat: mats[i], morceau }); });
        im.computeBoundingSphere();
        if (im.boundingSphere.radius > 1e4) { for (let i = 0; i < mats.length; i++) im.setMatrixAt(i, mats[i]); im.computeBoundingSphere(); liste.forEach(([o], i) => { if (modifs.has(o.c)) im.setMatrixAt(i, LOIN); }); } // un objet deplace ne doit pas fausser l'emprise
        lot.groupe.add(im); habiller(im); montrer(im);
      }]);
    }
    for (const u of uniques) taches.push([u.g === 'terrain' ? 0 : w.setFromMatrixPosition(matrice(u.t)).distanceTo(camera.position), async () => {
      const f = await formeUnique(u);
      if (!encore() || !f.geo) return;
      const q = new THREE.Mesh(f.geo, M.vide); q.applyMatrix4(matrice(u.t)); q.updateMatrix(); q.matrixAutoUpdate = false;
      q.userData = { sol: true, id: u.id, nom: u.nom, t: u.t, g: u.g, n: chemins[u.n], b: true, sections: f.sections, f, habits: new Map() };
      lot.groupe.add(q); q.updateMatrixWorld(true); habiller(q); montrer(q);
    }]);
    reperes.dessiner(); hitbox.dessiner(voir.collisions);
    await Promise.all(taches.sort((a, b) => a[0] - b[0]).map(([, f]) => f().catch(echec).finally(suivi)));
    if (demande.niveaux && encore()) for (const c of chemins) complets.add(c);
    if (rates) avis(`${rates} modèles sur ${total} n'ont pas pu être lus (détails dans journal.txt).`, rates > total / 4);
    if (!total && aller) avis('Rien de visible à cet endroit.', true);
  } finally {
    enCours = false; $('charge').style.display = 'none'; compter(); listerNiveaux(); if (voir.limites) limites();
    menage(); affiner(true);
  }
}

function oublier(lot) {
  scene.remove(lot.groupe);
  for (const im of lot.groupe.children) jeter(im);
  for (const c of lot.cles) index.delete(c);
  if (!lots.length) { reperes.dessiner(); hitbox.dessiner(voir.collisions); }
  for (const c of lot.chemins) complets.delete(c);
  lots.splice(lots.indexOf(lot), 1);
}
/** Rend la memoire des modeles et textures que plus rien n'affiche, les plus anciens d'abord : revenir sur ses pas reste immediat. */
function menage(places = 4000, textures) {
  const geos = new Set(), mats = new Set();
  for (const im of monde.images()) { geos.add(im.geometry); for (const m of [im.material].flat()) mats.add(m); }
  for (const im of tousLots()) { geos.add(im.geometry); if (im.userData.jumeau) geos.add(im.userData.jumeau.geometry); for (const m of [im.material].flat()) mats.add(m); }
  for (const [k, p] of formes) { if (formes.size <= places) break; if (p.f && !geos.has(p.f.geo)) { if (p.f.geo) { p.f.geo.boundsTree = null; p.f.geo.dispose(); } formes.delete(k); } }
  menageSol(mats); M.menage(mats, textures, imagesDuSol());
}
const attendre = async () => { while (enCours) await new Promise((r) => setTimeout(r, 60)); };
const aller = essayer(async (x, y, c, garderVue) => {
  generation++; abandonner(); await attendre(); // ce qui restait a charger ailleurs ne sert plus
  choisir([]);
  while (lots.length) oublier(lots[0]);
  niveaux.clear(); caches.clear(); complets.clear(); if (!garderVue) isole = null;
  if (c) { carte = c; $('carte').value = c; }
  const vue = garderVue && { p: camera.position.clone(), r: camera.rotation.clone(), o: O.clone() };
  await lireZone({ x, y, rayon: +$('rayon').value }, true);
  if (vue) { camera.position.set(vue.p.x + (vue.o.x - O.x) / 100, vue.p.y + (vue.o.z - O.z) / 100, vue.p.z + (vue.o.y - O.y) / 100); camera.rotation.copy(vue.r); }
  if (!isole) retenir('atelier-lieu', [Math.round(x), Math.round(y), carte].join());
  appliquerAffichage(); dessinerPlan();
});
const surPlace = () => { if (dernier) { const [x, y] = versJeu(camera.position, camera.quaternion, camera.scale); return aller(x, y, null, true); } return null; };
/** Charge en entier des niveaux dont on n'a vu qu'une partie. */
async function completer(chemins) {
  const manque = chemins.filter((c) => !complets.has(c));
  if (!manque.length) return;
  await attendre();
  const n = lieux.filter((l) => manque.includes(l.chemin)).reduce((a, l) => a + l.n, 0);
  if (n > 25000 && !await confirmer(`Cet ensemble compte ${nombre(n)} objets : le charger peut prendre une minute et beaucoup de mémoire.`, 'Charger quand même')) throw new Error('Chargement abandonné.');
  await lireZone({ niveaux: manque });
}
const compter = () => { let n = 0; for (const e of index.values()) if (e.info?.modele || e.info?.pieces) n++; $('nb').textContent = `${nombre(n)} objets chargés`; };

// ---------------------------------------------------------------- modifications

const modifs = new Map(); // id -> { id, cle, modele, habits, classe, nom, n, t, t0, pieces, masque, collision, couche }
let choix = [];
const passe = [], futur = [];
let projet = null, aGarder;

const copie = (e) => (e ? { ...e, ...(e.vif ? { vif: structuredClone(e.vif) } : {}), ...(e.porte ? { porte: { ...e.porte } } : {}), ...(e.plus ? { plus: { ...e.plus } } : {}), ...(e.verrou ? { verrou: { ...e.verrou } } : {}), t: [...e.t], t0: e.t0 && [...e.t0], pieces: e.pieces?.map((p) => ({ ...p, t: [...p.t] })) } : null);
const bouge = (a, b) => a.some((v, i) => Math.abs(v - b[i]) > (i < 3 ? 0.05 : 1e-5));
const change = (e) => !e.cle || e.masque || (e.habits0 !== undefined && e.habits !== e.habits0) || !e.collision || bouge(e.t, e.t0) || !!e.pieces?.some((p) => (p.t0 && bouge(p.t, p.t0)) || (p.habits0 !== undefined && (p.habits || '') !== p.habits0)) || !!e.partiel || !!e.verrou;
function fiche(id) {
  return modifs.get(id) ?? natif(id);
}
/** L'objet tel que le jeu le place, sans aucun changement. */
function natif(id) {
  const o = index.get(id), i = o?.info;
  if (!i) return null;
  return { id, cle: id, modele: i.modele, habits: i.habits, classe: i.k, nom: i.modele ? nomDe(i.modele) : i.pieces ? `${i.k.replace(/_C$/, '')} (${nomDe(i.pieces[0].modele)})` : i.k, n: o.n, g: o.g, t: [...i.t], t0: [...i.t], pieces: i.pieces?.map((p) => ({ ...p, t: [...p.t], t0: [...p.t] })), masque: false, collision: true, couche: 'Base', habits0: i.habits };
}
function* morceauxDe(e) {
  if (e.modele) yield { ou: e, modele: e.modele, habits: e.habits || '', g: e.g || 'objets', morceau: -1 };
  if (e.pieces) for (let i = 0; i < e.pieces.length; i++) { const p = e.pieces[i]; yield { ou: p, modele: p.modele, habits: p.habits || '', g: p.g || 'objets', morceau: i }; }
}
function instances(id, montrer) {
  for (const r of index.get(id)?.refs ?? []) { r.im.setMatrixAt(r.i, montrer ? r.mat : LOIN); r.im.instanceMatrix.needsUpdate = true; }
}

// Les objets modifies ou ajoutes sont dessines par lots, comme ceux du jeu : on peut en deplacer des milliers.
const poses = new Map(); // modele+niveau -> { u, elements: Map(id#morceau -> { id, ou }), im }
const posesDe = new Map(); // id -> [cle de lot, cle d'element]
const sales = new Set();
function retirer(id) { for (const [k, x] of posesDe.get(id) ?? []) { const p = poses.get(k); if (p) { p.elements.delete(x); sales.add(k); } } posesDe.delete(id); }
function poser(id) {
  retirer(id);
  const e = modifs.get(id);
  if (!e || e.masque) return;
  const l = [];
  for (const m of morceauxDe(e)) {
    const n = e.n ?? '', k = `${m.modele}|${m.habits}|${m.g}|${n}|${e.collision}`, x = `${id}#${m.morceau}`;
    if (!poses.has(k)) poses.set(k, { u: { modele: m.modele, habits: lireHabits(m.habits), g: m.g, n, b: e.collision && !e.vif }, elements: new Map(), im: null });
    poses.get(k).elements.set(x, { id, ou: m.ou }); l.push([k, x]); sales.add(k);
  }
  posesDe.set(id, l);
}
function toutReposer() { for (const p of poses.values()) if (p.im) { scene.remove(p.im); jeter(p.im); } poses.clear(); posesDe.clear(); for (const id of modifs.keys()) poser(id); }
function reposer() {
  const attentes = [];
  for (const k of sales) {
    sales.delete(k);
    const p = poses.get(k);
    if (!p) continue;
    if (!p.elements.size) { if (p.im) { scene.remove(p.im); jeter(p.im); } poses.delete(k); continue; }
    attentes.push(forme(p.u.modele).then(async (f) => {
      annoncer(materiauxDe(p.u.habits));
      if (poses.get(k) !== p || !p.elements.size) return;
      if (p.im) { scene.remove(p.im); jeter(p.im); }
      const liste = [...p.elements.values()], im = instancier(f, liste, { ...p.u, cles: liste.map((x) => x.id) });
      liste.forEach((x, i) => { x.i = i; im.setMatrixAt(i, x.force ?? matrice(x.ou.t)); });
      im.frustumCulled = false; im.updateMatrixWorld(true); p.im = im; scene.add(im); habiller(im); montrer(im);
      if (liste.some((x) => choisis.has(x.id))) souligner();
    }).catch((x) => avis(`${nomDe(p.u.modele)} : ${x.message}`, true)));
  }
  return Promise.all(attentes);
}
/** Place les morceaux d'un objet sans toucher a sa fiche, pour l'apercu d'une transition. */
function placer(id, f) {
  actif(300);
  for (const [k, x] of posesDe.get(id) ?? []) {
    const p = poses.get(k), e = p?.elements.get(x);
    if (!e) continue;
    e.force = matrice(f(+x.slice(x.lastIndexOf('#') + 1)));
    if (p.im && e.i !== undefined && e.i < p.im.count) { p.im.setMatrixAt(e.i, e.force); p.im.instanceMatrix.needsUpdate = true; }
  }
}

function synchroniser(id) {
  const e = modifs.get(id);
  if (e && e.cle && !change(e)) modifs.delete(id);
  instances(id, !modifs.has(id));
  poser(id);
}
function modifier(ids, f) {
  sc.arreter(); viv.animer(null);
  const avant = ids.map((id) => [id, copie(modifs.get(id))]);
  f();
  valider(avant);
}
function valider(avant) {
  for (const [id] of avant) synchroniser(id);
  const ids = avant.map(([id]) => id), photo = sc.courant && sc.photo(ids); // dans une scene, on retient aussi sa ligne de temps
  sc.noter(ids);
  historique(photo ? { photo: [photo, sc.photo(ids)] } : { avant, apres: avant.map(([id]) => [id, copie(modifs.get(id))]) });
  rafraichir();
}
function historique(pas) {
  passe.push(pas);
  if (passe.length > 200) passe.shift();
  futur.length = 0;
}
function rejouer(de, vers, cote) {
  const p = de.pop();
  if (!p) return;
  viv.animer(null); vers.push(p);
  if (p.photo) { sc.remettre(p.photo[cote === 'avant' ? 0 : 1]); rafraichir(); return; }
  if (sc.courant) sc.montrer(null, null); // fait hors de toute scene : on en sort
  for (const [id, e] of p[cote]) { if (e) modifs.set(id, copie(e)); else modifs.delete(id); synchroniser(id); }
  sc.noter(p[cote].map(([id]) => id));
  choisir(choix.filter((id) => fiche(id) && !modifs.get(id)?.masque));
  rafraichir();
}
const annuler = () => rejouer(passe, futur, 'avant'), refaire = () => rejouer(futur, passe, 'apres');

function rafraichir(sansGarder) {
  reposer();
  $('annuler').disabled = !passe.length; $('refaire').disabled = !futur.length;
  souligner(); inspecteur(); listeModifs(); viv.dessiner(); regard2.allumer(); if (voir.collisions) hitbox.dessiner(true);
  if (!sansGarder) aEnregistrer();
}
// Tout est garde, meme sans nom : tant que la carte n'en a pas, elle vit dans le brouillon.
const BROUILLON = 'brouillon', titreDe = (nom) => (nom === BROUILLON ? 'Brouillon' : nom);
let marque = null; // etat de la carte sur le disque : l'application ouvre les memes
let aRanger = false, repris = null; // repris : nom du brouillon qui devient un projet
function aEnregistrer() {
  if (!projet) nommer(BROUILLON);
  $('etatprojet').textContent = `${titreDe(projet)} : à enregistrer`;
  clearTimeout(aGarder); aGarder = setTimeout(garder, 1200);
}
const garder = essayer(async () => {
  clearTimeout(aGarder); aGarder = null;
  if (!projet) nommer(BROUILLON);
  const nom = projet, archiver = aRanger, depuis = repris; aRanger = false; repris = null;
  const r = await api('projet', { format: 3, nom, ...(marque?.nom === nom ? { marque: marque.m } : {}), carte, lieu: dernier, modifs: [...sc.base.values()], scenes: sc.ecrire(), ...(archiver ? { archiver } : {}), ...(depuis ? { depuis } : {}) });
  if (r.conflit) { if (projet === nom) { await relire(); avis("Cette carte a changé dans l'application entre-temps : elle est rechargée. Ta version d'ici est dans Fichier > Versions précédentes.", true); } return; }
  marque = { nom, m: r.marque };
  if (projet === nom && !aGarder) $('etatprojet').textContent = nom === BROUILLON ? 'Brouillon enregistré tout seul' : `${nom} : enregistré`;
});
addEventListener('visibilitychange', () => { if (document.hidden && aGarder) garder(); });
addEventListener('beforeunload', (e) => { if (aGarder) { garder(); e.preventDefault(); } }); // le temps d'enregistrer avant de fermer

// ---------------------------------------------------------------- selection

const pivot = new THREE.Object3D(); scene.add(pivot);
const poignee = new TransformControls(camera, $('c')); poignee.setSize(0.9); scene.add(poignee.getHelper());
poignee.getHelper().traverse((o) => { const c = o.material?.color, v = { ff0000: 0xe5574c, '00ff00': 0x5293ee, '0000ff': 0x62b25c }[c?.getHexString()]; if (v) c.set(v); }); // en jeu, c'est Z qui monte : le bleu est vertical
const lueur = new THREE.Group(); lueur.matrixAutoUpdate = false; contour.objets.add(lueur);
let choisis = new Set(), mode = 'translate', depart = null;

/** Toutes les copies affichees d'un objet : { geo, mat }. */
function* affichees(id) {
  if (modifs.has(id)) { for (const [k, x] of posesDe.get(id) ?? []) { const p = poses.get(k), e = p?.elements.get(x); if (p?.im && e) yield { geo: p.im.geometry, mat: matrice(e.ou.t), u: p.im.userData }; } return; }
  for (const r of index.get(id)?.refs ?? []) yield { geo: r.im.geometry, mat: r.mat, u: r.im.userData };
}
function souligner() {
  for (const m of lueur.children) m.dispose();
  lueur.clear(); lueur.matrix.identity(); lueur.matrixWorldNeedsUpdate = true;
  const par = new Map();
  for (const id of choix) for (const a of affichees(id)) if (familleVisible(a.u.g, a.u.n)) { if (!par.has(a.geo)) par.set(a.geo, []); par.get(a.geo).push(a.mat); }
  for (const [geo, l] of par) { const s = new THREE.InstancedMesh(geo, contour.blanc, l.length); l.forEach((m, i) => s.setMatrixAt(i, m)); s.raycast = () => {}; s.frustumCulled = false; lueur.add(s); }
}
function boiteDe(ids) {
  const b = new THREE.Box3(), c = new THREE.Box3();
  for (const id of ids) for (const a of affichees(id)) if (a.geo.boundingBox) b.union(c.copy(a.geo.boundingBox).applyMatrix4(a.mat));
  return b;
}
const mobile = (id) => { const e = fiche(id); return !!e && !!(e.modele || e.pieces?.length); };
function choisir(ids) {
  if (viv.trace && !(ids.length === 1 && ids[0] === viv.trace.id)) viv.finir();
  reperes.choisir(null); sc.oublierVisee();
  if (ids.length) sc.arreter(true);
  choisis = new Set(ids); choix = [...choisis];
  if (choix.length && choix.every(mobile)) placerPivot(); else poignee.detach();
  souligner(); inspecteur(); listeModifs(); viv.dessiner();
}
/** Les poignees se posent sur l'objet, ou au pied de l'ensemble. En local, un ensemble prend l'orientation du dernier objet choisi. */
function placerPivot() {
  if (viv.trace || mode === 'select') { poignee.detach(); return; } // on dessine un trajet, ou on ne fait que choisir : les fleches generaient
  if (choix.length === 1) { const [p, q] = versScene(fiche(choix[0]).t); pivot.position.copy(p); pivot.quaternion.copy(q); } else {
    const b = boiteDe(choix);
    if (b.isEmpty()) for (const id of choix) b.expandByPoint(versScene(fiche(id).t)[0]);
    b.getCenter(pivot.position); pivot.position.y = b.min.y;
    if (axes === 'local' && mode !== 'scale') pivot.quaternion.copy(versScene(fiche(choix.at(-1)).t)[1]); else pivot.quaternion.identity(); // un ensemble s'agrandit suivant le monde, sinon ses objets se deformeraient
  }
  pivot.scale.set(1, 1, 1); pivot.updateMatrixWorld(); poignee.attach(pivot);
}
/** Applique un deplacement de scene a un objet et a tous ses morceaux. */
function deplacer(e, d, base) { e.t = depuisMatrice(d.clone().multiply(base[0])); e.pieces?.forEach((p, i) => { p.t = depuisMatrice(d.clone().multiply(base[i + 1])); }); }
const bases = (e) => [matrice(e.t), ...(e.pieces ?? []).map((p) => matrice(p.t))];

poignee.addEventListener('dragging-changed', ({ value }) => {
  if (value) {
    sc.arreter(true);
    if (touches.has('ShiftLeft') || touches.has('ShiftRight')) { const l = choix.filter(mobile).map((id) => copie(fiche(id))); if (l.length) { ajouter(l); avis(`Copie${l.length > 1 ? 's' : ''} : l'original reste en place.`); } } // Maj + glisser : on deplace une copie
    pivot.updateMatrixWorld();
    depart = { p: pivot.position.clone(), q: pivot.quaternion.clone(), inverse: pivot.matrixWorld.clone().invert(), avant: choix.map((id) => [id, copie(modifs.get(id))]), m: choix.map((id) => [id, bases(fiche(id))]) };
    for (const id of choix) if (!modifs.has(id)) { modifs.set(id, fiche(id)); instances(id, false); poser(id); }
    reposer();
  } else if (depart) { const { avant } = depart; depart = null; $('cote-geste').hidden = true; valider(avant); if (choix.length) placerPivot(); }
});
poignee.addEventListener('objectChange', () => {
  if (!depart) return;
  pivot.updateMatrixWorld();
  const d = pivot.matrixWorld.clone().multiply(depart.inverse), touches = new Set();
  for (const [id, base] of depart.m) {
    deplacer(modifs.get(id), d, base);
    for (const [k, x] of posesDe.get(id) ?? []) { const p = poses.get(k), e = p?.elements.get(x); if (p?.im && e?.i !== undefined) { p.im.setMatrixAt(e.i, matrice(e.ou.t)); touches.add(p.im); } }
  }
  for (const im of touches) im.instanceMatrix.needsUpdate = true;
  lueur.matrix.copy(d); lueur.matrixWorldNeedsUpdate = true; direGeste();
  if (depart.m.some(([id]) => modifs.get(id).vif)) { viv.dessiner(); regard2.allumer(); }
  valeurs();
});
let axes = lire('atelier-axes', 'world') === 'local' ? 'local' : 'world';
const GESTES = { X: ['X', 'var(--ax)'], Y: ['Z', 'var(--az)'], Z: ['Y', 'var(--ay)'] }; // axe de la scene -> axe du jeu
/** De combien on vient de deplacer, tourner ou agrandir, a cote des poignees. */
function direGeste() {
  const B = $('cote-geste'), l = ['X', 'Z', 'Y'].filter((a) => poignee.axis?.includes(a)); B.textContent = '';
  const fr = (v, n) => v.toLocaleString('fr', { minimumFractionDigits: n, maximumFractionDigits: n }), v = new THREE.Vector3();
  if (mode === 'translate') { v.copy(pivot.position).sub(depart.p); if (axes === 'local') v.applyQuaternion(depart.q.clone().invert()); }
  for (const a of l) {
    const k = a.toLowerCase(), t = mode === 'translate' ? `${fr(v[k] * 100, 1)} cm` : mode === 'rotate' ? `${fr((a === 'Y' ? -1 : 1) * poignee.rotationAngle * 180 / Math.PI, 1)}°` : `× ${fr(pivot.scale[k], 2)}`;
    const i = el('i', { textContent: GESTES[a][0] }); i.style.setProperty('--c', GESTES[a][1]); B.append(el('span', {}, i, t));
  }
  v.copy(pivot.position).project(camera); B.hidden = !l.length || v.z > 1;
  B.style.left = `${Math.min(c3.clientWidth - 190, (v.x + 1) / 2 * c3.clientWidth)}px`; B.style.top = `${Math.max(16, (1 - v.y) / 2 * c3.clientHeight)}px`;
}
function outil(m) {
  if (depart) return;
  mode = m; if (m !== 'select') { poignee.setMode(m); poignee.setSpace(m === 'scale' ? 'local' : axes); }
  document.querySelectorAll('#barre [data-m]').forEach((b) => b.classList.toggle('actif', b.dataset.m === m));
  if (choix.length && choix.every(mobile)) placerPivot();
  actif(300);
}
/** Global : les fleches suivent le monde. Local : elles suivent l'objet. */
function regler(a) {
  if (depart) return;
  axes = a; retenir('atelier-axes', a); document.querySelectorAll('#axes [data-axes]').forEach((b) => { b.classList.toggle('actif', b.dataset.axes === a); b.setAttribute('aria-pressed', b.dataset.axes === a); }); outil(mode);
}
const basculerAxes = () => { regler(axes === 'world' ? 'local' : 'world'); avis(axes === 'world' ? "Poignées en global : elles suivent les axes du monde." : "Poignées en local : elles suivent les axes de l'objet."); };
const PAS = [[0.01, 1], [0.05, 5], [0.1, 15], [0.25, 15], [0.5, 45], [1, 90]];
function aimanter(on = !$('aimant').classList.contains('actif')) {
  const [cm, deg] = PAS[+$('pas').value]; $('aimant').classList.toggle('actif', on); $('aimant').setAttribute('aria-pressed', on);
  poignee.setTranslationSnap(on ? cm : null); poignee.setRotationSnap(on ? deg * Math.PI / 180 : null); poignee.setScaleSnap(on ? 0.1 : null);
}

const rayon3 = new THREE.Raycaster();
/** Touche quelque chose d'invisible : matiere vide, ou objet deplace dont on vise l'ancienne place. */
function horsJeu(i) {
  const u = i.object.userData, m = Array.isArray(i.object.material) ? i.object.material[i.face?.materialIndex ?? 0] : i.object.material;
  return (m === M.vide && !(voir.collisions && u.g === 'aides')) || (i.object.isInstancedMesh && modifs.has(u.cles[i.instanceId]) && !posesIm(i.object));
}
function viser(x, y, sauf) {
  rayon3.setFromCamera(new THREE.Vector2(x, y), camera);
  const cibles = [];
  for (const im of tousLots()) if (im.visible || (voir.collisions && im.userData.g === 'aides' && im.userData.b && niveauVisible(im.userData.n))) cibles.push(im); // un mur de verre se prend par sa hitbox
  const h = rayon3.intersectObjects(cibles, false).find((i) => !horsJeu(i) && (!sauf || !sauf(i)) && (regard2.coupe === null || i.point.y <= regard2.coupe));
  if (!h) return null;
  return { point: h.point, id: h.object.isInstancedMesh ? h.object.userData.cles[h.instanceId] : null };
}
const posesIm = (im) => { for (const p of poses.values()) if (p.im === im) return true; return false; };

// ---------------------------------------------------------------- selection par ensemble

const visible = (id) => { const m = modifs.get(id); if (m) return !m.masque && familleVisible(m.g || 'objets', m.n ?? ''); const e = index.get(id); return !!e && !!(e.info?.modele || e.info?.pieces) && familleVisible(e.g, e.n); };
function* tousIds() { for (const id of index.keys()) yield id; for (const [id, e] of modifs) if (!e.cle || !index.has(id)) yield id; }
const parNiveaux = (chemins) => { const s = new Set(chemins); return [...tousIds()].filter((id) => s.has(modifs.get(id)?.n ?? index.get(id)?.n) && visible(id)); };
const niveauxDuLieu = (nom) => [...new Set([...lieux.filter((l) => l.lieu === nom && l.carte === carte).map((l) => l.chemin), ...[...niveaux.values()].filter((n) => n.lieu === nom).map((n) => n.chemin)])].filter((c) => !caches.has(c) && (niveaux.get(c)?.role ?? lieux.find((l) => l.chemin === c)?.role) !== 'saisons');

/** Etend un objet a son ensemble. */
async function etendre(id, portee) {
  const e = fiche(id);
  if (!e || portee === 'objet') return [id];
  if (portee === 'modele') { const m = e.modele || e.pieces?.[0]?.modele; return [...tousIds()].filter((x) => { const f = fiche(x); return visible(x) && (f.modele || f.pieces?.[0]?.modele) === m; }); }
  if (portee === 'bloc') return voisins(id);
  const n = e.n;
  if (!n) return [id];
  const chemins = portee === 'niveau' ? [n] : niveauxDuLieu(niveaux.get(n)?.lieu);
  await completer(chemins);
  return parNiveaux(chemins);
}
/** De proche en proche, tout ce qui se touche. Un grand objet plat (rue, place) arrete la propagation. */
function voisins(depart0) {
  const lieu = niveaux.get(fiche(depart0).n)?.lieu, boites = new Map(), grille = new Map(), cote = 4;
  const cases = (b) => { const l = []; for (let x = Math.floor(b.min.x / cote); x <= Math.floor(b.max.x / cote); x++) for (let z = Math.floor(b.min.z / cote); z <= Math.floor(b.max.z / cote); z++) l.push(x + ',' + z); return l; };
  for (const id of tousIds()) {
    if (id !== depart0 && (!visible(id) || niveaux.get(modifs.get(id)?.n ?? index.get(id)?.n)?.lieu !== lieu)) continue;
    const g = modifs.get(id)?.g ?? index.get(id)?.g;
    if (id !== depart0 && g !== 'objets') continue;
    const b = boiteDe([id]);
    if (b.isEmpty()) continue;
    const t = b.getSize(new THREE.Vector3());
    if (id !== depart0 && Math.max(t.x, t.z) > 12 && t.y < Math.max(t.x, t.z) * 0.15) continue;
    boites.set(id, b.expandByScalar(0.03));
    if (Math.max(t.x, t.z) < 200) for (const k of cases(b)) { if (!grille.has(k)) grille.set(k, []); grille.get(k).push(id); }
  }
  const pris = new Set([depart0]), file = [depart0];
  while (file.length && pris.size < 6000) { const b = boites.get(file.pop()); if (b) for (const k of cases(b)) for (const v of grille.get(k) ?? []) if (!pris.has(v) && boites.get(v).intersectsBox(b)) { pris.add(v); file.push(v); } }
  return [...pris];
}
/** Tout ce dont le centre tombe dans le rectangle trace a l'ecran, sans prendre l'arriere-plan lointain. */
function dansCadre(x0, y0, x1, y1) {
  const v = new THREE.Vector3(), w = c3.clientWidth, h = c3.clientHeight, pris = [], loin = [];
  camera.updateMatrixWorld();
  for (let i = 1; i < 8; i++) for (let k = 1; k < 8; k++) { const p = viser((x0 + (x1 - x0) * i / 8) / w * 2 - 1, 1 - (y0 + (y1 - y0) * k / 8) / h * 2); if (p?.id) loin.push(p.point.distanceTo(camera.position)); }
  const limite = loin.length ? loin.sort((a, b) => a - b)[loin.length >> 1] * 1.6 + 2 : 400;
  for (const id of tousIds()) {
    if (!visible(id)) continue;
    const a = affichees(id).next().value;
    if (!a) continue;
    a.geo.boundingBox.getCenter(v).applyMatrix4(a.mat);
    if (v.distanceTo(camera.position) > limite) continue;
    v.project(camera);
    if (v.z < 1 && v.z > -1) { const x = (v.x + 1) / 2 * w, y = (1 - v.y) / 2 * h; if (x >= x0 && x <= x1 && y >= y0 && y <= y1) pris.push(id); }
  }
  return pris;
}
const selectionner = essayer(async (id, ajouter) => {
  if (!id) { if (!ajouter) choisir([]); return; }
  const ids = await etendre(id, $('portee').value);
  if (!ajouter) choisir(ids); else if (ids.every((x) => choisis.has(x))) { const s = new Set(ids); choisir(choix.filter((x) => !s.has(x))); } else choisir([...choix, ...ids]);
});
const prendreNiveaux = essayer(async (chemins) => { await completer(chemins); const l = parNiveaux(chemins); choisir(l); if (l.length) centrer(); else avis('Rien de visible dans cet ensemble avec les filtres actuels.'); });
const isoler = essayer(async (nom, chemins) => { await completer(chemins); isole = { nom, chemins: new Set(chemins) }; choisir([]); appliquerAffichage(); listerNiveaux(); });

// ---------------------------------------------------------------- actions

function supprimer() {
  if (!choix.length) return;
  const ids = choix; choisir([]);
  modifier(ids, () => { for (const id of ids) { const e = fiche(id); if (e.cle) modifs.set(id, { ...copie(e), masque: true }); else modifs.delete(id); } });
  if (ids.length > 1) avis(`${pluriel(ids.length, 'objet')} masqués ou supprimés. Ctrl+Z pour revenir.`);
}
const neuf = () => 'n' + Math.random().toString(36).slice(2, 10) + Math.random().toString(36).slice(2, 5);
function ajouter(liste) { // liste de fiches sans identifiant
  const cree = liste.map((e) => ({ ...copie(e), id: neuf(), cle: null, t0: null, masque: false, partiel: undefined, verrou: undefined, pieces: e.pieces?.map((p) => ({ ...p, t0: undefined })) }));
  modifier(cree.map((e) => e.id), () => { for (const e of cree) modifs.set(e.id, e); });
  choisir(cree.map((e) => e.id)); return cree.map((e) => e.id);
}
let presse = [];
function copier() { presse = choix.filter(mobile).map((id) => copie(fiche(id))); if (presse.length) avis(`${pluriel(presse.length, 'objet')} copié${presse.length > 1 ? 's' : ''}`); }
function decaler(liste, v) { const d = new THREE.Matrix4().makeTranslation(v); return liste.map((e) => { const f = copie(e); deplacer(f, d, bases(f)); return f; }); }
function coller() { if (presse.length) ajouter(decaler(presse, devant().sub(versScene(presse[0].t)[0]))); }
function dupliquer() { const l = choix.filter(mobile).map((id) => copie(fiche(id))); if (l.length) ajouter(decaler(l, new THREE.Vector3(1, 0, 0))); }
const devant = () => viser(0, 0, (i) => i.object.userData.g === 'vivants')?.point.clone() ?? camera.position.clone().add(new THREE.Vector3(0, 0, -8).applyQuaternion(camera.quaternion));
/** Descend (ou remonte) la selection jusqu'a ce qui se trouve dessous. */
function poserAuSol() {
  const ids = choix.filter(mobile); if (!ids.length) return;
  const b = boiteDe(ids), c = b.getCenter(new THREE.Vector3()); c.y = Math.min(b.max.y, b.min.y + 1);
  rayon3.set(c, new THREE.Vector3(0, -1, 0));
  const h = rayon3.intersectObjects([...tousLots()].filter((im) => im.visible), false).find((i) => !horsJeu(i) && !(i.object.isInstancedMesh && choisis.has(i.object.userData.cles[i.instanceId])));
  if (!h) { avis('Rien sous cet objet.'); return; }
  const d = new THREE.Matrix4().makeTranslation(0, h.point.y - b.min.y, 0);
  modifier(ids, () => { for (const id of ids) { const e = copie(fiche(id)); deplacer(e, d, bases(e)); modifs.set(id, e); } });
  choisir(choix);
}
function centrer() {
  if (!choix.length) return;
  const b = boiteDe(choix);
  if (b.isEmpty()) b.expandByPoint(versScene(fiche(choix[0]).t)[0]);
  const c = b.getCenter(new THREE.Vector3()), r = Math.max(1, b.getSize(new THREE.Vector3()).length() / 2);
  camera.position.copy(c).add(new THREE.Vector3(0, 0, r * 2.2).applyQuaternion(camera.quaternion));
}

// ---------------------------------------------------------------- panneau de droite

let champs = [];
function valeurs() {
  if (choix.length !== 1 || !champs.length) return;
  const e = fiche(choix[0]), v = [...e.t.slice(0, 3), ...angles(e.t), ...e.t.slice(7)];
  champs.forEach((c, i) => { if (document.activeElement !== c) c.value = +v[i].toFixed(i < 6 ? 2 : 4); }); direMesure(e);
}
const AXES3 = { X: 'var(--ax)', Y: 'var(--ay)', Z: 'var(--az)', Pitch: 'var(--ay)', Yaw: 'var(--az)', Roll: 'var(--ax)' };
function inspecteur() {
  const prendreLarge = () => {
    const dans = new Set(choix.map((id) => modifs.get(id)?.n ?? index.get(id)?.n).filter(Boolean)), n = dans.size === 1 ? niveaux.get([...dans][0]) : null;
    const groupe = el('div', { className: 'bloc' }, el('span', { textContent: 'Prendre plus large' }));
    const large = (texte, portee) => { const b = el('button', { className: 'ligne', title: texte }, el('span', { textContent: texte })); b.onclick = essayer(async () => choisir(await etendre(choix[0], portee))); groupe.append(b); };
    if (n) { if (choix.length === 1) { large('Ce qui se touche', 'bloc'); large('Tous les mêmes modèles', 'modele'); } large(`Niveau ${propre(n.nom)}`, 'niveau'); if (niveauxDuLieu(n.lieu).length > 1) large(`Lieu entier : ${propre(n.lieu)}`, 'lieu'); D.append(groupe); }
    D.append(rang(tousMobiles && bouton('Enregistrer comme kit', () => kits.enregistrer(choix), 'Pour reposer ce groupe ailleurs, dans toutes tes cartes'), bouton('Exporter la sélection', () => exporter('selection')), n && bouton('Voir seul', () => isoler(propre(n.lieu), niveauxDuLieu(n.lieu)), 'Cache tout sauf ce lieu')));
    if (choix.some((id) => fiche(id).pieces && !fiche(id).vif)) D.append(el('p', { className: 'petit', textContent: "Contient des objets composés : tous leurs modèles suivent, mais pas leurs lumières, sons ou animations." }));
    const aides = aidesAutour();
    if (aides.length) D.append(el('p', { className: 'petit', textContent: `${pluriel(aides.length, 'aide')} invisible${aides.length > 1 ? 's' : ''} du jeu (murs de collision cachés) au même endroit : elles ne suivent pas.` }), rang(bouton('Les masquer aussi', () => modifier(aides, () => { for (const id of aides) modifs.set(id, { ...copie(fiche(id)), masque: true }); }))));
  };
  const D = $('droite'); D.textContent = ''; champs = [];
  if (reperes.choisi) { inspecterRepere(D); return; }
  if (!choix.length) { D.append(el('h3', { textContent: 'Propriétés' }), el('p', { className: 'petit', textContent: "Rien de sélectionné. Clique sur un objet, ou trace un cadre avec le clic gauche. Le menu en haut à gauche de la vue choisit ce qu'un clic prend : un objet, un bâtiment, un niveau entier." })); return; }
  const bouton = (t, f, titre) => el('button', { textContent: t, onclick: f, title: titre || '' });
  const rang = (...l) => el('div', { className: 'rang' }, ...l.filter(Boolean));
  const tousMobiles = choix.every(mobile), premiere = fiche(choix[0]);
  const modifies = choix.filter((id) => modifs.get(id)?.cle);
  const actions = rang(bIcone('cible', 'Centrer la vue dessus (F)', centrer), tousMobiles && bIcone('double', 'Dupliquer (Ctrl+D)', dupliquer), tousMobiles && bIcone('sol', 'Poser au sol (G)', poserAuSol), bIcone('corbeille', choix.every((id) => (modifs.get(id) ?? { cle: 1 }).cle) ? 'Masquer (Suppr)' : 'Supprimer (Suppr)', supprimer),
    modifies.length > 0 && bIcone('origine', "Remettre d'origine", () => { modifier(modifies, () => modifies.forEach((id) => modifs.delete(id))); choisir(choix); }));
  const vifs = choix.some((id) => modifs.get(id)?.vif);
  if (tousMobiles && !vifs) actions.append(bIcone('echange', 'Remplacer par un autre modèle, posé au même endroit', debuterRemplacement));
  D.append(el('h2', { textContent: choix.length > 1 ? `${nombre(choix.length)} objets sélectionnés` : premiere.nom }), actions, ...sc.inspecteur(choix));

  if (choix.length > 1) { prendreLarge(); return; }

  const e = premiere, noms = e.vif ? ['Réglages', 'Place'] : ['Place', 'Matières', 'Jeu'], regles = e.vif ? [] : [false, rhabille(e), !!(e.plus || e.porte || e.verrou)], sorte = e.vif ? 'vif' : 'objet';
  const T = el('div', { className: 'onglets fiche', role: 'tablist' }, ...noms.map((t, i) => { const b = el('button', { role: 'tab', textContent: t, className: regles[i] ? 'regle' : '', ariaSelected: i === ongletsFiche[sorte], onclick: () => { ongletsFiche[sorte] = i; inspecteur(); } }); return b; }));
  D.append(T); const vue = noms[ongletsFiche[sorte]];
  if (vue === 'Réglages') { if (tousMobiles) viv.inspecteur(D, e); valeurs(); return; }
  if (vue === 'Matières') { if (e.modele || e.pieces?.length) matieresDe(D, e); return; }
  if (vue === 'Jeu') { reglagesDeJeu(D, e, tousMobiles); return; }
  if (tousMobiles) {
    const g3 = (titre, noms, dep) => {
      const g = el('div', { className: 'g3' });
      noms.forEach((nom, i) => { const c = el('input', { type: 'number', step: 'any', ariaLabel: `${titre} ${nom}`, title: nom }), B = el('span', { className: 'axe' }, c); B.style.setProperty('--c', AXES3[nom]); c.onchange = () => saisir(dep + i, c); g.append(B); champs.push(c); });
      return el('div', { className: 'bloc' }, el('span', { textContent: titre }), g);
    };
    D.append(g3('Position du jeu (cm)', ['X', 'Y', 'Z'], 0), g3('Rotation (degrés)', ['Pitch', 'Yaw', 'Roll'], 3));
    if (!['lumiere', 'son', 'texte', 'point'].includes(e.vif?.genre)) D.append(g3(['zone', 'mur'].includes(e.vif?.genre) ? 'Dimensions (m)' : 'Taille', ['X', 'Y', 'Z'], 6));
    if (!e.vif) dimensions(D, e);
    const col = el('input', { type: 'checkbox', checked: e.collision });
    col.onchange = () => editer((f) => { f.collision = col.checked; });
    if (!e.vif) D.append(el('label', { className: 'c', title: 'Décoché, les joueurs passent au travers' }, col, el('span', { textContent: 'Solide (bloque les joueurs)' })));
    if (modifs.has(e.id)) { const c = el('input', { value: e.couche, maxLength: 40 }); c.onchange = () => editer((f) => { f.couche = c.value.trim() || 'Base'; }); D.append(el('label', {}, el('span', { textContent: 'Couche' }), c)); }
  }
  const info = (t, v) => v && D.append(el('div', { className: 'bloc' }, el('span', { textContent: t }), el('p', { className: 'petit', textContent: v })));
  if (e.vif) { prendreLarge(); D.append(rang(bouton('Copier la position', () => copierTexte(e.t.slice(0, 3).map((v) => v.toFixed(1)).join(', '))))); valeurs(); return; }
  prendreLarge();
  const principal = e.modele || e.pieces?.[0]?.modele;
  if (principal) D.append(rang(bouton('Où ailleurs ?', () => ouTrouver(principal), 'Tous les endroits du monde où ce modèle est posé'), bouton('Fichier', () => fichiers.ouvrir(principal), "Ouvrir dans l'explorateur"), bouton('Copier la position', () => copierTexte(e.t.slice(0, 3).map((v) => v.toFixed(1)).join(', ')))));
  info('Modèle', e.modele || e.pieces?.map((p) => nomDe(p.modele)).join(', ')); info('Niveau (IMAP)', niveaux.get(e.n)?.nom); info('Type', e.classe); info('Identifiant', e.cle);
  valeurs();
}
const ongletsFiche = { objet: 0, vif: 0 };
const rhabille = (e) => (e.modele ? (e.habits ?? '') !== (e.habits0 ?? (e.cle ? e.habits ?? '' : '')) : !!e.pieces?.some((p) => p.habits0 !== undefined && p.habits0 !== p.habits));
function reglagesDeJeu(D, e, libre) {
  const dit = (t) => D.append(el('p', { className: 'petit', textContent: t }));
  if (!libre) { dit('Ce morceau de décor ne se règle pas : il reste comme dans le jeu.'); return; }
  if (portes.ressemble(e)) D.append(...portes.inspecteur(e));
  if (portes.aSaPlace(e)) { dit("Cet objet est à sa place d'origine : il se comporte comme dans le jeu. Déplace-le, tourne-le ou duplique-le, et tu pourras lui donner une invite, un effet, un son, ou en faire une porte."); return; }
  D.append(enPlus(e));
}
const metres = (v) => (v >= 100 ? `${v.toFixed(0)} m` : v >= 1 ? `${v.toFixed(2)} m` : `${+(v * 100).toFixed(1)} cm`).replace('.', ',');
let mesure = null;
/** Largeur, profondeur et hauteur en metres. Elles se tapent aussi : plus simple que de chercher la bonne echelle. */
function dimensions(D, e) {
  const B = el('div', { className: 'bloc' }); D.append(B); mesure = null;
  if (!e.modele) { const b = boiteDe([e.id]); if (b.isEmpty()) { B.remove(); return; } const t = b.getSize(new THREE.Vector3()); B.append(el('span', { textContent: 'Dimensions' }), el('p', { className: 'petit', textContent: `${metres(t.x)} x ${metres(t.z)} au sol, ${metres(t.y)} de haut` })); return; }
  forme(e.modele, 0).then((f) => {
    if (!B.isConnected || !f.geo) return; const t = f.boite.getSize(new THREE.Vector3()), brut = [t.x, t.z, t.y], g = el('div', { className: 'g3' }), dit = el('div', { className: 'bloc', hidden: true }); // jeu : X, Y, hauteur ; scene : X, hauteur, Y
    const cases = ['Largeur (X)', 'Profondeur (Y)', 'Hauteur (Z)'].map((nom, k) => {
      const c = el('input', { type: 'number', step: 'any', min: 0, ariaLabel: nom, title: nom }), a = el('span', { className: 'axe' }, c); a.style.setProperty('--c', AXES3['XYZ'[k]]); g.append(a);
      c.onchange = () => { const v = parseFloat(c.value), ici = brut[k] * Math.abs(fiche(e.id).t[7 + k]), n = fiche(e.id).t[7 + k] * v / ici; if (!(v > 0) || !(ici > 1e-6) || Math.abs(n) < 0.001 || Math.abs(n) > 1000) { c.blur(); valeurs(); return; } editer((x) => { x.t = [...x.t]; x.t[7 + k] = n; }); }; return c;
    });
    B.append(el('span', { textContent: 'Dimensions (m)' }), g, dit); mesure = { id: e.id, brut, cases, dit }; valeurs();
  }).catch(() => {});
}
function direMesure(e) {
  if (mesure?.id !== e.id || !mesure.dit.isConnected) return; const { brut, cases, dit } = mesure, ech = e.t.slice(7).map(Math.abs), v = brut.map((x, k) => x * ech[k]);
  cases.forEach((c, k) => { if (document.activeElement !== c) c.value = +v[k].toFixed(2); });
  const grand = Math.max(...v), echelle = Math.max(...ech), petite = Math.min(...ech), aMoi = /^\/Perso\//i.test(e.modele) && !importes.liste().some((l) => l.image && l.chemin.toLowerCase() === e.modele.toLowerCase()), l = [];
  if (grand > 150 && (echelle > 3 || aMoi)) l.push(`Immense : ${metres(grand)}. Un joueur mesure environ 1,80 m.`); else if (grand < 0.03 && (petite < 0.3 || aMoi)) l.push(`Minuscule : ${metres(grand)}. On ne le verra presque pas en jeu.`);
  if (aMoi && (echelle >= 20 || petite <= 0.05)) l.push(`Son modèle sort de Blender à la mauvaise taille (${metres(Math.max(...brut))}). Dans Blender : Ctrl+A > Échelle, règle sa vraie taille, puis réimporte-le.`);
  dit.hidden = !l.length; if (l.length) dit.replaceChildren(el('p', { className: 'petit alertetaille', textContent: l.join(' ') }), el('div', { className: 'rang' }, el('button', { textContent: `Remettre à ${metres(Math.max(...brut))}`, title: "La taille du modèle, à l'échelle 1", onclick: () => editer((x) => { x.t = [...x.t.slice(0, 7), ...x.t.slice(7).map(Math.sign)]; }) })));
}
/** Reglages de jeu d'un objet que la ressource place elle-meme. */
function enPlus(e) {
  const p = e.plus ?? {}, ecrire = (k, v) => editer((f) => { const n = { ...f.plus }; if (v === '' || v === null || v === false) delete n[k]; else n[k] = v; if (Object.keys(n).length) f.plus = n; else delete f.plus; });
  const boite = (t, c, titre) => el('label', { title: titre || '' }, el('span', { textContent: t }), c), dit = (t) => el('p', { className: 'petit', textContent: t });
  const texte = (t, k, o = {}, titre) => { const c = el('input', { value: p[k] ?? '', spellcheck: false, ...o }); c.onchange = () => { const v = c.value.trim(); if (v && o.pattern && !new RegExp(`^(?:${o.pattern})$`).test(v)) { avis(o.title, true); return; } ecrire(k, v); }; return boite(t, c, titre); };
  const nb = (t, k, min, max, vide) => { const c = el('input', { type: 'number', min, max, value: p[k] ?? '', placeholder: vide }); c.onchange = () => { const v = parseFloat(c.value); ecrire(k, Number.isFinite(v) ? Math.min(max, Math.max(min, v)) : ''); }; return boite(t, c); };
  const chemin = { pattern: '/[A-Za-z0-9_]+(/[^/.\\s]+)+\\.[^/.\\s]+', title: 'Il faut le chemin complet, /Game/…/Nom.Nom : le bouton « Copier son chemin » de la bibliothèque le donne.', placeholder: 'aucun' };
  const phys = el('input', { type: 'checkbox', checked: !!p.physique }); phys.onchange = () => ecrire('physique', phys.checked);
  return el('div', { className: 'plus' },
    e.modele ? el('label', { className: 'c', title: 'Il tombe, roule, et les joueurs peuvent le pousser ou le lancer' }, phys, el('span', { textContent: 'Libre : tombe et se pousse' })) : '',
    texte('Invite affichée de près', 'invite', { maxLength: 80, placeholder: 'aucune' }, "Une ligne au-dessus de l'objet, visible à moins de 2,50 m. Ce qui se passe ensuite est à écrire dans tes scripts."),
    el('div', { className: 'g2' }, nb('Visible jusqu’à (m)', 'vu', 1, 2000, 'toujours'), nb('Chargé jusqu’à (m)', 'charge', 5, 2000, '500')),
    texte('Effet attaché', 'effet', chemin), texte('Son en continu', 'son', { pattern: '[A-Za-z0-9_]{1,128}', title: "Le nom d'un son du jeu, comme dans l'onglet Vivants.", placeholder: 'aucun' }), /^SK_/.test(nomDe(e.modele || '')) ? texte('Animation', 'animation', chemin) : '',
    nb('Monde virtuel', 'monde', 0, 65535, '0, celui de tous'),
    portes.ressemble(e) ? '' : el('div', { className: 'bloc' }, ...portes.inspecteur(e)));
}
/** Matieres de l'objet choisi, emplacement par emplacement, avec de quoi en changer. Un objet compose se regle partie par partie ; celles qui se ressemblent vont ensemble. */
let partie = { id: null, m: -1 };
function matieresDe(D, e) {
  const B = el('div', { className: 'bloc' }); D.append(B); const parties = new Map();
  for (const m of morceauxDe(e)) if (m.g !== 'aides') { const k = `${m.modele}|${m.habits}`; if (parties.has(k)) parties.get(k).l.push(m.morceau); else parties.set(k, { modele: m.modele, habits: m.habits, l: [m.morceau] }); }
  const tous = [...parties.values()]; const rien = () => B.replaceChildren(el('p', { className: 'petit', textContent: 'Aucune matière à changer sur cet objet.' })); if (!tous.length) { rien(); return; }
  const titre = (p) => nomDe(p.modele).replace(/^(SM|SK)_/i, '').replace(/_/g, ' ') + (p.l.length > 1 ? ` (${p.l.length})` : '');
  const remplir = () => {
    const p = (partie.id === e.id && tous.find((x) => x.l.includes(partie.m))) || tous[0]; B.replaceChildren();
    if (tous.length > 1) { const S = el('select', { ariaLabel: 'Partie de l’objet' }, ...tous.map((x, k) => el('option', { value: k, textContent: titre(x) }))); S.value = tous.indexOf(p); S.onchange = () => { partie = { id: e.id, m: tous[S.value].l[0] }; remplir(); }; B.append(S); }
    forme(p.modele, 0).then((f) => {
      const h = lireHabits(p.habits), vus = new Set(); if (!B.isConnected) return;
      for (const s of f.sections) {
        if (vus.has(s.i) || s.i < 0) continue; vus.add(s.i);
        const m = h.get(s.i) ?? s.m, c = el('canvas', { width: 144, height: 144 }), remplace = h.has(s.i) && h.get(s.i) !== s.m, mettre = (x) => { partie = { id: e.id, m: p.l[0] }; habillerObjet(e.id, p.l, s.i, x); };
        const l = el('div', { className: 'matiere' }, c, el('span', { textContent: nomDe(m || 'aucune').replace(/^MI?_/i, '').replace(/_/g, ' '), title: m }), el('button', { className: 'fin', textContent: 'Changer', onclick: () => choisirMatiere(s, m, mettre) }));
        if (remplace && modifs.has(e.id)) l.append(el('button', { className: 'fin', textContent: 'Origine', onclick: () => mettre(null) }));
        // Une image a toi se regle sur l'objet qui la porte.
        if (importes.estImage(m)) { const n = el('input', { type: 'number', min: 0.05, max: 100, step: 0.05, value: foisDe(m), ariaLabel: 'Répétitions de l’image' }); n.onchange = () => { if (n.valueAsNumber > 0) mettre(avecFois(m, n.valueAsNumber)); }; l.append(el('label', { className: 'fois', title: "Combien de fois l'image se répète sur l'objet" }, 'Répétée', n, 'fois')); }
        B.append(l); if (m) visionneuse.vignetteMatiere(m, c, () => c.isConnected);
      }
      if (!vus.size && tous.length === 1) rien();
    }).catch(() => { if (tous.length === 1) rien(); });
  };
  remplir();
}
/** morceaux : -1 pour l'objet lui-meme, sinon le rang de ses parties. */
function habillerObjet(id, morceaux, i, chemin) {
  editer((f) => { for (const m of morceaux) { const o = m < 0 ? f : f.pieces[m]; if (m >= 0 && f.cle) o.habits0 ??= o.habits || ''; const h = lireHabits(o.habits), d = lireHabits(o.habits0 ?? ''); if (chemin) h.set(i, chemin); else if (d.has(i)) h.set(i, d.get(i)); else h.delete(i); o.habits = ecrireHabits(h); } });
}
function choisirMatiere(s, actuelle, poserLa) {
  const mettre = essayer(async (c) => { const de = estAMoi(actuelle) ? actuelle : s.m; if (estAMoi(c) && de) await M.assurer([de.split('#')[0]]); const d = de && M.decrite(de); poserLa(estAMoi(c) ? avecFois(c, d?.monde ? 1 : d?.echelle ?? 1) : c); }); // ton image se repete comme celle qu'elle remplace
  const garderImage = essayer(async () => { const r = await api('matiere-image?c=' + encodeURIComponent(actuelle), null, true), a = el('a', { href: URL.createObjectURL(new Blob([r.octets], { type: 'image/png' })), download: nomDe(actuelle).replace(/^MI?_/i, '').replace(/[^\p{L}\p{N}_ -]+/gu, '_') + '.png' }); a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 10000); });
  const q = el('input', { placeholder: 'Ou une matière du jeu, ex. bois, pierre, or', ariaLabel: 'Chercher une matière' }), L = el('div', { className: 'liste cases haute' }), n = el('p', { className: 'petit' }); let jeton = 0;
  const lire2 = essayer(async () => { const j = ++jeton, r = await api('recherche?genre=matieres&q=' + encodeURIComponent(q.value)); if (j !== jeton) return; n.textContent = pluriel(r.total, "matière"); grille(L, r.modeles, (c) => { $('d').close(); mettre(c); }, visionneuse.vignetteMatiere); });
  let p; q.oninput = () => { clearTimeout(p); p = setTimeout(lire2, 250); };
  q.onkeydown = (ev) => { if (ev.key === 'Enter') ev.preventDefault(); };
  fenetre(el('h2', { textContent: 'Changer la matière' }), el('div', { className: 'rang' }, el('button', { type: 'button', className: 'fort', textContent: 'Mettre mon image…', onclick: () => importes.image((c) => { $('d').close(); mettre(c); }) }), el('button', { type: 'button', textContent: "Enregistrer l'image actuelle", disabled: !actuelle, onclick: garderImage })),
    el('p', { className: 'petit', textContent: 'Pour repeindre cet objet : enregistre son image, retouche-la, puis remets-la ici.' }), q, n, L, fermer('Annuler')); q.focus(); importes.lister().catch(() => {}).then(lire2);
}
const copierTexte = (t) => navigator.clipboard.writeText(t).then(() => avis(`Copié : ${t}`), () => avis('Copie impossible.', true));
function inspecterRepere(D) {
  const r = reperes.choisi, mur = estMur(r), { titre: nom, lignes } = reperes.fiche(), titre = mur ? 'Mur invisible' : nom, b = (t, f, titre2) => el('button', { textContent: t, onclick: f, title: titre2 || '' });
  const connu = !!index.get(r.c);
  D.append(el('h2', { textContent: titre }), el('div', { className: 'rang' }, b('Y aller', () => { const p = reperes.place(r); camera.position.copy(p).add(new THREE.Vector3(0, 0, 4).applyQuaternion(camera.quaternion)); }), b('Copier la position', () => copierTexte(r.t.slice(0, 3).map((v) => v.toFixed(1)).join(', '))),
    connu && b('Masquer en jeu', () => { const id = r.c; choisir([]); modifier([id], () => modifs.set(id, { ...copie(fiche(id)), masque: true })); reperes.choisir(null); reperes.dessiner(); hitbox.dessiner(voir.collisions); inspecteur(); avis('Masqué. Ctrl+Z pour revenir.'); }, "Cache tout l'objet qui porte ce repère")));
  if (mur) { lignes.shift(); D.append(el('p', { className: 'petit', textContent: 'Le jeu le pose sans modèle : on ne le voit pas, mais il arrête les joueurs.' })); }
  for (const [t, v] of lignes) D.append(el('div', { className: 'bloc' }, el('span', { textContent: t }), el('p', { className: 'petit', textContent: v })));
}
/** Volumes de collision caches du jeu, dans l'emprise de la selection et les memes niveaux. */
function aidesAutour() {
  if (choix.length < 2 || choix.length > 20000 || voir.aides) return [];
  const chemins = new Set(choix.map((id) => modifs.get(id)?.n ?? index.get(id)?.n)), b = new THREE.Box3(), c = new THREE.Vector3(), p = new THREE.Vector3(), q = new THREE.Quaternion(), s = new THREE.Vector3();
  for (const id of choix) { const i = index.get(id)?.info; if (i) b.expandByPoint(versScene(i.t, c, q, s)[0]); }
  b.expandByScalar(0.5);
  const l = [];
  for (const [id, e] of index) if (e.g === 'aides' && chemins.has(e.n) && !modifs.has(id) && e.info?.modele && e.info.b && b.containsPoint(versScene(e.info.t, p, q, s)[0])) l.push(id);
  return l;
}
function editer(f) { const id = choix[0]; modifier([id], () => { const e = copie(fiche(id)); f(e); modifs.set(id, e); }); choisir(choix); }
function saisir(i, c) {
  const v = parseFloat(c.value);
  if (!Number.isFinite(v) || (i > 5 && Math.abs(v) < 0.001)) { c.blur(); valeurs(); return; }
  editer((e) => {
    const avant = bases(e), t = [...e.t];
    if (i < 3) t[i] = v; else if (i > 5) t[i + 1] = v; else { const a = angles(t); a[i - 3] = v; t.splice(3, 4, ...quaternion(...a)); }
    if (e.pieces) deplacer(e, matrice(t).multiply(avant[0].clone().invert()), avant);
    e.t = t;
  });
}

const LISTES = { a: 'Placés', d: 'Modifiés', m: 'Masqués' }; let listeVue = 'a', listeVoulue = false;
function listeModifs() {
  const L = $('modifs'), par = { a: [], d: [], m: [] }, q = $('qmodif').value.toLowerCase().trim();
  for (const e of [...modifs.values()].reverse()) if (e.cle || !e.masque) par[e.masque ? 'm' : e.cle ? 'd' : 'a'].push(e); // un ajout masque n'existe que dans un autre etat
  if (!par[listeVue].length && !listeVoulue) listeVue = Object.keys(par).find((k) => par[k].length) ?? 'a';
  for (const b of $('compteurs').children) { b.textContent = `${LISTES[b.dataset.g]} (${nombre(par[b.dataset.g].length)})`; b.classList.toggle('actif', b.dataset.g === listeVue); b.setAttribute('aria-pressed', b.dataset.g === listeVue); }
  const g = listeVue, tous = q ? par[g].filter((e) => e.nom.toLowerCase().includes(q)) : par[g], haut = L.scrollTop;
  $('nmodifs').textContent = tous.length > 200 ? 'Les 200 derniers sont listés' : ''; L.textContent = '';
  if (!tous.length) L.append(el('p', { className: 'petit', style: 'padding:4px 8px', textContent: q ? 'Aucun nom ne correspond.' : { a: "Rien de placé. Choisis un modèle à gauche, puis « Placer ».", d: "Aucun objet du jeu n'a été déplacé ou retouché.", m: "Aucun objet du jeu n'est masqué." }[g] }));
  for (const e of tous.slice(0, 200)) {
    const pt = el('i', { className: 'pt' }); pt.style.background = { a: 'var(--ajout)', d: 'var(--bouge)', m: 'var(--cache)' }[g];
    const l = el('button', { className: 'ligne' + (choisis.has(e.id) ? ' on' : '') }, pt, el('span', { textContent: e.nom }), el('small', { textContent: e.couche && e.couche !== 'Base' ? e.couche : '' }));
    l.onclick = essayer(async (ev) => {
      if (e.masque) { modifier([e.id], () => modifs.delete(e.id)); avis(`${e.nom} est de nouveau visible`); return; }
      if (ev.shiftKey || ev.ctrlKey) { choisir(choisis.has(e.id) ? choix.filter((x) => x !== e.id) : [...choix, e.id]); return; }
      if (versScene(e.t)[0].distanceTo(camera.position) > +$('rayon').value / 100) await aller(e.t[0], e.t[1]);
      choisir([e.id]); centrer();
    });
    l.title = e.masque ? 'Cliquer pour le réafficher' : 'Cliquer pour y aller, Maj + clic pour en prendre plusieurs';
    L.append(l);
  }
  L.scrollTop = haut;
}
for (const g in LISTES) $('compteurs').append(el('button', { type: 'button', onclick: () => { listeVue = g; listeVoulue = true; listeModifs(); } })), $('compteurs').lastChild.dataset.g = g;
$('qmodif').oninput = () => listeModifs();

// ---------------------------------------------------------------- panneau d'affichage

const cochees = {};
function coche(k, texte, f) { const c = el('input', { type: 'checkbox', checked: voir[k] }); cochees[k] = c; c.onchange = () => { voir[k] = c.checked; f?.(); if (!voir[k]) nettoyerChoix(); }; return el('label', { className: 'c' }, c, el('span', { textContent: texte })); }
const nettoyerChoix = () => { if (choix.some((id) => !visible(id))) choisir(choix.filter(visible)); };
function prendreVue(v) { const { rendu: r, ...reste } = v; Object.assign(voir, reste); if (r) $('rendu').value = r; for (const k in cochees) cochees[k].checked = voir[k]; appliquerAffichage(true); }
function preparerAffichage() {
  for (const [nom, v] of Object.entries(VUES)) $('vues').append(el('button', { textContent: nom, onclick: () => prendreVue(v) }));
  const solides = el('fieldset', {}, el('legend', { textContent: 'Solides' }), coche('solides', 'Montrer les solides (YDR)', () => appliquerAffichage()));
  for (const [k, t] of FAMILLES) { const l = coche(k, t, () => appliquerAffichage(k === 'decals')); l.style.paddingLeft = '18px'; solides.append(l); }
  $('couches').append(solides, el('fieldset', {}, el('legend', { textContent: 'Calques' }), ...CALQUES.map(([k, t]) => coche(k, t, () => appliquerAffichage()))), regard2.panneau(), reperes.panneau());
  $('rendu').onchange = () => { if (!voir.solides) { voir.solides = true; cochees.solides.checked = true; } appliquerAffichage(true); };
  $('qtex').value = lire('atelier-textures', '512'); M.changerQualite(+$('qtex').value);
  $('qtex').onchange = () => { retenir('atelier-textures', $('qtex').value); M.changerQualite(+$('qtex').value); appliquerAffichage(true); };
  $('detail').value = lire('atelier-detail', '0');
  $('detail').onchange = () => { retenir('atelier-detail', $('detail').value); affiner(true); };
  $('isole').lastChild.onclick = () => { isole = null; appliquerAffichage(); listerNiveaux(); };
}
const ouverts = new Set();
const ROLES = { exterieur: 'extérieur', interieur: 'intérieur', mobilier: 'mobilier', technique: 'technique', lumieres: 'lumières', effets: 'effets', sons: 'sons', collisions: 'collisions', saisons: 'saison', decor: 'décor' };
function listerNiveaux() {
  const D = $('niveaux'); D.textContent = '';
  const n = new Map(); for (const e of index.values()) if (e.info?.modele || e.info?.pieces) n.set(e.n, (n.get(e.n) || 0) + 1);
  const par = Map.groupBy([...niveaux.values()].filter((x) => n.get(x.chemin)), (x) => x.lieu);
  const basculer = (chemins, on) => { isole = null; for (const c of chemins) if (on) caches.delete(c); else caches.add(c); appliquerAffichage(); nettoyerChoix(); listerNiveaux(); };
  for (const [lieu, l] of [...par].sort((a, b) => propre(a[0]).localeCompare(propre(b[0])))) {
    const chemins = l.map((x) => x.chemin), vus = chemins.filter(niveauVisible).length, seul = l.length === 1;
    const c = el('input', { type: 'checkbox', checked: vus === l.length, indeterminate: vus > 0 && vus < l.length, ariaLabel: `Afficher ${propre(lieu)}` }); c.onchange = () => basculer(chemins, c.checked);
    const fleche = el('button', { className: 'fleche', textContent: seul ? '' : ouverts.has(lieu) ? '▾' : '▸', ariaLabel: 'Détail des niveaux', disabled: seul }); fleche.onclick = () => { if (!ouverts.delete(lieu)) ouverts.add(lieu); listerNiveaux(); };
    const b = el('button', { className: 'ligne', title: 'Sélectionner cet ensemble' }, el('span', { textContent: propre(lieu) }), el('small', { textContent: nombre(chemins.reduce((a, x) => a + (n.get(x) || 0), 0)) })); b.onclick = () => prendreNiveaux(niveauxDuLieu(lieu));
    const s = el('button', { className: 'fin', textContent: 'Seul', title: 'Ne montrer que cet ensemble' }); s.onclick = () => isoler(propre(lieu), niveauxDuLieu(lieu));
    D.append(el('div', { className: 'rangee' }, c, fleche, b, s));
    if (!seul && ouverts.has(lieu)) for (const x of l.sort((p, q) => p.nom.localeCompare(q.nom))) {
      const k = el('input', { type: 'checkbox', checked: niveauVisible(x.chemin), ariaLabel: `Afficher ${x.nom}` }); k.onchange = () => basculer([x.chemin], k.checked);
      const y = el('button', { className: 'ligne', title: `${x.nom} : sélectionner ce niveau` }, el('span', { textContent: `${ROLES[x.role]} : ${propre(x.nom)}` }), el('small', { textContent: nombre(n.get(x.chemin)) })); y.onclick = () => prendreNiveaux([x.chemin]);
      D.append(el('div', { className: 'rangee sous' }, k, y));
    }
  }
}

// ---------------------------------------------------------------- panneau des lieux

let lieux = [], cote = 5000, plan = { x: 0, y: 0, e: 1 }, casesPlan = new Map();
const propre = (n) => n.replace(/^TECH_LOC_(.*)/i, '$1 technique').replace(/^(SUB|LOC)_/i, '').replace(/_/g, ' ');
function famille(l) {
  if (/\/Hogsmeade\//.test(l.chemin)) return 'Pré-au-Lard'; if (/\/Environment\/Hogwarts\//.test(l.chemin)) return 'Poudlard';
  if (/\/Levels\/Overland\//.test(l.chemin)) return 'Environs'; return 'Autres';
}
function listerLieux() {
  const q = $('qlieu').value.toLowerCase().split(/\s+/).filter(Boolean), francais = chercheur($('qlieu').value, true), L = $('lieux'); L.textContent = '';
  const vus = lieux.filter((l) => l.carte === carte && q.every((m) => l.nom.toLowerCase().includes(m) || propre(l.nom).toLowerCase().includes(m) || propre(l.lieu).toLowerCase().includes(m)) || l.carte === carte && q.length && francais(l.nom));
  const par = Map.groupBy(vus, famille);
  for (const f of ['Poudlard', 'Pré-au-Lard', 'Environs', 'Autres']) {
    const g = par.get(f); if (!g) continue;
    const ensembles = [...Map.groupBy(g, (l) => l.lieu)].sort((a, b) => propre(a[0]).localeCompare(propre(b[0])));
    L.append(el('div', { className: 'groupe', textContent: `${f} (${ensembles.length})` }));
    for (const [nom, l] of ensembles.slice(0, q.length ? 300 : 80)) {
      const p = l.reduce((a, b) => (b.n > a.n ? b : a));
      const grotte = l.some((x) => x.grotte) && (l.find((x) => x.role === 'interieur') ?? p); // cachee du dehors, comme dans le jeu : on y entre
      const b = el('button', { className: 'ligne', title: grotte ? 'Grotte sous le château : le jeu ne la montre que de l\'intérieur. Clique pour y entrer.' : l.map((x) => x.nom).join(', ') }, el('span', { textContent: propre(nom) + (grotte ? ' (grotte)' : '') }), el('small', { textContent: nombre(l.reduce((a, x) => a + x.n, 0)) })); b.onclick = () => (grotte ? entrer(grotte) : aller(p.x, p.y));
      const s = el('button', { className: 'fin', textContent: 'Seul', title: 'Ouvrir ce lieu en entier, sans ce qui l\'entoure' }); s.onclick = async () => { await aller(p.x, p.y); await isoler(propre(nom), niveauxDuLieu(nom)); };
      L.append(el('div', { className: 'rangee' }, b, s));
      if (q.length) for (const x of l.filter((k) => k.role === 'interieur').sort((k, m) => k.nom.localeCompare(m.nom))) { const i = el('button', { className: 'ligne', title: `Entrer dans ${x.nom}` }, el('span', { textContent: `Entrer : ${propre(x.nom).replace(/ INT$/i, '')}` })); i.onclick = () => entrer(x); L.append(el('div', { className: 'rangee sous' }, i)); }
    }
    if (!q.length && ensembles.length > 80) L.append(el('p', { className: 'petit', style: 'padding:4px 8px', textContent: `${ensembles.length - 80} autres : utilise la recherche.` }));
  }
  if (!vus.length) L.append(el('p', { className: 'petit', style: 'padding:8px', textContent: 'Aucun lieu trouvé.' }));
}
/** Place la camera a l'interieur d'une piece : la ou il y a le plus de mobilier, tournee vers le plus grand espace libre. */
const entrer = essayer(async (l) => {
  await aller(l.x, l.y);
  if (l.grotte) await isoler(propre(l.lieu), niveauxDuLieu(l.lieu)); else await completer([l.chemin]); // le jeu coupe l'exterieur dans une grotte
  const p = parNiveaux([l.chemin]).map((id) => versScene(fiche(id).t)[0]);
  if (!p.length) return;
  let mieux = 0; const c = new THREE.Vector3();
  for (const a of p) { const v = p.filter((b) => Math.hypot(a.x - b.x, a.z - b.z) < 6 && Math.abs(a.y - b.y) < 2.5); if (v.length > mieux) { mieux = v.length; c.set(0, 0, 0); for (const b of v) c.addScaledVector(b, 1 / v.length); } }
  scene.updateMatrixWorld();
  const cibles = [...tousLots()].filter((im) => im.visible), o = new THREE.Vector3(), d = new THREE.Vector3();
  const libre = (x, y, z, dx, dy, dz) => { rayon3.set(o.set(x, y, z), d.set(dx, dy, dz)); const t = rayon3.intersectObjects(cibles, false)[0]?.distance ?? 60; return Math.min(t, 60); };
  // Autour de ce point, l'endroit le plus degage qui reste couvert, clos de murs et pose sur un sol.
  let choisi = null;
  for (let a = -9; a <= 9; a += 3) for (let b = -9; b <= 9; b += 3) {
    const x = c.x + a, z = c.z + b, bas = libre(x, c.y + 1.5, z, 0, -1, 0), y = c.y + 1.5 - bas + 2.4;
    if (bas > 8 || libre(x, y, z, 0, 1, 0) > 30) continue;
    const tours = Array.from({ length: 16 }, (_, i) => { const t = i * Math.PI / 8; return [Math.cos(t), Math.sin(t), libre(x, y, z, Math.cos(t), 0, Math.sin(t))]; });
    if (tours.filter((t) => t[2] < 30).length < 13 || tours.some((t) => t[2] < 0.6)) continue;
    const note = tours.reduce((n, t) => n + Math.min(t[2], 12), 0) - Math.hypot(a, b);
    if (!choisi || note > choisi.note) choisi = { note, x, y, z, tours };
  }
  if (!choisi) { camera.position.set(c.x, c.y + 2, c.z); return; }
  const { x, y, z, tours } = choisi, face = (t) => tours.find((u) => t[0] * u[0] + t[1] * u[1] < -0.99)[2], borne = (v) => Math.min(v, 25);
  const [dx, dz, devantLibre] = tours.reduce((a, b) => (borne(b[2]) + borne(face(b)) > borne(a[2]) + borne(face(a)) ? b : a)), recul = Math.max(0, Math.min(8, face([dx, dz]) - 1)), loin = Math.min(devantLibre, 8);
  camera.position.set(x - dx * recul, y, z - dz * recul); camera.lookAt(x + dx * loin, y - 1.6, z + dz * loin);
});
function preparerPlan() {
  casesPlan = new Map();
  for (const l of lieux) if (l.carte === carte) for (const [x, y] of l.cases) { const k = x + ',' + y; casesPlan.set(k, (casesPlan.get(k) || 0) + 1); }
  const X = [], Y = []; for (const k of casesPlan.keys()) { const [x, y] = k.split(',').map(Number); X.push(x); Y.push(y); }
  const q = (a, f) => a.sort((m, n) => m - n)[Math.floor((a.length - 1) * f)] || 0;
  const c = $('plan'), [a, b, d, e] = [q(X, 0.02), q(X, 0.98), q(Y, 0.02), q(Y, 0.98)];
  plan = { x: (a + b + 1) / 2, y: (d + e + 1) / 2, e: Math.max(0.3, Math.min(c.clientWidth / (b - a + 4), c.clientHeight / (e - d + 4))) };
  dessinerPlan();
}
function dessinerPlan() {
  const c = $('plan'), w = c.clientWidth, h = c.clientHeight, r = devicePixelRatio || 1; if (!w) return;
  c.width = w * r; c.height = h * r; const g = c.getContext('2d'); g.scale(r, r);
  const s = Math.max(1, plan.e + 0.4);
  for (const [k, n] of casesPlan) { const [x, y] = k.split(',').map(Number), a = (x - plan.x) * plan.e + w / 2, b = (y - plan.y) * plan.e + h / 2; if (a < -s || b < -s || a > w || b > h) continue; g.fillStyle = `rgba(150,172,158,${Math.min(0.85, 0.12 + Math.log2(1 + n) * 0.12)})`; g.fillRect(a, b, s, s); }
  const [X, Y] = versJeu(camera.position, camera.quaternion, camera.scale); const a = (X / cote - plan.x) * plan.e + w / 2, b = (Y / cote - plan.y) * plan.e + h / 2;
  const d = new THREE.Vector3(0, 0, -1).applyQuaternion(camera.quaternion);
  g.strokeStyle = g.fillStyle = '#ff9a2e'; g.lineWidth = 2; g.beginPath(); g.arc(a, b, 4, 0, 7); g.fill(); g.beginPath(); g.moveTo(a, b); g.lineTo(a + d.x * 14, b + d.z * 14); g.stroke();
}
let glisse = null;
$('plan').onpointerdown = (e) => { glisse = { x: e.offsetX, y: e.offsetY, p: { ...plan }, bouge: false }; $('plan').setPointerCapture(e.pointerId); };
$('plan').onpointermove = (e) => { if (!glisse) return; const a = e.offsetX - glisse.x, b = e.offsetY - glisse.y; if (Math.hypot(a, b) > 4) glisse.bouge = true; if (glisse.bouge) { plan.x = glisse.p.x - a / plan.e; plan.y = glisse.p.y - b / plan.e; dessinerPlan(); } };
$('plan').onpointerup = (e) => { const g = glisse; glisse = null; if (!g || g.bouge) return; const c = $('plan'); aller(((e.offsetX - c.clientWidth / 2) / plan.e + plan.x) * cote, ((e.offsetY - c.clientHeight / 2) / plan.e + plan.y) * cote); };
$('plan').addEventListener('wheel', (e) => { e.preventDefault(); const c = $('plan'), f = Math.exp(-e.deltaY * 0.0015), x = (e.offsetX - c.clientWidth / 2) / plan.e + plan.x, y = (e.offsetY - c.clientHeight / 2) / plan.e + plan.y; plan.e = Math.min(60, Math.max(0.1, plan.e * f)); plan.x = x - (e.offsetX - c.clientWidth / 2) / plan.e; plan.y = y - (e.offsetY - c.clientHeight / 2) / plan.e; dessinerPlan(); }, { passive: false });

let demande = 0;
const visionneuse = creerVisionneuse(forme, matiereDe);
/** Grille d'apercus : chaque vignette ne se dessine qu'une fois visible. Un chemin de modele, ou { cle, titre, dessiner, retirer }. */
function grille(L, chemins, choisirUn, dessiner = visionneuse.vignette, racine = L) {
  L.textContent = ''; const jeton = {}; L.jeton = jeton;
  const vus = new IntersectionObserver((l) => { for (const e of l) if (e.isIntersecting) { vus.unobserve(e.target); const c = e.target.querySelector('canvas'), encore = () => L.jeton === jeton && c.isConnected; if (e.target.dessiner) e.target.dessiner(c, encore).catch(() => { c.dataset.vide = '1'; }); else dessiner(e.target.dataset.c, c, encore); } }, { root: racine, rootMargin: '150px' });
  for (const x of chemins) {
    const c = x.cle ?? x, b = el('button', { className: 'case', title: x.titre ?? c }, el('canvas', { width: 144, height: 144 }), el('span', { textContent: x.titre ?? nomDe(c).replace(/^(SM|SK|MI)_/i, '').replace(/_/g, ' ') }));
    b.dataset.c = c; b.dessiner = x.dessiner; b.onclick = () => choisirUn(c, b); vus.observe(b);
    if (L.id === 'objets') { b.draggable = true; b.ondblclick = () => placerApercu(); b.ondragstart = (e) => { choisirUn(c, b); e.dataTransfer.setData('text/plain', c); e.dataTransfer.effectAllowed = 'copy'; }; }
    L.append(x.retirer ? el('div', { className: 'kit' }, b, el('button', { className: 'fin', textContent: 'Retirer', onclick: x.retirer })) : b);
  }
}
const SORTES = [['', 'Objets'], ['vivants', 'Animés'], ['effets', 'Effets'], ['kits', 'Kits'], ['favoris', 'Favoris'], ['perso', 'À moi']];
let favoris = []; try { favoris = JSON.parse(lire('atelier-favoris', '[]')); } catch { /* liste illisible */ }
for (const [g, t] of SORTES) { const b = el('button', { type: 'button', textContent: t, onclick: () => montrerSorte(g) }); b.dataset.g = g; $('sortes').append(b); }
function montrerSorte(g) {
  $('genreobjet').value = g; for (const b of $('sortes').children) { b.classList.toggle('actif', b.dataset.g === g); b.setAttribute('aria-pressed', b.dataset.g === g); }
  $('seulposes').hidden = g !== ''; $('qobjet').placeholder = { '': 'Chercher un modèle, ex. tonneau, porte', vivants: 'Chercher, ex. hippogriffe', effets: 'Chercher un effet, ex. fumée', kits: 'Chercher un kit', favoris: 'Chercher dans tes favoris', perso: 'Chercher dans tes modèles' }[g]; $('importer').hidden = g !== 'perso';
  chercher();
}
const chercher = essayer(async () => {
  const n = ++demande, genre = $('genreobjet').value, mots = $('qobjet').value.toLowerCase().split(/\s+/).filter(Boolean);
  if (genre === 'kits') { $('objets').className = 'liste cases'; await kits.montrer(); return; }
  let r; const miens = genre === 'perso' || (genre === '' && mots.length && !$('poses').checked) ? (await importes.lister()).filter((m) => mots.every((k) => `${m.nom} ${nomDe(m.chemin)}`.toLowerCase().includes(k))).map((m) => m.chemin) : []; if (n !== demande) return;
  if (genre === 'perso') r = { total: miens.length, modeles: miens }; else if (genre === 'favoris') { const l = favoris.filter(chercheur($('qobjet').value)); r = { total: l.length, modeles: l }; } else for (;;) {
    r = await api(`recherche?genre=${genre}&poses=${genre === '' && $('poses').checked ? 1 : 0}&q=` + encodeURIComponent($('qobjet').value)); if (n !== demande) return;
    if (r.pret !== false) break;
    $('nobjets').textContent = 'Relevé de ce que le jeu place, quelques secondes la première fois…'; await new Promise((x) => setTimeout(x, 500)); if (n !== demande) return;
  }
  if (genre === '' && miens.length) r = { total: r.total + miens.length, modeles: [...miens, ...r.modeles] };
  const reste = r.total > r.modeles.length ? `, les ${r.modeles.length} premiers sont montrés` : '', L = $('objets');
  if (genre === 'effets') {
    L.className = 'liste'; L.textContent = ''; L.jeton = null;
    for (const c of r.modeles) { const b = el('button', { className: 'ligne', title: c, ondblclick: () => placerApercu() }, el('span', { textContent: nomDe(c).replace(/^VFX_NS_/i, '').replace(/_/g, ' ') }), el('small', { textContent: c.split('/').at(-2) })); b.onclick = () => choisirModele(c, b); L.append(b); }
    $('nobjets').textContent = `${pluriel(r.total, 'effet')}${reste}.`; return;
  }
  L.className = 'liste cases'; grille(L, r.modeles, choisirModele);
  $('nobjets').textContent = genre === 'perso' ? importes.resume() : genre === 'favoris' && !favoris.length ? "Aucun favori. L'étoile sous l'aperçu d'un modèle le range ici." : `${pluriel(r.total, 'modèle')}${reste}.`;
});
$('poses').checked = lire('atelier-poses', '') === '1'; $('poses').onchange = () => { retenir('atelier-poses', $('poses').checked ? '1' : ''); chercher(); };

/** Le modele choisi dans la bibliotheque : on le voit tourner, avec sa taille, avant de le placer. */
let apercu = null; // { c, genre, vue }
const choisirModele = essayer(async (c, b) => {
  const genre = $('genreobjet').value, A = $('apercu');
  document.querySelectorAll('#objets .on').forEach((x) => x.classList.remove('on')); b?.classList.add('on');
  if (apercu?.c === c) return;
  apercu?.vue?.arreter(); const ici = apercu = { c, genre, vue: null };
  const grand = el('div', { className: 'grand' }), dit = el('p', { className: 'petit', textContent: genre === 'effets' ? 'Le jeu anime cet effet ; ici, un repère montre où il est.' : 'Lecture…' });
  const etoile = bIcone('etoile', 'Favori', () => { const i = favoris.indexOf(c); if (i < 0) favoris.unshift(c); else favoris.splice(i, 1); retenir('atelier-favoris', JSON.stringify(favoris)); marquer(); if ($('genreobjet').value === 'favoris') chercher(); });
  const marquer = () => { const on = favoris.includes(c); etoile.classList.toggle('actif', on); etoile.title = on ? 'Retirer des favoris' : 'Ajouter aux favoris'; }; marquer();
  const mien = estAMoi(c) ? importes.sous(c) : null;
  A.hidden = false; A.replaceChildren(el('h3', { textContent: nomDe(c).replace(/^(SM|SK|VFX_NS)_/i, '').replace(/_/g, ' '), title: c }), ...(genre === 'effets' ? [] : [grand]), dit,
    el('div', { className: 'rang' }, el('button', { type: 'button', className: 'fort', textContent: remplaces ? 'Remplacer par celui-ci' : 'Placer', onclick: placerApercu }), ...(genre === 'effets' ? [] : mien ? [etoile, ...mien.boutons] : [etoile, bIcone('globe', 'Où le jeu le place', () => ouTrouver(c)), bIcone('fichier', 'Voir le fichier du jeu', () => fichiers.ouvrir(c))]), mien ? '' : bIcone('copie', 'Copier son chemin', () => copierTexte(c))), ...(mien?.notes ?? []));
  if (genre === 'effets') return;
  try {
    const vue = await visionneuse.montrer(c, grand); if (apercu !== ici) { vue.arreter(); return; }
    ici.vue = vue; const t = vue.f.boite.getSize(new THREE.Vector3()); dit.textContent = `${[t.x, t.z, t.y].map((v) => v.toLocaleString('fr', { maximumFractionDigits: 2 })).join(' × ')} m, ${nombre(vue.f.geo.index.count / 3)} triangles`;
  } catch { if (apercu === ici) { grand.remove(); dit.textContent = "Ce modèle n'a rien à afficher."; } }
});
/** Pose le modele choisi, devant toi ou la ou on le lache. */
function placerApercu(point) {
  if (!apercu) return null;
  const { c, genre } = apercu, p = point?.isVector3 ? point : undefined;
  return genre === 'effets' ? viv.creer('effet', { id: c }, p) : remplaces ? remplacerPar(c) : poserNeuf(c, p);
}

/** Liste les endroits du jeu ou un modele est pose. */
const ouTrouver = essayer(async (c) => {
  let r;
  for (let i = 0; ; i++) { r = await api('ou?c=' + encodeURIComponent(c)); if (r.pret) break; if (!i) fenetre(el('h2', { textContent: 'Recherche dans le monde' }), el('p', { className: 'petit', textContent: 'Relevé de tous les niveaux, quelques secondes la première fois.' }), fermer()); if (!$('d').open) return; await new Promise((s) => setTimeout(s, 500)); }
  const l = el('div', { className: 'liste haute' }, ...r.lieux.map((x) => { const b = el('button', { type: 'button', className: 'ligne', title: x.niveau }, el('span', { textContent: `${propre(x.lieu)}${x.carte === 'Overland' ? '' : `, ${propre(x.carte)}`}` }), el('small', { textContent: `${nombre(x.n)} fois` })); b.onclick = essayer(async () => { $('d').close(); await aller(x.x, x.y, x.carte); choisir(fiche(x.cle) ? [x.cle] : []); if (choix.length) centrer(); else { camera.position.y = (x.z - O.z) / 100 + 3; } }); return b; }));
  fenetre(el('h2', { textContent: `Où est ${nomDe(c)} ?` }), el('p', { className: 'petit', textContent: r.total ? `${nombre(r.total)} exemplaires dans ${pluriel(r.lieux.length, 'niveau')}. Clique pour y aller.` : "Le jeu ne le pose dans aucun niveau : il sert peut-être ailleurs, ou n'est pas utilisé." }), l, fermer());
});
const fichiers = creerFichiers({ visionneuse, poserNeuf: (c) => poserNeuf(c), ouTrouver, exporterModele: async (c) => { avis('Export en cours…'); const r = await api('blender', { nom: nomDe(c).toLowerCase().replace(/[^a-z0-9_-]+/g, '-').slice(0, 40), carte, origine: [0, 0, 0], objets: [{ modele: c, habits: '', nom: nomDe(c), niveau: 'Modele', t: [0, 0, 0, 0, 0, 0, 1, 1, 1, 1] }], masques: [], uniques: [], options: { textures: 2048, detail: 0, relief: true, collisions: false, separes: true } }); await api('montrer', { dossier: r.dossier }); avis('Modèle enregistré, son dossier est ouvert.'); } });

// Remplacer : on masque l'ancien, on pose le nouveau au meme pied et dans le meme sens.
let remplaces = null;
function debuterRemplacement() {
  remplaces = [...choix];
  document.querySelector('[data-p=objets]').click(); direRemplacement(); $('qobjet').focus();
}
const direBouton = () => { const b = $('apercu').querySelector('.fort'); if (b) b.textContent = remplaces ? 'Remplacer par celui-ci' : 'Placer'; };
function direRemplacement() {
  const R = $('remplacer'); R.textContent = ''; R.hidden = !remplaces; direBouton();
  if (remplaces) R.append(el('span', { textContent: `Choisis ce qui remplace ${remplaces.length > 1 ? `ces ${nombre(remplaces.length)} objets` : `« ${fiche(remplaces[0])?.nom ?? 'cet objet'} »`}.` }), el('button', { className: 'fin', textContent: 'Annuler', onclick: () => { remplaces = null; direRemplacement(); } }));
}
const remplacerPar = essayer(async (c) => {
  const ids = remplaces.filter((id) => fiche(id) && !modifs.get(id)?.masque), m = await forme(c);
  remplaces = null; direRemplacement();
  if (!m.geo) throw new Error("Ce modèle n'a rien à afficher.");
  const cree = ids.map((id) => {
    const e = fiche(id), b = boiteDe([id]), yaw = angles(e.t)[1], q = versScene([0, 0, 0, ...quaternion(0, yaw, 0), 1, 1, 1])[1];
    const pied = b.isEmpty() ? versScene(e.t)[0] : new THREE.Vector3((b.min.x + b.max.x) / 2, b.min.y, (b.min.z + b.max.z) / 2);
    const centre = m.boite.getCenter(new THREE.Vector3()); centre.y = m.boite.min.y;
    return { id: neuf(), cle: null, t0: null, modele: c, habits: '', classe: 'Ajout', nom: nomDe(c), n: e.n ?? '', g: 'objets', t: versJeu(pied.sub(centre.applyQuaternion(q)), q, new THREE.Vector3(1, 1, 1)), masque: false, collision: e.collision, couche: e.couche };
  });
  modifier([...ids, ...cree.map((e) => e.id)], () => {
    for (const id of ids) { const e = fiche(id); if (e.cle) modifs.set(id, { ...copie(e), masque: true }); else modifs.delete(id); }
    for (const e of cree) modifs.set(e.id, e);
  });
  choisir(cree.map((e) => e.id)); avis(`${pluriel(ids.length, 'objet')} remplacé${ids.length > 1 ? 's' : ''}. Ctrl+Z pour revenir.`);
});
const poserNeuf = essayer(async (c, ou) => {
  const m = await forme(c), p = ou?.clone() ?? devant(); p.y -= m.boite.min.y;
  ajouter([{ modele: c, habits: '', classe: 'Ajout', nom: nomDe(c), n: '', g: 'objets', t: versJeu(p, new THREE.Quaternion(), new THREE.Vector3(1, 1, 1)), collision: true, couche: 'Base' }]);
  $('c').focus();
});

// ---------------------------------------------------------------- fenetres

function fenetre(...contenu) { const d = $('d'); d.textContent = ''; const f = el('form', { method: 'dialog' }, ...contenu); d.append(f); if (!d.open) d.showModal(); d.scrollTop = 0; return f; }
const fermer = (t) => el('button', { type: 'button', textContent: t || 'Fermer', onclick: () => $('d').close() });
const rangee = (...l) => el('div', { className: 'rang' }, ...l);
const confirmer = (texte, oui) => new Promise((r) => {
  let ok = false;
  const f = fenetre(el('p', { style: 'margin:0', textContent: texte }), rangee(el('button', { className: 'fort', textContent: oui }), fermer('Annuler')));
  f.onsubmit = () => { ok = true; }; $('d').addEventListener('close', () => r(ok), { once: true });
});
const ouvrirProjets = essayer(async () => {
  if (aGarder) await garder();
  const l = await api('projets'), sansNom = !projet || projet === BROUILLON, n = el('input', { value: sansNom ? '' : projet, placeholder: 'ma-map', pattern: '[a-z0-9][a-z0-9_\\-]{0,39}', required: true, title: 'Minuscules, chiffres, - et _' });
  const liste = el('div', { className: 'bloc' }, ...l.map((p) => { const b = el('button', { type: 'button', className: 'ligne' }, el('span', { textContent: titreDe(p.nom) }), el('small', { textContent: p.nom === projet ? 'ouvert' : p.date })); b.onclick = () => { $('d').close(); ouvrir(p.nom); }; return b; }));
  const f = fenetre(el('h2', { textContent: 'Projets' }), l.length ? liste : el('p', { className: 'petit', textContent: 'Aucun projet pour le moment.' }), el('label', {}, el('span', { textContent: sansNom ? 'Donner un nom à cette carte' : 'Enregistrer sous un autre nom' }), n), sansNom ? el('p', { className: 'petit', style: 'margin:0', textContent: 'Sans nom, ta carte est gardée dans le brouillon. Donne-lui un nom pour en faire plusieurs.' }) : '',
    rangee(el('button', { className: 'fort', textContent: 'Enregistrer' }), el('button', { type: 'button', textContent: 'Versions précédentes', disabled: !projet, onclick: versions }), el('button', { type: 'button', textContent: 'Nouvelle carte', onclick: () => { $('d').close(); recommencer(); } }), fermer()));
  f.onsubmit = (e) => { if (l.some((p) => p.nom === n.value) && n.value !== projet) { e.preventDefault(); n.setCustomValidity('Ce projet existe déjà : ouvre-le dans la liste.'); n.reportValidity(); n.oninput = () => n.setCustomValidity(''); return; } if (projet === BROUILLON && n.value !== BROUILLON) repris = BROUILLON; nommer(n.value); garder(); };
});
const versions = essayer(async () => {
  if (aGarder) await garder();
  const nom = projet, l = await api('versions?nom=' + nom);
  const L = el('div', { className: 'liste haute' }, ...l.map((v) => { const b = el('button', { type: 'button', className: 'ligne', disabled: v.n < 0 }, el('span', { textContent: v.date }), el('small', { textContent: v.n < 0 ? 'illisible' : pluriel(v.n, 'changement') })); b.onclick = essayer(async () => { $('d').close(); await api('revenir', { nom, version: v.version }); await ouvrir(nom); avis(`Version du ${v.date} rouverte. Celle d'avant est gardée dans la liste.`); }); return b; }));
  fenetre(el('h2', { textContent: `Versions de ${titreDe(nom)}` }), l.length ? el('p', { className: 'petit', textContent: 'Une version toutes les cinq minutes de travail. Clique pour y revenir : la carte actuelle est gardée aussi.' }) : el('p', { style: 'margin:0', textContent: "Pas encore de version précédente : la première arrive après cinq minutes de travail." }), l.length ? L : '', fermer());
});
const recommencer = essayer(async () => {
  if (aGarder) await garder();
  viv.animer(null); vider(); projet = null; repris = null; aRanger = true; retenir('atelier-projet', ''); rafraichir(true);
  $('etatprojet').textContent = 'Nouvelle carte'; avis('Nouvelle carte. La précédente reste dans Projet.');
});
/** Enleve tout de la vue, sans toucher aux projets enregistres. */
function vider() {
  sc.arreter(); choisir([]); for (const id of [...modifs.keys()]) { modifs.delete(id); synchroniser(id); }
  sc.lireProjet({ modifs: [], scenes: [] }); passe.length = futur.length = 0;
}
function nommer(n) { projet = n; retenir('atelier-projet', n); $('etatprojet').textContent = titreDe(n); }
function reprendreCarte(p, nom) {
  marque = { nom, m: p.marque };
  for (const e of p.modifs) modifs.set(e.id, e);
  sc.lireProjet(p);
  passe.length = futur.length = 0; nommer(nom);
}
/** La carte a change dans l'application : on la relit sans bouger la camera. */
async function relire() {
  const nom = projet, p = await api('projet?nom=' + encodeURIComponent(nom)); if (projet !== nom) return;
  clearTimeout(aGarder); aGarder = null; viv.animer(null); vider(); reprendreCarte(p, nom);
  for (const id of modifs.keys()) synchroniser(id);
  rafraichir(true); $('etatprojet').textContent = `${titreDe(nom)} : à jour`;
}
const surveiller = async () => {
  if (!projet || aGarder || depart || marque?.nom !== projet || document.hidden) return;
  try { const nom = projet, r = await api('marque?nom=' + encodeURIComponent(nom)); if (r.marque && projet === nom && !aGarder && marque?.m && r.marque !== marque.m) { await relire(); avis("Changements faits dans l'application : repris."); } } catch { /* la prochaine fois */ }
};
addEventListener('focus', surveiller); setInterval(surveiller, 3000);
const ouvrir = essayer(async (nom) => {
  const p = await api('projet?nom=' + encodeURIComponent(nom));
  if (aGarder && projet !== nom) await garder(); clearTimeout(aGarder); aGarder = null; repris = null; aRanger = false;
  viv.animer(null); vider();
  reprendreCarte(p, nom);
  if (p.lieu) await aller(p.lieu.x, p.lieu.y, p.carte); else for (const id of modifs.keys()) synchroniser(id);
  rafraichir(true); $('etatprojet').textContent = `${titreDe(nom)} : ouvert`;
});
let etat = {};
const ouvrirReglages = () => {
  const murs = el('input', { type: 'checkbox', checked: !etat.garderMurs }), d = etat.distant, ch = (v, o = {}) => el('input', { value: v ?? '', spellcheck: false, autocomplete: 'off', ...o }), lab = (t, c, titre) => el('label', { title: titre || '' }, el('span', { textContent: t }), c);
  const a = ch(etat.ressources, { placeholder: 'C:\\ArcaneMP\\resources' }), b = ch(etat.compte), hote = ch(d?.adresse, { placeholder: '51.75.10.20' }), port = ch(d?.port ?? 22, { type: 'number', min: 1, max: 65535 }), qui = ch(d?.utilisateur, { placeholder: 'root' }), ou = ch(d?.dossier, { placeholder: '/home/arcane/server/resources' }), ue = ch(etat.unreal, { placeholder: 'Pas trouvé sur ce PC. Facultatif.', title: 'Lui seul sait mettre un .glb au format du jeu. Inutile si tu ne poses que des objets du jeu.' });
  const choix = (v, t) => el('label', { className: 'c' }, el('input', { type: 'radio', name: 'lieu', value: v, checked: v === (d ? 'loin' : 'ici') }), el('span', { textContent: t }));
  const dit = el('p', { className: 'petit', role: 'status', textContent: "La connexion passe par le client SSH de Windows, avec une clé. L'Atelier ne te demande jamais ton mot de passe." });
  const distant = () => ({ adresse: hote.value, port: port.value, utilisateur: qui.value, dossier: ou.value });
  const tester = el('button', { type: 'button', textContent: 'Tester la connexion' }), cle = el('button', { type: 'button', textContent: 'Installer la clé', hidden: true });
  tester.onclick = async () => { tester.disabled = true; dit.textContent = 'Connexion…'; try { const r = await api('distant', distant()); dit.textContent = r.message; cle.hidden = !r.cle; if (r.dossier) ou.value = r.dossier; if (r.cle) dit.textContent = "Ton serveur ne connaît pas encore l'Atelier. Clique sur « Installer la clé » : une fenêtre s'ouvre, tu y tapes ton mot de passe une seule fois."; } catch (e) { dit.textContent = e.message; } finally { tester.disabled = false; } };
  cle.onclick = async () => { try { const r = await api('distant', { ...distant(), installer: true }); dit.textContent = r.fenetre ? 'Tape ton mot de passe dans la fenêtre qui vient de s’ouvrir, puis clique de nouveau sur « Tester la connexion ».' : 'Ajoute cette ligne à ~/.ssh/authorized_keys sur ton serveur : ' + r.publique; } catch (e) { dit.textContent = e.message; } };
  const loin = el('div', { className: 'bloc' }, el('div', { className: 'g2' }, lab('Adresse ou IP', hote), lab('Port SSH', port)), lab('Utilisateur', qui), lab('Dossier resources sur le serveur', ou), rangee(tester, cle), dit), ici = el('div', { className: 'bloc' }, lab('Dossier de ton serveur (celui de server.json), ou son dossier resources', a));
  const f = fenetre(el('h2', { textContent: 'Réglages' }), el('div', { className: 'bloc' }, el('span', { textContent: 'Mon serveur Arcane MP est' }), choix('ici', 'sur ce PC'), choix('loin', 'sur une autre machine, en SFTP / SSH')), ici, loin, lab('Ton accountId (pour les commandes en jeu)', b), lab("Dossier d'Unreal Engine 4.27, pour tes modèles importés", ue), el('label', { className: 'c', title: 'Le jeu pose des murs invisibles autour de certains meubles. Sans ça, ils bloqueraient encore les joueurs.' }, murs, el('span', { textContent: 'Retirer aussi les murs invisibles sous ce que je déplace ou masque' })), el('p', { className: 'petit', textContent: `Jeu : ${etat.jeu}` }), rangee(el('button', { className: 'fort', textContent: 'Enregistrer' }), fermer()));
  const regler = () => { const l = f.elements.lieu.value === 'loin'; loin.hidden = !l; ici.hidden = l; }; f.onchange = regler; regler();
  f.onsubmit = async (e) => { e.preventDefault(); try { etat = await api('reglages', { ressources: a.value, compte: b.value, garderMurs: !murs.checked, unreal: ue.value, distant: f.elements.lieu.value === 'loin' ? distant() : null }); $('d').close(); avis('Réglages enregistrés'); } catch (x) { console.error(x); avis(x.message, true); dit.textContent = x.message; } };
};

// ---------------------------------------------------------------- export

/** Ce que le serveur doit ecrire pour ces objets, un element par modele place. */
function elements(ids) {
  const l = [];
  for (const id of ids) {
    const e = fiche(id);
    if (!e || e.masque || e.vif) continue; // un personnage ou une lampe n'est pas un modele a retoucher
    const origine = e.cle && index.get(id)?.info;
    for (const m of morceauxDe(e)) l.push({ cle: e.cle, id: e.cle ? null : e.id, classe: e.classe, modele: m.modele, habits: m.habits, nom: nomDe(m.modele), niveau: niveaux.get(e.n)?.nom || e.n?.split('/').pop() || 'Ajouts', t: m.ou.t, t0: e.cle ? m.ou.t0 ?? (m.morceau < 0 ? origine?.t : origine?.pieces?.[m.morceau]?.t) ?? m.ou.t : null, morceau: m.morceau < 0 ? null : m.morceau, libre: !e.collision });
  }
  return l;
}
/** Objets du jeu masques dans les niveaux exportes : Blender ne les voit pas, mais doit continuer a les masquer. */
function masquesDe(ids) { const n = new Set(ids.map((id) => modifs.get(id)?.n ?? index.get(id)?.n)); return [...modifs.values()].filter((e) => e.masque && e.cle && n.has(e.n)).map((e) => e.cle); }
const solsVisibles = () => lots.flatMap((l) => l.groupe.children).filter((o) => o.userData.sol && familleVisible(o.userData.g, o.userData.n)).map((o) => ({ id: o.userData.id, nom: o.userData.nom, niveau: niveaux.get(o.userData.n)?.nom || 'Terrain', t: o.userData.t }));

function exporter(quoi) {
  const radio = (nom, valeur, texte, on, off) => { const i = el('input', { type: 'radio', name: nom, value: valeur, checked: on, disabled: off }); return el('label', { className: 'c' }, i, el('span', { textContent: texte })); };
  const affiches = [...tousIds()].filter(visible), n = new Set([...modifs.values()].filter((e) => e.cle || !e.masque).map((e) => e.id).concat(sc.liste.flatMap(sc.participants))).size;
  const defaut = quoi || (choix.length ? 'selection' : n ? 'projet' : 'affiche');
  const Q = el('fieldset', {}, el('legend', { textContent: 'Quoi' }), radio('quoi', 'selection', `La sélection (${pluriel(choix.length, 'objet')})`, defaut === 'selection', !choix.length), radio('quoi', 'affiche', `Tout ce qui est affiché (${pluriel(affiches.length, 'objet')})`, defaut === 'affiche', !affiches.length), radio('quoi', 'projet', `Mes changements (${nombre(n)})`, defaut === 'projet', !n));
  const V = el('fieldset', {}, el('legend', { textContent: 'Vers' }), radio('vers', 'scene', 'Blender : une scène modifiable, chaque objet à sa place (.glb)', defaut !== 'projet'), radio('vers', 'separes', 'Blender : un fichier par modèle (.glb)', false), radio('vers', 'arcane', etat.ressources || etat.distant ? 'Arcane MP : envoyer sur mon serveur' : 'Arcane MP : ressource de serveur avec mes changements', defaut === 'projet', !n));
  const opt = (k, titre, l, d) => { const s = el('select', { name: k }, ...l.map(([v, t]) => el('option', { value: v, textContent: t, selected: v === d }))); return el('label', {}, el('span', { textContent: titre }), s); };
  const cas = (k, t, on) => el('label', { className: 'c' }, el('input', { type: 'checkbox', name: k, checked: on }), el('span', { textContent: t }));
  const B = el('fieldset', {}, el('legend', { textContent: 'Contenu pour Blender' }), el('div', { className: 'g2' }, opt('textures', 'Textures', [['0', 'Aucune'], ['512', '512 px'], ['1024', '1024 px'], ['2048', '2048 px'], ['8192', "Taille d'origine"]], '1024'), opt('detail', 'Détail', [['0', 'Maximum'], ['1', 'Moyen'], ['2', 'Léger']], '0')),
    cas('relief', 'Relief, brillance et métal', true), cas('collisions', 'Collisions, dans une collection à part', false), cas('terrain', 'Terrain et chemins affichés, comme repère', defaut === 'affiche'));
  const nom = el('input', { name: 'nom', value: projet && projet !== BROUILLON ? projet : 'ma-map', pattern: '[a-z0-9][a-z0-9_\\-]{0,39}', required: true, title: 'Minuscules, chiffres, - et _' });
  const go = el('button', { className: 'fort', textContent: 'Exporter' }), etape = el('p', { className: 'petit', role: 'status' });
  const f = fenetre(el('h2', { textContent: 'Exporter' }), Q, V, B, el('label', {}, el('span', { textContent: 'Nom' }), nom), etape, rangee(go, fermer('Annuler')));
  const regler = () => { const arcane = f.elements.vers.value === 'arcane'; B.disabled = arcane; B.style.display = arcane ? 'none' : ''; if (arcane) f.elements.quoi.value = 'projet'; Q.disabled = arcane; f.elements.terrain.disabled = f.elements.vers.value !== 'scene'; };
  f.onchange = regler; regler();
  f.onsubmit = async (ev) => {
    ev.preventDefault(); go.disabled = true;
    const v = f.elements.vers.value, q = f.elements.quoi.value;
    const suivi = setInterval(async () => { try { etape.textContent = (await api('avancement')).texte; } catch { /* la reponse dira tout */ } }, 500);
    try { if (v === 'arcane') await versArcane(nom.value); else await versBlender(nom.value, q === 'selection' ? choix : q === 'affiche' ? affiches : [...modifs.keys()], f.elements, v === 'separes'); } catch (e) { console.error(e); etape.textContent = ''; avis(e.message, true); go.disabled = false; } finally { clearInterval(suivi); }
  };
}

async function versBlender(nom, ids, o, separes) {
  const objets = elements(ids);
  const r = await api('blender', { nom, carte, origine: [O.x, O.y, O.z], objets, masques: masquesDe(ids), uniques: !separes && o.terrain.checked ? solsVisibles() : [], options: { textures: +o.textures.value, detail: +o.detail.value, relief: o.relief.checked, collisions: o.collisions.checked, separes } });
  fenetre(el('h2', { textContent: 'Prêt pour Blender' }), el('p', { style: 'margin:0', textContent: separes ? `${pluriel(r.n, 'modèle')} dans un dossier.` : `${pluriel(r.n, 'objet')}, ${r.mo.toFixed(r.mo < 10 ? 1 : 0)} Mo.` }), el('p', { className: 'petit', textContent: r.chemin }),
    r.nrates ? el('p', { className: 'petit', textContent: `${pluriel(r.nrates, 'élément')} illisible${r.nrates > 1 ? 's' : ''} : ${r.rates.join(', ')}` }) : '',
    el('p', { style: 'margin:0', textContent: separes ? 'Dans Blender : Fichier > Importer > glTF 2.0.' : "Dans Blender, panneau HL Map (touche N) : « Ouvrir une scène de l'Atelier ». Sans l'addon : Fichier > Importer > glTF 2.0." }),
    rangee(el('button', { type: 'button', className: 'fort', textContent: 'Ouvrir le dossier', onclick: essayer(() => api('montrer', { dossier: r.dossier })) }), fermer()));
}
/** Attend que le serveur de jeu dise ce qu'il a fait de la carte. */
async function suivre(nom, envoi, ligne, murs) {
  const dire = (t, mal) => { if (ligne) ligne.textContent = t; else avis(t, mal); };
  dire(ligne ? 'En attente du serveur…' : 'Carte envoyée, en attente du serveur…');
  for (let i = 0; i < (ligne ? 400 : 12); i++) {
    await new Promise((r) => setTimeout(r, 1000));
    if (ligne && !ligne.isConnected) return;
    let r; try { r = await api('envoi?nom=' + nom); } catch { return; }
    if (r.envoi !== envoi) continue;
    const mal = r.erreurs.length, texte = `Le serveur a chargé la carte : ${pluriel(r.places, 'élément')} en place${r.masques ? `, ${pluriel(r.masques, 'objet')} du jeu masqué${r.masques > 1 ? 's' : ''}${murs ? `, dont ${pluriel(murs, 'mur')} invisible${murs > 1 ? 's' : ''}` : ''}` : ''}${r.scenes ? `, ${pluriel(r.scenes, 'scène')}` : ''}.`;
    if (r.attente) { dire(`${texte} Tes modèles ne sont pas encore distribués : tape ensure ${nom} dans la console du serveur, puis ferme le jeu et reconnecte-toi, dans cet ordre.`, true); return; }
    dire(mal ? `${texte} ${pluriel(mal, 'élément')} refusé${mal > 1 ? 's' : ''} : ${r.erreurs.slice(0, 5).join(', ')}` : texte, !!mal);
    return;
  }
  if (!ligne) avis(`Carte envoyée, mais le serveur n'a pas répondu. S'il tourne, tape ensure ${nom} dans sa console.`, true);
}
/** Un seul bouton : exporte avec les derniers reglages, et le serveur recharge la carte tout seul. */
const envoyer = essayer(async () => {
  if (!etat.ressources && !etat.distant) { fenetre(el('h2', { textContent: 'Où est ton serveur ?' }), el('p', { style: 'margin:0', textContent: "Indique dans les Réglages où se trouve ton serveur Arcane MP : un dossier de ce PC, ou une autre machine en SFTP. Ensuite, ce bouton y enverra ta carte en un clic, et le serveur la rechargera tout seul." }), rangee(el('button', { type: 'button', className: 'fort', textContent: 'Ouvrir les Réglages', onclick: () => { $('d').close(); ouvrirReglages(); } }), fermer('Plus tard'))); return; }
  if (!sc.base.size && !sc.liste.length && !voyant.aEnvoyer()) throw new Error('Rien à envoyer : ta carte est vide.'); // videe apres un envoi, elle part quand meme : le serveur enleve tout
  if (!projet || projet === BROUILLON) { exporter('projet'); return; } // il lui faut un nom
  await versArcane(projet, true);
});
$('envoyer').onclick = envoyer;
const plusDesAutres = (p) => p && Object.fromEntries(Object.entries(p).filter(([k]) => ['vu', 'charge', 'monde'].includes(k))); // une invite ou un son ne se repete pas a chaque morceau
async function versArcane(nom, discret, sansModeles) {
  if (projet === BROUILLON && nom !== BROUILLON) repris = BROUILLON;
  if (projet !== nom) { if ((await api('projets')).some((p) => p.nom === nom)) throw new Error(`Un projet « ${nom} » existe déjà : choisis un autre nom, ou ouvre-le.`); nommer(nom); }
  await garder();
  if (etat.distant) avis(`Envoi vers ${etat.distant.adresse}…`);
  const s = sc.pourArcane(), tous = [...sc.base.values()].filter((e) => !s.pris.has(e.id)), verrous = portes.verrous(tous), l = tous.filter((e) => !(e.verrou && portes.aSaPlace(e))), objets = s.objets, renvois = new Map(), vivants = l.filter((e) => e.vif && !e.masque).map(viv.element);
  for (const e of l) if (!e.masque && !e.vif) { const refs = new Map(); renvois.set(e.id, refs); for (const m of morceauxDe(e)) { const ref = `o${objets.length}`; refs.set(m.morceau, ref); objets.push({ ref, nom: m.morceau < 0 ? e.nom : nomDe(m.modele), modele: m.modele, habits: m.habits, t: m.ou.t, collision: e.collision, couche: e.couche, plus: refs.size === 1 ? e.plus : plusDesAutres(e.plus) }); } }
  const battantes = await portes.pourArcane(l, renvois);
  const r = await api('exporter', { nom, carte, cacher: [...l.filter((e) => e.cle).map((e) => e.cle), ...s.cacher], objets, vivants, scenes: s.scenes, portes: battantes, verrous, sansModeles });
  if (r.aConvertir) { importes.aConvertir(r, (sans) => { if (projet === nom) essayer(() => versArcane(nom, discret, sans))(); else avis(`Modèles de « ${nom} » convertis. Rouvre cette carte pour l'envoyer.`); }); return; }
  retenir('atelier-envoi', nom); voyant.voir();
  if (etat.relais) { avis('Carte déposée dans ton dossier. Ce dossier n’est pas celui d’un serveur : à toi de la faire suivre.'); if (discret) return; }
  else if (discret && r.surServeur && !r.programmes && !r.paquets && !r.invisibles) { suivre(nom, r.envoi, null, r.murs); return; }
  const suivi = el('p', { className: 'petit', role: 'status' });
  fenetre(el('h2', { textContent: r.surServeur ? 'Carte envoyée' : 'Carte exportée' }), el('p', { style: 'margin:0', textContent: ([r.places && `${pluriel(r.places, 'objet')} placé${r.places > 1 ? 's' : ''}`, r.vivants && `${pluriel(r.vivants, 'élément')} vivant${r.vivants > 1 ? 's' : ''}`, r.masques && `${pluriel(r.masques, 'objet')} du jeu masqué${r.masques > 1 ? 's' : ''}${r.murs ? `, dont ${pluriel(r.murs, 'mur')} invisible${r.murs > 1 ? 's' : ''}` : ''}`, s.scenes.length && pluriel(s.scenes.length, 'scène'), (battantes.length + verrous.length) && pluriel(battantes.length + verrous.length, 'porte')].filter(Boolean).join(', ') || 'Rien à placer') + '.' }), s.scenes.length ? el('p', { className: 'petit', textContent: `En jeu : ${s.scenes.map((k) => `/${nom} scene ${k.nom}`).join(', ')}` }) : '', el('p', { className: 'petit', textContent: r.dossier }),
    el('p', { style: 'margin:0', textContent: !r.surServeur ? "Copie ce dossier dans resources sur ton serveur, ou indique son emplacement dans Réglages pour que ce soit automatique." : r.nouveau ? `Première fois : tape refresh puis ensure ${nom} dans la console du serveur, ou relance-le. Ensuite, « Envoyer » suffira.` : r.programmes ? `L'Atelier a évolué : tape une fois ensure ${nom} dans la console du serveur. Ensuite, « Envoyer » suffira.` : r.paquets ? `Tes modèles sont déposés. Deux étapes, dans cet ordre : tape ensure ${nom} dans la console du serveur, puis ferme le jeu et reconnecte-toi. Ton jeu ne télécharge les modèles qu'à la connexion.` : 'Le serveur la recharge tout seul, sans déconnecter personne.' }), r.nouveau && r.paquets ? el('p', { style: 'margin:0', textContent: 'Tes modèles importés arrivent chez chaque joueur à sa connexion : ceux qui sont déjà là doivent se reconnecter.' }) : '', r.invisibles > r.images ? el('p', { className: 'petit', textContent: ((n) => `${pluriel(n, 'modèle')} importé${n > 1 ? 's' : ''} pas encore converti${n > 1 ? 's' : ''} : invisible${n > 1 ? 's' : ''} en jeu pour le moment.`)(r.invisibles - r.images) }) : '', r.images ? el('p', { className: 'petit', textContent: `${pluriel(r.images, 'image')} à toi pas encore convertie${r.images > 1 ? 's' : ''} : en jeu, les objets gardent leur matière d'origine.` }) : '', suivi,
    rangee(r.distant ? '' : el('button', { type: 'button', textContent: 'Ouvrir le dossier', onclick: essayer(() => api('montrer', { dossier: r.dossier })) }), fermer()));
  if (r.surServeur && !etat.relais) suivre(nom, r.envoi, suivi, r.murs);
}

/** Applique ce que l'addon Blender a renvoye. */
const reprendreBlender = essayer(async () => {
  const l = await api('retours');
  if (!l.length) { fenetre(el('h2', { textContent: 'Reprendre de Blender' }), el('p', { style: 'margin:0', textContent: "Aucun retour pour le moment. Dans Blender, panneau HL Map (touche N) : « Renvoyer à l'Atelier »." }), fermer()); return; }
  fenetre(el('h2', { textContent: 'Reprendre de Blender' }), el('div', { className: 'bloc' }, ...l.map((r) => { const b = el('button', { type: 'button', className: 'ligne' }, el('span', { textContent: r.nom }), el('small', { textContent: r.date })); b.onclick = () => { $('d').close(); reprendre(r.nom); }; return b; })), fermer());
});
const reprendre = essayer(async (nom) => {
  const r = await api('retour?nom=' + encodeURIComponent(nom));
  if (r.carte !== carte) throw new Error('Ce retour concerne une autre carte du jeu.');
  const ids = [...new Set([...r.objets.map((o) => o.cle), ...r.supprimes, ...r.ajouts.map((a) => a.id).filter(Boolean), ...r.ajoutsSupprimes])], ajouts = r.ajouts.map((a) => ({ ...a, id: a.id || neuf() }));
  modifier([...new Set([...ids, ...ajouts.map((a) => a.id)])], () => {
    for (const o of r.objets) {
      const e = copie(fiche(o.cle)) ?? { id: o.cle, cle: o.cle, modele: o.modele, habits: o.habits, classe: o.classe, nom: nomDe(o.modele || o.pieces[0].modele), n: '', g: 'objets', t0: o.t0, collision: true, couche: 'Base' };
      e.masque = false; e.t = o.t;
      if (o.pieces) { e.partiel = o.partiel || undefined; e.pieces = o.pieces.map((p) => ({ modele: p.modele, habits: p.habits || '', g: 'objets', t: p.t, t0: p.t0 })); }
      modifs.set(o.cle, e);
    }
    for (const c of r.supprimes) modifs.set(c, { ...(copie(fiche(c)) ?? { id: c, cle: c, modele: '', habits: '', classe: '', nom: c.split(':').pop(), n: '', t: [0, 0, 0, 0, 0, 0, 1, 1, 1, 1], t0: [0, 0, 0, 0, 0, 0, 1, 1, 1, 1], collision: true, couche: 'Base' }), masque: true });
    for (const id of r.ajoutsSupprimes) modifs.delete(id);
    for (const a of ajouts) modifs.set(a.id, { ...(copie(modifs.get(a.id)) ?? { cle: null, t0: null, classe: 'Ajout', n: '', g: 'objets', masque: false, collision: true, couche: 'Blender' }), id: a.id, modele: a.modele, habits: a.habits || '', nom: a.nom, t: a.t, pieces: undefined });
  });
  avis(`Retour de Blender : ${pluriel(r.deplaces, 'objet')} déplacé${r.deplaces > 1 ? 's' : ''}, ${pluriel(r.ajouts.length, 'ajout')}, ${pluriel(r.supprimes.length, 'suppression')}.${r.propres ? ` ${pluriel(r.propres, 'modèle')} à toi ou retouchés s'exportent depuis Blender.` : ''}`);
});

function raccourcis() {
  const bloc = (titre, l) => { const d = el('dl'); for (const [k, t] of l) d.append(el('dt', {}, el('kbd', { textContent: k })), el('dd', { textContent: t })); return el('div', { className: 'bloc' }, el('h3', { textContent: titre }), d); };
  fenetre(el('h2', { textContent: 'Raccourcis' }),
    bloc('Se déplacer', [['Clic droit maintenu', 'regarder autour'], ['Z Q S D', 'se déplacer'], ['A / E', 'descendre / monter'], ['Maj', 'aller plus vite'], ['Molette', 'avancer ; avec le clic droit : vitesse'], ['Double-clic au loin', 'aller à cet endroit'], ['F', 'centrer sur la sélection'], ['O', 'vue de dessus, sans plafond'], ['P', 'se promener à pied']]),
    bloc('Choisir', [['Clic', 'sélectionner selon le menu « Clic »'], ['Double-clic', 'prendre le bâtiment ou lieu entier'], ['Clic gauche glissé', 'sélectionner dans un cadre'], ['Maj + clic ou cadre', 'ajouter à la sélection'], ['H', 'montrer les hitbox']]),
    bloc('Modifier', [['V 1 2 3', 'sélectionner, déplacer, tourner, taille'], ['L', 'poignées en global ou en local'], ['M', 'aimant'], ['G', 'poser au sol'], ['Maj + glisser une flèche', 'déplacer une copie'], ['Suppr', 'masquer ou supprimer'], ['Ctrl+D', 'dupliquer'], ['Ctrl+C / X / V', 'copier, couper, coller'], ['Ctrl+Z / Y', 'annuler, rétablir'], ['Ctrl+O / S', 'ouvrir, enregistrer']]),
    bloc('Scènes et trajets', [['Espace', 'lire ou arrêter la scène'], ['Entrée', 'finir un trajet']]), fermer());
}
const enregistrer = () => (projet && projet !== BROUILLON ? garder().then(() => avis(`« ${projet} » enregistré.`)) : ouvrirProjets());
const onglet = (p, f) => { document.querySelector(`[data-p=${p}]`).click(); f?.(); };
const vivant = (g) => onglet('vivants', () => { $('genrevif').value = g; $('genrevif').onchange(); $('qvif').focus(); });
const allerA = () => {
  const c = el('input', { placeholder: '358000, -462000, -41000', ariaLabel: 'Coordonnées du jeu', required: true }), [x, y, z] = versJeu(camera.position, camera.quaternion, camera.scale);
  const f = fenetre(el('h2', { textContent: 'Aller à des coordonnées' }), el('label', {}, el('span', { textContent: 'X, Y et Z du jeu, en centimètres (Z au choix)' }), c), el('p', { className: 'petit', textContent: `Tu es en ${[x, y, z].map((v) => v.toFixed(0)).join(', ')}.` }), rangee(el('button', { className: 'fort', textContent: 'Y aller' }), fermer('Annuler')));
  f.onsubmit = (e) => { const n = c.value.match(/-?\d+(\.\d+)?/g)?.map(Number); if (!n || n.length < 2) { e.preventDefault(); c.setCustomValidity('Il faut au moins X et Y.'); c.reportValidity(); c.oninput = () => c.setCustomValidity(''); return; } allerPoint(n); };
};
const allerPoint = (n) => aller(n[0], n[1]).then(() => { if (n[2] !== undefined) { camera.position.set(0, (n[2] - O.z) / 100 + 2, 4); camera.lookAt(0, (n[2] - O.z) / 100, 0); } });
const menuAjouter = () => [{ t: 'Objet du jeu…', f: () => onglet('objets', () => { montrerSorte(''); $('qobjet').focus(); }) }, { t: 'Objet animé…', f: () => onglet('objets', () => montrerSorte('vivants')) }, { t: 'Effet…', f: () => onglet('objets', () => montrerSorte('effets')) }, { t: 'Un de mes kits…', f: () => onglet('objets', () => montrerSorte('kits')) }, { t: 'Un modèle à moi (.glb)…', f: () => onglet('objets', () => montrerSorte('perso')) }, null,
  { t: 'Personnage…', f: () => vivant('personnage') }, { t: 'Créature ou animal…', f: () => vivant('creature') }, { t: 'Ennemi ou allié…', f: () => vivant('ennemi') }, null,
  { t: 'Lumière…', f: () => vivant('lumiere') }, { t: 'Son…', f: () => vivant('son') }, null, { t: 'Texte flottant', f: () => viv.creer('autre', { id: 'texte', nom: 'Texte flottant' }) }, { t: 'Zone', f: () => viv.creer('autre', { id: 'zone-boite', nom: 'Zone carrée' }) }, { t: 'Mur invisible', f: () => viv.creer('autre', { id: 'mur', nom: 'Mur invisible' }) }, { t: 'Point nommé', f: () => viv.creer('autre', { id: 'point', nom: 'Point nommé' }) }];
creerMenus({
  fichier: () => [{ t: 'Nouvelle carte', f: () => recommencer() }, { t: 'Ouvrir…', k: 'Ctrl+O', f: ouvrirProjets }, { t: 'Enregistrer', k: 'Ctrl+S', f: enregistrer }, { t: 'Versions précédentes…', f: () => versions(), off: !projet }, null,
    { t: 'Envoyer au serveur', f: () => envoyer() }, { t: 'Où en est mon serveur…', f: () => voyant.ouvrir() }, null, { t: 'Exporter vers Blender…', f: () => exporter() }, { t: 'Reprendre de Blender…', f: () => reprendreBlender() }, { t: 'Importer un modèle ou une image…', f: () => importes.ouvrir() }, null, { t: 'Fichiers du jeu…', f: () => fichiers.ouvrir() }, { t: 'Réglages…', f: () => ouvrirReglages() }],
  edition: () => { const rien = !choix.length, fixe = rien || !choix.every(mobile); return [{ t: 'Annuler', k: 'Ctrl+Z', f: annuler, off: !passe.length }, { t: 'Rétablir', k: 'Ctrl+Y', f: refaire, off: !futur.length }, null, { t: 'Couper', k: 'Ctrl+X', f: () => { copier(); supprimer(); }, off: fixe }, { t: 'Copier', k: 'Ctrl+C', f: copier, off: fixe }, { t: 'Coller', k: 'Ctrl+V', f: coller, off: !presse.length }, { t: 'Dupliquer', k: 'Ctrl+D', f: dupliquer, off: fixe }, { t: 'Masquer ou supprimer', k: 'Suppr', f: supprimer, off: rien }, null,
    { t: 'Poser au sol', k: 'G', f: poserAuSol, off: fixe }, { t: 'Remplacer par…', f: debuterRemplacement, off: fixe || choix.some((id) => modifs.get(id)?.vif) }, { t: 'Enregistrer comme kit…', f: () => kits.enregistrer(choix), off: fixe }, null,
    { t: 'Poignées en global', f: () => regler('world'), on: axes === 'world' }, { t: 'Poignées en local', f: () => regler('local'), on: axes === 'local' }, { t: 'Aimant', k: 'M', f: () => aimanter(), on: $('aimant').classList.contains('actif') }, null, { t: 'Ne rien sélectionner', k: 'Échap', f: () => choisir([]), off: rien }]; },
  ajouter: menuAjouter,
  vue: () => [...Object.entries(VUES).map(([t, v]) => ({ t, f: () => prendreVue(v) })), null, { t: 'Vue de dessus', k: 'O', f: () => regard2.basculerDessus(), on: regard2.dessus }, { t: 'À pied', k: 'P', f: () => regard2.marcher(), on: !!regard2.pied }, { t: 'Fil de fer', f: () => basculer('fil'), on: voir.fil }, null,
    'Textures', ...['256', '512', '1024', '2048'].map((q) => ({ t: `${q} px`, on: $('qtex').value === q, f: () => { $('qtex').value = q; $('qtex').onchange(); } })), null, { t: 'Charger en avançant', on: $('auto').checked, f: () => $('auto').click() }, { t: 'Heure, coupe, lampes, repères…', f: () => onglet('voir') }],
  calques: () => [{ t: 'Hitbox', k: 'H', on: voir.collisions, f: montrerHitbox }, { t: 'Carte complète au loin', on: voir.monde, f: () => basculer('monde') }, { t: 'Limites des niveaux', on: voir.limites, f: () => basculer('limites') }, null, { t: 'Tous les solides', on: voir.solides, f: () => basculer('solides') }, ...FAMILLES.map(([k, t]) => ({ t, on: voir[k], f: () => basculer(k) })), null, { t: 'Niveaux chargés…', f: () => onglet('voir', () => $('niveaux').scrollIntoView()) }],
  aller: () => [{ t: 'Sur la sélection', k: 'F', f: centrer, off: !choix.length }, { t: 'À des coordonnées…', f: allerA }, { t: 'Chercher un lieu…', f: () => onglet('lieux', () => $('qlieu').focus()) }, null, ...RENDEZVOUS.map(([t, m]) => [t, lieux.find((l) => m.test(l.nom))]).filter(([, l]) => l).map(([t, l]) => ({ t, f: () => entrerOuAller(l) })), null, { t: 'Tout afficher', f: () => $('isole').lastChild.click(), off: !isole }],
  aide: () => [{ t: 'Raccourcis', f: raccourcis }, { t: 'Faire une scène', f: () => { if ($('scenes').hidden) $('modescene').click(); avis('Sélectionne des objets, puis « Nouvelle scène » dans le bandeau du bas.'); } }, { t: "Voir une scène d'exemple", f: () => essayer(sc.exemple)() }, { t: "Voir la notice et les nouveautés", f: () => open('https://github.com/J-Gaetan/HL-Mapper', '_blank', 'noopener') }],
});
const RENDEZVOUS = [['Grande Salle', /^SUB_GreatHall_INT$/i], ['Grand Escalier', /^SUB_GrandStaircase_INT$/i], ['Bibliothèque', /^SUB_Library_INT$/i], ['Cour de la Tour de l’Horloge', /^SUB_ClockTowerCourtyard/i], ['Rues de Pré-au-Lard', /SUB_HM_Streets/i], ['Terrain de Quidditch', /Quidditch/i]];
const entrerOuAller = (l) => (l.role === 'interieur' ? entrer(l) : aller(l.x, l.y, l.carte));

// ---------------------------------------------------------------- regarder autrement

/** Premier solide touche par un rayon. solides : seulement ce qui bloque un joueur, pres de la camera. */
let proches = [], prochesVus = 0;
function rayon(o, d, max, solides) {
  rayon3.set(o, d); rayon3.far = max;
  let cibles;
  if (solides) {
    if (performance.now() - prochesVus > 400) {
      prochesVus = performance.now(); const s = new THREE.Sphere(camera.position.clone(), 25);
      proches = [...tousLots()].filter((im) => im.visible && im.userData.b !== false && im.userData.g !== 'vegetation' && im.userData.g !== 'eau' && (!im.isInstancedMesh || !im.boundingSphere || im.boundingSphere.intersectsSphere(s)));
    }
    cibles = proches;
  } else cibles = [...tousLots()].filter((im) => im.visible);
  const h = rayon3.intersectObjects(cibles, false).find((i) => !horsJeu(i)); rayon3.far = Infinity;
  return h ?? null;
}
const regard2 = creerVue({ posees: () => viv.lampes(), scene, camera, rendu, soleil, ciel, rayon, lots, reperes: () => reperes, actif: (ms) => actif(ms), clarte: () => (voir.solides && $('rendu').value === 'textures' ? 1.75 : 1) }); // les textures du jeu sont sombres

// ---------------------------------------------------------------- reperes

const hitbox = creerHitbox({ scene, lots, niveauVisible, masque: (c) => !!modifs.get(c)?.masque, actif: (ms) => actif(ms) });
const reperes = creerReperes({ scene, camera, lots, niveauVisible, masque: (c) => !!modifs.get(c)?.masque, nomNiveau: (n) => niveaux.get(n)?.nom ?? n, actif: (ms) => actif(ms) });

// ---------------------------------------------------------------- scenes

const sc = creerScenes({
  element: (e) => viv.element(e), eclat: (...a) => viv.eclat(...a), get eclats() { return viv.eclats; }, lampes: () => regard2.allumer(),
  monde: scene, actif: (ms) => actif(ms), boiteDe, historique: (a, b) => historique({ photo: [a, b] }),
  camera, rayon, ajouter, formes: (l) => Promise.all(l.map((c) => forme(c))), modifs, copie, change, synchroniser, natif, fiche, bouge, instances, poser, placer, reposer, modifier, choisir, choix: () => choix, rafraichir, morceaux: morceauxDe, fenetre, fermer, confirmer, devant, garder: () => aEnregistrer(), projet: () => projet,
  oublierHistorique: () => { passe.length = futur.length = 0; },
  allerA: async (l) => { // va voir une scene quand elle est loin : la charge, puis se place devant
    if (!l.length) return;
    const c = [0, 1].map((i) => l.reduce((a, e) => a + e.t[i], 0) / l.length), [x, y] = versJeu(camera.position, camera.quaternion, camera.scale);
    if (Math.hypot(c[0] - x, c[1] - y) <= 1500) return;
    if (Math.hypot(c[0] - x, c[1] - y) > +$('rayon').value) await aller(c[0], c[1]);
    const lieux3 = l.map((e) => versScene(e.t)[0]), b = new THREE.Box3().setFromPoints(lieux3), taille = b.getSize(new THREE.Vector3()).length(), d = taille > 30 ? Math.min(40, taille * 0.7) : Math.max(3.5, Math.min(8, taille * 0.5));
    const m = lieux3.reduce((a, v) => a.add(v), new THREE.Vector3()).divideScalar(l.length); m.y = lieux3.map((v) => v.y).sort((p, q) => p - q)[l.length >> 1]; // a hauteur de l'objet du milieu
    // Dans une piece, on recule du cote ou il y a le plus de place, sans traverser les murs.
    const cibles = [...tousLots()].filter((im) => im.visible), oeil = m.clone().add(new THREE.Vector3(0, 1.7, 0)); let place = null, libre = 0;
    for (let k = 0; k < 8; k++) {
      const v = new THREE.Vector3(Math.cos(k * Math.PI / 4), 0.12, Math.sin(k * Math.PI / 4)).normalize(); rayon3.set(oeil, v);
      const h = rayon3.intersectObjects(cibles, false).find((i) => !horsJeu(i)), r = Math.min(d, h ? h.distance - 0.6 : d); if (r > libre) { libre = r; place = v.multiplyScalar(r); }
    }
    if (place) { camera.position.copy(oeil).add(place); camera.lookAt(m.x, m.y - libre * 0.15, m.z); actif(); }
  },
});

// ---------------------------------------------------------------- elements vivants et kits

const viv = creerVivants({
  scene, camera, modifs, copie, fiche, forme, ajouter, modifier, valider, choisir, editer, synchroniser, reposer, placer, visionneuse, devant, choix: () => choix, actif: (ms) => actif(ms), visible: () => voir.vivants !== false, lampes: () => regard2.allumer(), rafraichirFiche: () => inspecteur(),
  poignee: (on) => { if (on) choisir(choix); else poignee.detach(); }, grille: (L, l, f, racine) => grille(L, l, f, undefined, racine),
});
const portes = creerPortes({ morceaux: morceauxDe, forme, bouge, placer, synchroniser: (id) => { poser(id); }, reposer, editer, actif: (ms) => actif(ms) });
const importes = creerImportes({ essayer, fenetre, fermer, confirmer, bIcone, garder, chercher: () => chercher(), montrer: async (c) => { onglet('objets'); montrerSorte('perso'); await new Promise((s) => setTimeout(s, 150)); await choisirModele(c, [...$('objets').children].find((b) => b.dataset.c === c)); } });
$('importer').onclick = () => importes.ouvrir();
const voyant = creerVoyant({ nom: () => projet, fenetre, fermer, envoyer: () => envoyer(), reglages: () => ouvrirReglages(), copier: (t) => copierTexte(t) });
const kits = creerKits({ fiche, copie, boiteDe, morceaux: morceauxDe, fenetre, fermer, confirmer, ajouter, devant, visionneuse, grille: (L, l, f, racine) => grille(L, l, f, undefined, racine) });

// ---------------------------------------------------------------- clavier, souris, boucle

const HAUT = new THREE.Vector3(0, 1, 0), touches = new Set(); let regard = null, vitesse = 12, clic = null;
const c3 = $('c');
c3.addEventListener('contextmenu', (e) => e.preventDefault());
c3.addEventListener('pointerdown', (e) => {
  c3.focus();
  if (e.button === 0 && viv.trace) { const i = viv.prise(e.offsetX, e.offsetY, c3.clientWidth, c3.clientHeight); if (i >= 0) { viv.saisir(i); c3.setPointerCapture(e.pointerId); return; } }
  if (e.button === 2) { regard = { x: e.clientX, y: e.clientY }; c3.setPointerCapture(e.pointerId); } else if (e.button === 0 && !poignee.axis) { regard = null; clic = { x: e.offsetX, y: e.offsetY, cadre: false }; c3.setPointerCapture(e.pointerId); }
});
c3.addEventListener('pointermove', (e) => {
  if (regard) { camera.rotation.y -= (e.clientX - regard.x) * 0.003; camera.rotation.x = Math.max(-1.55, Math.min(1.55, camera.rotation.x - (e.clientY - regard.y) * 0.003)); regard = { x: e.clientX, y: e.clientY }; return; }
  if (viv.trace?.saisi !== undefined) { viv.glisser(auSol(e)); return; }
  if (!clic || poignee.dragging) return;
  if (Math.hypot(e.offsetX - clic.x, e.offsetY - clic.y) > 6) clic.cadre = true;
  if (clic.cadre) Object.assign($('cadre').style, { display: 'block', left: Math.min(clic.x, e.offsetX) + 'px', top: Math.min(clic.y, e.offsetY) + 'px', width: Math.abs(e.offsetX - clic.x) + 'px', height: Math.abs(e.offsetY - clic.y) + 'px' });
});
c3.addEventListener('pointerup', (e) => {
  if (e.button === 2) { regard = null; return; }
  if (viv.trace?.saisi !== undefined) { viv.lacher(); return; }
  const c = clic; clic = null; $('cadre').style.display = 'none';
  if (!c || poignee.dragging || e.button !== 0) return;
  if (viv.trace) { const p = auSol(e); if (p) viv.ajouterPoint(p); else avis('Vise le sol.'); return; }
  if (c.cadre) {
    const l = dansCadre(Math.min(c.x, e.offsetX), Math.min(c.y, e.offsetY), Math.max(c.x, e.offsetX), Math.max(c.y, e.offsetY));
    choisir(e.shiftKey ? [...choix, ...l] : l);
    return;
  }
  const r = reperes.viser(e.offsetX, e.offsetY, c3.clientWidth, c3.clientHeight);
  if (r) { choisir([]); reperes.choisir(r); inspecteur(); return; }
  const v = viser((e.offsetX / c3.clientWidth) * 2 - 1, 1 - (e.offsetY / c3.clientHeight) * 2), mur = voir.collisions && !e.shiftKey && hitbox.viser(rayon3);
  if (mur && (!v || mur.distance < v.point.distanceTo(camera.position) + 0.02)) { choisir([]); reperes.choisir(mur.repere); inspecteur(); return; }
  selectionner(v?.id, e.shiftKey);
});
/** Point vise a la souris, sans tenir compte du personnage dont on trace le trajet. */
const auSol = (e) => { const h = viser((e.offsetX / c3.clientWidth) * 2 - 1, 1 - (e.offsetY / c3.clientHeight) * 2, (i) => i.object.userData.cles?.[i.instanceId] === viv.trace?.id || ['vivants', 'vegetation'].includes(i.object.userData.g)); return h && h.point; };
c3.addEventListener('dblclick', essayer(async (e) => { if (viv.trace) return; const id = viser((e.offsetX / c3.clientWidth) * 2 - 1, 1 - (e.offsetY / c3.clientHeight) * 2)?.id; if (id) { choisir(await etendre(id, 'lieu')); return; } const p = lointainVisible() && monde.viser(rayon3); if (p) { const [X, Y] = versJeu(p, new THREE.Quaternion(), new THREE.Vector3(1, 1, 1)); await aller(X, Y); } })); // au loin : on y va
c3.addEventListener('dragover', (e) => { if (apercu) { e.preventDefault(); e.dataTransfer.dropEffect = 'copy'; } });
c3.addEventListener('drop', (e) => { if (!apercu || e.dataTransfer.getData('text/plain') !== apercu.c) return; e.preventDefault(); const p = viser((e.offsetX / c3.clientWidth) * 2 - 1, 1 - (e.offsetY / c3.clientHeight) * 2, (i) => i.object.userData.g === 'vivants')?.point; placerApercu(p?.clone()); c3.focus(); });
c3.addEventListener('wheel', (e) => { e.preventDefault(); if (regard) { vitesse = Math.min(400, Math.max(1, vitesse * Math.exp(-e.deltaY * 0.001))); return; } camera.position.add(new THREE.Vector3(0, 0, e.deltaY * 0.01 * Math.max(0.5, vitesse / 12)).applyQuaternion(camera.quaternion)); }, { passive: false });
addEventListener('keydown', (e) => {
  if (e.target.matches('input:not([type=checkbox]),select,textarea') || $('d').open || $('fichiers').open) return;
  const k = e.key.toLowerCase();
  if (e.ctrlKey || e.metaKey) {
    const f = { z: e.shiftKey ? refaire : annuler, y: refaire, d: dupliquer, c: copier, v: coller, x: () => { copier(); supprimer(); }, s: enregistrer, o: () => ouvrirProjets() }[k];
    if (f && !(k === 'c' && String(getSelection()))) { e.preventDefault(); f(); }
    return;
  }
  if (viv.trace && ['enter', 'escape', 'delete', 'backspace'].includes(k)) { e.preventDefault(); if (k === 'enter' || k === 'escape') viv.finir(); else viv.retirerPoint(); return; }
  if (e.code === 'Digit1') outil('translate'); else if (e.code === 'Digit2') outil('rotate'); else if (e.code === 'Digit3') outil('scale');
  else if (k === 'f') centrer(); else if (k === 'g') poserAuSol(); else if (k === 'p') regard2.marcher(); else if (k === 'o') regard2.basculerDessus(); else if (k === 'h' && !e.repeat) montrerHitbox(); else if (k === 'l' && !e.repeat) basculerAxes(); else if (k === 'm' && !e.repeat) aimanter(); else if (k === 'v') outil('select');
  else if (e.code === 'Space') { e.preventDefault(); if (sc.courant && !regard2.pied && !e.repeat) { sc.jouerDepuisIci(); return; } } else if (k === 'delete' || k === 'backspace') { if (!sc.effacerVisee()) supprimer(); } else if (k === 'escape') { if (viv.anime) viv.animer(null); else if (regard2.pied) regard2.marcher(false); else choisir([]); }
  touches.add(e.code);
});
addEventListener('keyup', (e) => touches.delete(e.code)); addEventListener('blur', () => { touches.clear(); regard = null; });

let images = 0, imagesVues = 0, avantT = performance.now(), tic = 0, jusque = 0, dessin = 0, derniereVue = '';
/** Garde l'affichage vivant pendant quelques instants. */
const actif = (ms = 1500) => { jusque = Math.max(jusque, performance.now() + ms); };
quandActif(() => actif(400));
for (const e of ['pointerdown', 'pointermove', 'pointerup', 'wheel', 'keydown', 'keyup', 'change', 'click', 'input', 'resize']) addEventListener(e, () => actif(), { capture: true, passive: true });
function boucle(t) {
  const dt = Math.min(0.1, (t - avantT) / 1000); avantT = t;
  const c = c3.parentElement, w = c.clientWidth, h = c.clientHeight, r = rendu.getPixelRatio();
  if (c3.width !== Math.floor(w * r) || c3.height !== Math.floor(h * r)) { rendu.setSize(w, h, false); camera.aspect = w / h; camera.updateProjectionMatrix(); }
  const T = (...l) => l.some((x) => touches.has(x)), v = new THREE.Vector3(T('KeyD', 'ArrowRight') - T('KeyA', 'ArrowLeft'), 0, T('KeyS', 'ArrowDown') - T('KeyW', 'ArrowUp'));
  if (v.lengthSq()) v.normalize();
  if (regard2.pied) { v.applyAxisAngle(HAUT, camera.rotation.y); regard2.pas(v, T('ShiftLeft', 'ShiftRight'), T('Space'), dt); } else {
    if (regard2.dessus) v.applyAxisAngle(HAUT, camera.rotation.y); else v.applyQuaternion(camera.quaternion); // vu de dessus, on glisse a plat
    v.y += T('KeyE') - T('KeyQ');
    if (v.lengthSq()) camera.position.addScaledVector(v, vitesse * (T('ShiftLeft', 'ShiftRight') ? 4 : 1) * dt);
  }
  if (sales.size) reposer();
  viv.pas(t);
  const vue = [...camera.position.toArray(), ...camera.quaternion.toArray(), camera.aspect].join();
  if (vue !== derniereVue) { derniereVue = vue; actif(300); }
  // Rien ne bouge : inutile de redessiner soixante fois par seconde.
  if (!window.atelier.arret && (t < jusque || t - dessin > 1000)) { rendu.render(scene, camera); contour.dessiner(); dessin = t; images++; }
  if (++tic % 20 === 0 && !enCours) affiner();
  if (tic % 15 === 0) {
    const [x, y, z] = versJeu(camera.position, camera.quaternion, camera.scale);
    $('pos').textContent = `X ${x.toFixed(0)}  Y ${y.toFixed(0)}  Z ${z.toFixed(0)}`; $('vit').textContent = `${vitesse.toFixed(0)} m/s`;
    const [a, b] = monde.avancement; $('loin').textContent = lointainVisible() && b && a < b ? `Carte au loin ${Math.floor(a / b * 100)} %` : '';
    if (t - imagesVues > 900) { const n = images / ((t - imagesVues) / 1000); $('ips').textContent = images > 3 ? `${n.toFixed(0)} images/s` : ''; images = 0; imagesVues = t; }
    if (tic % 45 === 0 && $('p-lieux').classList.contains('on')) dessinerPlan();
    const R = +$('rayon').value;
    if ($('auto').checked && !isole && dernier && !enCours && Math.hypot(x - dernier.x, y - dernier.y) > R * 0.6) {
      for (const l of [...lots]) if (l.rayon && Math.hypot(l.x - x, l.y - y) > l.rayon * 2.2) if (!choix.some((id) => l.cles.has(id))) oublier(l); // la selection reste chargee
      essayer(lireZone)({ x, y, rayon: R });
    }
  }
  requestAnimationFrame(boucle);
}

// ---------------------------------------------------------------- demarrage

document.querySelectorAll('.onglets button').forEach((b) => { b.onclick = () => { document.querySelectorAll('.onglets button').forEach((x) => { const on = x === b; x.setAttribute('aria-selected', on); $('p-' + x.dataset.p).classList.toggle('on', on); }); if (b.dataset.p === 'objets' && !$('objets').childElementCount) montrerSorte($('genreobjet').value); if (b.dataset.p === 'vivants' && !$('vivants').childElementCount) viv.lister(); if (b.dataset.p === 'lieux') dessinerPlan(); }; });
document.querySelectorAll('#barre [data-m]').forEach((b) => { b.onclick = () => outil(b.dataset.m); });
document.querySelectorAll('#axes [data-axes]').forEach((b) => { b.onclick = () => regler(b.dataset.axes); });
$('pas').append(...PAS.map(([cm, deg], i) => el('option', { value: i, textContent: `${cm < 1 ? `${cm * 100} cm` : `${cm} m`}, ${deg}°` }))); $('pas').value = lire('atelier-pas', '2'); $('pas').onchange = () => { retenir('atelier-pas', $('pas').value); aimanter(true); c3.focus(); };
garnir(); $('aimant').onclick = () => aimanter(); $('ausol').onclick = poserAuSol; $('hitbox').onclick = montrerHitbox; $('ajouter').onclick = () => ouvrirMenu($('ajouter'), menuAjouter()); $('annuler').onclick = annuler; $('refaire').onclick = refaire;
$('qlieu').oninput = listerLieux; $('qlieu').onkeydown = (e) => { const n = $('qlieu').value.match(/-?\d+(\.\d+)?/g)?.map(Number); if (e.key === 'Enter' && n?.length >= 2 && !/[a-z]{3}/i.test($('qlieu').value)) allerPoint(n); }; let pause; $('qobjet').oninput = () => { clearTimeout(pause); pause = setTimeout(chercher, 200); };
$('carte').onchange = () => { carte = $('carte').value; listerLieux(); preparerPlan(); };
$('rayon').value = lire('atelier-rayon', '8000'); $('rayon').onchange = () => { retenir('atelier-rayon', $('rayon').value); return surPlace(); };
$('portee').value = lire('atelier-portee', 'objet'); $('portee').onchange = () => { retenir('atelier-portee', $('portee').value); c3.focus(); };

async function demarrer() {
  preparerAffichage(); appliquerAffichage();
  sc.dessiner(); outil('translate'); regler(axes); rafraichir(true); requestAnimationFrame(boucle);
  for (;;) {
    etat = await api('etat');
    $('vt').textContent = etat.erreur ? 'Impossible de lire le jeu' : etat.etape;
    if (etat.erreur) { $('vd').textContent = etat.erreur; $('vp').style.display = 'none'; return; }
    if (etat.total) { $('vp').max = etat.total; $('vp').value = etat.faits; $('vd').textContent = `${etat.faits} niveaux sur ${etat.total}. Une seule fois, à peu près une minute.`; }
    if (etat.pret) break;
    await new Promise((r) => setTimeout(r, 700));
  }
  preparerSol(actif).catch((e) => console.warn('sol', e.message)); const [l] = await Promise.all([api('lieux'), apprendreMots()]); lieux = l.lieux; cote = l.cote; monde.preparer().catch(() => {}); await importes.lister().catch(() => {});
  const n = new Map(); for (const x of lieux) n.set(x.carte, (n.get(x.carte) || 0) + x.n);
  for (const [k] of [...n].sort((a, b) => (b[0] === 'Overland') - (a[0] === 'Overland') || a[0].localeCompare(b[0]))) $('carte').append(el('option', { value: k, textContent: k === 'Overland' ? 'Poudlard et ses environs' : propre(k) }));
  if (!n.has(carte)) carte = [...n.keys()][0]; $('carte').value = carte;
  listerLieux(); $('voile').remove(); onglet('lieux'); preparerPlan();
  // Le dernier projet ouvert, sinon le plus recent : rien ne se perd entre deux lancements.
  voyant.voir();
  const connus = await api('projets'), ancien = lire('atelier-projet', null), rouvrir = connus.find((p) => p.nom === ancien)?.nom ?? (ancien === '' ? null : connus[0]?.nom); if (rouvrir) { await ouvrir(rouvrir); return; }
  // On reprend la ou on s'etait arrete, sinon dans les rues de Pre-au-Lard.
  const [lx, ly, lc] = lire('atelier-lieu', '').split(',');
  if (lx && Number.isFinite(+lx) && Number.isFinite(+ly) && n.has(lc)) { await aller(+lx, +ly, lc); return; }
  const d = lieux.find((x) => /SUB_HM_Streets/.test(x.nom)) || lieux.find((x) => x.carte === carte);
  if (d) await aller(d.x, d.y);
}
demarrer().catch((e) => { $('vt') ? ($('vt').textContent = 'Problème au démarrage', $('vd').textContent = e.message) : avis(e.message, true); });
Object.assign(window, { atelier: { viv, kits, garder, envoyer, arret: false, M, camera, scene, modifs, index, lots, poses, niveaux, voir, caches, choisir, viser, aller, poserNeuf, etendre, boiteDe, centrer, elements, menage, formes, details, affiner, actif, enAttente, abandonner, prendreNiveaux, isoler, dansCadre, pivot, poignee, reprendre, get choix() { return choix; }, get enCours() { return enCours; }, versScene, versJeu, angles, quaternion, fiche, matrice, supprimer, dupliquer, annuler, refaire, rendu, sc, reperes, regard2, fichiers, visionneuse, ouTrouver, poserAuSol, habillerObjet, debuterRemplacement, remplacerPar, Mouvement, monde, portes, hitbox, estMur, regler, outil, placerApercu, versArcane } });
