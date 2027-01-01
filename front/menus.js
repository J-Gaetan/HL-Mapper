// Barre de menus, menus deroulants et icones.
import { $, el } from './commun.js';

const TRACES = {
  neuf: 'M6 3h8l4 4v14H6zM14 3v4h4M12 11v6M9 14h6', dossier: 'M3 7V5h6l2 2h8v3M3 7v12h16l2.500-9H6L3 19', disquette: 'M4 4h13l3 3v13H4zM8 4v5h7V4M7 20v-7h10v7',
  annuler: 'M8 5L4 9l4 4M4 9h10a6 6 0 0 1 0 12h-3', refaire: 'M16 5l4 4-4 4M20 9H10a6 6 0 0 0 0 12h3', fleche: 'M6 3l12 9-5.500 1.200L16 20l-2.600 1.200-3.300-6.700L6 18z',
  deplacer: 'M12 3v18M3 12h18M12 3L9.500 5.500M12 3l2.500 2.500M12 21l-2.500-2.500M12 21l2.500-2.500M3 12l2.500-2.500M3 12l2.500 2.500M21 12l-2.500-2.500M21 12l-2.500 2.500', tourner: 'M20 12a8 8 0 1 1-2.600-5.900M20 3v4.500h-4.500', taille: 'M4 14v6h6M20 10V4h-6M4 20L20 4M9 4H4v5',
  aimant: 'M5 4v8a7 7 0 0 0 14 0V4h-4.500v8a2.500 2.500 0 0 1-5 0V4zM5 8h4.500M14.500 8H19', sol: 'M12 3v11M8.500 10.500L12 14l3.500-3.500M4 19h16', dessus: 'M4 9l8-5 8 5-8 5zM4 14l8 5 8-5', pied: 'M12 4.200a1.300 1.300 0 1 0 .01 0M12 8v6l-3 6M12 14l3 6M8 12l4-4 4 3',
  hitbox: 'M12 3l8 4.500v9L12 21l-8-4.500v-9zM4 7.500l8 4.500 8-4.500M12 12v9', plus: 'M12 5v14M5 12h14', film: 'M4 5h16v14H4zM8 5v14M16 5v14M4 9.700h4M4 14.300h4M16 9.700h4M16 14.300h4',
  archive: 'M3 5h18v4H3zM5 9v10h14V9M10 13h4', retour: 'M12 15V4M8 8l4-4 4 4M4 15v5h16v-5', sortie: 'M12 4v11M8 11l4 4 4-4M4 16v4h16v-4', envoi: 'M4 12l16-8-5 17-4-7zM11 14l9-10',
  reglages: 'M12 9a3 3 0 1 0 .01 0M19 12l2-1.200-2-3.400-2.200.9-1.600-1L15 5h-4l-.4 2.300-1.600 1-2.200-.9-2 3.400L6.700 12l-1.900 1.200 2 3.400 2.200-.9 1.600 1L11 19h4l.4-2.300 1.600-1 2.200.9 2-3.400z',
  etoile: 'M12 4l2.500 5.200 5.700.7-4.200 3.900 1.100 5.700L12 16.700l-5.100 2.800L8 13.800 3.800 9.900l5.700-.7z', globe: 'M12 3a9 9 0 1 0 .01 0M3 12h18M12 3c3 2.500 4 6 4 9s-1 6.500-4 9c-3-2.500-4-6-4-9s1-6.500 4-9z', copie: 'M8 8h11v12H8zM5 16V4h11', oeil: 'M2.500 12S6 5.500 12 5.500 21.500 12 21.500 12 18 18.500 12 18.500 2.500 12 2.500 12zM12 9a3 3 0 1 0 .01 0', corbeille: 'M4 7h16M9 7V4h6v3M6 7l1 13h10l1-13M10 11v5M14 11v5',
  cible: 'M12 5a7 7 0 1 0 .01 0M12 2v6M12 16v6M2 12h6M16 12h6', double: 'M4 4h11v11H4zM9 15v5h11V9h-5', echange: 'M4 8h14l-3.500-3.500M20 16H6l3.500 3.500', origine: 'M5 5v5h5M5.500 10a7.500 7.500 0 1 1-1 4', fichier: 'M6 3h8l4 4v14H6zM14 3v4h4', porte: 'M6 21V3h12v18M3 21h18M14.500 12h.01',
};
export function icone(nom) {
  const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg'), p = document.createElementNS('http://www.w3.org/2000/svg', 'path');
  s.setAttribute('viewBox', '0 0 24 24'); s.setAttribute('aria-hidden', 'true'); p.setAttribute('d', TRACES[nom]); s.append(p); return s;
}
/** Bouton fait d'une seule icone, avec son nom au survol. */
export const bIcone = (nom, titre, f, o = {}) => { const b = el('button', { type: 'button', title: titre, ariaLabel: titre, onclick: f, ...o }); b.append(icone(nom)); return b; };
export function garnir() {
  for (const b of document.querySelectorAll('#barre [data-i]')) { b.append(icone(b.dataset.i)); b.setAttribute('aria-label', b.title); if (b.dataset.t) b.append(el('span', { className: 'mot', textContent: b.dataset.t })); }
}

