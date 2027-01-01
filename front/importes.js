// Modeles faits dans Blender : importer un .glb, le retrouver dans « À moi », et le faire convertir par Unreal avant l'envoi.
import { $, el, api, avis, pluriel, titres, CLE } from './commun.js';

export const estAMoi = (c) => /^\/Perso\//i.test(c);

export function creerImportes(x) {
  let liste = [], occupe = false; const versions = new Map();
  const choisir = el('input', { type: 'file', accept: '.glb', hidden: true }); document.body.append(choisir);
  choisir.onchange = () => { const f = choisir.files[0]; choisir.value = ''; if (f) prendre(f); };

  async function lister() {
    liste = await api('perso');
    for (const m of liste) { titres.set(m.chemin, m.nom); if (!versions.has(m.chemin)) versions.set(m.chemin, m.version); }
    return liste;
  }

  const prendre = x.essayer(async (f, mode = '') => {
    if (occupe) return;
    if (!/\.glb$/i.test(f.name)) throw new Error(/\.blend$/i.test(f.name) ? "C'est un fichier Blender. Dans Blender : Fichier > Exporter > glTF 2.0 (.glb), puis glisse le .glb ici." : `${f.name} : l'Atelier importe les fichiers .glb. Dans Blender : Fichier > Exporter > glTF 2.0.`);
    occupe = true; avis(`Lecture de ${f.name}…`);
    try {
      const r = await fetch(`/api/importer?nom=${encodeURIComponent(f.name.replace(/\.glb$/i, ''))}&mode=${mode}`, { method: 'POST', headers: { 'X-Cle': CLE }, body: f }), j = await r.json(); if (!r.ok) throw new Error(j.erreur);
      if (j.existe) {
        x.fenetre(el('h2', { textContent: 'Un modèle porte déjà ce nom' }), el('p', { style: 'margin:0', textContent: `Tu as déjà importé « ${j.nom} ».` }), el('p', { className: 'petit', textContent: 'Le remplacer change tous les exemplaires déjà posés, sur toutes tes cartes.' }),
          el('div', { className: 'rang' }, ...[['Le remplacer', 'remplacer', 'fort'], ['Garder les deux', 'garder', '']].map(([t, m, c]) => el('button', { type: 'button', className: c, textContent: t, onclick: () => { $('d').close(); prendre(f, m); } })), x.fermer('Annuler')));
        return;
      }
      // La page garde ce qu'elle a deja charge : pour voir la nouvelle version, elle se rouvre sur la meme carte.
      if (j.remplace && versions.has(j.modele.chemin)) { await x.garder(); avis(`« ${j.modele.nom} » est à jour.`); location.reload(); return; }
      await lister(); await x.montrer(j.modele.chemin); avis(`« ${j.modele.nom} » est importé. « Placer » le pose devant toi, ou glisse-le dans la vue.`);
    } finally { occupe = false; }
  });

  addEventListener('dragover', (e) => { if (e.dataTransfer.types.includes('Files')) { e.preventDefault(); e.dataTransfer.dropEffect = 'copy'; } });
  addEventListener('drop', (e) => { const f = e.dataTransfer.files[0]; if (f) { e.preventDefault(); prendre(f); } });

  /** Sous l'apercu : ce qu'on a remarque en le lisant, et de quoi le retirer. */
  function sous(c) {
    const m = liste.find((l) => l.chemin === c); if (!m) return { boutons: [], notes: [] };
    return {
      boutons: [x.bIcone('corbeille', 'Retirer de mes modèles', x.essayer(async () => {
        if (!await x.confirmer(`Retirer « ${m.nom} » de tes modèles ? Les exemplaires déjà posés ne s'afficheront plus. Le fichier est mis de côté dans sortie\\mes-modeles\\retires.`, 'Retirer')) return;
        await api('perso-retirer', { chemin: c }); await lister(); x.chercher(); $('apercu').hidden = true;
      }))],
      notes: m.notes.map((n) => el('p', { className: 'petit', textContent: n })),
    };
  }

  /** Le serveur de jeu ne lit pas les .glb : on propose la conversion, ou d'envoyer la carte sans ces modeles. */
  function aConvertir(r, envoyer) {
    const plus = r.noms.length > 1, ue = el('input', { value: r.unreal, placeholder: 'C:\\Program Files\\Epic Games\\UE_4.27', required: true, hidden: !!r.unreal }), mal = el('p', { className: 'petit', role: 'alert' });
    const f = x.fenetre(el('h2', { textContent: plus ? 'Tes modèles doivent être convertis' : 'Ton modèle doit être converti' }), el('p', { style: 'margin:0', textContent: `Cette carte emploie ${plus ? `${r.noms.length} modèles importés` : 'un modèle importé'} : ${r.noms.slice(0, 6).join(', ')}${r.noms.length > 6 ? '…' : ''}.` }),
      el('p', { style: 'margin:0', textContent: 'Le jeu ne lit pas les .glb. Unreal Engine 4.27, son moteur, doit les convertir : une seule fois, puis seulement quand un modèle change.' }),
      el('p', { className: 'petit', textContent: r.unreal ? `Unreal trouvé : ${r.unreal}. La première conversion est longue. Tu peux continuer à travailler pendant ce temps.` : "Je ne trouve pas Unreal Engine 4.27 sur ce PC. Il est gratuit : Epic Games Launcher > Unreal Engine > Bibliothèque > +, version 4.27.2. S'il est déjà installé, indique son dossier." }), ue, mal,
      el('div', { className: 'rang' }, el('button', { className: 'fort', textContent: 'Convertir et envoyer' }), el('button', { type: 'button', textContent: plus ? 'Envoyer sans eux' : 'Envoyer sans lui', title: "La carte part tout de suite. Tes modèles seront invisibles en jeu tant qu'ils ne sont pas convertis.", onclick: () => { $('d').close(); envoyer(true); } }), x.fermer('Annuler')));
    f.onsubmit = async (e) => { e.preventDefault(); try { await api('convertir', { nom: r.nom, modeles: r.aConvertir, unreal: r.unreal ? null : ue.value }); $('d').close(); suivre(envoyer); } catch (y) { mal.textContent = y.message; } };
  }

  async function suivre(envoyer) {
    const texte = el('span'), temps = el('small'), b = el('div', { id: 'conversion', role: 'status' }, el('div', {}, texte, temps), el('button', { type: 'button', textContent: 'Arrêter', onclick: () => api('conversion-arreter', {}).catch(() => {}) })); $('conversion')?.remove(); document.body.append(b);
    for (;;) {
      let e; try { e = await api('conversion'); } catch { await new Promise((s) => setTimeout(s, 2000)); continue; }
      texte.textContent = e.texte || 'Conversion…'; temps.textContent = `${Math.floor(e.secondes / 60)} min ${String(e.secondes % 60).padStart(2, '0')} s. La carte partira toute seule ensuite.`;
      if (!e.enCours) { b.remove(); if (e.erreur) { x.fenetre(el('h2', { textContent: 'Conversion interrompue' }), el('p', { style: 'margin:0;overflow-wrap:anywhere', textContent: e.erreur }), el('div', { className: 'rang' }, x.fermer(), el('button', { type: 'button', textContent: 'Envoyer sans eux', onclick: () => { $('d').close(); envoyer(true); } }))); } else envoyer(false); return; }
      await new Promise((s) => setTimeout(s, 700));
    }
  }

  return { lister, aConvertir, sous, prendre, ouvrir: () => choisir.click(), liste: () => liste, resume: () => liste.length ? `${pluriel(liste.length, 'modèle')} à toi. Double-clic, ou glisse dans la vue.` : 'Dans Blender : Fichier > Exporter > glTF 2.0 (.glb). Choisis ensuite le fichier ici, ou glisse-le dans la page.' };
}
