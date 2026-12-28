// Explorateur des archives du jeu : dossiers, recherche, apercu et export. L'equivalent du RPF Explorer.
import { $, api, avis, CLE, el, essayer, nomDe, nombre, pluriel } from './commun.js';

const NATURES = [[/^SM_/i, 'modèle'], [/^SK_/i, 'modèle animé'], [/^T_/i, 'texture'], [/^(MI?|MF|MPC)_/i, 'matière'], [/^BP_/i, 'objet du jeu'], [/_anm$|^Anim/i, 'animation'], [/^(NS|VFX|P)_/i, 'effet']];
const nature = (f) => (f.ext === 'umap' ? 'niveau' : f.ext !== 'uasset' ? f.ext : NATURES.find(([m]) => m.test(f.nom))?.[1] ?? 'données');
const poids = (n) => (n > 1e6 ? `${(n / 1e6).toFixed(1)} Mo` : `${Math.max(1, Math.round(n / 1e3))} Ko`);

/** x : visionneuse, poserNeuf, ouTrouver, exporterModele. */
export function creerFichiers(x) {
  const d = $('fichiers'); let vue = null, chemin = '/Game', jeton = 0;
  const liste = el('div', { className: 'liste' }), fil = el('div', { className: 'fil' }), apercu = el('div', { className: 'apercu' });
  const q = el('input', { placeholder: 'Chercher dans tous les fichiers', ariaLabel: 'Chercher dans tous les fichiers' });
  d.append(el('header', {}, el('h2', { textContent: 'Fichiers du jeu' }), q, el('button', { textContent: 'Fermer', onclick: () => d.close() })), el('div', { className: 'corps' }, el('div', { className: 'gauche' }, fil, liste), apercu));
  d.addEventListener('close', () => { vue?.arreter(); vue = null; apercu.replaceChildren(); });

  function lignes(dossiers, fichiers, total) {
    liste.textContent = '';
    for (const n of dossiers) liste.append(el('button', { className: 'ligne', onclick: () => aller(`${chemin}/${n}`) }, el('span', { textContent: `${n}/` })));
    for (const f of fichiers) { const b = el('button', { className: 'ligne', title: f.chemin }, el('span', { textContent: f.nom }), el('small', { textContent: `${nature(f)}, ${poids(f.taille)}` })); b.onclick = () => { liste.querySelector('.on')?.classList.remove('on'); b.classList.add('on'); ouvrir(f); }; liste.append(b); }
    if (total > fichiers.length) liste.append(el('p', { className: 'petit', textContent: `${nombre(total - fichiers.length)} autres : précise ta recherche.` }));
    if (!dossiers.length && !fichiers.length) liste.append(el('p', { className: 'petit', textContent: 'Rien ici.' }));
  }
  const aller = essayer(async (c) => {
    const r = await api('dossier?c=' + encodeURIComponent(c)); chemin = r.chemin; q.value = ''; fil.textContent = '';
    const parts = chemin.split('/').filter(Boolean); fil.append(el('button', { textContent: 'Archives', onclick: () => aller('') }));
    parts.forEach((p, i) => fil.append(el('span', { textContent: '/' }), el('button', { textContent: p, onclick: () => aller('/' + parts.slice(0, i + 1).join('/')) })));
    lignes(r.dossiers, r.fichiers, r.total);
  });
  let pause; q.oninput = () => { clearTimeout(pause); pause = setTimeout(essayer(async () => { const n = ++jeton; if (!q.value.trim()) { aller(chemin); return; } const r = await api('dossier?q=' + encodeURIComponent(q.value)); if (n === jeton) { fil.textContent = pluriel(r.total, 'fichier') + ' trouvé' + (r.total > 1 ? 's' : ''); lignes([], r.fichiers, r.total); } }), 250); };

  const telecharger = (blob, nom) => { const a = el('a', { href: URL.createObjectURL(blob), download: nom }); a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 10000); };
  const image = async (c) => new Blob([(await api('image?c=' + encodeURIComponent(c), null, true)).octets], { type: 'image/png' });
  const ouvrir = essayer(async (f) => {
    const n = ++jeton; vue?.arreter(); vue = null; apercu.replaceChildren(el('p', { className: 'petit', textContent: 'Lecture…' }));
    let r; try { r = await api(`fichier?ext=${f.ext}&c=${encodeURIComponent(f.chemin)}`); } catch (e) { if (n === jeton) apercu.replaceChildren(el('p', { className: 'petit', textContent: `Lecture impossible : ${e.message}` })); return; }
    if (n !== jeton) return;
    const actif = `${f.chemin}.${f.nom}`, rang = el('div', { className: 'rang' }), faits = el('p', { className: 'petit' }), grand = el('div', { className: 'grand' });
    const b = (t, g, o) => rang.append(el('button', { textContent: t, onclick: essayer(g), ...o }));
    apercu.replaceChildren(el('h2', { textContent: f.nom }), faits, rang, grand, el('details', { open: r.type === 'donnees' || r.type === 'matiere' || r.type === 'niveau' }, el('summary', { textContent: 'Propriétés' }), el('pre', { textContent: r.json })));
    faits.textContent = `${r.classe}, ${poids(f.taille)}`;
    if (r.type === 'modele') {
      b('Poser dans la vue', () => { d.close(); x.poserNeuf(actif); }, { className: 'fort' }); b('Où est-il dans le monde ?', () => { d.close(); x.ouTrouver(actif); }); b('Exporter en .glb', () => x.exporterModele(actif));
      vue = await x.visionneuse.montrer(actif, grand); if (n !== jeton) { vue.arreter(); return; }
      const t = vue.f.boite.getSize(vue.f.boite.min.clone()), tri = vue.f.geo.index.count / 3;
      faits.textContent = `${r.classe}, ${nombre(tri)} triangles, ${pluriel(vue.f.sections.length, 'matière')}, ${pluriel(vue.f.dn, 'niveau')} de détail, ${[t.x, t.z, t.y].map((v) => v.toFixed(2)).join(' × ')} m`;
    } else if (r.type === 'texture') {
      faits.textContent = `${r.infos.largeur} × ${r.infos.hauteur}, ${r.infos.format.replace('PF_', '')}, ${poids(f.taille)}`;
      const blob = await image(actif); if (n !== jeton) return;
      const i = el('img', { alt: f.nom, src: URL.createObjectURL(blob) }); i.onload = () => URL.revokeObjectURL(i.src); grand.classList.add('damier'); grand.append(i);
      b('Enregistrer en PNG', () => telecharger(blob, f.nom + '.png'), { className: 'fort' });
    } else grand.remove();
    b('Copier le chemin', () => navigator.clipboard.writeText(actif).then(() => avis('Chemin copié')));
    b('Enregistrer les propriétés', () => telecharger(new Blob([r.json], { type: 'application/json' }), f.nom + '.json'));
  });
  return { ouvrir: (c) => { if (!d.open) d.showModal(); if (c) { const i = c.lastIndexOf('/'); aller(c.slice(0, i)).then(() => ouvrir({ nom: nomDe(c), chemin: c.split('.')[0], ext: 'uasset', taille: 0 })); } else if (!liste.childElementCount) aller(chemin); } };
}
