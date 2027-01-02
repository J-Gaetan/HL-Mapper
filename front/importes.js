// Modeles faits dans Blender et images a toi : les importer, les retrouver dans « À moi », et les faire convertir par Unreal avant l'envoi.
import { $, el, api, avis, pluriel, titres, CLE } from './commun.js';

export const estAMoi = (c) => /^\/Perso\//i.test(c);
const IMAGE = /\.(png|jpe?g|webp|bmp|tga)$/i, IMAGES = '.png,.jpg,.jpeg,.webp,.bmp,.tga';

export function creerImportes(x) {
  let liste = [], occupe = false; const versions = new Map();
  let suite = null;
  const choisir = el('input', { type: 'file', accept: '.glb,' + IMAGES, hidden: true }), photo = el('input', { type: 'file', accept: IMAGES, hidden: true }); document.body.append(choisir, photo);
  choisir.onchange = () => { const f = choisir.files[0]; choisir.value = ''; if (f) prendre(f); };
  photo.onchange = () => { const f = photo.files[0]; photo.value = ''; if (f) prendre(f, '', suite); };
  /** Demande une image ; f recoit la matiere qu'elle est devenue. */
  const image = (f) => { suite = f; photo.click(); };

  async function lister() {
    liste = await api('perso');
    for (const m of liste) { titres.set(m.chemin, m.nom); if (!versions.has(m.chemin)) versions.set(m.chemin, m.version); }
    return liste;
  }

  const prendre = x.essayer(async (f, mode = '', apres = null) => {
    if (occupe) return; const photo = IMAGE.test(f.name);
    if (apres && !photo) throw new Error('Choisis une image PNG ou JPG.');
    if (!photo && !/\.glb$/i.test(f.name)) throw new Error(/\.blend$/i.test(f.name) ? "C'est un fichier Blender. Dans Blender : Fichier > Exporter > glTF 2.0 (.glb), puis glisse le .glb ici." : `${f.name} : l'Atelier importe les modèles .glb et les images PNG ou JPG. Dans Blender : Fichier > Exporter > glTF 2.0.`);
    occupe = true; avis(`Lecture de ${f.name}…`);
    try {
      const r = await fetch(`/api/importer?nom=${encodeURIComponent(f.name.replace(/\.\w+$/, ''))}&mode=${mode}`, { method: 'POST', headers: { 'X-Cle': CLE }, body: f }), j = await r.json(); if (!r.ok) throw new Error(j.erreur);
      if (j.existe) {
        x.fenetre(el('h2', { textContent: photo ? 'Une image porte déjà ce nom' : 'Un modèle porte déjà ce nom' }), el('p', { style: 'margin:0', textContent: `Tu as déjà importé « ${j.nom} ».` }), el('p', { className: 'petit', textContent: photo ? 'La remplacer change tous les objets qui la portent, sur toutes tes cartes.' : 'Le remplacer change tous les exemplaires déjà posés, sur toutes tes cartes.' }),
          el('div', { className: 'rang' }, ...[[photo ? 'La remplacer' : 'Le remplacer', 'remplacer', 'fort'], ['Garder les deux', 'garder', '']].map(([t, m, c]) => el('button', { type: 'button', className: c, textContent: t, onclick: () => { $('d').close(); prendre(f, m, apres); } })), x.fermer('Annuler')));
        return;
      }
      // La page garde ce qu'elle a deja charge : pour voir la nouvelle version, elle se rouvre sur la meme carte.
      if (apres) { await lister(); apres(j.modele.matiere); }
      if (j.remplace && versions.has(j.modele.chemin)) { await x.garder(); avis(`« ${j.modele.nom} » est à jour.`); location.reload(); return; }
      if (apres) { avis(`« ${j.modele.nom} » est posée sur l'objet.`); return; }
      await lister(); await x.montrer(j.modele.chemin); if (photo) { avis(`« ${j.modele.nom} » est dans tes images. Pour en habiller un objet : clique-le, puis Matières > Changer.`); return; } avis(`« ${j.modele.nom} » est importé. « Placer » le pose devant toi, ou glisse-le dans la vue.`);
    } finally { occupe = false; }
  });

  addEventListener('dragover', (e) => { if (e.dataTransfer.types.includes('Files')) { e.preventDefault(); e.dataTransfer.dropEffect = 'copy'; } });
  addEventListener('drop', (e) => { const f = e.dataTransfer.files[0]; if (f) { e.preventDefault(); prendre(f); } });

  /** Sous l'apercu : ce qu'on a remarque en le lisant, et de quoi le retirer. */
  function sous(c) {
    const m = liste.find((l) => l.chemin === c); if (!m) return { boutons: [], notes: [] };
    return {
      boutons: [x.bIcone('corbeille', 'Retirer de mes modèles', x.essayer(async () => {
        if (!await x.confirmer(`Retirer « ${m.nom} » ${m.image ? 'de tes images ? Les objets qui la portent ne la montreront plus.' : "de tes modèles ? Les exemplaires déjà posés ne s'afficheront plus."} Le fichier est mis de côté dans sortie\\mes-modeles\\retires.`, 'Retirer')) return;
        await api('perso-retirer', { chemin: c }); await lister(); x.chercher(); $('apercu').hidden = true;
      }))],
      notes: m.notes.map((n) => el('p', { className: 'petit', textContent: n })),
    };
  }

  /** Le serveur de jeu ne lit pas les .glb : on propose la conversion, ou d'envoyer la carte sans ces modeles. */
  function aConvertir(r, envoyer) {
    const n = r.noms.length, plus = n > 1, que = r.images === n, ue = el('input', { value: r.unreal, placeholder: 'C:\\Program Files\\Epic Games\\UE_4.27', required: true, hidden: !!r.unreal }), mal = el('p', { className: 'petit', role: 'alert' });
    const f = x.fenetre(el('h2', { textContent: que ? plus ? 'Tes images doivent être converties' : 'Ton image doit être convertie' : r.images ? 'Tes modèles et images doivent être convertis' : plus ? 'Tes modèles doivent être convertis' : 'Ton modèle doit être converti' }), el('p', { style: 'margin:0', textContent: `Cette carte emploie ${que ? plus ? `${n} images à toi` : 'une image à toi' : r.images ? `${n} modèles et images à toi` : plus ? `${n} modèles importés` : 'un modèle importé'} : ${r.noms.slice(0, 6).join(', ')}${r.noms.length > 6 ? '…' : ''}.` }),
      el('p', { style: 'margin:0', textContent: 'Le jeu ne lit pas ces fichiers. Unreal Engine 4.27, son moteur, doit les convertir : une seule fois, puis seulement quand l’un d’eux change.' }),
      el('p', { className: 'petit', textContent: r.unreal ? `Unreal trouvé : ${r.unreal}. La première conversion est longue. Tu peux continuer à travailler pendant ce temps.` : "Je ne trouve pas Unreal Engine 4.27 sur ce PC. Il est gratuit : Epic Games Launcher > Unreal Engine > Bibliothèque > +, version 4.27.2. S'il est déjà installé, indique son dossier." }), ue, mal,
      el('div', { className: 'rang' }, el('button', { className: 'fort', textContent: 'Convertir et envoyer' }), el('button', { type: 'button', textContent: que ? plus ? 'Envoyer sans elles' : 'Envoyer sans elle' : plus ? 'Envoyer sans eux' : 'Envoyer sans lui', title: `La carte part tout de suite. ${que ? '' : "Tes modèles seront invisibles en jeu tant qu'ils ne sont pas convertis. "}${r.images ? "Les objets garderont leur matière d'origine tant que tes images ne sont pas converties." : ''}`, onclick: () => { $('d').close(); envoyer(true); } }), x.fermer('Annuler')));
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

  const estImage = (m) => liste.some((l) => l.image && m.toLowerCase().startsWith(l.chemin.split('.')[0].toLowerCase() + '/'));
  return { lister, aConvertir, sous, prendre, image, estImage, ouvrir: () => choisir.click(), liste: () => liste, resume: () => liste.length ? `${[[liste.filter((m) => !m.image).length, 'modèle'], [liste.filter((m) => m.image).length, 'image']].filter(([n]) => n).map(([n, t]) => pluriel(n, t)).join(' et ')} à toi. Double-clic, ou glisse dans la vue.` : 'Un .glb fait dans Blender (Fichier > Exporter > glTF 2.0), ou une image PNG ou JPG. Choisis le fichier ici, ou glisse-le dans la page.' };
}
