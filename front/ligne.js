// Panneau du mode Scenes : la ligne de temps, a la maniere d'un logiciel de montage. Une piste par objet, une pour les effets, une pour les sons.
import { api, avis, el, essayer, nomDe } from './commun.js';
import { COURBES } from './apparitions.js';

const ORDRES = [['centre', 'du centre vers les bords'], ['bords', 'des bords vers le centre'], ['rang', "d'un bout à l'autre"], ['hasard', 'au hasard'], ['ensemble', 'tous ensemble']];
const MARGE = 10, PAS = 0.05;

/** s : ce que les scenes pretent au panneau. */
export function creerPanneau(s) {
  const { barre, x } = s;
  let bulle = null, tenu = null, recent = { etale: 1, ordre: 'centre', effets: true };
  const bouton = (t, f, o = {}) => el('button', { type: 'button', textContent: t, onclick: essayer(f), ...o });
  const L = () => s.courant.etat.ligne, pc = (t) => `${(Math.min(1, Math.max(0, t / L().duree)) * 100).toFixed(3)}%`;
  const texteT = (t) => t.toLocaleString('fr', { minimumFractionDigits: 1, maximumFractionDigits: 2 });

  // ------------------------------------------------------------- menus

  function fermerBulle() { bulle?.remove(); bulle = null; }
  addEventListener('pointerdown', (e) => { if (bulle && !bulle.contains(e.target) && !e.target.closest('[data-menu]')) fermerBulle(); }, true);
  addEventListener('keydown', (e) => { if (e.key === 'Escape' && bulle) { e.stopPropagation(); fermerBulle(); } }, true);
  function ouvrirBulle(b, nom, ...contenu) {
    const deja = bulle?.dataset.nom === nom; fermerBulle(); if (deja) return null;
    bulle = el('div', { className: 'bulle' }, ...contenu); bulle.dataset.nom = nom; barre.append(bulle);
    bulle.style.left = `${Math.max(8, Math.min(b.offsetLeft, barre.clientWidth - bulle.offsetWidth - 8))}px`;
    return bulle;
  }
  const menu = (texte, nom, f, o = {}) => { const b = bouton(texte, () => f(b, nom), o); b.dataset.menu = nom; b.setAttribute('aria-haspopup', 'true'); return b; };

  const TITRES = { entree: 'Faire apparaître', sortie: 'Faire disparaître', anim: 'Animer' };
  function choisirModele(b, sorte) {
    const n = s.mobiles().length;
    if (!n) { avis(`« ${TITRES[sorte]} » : clique d'abord sur un objet dans la vue.`, true); return; }
    const reglages = [];
    if (sorte !== 'anim') { const c = el('input', { type: 'checkbox', checked: recent.effets, onchange: () => { recent.effets = c.checked; } }); reglages.push(el('label', { className: 'c' }, c, el('span', { textContent: 'Avec effet magique et son' }))); }
    if (n > 1) {
      const e = el('input', { type: 'number', min: 0, max: 60, step: 0.1, value: recent.etale, onchange: () => { recent.etale = Math.max(0, +e.value || 0); } }), o = el('select', {}, ...ORDRES.map(([k, t]) => el('option', { value: k, textContent: t, selected: k === recent.ordre })));
      o.onchange = () => { recent.ordre = o.value; }; reglages.push(el('div', { className: 'g2' }, el('label', {}, el('span', { textContent: `Les ${n} objets, étalés sur (s)` }), e), el('label', {}, el('span', { textContent: 'Ordre' }), o)));
    }
    ouvrirBulle(b, sorte, el('div', { className: 'choix' }, ...s.modeles[sorte].map((m) => el('button', { type: 'button', onclick: essayer(() => { fermerBulle(); return s.appliquer(sorte, m, { etale: recent.ordre === 'ensemble' ? 0 : recent.etale, ordre: recent.ordre, effets: recent.effets }); }) }, el('b', { textContent: m.nom }), el('small', { textContent: m.dit })))), ...reglages);
  }
  /** Choix d'un effet ou d'un son : les plus utiles d'abord, tout le jeu en cherchant. */
  function chercher(b, sorte, prendre) {
    const q = el('input', { type: 'search', placeholder: sorte === 'son' ? 'Chercher un son du jeu (en anglais)' : 'Chercher un effet du jeu (en anglais)' }), l = el('div', { className: 'choix liste2' });
    const montrer = (t) => l.replaceChildren(...(t.length ? t.map(([nom, chemin]) => el('button', { type: 'button', title: chemin, onclick: essayer(() => { fermerBulle(); prendre(nom, chemin); }) }, el('b', { textContent: nom }))) : [el('p', { className: 'petit', textContent: 'Rien trouvé. Essaie un mot anglais : smoke, fire, spark, thunder…' })]));
    const base = sorte === 'son' ? s.SONS : s.EFFETS; let m, tour = 0;
    q.oninput = () => { clearTimeout(m); const t = q.value.trim(), ici = ++tour; if (!t) { montrer(base); return; } m = setTimeout(essayer(async () => { const r = await api(`recherche?genre=${sorte === 'son' ? 'sons' : 'effets'}&q=${encodeURIComponent(t)}`); if (ici === tour) montrer(r.modeles.slice(0, 60).map((c) => { const n = nomDe(c); return [n.replace(/^VFX_NS_|_Play$/g, '').replace(/_/g, ' '), sorte === 'son' ? n : c]; })); }), 200); };
    montrer(base); if (ouvrirBulle(b, sorte, q, l)) q.focus();
  }

  // ------------------------------------------------------------- dessin

  /** Un point tout pret peut tomber au meme instant que l'apparition ou la disparition : on n'en montre qu'un. */
  const debutDouble = (l) => l.length > 2 && !l[0].v && l[1].t - l[0].t < s.EPS, finDouble = (l) => l.length > 2 && !l.at(-1).v && l.at(-1).t - l.at(-2).t < s.EPS;
  const roleDe = (l, n) => (n === 0 ? (l[0].v ? 'Départ' : 'Apparition') : n === 1 && debutDouble(l) ? 'Apparition' : (n === l.length - 1 && !l[n].v) || (n === l.length - 2 && finDouble(l)) ? 'Disparition' : 'Point');
  /** « BP_Table_C (SM_Table) » devient « Table », et les objets pareils sont numerotes. */
  function nommer(ids) {
    const court = (id) => (s.trajet(id).ref.nom.match(/\((.+)\)$/)?.[1] ?? s.trajet(id).ref.nom).replace(/^(SM|SK|BP)_/, ''), n = new Map(), noms = ids.map(court);
    for (const k of noms) n.set(k, (n.get(k) ?? 0) + 1);
    const vus = new Map(); return new Map(ids.map((id, i) => { const k = noms[i]; vus.set(k, (vus.get(k) ?? 0) + 1); return [id, n.get(k) > 1 ? `${vus.get(k)}. ${k}` : k]; }));
  }
  const marque = (role, o, titre, ...enfants) => { const b = el('button', { type: 'button', className: role, title: titre, ...o }, ...enfants); b.dataset.role = role; return b; };
  function piste(id, titre) {
    const l = s.points(id), j = s.trajet(id), choisi = !s.joue ? x.choix().includes(id) : s.joue.choix.includes(id), voie = el('div', { className: 'voie' }); voie.dataset.id = id;
    const dernier = l.length - 1, sansDebut = debutDouble(l), sansFin = finDouble(l);
    const bande = marque('bande', {}, `${j.ref.nom} : glisse pour décaler tout son mouvement`); bande.style.left = pc(l[0].t); bande.style.width = `calc(${pc(l.at(-1).t)} - ${pc(l[0].t)})`; if (!j.va) bande.classList.add('entre'); if (!j.vb) bande.classList.add('sort'); voie.append(bande);
    l.forEach((q, n) => {
      if ((!n && sansDebut) || (n === dernier && sansFin)) return;
      const role = roleDe(l, n), p = marque('cle', {}, `${role} à ${s.dire(q.t)}`);
      p.dataset.n = n; p.style.left = pc(q.t); if (role === 'Apparition' || role === 'Disparition') p.classList.add('creux'); if (s.visee?.id === id && s.visee.n === n) p.classList.add('on'); voie.append(p);
    });
    const nom = el('button', { type: 'button', className: 'nompiste' + (choisi ? ' on' : ''), textContent: titre, title: `Choisir ${j.ref.nom} dans la vue`, onclick: (e) => { s.viser(null); s.arretTotal(); const deja = x.choix(); if (choisir([id], e.shiftKey ? deja : [])) return; avis('Il est caché à cet instant : avance le curseur pour le voir.'); } });
    return [nom, voie];
  }
  /** Choisit des objets s'ils se voient a cet instant. */
  function choisir(ids, avec = []) { const l = ids.filter((id) => { const e = x.fiche(id); return e && !e.masque; }); if (!l.length) return false; x.choisir([...new Set([...avec, ...l])]); return true; }
  function rangeeEffets(titre, garde) {
    const l = L().effets.filter((e) => garde(e) && s.ensemble(e.id)[0] === e), voie = el('div', { className: 'voie' });
    const rangs = []; // les effets qui se chevauchent se mettent l'un sous l'autre
    for (const e of [...l].sort((a, b) => a.t - b.t)) {
      const tous = s.ensemble(e.id), fin = Math.max(...tous.map((k) => k.t + k.duree)), large = Math.max(fin - e.t, L().duree * 0.13); let k = rangs.findIndex((t) => t <= e.t + 1e-6); if (k < 0) { k = Math.min(rangs.length, 5); }
      rangs[k] = Math.max(rangs[k] ?? 0, e.t + large);
      const m = marque(e.son ? 'son' : 'effet', { textContent: tous.length > 1 ? `${tous.length} × ${e.nom}` : e.nom }, `${e.nom} à ${s.dire(e.t)}`); m.dataset.effet = e.id; m.style.left = pc(e.t); m.style.width = `max(16px, ${pc(fin - e.t)})`; m.style.top = `${3 + k * 21}px`; if (s.visee?.effet === e.id) m.classList.add('on'); voie.append(m);
    }
    voie.style.height = `${3 + Math.max(1, rangs.length) * 21}px`;
    return [el('span', { className: 'nompiste', textContent: titre }), voie];
  }
  function regle() {
    const d = L().duree, pas = [0.5, 1, 2, 5, 10, 30, 60, 120].find((p) => d / p <= 12) ?? 300, voie = el('div', { className: 'voie regle' }), dedans = el('div', { className: 'dedans' });
    for (let t = 0; t <= d + 1e-6; t += pas) { const g = el('span', { className: 'graduation', textContent: t.toLocaleString('fr') }); g.style.left = pc(t); dedans.append(g); }
    voie.append(dedans); return voie;
  }
  /** Reglages du point ou de l'effet choisi. */
  function details() {
    const v = s.visee; if (!v || s.joue) return null;
    const nb = (valeur, f, o = {}) => el('input', { type: 'number', min: 0, step: 0.1, value: +valeur.toFixed(2), onchange: essayer((e) => f(+e.target.value || 0)), ...o });
    if (v.effet) {
      const e = L().effets.find((k) => k.id === v.effet); if (!e) return null;
      const plusieurs = s.ensemble(e.id).length;
      const r = el('div', { className: 'rang reglage' }, el('b', { textContent: plusieurs > 1 ? `${plusieurs} × ${e.nom}` : e.nom }), el('label', {}, 'à', nb(e.t, (t) => s.reglerEffet(e, { t: Math.max(0, t) })), 's'));
      if (!e.son) {
        r.append(el('label', {}, 'dure', nb(e.duree, (d) => s.reglerEffet(e, { duree: Math.min(120, Math.max(0.1, d)) })), 's'), el('label', {}, 'taille', nb(e.echelle ?? 1, (k) => s.reglerEffet(e, { echelle: Math.min(50, Math.max(0.05, k)) }))));
        if (e.sur) r.append(el('label', { className: 'c' }, el('input', { type: 'checkbox', checked: !!e.suit, onchange: essayer((k) => s.reglerEffet(e, { suit: k.target.checked })) }), el('span', { textContent: "suit l'objet" })));
      } else r.append(el('label', {}, 'entendu à', nb((e.portee ?? 5000) / 100, (m) => s.reglerEffet(e, { portee: Math.min(1000, Math.max(1, m)) * 100 }), { step: 5 }), 'm'));
      if (plusieurs === 1) r.append(bouton('Placer au centre de la vue', () => s.placerEffet(e), { title: "L'effet se joue là où tu regardes, au lieu de rester sur l'objet" }));
      r.append(menu('Changer', 'changer', (b) => chercher(b, e.son ? 'son' : 'effet', (nom, c) => s.reglerEffet(e, { nom, [e.son ? 'son' : 'modele']: c }))), bouton('Supprimer', () => s.oterEffet(e)));
      return r;
    }
    const l = s.points(v.id), q = l?.[v.n]; if (!q) return null;
    const role = roleDe(l, v.n);
    const r = el('div', { className: 'rang reglage' }, el('b', { textContent: role }), el('span', { textContent: `à ${s.dire(q.t)}` }));
    if (role === 'Point' || role === 'Disparition') { const c = el('select', { ariaLabel: "Mouvement jusqu'à ce point" }, ...COURBES.map(([k, t]) => el('option', { value: k, textContent: t, selected: k === l[v.n - 1].c }))); c.onchange = essayer(() => s.courber(v, c.value)); r.append(el('label', {}, 'Arrive ici', c)); if (role === 'Point') r.append(bouton('Supprimer le point', () => s.oterPoint(v), { title: 'Touche Suppr' })); } else if (role === 'Apparition') r.append(menu("Changer d'apparition", 'entree', choisirModele)); else r.append(el('span', { className: 'petit', textContent: 'sa place au début' }));
    return r;
  }

  function dessiner() {
    const defile = barre.querySelector('.ligne-temps')?.scrollTop ?? 0;
    fermerBulle(); barre.textContent = '';
    document.getElementById('modescene').classList.toggle('actif', !barre.hidden);
    if (barre.hidden) return;
    const c = s.courant, choix = el('select', { ariaLabel: 'Scène' }, el('option', { value: '', textContent: s.scenes.length ? 'Choisir une scène' : 'Aucune scène' }), ...s.scenes.map((k) => el('option', { value: k.id, textContent: k.nom, selected: c?.scene === k })));
    choix.onchange = () => { s.arretTotal(); s.viser(null); s.ouvrir(s.scenes.find((k) => k.id === choix.value)); };
    const haut = el('div', { className: 'rang' }, choix, bouton('Nouvelle scène', s.nouvelleScene)); if (!c) haut.append(bouton('Voir un exemple', s.exemple, { title: 'Pose devant toi une petite scène toute faite, à lire puis à modifier' })); barre.append(haut);
    if (!c) { barre.append(el('p', { className: 'petit', textContent: "Une scène, c'est un moment où ta carte s'anime : des objets apparaissent, bougent ou disparaissent, avec des effets et des sons. Crée-en une, ou pars d'un exemple : sa ligne de temps s'ouvre ici." })); return; }
    const { scene, etat, t } = c, etats = scene.etats, lit = !!s.joue?.lit, plusieurs = etats.length > 2, i = etats.indexOf(etat);
    if (plusieurs) haut.append(el('span', { className: 'etapes' }, ...etats.slice(1).map((e, n) => bouton(`${n + 1}. ${e.nom}`, () => { s.viser(null); s.montrer(scene, e, 0); }, { className: e === etat ? 'actif' : '', title: `De « ${etats[n].nom} » à « ${e.nom} ». Double-clic pour renommer.`, ondblclick: essayer(() => s.renommer(e)) })), bouton('▶▶ Tout', s.enchainer, { title: 'Joue toutes les étapes à la suite' })));
    haut.append(bouton('+ Étape', s.nouvelleEtape, { title: 'Une autre ligne de temps à la suite, jouée quand on déclenche la scène de nouveau' }), el('span', { className: 'pousse' }), bouton('Déclencheur', s.declencheur, { title: 'Ce qui lance la scène en jeu : touche, zone, heure, commande' }));
    haut.append(plusieurs ? menu('Supprimer…', 'supprimer', (b) => ouvrirBulle(b, 'supprimer', el('div', { className: 'choix' }, bouton(`L'étape « ${etat.nom} »`, () => { fermerBulle(); return s.supprimer(true); }), bouton('Toute la scène', () => { fermerBulle(); return s.supprimer(false); })))) : bouton('Supprimer la scène', () => s.supprimer(false)));

    const duree = el('input', { type: 'number', min: 0.5, max: 600, step: 0.5, value: L().duree, ariaLabel: 'Durée totale en secondes', onchange: () => s.durer(+duree.value) });
    const milieu = el('div', { className: 'rang' },
      bouton(lit ? '❚❚ Arrêter' : '▶ Lire', s.jouerDepuisIci, { className: 'fort lire', title: 'Barre d’espace' }), bouton('⏮', () => { s.arretTotal(); s.allerAu(0); }, { title: 'Revenir au début', ariaLabel: 'Revenir au début' }), bouton('◀', () => { s.arretTotal(); return s.aLEnvers(); }, { title: "Voir à l'envers : le retour au départ en jeu", ariaLabel: "Lire à l'envers" }),
      el('span', { className: 'instant' }, el('b', { id: 'instant', textContent: texteT(t) }), ' sur ', duree, ' s'),
      menu('Faire apparaître', 'entree', choisirModele), menu('Faire disparaître', 'sortie', choisirModele), menu('Animer', 'anim', choisirModele),
      menu('+ Effet', 'effet', (b) => chercher(b, 'effet', (nom, k) => s.ajouterEffet('effet', nom, k))), menu('+ Son', 'son', (b) => chercher(b, 'son', (nom, k) => s.ajouterEffet('son', nom, k))));
    barre.append(milieu);

    const ids = s.participants(scene).map((id) => [id, s.points(id)]).filter(([, l]) => l).sort((a, b) => a[1][0].t - b[1][0].t || a[1].at(-1).t - b[1].at(-1).t).map(([id]) => id);
    const noms = nommer(ids);
    const dedans = el('div', { className: 'pistes' }, el('span', { className: 'nompiste tete2', textContent: 'secondes' }), regle(), ...rangeeEffets('Effets', (e) => !e.son), ...rangeeEffets('Sons', (e) => e.son), ...ids.flatMap((id) => piste(id, noms.get(id))), el('i', { className: 'curseur' }));
    const lt = el('div', { className: 'ligne-temps', role: 'group', ariaLabel: 'Ligne de temps' }, dedans); lt.onpointerdown = appuyer; barre.append(lt); lt.scrollTop = defile;
    const d = details(); if (d) barre.append(d);
    const coche = el('input', { type: 'checkbox', checked: s.auto, onchange: () => { s.auto = coche.checked; } });
    const conseil = lit ? 'Espace pour arrêter.' : !ids.length && !L().effets.length ? "Pour commencer : clique sur un objet, puis sur « Faire apparaître ». Ou avance le curseur sur la règle et déplace l'objet : son mouvement se crée tout seul."
      : t <= s.EPS && i === 1 ? "Le curseur est au début : ce que tu bouges ici change la place de départ, pour toute la carte. Avance-le pour créer un mouvement."
      : t <= s.EPS ? `Le curseur est au début : ce que tu bouges ici change la fin de « ${etats[i - 1].nom} ».`
      : s.auto ? `À ${s.dire(t)} : déplace, tourne ou agrandis un objet, et un point se pose ici.` : `À ${s.dire(t)} : ce que tu bouges emmène tout son mouvement avec lui.`;
    barre.append(el('div', { className: 'rang bas' }, el('p', { className: 'petit', textContent: conseil }), el('span', { className: 'pousse' }), bouton('◆ Poser un point', s.ajouterPoint, { title: "Pose un point à cet instant pour l'objet choisi, sans le bouger : il y restera jusque-là" }), el('label', { className: 'c petit', title: "Décoché, bouger un objet déplace tout son mouvement au lieu de poser un point" }, coche, el('span', { textContent: 'Bouger crée un point' }))));
    curseur(t);
  }
  function curseur(t) {
    const p = barre.querySelector('.pistes'); if (!p) return;
    p.style.setProperty('--k', Math.min(1, Math.max(0, t / L().duree)));
    const n = barre.querySelector('#instant'); if (n) n.textContent = texteT(t);
  }

  // ------------------------------------------------------------- gestes

  function appuyer(e) {
    if (e.button || s.joue?.lit) { if (s.joue?.lit) s.arretTotal(); return; }
    const m = e.target.closest('[data-role]'), voie = e.target.closest('.voie'); if (!voie) return;
    e.preventDefault(); fermerBulle();
    const r = barre.querySelector('.regle').getBoundingClientRect(), a = (ev) => (ev.clientX - r.left - MARGE) / (r.width - 2 * MARGE) * L().duree, cran = (t, libre) => { t = Math.min(L().duree, Math.max(0, t)); return libre ? t : Math.round(t / PAS) * PAS; };
    const depart = a(e), suivreSouris = (bouger, fin) => {
      if (tenu) return; tenu = true; let vus = false; const x0 = e.clientX;
      const mv = (ev) => { if (!vus && Math.abs(ev.clientX - x0) < 3) return; vus = true; bouger(a(ev), ev); }, up = (ev) => { removeEventListener('pointermove', mv); removeEventListener('pointerup', up); removeEventListener('pointercancel', up); tenu = null; fin(vus, a(ev)); };
      addEventListener('pointermove', mv); addEventListener('pointerup', up); addEventListener('pointercancel', up);
    };
    if (!m) { // la regle, ou le vide d'une piste : on promene le curseur
      s.viser(null); let voulu = cran(depart, e.altKey), pris = null, trame = 0; const vite = () => { trame = 0; if (pris) s.image(voulu); else curseur(voulu); };
      curseur(voulu);
      suivreSouris((t, ev) => { voulu = cran(t, ev.altKey); if (!pris && pris !== false) { pris = false; s.prendre().then(() => { pris = true; if (tenu) s.image(voulu); else { s.image(voulu); s.arreter(); } }); } if (!trame) trame = requestAnimationFrame(vite); }, () => { if (pris) { s.image(voulu); s.arreter(); } else if (pris === null) s.allerAu(voulu); });
      return;
    }
    if (m.dataset.effet) {
      const ef = L().effets.find((k) => k.id === m.dataset.effet), t0 = ef.t; let t1 = t0;
      suivreSouris((t, ev) => { t1 = cran(t0 + t - depart, ev.altKey); m.style.left = pc(t1); curseur(t1); }, (vus) => { s.viser({ effet: ef.id }); if (vus) { s.reglerEffet(ef, { t: Math.round(t1 * 100) / 100 }); } s.allerAu(t1); });
      return;
    }
    const id = voie.dataset.id;
    if (m.dataset.role === 'cle') {
      const n = +m.dataset.n, g = s.saisir([id]), t0 = s.points(id)[n].t; let t1 = t0;
      suivreSouris((t, ev) => { t1 = s.glisserPoint(g, { id, n }, cran(t0 + t - depart, ev.altKey)); m.style.left = pc(t1); const l = s.points(id), b = voie.querySelector('.bande'); b.style.left = pc(l[0].t); b.style.width = `calc(${pc(l.at(-1).t)} - ${pc(l[0].t)})`; curseur(t1); }, (vus) => { if (vus) s.lacher(g, t1); else s.allerAu(t0); choisir([id]); s.viser({ id, n }); dessiner(); });
      return;
    }
    const sel = x.choix(), ids = sel.includes(id) ? sel.filter((k) => s.points(k)) : [id], g = s.saisir(ids), t0 = s.points(id)[0].t, ici = s.courant.t;
    suivreSouris((t, ev) => { const d = s.glisser(g, cran(t0 + t - depart, ev.altKey) - t0); for (const v of barre.querySelectorAll('.voie[data-id]')) if (ids.includes(v.dataset.id)) { const l = s.points(v.dataset.id); v.querySelector('.bande').style.left = pc(l[0].t); for (const k of v.querySelectorAll('.cle')) k.style.left = pc(l[k.dataset.n].t); } for (const k of barre.querySelectorAll('[data-effet]')) k.style.left = pc(L().effets.find((q) => q.id === k.dataset.effet).t); curseur(t0 + d); }, (vus, t) => { if (vus) s.lacher(g, ici); else { s.viser(null); s.allerAu(cran(t, false)); } choisir([id], ids.length > 1 ? ids : []); });
  }
  return { dessiner, curseur, fermerBulle };
}
