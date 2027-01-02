// Portes : celles du jeu se verrouillent ou s'ouvrent pour tout le monde ; celles qu'on deplace ou ajoute s'ouvrent avec F, autour de leurs gonds.
import { el, nomDe } from './commun.js';
import Mouvement from '../src/web/ressource/server/mouvement.js';

const PORTE = /door|portcullis|(^|_)gate(_|s?$)/i, FIXE = /frame|jamb|trim|arch|lintel|threshold|doorway|doorstep|door_?(mat|bell|stop)|outdoor|indoor/i;
const OUVERTS = { deux: "En s'écartant du joueur", un: "Toujours d'un côté", autre: "Toujours de l'autre côté" };
const ETATS = { '': 'Comme dans le jeu', libre: 'Déverrouillée', ouverte: 'Ouverte', fermee: 'Fermée, mais on peut la pousser', verrou: 'Fermée à clé' };
const REGLAGE = { active: true, cote: 'deux', angle: 90, retour: 0, gond: 'auto', son: true };
const estBattant = (m) => PORTE.test(nomDe(m.modele)) && !FIXE.test(nomDe(m.modele));

/** x : morceaux, forme, bouge, placer, synchroniser, reposer, editer, actif. */
export function creerPortes(x) {
  const duJeu = (e) => /^BP_/.test(e.classe ?? '') && PORTE.test(e.classe) && !!e.pieces?.length;
  const aSaPlace = (e) => !!e.cle && !e.masque && e.collision && e.habits === e.habits0 && !x.bouge(e.t, e.t0) && !e.pieces?.some((p) => (p.t0 && x.bouge(p.t, p.t0)) || (p.habits0 !== undefined && (p.habits || '') !== p.habits0)) && !e.partiel;
  const ressemble = (e) => duJeu(e) || [...x.morceaux(e)].some(estBattant);
  /** Comment s'ouvre une porte deplacee ou ajoutee. null si ce n'en est pas une. */
  const reglage = (e) => (e.vif || e.masque || aSaPlace(e) ? null : e.porte ? (e.porte.active ? { ...REGLAGE, ...e.porte } : null) : duJeu(e) ? REGLAGE : null);

  const plat = (v) => { const n = Math.hypot(v[0], v[1]) || 1; return [v[0] / n, v[1] / n]; };
  /** Gonds, morceaux qui tournent et sens : tout en centimetres du jeu. */
  async function geometrie(e, r = reglage(e) ?? REGLAGE) {
    const l = [...x.morceaux(e)].map((m) => ({ modele: m.modele, t: m.ou.t, morceau: m.morceau })); if (!l.length) return null;
    await Promise.all(l.map(async (m) => { try { const f = await x.forme(m.modele); m.boite = f.geo ? f.boite : null; } catch { m.boite = null; } }));
    const lus = l.filter((m) => m.boite), taille = (m) => { const s = m.boite.max.clone().sub(m.boite.min); return s.x * s.y + s.z * s.y; };
    let portes = lus.filter(estBattant); if (!portes.length) { const k = lus.filter((m) => !FIXE.test(nomDe(m.modele))).sort((a, b) => taille(b) - taille(a))[0]; if (k) portes = [k]; } if (!portes.length) return null;
    const monde = (m, p) => Mouvement.composer(m.t, [p[0] * 100, p[1] * 100, p[2] * 100, 0, 0, 0, 1, 1, 1, 1]).slice(0, 3);
    const battants = portes.map((m) => {
      const { min: a, max: b } = m.boite, large = b.x - a.x >= b.z - a.z ? 'x' : 'z', lo = a[large], hi = b[large], t = hi - lo;
      const v = r.gond === 'gauche' ? lo : r.gond === 'droite' ? hi : lo > -0.12 * t || hi < 0.12 * t ? 0 : lo, autre = v === 0 ? 0 : (large === 'x' ? a.z + b.z : a.x + b.x) / 2;
      const gond = monde(m, large === 'x' ? [v, autre, a.y] : [autre, v, a.y]), c = monde(m, [(a.x + b.x) / 2, (a.z + b.z) / 2, (a.y + b.y) / 2]);
      return { gond: [...gond, 0, 0, 0, 1, 1, 1, 1], c, d: plat([c[0] - gond[0], c[1] - gond[1]]), l: [m] };
    });
    for (const m of lus) if (!portes.includes(m) && !FIXE.test(nomDe(m.modele))) { const c = monde(m, [0, 0, 0]), b = battants.map((k) => [Math.hypot(c[0] - k.c[0], c[1] - k.c[1], c[2] - k.c[2]), k]).sort((p, q) => p[0] - q[0])[0]; if (b[0] < 120) b[1].l.push(m); } // poignee, serrure, heurtoir
    const n = [-battants[0].d[1], battants[0].d[0]];
    for (const b of battants) { b.s = -b.d[1] * n[0] + b.d[0] * n[1] < 0 ? -1 : 1; b.membres = b.l.map((m) => ({ morceau: m.morceau, place: Mouvement.relatif(b.gond, m.t) })); }
    const centre = [0, 1, 2].map((i) => battants.reduce((a, b) => a + b.c[i], 0) / battants.length);
    return { battants, n, centre, large: Math.max(...battants.map((b) => 2 * Math.hypot(b.c[0] - b.gond[0], b.c[1] - b.gond[1]))) };
  }
  const tourne = (b, angle) => { const a = angle * b.s * Math.PI / 360; return [b.gond[0], b.gond[1], b.gond[2], 0, 0, Math.sin(a), Math.cos(a), 1, 1, 1]; };

  /** L'ouvre puis la referme dans la vue, sans rien changer a la carte. */
  let essai = null;
  async function essayer(e) {
    arreter();
    const r = reglage(e) ?? REGLAGE, g = await geometrie(e, r); if (!g) return;
    const par = new Map(g.battants.flatMap((b) => b.membres.map((m) => [m.morceau, [b, m.place]]))), sens = r.cote === 'autre' ? -1 : 1, t0 = performance.now(), moi = essai = { id: e.id };
    const fixes = new Map([...x.morceaux(e)].map((m) => [m.morceau, m.ou.t]));
    const pas = () => {
      if (essai !== moi) return;
      const t = (performance.now() - t0) / 1000, k = t < 0.9 ? t / 0.9 : t < 2.2 ? 1 : 1 - (t - 2.2) / 0.9; if (t > 3.05) { arreter(); return; }
      const a = sens * r.angle * k * k * (3 - 2 * k);
      x.placer(e.id, (m) => { const p = par.get(m); return p ? Mouvement.composer(tourne(p[0], a), p[1]) : fixes.get(m); }); x.actif(200); requestAnimationFrame(pas);
    };
    pas();
  }
  function arreter() { if (!essai) return; const { id } = essai; essai = null; x.synchroniser(id); x.reposer(); }

  /** Bloc « Porte » des proprietes. */
  function inspecteur(e) {
    if (e.vif) return [];
    const boite = (t, c) => el('label', {}, el('span', { textContent: t }), c), dit = (t) => el('p', { className: 'petit', textContent: t }), F = el('fieldset', {}, el('legend', { textContent: 'Porte' }));
    const choix = (l, v, f) => { const c = el('select', {}, ...Object.entries(l).map(([a, b]) => el('option', { value: a, textContent: b, selected: String(a) === String(v) }))); c.onchange = () => f(c.value); return c; };
    if (aSaPlace(e)) {
      if (!duJeu(e) || !/door/i.test(e.classe) || /arithmancy/i.test(e.classe)) return []; // herses et portes a enigme : Arcane MP ne les compte pas parmi les portes
      const v = e.verrou ?? { etat: '', niveau: 0 }, ecrire = (k) => x.editer((f) => { const n = { ...v, ...k }; if (n.etat || n.niveau) f.verrou = n; else delete f.verrou; });
      F.append(boite('En jeu, pour tout le monde', choix(ETATS, v.etat, (etat) => ecrire({ etat }))), boite('Cadenas à ouvrir avec', choix({ 0: 'Le niveau du jeu', 1: 'Alohomora 1', 2: 'Alohomora 2', 3: 'Alohomora 3' }, v.niveau, (n) => ecrire({ niveau: +n }))), dit("Seule une porte qui a une serrure dans le jeu peut être fermée à clé. Si tu la déplaces, elle s'ouvre avec F à la place."));
      return [F];
    }
    const r = reglage(e), ecrire = (k) => x.editer((f) => { f.porte = { ...REGLAGE, ...f.porte, ...k }; }), c = el('input', { type: 'checkbox', checked: !!r }); c.onchange = () => ecrire({ active: c.checked });
    F.append(el('label', { className: 'c' }, c, el('span', { textContent: "S'ouvre en jeu avec la touche F" })));
    if (!r) return [F];
    const nb = (t, k, min, max) => { const i = el('input', { type: 'number', min, max, value: r[k] }); i.onchange = () => { const n = parseFloat(i.value); if (Number.isFinite(n)) ecrire({ [k]: Math.min(max, Math.max(min, n)) }); }; return boite(t, i); }, son = el('input', { type: 'checkbox', checked: r.son }); son.onchange = () => ecrire({ son: son.checked });
    F.append(boite("Elle s'ouvre", choix(OUVERTS, r.cote, (cote) => ecrire({ cote }))), el('div', { className: 'g2' }, nb('Angle (degrés)', 'angle', 10, 170), nb('Se referme après (s)', 'retour', 0, 3600)),
      boite('Gonds', choix({ auto: 'Ceux du modèle', gauche: 'D’un bord', droite: 'De l’autre bord' }, r.gond, (gond) => ecrire({ gond }))), el('label', { className: 'c' }, son, el('span', { textContent: 'Avec un bruit de porte' })), el('div', { className: 'rang' }, el('button', { type: 'button', textContent: 'Essayer ici', onclick: () => essayer(e) })));
    return [F];
  }

  const SONS = ['wood_doors_opening', 'wood_doors_closed'], rond = (v) => +v.toFixed(3);
  /** Pour la ressource. renvois : id de l'objet -> Map(morceau -> ref). Les deux battants voisins d'une porte double s'ouvrent ensemble. */
  async function pourArcane(l, renvois) {
    const faites = [];
    for (const e of l) {
      const r = reglage(e), refs = renvois.get(e.id); if (!r || !refs) continue;
      const g = await geometrie(e, r); if (!g) continue;
      const jumelle = faites.find((p) => !p.double && Math.abs(p.g.n[0] * g.n[0] + p.g.n[1] * g.n[1]) > 0.94 && Math.hypot(...p.g.centre.map((v, i) => v - g.centre[i])) < 0.6 * (p.g.large + g.large) && Math.abs(p.g.centre[2] - g.centre[2]) < 60);
      const sens = jumelle && p0(jumelle.g.n, g.n) < 0 ? -1 : 1, battants = g.battants.map((b) => ({ gond: b.gond.slice(0, 3).map(rond), s: b.s * sens, membres: b.membres.filter((m) => refs.has(m.morceau)).map((m) => ({ ref: refs.get(m.morceau), place: m.place.map((v) => +v.toFixed(6)) })) }));
      if (jumelle) { jumelle.double = true; jumelle.battants.push(...battants); jumelle.centre = jumelle.centre.map((v, i) => (v + g.centre[i]) / 2); jumelle.rayon += 60; continue; }
      faites.push({ g, nom: e.nom, battants, centre: g.centre, rayon: Math.max(170, g.large + 70), cote: r.cote, angle: r.angle, retour: r.retour, sons: r.son ? SONS : [] });
    }
    return faites.map((p, i) => ({ id: `p${i + 1}`, nom: p.nom, x: rond(p.centre[0]), y: rond(p.centre[1]), z: rond(p.centre[2]), rayon: Math.round(p.rayon), n: p.g.n.map((v) => +v.toFixed(5)), cote: p.cote, angle: p.angle, retour: p.retour, sons: p.sons, battants: p.battants }));
  }
  const p0 = (a, b) => a[0] * b[0] + a[1] * b[1];
  /** Portes du jeu laissees a leur place, avec l'etat voulu. */
  const verrous = (l) => l.filter((e) => e.verrou && aSaPlace(e)).map((e) => ({ niveau: e.n, acteur: e.cle.slice(e.cle.indexOf(':') + 1), nom: e.nom, x: rond(e.t[0]), y: rond(e.t[1]), z: rond(e.t[2]),
    etat: { ...(e.verrou.etat === 'verrou' ? { locked: true } : e.verrou.etat ? { locked: false } : {}), ...(e.verrou.etat === 'ouverte' ? { open: true } : e.verrou.etat === 'fermee' || e.verrou.etat === 'verrou' ? { open: false } : {}), ...(e.verrou.niveau ? { lockLevel: e.verrou.niveau } : {}) } }));
  return { inspecteur, ressemble, reglage, aSaPlace, geometrie, essayer, arreter, pourArcane, verrous, tourne };
}
