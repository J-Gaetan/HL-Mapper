// Apparitions, disparitions et animations toutes pretes : chacune pose des points, que l'on retouche ensuite sur la ligne de temps.

const chemin = (dossier, nom) => `/Game/VFX/${dossier}/${nom}.${nom}`;
/** Effets du jeu proposes en premier : [nom, chemin, apparence dans l'apercu]. */
export const EFFETS = [
  ['Transplanage, arrivée', chemin('Particles/Magic/Apparition', 'VFX_NS_Apparate_Universal_Master_Med_In_V1'), 'fumee'],
  ['Transplanage, départ', chemin('Particles/Magic/Apparition', 'VFX_NS_Apparate_Universal_Master_Med_Out_V1'), 'fumee'],
  ['Magie ancienne', chemin('Items/Tentacula', 'VFX_NS_AncMag_SpawnBurst'), 'bleu'],
  ['Lueur du Patronus', chemin('UI/Patronus', 'VFX_NS_Patronus_Spawn'), 'bleu'],
  ['Tourbillon magique', chemin('Niagara/CinematicFX/CIN_HCP_01_EndOfYear_OWLs_DADA', 'VFX_NS_CIN_EOY_Riddikulus_TransfigSwirl_LG'), 'tourbillon'],
  ['Nuage de poussière', chemin('Niagara/Basic/Dust', 'VFX_NS_DustPoofSystem01'), 'poussiere'],
  ['Étincelles', chemin('Mechanics/Broom/AccentVFX', 'VFX_NS_BrightSpark'), 'etincelles'],
  ['Éclair', chemin('Particles/Magic/Finisher3_Lightning', 'VFX_NS_LightningIncinerate'), 'eclair'],
  ['Fumée verte', chemin('Niagara/Interactables', 'VFX_NS_Alohamora_Smoke_Green'), 'vert'],
  ['Fumée rouge', chemin('Niagara/Interactables', 'VFX_NS_Alohamora_Smoke_Red'), 'rouge'],
  ["Feu d'artifice", chemin('World_Events/Students/Fireworks', 'VFX_NS_BCTIn_Firework_01'), 'etincelles'],
  ['Confettis', chemin('Kits/Hogsmeade', 'VFX_NS_ZonkoShop_BalloonPopConfetti_A'), 'confettis'],
];
export const SONS = [
  ['Transplanage', 'Spell_Apparate_In'], ['Transplanage, départ', 'Spell_Apparate_Out'], ['Pouf', 'levioso_poof'], ['Métamorphose', 'TransfigObs_1mFloor_Conjure_Play'], ['Métamorphose, gros objet', 'TransfigObs_2mFloor_Conjure_Play'], ['Choc sourd', 'Puzzle_Reparo_Statues_Repaired_Thud'],
  ['Réparation', 'jt_reparo_end'], ['Souffle', 'accio_whoosh'], ['Sort lancé', 'accio_cast'], ['Tonnerre', 'Amb3D_Storm_ThunderClaps_Play'], ['Carillon', 'flying_paper_apper_chimes'],
];
/** Apparence d'un effet dans l'apercu, devinee d'apres son nom. */
export function genreEffet(modele) {
  const connu = EFFETS.find((e) => e[1] === modele); if (connu) return connu[2];
  const n = modele.toLowerCase();
  return /dust|debris|dirt|sand/.test(n) ? 'poussiere' : /lightning|elec/.test(n) ? 'eclair' : /fire|flame|incendio|ember/.test(n) ? 'feu' : /smoke|steam|mist|fog|apparate/.test(n) ? 'fumee' : /swirl|vortex/.test(n) ? 'tourbillon' : /green/.test(n) ? 'vert' : /ancmag|ancient|patronus|water/.test(n) ? 'bleu' : 'etincelles';
}

