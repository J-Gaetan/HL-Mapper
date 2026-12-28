// Reperes : ce que le jeu place sans modele (lumieres, sons, zones, places de personnages, trajets...).
import * as THREE from 'three';
import { $, el, lire, matrice, nomDe, nombre, retenir, versScene } from './commun.js';

export const GENRES = {
  lumieres: ['Lumières', 0xe0a526, 'M9 17h6M10 20h4M12 3a6 6 0 0 1 3.5 10.8V15h-7v-1.2A6 6 0 0 1 12 3z'],
  sons: ['Sons', 0x3f7fb5, 'M4 10v4h4l5 4V6L8 10zM16 9a4 4 0 0 1 0 6M18.5 6.5a8 8 0 0 1 0 11'],
  effets: ['Effets', 0x9a5fb0, 'M12 3l2 6 6 2-6 2-2 6-2-6-6-2 6-2zM19 16v4M17 18h4'],
  personnages: ['Places de personnages', 0x2f8f6b, 'M12 4a3.5 3.5 0 1 0 .01 0zM5 20c.5-5 3-7 7-7s6.500 2 7 7'],
  creatures: ['Créatures', 0x8a6a34, 'M7 10a1.800 2.300 0 1 0 .01 0M17 10a1.800 2.300 0 1 0 .01 0M10 5a1.700 2.300 0 1 0 .01 0M14 5a1.700 2.300 0 1 0 .01 0M12 12c-3 0-5 3-5 5s2 2.500 5 2 5 0 5-2-2-5-5-5z'],
  ennemis: ['Camps et ennemis', 0xb0402f, 'M5 4l11 11M19 4L8 15M4 16l4 4M20 16l-4 4'],
  butin: ['Coffres et collections', 0xb5792a, 'M4 11V9q0-4 4-4h8q4 0 4 4v2zM4 11v8h16v-8M12 10v4'],
  missions: ['Missions et événements', 0xc25a86, 'M6 21V4M6 5h11l-2.500 3.500L17 12H6'],
  voyage: ['Départs et voyages', 0x4fa39a, 'M12 21c-5-6-6-8-6-11a6 6 0 0 1 12 0c0 3-1 5-6 11zM12 8a2 2 0 1 0 .01 0'],
  portes: ['Portes', 0x7a5a3a, 'M7 21V5q5-4 10 0v16zM14 13h.01'],
  trajets: ['Trajets', 0x3d6fd1, 'M5 19a2 2 0 1 0 .01 0M19 5a2 2 0 1 0 .01 0M7 18c6 0 2-11 10-12'],
  zones: ['Zones et déclencheurs', 0x6b7a2f, 'M4 8V4h4M16 4h4v4M20 16v4h-4M8 20H4v-4M9 12h6'],
  points: ['Points nommés', 0x66737f, 'M12 4v16M4 12h16M12 8a4 4 0 1 0 .01 0'],
};
const TAILLE = 30;

function icone(genre) {
  const [, couleur, trace] = GENRES[genre], c = document.createElement('canvas'); c.width = c.height = 96;
  const g = c.getContext('2d'), h = '#' + new THREE.Color(couleur).getHexString();
  g.beginPath(); g.arc(48, 48, 42, 0, 7); g.fillStyle = h; g.fill(); g.lineWidth = 6; g.strokeStyle = '#fbfaf6'; g.stroke();
  g.translate(20, 20); g.scale(56 / 24, 56 / 24); g.lineWidth = 2.1; g.lineCap = g.lineJoin = 'round'; g.stroke(new Path2D(trace));
  return c;
}

