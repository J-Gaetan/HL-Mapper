import * as THREE from 'three';

export const $ = (id) => document.getElementById(id);
export const el = (nom, props = {}, ...enfants) => { const e = Object.assign(document.createElement(nom), props); e.append(...enfants); return e; };
export const CLE = new URLSearchParams(location.search).get('cle') || '';
export const lire = (k, d) => { try { return localStorage.getItem(k) ?? d; } catch { return d; } };
export const retenir = (k, v) => { try { localStorage.setItem(k, v); } catch { /* stockage indisponible */ } };
/** Noms d'origine des modeles importes, avec leurs accents. */
export const titres = new Map();
export const nomDe = (chemin) => titres.get(chemin) ?? (/^\/Perso\/\w+\//i.test(chemin) ? titres.get(chemin.replace(/^(\/Perso\/(\w+))\/.*$/i, '$1.$2')) ?? 'image retirée' : chemin.split('.').pop());
/** Combien de fois une image a toi se repete sur un objet : /Perso/…/M1x250.M1x250 la montre deux fois et demie. */
export const foisDe = (m) => +(/\/M\d+x(\d+)\./i.exec(m)?.[1] ?? 100) / 100;
export const avecFois = (m, fois) => { const n = Math.round(Math.min(1000, Math.max(0.01, fois || 1)) * 100); return m.replace(/\/(M\d+)(?:x\d+)?\.\w+$/i, (_, k) => { const q = k + (n === 100 ? '' : `x${n}`); return `/${q}.${q}`; }); };
/** Materiaux remplaces d'un objet : "0=/Game/...|*=#F0A8" donne 0 -> chemin, et * -> couleur dont l'objet a ete repeint. */
export const lireHabits = (h) => new Map((h || '').split('|').filter(Boolean).map((x) => { const i = x.indexOf('='), k = x.slice(0, i); return [k === '*' ? k : +k, x.slice(i + 1)]; }));
export const ecrireHabits = (h) => [...h].sort((a, b) => (a[0] === '*') - (b[0] === '*') || a[0] - b[0]).map(([k, v]) => `${k}=${v}`).join('|');
/** Les materiaux d'une liste d'habits, sans les couleurs. */
export const materiauxDe = (h) => [...h].filter(([k]) => k !== '*').map(([, v]) => v);
/** Le materiau d'un morceau de modele. Une planche d'images garde le numero que seul le modele connait ; un objet repeint, ou un modele sans peinture, a sa propre version des melanges. */
export function matiereDuMorceau(f, s, habits) {
  const h = habits?.get(s.i), a = s.m.indexOf('@'), c = h === undefined ? s.m : a >= 0 && /\/Proxies\/MI_MaskedProxies/i.test(h) ? h + s.m.slice(a) : h;
  return !c || c[0] === '~' || c.includes('@') ? c : c + (habits?.get('*') ?? (f?.peint ? '' : '#FFFF'));
}
export const nombre = (n) => n.toLocaleString('fr');
export const pluriel = (n, mot) => `${nombre(n)} ${mot}${n > 1 ? (/eau$/.test(mot) ? 'x' : 's') : ''}`;

export async function api(chemin, corps, brut) {
  let r;
  const demander = () => fetch('/api/' + chemin, { method: corps ? 'POST' : 'GET', headers: { 'X-Cle': CLE }, body: corps ? JSON.stringify(corps) : undefined });
  try {
    r = await demander().catch(async (e) => { if (/^(blender|exporter)/.test(chemin)) throw e; await new Promise((s) => setTimeout(s, 400)); return demander(); }); // une coupure passagere ne doit rien faire perdre
  } catch { throw new Error("L'éditeur ne répond plus : relance Atelier-de-carte.bat."); }
  if (!r.ok) throw new Error((await r.json().catch(() => ({}))).erreur || `Erreur ${r.status}`);
  return brut ? { octets: await r.arrayBuffer(), type: r.headers.get('content-type') } : r.json();
}
/** Entete JSON precedee de sa taille, puis donnees brutes. */
export function deballer(octets) {
  const n = new DataView(octets).getInt32(0, true);
  return [JSON.parse(new TextDecoder().decode(new Uint8Array(octets, 4, n))), 4 + n];
}

let minuteur;
export function avis(texte, mal) {
  $('avis').textContent = texte; $('avis').className = 'on' + (mal ? ' mal' : '');
  clearTimeout(minuteur); minuteur = setTimeout(() => { $('avis').className = ''; }, mal ? 7000 : 3500);
}
export const essayer = (f) => async (...a) => { try { return await f(...a); } catch (e) { console.error(e); avis(e.message, true); return undefined; } };

/** File d'attente : au plus n taches a la fois. */
export function guichet(n) {
  let actifs = 0; const attente = [];
  return async (f) => {
    if (actifs >= n) await new Promise((r) => attente.push(r));
    actifs++;
    try { return await f(); } finally { actifs--; attente.shift()?.(); }
  };
}

// ---------------------------------------------------------------- reperes : jeu en cm (X, Y, Z haut) -> scene en m (X, Z, Y)

export const O = new THREE.Vector3(); // point du jeu place au centre de la scene
export const versScene = (t, p = new THREE.Vector3(), q = new THREE.Quaternion(), s = new THREE.Vector3()) => {
  p.set((t[0] - O.x) / 100, (t[2] - O.z) / 100, (t[1] - O.y) / 100); q.set(t[3], t[5], t[4], -t[6]); s.set(t[7], t[9], t[8]);
  return [p, q, s];
};
export const versJeu = (p, q, s) => [p.x * 100 + O.x, p.z * 100 + O.y, p.y * 100 + O.z, q.x, q.z, q.y, -q.w, s.x, s.z, s.y];
export const matrice = (t) => new THREE.Matrix4().compose(...versScene(t));
export function depuisMatrice(m) {
  const p = new THREE.Vector3(), q = new THREE.Quaternion(), s = new THREE.Vector3();
  m.decompose(p, q, s);
  return versJeu(p, q, s);
}
const DEG = 180 / Math.PI;
export function angles([, , , X, Y, Z, W]) {
  const s = Z * X - W * Y, yy = 2 * (W * Z + X * Y), yx = 1 - 2 * (Y * Y + Z * Z), yaw = Math.atan2(yy, yx) * DEG;
  const n = (a) => ((a + 180) % 360 + 360) % 360 - 180;
  if (Math.abs(s) > 0.4999995) return [s < 0 ? -90 : 90, yaw, n((s < 0 ? -yaw : yaw) - 2 * Math.atan2(X, W) * DEG)];
  return [Math.asin(2 * s) * DEG, yaw, Math.atan2(-2 * (W * X + Y * Z), 1 - 2 * (X * X + Y * Y)) * DEG];
}
export function quaternion(pitch, yaw, roll) {
  const [p, y, r] = [pitch, yaw, roll].map((a) => a / DEG / 2);
  const [sp, cp, sy, cy, sr, cr] = [Math.sin(p), Math.cos(p), Math.sin(y), Math.cos(y), Math.sin(r), Math.cos(r)];
  return [cr * sp * sy - sr * cp * cy, -cr * sp * cy - sr * cp * sy, cr * cp * sy - sr * sp * cy, cr * cp * cy + sr * sp * sy];
}
