// Mode Scenes : une piece qui se transforme, reglee sur une ligne de temps. Une scene a des etapes ; la ligne d'une etape decrit comment on y arrive depuis la precedente.
import { creerExemple } from './exemple.js';
import * as THREE from 'three';
import { $, avis, el, essayer, lire, pluriel, retenir, versJeu, versScene } from './commun.js';
import Mouvement from '../src/web/ressource/server/mouvement.js';
import { ANIMATIONS, ENTREES, SORTIES, EFFETS, SONS, genreEffet, poseDe } from './apparitions.js';
import { creerEtincelles } from './etincelles.js';
import { creerPanneau } from './ligne.js';

const REGLAGES = { style: 'soulever', duree: 2, etale: 1.5, ordre: 'centre', hauteur: 120, nuage: false, son: '', tenir: 60 };
const EPS = 0.011; // deux points plus proches que ca n'en font qu'un
const arr = (t) => Math.round(t * 100) / 100;
const vu = (e) => !!e && !e.masque;
const memeVif = (a, b) => JSON.stringify(a?.vif ?? null) === JSON.stringify(b?.vif ?? null);
const neuve = (duree = 4) => ({ duree, pistes: {}, effets: [] });

/** x : ce que l'editeur prete aux scenes. */
export function creerScenes(x) {
  const { modifs, copie, change, synchroniser, natif, bouge } = x;
  const base = new Map(); // la carte au depart, sans aucune scene
  let scenes = [], courant = null, joue = null; // courant : { scene, etat, t } ; etat est l'etape d'arrivee, t l'instant affiche sur sa ligne
  let visee = null, auto = true, marche = 0; // visee : point ou effet choisi sur la ligne ; auto : bouger un objet cree un point
  const neuf = () => Math.random().toString(36).slice(2, 9);
  const etincelles = creerEtincelles(x.monde);
  /** Change la selection sans oublier le point choisi sur la ligne. */
  const choisir = (ids) => { const v = visee; x.choisir(ids); visee = v; };
  const rang = () => courant.scene.etats.indexOf(courant.etat);
  const autres = (id) => scenes.some((s) => s.etats.some((e) => e.objets.has(id) || e.ligne?.pistes[id]));

  const auDepart = (e) => ({ ...copie(e), masque: false, t: [...e.t0], pieces: e.pieces?.map((p) => ({ ...p, t: [...(p.t0 ?? p.t)] })) });
  /** Un objet tel qu'il est a une etape. */
  function dans(id, etat) {
    const e = etat?.objets.get(id) ?? base.get(id) ?? natif(id);
    if (e) return copie(e);
    for (const s of scenes) for (const k of s.etats) { const d = k.objets.get(id); if (d?.cle) return auDepart(d); }
    return null;
  }
  const pareil = (a, b) => !!a.masque === !!b.masque && a.collision === b.collision && !bouge(a.t, b.t) && !a.pieces?.some((p, i) => !b.pieces?.[i] || bouge(p.t, b.pieces[i].t)) && memeVif(a, b);
  /** Donne une pose a un objet, morceaux compris. */
  function mettre(e, t) { for (const p of e.pieces ?? []) p.t = Mouvement.composer(t, Mouvement.relatif(e.t, p.t)); e.t = [...t]; return e; }

  // ------------------------------------------------------------- lecture d'une piste

  /** Ce qui arrive a un objet pendant une etape : son etat avant et apres, et sa piste. */
  function trajet(id, scene = courant.scene, i = rang()) {
    const L = scene.etats[i].ligne, A = dans(id, scene.etats[i - 1]), B = dans(id, scene.etats[i]), modele = vu(A) ? A : vu(B) ? B : B ?? A;
    if (!modele) return null;
    const va = vu(A) ? 1 : 0, vb = vu(B) ? 1 : 0, ref = { ...copie(modele), masque: false };
    const l = L.pistes[id] ?? (va !== vb || (va && !pareil(A, B)) ? { debut: 0, fin: L.duree, c: 'fluide', points: [] } : null);
    return { A, B, va, vb, ref, l, courbe: l && Mouvement.piste({ p: (A ?? ref).t, v: va }, { p: (B ?? ref).t, v: vb }, l) };
  }
  /** Pose et taille a un instant. */
  const instant = (j, t) => (j.courbe ? Mouvement.surPiste(j.courbe, t) : { pose: j.ref.t, taille: j.va });
  const agrandir = ({ pose, taille }) => [...pose.slice(0, 7), ...pose.slice(7).map((s) => s * Math.max(1e-4, taille))];
  /** L'objet tel qu'on le voit a un instant de l'etape. */
  function vue(id, { scene, etat, t }) {
    const j = trajet(id, scene, scene.etats.indexOf(etat));
    if (!j) return null;
    if (!j.l) return j.B;
    if (t >= j.l.fin) return j.B;
    if (t <= j.l.debut && !(j.l.points[0]?.t <= t)) return j.A;
    const r = instant(j, t), e = mettre(copie(j.ref), agrandir(r));
    if (j.B?.vif) e.vif = structuredClone(j.B.vif);
    e.masque = r.taille < 0.002; return e;
  }
  /** Les points d'un objet, bouts compris : [{ t, p, v, c, e }]. null s'il ne bouge pas. */
  function points(id, j = trajet(id)) {
    if (!j?.l) return null;
    const n = j.courbe.pts.length;
    return j.courbe.pts.map((k, i) => ({ t: k.t, p: [...k.p], v: k.v, c: k.c, ...(i && i < n - 1 && j.l.points[i - 1].e ? { e: j.l.points[i - 1].e } : {}) }));
  }
  function participants(scene) { const s = new Set(); for (const k of scene.etats) { for (const id of k.objets.keys()) s.add(id); for (const id in k.ligne?.pistes ?? {}) s.add(id); } return [...s]; }

  // ------------------------------------------------------------- ecriture

  /** Range la place d'un objet a chaque etape. V[0] est la carte au depart. */
  function ranger(id, V) {
    const { etats } = courant.scene, vit = V.some(vu) || etats.some((e) => e.ligne?.pistes[id]);
    if (!vit && !V.some((v) => v?.cle)) { base.delete(id); for (const e of etats) { e.objets.delete(id); if (e.ligne) delete e.ligne.pistes[id]; } return; }
    if (V[0]) { if (V[0].cle && !change(V[0])) base.delete(id); else base.set(id, copie(V[0])); }
    const b = V[0] ?? natif(id);
    for (let m = 1; m < etats.length; m++) if (!V[m] || (b && pareil(V[m], b))) etats[m].objets.delete(id); else etats[m].objets.set(id, copie(V[m]));
  }
  const partout = (id) => courant.scene.etats.map((e) => dans(id, e));
  /** Change la place d'un objet a partir d'une etape ; les suivantes, ou il n'avait pas bouge, suivent. */
  function poserDes(V, m, e, id) {
    const { etats } = courant.scene, avant = V[m] && copie(V[m]);
    V[m] = copie(e);
    for (let k = m + 1; k < V.length && avant && V[k] && pareil(V[k], avant) && !etats[k].ligne.pistes[id]; k++) V[k] = copie(e);
  }
  /** Ecrit les points d'un objet, bouts compris. depart : sa nouvelle place au debut, si elle change. */
  function ecrirePoints(id, l, { depart, vif } = {}) {
    const i = rang(), L = courant.etat.ligne, V = partout(id), j = trajet(id), un = l[0], bout = l.at(-1);
    l.forEach((k) => { k.t = arr(k.t); });
    if (depart) {
      if (!depart.masque) poserDes(V, i - 1, depart, id);
      else { const vieux = V[i - 1]; for (let m = i - 1; m >= 0; m--) { if (m < i - 1 && !(V[m] && vieux && pareil(V[m], vieux) && !courant.scene.etats[m + 1].ligne.pistes[id])) break; V[m] = copie(depart); } } // cache avant aussi
    }
    const fin = mettre(copie(vif ?? (vu(V[i]) ? V[i] : j?.ref ?? V[i])), bout.p); fin.masque = !bout.v;
    poserDes(V, i, fin, id);
    L.pistes[id] = { debut: un.t, fin: bout.t, c: un.c || 'fluide', points: l.slice(1, -1).map(({ t, p, v, c, e }) => ({ t, p, v, c: c || 'fluide', ...(e ? { e } : {}) })) };
    if (l.length === 2 && V[i - 1] && pareil(V[i - 1], V[i])) delete L.pistes[id];
    if (bout.t > L.duree) L.duree = Math.ceil(bout.t * 2) / 2;
    ranger(id, V);
  }
  /** Les points d'une apparition ou d'une animation toute prete suivent l'objet quand on le replace. */
  function suivre(l, i, avant, apres) {
    const lie = (k) => { k.p = Mouvement.composer(apres, Mouvement.relatif(avant, k.p)); };
    for (let k = i - 1; k >= 0 && l[k].e === 'entree'; k--) lie(l[k]);
    let k = i + 1; for (; k < l.length && l[k].e && l[k].e !== 'entree'; k++) lie(l[k]);
    if (k > i + 1 && k < l.length && l[k].v && !bouge(l[k].p, avant)) l[k].p = [...apres]; // une animation finit ou elle a commence
  }
  function effacer(id) {
    const { etats } = courant.scene, n = natif(id) ?? base.get(id);
    for (const e of etats) if (e.ligne) { delete e.ligne.pistes[id]; e.ligne.effets = e.ligne.effets.filter((k) => k.sur !== id); }
    ranger(id, etats.map(() => (n ? { ...copie(n), masque: true } : null)));
  }

  /** Range chaque modification la ou elle compte : sur la carte, ou sur la ligne de temps, a l'instant affiche. */
  function noter(ids) {
    if (!courant) {
      for (const id of ids) {
        const e = modifs.get(id);
        if (e) base.set(id, copie(e));
        else if (base.has(id) && !base.get(id).cle && autres(id)) { const m = { ...base.get(id), masque: true }; base.set(id, m); modifs.set(id, copie(m)); synchroniser(id); } else base.delete(id);
      }
      return;
    }
    let dit = ''; visee = null;
    for (const id of ids) dit = noterUn(id, modifs.get(id) ?? natif(id)) || dit;
    for (const id of ids) poserDans(id);
    if (dit) avis(dit);
    dessiner();
  }
  function noterUn(id, e) {
    const { scene, etat, t } = courant, i = rang(), j = trajet(id), debut = t <= EPS, quand = `à ${dire(t)}`;
    if (!j) { // il vient d'etre ajoute
      if (!vu(e)) return '';
      const cache = { ...copie(e), masque: true }, m0 = debut ? i - 1 : i;
      if (m0 > 0) scene.etats[m0].ligne.pistes[id] = { debut: debut ? scene.etats[m0].ligne.duree : t, fin: debut ? scene.etats[m0].ligne.duree : t, c: 'net', points: [] };
      ranger(id, scene.etats.map((_, m) => (m < m0 ? cache : copie(e))));
      return m0 ? `Il apparaît ${quand}. « Faire apparaître » règle comment.` : '';
    }
    const v = vue(id, courant), V = partout(id);
    if (!vu(e)) {
      if (!vu(v)) return '';
      if (debut || (!j.va && !j.ref.cle)) { effacer(id); return ''; }
      const l = (points(id, j) ?? [{ t, p: j.ref.t, v: 1, c: 'net' }]).filter((k, n) => !n || k.t < t - EPS), p = instant(j, t).pose;
      if (l.at(-1).t < t - EPS) l.push({ t, p, v: 1, c: 'net' });
      ecrirePoints(id, [...l, { t, p, v: 0 }]);
      return `Il disparaît ${quand}. Ctrl+Z pour revenir.`;
    }
    if (!bouge(e.t, v.t) && memeVif(e, v) && !e.pieces?.some((p, k) => !v.pieces?.[k] || bouge(p.t, v.pieces[k].t)) && vu(v)) { // collision, matiere, nom : pour toute la scene
      for (const k of V) if (k) { Object.assign(k, { collision: e.collision, habits: e.habits, ...(k.pieces && k.pieces.length === e.pieces?.length ? { pieces: k.pieces.map((p, i) => ({ ...p, habits: e.pieces[i].habits, habits0: e.pieces[i].habits0 })) } : {}), couche: e.couche, nom: e.nom, partiel: e.partiel, porte: e.porte && { ...e.porte }, verrou: e.verrou && { ...e.verrou }, plus: e.plus && { ...e.plus } }); if (e.pieces) k.pieces?.forEach((p, n) => { p.habits = e.pieces[n]?.habits; }); }
      if (V[0]?.cle && !change(V[0])) base.delete(id); else if (V[0]) base.set(id, copie(V[0]));
      scene.etats.forEach((s, m) => { if (m && s.objets.has(id)) s.objets.set(id, copie(V[m])); });
      return '';
    }
    const r = instant(j, t), k = r.taille > 0.01 ? r.taille : 1, pose = [...e.t.slice(0, 7), ...e.t.slice(7).map((s) => s / k)], l = points(id, j);
    if (e.vif) { // une lumiere ou un personnage va d'un etat a l'autre, sans points au milieu
      if (j.va && (debut || (l && t <= l[0].t))) { poserDes(V, i - 1, e, id); ranger(id, V); return ''; }
      ecrirePoints(id, [{ t: l && l[0].t < t - EPS ? l[0].t : j.va ? 0 : t, p: j.A?.t ?? pose, v: j.va, c: l?.[0].c ?? 'fluide' }, { t, p: pose, v: 1 }], { vif: e }); return '';
    }
    const place = mettre(copie(j.ref), pose);
    if (!auto && l) { // tout son trajet suit
      const p0 = r.pose, lie = (p) => Mouvement.composer(pose, Mouvement.relatif(p0, p)); for (const q of l) q.p = lie(q.p);
      ecrirePoints(id, l, j.va ? { depart: mettre(copie(j.A), lie(j.A.t)) } : {}); return '';
    }
    if (!l) {
      if (debut) { poserDes(V, i - 1, place, id); ranger(id, V); return ''; }
      ecrirePoints(id, [{ t: 0, p: j.A.t, v: 1, c: 'fluide' }, { t, p: pose, v: 1 }]); return `Point posé ${quand}.`;
    }
    let n = l.findLastIndex((q) => Math.abs(q.t - t) <= EPS && q.v);
    if (n < 0 && t < l[0].t) n = 0;
    if (n === 0 && j.va) { const p0 = l[0].p; l[0].p = pose; suivre(l, 0, p0, pose); ecrirePoints(id, l, { depart: mettre(copie(j.A), pose) }); return ''; }
    if (n >= 0) { const p0 = l[n].p; l[n].p = pose; delete l[n].e; suivre(l, n, p0, pose); ecrirePoints(id, l); return ''; }
    const apres = l.findIndex((q) => q.t > t), c = { t, p: pose, v: r.taille > 0.99 ? 1 : r.taille, c: 'fluide' };
    if (apres < 0) l.push(c); else l.splice(apres, 0, c);
    ecrirePoints(id, l); return `Point posé ${quand}.`;
  }

  // ------------------------------------------------------------- affichage a un instant

  function poserDans(id) {
    const e = courant ? vue(id, courant) : base.get(id);
    if (e && (!e.cle || change(e))) modifs.set(id, copie(e)); else modifs.delete(id);
    synchroniser(id);
  }
  /** Affiche la scene a un instant d'une etape. Sans instant : a la fin. */
  function montrer(scene, etat, t, encore = []) {
    arreter(true);
    if (scene && etat === scene.etats[0]) { etat = scene.etats[1]; t = 0; }
    const touches = new Set([...encore, ...(courant ? participants(courant.scene) : []), ...(scene ? participants(scene) : [])]);
    courant = scene ? { scene, etat, t: Math.min(t ?? etat.ligne.duree, etat.ligne.duree) } : null;
    for (const id of touches) poserDans(id);
    choisir(x.choix().filter((id) => x.fiche(id) && !modifs.get(id)?.masque)); x.rafraichir(true); dessiner(); effetsAu(courant?.t);
  }
  const allerAu = (t) => { if (courant) montrer(courant.scene, courant.etat, Math.max(0, arr(t))); };

  /** Place d'un effet, en centimetres du jeu. */
  function lieu(e, scene, i) {
    const j = e.sur && trajet(e.sur, scene, i), p = j ? instant(j, e.t).pose : [0, 0, 0];
    return [p[0] + e.x, p[1] + e.y, p[2] + e.z];
  }
  function effetsAu(t) {
    if (!courant || t === undefined) { etincelles.vider(); return; }
    const l = [], i = rang();
    courant.etat.ligne.effets.forEach((e, n) => {
      const choisi = !joue && !!visee?.effet && ensemble(visee.effet).includes(e), age = choisi ? Math.max(0.3, t - e.t) : t - e.t;
      if (!e.modele || (!choisi && (age < 0 || age >= e.duree))) return;
      const [px, py, pz] = e.suit && e.sur ? lieu({ ...e, t: Math.max(e.t, t) }, courant.scene, i) : lieu(e, courant.scene, i);
      l.push({ genre: genreEffet(e.modele), p: versScene([px, py, pz, 0, 0, 0, 1, 1, 1, 1])[0], age, duree: e.duree, echelle: e.echelle, graine: n });
    });
    etincelles.montrer(l); if (l.length) x.actif(400);
  }

  // ------------------------------------------------------------- lecture

  const cadre = (v, e) => { const p0 = e.taille === 1 ? e.pose : agrandir(e); return (morceau) => Mouvement.composer(p0, v.places.get(morceau)); };
  /** Prend la main sur les objets de l'etape, pour les faire bouger sans toucher a la carte. */
  async function prendre() {
    if (joue) return joue;
    const choix = x.choix(), i = rang(), g = [];
    for (const id of participants(courant.scene)) {
      const j = trajet(id); if (!j?.l) continue;
      g.push({ ...j, id, places: new Map([...x.morceaux(j.ref)].map((m) => [m.morceau, Mouvement.relatif(j.ref.t, m.ou.t)])) });
    }
    const j = { g, i, choix, t: courant.t, image: 0 }; joue = j;
    choisir([]);
    for (const v of g) { modifs.set(v.id, copie(v.ref)); x.instances(v.id, false); x.poser(v.id); x.placer(v.id, cadre(v, instant(v, j.t))); }
    dessiner(); j.pret = x.reposer(); await j.pret; if (joue === j) image(j.t);
    return j;
  }
  function image(t) {
    if (!joue) return;
    joue.t = courant.t = t; let lampes = false;
    for (const v of joue.g) {
      const e = instant(v, t);
      if (v.ref.vif?.genre === 'lumiere') { const k = v.l.fin > v.l.debut ? Math.min(1, Math.max(0, (t - v.l.debut) / (v.l.fin - v.l.debut))) : t >= v.l.fin ? 1 : 0; x.eclat(v.id, v.va ? v.A.vif : null, v.vb ? v.B.vif : null, k, e.pose); lampes = true; }
      x.placer(v.id, cadre(v, e));
    }
    if (lampes) x.lampes();
    effetsAu(t); panneau.curseur(t);
  }
  /** Rend la main : la carte montre l'instant ou l'on s'est arrete. */
  function arreter(sansChoix) {
    if (!joue) return;
    const j = joue; joue = null; x.eclats.clear(); cancelAnimationFrame(j.image); courant.t = arr(j.t);
    for (const v of j.g) poserDans(v.id);
    x.rafraichir(true);
    if (!sansChoix && j.choix.length) choisir(j.choix.filter((id) => x.fiche(id) && !modifs.get(id)?.masque));
    dessiner(); effetsAu(courant.t); j.fini?.();
  }
  /** Joue la ligne entre deux instants, a l'endroit ou a l'envers. */
  async function lirelaligne(de = courant.t, a = courant.etat.ligne.duree) {
    arreter(true); if (!courant || Math.abs(a - de) < EPS) return;
    courant.t = de; const j = await prendre();
    if (joue !== j) return;
    j.lit = true; dessiner();
    await new Promise((fini) => {
      j.fini = fini; const t0 = performance.now(), sens = Math.sign(a - de);
      const pas = (maintenant) => {
        if (joue !== j) return;
        const t = de + sens * Math.max(0, maintenant - t0) / 1000;
        if ((a - t) * sens <= 0) { image(a); arreter(); return; }
        image(t); j.image = requestAnimationFrame(pas);
      };
      j.image = requestAnimationFrame(pas);
    });
  }
  const jouerDepuisIci = () => (joue?.lit ? arretTotal() : lirelaligne(courant.t >= courant.etat.ligne.duree - EPS ? 0 : courant.t));
  function arretTotal() { marche++; arreter(); }
  /** Joue une etape entiere. */
  async function jouer(etat) { const { scene } = courant; if (etat === scene.etats[0]) { montrer(scene, scene.etats[1]); return lirelaligne(courant.t, 0); } montrer(scene, etat, 0); return lirelaligne(0); }
  /** Toutes les etapes a la suite. */
  async function enchainer() {
    const ici = ++marche, s = courant.scene;
    for (const e of s.etats.slice(1)) { if (marche !== ici || courant?.scene !== s) return; await jouer(e); }
  }

  // ------------------------------------------------------------- annuler, refaire

  const photo = (ids) => ({ scene: courant.scene, etat: courant.etat, t: courant.t, ids: [...ids], base: ids.map((id) => copie(base.get(id))), etats: courant.scene.etats.map((e) => ({ e, objets: ids.map((id) => copie(e.objets.get(id))), ligne: structuredClone(e.ligne) })) });
  function remettre(p) {
    arreter(true); visee = null;
    p.ids.forEach((id, i) => { if (p.base[i]) base.set(id, copie(p.base[i])); else base.delete(id); });
    for (const { e, objets, ligne } of p.etats) { e.ligne = structuredClone(ligne); p.ids.forEach((id, i) => { if (objets[i]) e.objets.set(id, copie(objets[i])); else e.objets.delete(id); }); }
    montrer(p.scene, p.etat, p.t, p.ids);
  }
  /** Fait un changement sur la ligne, annulable. avant : photo deja prise, pendant un glisser. */
  function changer(ids, f, t, avant) {
    arreter(); const p = avant ?? photo(ids); const r = f();
    if (t !== undefined) courant.t = Math.min(arr(t), courant.etat.ligne.duree);
    courant.t = Math.min(courant.t, courant.etat.ligne.duree);
    x.historique(p, photo(ids)); montrer(courant.scene, courant.etat, courant.t, ids); x.garder(); return r;
  }

  // ------------------------------------------------------------- apparitions toutes pretes

  const mobiles = () => x.choix().filter((id) => { const e = x.fiche(id); return e && (e.modele || e.pieces?.length); });
  /** Hauteur, largeur et centre d'un objet affiche, en centimetres du jeu. */
  function mesurer(id, pose) {
    const b = x.boiteDe([id]);
    if (b.isEmpty()) return { haut: 100, large: 100, centre: pose.slice(0, 2), bas: pose[2] };
    const a = versJeu(b.min, { x: 0, y: 0, z: 0, w: 1 }, { x: 1, y: 1, z: 1 }), c = versJeu(b.max, { x: 0, y: 0, z: 0, w: 1 }, { x: 1, y: 1, z: 1 });
    return { haut: c[2] - a[2], large: Math.max(c[0] - a[0], c[1] - a[1]), centre: [(a[0] + c[0]) / 2, (a[1] + c[1]) / 2], bas: a[2] };
  }
  /** Applique un modele aux objets choisis. sorte : entree, sortie ou anim. */
  function appliquer(sorte, m, { etale = 0, ordre = 'centre', effets = true } = {}) {
    const ids = mobiles(); if (!ids.length) throw new Error("Choisis d'abord un objet dans la vue.");
    const L = courant.etat.ligne, t0 = courant.t, seuls = ids.map((id) => { const j = trajet(id), r = instant(j, t0); return { id, j, pose: r.pose, boite: mesurer(id, r.pose) }; });
    const debuts = Mouvement.departs(seuls.map((s) => s.pose), ids.length > 1 ? etale : 0, ordre);
    let de = Infinity, a = 0; const lot = ids.length > 1 ? { lot: neuf() } : {};
    changer(ids, () => {
      seuls.forEach(({ id, j, pose, boite }, n) => {
        const d = m.duree, retour = L.duree - d; let l = points(id, j), P = pose, t = t0 >= L.duree - EPS ? Math.max(0, retour) : t0;
        const pts = (P, t) => m.points.map((q) => ({ t: t + q.u * d, p: poseDe(q, P, boite), v: q.v ?? 1, c: q.c || 'fluide', e: j.ref.vif ? undefined : sorte })), vifs = !!j.ref.vif;
        const vite = (q) => (vifs ? [] : q);
        if (sorte === 'entree') {
          const dejaCache = l && !j.va; let reste = (l ?? []).filter((q, k) => q.e !== 'entree' && !(dejaCache && !k));
          if (dejaCache) { t = l[0].t >= L.duree - EPS ? Math.max(0, retour) : l[0].t; P = reste[0]?.p ?? j.ref.t; } else { t += debuts[n]; reste = reste.filter((q) => q.t > t + EPS); }
          if (dejaCache && reste[0]?.v && (reste.length === 1 || (reste[1].v && !bouge(reste[0].p, reste[1].p)))) reste.shift(); // l'ancienne arrivee
          reste = reste.filter((q) => q.t > t + d + EPS || !q.v); if (reste[0] && reste[0].t <= t + d) { const dt = t + d + 0.5 - reste[0].t; for (const q of reste) q.t += dt; }
          l = [{ t, p: P, v: 0, c: m.c }, ...vite(pts(P, t)), { t: t + d, p: P, v: 1, c: 'fluide' }, ...reste];
          ecrirePoints(id, l, j.va ? { depart: { ...copie(j.A), masque: true } } : {});
        } else if (sorte === 'sortie') {
          const dejaParti = l && !j.vb; if (dejaParti) l.pop();
          if (l) l = l.filter((q) => q.e !== 'sortie');
          if (dejaParti && l.length) { const q = l.at(-1); t = q.t; P = q.p; l.pop(); if (!l.length) l = null; } else t += debuts[n];
          l = (l ?? []).filter((q) => q.t < t - EPS);
          l = [...l, { t, p: P, v: 1, c: m.c }, ...vite(pts(P, t)), { t: t + d, p: P, v: 0 }];
          if (j.va && l[0].t > EPS && !dejaParti && !points(id, j)) l[0].t = t;
          ecrirePoints(id, l);
        } else {
          if (vifs) throw new Error('Un personnage ou une lumière ne prend pas de points au milieu.');
          t += debuts[n]; const avant = (l ?? []).filter((q) => q.t < t - EPS), apres = (l ?? []).filter((q) => q.t > t + d + EPS || (!q.v && q.t > t));
          if (apres[0] && apres[0].t <= t + d) { const dt = t + d + 0.1 - apres[0].t; for (const q of apres) q.t += dt; }
          ecrirePoints(id, [...avant, { t, p: P, v: 1, c: m.c }, ...pts(P, t), { t: t + d, p: P, v: 1, c: 'fluide' }, ...apres]);
        }
        de = Math.min(de, t); a = Math.max(a, t + d);
        L.effets = L.effets.filter((e) => !(e.sur === id && e.lie === sorte));
        if (effets && m.effet && n < 12) {
          const [u, k, ou] = m.effet, [nom, modele] = EFFETS[k], c = [boite.centre[0] - pose[0], boite.centre[1] - pose[1], boite.bas - pose[2] + (ou === 'centre' ? boite.haut / 2 : 0)].map(arr);
          L.effets.push({ id: neuf(), nom, modele, t: arr(t + u * d), duree: 3, echelle: arr(Math.min(8, Math.max(0.5, Math.max(boite.haut, boite.large) / 200))), sur: id, x: c[0], y: c[1], z: c[2], lie: sorte, ...lot });
          if (n < 3) L.effets.push({ id: neuf(), nom: SONS.find((s) => s[1] === m.son[1])?.[0] ?? m.son[1], son: m.son[1], t: arr(t + m.son[0] * d), duree: 1, portee: 5000, sur: id, x: c[0], y: c[1], z: c[2], lie: sorte, ...lot });
        }
      });
      for (const e of L.effets) L.duree = Math.max(L.duree, Math.ceil(e.t * 2) / 2);
    }, 0);
    // On le voit tout de suite, puis le curseur se pose la ou l'objet est en place.
    const fin = sorte === 'entree' ? a : sorte === 'sortie' ? de : a;
    return lirelaligne(Math.max(0, de - 0.3), Math.min(L.duree, a + 0.4)).then(() => { if (courant && !joue) { allerAu(fin); x.choisir(ids.filter((id) => !modifs.get(id)?.masque)); } });
  }

  // ------------------------------------------------------------- effets et sons

  function ajouterEffet(sorte, nom, chemin) {
    const [id] = mobiles(), L = courant.etat.ligne, t = courant.t >= L.duree - EPS ? Math.max(0, L.duree - 1) : courant.t; let p;
    if (id) { const j = trajet(id), pose = instant(j, t).pose, b = mesurer(id, pose); p = { sur: id, x: arr(b.centre[0] - pose[0]), y: arr(b.centre[1] - pose[1]), z: arr(b.bas - pose[2] + b.haut / 2) }; } else p = devant();
    const e = { id: neuf(), nom, t: arr(t), ...(sorte === 'son' ? { son: chemin, duree: 1, portee: 5000 } : { modele: chemin, duree: 3, echelle: 1 }), ...p };
    changer([], () => { L.effets.push(e); visee = { effet: e.id }; }, t); return e;
  }
  const devant = () => { const v = x.devant(); const [a, b, c] = versJeu(v, { x: 0, y: 0, z: 0, w: 1 }, { x: 1, y: 1, z: 1 }); return { x: arr(a), y: arr(b), z: arr(c) }; };
  /** Les effets poses ensemble, pour plusieurs objets, se montrent et se reglent d'un bloc. */
  const ensemble = (id) => { const l = courant.etat.ligne.effets, e = l.find((k) => k.id === id); return !e ? [] : e.lot ? l.filter((k) => k.lot === e.lot && !k.son === !e.son).sort((a, b) => a.t - b.t) : [e]; };
  function reglerEffet(e, { t, ...v }) {
    const l = ensemble(e.id), L = courant.etat.ligne;
    changer([], () => { const dt = t === undefined ? 0 : Math.max(-Math.min(...l.map((k) => k.t)), Math.min(L.duree - Math.max(...l.map((k) => k.t)), t - e.t)); for (const k of l) { Object.assign(k, v); k.t = arr(k.t + dt); } });
  }
  const placerEffet = (e) => changer([], () => { const l = ensemble(e.id), L = courant.etat.ligne; L.effets = L.effets.filter((k) => k === e || !l.includes(k)); for (const c of ['sur', 'suit', 'lie', 'lot']) delete e[c]; Object.assign(e, devant()); });
  const oterEffet = (e) => { visee = null; const l = ensemble(e.id); changer([], () => { const L = courant.etat.ligne; L.effets = L.effets.filter((k) => !l.includes(k)); }); };

  // ------------------------------------------------------------- points et pistes

  /** Ajoute un point a l'instant du curseur, sans rien bouger. */
  function ajouterPoint() {
    const ids = mobiles(); if (!ids.length) throw new Error("Choisis d'abord un objet dans la vue.");
    const t = courant.t;
    changer(ids, () => { for (const id of ids) {
      const j = trajet(id), l = points(id, j), r = instant(j, t); if (j.ref.vif) continue;
      if (!l) { if (t > EPS) courant.etat.ligne.pistes[id] = { debut: t, fin: t, c: 'fluide', points: [{ t, p: [...j.ref.t], v: 1, c: 'fluide' }] }; continue; } // il restera en place jusque-la
      if (l.some((q) => Math.abs(q.t - t) <= EPS)) continue;
      const p = { t, p: r.pose, v: r.taille, c: 'fluide' }, k = l.findIndex((q) => q.t > t);
      if (k < 0) { if (l.at(-1).v) l.push(p); } else if (!k) { if (j.va) l[0].t = t; } else l.splice(k, 0, p);
      ecrirePoints(id, l);
    } });
    if (ids.length === 1) { const n = points(ids[0])?.findIndex((q) => Math.abs(q.t - t) <= EPS); visee = n >= 0 ? { id: ids[0], n } : null; dessiner(); }
  }
  function oterPoint({ id, n }) {
    const l = points(id), j = trajet(id);
    if (!l) return;
    if (n === 0) throw new Error("Le premier point est le départ de l'objet. Pour qu'il ne bouge plus, retire-le de la ligne.");
    visee = null;
    if (n === l.length - 1) { if (l.length === 2) { retirer([id]); return; } if (!j.vb) throw new Error("C'est l'instant où il disparaît. Retire-le de la ligne pour qu'il reste."); }
    changer([id], () => { l.splice(n, 1); ecrirePoints(id, l); });
  }
  const courber = ({ id, n }, c) => changer([id], () => { const l = points(id); l[n - 1].c = c; ecrirePoints(id, l); });
  /** L'objet ne bouge plus : il reste en place du debut a la fin. */
  function retirer(ids) {
    visee = null;
    changer(ids, () => { for (const id of ids) {
      const j = trajet(id); if (!j) continue;
      const i = rang(), V = partout(id), P = points(id, j), e = j.va ? j.A : mettre(copie(j.ref), (P?.find((q, n) => n && q.v && q.e !== 'entree') ?? { p: j.ref.t }).p), L = courant.etat.ligne;
      if (!j.va) for (let m = i - 1; m >= 0 && !vu(V[m]); m--) { V[m] = copie(e); if (m < i - 1) delete courant.scene.etats[m + 1].ligne.pistes[id]; }
      poserDes(V, i, e, id); delete L.pistes[id]; L.effets = L.effets.filter((k) => !(k.sur === id && k.lie)); ranger(id, V);
    } });
  }
  /** Decale en entier des pistes, avec les effets qui en dependent. avant : leurs valeurs au debut du geste. */
  function saisir(ids) {
    arreter(); const L = courant.etat.ligne;
    for (const id of ids) { const j = trajet(id); if (j?.l && !L.pistes[id]) L.pistes[id] = structuredClone(j.l); }
    return { photo: photo(ids), ids, ligne: structuredClone(L) };
  }
  function glisser(g, dt) {
    const L = courant.etat.ligne, l = g.ids.map((id) => g.ligne.pistes[id]).filter(Boolean); if (!l.length) return 0;
    dt = Math.max(-Math.min(...l.map((q) => q.debut)), Math.min(L.duree - Math.max(...l.map((q) => q.fin)), dt));
    for (const id of g.ids) { const a = g.ligne.pistes[id], q = L.pistes[id]; if (!a) continue; q.debut = arr(a.debut + dt); q.fin = arr(a.fin + dt); q.points.forEach((k, n) => { k.t = arr(a.points[n].t + dt); }); }
    L.effets.forEach((e, n) => { const a = g.ligne.effets[n]; if (a.sur && g.ids.includes(a.sur) && a.lie) e.t = arr(Math.max(0, a.t + dt)); });
    return dt;
  }
  /** Deplace un seul point dans le temps, sans depasser ses voisins. */
  function glisserPoint(g, { id, n }, t) {
    const a = g.ligne.pistes[id], ts = [a.debut, ...a.points.map((k) => k.t), a.fin], L = courant.etat.ligne, q = L.pistes[id], bout = ts.length - 1;
    if (n === 1 && bout > 1 && ts[1] - ts[0] < EPS) n = 0; if (n === bout - 1 && n > 0 && ts[bout] - ts[n] < EPS) n = bout; // deux points au meme instant avancent ensemble
    const avant = n === bout && n > 1 && ts[n] - ts[n - 1] < EPS ? ts[n - 2] : ts[n - 1], apres = !n && bout > 1 && ts[1] - ts[0] < EPS ? ts[2] : ts[n + 1];
    t = arr(Math.max(n ? avant + 0.05 : 0, Math.min(n < bout ? Math.max(ts[n], apres - 0.05) : L.duree, t)));
    if (n === 0) { q.debut = t; if (a.points[0] && a.points[0].t - a.debut < EPS) q.points[0].t = t; } else if (n === bout) { q.fin = t; const d = a.points.at(-1); if (d && a.fin - d.t < EPS) q.points.at(-1).t = t; } else q.points[n - 1].t = t;
    return t;
  }
  function lacher(g, t) { changer(g.ids, () => {}, t, g.photo); }
  function durer(d) {
    const L = courant.etat.ligne, mini = Math.max(0.5, ...Object.values(L.pistes).map((q) => q.fin), ...L.effets.map((e) => e.t)); d = Math.min(600, Math.max(0.5, d || 0));
    if (d < mini) avis(`Le dernier point est à ${dire(mini)} : la durée s'arrête là. Avance-le pour raccourcir.`, true);
    const colle = courant.t >= L.duree - EPS; changer([], () => { L.duree = arr(Math.max(d, mini)); }, colle ? Math.max(d, mini) : undefined);
  }
  const dire = (t) => `${(Math.round(t * 100) / 100).toLocaleString('fr')} s`;

  // ------------------------------------------------------------- scenes et etapes

  const nommer = (titre, valeur, pris) => new Promise((r) => {
    const n = el('input', { value: valeur, required: true, maxLength: 30, pattern: "[\\p{L}\\p{N} _\\-]+", title: 'Lettres, chiffres, espaces, - et _' });
    let v = null;
    const f = x.fenetre(el('h2', { textContent: titre }), el('label', {}, el('span', { textContent: 'Nom' }), n), el('div', { className: 'rang' }, el('button', { className: 'fort', textContent: 'Valider' }), x.fermer('Annuler')));
    f.onsubmit = (e) => { if (pris.some((p) => p.toLowerCase() === n.value.trim().toLowerCase())) { e.preventDefault(); n.setCustomValidity('Ce nom est déjà pris.'); n.reportValidity(); n.oninput = () => n.setCustomValidity(''); return; } v = n.value.trim(); };
    $('d').addEventListener('close', () => r(v), { once: true }); n.select();
  });

  function declencheur() {
    const s = courant.scene, d = s.declencheur, radio = (v, t) => el('label', { className: 'c' }, el('input', { type: 'radio', name: 'type', value: v, checked: d.type === v }), el('span', { textContent: t }));
    const texte = el('input', { value: d.texte || 'Transformer la salle', maxLength: 60 }), rayon = el('input', { type: 'number', min: 1, max: 100, step: 0.5, value: (d.rayon || (d.type === 'zone' ? 800 : 250)) / 100 }), retour = el('input', { type: 'number', min: 0, max: 3600, step: 1, value: d.retour || 0 });
    let lieu = d.x === undefined ? null : [d.x, d.y, d.z];
    const ou = el('p', { className: 'petit' }), dire = () => { ou.textContent = lieu ? `Point : X ${lieu.map((v) => Math.round(v)).join(', ')}` : 'Aucun point choisi.'; };
    const ici = el('button', { type: 'button', textContent: 'Prendre le point au centre de la vue', onclick: () => { const v = x.devant(); lieu = versJeu(v, new THREE.Quaternion(), new THREE.Vector3(1, 1, 1)).slice(0, 3); dire(); } });
    const lt = el('label', {}, el('span', { textContent: "Texte de l'invite" }), texte), lr = el('label', {}, el('span', { textContent: 'Distance (m)' }), rayon), bloc = el('div', { className: 'bloc' }, lt, lr, ou, ici);
    const heure = (v) => el('select', {}, ...Array.from({ length: 48 }, (_, i) => el('option', { value: i / 2, textContent: `${i >> 1} h ${i % 2 ? '30' : '00'}`, selected: i / 2 === v }))), de = heure(d.de ?? 20), a = heure(d.a ?? 6);
    const heures = el('div', { className: 'g2' }, el('label', {}, el('span', { textContent: 'De' }), de), el('label', {}, el('span', { textContent: 'À' }), a)), lret = el('label', {}, el('span', { textContent: 'Revenir au départ après (secondes, 0 = jamais)' }), retour);
    const pauses = el('div', { className: 'g2' }, ...s.etats.map((e) => { const n = el('input', { type: 'number', min: 1, max: 86400, step: 1, value: e.reglages.tenir ?? 60 }); n.oninput = () => { n.valeur = Math.max(1, +n.value || 60); }; n.etat = e; return el('label', {}, el('span', { textContent: `Rester sur « ${e.nom} » (s)` }), n); }));
    const envers = el('select', {}, el('option', { value: '', textContent: "En rejouant la scène à l'envers" }), el('option', { value: 'net', textContent: "D'un coup", selected: s.etats[0].envers === false })), lenvers = el('label', {}, el('span', { textContent: 'Le retour au départ se fait' }), envers);
    const f = x.fenetre(el('h2', { textContent: `Déclencheur de « ${s.nom} »` }), el('p', { className: 'petit', textContent: 'La commande et tes scripts marchent toujours. Choisis en plus comment les joueurs la déclenchent.' }),
      radio('commande', "Commande seulement"), radio('touche', "Touche F près d'un point : joue l'étape suivante, puis revient au départ"), radio('zone', "Quand un joueur entre dans une zone : joue la scène, puis revient quand elle est vide"),
      radio('auto', "Toute seule, en boucle : une étape après l'autre, puis retour au départ"), radio('heure', "Selon l'heure du jeu : la scène se joue au début de ces heures, et revient au départ à la fin"), bloc, heures,
      pauses, lret, lenvers, el('div', { className: 'rang' }, el('button', { className: 'fort', textContent: 'Enregistrer' }), x.fermer('Annuler')));
    const regler = () => { const t = f.elements.type.value; bloc.style.display = ['touche', 'zone'].includes(t) ? '' : 'none'; heures.style.display = t === 'heure' ? '' : 'none'; lret.style.display = ['auto', 'heure'].includes(t) ? 'none' : ''; pauses.style.display = t === 'auto' ? '' : 'none'; lt.style.display = t === 'touche' ? '' : 'none'; };
    let touche = !!d.rayon; rayon.oninput = () => { touche = true; };
    f.onchange = () => { regler(); if (!touche) rayon.value = f.elements.type.value === 'zone' ? 8 : 2.5; }; regler(); dire(); // une piece se prend plus large qu'un point
    f.onsubmit = (ev) => {
      const t = f.elements.type.value;
      if (['touche', 'zone'].includes(t) && !lieu) { ev.preventDefault(); ou.textContent = 'Vise le sol de la pièce, puis clique sur « Prendre le point ».'; return; }
      s.declencheur = { type: t, retour: ['auto', 'heure'].includes(t) ? 0 : +retour.value, ...(t === 'heure' ? { de: +de.value, a: +a.value } : {}), ...(!['touche', 'zone'].includes(t) ? {} : { x: lieu[0], y: lieu[1], z: lieu[2], rayon: +rayon.value * 100, texte: texte.value.trim() || 'Transformer la salle' }) };
      for (const n of pauses.querySelectorAll('input')) if (n.valeur) n.etat.reglages.tenir = n.valeur;
      if (envers.value) s.etats[0].envers = false; else delete s.etats[0].envers;
      x.garder(); dessiner();
    };
  }


  const barre = $('scenes');
  async function nouvelleScene() {
    const nom = await nommer('Nouvelle scène', scenes.length ? `Scène ${scenes.length + 1}` : 'Salle de duel', scenes.map((s) => s.nom));
    if (nom) creer(nom);
  }
  function creer(nom) {
    const s = { id: neuf(), nom, etats: ['Départ', 'Fin'].map((n, i) => ({ id: neuf(), nom: n, objets: new Map(), reglages: { ...REGLAGES }, ...(i ? { ligne: neuve() } : {}) })), declencheur: { type: 'commande' } };
    scenes.push(s); montrer(s, s.etats[1], 0); x.garder();
  }
  /** Une etape de plus, qui part de la fin de celle qu'on regarde. */
  async function nouvelleEtape() {
    const s = courant.scene, i = rang(), nom = await nommer('Ajouter une étape', `Étape ${s.etats.length}`, s.etats.map((e) => e.nom));
    if (!nom) return;
    const e = { id: neuf(), nom, objets: new Map([...courant.etat.objets].map(([k, v]) => [k, copie(v)])), reglages: { ...courant.etat.reglages }, ligne: neuve() };
    s.etats.splice(i + 1, 0, e); x.oublierHistorique(); montrer(s, e, 0); x.garder();
  }
  async function renommer(etat) {
    const s = courant.scene, nom = await nommer("Renommer l'étape", etat.nom, s.etats.filter((e) => e !== etat).map((e) => e.nom));
    if (nom) { etat.nom = nom; x.garder(); dessiner(); }
  }
  async function supprimer(etape) {
    const { scene: s, etat: e } = courant;
    if (!await x.confirmer(etape ? `Supprimer l'étape « ${e.nom} » et sa ligne de temps ?` : `Supprimer la scène « ${s.nom} » ? Les objets reprennent leur place de départ.`, 'Supprimer')) return;
    const ids = participants(s); arreter(true);
    if (etape) { s.etats = s.etats.filter((k) => k !== e); montrer(s, s.etats[1], undefined, ids); } else { scenes = scenes.filter((k) => k !== s); montrer(null, null, undefined, ids); }
    // Un ajout qui n'existait que la disparait avec.
    for (const id of ids) { const b = base.get(id); if (b && !b.cle && b.masque && !autres(id)) { base.delete(id); modifs.delete(id); synchroniser(id); } }
    x.rafraichir(true); x.oublierHistorique(); x.garder(); dessiner();
  }
  const ouvrir = (s) => { montrer(s ?? null, s?.etats[1] ?? null, 0); if (s) x.allerA(participants(s).map((id) => trajet(id, s, 1)?.ref).filter(Boolean)); };

  const exemple = creerExemple(x, { arretTotal, montrer, allerAu, appliquer, lirelaligne, durer, creer, viser: (v) => { visee = v; }, get scenes() { return scenes; }, get courant() { return courant; } });
  const voirExemple = () => { if (barre.hidden) $('modescene').click(); return exemple(); };
  const panneau = creerPanneau({
    exemple,
    barre, x, trajet, points, participants, mobiles, dire, EPS, modeles: { entree: ENTREES, sortie: SORTIES, anim: ANIMATIONS }, EFFETS, SONS,
    get scenes() { return scenes; }, get courant() { return courant; }, get joue() { return joue; }, get visee() { return visee; }, viser: (v) => { visee = v; }, get auto() { return auto; }, set auto(v) { auto = v; dessiner(); },
    ouvrir, montrer, allerAu, prendre, image, arreter, arretTotal, jouerDepuisIci, aLEnvers: () => lirelaligne(courant.t <= EPS ? courant.etat.ligne.duree : courant.t, 0), enchainer,
    appliquer, ajouterEffet, ensemble, reglerEffet, placerEffet, oterEffet, ajouterPoint, oterPoint, courber, retirer, saisir, glisser, glisserPoint, lacher, durer, nouvelleScene, nouvelleEtape, renommer, supprimer, declencheur,
  });
  const dessiner = () => panneau.dessiner();
  barre.hidden = lire('atelier-scenes') !== '1';
  $('modescene').onclick = () => { marche++; barre.hidden = !barre.hidden; retenir('atelier-scenes', barre.hidden ? '' : '1'); if (barre.hidden && courant) montrer(null, null); dessiner(); };

  /** Ce que la scene fait des objets choisis, dans l'inspecteur. */
  function inspecteur(ids) {
    if (!courant || joue) return [];
    const ici = ids.filter((id) => trajet(id)?.l);
    if (!ici.length) return [el('p', { className: 'petit', textContent: `Ne bouge pas pendant « ${courant.scene.nom} ».` })];
    return [el('div', { className: 'rang' }, el('button', { textContent: 'Retirer de la ligne de temps', title: "Enlève ses points : l'objet reste en place du début à la fin", onclick: essayer(() => retirer(ici)) }))];
  }
  /** Suppr : le point ou l'effet choisi sur la ligne passe avant l'objet. */
  function effacerVisee() {
    if (!visee || !courant || joue) return false;
    if (visee.effet) { const e = courant.etat.ligne.effets.find((k) => k.id === visee.effet); if (e) oterEffet(e); } else essayer(oterPoint)(visee);
    return true;
  }

  // ------------------------------------------------------------- fichier et export

  /** Une etape reglee avant la ligne de temps : ses reglages deviennent des points. */
  function convertir(s, i) {
    const e = s.etats[i], r = e.reglages; e.ligne = neuve(1);
    const ids = [...new Set([...s.etats[i - 1].objets.keys(), ...e.objets.keys()])].map((id) => ({ id, j: trajet(id, s, i) })).filter((v) => v.j?.l), debuts = Mouvement.departs(ids.map(({ j }) => (j.va ? j.A : j.B).t), r.etale, r.ordre);
    ids.forEach(({ id, j }, n) => {
      const o = e.objets.get(id), style = j.ref.vif ? 'glisser' : o?.style || r.style, debut = arr(debuts[n] + (o?.retard || 0)), net = style === 'net' || !r.duree, fin = net ? debut : arr(debut + r.duree);
      const pas = net || style === 'glisser' ? [] : style === 'tourbillon' ? [1, 2, 3, 4, 5, 6, 7].map((k) => k / 8) : [0.25, 0.5, 0.75];
      const A = j.va ? j.A.t : j.B.t, B = j.vb ? j.B.t : j.A.t;
      e.ligne.pistes[id] = { debut, fin, c: net ? 'net' : 'fluide', points: pas.map((k) => { const q = Mouvement.etape(A, j.va, B, j.vb, k, style, r.hauteur); return { t: arr(debut + k * r.duree), p: q.pose, v: q.taille, c: 'fluide' }; }) };
      e.ligne.duree = Math.max(e.ligne.duree, Math.ceil(fin * 2) / 2);
      if (r.nuage && j.va !== j.vb && n < 12) e.ligne.effets.push({ id: neuf(), nom: EFFETS[3][0], modele: EFFETS[3][1], t: debut, duree: 3, echelle: 1, sur: id, x: 0, y: 0, z: 0 });
    });
    if (r.son && ids.length) e.ligne.effets.push({ id: neuf(), nom: SONS.find((k) => k[1] === r.son)?.[0] ?? r.son, son: r.son, t: 0, duree: 1, portee: 5000, ...Object.fromEntries([0, 1, 2].map((a) => ['xyz'[a], arr(ids.reduce((q, { j }) => q + j.ref.t[a], 0) / ids.length)])) });
  }
  const ecrire = () => scenes.map((s) => ({ ...s, etats: s.etats.map((e) => ({ ...e, objets: [...e.objets.values()] })) }));
  function lireProjet(p) {
    arreter(true); courant = null; visee = null; etincelles.vider(); base.clear();
    for (const e of p.modifs) base.set(e.id, copie(e));
    scenes = (p.scenes ?? []).map((s) => ({ ...s, etats: s.etats.map((e) => ({ ...e, reglages: { ...REGLAGES, ...e.reglages }, objets: new Map(e.objets.map((o) => [o.id, o])) })) }));
    for (const s of scenes) {
      if (s.etats.length < 2) s.etats.push({ id: neuf(), nom: 'Fin', objets: new Map(), reglages: { ...REGLAGES }, ligne: neuve() });
      s.etats.forEach((e, i) => { if (!i) return; if (e.ligne) e.ligne = { ...neuve(), ...e.ligne }; });
      s.etats.forEach((e, i) => { if (i && !e.ligne) convertir(s, i); });
    }
    if (scenes.length) barre.hidden = false;
    dessiner();
  }
  /** Tout ce que la ressource Arcane MP doit savoir des scenes. */
  function pourArcane() {
    const pris = new Map(), objets = [], cacher = new Set(), sortie = [], fin = (p) => p.map((v, i) => +v.toFixed(i < 3 ? 2 : 6));
    for (const s of scenes) {
      const ids = participants(s);
      if (!ids.length && !s.etats.some((e) => e.ligne?.effets.length)) continue;
      const groupes = [], vivants = [], numero = new Map(), centre = [0, 0, 0]; let compte = 0;
      const compter = (p) => { compte++; p.slice(0, 3).forEach((v, i) => { centre[i] += v; }); };
      for (const id of ids) {
        const js = s.etats.map((_, i) => (i ? trajet(id, s, i) : null)), V = s.etats.map((e) => dans(id, e)), ref = V.find(vu) ?? js.find(Boolean)?.ref;
        if (pris.has(id)) throw new Error(`« ${ref?.nom ?? id} » est dans deux scènes, « ${pris.get(id)} » et « ${s.nom} ». Retire-le de l'une des deux.`);
        pris.set(id, s.nom);
        if (V[0]?.cle) cacher.add(V[0].cle);
        if (!V.some(vu) && !js.some((j) => j?.l?.points.length)) continue;
        compter(ref.t);
        const pistes = js.map((j) => j?.l && ({ debut: j.l.debut, fin: j.l.fin, c: j.l.c || 'fluide', points: j.l.points.map((q) => ({ t: q.t, p: fin(q.p), v: +(q.v ?? 1).toFixed(3), c: q.c || 'fluide' })) }));
        if (ref.vif) { const l = V.map((v) => (vu(v) ? x.element(v) : null)), kind = l.find(Boolean)?.kind; if (!kind) continue; if (kind === 'points') throw new Error(`« ${ref.nom} » est un point : il ne change pas pendant une scène.`); vivants.push({ kind, etats: l.map((v) => v?.item ?? null), pistes }); continue; }
        const membres = [...x.morceaux({ ...ref, masque: false })].map((m) => ({ ...m, place: Mouvement.relatif(ref.t, m.ou.t) }));
        if (!membres.length) { if (js.some((j) => j?.l && j.va && j.vb)) throw new Error(`« ${ref.nom} » n'a pas de modèle : il peut être masqué, pas déplacé.`); continue; }
        // Cache, il attend deja la ou il reapparaitra : personne ne le voit filer a travers la piece.
        const poses = V.map((v, m) => (vu(v) ? [...fin(v.t), 1] : [...fin(js[m + 1]?.courbe?.pts[0].p ?? js[m]?.courbe?.pts.at(-1).p ?? ref.t), 0])), visible = poses[0][10];
        numero.set(id, groupes.length);
        groupes.push({ poses, pistes, membres: membres.map((m) => {
          const cle = `s${objets.length}`, p = Mouvement.composer(poses[0], m.place);
          objets.push({ ref: cle, nom: ref.nom, modele: m.modele, habits: m.habits, t: [...p.slice(0, 7), ...p.slice(7).map((v) => (visible ? v : Math.sign(v || 1) * 0.001))], collision: ref.collision, couche: s.nom, plus: ref.plus });
          return { ref: cle, place: m.place };
        }) });
      }
      const etats = s.etats.map((e, i) => ({ nom: e.nom, ...e.reglages, son: '', nuage: false, ...(i ? { ligne: { duree: e.ligne.duree, effets: e.ligne.effets.map((k) => {
        const suit = k.suit && numero.has(k.sur), p = lieu(k, s, i); if (!ids.length) compter(p);
        return { t: k.t, ...(k.son ? { son: k.son, portee: k.portee ?? 5000 } : { modele: k.modele, duree: k.duree, echelle: k.echelle ?? 1 }), ...(suit ? { g: numero.get(k.sur), suit: true, x: k.x, y: k.y, z: k.z } : { x: +p[0].toFixed(1), y: +p[1].toFixed(1), z: +p[2].toFixed(1) }) };
      }) } } : e.envers === false ? { envers: false } : {}) }));
      sortie.push({ id: s.id, nom: s.nom, etats, groupes, vivants, centre: Object.fromEntries(centre.map((v, i) => ['xyz'[i], +(v / Math.max(1, compte)).toFixed(1)])), declencheur: s.declencheur });
    }
    return { pris, objets, cacher: [...cacher], scenes: sortie };
  }

  return { exemple: voirExemple, base, noter, montrer, jouer, dessiner, inspecteur, ecrire, lireProjet, pourArcane, nouvelleScene, participants, dans, arreter, photo, remettre, effacerVisee, oublierVisee: () => { visee = null; }, allerAu, lirelaligne, jouerDepuisIci, arretTotal, appliquer, ajouterEffet, trajet, points, changer, modeles: { ENTREES, SORTIES, ANIMATIONS }, etincelles, get courant() { return courant; }, get liste() { return scenes; }, get joue() { return !!joue; }, barre };
}
