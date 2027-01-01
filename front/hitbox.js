// Calque Hitbox : les murs que le jeu pose sans modele (boites, spheres, capsules qui arretent les joueurs). Les collisions des modeles sont dessinees avec eux.
import * as THREE from 'three';
import { matrice } from './commun.js';

const MUR = /^(Collision_(Box|Capsule|Sphere|Cylinder)|InvisibleWall|BlockingVolume)/i;
/** Le repere est-il un volume qui bloque les joueurs ? */
export const estMur = (r) => r.g === 'zones' && r.f.length > 0 && r.f[0] <= 3 && (r.k === 'BlockingVolume' || MUR.test(r.c.slice(r.c.indexOf(':') + 1)));

/** x : scene, lots, niveauVisible, masque, actif. */
export function creerHitbox(x) {
  const groupe = new THREE.Group(); x.scene.add(groupe);
  const plein = new THREE.MeshLambertMaterial({ color: 0xc04ad0, transparent: true, opacity: 0.34, side: THREE.DoubleSide, depthWrite: false }), trait = new THREE.LineBasicMaterial({ color: 0xe79af0, transparent: true, opacity: 0.9, fog: false });
  const boite = new THREE.BoxGeometry(2, 2, 2), boule = new THREE.SphereGeometry(1, 20, 12), capsules = new Map();
  const capsule = (r, h) => { const k = `${r}|${h}`; if (!capsules.has(k)) capsules.set(k, new THREE.CapsuleGeometry(r, Math.max(0.001, 2 * (h - r)), 6, 14)); return capsules.get(k); };
  const local = new THREE.Matrix4(), V = (a, b, c) => new THREE.Vector3(a, b, c);
  let nombre = 0;
  function vider() { for (const o of groupe.children) { if (o.isInstancedMesh) o.dispose(); else o.geometry.dispose(); } groupe.clear(); nombre = 0; }
  function dessiner(visible) {
    vider(); if (!visible) { x.actif(200); return; }
    const par = new Map(), vus = new Set(), bords = [];
    for (const lot of x.lots) for (const r of lot.reperes) {
      if (!estMur(r) || vus.has(r.c) || !x.niveauVisible(r.n) || x.masque(r.c)) continue; vus.add(r.c);
      const f = r.f, m = matrice(r.t); let geo;
      if (f[0] === 1) { geo = boite; m.multiply(local.makeTranslation(f[1] / 100, f[3] / 100, f[2] / 100)).multiply(new THREE.Matrix4().makeScale(f[4] / 100, f[6] / 100, f[5] / 100)); } else if (f[0] === 2) { geo = boule; m.multiply(local.makeScale(f[1] / 100, f[1] / 100, f[1] / 100)); } else geo = capsule(f[1] / 100, f[2] / 100);
      if (!par.has(geo)) par.set(geo, []); par.get(geo).push([r, m]);
      if (geo === boite) for (const [a, b] of [[0, 1], [2, 3], [4, 5], [6, 7], [0, 2], [1, 3], [4, 6], [5, 7], [0, 4], [1, 5], [2, 6], [3, 7]]) for (const i of [a, b]) bords.push(...V(i & 1 ? 1 : -1, i & 2 ? 1 : -1, i & 4 ? 1 : -1).applyMatrix4(m).toArray());
    }
    for (const [geo, l] of par) {
      const im = new THREE.InstancedMesh(geo, plein, l.length); l.forEach(([, m], i) => im.setMatrixAt(i, m)); im.frustumCulled = false; im.renderOrder = 3; im.userData.reperes = l.map(([r]) => r); groupe.add(im); nombre += l.length;
    }
    if (bords.length) { const g = new THREE.BufferGeometry(); g.setAttribute('position', new THREE.Float32BufferAttribute(bords, 3)); const o = new THREE.LineSegments(g, trait); o.frustumCulled = false; o.raycast = () => {}; groupe.add(o); }
    x.actif(300);
  }
  /** Le mur sous la souris : { distance, repere }. */
  function viser(rayon) {
    const h = rayon.intersectObjects(groupe.children.filter((o) => o.isInstancedMesh), false)[0];
    return h ? { distance: h.distance, repere: h.object.userData.reperes[h.instanceId] } : null;
  }
  return { dessiner, viser, get nombre() { return nombre; } };
}
