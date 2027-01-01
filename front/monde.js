// La carte complete, vue de loin : terrain, forets, villages et chateau, avec les copies allegees que le jeu a preparees.
// Le detail charge autour de la camera prend leur place : elles sont percees a cet endroit.
import * as THREE from 'three';
import { O, api, matrice } from './commun.js';
import { insister } from './flux.js';
import * as M from './matieres.js';

const PRES = 700, MARGE = 120; // en dessous, on prend la copie fine du jeu ; au-dessus, la plus legere

/** x : { scene, camera, forme, actif } */
export function creerMonde(x) {
  const groupe = new THREE.Group(), origine = new THREE.Vector3(); groupe.visible = false; x.scene.add(groupe);
  let carres = [], modeles = [], habits = [], lu = null, faits = 0, total = 0; // un carre : { boite, 1: niveaux fins, 2: niveaux legers, montre }
  const lireHabits = (h) => new Map(h < 0 ? [] : habits[h].split('|').filter(Boolean).map((k) => { const i = k.indexOf('='); return [+k.slice(0, i), k.slice(i + 1)]; }));

  /** Range les niveaux par carre : un carre legere disparait quand sa version fine est prete. */
  function ranger(r) {
    modeles = r.modeles; habits = r.habits;
    const niveaux = r.niveaux.map((n) => ({ ...n, objets: [], centre: [(n.b[0] + n.b[2]) / 2, (n.b[1] + n.b[3]) / 2] }));
    for (const [n, m, h, t] of r.objets) niveaux[n].objets.push({ m, h, t });
    const dalles = niveaux.filter((n) => n.d === 2 && /^[A-Z]{2}_[A-Z]{2}_LOD2$|_Unified$/i.test(n.nom));
    carres = dalles.map((n) => ({ nom: n.nom, b: n.b, centre: n.centre, uni: /_Unified$/i.test(n.nom), 1: [], 2: [n], etat: { 1: null, 2: null }, montre: 0 }));
    for (const n of niveaux) {
      if (dalles.includes(n)) continue;
      const bati = /_EXT_LOD1$|^SUB_|^LOC_/i.test(n.nom), dans = (c) => n.centre[0] >= c.b[0] && n.centre[0] <= c.b[2] && n.centre[1] >= c.b[1] && n.centre[1] <= c.b[3];
      let mieux = null, loin = Infinity;
      for (const c of carres) { if (c.uni !== bati) continue; const d = Math.hypot(n.centre[0] - c.centre[0], n.centre[1] - c.centre[1]) - (dans(c) ? 1e7 : 0); if (d < loin) { loin = d; mieux = c; } }
      mieux?.[n.d].push(n);
    }
  }
  const distance = (c) => { const px = x.camera.position.x * 100 + O.x, py = x.camera.position.z * 100 + O.y; return Math.hypot(Math.max(c.b[0] - px, 0, px - c.b[2]), Math.max(c.b[1] - py, 0, py - c.b[3])) / 100; };

  function habiller(im) {
    im.userData.incomplet = false;
    im.material = im.userData.sections.map((s) => {
      const habit = im.userData.habits.get(s.i), d = habit && M.descriptions.get(habit);
      const c = habit && !(d && !d.couleur && M.descriptions.get(s.m)?.couleur) ? habit : s.m; // le sol porte en jeu une matiere de saison, sans image : on garde celle qui a ete peinte pour lui
      const f = M.descriptions.get(c)?.fond; if (M.inconnu(c)) im.userData.incomplet = true;
      return f === 'rien' || f === 'decal' ? M.vide : M.lointaine(c);
    });
  }
  /** Charge une finesse d'un carre, et la montre quand elle est entiere. */
  function charger(c, d) {
    if (c.etat[d]) return c.etat[d].fini;
    const g = new THREE.Group(), e = c.etat[d] = { g, pret: false, rates: 0 }; g.visible = false; g.matrixAutoUpdate = false; groupe.add(g);
    const par = new Map(); for (const n of c[d]) for (const o of n.objets) { const k = `${o.m}|${o.h}`; if (!par.has(k)) par.set(k, []); par.get(k).push(o); }
    total += par.size;
    const delta = new THREE.Matrix4().makeTranslation((O.x - origine.x) / 100, (O.z - origine.z) / 100, (O.y - origine.y) / 100);
    e.fini = Promise.all([...par.values()].map(async (l) => {
      try {
        const f = await insister(() => x.forme(modeles[l[0].m], d)); if (!f.geo || c.etat[d] !== e) return;
        const im = new THREE.InstancedMesh(f.geo, M.vide, l.length); l.forEach((o, i) => im.setMatrixAt(i, matrice(o.t).premultiply(delta)));
        im.matrixAutoUpdate = false; im.raycast = () => {}; im.userData = { sections: f.sections, habits: lireHabits(l[0].h), f, parure: !c.uni && /_LOD2_(Merged|Baked)/i.test(modeles[l[0].m]) }; im.computeBoundingSphere(); habiller(im); g.add(im); x.actif(200);
      } catch { e.rates++; if (/Landscape/.test(modeles[l[0].m])) e.troue = true; } finally { faits++; }
    })).then(() => { if (c.etat[d] === e) { e.pret = !e.troue && e.rates * 5 <= par.size; choisir(c); } });
    return e.fini;
  }
  function choisir(c) {
    const fin = distance(c) < PRES + (c.montre === 1 ? MARGE : 0) && c[1].length > 0;
    if (fin) charger(c, 1);
    const d = fin && c.etat[1]?.pret ? 1 : 2;
    if (c.etat[1]) c.etat[1].g.visible = d === 1;
    if (c.etat[2]) c.etat[2].g.visible = d === 2 || !c.uni; // les rochers et les bois n'existent que dans la copie legere : on les garde avec la fine
    c.montre = d;
    if (c.etat[2] && !c.uni) for (const im of c.etat[2].g.children) { const cache = d === 1 && !im.userData.parure; if (cache !== !!im.userData.cache) { im.userData.cache = cache; im.visible = !cache; } }
  }
  let plans = null; // la liste des carres, lue une fois
  const lirePlans = () => (plans ??= api('monde').then((r) => { ranger(r); return r; }, (e) => { plans = null; throw e; }));
  /** Tout le monde ouvert, le plus proche d'abord. */
  function ouvrir() {
    lu ??= (async () => {
      const r = await lirePlans(); await M.assurer([...new Set(r.habits.flatMap((h) => h.split('|').map((k) => k.slice(k.indexOf('=') + 1))).filter(Boolean))].slice(0, 2000)).catch(() => {});
      origine.copy(O);
      const l = carres.map((c) => [distance(c), c]).sort((a, b) => a[0] - b[0]);
      await Promise.all(l.map(([, c]) => charger(c, 2)));
      for (const c of carres) choisir(c);
    })().catch((e) => { lu = null; throw e; });
    return lu;
  }
  // Le sol detaille n'a pas d'image dans les fichiers du jeu. Celui des copies lointaines en a une, peinte pour lui : on la projette dessus.
  const peints = new Map();
  /** Image du sol a cet endroit : { matiere, u: [a, b, c], v: [a, b, c] }, avec u = a x + b y + c en centimetres du jeu. */
  async function solPeint(px, py) {
    await lirePlans();
    const c = carres.find((k) => !k.uni && px >= k.b[0] && px <= k.b[2] && py >= k.b[1] && py <= k.b[3]); if (!c) return null;
    if (!peints.has(c)) peints.set(c, (async () => {
      const o = [1, 2].flatMap((d) => c[d].flatMap((n) => n.objets)).filter((k) => /LandscapeStreamingProxy/.test(modeles[k.m]));
      for (const k of o) try {
        const f = await insister(() => x.forme(modeles[k.m], 2)), p = f.geo.attributes.position, uv = f.geo.attributes.uv; if (!uv) continue;
        // Moindres carres : l'image est posee a plat, vue de dessus.
        const n = p.count, X = (i) => k.t[0] + p.getX(i) * 100 * k.t[7], Y = (i) => k.t[1] + p.getZ(i) * 100 * k.t[8]; let mx = 0, my = 0, mu = 0, mv = 0; for (let i = 0; i < n; i++) { mx += X(i) / n; my += Y(i) / n; mu += uv.getX(i) / n; mv += uv.getY(i) / n; }
        let xx = 0, yy = 0, xy = 0, xu = 0, yu = 0, xv = 0, yv = 0; for (let i = 0; i < n; i++) { const a = X(i) - mx, b = Y(i) - my, u = uv.getX(i) - mu, v = uv.getY(i) - mv; xx += a * a; yy += b * b; xy += a * b; xu += a * u; yu += b * u; xv += a * v; yv += b * v; }
        const det = xx * yy - xy * xy, droite = (q, r, m) => { const a = (q * yy - r * xy) / det, b = (r * xx - q * xy) / det; return [a, b, m - a * mx - b * my]; }, u = droite(xu, yu, mu), v = droite(xv, yv, mv);
        let ecart = 0; for (let i = 0; i < n; i++) ecart = Math.max(ecart, Math.abs(u[0] * X(i) + u[1] * Y(i) + u[2] - uv.getX(i)), Math.abs(v[0] * X(i) + v[1] * Y(i) + v[2] - uv.getY(i)));
        const matiere = f.sections[0].m; await M.assurer([matiere]); if (ecart < 0.05 && M.descriptions.get(matiere)?.couleur) return { matiere, u, v, ecart };
      } catch { /* l'autre finesse, sinon couleur unie */ }
      return null;
    })());
    return peints.get(c);
  }
  const trou = new THREE.Vector3(); let avant = '';
  /** A chaque deplacement : bonne finesse, bonne place, et trous la ou le detail est charge. lots : [{ x, y, rayon }] en centimetres du jeu. */
  function suivre(lots, visible) {
    groupe.visible = visible; if (!visible || !carres.length) return;
    groupe.position.set((origine.x - O.x) / 100, (origine.z - O.z) / 100, (origine.y - O.y) / 100); groupe.updateMatrixWorld(true);
    for (const c of carres) choisir(c);
    // Ce qui ferait moins de deux ou trois pixels ne se dessine pas : deux fois moins d'appels a la carte graphique.
    const o = x.camera.position, dx = (O.x - origine.x) / 100, dy = (O.z - origine.z) / 100, dz = (O.y - origine.y) / 100;
    for (const c of carres) for (const d of [1, 2]) if (c.etat[d]?.g.visible) for (const im of c.etat[d].g.children) { if (im.userData.cache) { im.visible = false; continue; } const b = im.boundingSphere, e = b && Math.hypot(b.center.x - o.x - dx, b.center.y - o.y - dy, b.center.z - o.z - dz); im.visible = !b || b.radius > e * 0.0035; }
    const px = x.camera.position.x, pz = x.camera.position.z, l = lots.filter((k) => k.rayon).map((k) => trou.clone().set((k.x - O.x) / 100, (k.y - O.y) / 100, k.rayon / 100 * 0.98)).sort((a, b) => Math.hypot(a.x - px, a.y - pz) - Math.hypot(b.x - px, b.y - pz)).slice(0, M.TROUS);
    const cle = l.map((k) => k.toArray().join()).join('|'); if (cle !== avant) { avant = cle; M.percer(l); x.actif(200); }
  }
  /** Point vise sur la carte lointaine, pour y aller. */
  function viser(rayon) {
    let mieux = null;
    for (const c of carres) for (const d of [1, 2]) { const e = c.etat[d]; if (!e?.g.visible) continue; for (const im of e.g.children) { if (!im.visible) continue; const l = []; THREE.InstancedMesh.prototype.raycast.call(im, rayon, l); for (const h of l) if (!mieux || h.distance < mieux.distance) mieux = h; } }
    return mieux?.point.clone() ?? null;
  }
  function* images() { for (const c of carres) for (const d of [1, 2]) if (c.etat[d]) yield* c.etat[d].g.children; }
  return { completer: () => { for (const im of images()) if (im.userData.incomplet) habiller(im); }, ouvrir, preparer: lirePlans, suivre, viser, solPeint, images, rhabiller: () => { for (const im of images()) habiller(im); }, groupe, get avancement() { return [faits, total]; }, get carres() { return carres; } };
}
