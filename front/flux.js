// Demandes au serveur : regroupees, servies dans l'ordre, et traitees par petites tranches pour garder une vue fluide.
import { CLE } from './commun.js';

let ouvrier, dernierLot = 0;
const lots = new Map(); // numero -> { cles, suites: Map(cle -> { oui, non }) }
const parCle = new Map(); // cle -> promesse en cours
let prochain = null; // lot en preparation
let surMatieres = () => {};
const ABANDON = () => Object.assign(new Error('abandonné'), { abandon: true });
export const quandMatieres = (f) => { surMatieres = f; };

// ------------------------------------------------------------- travail de la page, tranche par tranche

const file = []; let prevu = false, reveil = () => {};
export const quandActif = (f) => { reveil = f; };
function planifier() { if (prevu) return; prevu = true; if (document.visibilityState === 'visible') { let fait = false; const une = () => { if (!fait) { fait = true; vider(); } }; requestAnimationFrame(une); setTimeout(une, 50); } else setTimeout(vider, 0); }
function vider() {
  prevu = false; const t = performance.now();
  let i = 0; for (; i < file.length && performance.now() - t < 9; i++) { try { file[i].f(); } catch (e) { console.error(e); } }
  file.splice(0, i); reveil();
  if (file.length) planifier();
}
export const plusTard = (f, jeter) => { file.push({ f, jeter }); planifier(); };

// ------------------------------------------------------------- demandes

function preparer() {
  if (!prochain) { prochain = { cles: [], suites: new Map(), matieres: [] }; setTimeout(partir, lots.size ? 25 : 0); } // pendant un chargement, on laisse les demandes se regrouper
  return prochain;
}
function partir() {
  const l = prochain; prochain = null;
  if (!ouvrier) { ouvrier = new Worker('/ouvrier.js'); ouvrier.onmessage = recevoir; ouvrier.onerror = (e) => console.error('ouvrier', e.message); }
  // De gros paquets, mais pas un seul : le premier se montre pendant que les suivants se lisent.
  for (let i = 0; i < Math.max(1, l.cles.length); i += 1500) {
    const cles = l.cles.slice(i, i + 1500), lot = ++dernierLot;
    lots.set(lot, { cles, suites: l.suites, matieres: i ? [] : l.matieres });
    ouvrier.postMessage({ lot, cle: CLE, corps: JSON.stringify({ cles, matieres: i ? [] : l.matieres }) });
  }
}
/** Demande un element. Les demandes faites dans le meme souffle partent ensemble, dans l'ordre des appels. */
export function demander(cle) {
  if (parCle.has(cle)) return parCle.get(cle);
  const l = preparer();
  const p = new Promise((oui, non) => { l.cles.push(cle); l.suites.set(cle, { oui, non }); }).finally(() => parCle.delete(cle));
  parCle.set(cle, p); p.catch(() => {});
  return p;
}
/** Materiaux portes par autre chose qu'un modele : remplacements poses sur un objet. Leur description part avec le prochain lot. */
const connus = new Set(), decrits = new Set();
export function annoncer(chemins) { const n = [...new Set(chemins)].filter((c) => c && !connus.has(c)); if (n.length) { for (const c of n) connus.add(c); preparer().matieres.push(...n); } }

function recevoir({ data: m }) {
  const l = lots.get(m.lot); if (!l) return;
  if (m.trames) for (const [n, octets] of m.trames) {
    if (n === -1) { const t = JSON.parse(new TextDecoder().decode(octets)); for (const d of t) { connus.add(d.c); decrits.add(d.c); } surMatieres(t); continue; } // avant les modeles qui les portent
    const s = l.suites.get(l.cles[n]); l.suites.delete(l.cles[n]);
    if (s) plusTard(() => (octets ? s.oui(octets) : s.non(new Error('illisible'))), () => s.non(ABANDON()));
  }
  if (m.fini) {
    lots.delete(m.lot);
    const restes = m.erreur && !l.reprise ? l.cles.filter((c) => l.suites.has(c)) : [];
    if (restes.length || (m.erreur && !l.reprise && l.matieres.length)) { // connexion coupee : on redemande une fois ce qui manque
      const lot = ++dernierLot, suites = new Map(restes.map((c) => [c, l.suites.get(c)])); for (const c of restes) l.suites.delete(c);
      lots.set(lot, { cles: restes, suites, matieres: l.matieres, reprise: true });
      setTimeout(() => ouvrier.postMessage({ lot, cle: CLE, corps: JSON.stringify({ cles: restes, matieres: l.matieres }) }), 300);
      return;
    }
    for (const c of l.cles) { const s = l.suites.get(c); if (s) { l.suites.delete(c); s.non(m.erreur ? new Error(m.erreur) : ABANDON()); } }
    for (const c of l.matieres) if (!decrits.has(c)) connus.delete(c); // jamais arrives : on les redemandera
  }
}
/** Abandonne tout ce qui n'est pas encore arrive. */
export function abandonner() { for (const t of file.splice(0)) t.jeter?.(); if (lots.size) ouvrier.postMessage({ annuler: [...lots.keys()] }); for (const [n, l] of lots) recevoir({ data: { lot: n, fini: true } }); }
/** Redemande ce qu'un changement de lieu a fait abandonner : pour ce qui sert partout, comme la carte lointaine. */
export const insister = async (f) => { for (;;) { try { return await f(); } catch (e) { if (!e.abandon) throw e; await new Promise((r) => setTimeout(r, 250)); } } };
export const enAttente = () => file.length + parCle.size;