/** x : ce que l'editeur prete aux reperes. */
export function creerReperes(x) {
  const groupe = new THREE.Group(); x.scene.add(groupe);
  const formeChoisie = new THREE.Group(); x.scene.add(formeChoisie);
  const visibles = new Set(JSON.parse(lire('atelier-reperes', '[]')).filter((g) => GENRES[g]));
  const matieres = {}, images = {};
  let choisi = null, portee = +lire('atelier-reperes-portee', '80');
  const matiere = (g) => {
    if (!matieres[g]) { images[g] = icone(g); const t = new THREE.CanvasTexture(images[g]); t.colorSpace = THREE.SRGBColorSpace; matieres[g] = new THREE.PointsMaterial({ map: t, size: TAILLE * Math.min(devicePixelRatio, 1.5), sizeAttenuation: false, transparent: true, depthTest: false, depthWrite: false, fog: false }); }
    return matieres[g];
  };
  const place = (r) => (r.p ??= versScene(r.t)[0]);
  function* tous(genres = visibles) { for (const l of x.lots) for (const r of l.reperes) if (genres.has(r.g) && x.niveauVisible(r.n) && !x.masque(r.c)) yield r; }
  const pres = () => { const c = x.camera.position, vus = new Set(), l = []; for (const r of tous()) { const cle = `${r.c}|${r.g}|${r.t.slice(0, 3).join()}`; if (vus.has(cle) || place(r).distanceTo(c) > portee) continue; vus.add(cle); l.push(r); } return l; };
  let affiches = [];

  function vider(g) { for (const o of g.children) o.geometry.dispose(); g.clear(); }
  /** Contours d'une forme, en segments dans le repere de la scene. */
  function contour(r, sortie) {
    const f = r.f, m = matrice(r.t), v = (a, b, c) => { const p = new THREE.Vector3(a / 100, c / 100, b / 100).applyMatrix4(m); sortie.push(p.x, p.y, p.z); };
    const cercle = (rayon, axe, h = 0) => { for (let i = 0; i < 32; i++) for (const k of [i, i + 1]) { const a = k * Math.PI / 16, c = Math.cos(a) * rayon, s = Math.sin(a) * rayon; if (axe === 'z') v(c, s, h); else if (axe === 'x') v(h, c, s); else v(c, h, s); } };
    if (f[0] === 1) { const [, cx, cy, cz, ex, ey, ez] = f; for (const [a, b] of [[0, 1], [2, 3], [4, 5], [6, 7], [0, 2], [1, 3], [4, 6], [5, 7], [0, 4], [1, 5], [2, 6], [3, 7]]) for (const i of [a, b]) v(cx + (i & 1 ? ex : -ex), cy + (i & 2 ? ey : -ey), cz + (i & 4 ? ez : -ez)); }
    if (f[0] === 2) { cercle(f[1], 'x'); cercle(f[1], 'y'); cercle(f[1], 'z'); }
    if (f[0] === 3) { const h = Math.max(0, f[2] - f[1]); cercle(f[1], 'z', h); cercle(f[1], 'z', -h); for (const [a, b] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) { v(a * f[1], b * f[1], -h); v(a * f[1], b * f[1], h); } }
    if (f[0] === 4) {
      if (f[1] === 1) { const a = f[3] * Math.PI / 180, rayon = Math.sin(a) * f[2], h = Math.cos(a) * f[2]; cercle(rayon, 'x', h); for (let i = 0; i < 4; i++) { v(0, 0, 0); v(h, Math.cos(i * Math.PI / 2) * rayon, Math.sin(i * Math.PI / 2) * rayon); } } else { cercle(f[2], 'x'); cercle(f[2], 'y'); cercle(f[2], 'z'); }
    }
    if (f[0] === 5) for (let i = 1; i + 5 < f.length; i += 3) { v(f[i], f[i + 1], f[i + 2]); v(f[i + 3], f[i + 4], f[i + 5]); }
  }
  function segments(points, couleur, opacite, dessus) {
    const g = new THREE.BufferGeometry(); g.setAttribute('position', new THREE.Float32BufferAttribute(points, 3));
    const o = new THREE.LineSegments(g, new THREE.LineBasicMaterial({ color: couleur, transparent: true, opacity: opacite, depthTest: !dessus, fog: false })); o.frustumCulled = false; o.raycast = () => {}; return o;
  }

  function dessiner() {
    vider(groupe); affiches = [];
    if (visibles.size) {
      affiches = pres();
      const par = Map.groupBy(affiches, (r) => r.g);
      for (const [g, l] of par) {
        const p = new Float32Array(l.length * 3); l.forEach((r, i) => place(r).toArray(p, i * 3));
        const geo = new THREE.BufferGeometry(); geo.setAttribute('position', new THREE.BufferAttribute(p, 3));
        const o = new THREE.Points(geo, matiere(g)); o.frustumCulled = false; o.renderOrder = 5; o.raycast = () => {}; groupe.add(o);
        // Les zones et trajets montrent leur contour ; les lumieres seulement une fois choisies, sinon tout se recouvre.
        const s = []; if (g !== 'lumieres') for (const r of l) if (r.f.length) contour(r, s);
        if (s.length) groupe.add(segments(s, GENRES[g][1], 0.75));
      }
    }
    dessinerChoix(); compter(); x.actif(300);
  }
  function dessinerChoix() {
    vider(formeChoisie);
    if (!choisi) return;
    const s = []; if (choisi.f.length) contour(choisi, s);
    const p = place(choisi), t = 0.25; s.push(p.x - t, p.y, p.z, p.x + t, p.y, p.z, p.x, p.y - t, p.z, p.x, p.y + t, p.z, p.x, p.y, p.z - t, p.x, p.y, p.z + t);
    const o = segments(s, 0x0fbf9f, 1, true); o.renderOrder = 6; formeChoisie.add(o);
  }
  /** Repere sous la souris, s'il y en a un. */
  function viser(px, py, w, h) {
    const v = new THREE.Vector3(); let mieux = null, d0 = TAILLE / 2 + 2;
    for (const r of affiches) { v.copy(place(r)).project(x.camera); if (v.z > 1) continue; const d = Math.hypot((v.x + 1) / 2 * w - px, (1 - v.y) / 2 * h - py); if (d < d0) { d0 = d; mieux = r; } }
    return mieux;
  }
  function choisir(r) { choisi = r; dessinerChoix(); x.actif(300); }

  const lignes = {};
  function panneau() {
    const f = el('fieldset', {}, el('legend', { textContent: 'Repères du jeu' }), el('p', { className: 'petit', textContent: "Ce qui n'a pas de modèle. Clique sur une icône dans la vue pour savoir ce que c'est." }));
    for (const [g, [nom]] of Object.entries(GENRES)) {
      const c = el('input', { type: 'checkbox', checked: visibles.has(g) }), n = el('small');
      c.onchange = () => { if (c.checked) visibles.add(g); else visibles.delete(g); retenir('atelier-reperes', JSON.stringify([...visibles])); dessiner(); };
      matiere(g); const i = el('img', { src: images[g].toDataURL(), width: 20, height: 20, alt: '' });
      lignes[g] = n; f.append(el('label', { className: 'c' }, c, i, el('span', { textContent: nom }), n));
    }
    const p = el('select', {}, ...[20, 40, 80, 150, 400].map((v) => el('option', { value: v, textContent: `${v} m`, selected: v === portee })));
    p.onchange = () => { portee = +p.value; retenir('atelier-reperes-portee', portee); dessiner(); };
    f.append(el('label', {}, el('span', { textContent: "Afficher jusqu'à" }), p));
    return f;
  }
  function compter() { const n = {}; for (const l of x.lots) for (const r of l.reperes) n[r.g] = (n[r.g] || 0) + 1; for (const g in lignes) lignes[g].textContent = nombre(n[g] || 0); }

  const SORTES = ['ponctuelle', 'projecteur', 'panneau'];
  /** Fiche du repere choisi, pour le panneau de droite. */
  function fiche() {
    const r = choisi, f = r.f, l = [['Genre', GENRES[r.g][0]], ['Classe', r.k]];
    if (r.i) l.push([r.g === 'sons' ? 'Événement sonore' : r.g === 'effets' ? 'Effet' : r.g === 'lumieres' ? 'Composant' : 'Nom', r.i]);
    if (f[0] === 4) l.push(['Lumière', `${SORTES[f[1]]}, portée ${(f[2] / 100).toFixed(1)} m${f[1] === 1 ? `, angle ${f[3].toFixed(0)}°` : ''}, force ${+f[7].toFixed(2)}`], ['Couleur', '#' + new THREE.Color(f[4], f[5], f[6]).getHexString(THREE.LinearSRGBColorSpace)]);
    if (f[0] === 1) l.push(['Dimensions', `${[f[4], f[5], f[6]].map((v, i) => (v * 2 * Math.abs(r.t[7 + i]) / 100).toFixed(1)).join(' × ')} m`]);
    if (f[0] === 2 || f[0] === 3) l.push(['Rayon', `${(f[1] * Math.abs(r.t[7]) / 100).toFixed(1)} m`]);
    if (f[0] === 5) l.push(['Trajet', `${(f.length - 1) / 3} points`]);
    l.push(['Position du jeu (cm)', r.t.slice(0, 3).map((v) => v.toFixed(0)).join(', ')], ['Niveau (IMAP)', x.nomNiveau(r.n)], ['Identifiant', r.c]);
    return { titre: (r.i && r.g !== 'lumieres' ? nomDe(r.i) : ['points', 'trajets', 'missions', 'creatures', 'ennemis'].includes(r.g) ? r.c.split(':').pop() : r.k.replace(/^BP_|_C$/g, '')).replace(/_/g, ' '), lignes: l };
  }
  return { dessiner, viser, choisir, panneau, fiche, place, compter, visibles, get choisi() { return choisi; }, get affiches() { return affiches; } };
}