let ouvert = null; // { menu, ancre }
export function fermerMenu(rendre) { if (!ouvert) return; const { menu, ancre } = ouvert; ouvert = null; menu.remove(); ancre.setAttribute('aria-expanded', false); if (rendre) ancre.focus(); }
/** lignes : null pour un trait, 'Titre', ou { t: texte, k: raccourci, f: action, on: coche, off: indisponible }. */
export function ouvrirMenu(ancre, lignes) {
  const meme = ouvert?.ancre === ancre; fermerMenu(); if (meme) return;
  const m = el('div', { className: 'menu' }); m.setAttribute('role', 'menu');
  for (const l of lignes) {
    if (!l) { m.append(el('hr')); continue; }
    if (typeof l === 'string') { m.append(el('div', { className: 'titre', textContent: l })); continue; }
    const b = el('button', { type: 'button', disabled: !!l.off }, el('span', { textContent: l.t }), l.k ? el('kbd', { textContent: l.k }) : ''); b.setAttribute('role', l.on === undefined ? 'menuitem' : 'menuitemcheckbox'); if (l.on !== undefined) b.setAttribute('aria-checked', !!l.on);
    b.onclick = () => { fermerMenu(); $('c').focus(); l.f(); }; m.append(b);
  }
  document.body.append(m);
  const r = ancre.getBoundingClientRect(); m.style.left = Math.max(4, Math.min(r.left, innerWidth - m.offsetWidth - 6)) + 'px'; m.style.top = r.bottom + 3 + 'px';
  ouvert = { menu: m, ancre }; ancre.setAttribute('aria-expanded', true); m.querySelector('button:not(:disabled)')?.focus({ focusVisible: false });
}
addEventListener('pointerdown', (e) => { if (ouvert && !ouvert.menu.contains(e.target) && !ouvert.ancre.contains(e.target)) fermerMenu(); }, true);
addEventListener('blur', () => fermerMenu()); addEventListener('resize', () => fermerMenu());
addEventListener('keydown', (e) => {
  if (!ouvert) return;
  const l = [...ouvert.menu.querySelectorAll('button:not(:disabled)')], i = l.indexOf(document.activeElement), barre = [...document.querySelectorAll('#menus [data-menu]')], k = barre.indexOf(ouvert.ancre);
  if (e.key === 'Escape') fermerMenu(true); else if (e.key === 'ArrowDown') l[(i + 1) % l.length]?.focus(); else if (e.key === 'ArrowUp') l[(i - 1 + l.length) % l.length]?.focus();
  else if (k >= 0 && e.key === 'ArrowRight') barre[(k + 1) % barre.length].click(); else if (k >= 0 && e.key === 'ArrowLeft') barre[(k - 1 + barre.length) % barre.length].click(); else { e.stopPropagation(); return; } // Entree et Espace activent le bouton vise, le reste ne fait rien derriere le menu
  e.preventDefault(); e.stopPropagation();
}, true);
/** menus : nom -> fonction qui rend ses lignes, relues a chaque ouverture. */
export function creerMenus(menus) {
  for (const b of document.querySelectorAll('#menus [data-menu]')) {
    b.setAttribute('aria-haspopup', 'menu'); b.setAttribute('aria-expanded', false);
    b.onclick = () => ouvrirMenu(b, menus[b.dataset.menu]());
    b.onpointerenter = () => { if (ouvert && ouvert.ancre !== b && ouvert.ancre.dataset.menu) ouvrirMenu(b, menus[b.dataset.menu]()); };
  }
}