// Un point : u (avancement 0 a 1), z (hauteur ajoutee en cm), tour (degres autour de l'axe vertical), v (taille 0 a 1), c (courbe jusqu'au point suivant).
const tours = (sens) => [0.2, 0.4, 0.6, 0.8].map((u) => { const k = sens > 0 ? u : 1 - u; return { u, v: k, tour: -540 * (1 - k), z: (b) => b.haut * 0.6 * Math.sin(Math.PI * k) }; });
export const ENTREES = [
  { id: 'grandir', nom: 'Grandir', dit: 'Pousse sur place, avec un petit ressort', duree: 0.9, c: 'ressort', points: [], effet: [0, 3, 'centre'], son: [0, 'TransfigObs_1mFloor_Conjure_Play'] },
  { id: 'ciel', nom: 'Tomber du ciel', dit: 'Tombe et rebondit au sol', duree: 1.2, c: 'net', points: [{ u: 0, z: (b) => Math.max(400, b.haut * 1.5), c: 'rebond' }], effet: [0.36, 5, 'bas'], son: [0.36, 'Puzzle_Reparo_Statues_Repaired_Thud'] },
  { id: 'sol', nom: 'Sortir du sol', dit: 'Monte depuis le sol, dans la poussière', duree: 1.8, c: 'net', points: [{ u: 0, z: (b) => -b.haut - 20, c: 'freine' }], effet: [0, 5, 'bas'], son: [0, 'TransfigObs_2mFloor_Conjure_Play'] },
  { id: 'tourbillon', nom: 'Tourbillonner', dit: 'Grandit en tournant sur lui-même', duree: 1.8, c: 'fluide', points: tours(1), effet: [0, 4, 'centre'], son: [0, 'accio_whoosh'] },
  { id: 'transplaner', nom: 'Transplaner', dit: "D'un coup, dans la fumée noire", duree: 0.3, c: 'net', points: [], effet: [0, 0, 'bas'], son: [0, 'Spell_Apparate_In'] },
];
export const SORTIES = [
  { id: 'retrecir', nom: 'Rétrécir', dit: 'Rapetisse sur place', duree: 0.8, c: 'accelere', points: [], effet: [0.5, 3, 'centre'], son: [0, 'levioso_poof'] },
  { id: 'envoler', nom: "S'envoler", dit: 'File vers le ciel', duree: 1.2, c: 'accelere', points: [{ u: 1, z: (b) => Math.max(800, b.haut * 2), c: 'net' }], effet: [0, 5, 'bas'], son: [0, 'accio_whoosh'] },
  { id: 'enfoncer', nom: "S'enfoncer dans le sol", dit: 'Descend sous le sol, dans la poussière', duree: 1.8, c: 'accelere', points: [{ u: 1, z: (b) => -b.haut - 20, c: 'net' }], effet: [0, 5, 'bas'], son: [0, 'TransfigObs_2mFloor_Conjure_Play'] },
  { id: 'tourbillon', nom: 'Tourbillonner', dit: 'Rapetisse en tournant sur lui-même', duree: 1.8, c: 'fluide', points: tours(-1), effet: [0.6, 4, 'centre'], son: [0, 'accio_whoosh'] },
  { id: 'transplaner', nom: 'Transplaner', dit: "D'un coup, dans la fumée noire", duree: 0.3, c: 'net', points: [], effet: [0, 1, 'bas'], son: [0, 'Spell_Apparate_Out'] },
];
export const ANIMATIONS = [
  { id: 'flotter', nom: 'Flotter', dit: 'Monte et descend doucement', duree: 4, c: 'fluide', points: [{ u: 0.25, z: 40 }, { u: 0.5, z: 5 }, { u: 0.75, z: 40 }] },
  { id: 'tourner', nom: 'Faire un tour', dit: 'Un tour complet sur lui-même', duree: 3, c: 'droit', points: [0.25, 0.5, 0.75].map((u) => ({ u, tour: 360 * u, c: 'droit' })) },
  { id: 'sauter', nom: 'Sauter', dit: 'Un bond, puis il rebondit', duree: 1.2, c: 'freine', points: [{ u: 0.3, z: (b) => Math.max(50, b.haut * 0.5), c: 'rebond' }] },
  { id: 'trembler', nom: 'Trembler', dit: 'Secoué pendant une seconde', duree: 1, c: 'droit', points: Array.from({ length: 11 }, (_, i) => ({ u: (i + 1) / 12, x: i % 2 ? 3 : -3, tour: i % 2 ? 1.5 : -1.5, c: 'droit' })) },
];
export const COURBES = [['fluide', 'Fluide'], ['droit', 'Vitesse constante'], ['accelere', 'De plus en plus vite'], ['freine', 'De plus en plus lent'], ['rebond', 'En rebondissant'], ['ressort', 'Avec un ressort'], ['net', "D'un coup"]];

/** Pose d'un point tout pret. b : { haut, centre: [x, y] } en centimetres du jeu. */
export function poseDe(p, pose, b) {
  const a = (p.tour || 0) * Math.PI / 180, s = Math.sin(a), c = Math.cos(a), [cx, cy] = b.centre, dx = pose[0] - cx, dy = pose[1] - cy, z = typeof p.z === 'function' ? p.z(b) : p.z || 0;
  const [sz, cz] = [Math.sin(a / 2), Math.cos(a / 2)], [x, y, zz, w] = pose.slice(3, 7); // tour autour de l'axe vertical, applique apres la rotation de l'objet
  return [cx + dx * c - dy * s + (p.x || 0), cy + dx * s + dy * c, pose[2] + z, cz * x - sz * y, cz * y + sz * x, cz * zz + sz * w, cz * w - sz * zz, ...pose.slice(7)];
}
