// Kits : un groupe d'objets enregistre une fois, repose partout.
import * as THREE from 'three';
import { $, api, avis, el, essayer, pluriel, versJeu } from './commun.js';

/** x : ce que l'editeur prete. */
export function creerKits(x) {
  let noms = [];
  const contenus = new Map();
  const lire = (nom) => { if (!contenus.has(nom)) contenus.set(nom, api('kit?nom=' + encodeURIComponent(nom)).catch((e) => { contenus.delete(nom); throw e; })); return contenus.get(nom); };
  const placer = (e, o, sens) => { const f = x.copie(e), d = (t) => { for (const i of [0, 1, 2]) t[i] = +(t[i] + sens * o[i]).toFixed(3); }; d(f.t); f.pieces?.forEach((p) => d(p.t)); return f; };

  const enregistrer = essayer(async (ids) => {
    noms = await api('kits');
    const b = x.boiteDe(ids), c = b.getCenter(new THREE.Vector3()); c.y = b.min.y;
    const o = versJeu(c, new THREE.Quaternion(), new THREE.Vector3(1, 1, 1)); // le pied du groupe
    const objets = ids.map((id) => { const { modele, habits, classe, nom, g, t, pieces, collision, couche, vif, porte, plus } = placer(x.fiche(id), o, -1); return { porte, plus, modele, habits, classe: /^BP_/.test(classe ?? '') ? classe : 'Ajout', nom, g: g === 'vivants' ? g : 'objets', t, pieces: pieces?.map((p) => ({ modele: p.modele, habits: p.habits || '', g: p.g || 'objets', t: p.t })), collision, couche, vif }; });
    const n = el('input', { required: true, maxLength: 40, pattern: "[\\p{L}\\p{N}][\\p{L}\\p{N} _\\-]*", title: 'Lettres, chiffres, espaces, - et _', placeholder: 'Coin lecture' });
    const f = x.fenetre(el('h2', { textContent: 'Enregistrer comme kit' }), el('p', { className: 'petit', style: 'margin:0', textContent: `${pluriel(objets.length, 'élément')}. Tu le retrouveras dans l'onglet Objets, « Kits », pour toutes tes cartes.` }), el('label', {}, el('span', { textContent: 'Nom' }), n), el('div', { className: 'rang' }, el('button', { className: 'fort', textContent: 'Enregistrer' }), x.fermer('Annuler')));
    f.onsubmit = essayer(async (ev) => {
      const nom = n.value.trim();
      if (noms.some((k) => k.toLowerCase() === nom.toLowerCase()) && !n.dataset.sur) { ev.preventDefault(); n.dataset.sur = '1'; f.querySelector('.fort').textContent = 'Remplacer'; avis(`Le kit « ${nom} » existe déjà. Clique sur Remplacer, ou change le nom.`, true); n.oninput = () => { delete n.dataset.sur; f.querySelector('.fort').textContent = 'Enregistrer'; }; return; }
      await api('kit', { format: 1, nom, objets, remplacer: !!n.dataset.sur }); contenus.delete(nom); avis(`Kit « ${nom} » enregistré.`);
      if ($('genreobjet').value === 'kits') montrer();
    });
  });

  const poser = essayer(async (nom) => {
    const k = await lire(nom), o = versJeu(x.devant(), new THREE.Quaternion(), new THREE.Vector3(1, 1, 1));
    x.ajouter(k.objets.map((e) => placer(e, o, 1))); avis(`Kit « ${nom} » posé.`); $('c').focus();
  });
  const retirer = essayer(async (nom) => {
    if (!await x.confirmer(`Retirer le kit « ${nom} » de la liste ? Ce que tu as déjà posé reste sur tes cartes.`, 'Retirer')) return;
    await api('kit-retirer', { nom }); contenus.delete(nom); montrer();
  });
  async function montrer() {
    const q = $('qobjet').value.toLowerCase().trim(); noms = await api('kits');
    if ($('genreobjet').value !== 'kits') return;
    const vus = noms.filter((n) => n.toLowerCase().includes(q));
    x.grille($('objets'), vus.map((nom) => ({ cle: nom, titre: nom, retirer: () => retirer(nom), dessiner: async (c, encore) => { const k = await lire(nom); if (encore()) await x.visionneuse.vignetteGroupe(k.objets.flatMap((e) => [...x.morceaux(e)].map((m) => ({ modele: m.modele, habits: m.habits, t: m.ou.t }))), c, encore); } })), poser, $('objets'));
    $('nobjets').textContent = noms.length ? `${pluriel(noms.length, 'kit')}. Clique pour en poser un devant toi.` : 'Aucun kit pour le moment. Sélectionne plusieurs objets, puis menu Édition, « Enregistrer comme kit ».';
  }
  return { enregistrer, poser, montrer };
}
