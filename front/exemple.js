// Une scene toute faite, posee devant soi : on la lit, puis on la retouche. Plus parlant qu'une notice. L'application a la meme (src/natif/Exemple.cs).
import * as THREE from 'three';
import { $, el, versJeu } from './commun.js';
import { ENTREES, SORTIES, ANIMATIONS } from './apparitions.js';

const AUBERGE = '/Game/Environment/Hogsmeade/Common/Meshes/', TABLE = 0.76;
const MEUBLES = [ // nom, modele, a droite (m), hauteur (m), tour (degres)
  ['Table', AUBERGE + 'Tables/SM_HM_3Broom_Table_A.SM_HM_3Broom_Table_A', 0, 0, 0], ['Chaise de gauche', AUBERGE + 'Chairs/SM_HM_3Broom_Chair_C.SM_HM_3Broom_Chair_C', -1.05, 0, 0],
  ['Chaise de droite', AUBERGE + 'Chairs/SM_HM_3Broom_Chair_C.SM_HM_3Broom_Chair_C', 1.05, 0, 180], ['Chaudron', AUBERGE + 'Cauldrons/SM_HM_Cauldron_Cauldron_E.SM_HM_Cauldron_Cauldron_E', 0, TABLE, 0],
];
const GESTES = [[0.5, 'entree', 'ciel', [0]], [2.5, 'entree', 'transplaner', [1, 2]], [4.2, 'entree', 'grandir', [3]], [5.6, 'anim', 'flotter', [3]], [10.2, 'sortie', 'envoler', [3]]];

/** x : ce que la page prete. s : les scenes. */
export function creerExemple(x, s) {
  return async function exemple() {
    s.arretTotal(); s.viser(null); if (s.courant) s.montrer(null, null, null); const c = x.camera;
    let nom = 'Exemple'; for (let n = 2; s.scenes.some((k) => k.nom.toLowerCase() === nom.toLowerCase()); n++) nom = `Exemple ${n}`;
    // Devant soi, sur le sol, face a la camera : aucun mur ne peut etre entre les deux.
    const devant = new THREE.Vector3(0, 0, -1).applyQuaternion(c.quaternion).setY(0); if (devant.lengthSq() < 1e-6) devant.set(0, 0, -1).applyAxisAngle(new THREE.Vector3(0, 1, 0), c.rotation.y); devant.normalize();
    const droite = new THREE.Vector3(-devant.z, 0, devant.x), bas = new THREE.Vector3(0, -1, 0), sol = (p, secours) => { const h = x.rayon(p, bas, 2000); return h ? p.y - h.distance : secours; };
    const milieu = c.position.clone().addScaledVector(devant, 4.6); milieu.y = sol(milieu, c.position.y - 1.7);
    const lacet = Math.atan2(-devant.x, -devant.z), un = new THREE.Vector3(1, 1, 1), ids = x.ajouter(MEUBLES.map(([n, modele, cote, haut, tour]) => {
      const p = milieu.clone().addScaledVector(droite, cote); if (cote) { const y = sol(p.clone().setY(milieu.y + 1), milieu.y); if (Math.abs(y - milieu.y) < 0.6) p.y = y; } p.y += haut;
      return { modele, habits: '', classe: 'Ajout', nom: n, n: '', g: 'objets', t: versJeu(p, new THREE.Quaternion().setFromAxisAngle(new THREE.Vector3(0, 1, 0), lacet - tour * Math.PI / 180), un), collision: true, couche: nom };
    }));
    await x.formes(MEUBLES.map((m) => m[1])); // la taille des meubles sert aux apparitions
    s.creer(nom); s.durer(12);
    for (const [t, sorte, id, qui] of GESTES) {
      s.allerAu(t); x.choisir(qui.map((i) => ids[i])); const fait = s.appliquer(sorte, (sorte === 'entree' ? ENTREES : sorte === 'sortie' ? SORTIES : ANIMATIONS).find((m) => m.id === id), { etale: qui.length > 1 ? 0.7 : 0, ordre: 'rang' }); s.arretTotal(); await fait; // sans attendre la fin de l'apercu
    }
    const [X, Y, Z] = versJeu(milieu, new THREE.Quaternion(), un).slice(0, 3).map(Math.round); s.courant.scene.declencheur = { type: 'touche', retour: 0, x: X, y: Y, z: Z, rayon: 300, texte: "Jouer la scène d'exemple" }; x.garder();
    x.choisir([]); s.viser(null); s.allerAu(0); c.position.copy(milieu).addScaledVector(devant, -4.6); c.position.y += 2.1; c.rotation.set(-0.47, lacet, 0); // au-dessus du bandeau
    const P = (t) => el('p', { style: 'margin:0', textContent: t });
    x.fenetre(el('h2', { textContent: "Ta scène d'exemple" }), P("Elle est posée devant toi : une table tombe du ciel, deux chaises apparaissent, un chaudron pousse, flotte, puis s'envole. Pour la faire tienne :"), P("1. « Lire », ou la barre d'espace, la joue."),
      P("2. Dans le bandeau du bas, chaque ligne est un objet et chaque losange un moment. Glisse un losange pour changer quand ça arrive."), P("3. Pour un nouveau mouvement : mets le curseur à l'instant voulu, puis déplace l'objet dans la vue. Un losange s'ajoute."),
      P('4. Pour un objet à toi : pose-le, garde-le sélectionné, puis « Faire apparaître ».'), P("5. Envoie ta carte. En jeu, approche-toi et appuie sur F. Encore F : tout repart à l'envers."), el('p', { className: 'petit', textContent: '« Supprimer la scène » enlève tout, meubles compris.' }),
      el('div', { className: 'rang' }, el('button', { type: 'button', className: 'fort', textContent: 'Lire la scène', onclick: () => { $('d').close(); s.lirelaligne(0, 12); } }), x.fermer()));
  };
}
