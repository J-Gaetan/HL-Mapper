// Facons de regarder : coupe des plafonds, vue de dessus, promenade a pied, heure du jour et lampes du jeu.
import * as THREE from 'three';
import { $, avis, el } from './commun.js';

const TETE = 1.7, LAMPES = 12;
/** x : scene, camera, rendu, soleil, ciel, rayon(origine, direction, max, solides), touches, reperes, lots, actif, clarte. */
export function creerVue(x) {
  const { camera, scene, rendu } = x, bas = new THREE.Vector3(0, -1, 0), haut = new THREE.Vector3(0, 1, 0);
  const plan = new THREE.Plane(bas.clone(), 0);
  let coupe = null, sol = 0, dessus = null, pied = null, heure = null, lampes = null;
  const solSous = () => { const d = x.rayon(camera.position, bas, 200); return d ? camera.position.y - d.distance : camera.position.y - TETE; };

  // ------------------------------------------------------------- coupe
  const cCoupe = el('input', { type: 'checkbox' }), rCoupe = el('input', { type: 'range', min: 0.5, max: 15, step: 0.1, value: 2.6, ariaLabel: 'Hauteur de coupe' }), tCoupe = el('small');
  function couper(h) {
    coupe = h; cCoupe.checked = h !== null; rCoupe.disabled = h === null; tCoupe.textContent = h === null ? '' : `${(h - sol).toFixed(1)} m`;
    if (h === null) rendu.clippingPlanes = []; else { plan.constant = h; rendu.clippingPlanes = [plan]; rCoupe.value = h - sol; }
    x.actif(500);
  }
  cCoupe.onchange = () => { if (cCoupe.checked) { sol = solSous(); couper(sol + 2.6); } else couper(null); };
  rCoupe.oninput = () => couper(sol + +rCoupe.value);

  // ------------------------------------------------------------- vue de dessus
  function basculerDessus() {
    if (pied) marcher(false);
    if (dessus) { camera.position.copy(dessus.p); camera.rotation.copy(dessus.r); couper(dessus.coupe); dessus = null; } else {
      const avant = { p: camera.position.clone(), r: camera.rotation.clone(), coupe };
      sol = solSous(); const plafond = x.rayon(camera.position, haut, 40);
      if (plafond) couper(Math.min(sol + 2.6, camera.position.y + plafond.distance - 0.05));
      camera.position.y = sol + (plafond ? 16 : 45); camera.rotation.set(-Math.PI / 2 + 0.0001, 0, 0); dessus = avant;
    }
    $('dessus').classList.toggle('actif', !!dessus); x.actif(500);
  }
  $('dessus').onclick = () => { basculerDessus(); $('c').focus(); };

  // ------------------------------------------------------------- a pied
  function marcher(oui = !pied) {
    if (oui && dessus) basculerDessus();
    pied = oui ? { v: 0, sol: false } : null; $('pied-a').classList.toggle('actif', !!pied);
    if (pied) { camera.position.y = solSous() + TETE; avis('À pied : ZQSD pour marcher, Maj pour courir, Espace pour sauter, P pour revenir au vol.'); }
    $('c').focus(); x.actif(500);
  }
  $('pied-a').onclick = () => marcher();
  const libre = (d, l) => ![0.45, 1.3].some((h) => x.rayon(new THREE.Vector3(camera.position.x, camera.position.y - TETE + h, camera.position.z), d, l + 0.35, true));
  /** Un pas de marche. dir : ce que demandent les touches, a plat. */
  function pas(dir, vite, saut, dt) {
    if (dir.lengthSq()) {
      const l = (vite ? 8 : 4) * dt;
      for (const d of [dir, new THREE.Vector3(Math.sign(dir.x), 0, 0), new THREE.Vector3(0, 0, Math.sign(dir.z))]) { const part = d === dir ? l : l * Math.abs(d.x ? dir.x : dir.z); if (part > 1e-5 && libre(d, part)) { camera.position.addScaledVector(d, part); break; } }
    }
    const o = camera.position.clone(); o.y -= TETE - 0.75;
    const t = x.rayon(o, bas, 60, true), vide = t ? t.distance - 0.75 : 99; // hauteur sous les pieds, negative sur une marche
    if (pied.v <= 0 && vide < 0.35) { camera.position.y -= vide * Math.min(1, dt * 14); pied.v = 0; pied.sol = true; } else { pied.v -= 9.8 * dt; pied.sol = false; camera.position.y += t ? Math.max(pied.v * dt, -vide) : 0; }
    if (saut && pied.sol) { pied.v = 4.2; pied.sol = false; camera.position.y += 0.05; }
  }

  // ------------------------------------------------------------- heure du jour
  const CIELS = [[0, 0x0b1220], [5, 0x18223a], [6.5, 0xd9a184], [8, 0xc3d3dc], [12, 0xc9d6da], [17, 0xcdd2cf], [19, 0xd98a5f], [20.5, 0x2b2f4a], [22, 0x0b1220], [24, 0x0b1220]];
  const cHeure = el('input', { type: 'checkbox' }), rHeure = el('input', { type: 'range', min: 0, max: 24, step: 0.25, value: 14, ariaLabel: 'Heure', disabled: true }), tHeure = el('small'), cLampes = el('input', { type: 'checkbox' });
  function eclairer(clarte = x.clarte()) {
    if (heure === null) { scene.background.set(0xc9d6da); scene.fog.color.set(0xc9d6da); x.soleil.position.set(60, 100, 35); x.soleil.color.set(0xfff1da); x.ciel.color.set(0xe8f1f5); x.soleil.intensity = 2.4 * clarte; x.ciel.intensity = 1.9 * clarte; } else {
      const i = CIELS.findIndex(([h]) => h >= heure), [h1, c1] = CIELS[Math.max(1, i)], [h0, c0] = CIELS[Math.max(1, i) - 1], c = new THREE.Color(c0).lerp(new THREE.Color(c1), (heure - h0) / (h1 - h0));
      const a = (heure - 5.5) / 14.5 * Math.PI, jour = Math.max(0, Math.sin(a)), force = Math.min(1, jour * 3);
      scene.background.copy(c); scene.fog.color.copy(c);
      x.soleil.position.set(Math.cos(a) * 100, Math.max(12, jour * 100), 35); x.soleil.color.set(0xff9a5a).lerp(new THREE.Color(0xfff1da), force); x.soleil.intensity = (0.05 + 2.35 * force) * clarte;
      x.ciel.color.set(0x5f78b0).lerp(new THREE.Color(0xe8f1f5), force); x.ciel.intensity = (0.6 + 1.3 * force) * clarte;
    }
    tHeure.textContent = heure === null ? '' : `${Math.floor(heure) % 24} h ${String(Math.round((heure % 1) * 60)).padStart(2, '0')}`; x.actif(500);
  }
  cHeure.onchange = () => { heure = cHeure.checked ? +rHeure.value : null; rHeure.disabled = !cHeure.checked; eclairer(); };
  rHeure.oninput = () => { heure = +rHeure.value; eclairer(); };
  /** Allume les lampes du jeu les plus proches : leur couleur et leur portee sont celles du jeu, leur force est approchee. */
  function allumer() {
    const miennes = x.posees(), rondes = miennes.filter((l) => !l.dir), faisceaux = miennes.filter((l) => l.dir);
    projeter(faisceaux);
    if (!cLampes.checked && !rondes.length) { if (lampes) { for (const l of lampes) { scene.remove(l); l.dispose(); } lampes = null; x.actif(500); } return; }
    lampes ??= Array.from({ length: LAMPES }, () => { const l = new THREE.PointLight(0xffffff, 0, 10, 1.6); scene.add(l); return l; });
    const c = camera.position, vus = new Set(), l = [];
    if (cLampes.checked) for (const lot of x.lots) for (const r of lot.reperes) if (r.g === 'lumieres') { const p = x.reperes().place(r), k = `${p.x.toFixed(1)},${p.y.toFixed(1)},${p.z.toFixed(1)}`; if (!vus.has(k)) { vus.add(k); l.push([p.distanceTo(c), p, r.f]); } }
    l.sort((a, b) => a[0] - b[0]);
    // Les tiennes passent avant celles du jeu.
    rondes.sort((a, b) => a.p.distanceTo(c) - b.p.distanceTo(c));
    lampes.forEach((o, i) => { const m = rondes[i]; if (m) { o.position.copy(m.p); o.color.set(m.couleur); o.distance = m.portee; o.intensity = m.force; return; } const v = l[i - rondes.length]; if (!v) { o.intensity = 0; return; } o.position.copy(v[1]); o.color.setRGB(v[2][4], v[2][5], v[2][6], THREE.SRGBColorSpace); o.distance = Math.max(2, v[2][2] / 100); o.intensity = 5 + o.distance * 1.5; });
    x.actif(500);
  }
  let spots = null;
  function projeter(l) {
    if (!l.length) { if (spots) { for (const s of spots) { scene.remove(s, s.target); s.dispose(); } spots = null; } return; }
    spots ??= Array.from({ length: 4 }, () => { const s = new THREE.SpotLight(0xffffff, 0, 10, 0.5, 0.35, 1.6); scene.add(s, s.target); return s; });
    const c = camera.position; l.sort((a, b) => a.p.distanceTo(c) - b.p.distanceTo(c));
    spots.forEach((s, i) => { const v = l[i]; if (!v) { s.intensity = 0; return; } s.position.copy(v.p); s.target.position.copy(v.p).add(v.dir); s.color.set(v.couleur); s.distance = v.portee; s.intensity = v.force; s.angle = Math.min(1.5, v.angle * Math.PI / 360); });
  }
  cLampes.onchange = () => { allumer(); if (cLampes.checked && !x.lots.some((l) => l.reperes.some((r) => r.g === 'lumieres'))) avis("Aucune lampe du jeu n'est chargée ici."); };

  function panneau() {
    const ligne = (c, t, s) => el('label', { className: 'c' }, c, el('span', { textContent: t }), s || '');
    rCoupe.disabled = true;
    return el('fieldset', {}, el('legend', { textContent: 'Vue' }), ligne(cCoupe, 'Couper au-dessus du sol', tCoupe), rCoupe, ligne(cHeure, 'Heure du jour', tHeure), rHeure, ligne(cLampes, `Lampes du jeu (les ${LAMPES} plus proches)`));
  }
  return { panneau, eclairer, allumer, marcher, basculerDessus, pas, couper, get coupe() { return coupe; }, get dessus() { return !!dessus; }, get pied() { return pied; } };
}
