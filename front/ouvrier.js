// Tache de fond : lit les reponses du serveur au fil de l'eau et passe a la page des trames entieres, sans jamais la bloquer.
const enCours = new Map(); // numero de lot -> AbortController
const attente = []; let actifs = 0;

onmessage = ({ data: m }) => {
  if (m.annuler) { for (const n of m.annuler) { enCours.get(n)?.abort(); const i = attente.findIndex((x) => x.lot === n); if (i >= 0) { attente.splice(i, 1); postMessage({ lot: n, fini: true }); } } return; }
  attente.push(m); avancer();
};
function avancer() { while (actifs < 4 && attente.length) { actifs++; lire(attente.shift()).finally(() => { actifs--; avancer(); }); } }

async function lire({ lot, cle, corps }) {
  const c = new AbortController(); enCours.set(lot, c);
  let erreur = null, trames = [], envoi = performance.now();
  const passer = () => { if (trames.length) postMessage({ lot, trames }, trames.map((t) => t[1]).filter(Boolean)); trames = []; envoi = performance.now(); };
  try {
    const r = await fetch('/api/flux', { method: 'POST', headers: { 'X-Cle': cle }, body: corps, signal: c.signal });
    if (!r.ok) throw new Error((await r.json().catch(() => ({}))).erreur || `Erreur ${r.status}`);
    const lecteur = r.body.getReader(), tete = new Uint8Array(8), vue = new DataView(tete.buffer);
    let nt = 0, numero = 0, dest = null, nd = 0;
    for (;;) {
      const { done, value } = await lecteur.read();
      if (done) break;
      for (let o = 0; o < value.length;) {
        if (!dest) {
          const n = Math.min(8 - nt, value.length - o); tete.set(value.subarray(o, o + n), nt); nt += n; o += n;
          if (nt < 8) break;
          nt = 0; numero = vue.getInt32(0, true); const taille = vue.getInt32(4, true);
          if (taille <= 0) { trames.push([numero, null]); continue; }
          dest = new Uint8Array(taille); nd = 0;
        }
        const n = Math.min(dest.length - nd, value.length - o); dest.set(value.subarray(o, o + n), nd); nd += n; o += n;
        if (nd === dest.length) { trames.push([numero, dest.buffer]); dest = null; }
      }
      if (trames.length > 40 || performance.now() - envoi > 12) passer();
    }
  } catch (e) { if (e.name !== 'AbortError') erreur = e.message; }
  passer(); enCours.delete(lot); postMessage({ lot, fini: true, erreur });
}
