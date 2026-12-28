// Mode Scenes : une piece a plusieurs etats, et des transitions entre eux.
import * as THREE from 'three';
import { $, el, essayer, lire, pluriel, retenir, versJeu } from './commun.js';
import Mouvement from '../src/web/ressource/server/mouvement.js';

export const STYLES = [['glisser', 'Glisser'], ['soulever', 'Se soulever puis se poser'], ['tourbillon', 'Tourbillonner'], ['retrecir', 'Rétrécir puis grandir'], ['net', 'Changer net']];
const ORDRES = [['ensemble', 'Tous ensemble'], ['centre', 'Du centre vers les bords'], ['bords', 'Des bords vers le centre'], ['rang', "D'un bout à l'autre"], ['hasard', 'Au hasard']];
const REGLAGES = { style: 'soulever', duree: 2, etale: 1.5, ordre: 'centre', hauteur: 120, nuage: false, son: '', tenir: 60 };
const memeVif = (a, b) => JSON.stringify(a?.vif ?? null) === JSON.stringify(b?.vif ?? null);

/** x : ce que l'editeur prete aux scenes. */
export function creerScenes(x) {
  const { modifs, copie, change, synchroniser, natif, bouge } = x;
  const base = new Map(); // la carte au depart, sans aucune scene
  let scenes = [], courant = null, joue = null; // courant : { scene, etat }
  const neuf = () => Math.random().toString(36).slice(2, 9);
  const enEtat = () => !!courant && courant.etat !== courant.scene.etats[0];
  const autres = (id, sauf) => scenes.some((s) => s.etats.some((e) => e !== sauf && e.objets.has(id)));

  const auDepart = (e) => ({ ...copie(e), masque: false, t: [...e.t0], pieces: e.pieces?.map((p) => ({ ...p, t: [...(p.t0 ?? p.t)] })) });
  /** Un objet tel qu'il est dans un etat. */
  function dans(id, etat) {
    const e = etat?.objets.get(id) ?? base.get(id) ?? natif(id);
    if (e) return copie(e);
    for (const s of scenes) for (const k of s.etats) { const d = k.objets.get(id); if (d?.cle) return auDepart(d); }
    return null;
  }
  const pareil = (a, b) => !!a.masque === !!b.masque && a.collision === b.collision && !bouge(a.t, b.t) && !a.pieces?.some((p, i) => !b.pieces?.[i] || bouge(p.t, b.pieces[i].t)) && memeVif(a, b);

  /** Range chaque modification la ou elle compte : au depart, ou dans l'etat affiche. */
  function noter(ids) {
    for (const id of ids) {
      const e = modifs.get(id);
      if (!enEtat()) {
        if (e) base.set(id, copie(e));
        else if (base.has(id) && !base.get(id).cle && autres(id)) { const m = { ...base.get(id), masque: true }; base.set(id, m); modifs.set(id, copie(m)); synchroniser(id); } else base.delete(id);
        continue;
      }
      const o = courant.etat.objets, b = base.get(id) ?? (e?.cle ? natif(id) ?? auDepart(e) : natif(id));
      if (e) {
        if (!b) base.set(id, { ...copie(e), masque: true }); // n'existe que dans cet etat
        if (b && pareil(e, b)) o.delete(id); else o.set(id, copie(e));
      } else if (b && !b.cle) {
        if (!b.masque) { o.set(id, { ...copie(b), masque: true }); } else { o.delete(id); if (!autres(id)) base.delete(id); }
      } else { const n = natif(id); if (n && b && !pareil(n, b)) o.set(id, n); else o.delete(id); }
    }
    if (enEtat()) dessiner();
  }

  /** Affiche la carte dans un etat. */
  function montrer(scene, etat) {
    arreter();
    const touches = new Set([...(courant?.etat.objets.keys() ?? []), ...(etat?.objets.keys() ?? [])]);
    courant = scene ? { scene, etat } : null;
    for (const id of touches) poserDans(id, etat);
    x.choisir(x.choix().filter((id) => !modifs.get(id)?.masque)); x.rafraichir(true); dessiner();
  }
  function poserDans(id, etat) {
    const e = etat?.objets.get(id) ?? base.get(id);
    if (e && (!e.cle || change(e))) modifs.set(id, copie(e)); else modifs.delete(id);
    synchroniser(id);
  }

  // ------------------------------------------------------------- apercu

  /** Groupes qui bougent entre deux etats, sous la forme lue par le serveur. */
  function groupe(id, etats) {
    const vues = etats.map((k) => dans(id, k)), ref = vues.find((v) => v && !v.masque);
    if (!ref) return null;
    return { id, ref, vifs: ref.vif && vues.map((v) => (v && !v.masque ? v : null)), poses: vues.map((v) => ({ t: (v ?? ref).t, visible: v && !v.masque ? 1 : 0 })), membres: [...x.morceaux(ref)].map((m) => ({ ...m, place: Mouvement.relatif(ref.t, m.ou.t) })), styles: etats.map((k) => k.objets.get(id)?.style || null), retards: etats.map((k) => k.objets.get(id)?.retard || 0) };
  }
  function participants(scene) { const s = new Set(); for (const k of scene.etats) for (const id of k.objets.keys()) s.add(id); return [...s]; }

  /** Interrompt l'apercu et montre l'etat d'arrivee. */
  function arreter() { if (!joue) return; const j = joue; joue = null; x.eclats.clear(); cancelAnimationFrame(j.image); for (const id of j.ids) poserDans(id, j.vers); x.rafraichir(true); dessiner(); }
  /** Revient a l'etat ou un changement a ete fait, pour l'annuler ou le refaire. */
  function retourner(ou) { const cle = (c) => (c && c.etat !== c.scene.etats[0] ? c.etat : null); if (cle(ou) !== cle(courant)) montrer(ou?.scene ?? courant.scene, ou?.etat ?? courant.scene.etats[0]); }
  const cadre = (v, e) => (morceau) => { const m = v.membres.find((n) => n.morceau === morceau), p = Mouvement.composer(e.pose, m.place); return [...p.slice(0, 7), ...p.slice(7).map((s) => s * Math.max(1e-4, e.taille))]; };
  async function jouer(vers) {
    if (!courant) return;
    const { scene, etat: de } = courant;
    if (de === vers) return;
    arreter(); x.choisir([]);
    const ids = [...new Set([...de.objets.keys(), ...vers.objets.keys()])], j = { ids, vers, image: 0 };
    joue = j;
    const g = ids.map((id) => { const v = groupe(id, [de, vers]); return v && { ...v, a: v.poses[0], b: v.poses[1] }; }).filter((v) => v && (v.a.visible || v.b.visible) && (v.a.visible !== v.b.visible || bouge(v.a.t, v.b.t) || (v.vifs && !memeVif(...v.vifs))));
    for (const v of g) { modifs.set(v.id, { ...copie(v.ref), masque: false }); x.instances(v.id, false); x.poser(v.id); x.placer(v.id, cadre(v, { pose: v.a.t, taille: v.a.visible })); }
    courant = { scene, etat: vers }; dessiner();
    await x.reposer();
    if (joue !== j) return;
    const r = vers.reglages, debuts = Mouvement.departs(g.map((v) => (v.a.visible ? v.a.t : v.b.t)), r.etale, r.ordre), t0 = performance.now();
    await new Promise((fini) => {
      const pas = (maintenant) => {
        if (joue !== j) return fini();
        const t = Math.max(0, maintenant - t0) / 1000;
        let reste = false, lampes = false;
        g.forEach((v, i) => {
          const k = r.duree > 0 ? Math.min(1, Math.max(0, (t - (v.vifs ? 0 : debuts[i] + v.retards[1])) / r.duree)) : t >= debuts[i] ? 1 : 0;
          const e = Mouvement.etape(v.a.t, v.a.visible, v.b.t, v.b.visible, k, v.vifs ? 'glisser' : v.styles[1] || r.style, r.hauteur); // une lumiere ou un personnage ne tourbillonne pas
          if (v.ref.vif?.genre === 'lumiere') { x.eclat(v.id, v.vifs[0]?.vif, v.vifs[1]?.vif, k, e.pose); lampes = true; }
          if (k < 1) reste = true;
          x.placer(v.id, cadre(v, e));
        });
        if (lampes) x.lampes();
        if (reste) j.image = requestAnimationFrame(pas); else { arreter(); fini(); }
      };
      j.image = requestAnimationFrame(pas);
    });
  }

  /** Joue tous les etats a la suite, comme le fera le serveur, avec des pauses raccourcies. */
  let chaine = null;
  async function enchainer() {
    if (chaine) { chaine = null; arreter(); dessiner(); return; }
    const ici = chaine = {}, s = courant.scene;
    while (chaine === ici && courant?.scene === s) {
      await jouer(s.etats[(s.etats.indexOf(courant.etat) + 1) % s.etats.length]); dessiner();
      if (chaine === ici) await new Promise((r) => setTimeout(r, Math.min(2500, (courant?.etat.reglages.tenir ?? 2) * 1000)));
    }
    if (chaine === ici) { chaine = null; dessiner(); }
  }

  // ------------------------------------------------------------- barre

  const barre = $('scenes');
  const bouton = (t, f, o = {}) => el('button', { textContent: t, onclick: essayer(f), ...o });
  const nommer = (titre, valeur, pris) => new Promise((r) => {
    const n = el('input', { value: valeur, required: true, maxLength: 30, pattern: "[\\p{L}\\p{N} _\\-]+", title: 'Lettres, chiffres, espaces, - et _' });
    let v = null;
    const f = x.fenetre(el('h2', { textContent: titre }), el('label', {}, el('span', { textContent: 'Nom' }), n), el('div', { className: 'rang' }, el('button', { className: 'fort', textContent: 'Valider' }), x.fermer('Annuler')));
    f.onsubmit = (e) => { if (pris.some((p) => p.toLowerCase() === n.value.trim().toLowerCase())) { e.preventDefault(); n.setCustomValidity('Ce nom est déjà pris.'); n.reportValidity(); n.oninput = () => n.setCustomValidity(''); return; } v = n.value.trim(); };
    $('d').addEventListener('close', () => r(v), { once: true }); n.select();
  });

  async function nouvelleScene() {
    const nom = await nommer('Nouvelle scène', scenes.length ? `Scène ${scenes.length + 1}` : 'Salle de duel', scenes.map((s) => s.nom));
    if (!nom) return;
    const s = { id: neuf(), nom, etats: [{ id: neuf(), nom: 'Départ', objets: new Map(), reglages: { ...REGLAGES } }], declencheur: { type: 'commande' } };
    scenes.push(s); montrer(s, s.etats[0]); x.garder(); await nouvelEtat();
  }
  async function nouvelEtat() {
    const s = courant.scene, nom = await nommer('Nouvel état', s.etats.length === 1 ? 'Duel' : `État ${s.etats.length}`, s.etats.map((e) => e.nom));
    if (!nom) return;
    // Le nouvel etat part de ce qui est affiche : on n'a plus qu'a changer ce qui differe.
    const e = { id: neuf(), nom, objets: new Map([...courant.etat.objets].map(([k, v]) => [k, copie(v)])), reglages: { ...courant.etat.reglages } };
    s.etats.push(e); montrer(s, e); x.garder();
  }
  async function effacer() {
    const { scene: s, etat: e } = courant, tout = e === s.etats[0];
    if (!await x.confirmer(tout ? `Supprimer la scène « ${s.nom} » et tous ses états ? Les objets reprennent leur place de départ.` : `Supprimer l'état « ${e.nom} » ?`, 'Supprimer')) return;
    const retires = new Set(tout ? s.etats.flatMap((k) => [...k.objets.keys()]) : e.objets.keys());
    if (tout) scenes = scenes.filter((k) => k !== s); else s.etats = s.etats.filter((k) => k !== e);
    montrer(tout ? null : s, tout ? null : s.etats[0]);
    // Un ajout qui n'existait que la disparait avec.
    for (const id of retires) { const b = base.get(id); if (b && !b.cle && b.masque && !autres(id)) { base.delete(id); modifs.delete(id); synchroniser(id); } }
    x.oublierHistorique(); x.garder(); dessiner();
  }
  function reglages() {
    const { scene: s, etat: e } = courant, r = e.reglages;
    const choix = (titre, l, v) => { const c = el('select', {}, ...l.map(([k, t]) => el('option', { value: k, textContent: t, selected: k === v }))); return [el('label', {}, el('span', { textContent: titre }), c), c]; };
    const nb = (titre, v, max, pas) => { const c = el('input', { type: 'number', min: 0, max, step: pas, value: v, required: true }); return [el('label', {}, el('span', { textContent: titre }), c), c]; };
    const [A, style] = choix('Mouvement', STYLES, r.style), [B, ordre] = choix('Ordre', ORDRES, r.ordre), [C, duree] = nb('Durée pour un objet (secondes)', r.duree, 60, 0.1), [D, etale] = nb("Étalement des départs (secondes)", r.etale, 60, 0.1), [E, hauteur] = nb('Hauteur (cm)', r.hauteur, 2000, 10);
    const nuage = el('input', { type: 'checkbox', checked: r.nuage });
    const [G, tenir] = nb("Rester dans cet état, si la scène s'enchaîne (s)", r.tenir, 86400, 1);
    const son = el('input', { value: r.son, placeholder: 'aucun', maxLength: 128, pattern: '[A-Za-z0-9_]*', title: 'Nom d’un événement sonore du jeu' }), idees = el('datalist', { id: 'sonsproposes' }); son.setAttribute('list', 'sonsproposes');
    let minuteur; son.oninput = () => { clearTimeout(minuteur); minuteur = setTimeout(async () => { try { idees.replaceChildren(...(await x.sons(son.value)).map((c) => el('option', { value: c }))); } catch { /* la saisie libre suffit */ } }, 200); };
    const f = x.fenetre(el('h2', { textContent: `Passage à « ${e.nom} »` }), A, el('div', { className: 'g2' }, C, D, B, E), el('label', { className: 'c' }, nuage, el('span', { textContent: 'Lueur magique du jeu sur ce qui apparaît ou disparaît' })), el('label', {}, el('span', { textContent: 'Son joué au passage (tape un mot, ex. thunder)' }), son), idees, G, el('p', { className: 'petit', style: 'margin:0', textContent: 'Les lumières changent en douceur, les personnages marchent jusqu’à leur nouvelle place.' }), el('div', { className: 'rang' }, el('button', { className: 'fort', textContent: 'Enregistrer' }), x.fermer('Annuler')));
    f.onsubmit = () => { Object.assign(r, { style: style.value, ordre: ordre.value, duree: +duree.value, etale: ordre.value === 'ensemble' ? 0 : +etale.value, hauteur: +hauteur.value, nuage: nuage.checked, son: son.value.trim(), tenir: +tenir.value }); x.garder(); dessiner(); };
  }
  function declencheur() {
    const s = courant.scene, d = s.declencheur, radio = (v, t) => el('label', { className: 'c' }, el('input', { type: 'radio', name: 'type', value: v, checked: d.type === v }), el('span', { textContent: t }));
    const texte = el('input', { value: d.texte || 'Transformer la salle', maxLength: 60 }), rayon = el('input', { type: 'number', min: 1, max: 100, step: 0.5, value: (d.rayon || (d.type === 'zone' ? 800 : 250)) / 100 }), retour = el('input', { type: 'number', min: 0, max: 3600, step: 1, value: d.retour || 0 });
    let lieu = d.x === undefined ? null : [d.x, d.y, d.z];
    const ou = el('p', { className: 'petit' }), dire = () => { ou.textContent = lieu ? `Point : X ${lieu.map((v) => Math.round(v)).join(', ')}` : 'Aucun point choisi.'; };
    const ici = el('button', { type: 'button', textContent: 'Prendre le point au centre de la vue', onclick: () => { const v = x.devant(); lieu = versJeu(v, new THREE.Quaternion(), new THREE.Vector3(1, 1, 1)).slice(0, 3); dire(); } });
    const lt = el('label', {}, el('span', { textContent: "Texte de l'invite" }), texte), lr = el('label', {}, el('span', { textContent: 'Distance (m)' }), rayon), bloc = el('div', { className: 'bloc' }, lt, lr, ou, ici);
    const heure = (v) => el('select', {}, ...Array.from({ length: 48 }, (_, i) => el('option', { value: i / 2, textContent: `${i >> 1} h ${i % 2 ? '30' : '00'}`, selected: i / 2 === v }))), de = heure(d.de ?? 20), a = heure(d.a ?? 6);
    const heures = el('div', { className: 'g2' }, el('label', {}, el('span', { textContent: 'De' }), de), el('label', {}, el('span', { textContent: 'À' }), a)), lret = el('label', {}, el('span', { textContent: 'Revenir au départ après (secondes, 0 = jamais)' }), retour);
    const f = x.fenetre(el('h2', { textContent: `Déclencheur de « ${s.nom} »` }), el('p', { className: 'petit', textContent: 'La commande et tes scripts marchent toujours. Choisis en plus comment les joueurs la déclenchent.' }),
      radio('commande', "Commande seulement"), radio('touche', "Touche F près d'un point : passe à l'état suivant"), radio('zone', "Quand un joueur entre dans une zone : passe au deuxième état, puis revient quand elle est vide"),
      radio('auto', "Toute seule, en boucle : chaque état dure le temps réglé dans « Mouvement »"), radio('heure', "Selon l'heure du jeu : deuxième état pendant ces heures, départ le reste du temps"), bloc, heures,
      lret, el('div', { className: 'rang' }, el('button', { className: 'fort', textContent: 'Enregistrer' }), x.fermer('Annuler')));
    const regler = () => { const t = f.elements.type.value; bloc.style.display = ['touche', 'zone'].includes(t) ? '' : 'none'; heures.style.display = t === 'heure' ? '' : 'none'; lret.style.display = ['auto', 'heure'].includes(t) ? 'none' : ''; lt.style.display = t === 'touche' ? '' : 'none'; };
    let touche = !!d.rayon; rayon.oninput = () => { touche = true; };
    f.onchange = () => { regler(); if (!touche) rayon.value = f.elements.type.value === 'zone' ? 8 : 2.5; }; regler(); dire(); // une piece se prend plus large qu'un point
    f.onsubmit = (ev) => {
      const t = f.elements.type.value;
      if (['touche', 'zone'].includes(t) && !lieu) { ev.preventDefault(); ou.textContent = 'Vise le sol de la pièce, puis clique sur « Prendre le point ».'; return; }
      s.declencheur = { type: t, retour: ['auto', 'heure'].includes(t) ? 0 : +retour.value, ...(t === 'heure' ? { de: +de.value, a: +a.value } : {}), ...(!['touche', 'zone'].includes(t) ? {} : { x: lieu[0], y: lieu[1], z: lieu[2], rayon: +rayon.value * 100, texte: texte.value.trim() || 'Transformer la salle' }) };
      x.garder(); dessiner();
    };
  }

  function dessiner() {
    barre.textContent = '';
    $('modescene').classList.toggle('actif', !barre.hidden);
    if (barre.hidden) return;
    const choix = el('select', { ariaLabel: 'Scène' }, el('option', { value: '', textContent: scenes.length ? 'Choisir une scène' : 'Aucune scène' }), ...scenes.map((s) => el('option', { value: s.id, textContent: s.nom, selected: courant?.scene === s })));
    choix.onchange = () => { const s = scenes.find((k) => k.id === choix.value); montrer(s ?? null, s?.etats[0] ?? null); if (s) x.allerA(participants(s).map((id) => dans(id, s.etats[0])).filter(Boolean)); };
    const haut = el('div', { className: 'rang' }, choix, bouton('Nouvelle scène', nouvelleScene));
    barre.append(haut);
    if (!courant) { barre.append(el('p', { className: 'petit', textContent: "Une scène, c'est une pièce qui se transforme : crée des états (cours, duel…), puis bouge, cache ou ajoute des objets dans chacun." })); return; }
    const { scene: s, etat: e } = courant, n = e.objets.size, depart = e === s.etats[0];
    for (const k of s.etats) haut.append(bouton(k.nom, () => montrer(s, k), { className: k === e ? 'actif' : '', title: 'Afficher cet état' }));
    haut.append(bouton('+ État', nouvelEtat));
    const bas = el('div', { className: 'rang' });
    if (chaine) bas.append(bouton('Arrêter', enchainer, { className: 'fort' }));
    else if (joue) bas.append(bouton('Arrêter', arreter, { className: 'fort' }));
    else for (const but of s.etats) if (but !== e) bas.append(bouton(`▶ Voir le passage à « ${but.nom} »`, () => jouer(but), { className: 'fort' }));
    if (!chaine && !joue && s.etats.length > 1) bas.append(bouton('▶▶ Tout enchaîner', enchainer, { title: 'Joue les états les uns après les autres' }));
    bas.append(bouton('Mouvement', reglages), bouton('Déclencheur', declencheur), bouton(depart ? 'Supprimer la scène' : "Supprimer l'état", effacer));
    barre.append(bas, el('p', { className: 'petit', textContent: (depart ? "Départ : la pièce quand le serveur démarre. Ce que tu changes ici vaut pour toute la carte." : `Tu règles « ${e.nom} » : ce que tu déplaces, masques ou ajoutes ne compte que pour cet état. ${n ? `${pluriel(n, 'objet')} change${n > 1 ? 'nt' : ''}.` : 'Rien ne change encore.'}`) }));
  }
  barre.hidden = lire('atelier-scenes') !== '1';
  $('modescene').onclick = () => { chaine = null; barre.hidden = !barre.hidden; retenir('atelier-scenes', barre.hidden ? '' : '1'); if (barre.hidden && courant) montrer(null, null); dessiner(); };

  /** Reglages propres aux objets choisis, dans l'inspecteur. */
  function inspecteur(ids) {
    if (!enEtat()) return [];
    const ici = ids.filter((id) => courant.etat.objets.has(id));
    if (!ici.length) return [el('p', { className: 'petit', textContent: `Identique au départ dans « ${courant.etat.nom} ».` })];
    const o = courant.etat.objets, tous = (c, d) => { const v = new Set(ici.map((id) => o.get(id)[c] ?? d)); return v.size === 1 ? [...v][0] : d; };
    const style = el('select', {}, el('option', { value: '', textContent: "Comme l'état" }), ...STYLES.map(([k, t]) => el('option', { value: k, textContent: t, selected: tous('style', '') === k })));
    const retard = el('input', { type: 'number', min: 0, max: 60, step: 0.1, value: tous('retard', 0) });
    const ecrire = (c, v) => { for (const id of ici) { o.get(id)[c] = v; const m = modifs.get(id); if (m) m[c] = v; } x.garder(); };
    style.onchange = () => ecrire('style', style.value || null); retard.onchange = () => ecrire('retard', Math.max(0, +retard.value || 0));
    const remettre = el('button', { textContent: 'Comme au départ', title: 'Annule ce que cet état change pour ces objets', onclick: () => { x.modifier(ici, () => { for (const id of ici) { const b = base.get(id); if (b) modifs.set(id, copie(b)); else modifs.delete(id); } }); x.choisir(ids.filter((id) => !modifs.get(id)?.masque && x.fiche(id))); } });
    return [el('fieldset', {}, el('legend', { textContent: `Passage à « ${courant.etat.nom} »` }), el('div', { className: 'g2' }, el('label', {}, el('span', { textContent: 'Mouvement' }), style), el('label', {}, el('span', { textContent: 'Retard (s)' }), retard)), el('div', { className: 'rang' }, remettre))];
  }

  // ------------------------------------------------------------- fichier et export

  const ecrire = () => scenes.map((s) => ({ ...s, etats: s.etats.map((e) => ({ ...e, objets: [...e.objets.values()] })) }));
  function lireProjet(p) {
    arreter(); courant = null; base.clear();
    for (const e of p.modifs) base.set(e.id, copie(e));
    scenes = (p.scenes ?? []).map((s) => ({ ...s, etats: s.etats.map((e) => ({ ...e, reglages: { ...REGLAGES, ...e.reglages }, objets: new Map(e.objets.map((o) => [o.id, o])) })) }));
    if (scenes.length) barre.hidden = false;
    dessiner();
  }
  /** Tout ce que la ressource Arcane MP doit savoir des scenes. */
  function pourArcane() {
    const pris = new Map(), objets = [], cacher = new Set(), sortie = [];
    for (const s of scenes) {
      const ids = participants(s);
      if (s.etats.length < 2 || !ids.length) continue;
      const groupes = [], vivants = [], centre = [0, 0, 0]; let compte = 0;
      for (const id of ids) {
        if (pris.has(id)) throw new Error(`« ${dans(id, s.etats[0]).nom} » est dans deux scènes, « ${pris.get(id)} » et « ${s.nom} ». Retire-le de l'une des deux.`);
        pris.set(id, s.nom);
        const g = groupe(id, s.etats);
        if (!g) { const v = dans(id, s.etats[0]); if (v?.cle) cacher.add(v.cle); continue; }
        compte++; g.poses[0].t.slice(0, 3).forEach((v, i) => { centre[i] += v; });
        if (g.vifs) { const l = g.vifs.map((v) => (v ? x.element(v) : null)), kind = l.find(Boolean).kind; if (kind === 'points') throw new Error(`« ${g.ref.nom} » est un point : il ne change pas d'un état à l'autre.`); vivants.push({ kind, etats: l.map((v) => v?.item ?? null) }); continue; }
        if (g.ref.cle) cacher.add(g.ref.cle);
        if (!g.membres.length) { if (g.poses.some((p) => bouge(p.t, g.poses[0].t))) throw new Error(`« ${g.ref.nom} » n'a pas de modèle : il peut être masqué, pas déplacé.`); continue; }
        const visible = g.poses[0].visible;
        groupes.push({ poses: g.poses.map((p) => [...p.t, p.visible]), styles: g.styles, retards: g.retards, membres: g.membres.map((m) => {
          const ref = `s${objets.length}`, p = Mouvement.composer(g.poses[0].t, m.place);
          objets.push({ ref, nom: g.ref.nom, modele: m.modele, habits: m.habits, t: [...p.slice(0, 7), ...p.slice(7).map((v) => (visible ? v : Math.sign(v || 1) * 0.001))], collision: g.ref.collision, couche: s.nom });
          return { ref, place: m.place };
        }) });
      }
      sortie.push({ id: s.id, nom: s.nom, etats: s.etats.map((e) => ({ nom: e.nom, ...e.reglages })), groupes, vivants, centre: Object.fromEntries(centre.map((v, i) => ['xyz'[i], +(v / Math.max(1, compte)).toFixed(1)])), declencheur: s.declencheur });
    }
    return { pris, objets, cacher: [...cacher], scenes: sortie };
  }

  return { base, noter, montrer, retourner, jouer, dessiner, inspecteur, ecrire, lireProjet, pourArcane, nouvelleScene, participants, dans, arreter, get courant() { return courant; }, set courant(c) { courant = c; }, get liste() { return scenes; }, get joue() { return !!joue; }, enEtat, barre };
}
