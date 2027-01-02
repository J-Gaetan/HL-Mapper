// Le voyant du serveur, en haut a droite : ou en est la carte en jeu, et ce qu'il reste a faire. Le calcul est dans src/Voyant.cs, l'application montre le meme.
import { $, el, api } from './commun.js';

const RIEN = { ajour: 'Rien à faire : ce que tu as envoyé est en jeu.', attente: "Le serveur recharge la carte, c'est l'affaire de quelques secondes.", vide: 'Ta carte est vide pour le moment.' };
export function creerVoyant({ nom, fenetre, fermer, envoyer, reglages, copier }) {
  let su = null, minuteur = 0, corps = null, enCours = false;
  const contenu = () => {
    const l = [el('h2', { className: 'titrevoyant' }, el('i', { className: su.etat }), su.texte)];
    if (!su.etapes.length) l.push(el('p', { className: 'petit', textContent: RIEN[su.cle] ?? '' }));
    su.etapes.forEach((e, i) => { l.push(el('p', { style: 'margin:0', textContent: (su.etapes.length > 1 ? `${i + 1}. ` : '') + e.texte })); if (e.commande) l.push(el('div', { className: 'commande' }, el('code', { textContent: e.commande }), el('button', { type: 'button', textContent: 'Copier', onclick: () => copier(e.commande) }))); });
    l.push(...su.infos.map((t) => el('p', { className: 'petit', textContent: t })));
    const fort = (t, f) => el('button', { type: 'button', className: 'fort', textContent: t, onclick: () => { $('d').close(); f(); } });
    l.push(el('div', { className: 'rang' }, ['changements', 'jamais'].includes(su.cle) ? fort('Envoyer', envoyer) : ['aucun', 'relais', 'injoignable'].includes(su.cle) ? fort('Ouvrir les Réglages', reglages) : '', fermer())); return l;
  };
  const dessiner = () => {
    const b = $('voyant'); b.hidden = false; b.className = su.etat; b.lastChild.textContent = su.texte;
    if (corps?.isConnected && $('d').open) { const s = JSON.stringify(su); if (corps.su !== s) { corps.su = s; corps.replaceChildren(...contenu()); } } else corps = null;
  };
  async function voir() {
    clearTimeout(minuteur); if (enCours) return; enCours = true; const ouverte = !!corps?.isConnected && $('d').open; let pause = ouverte ? 2000 : 4000;
    try { if (!document.hidden) { su = await api(`serveur?nom=${encodeURIComponent(nom() ?? '')}&frais=${ouverte ? 1 : 0}`); dessiner(); } } catch { pause = 15000; } finally { enCours = false; }
    clearTimeout(minuteur); minuteur = setTimeout(voir, pause);
  }
  const ouvrir = () => { if (!su) return; corps = fenetre(...contenu()); corps.su = JSON.stringify(su); voir(); };
  $('voyant').onclick = ouvrir; document.addEventListener('visibilitychange', () => { if (!document.hidden) voir(); });
  return { voir, ouvrir, aEnvoyer: () => su?.cle === 'changements' };
}
