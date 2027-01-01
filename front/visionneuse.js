// Un modele seul : vignettes de la bibliotheque, et vue tournante de l'explorateur. Un second rendu, cree au premier besoin.
import * as THREE from 'three';
import * as M from './matieres.js';
import { lireHabits, matiereDuMorceau } from './commun.js';

/** forme : charge un modele (chemin, detail) ; habits : materiaux remplaces. */
export function creerVisionneuse(forme, matiereDe) {
  let rendu, scene, camera, objet = null, file = Promise.resolve();
  const PETIT = 144;
  function preparer() {
    if (rendu) return;
    rendu = new THREE.WebGLRenderer({ antialias: true, alpha: true, preserveDrawingBuffer: true });
    for (const e of ['WEBGL_compressed_texture_s3tc', 'WEBGL_compressed_texture_s3tc_srgb', 'EXT_texture_compression_rgtc', 'EXT_texture_compression_bptc']) rendu.extensions.has(e);
    scene = new THREE.Scene(); camera = new THREE.PerspectiveCamera(32, 1, 0.01, 5000);
    const s = new THREE.DirectionalLight(0xfff1da, 3.6); s.position.set(3, 5, 4); scene.add(s, new THREE.HemisphereLight(0xf2f6f8, 0x8d8372, 3));
  }
  function viser(boite, angle, haut, zoom = 1) {
    const c = boite.getCenter(new THREE.Vector3()), r = Math.max(0.02, boite.getSize(new THREE.Vector3()).length() / 2), d = r / Math.sin(16 * Math.PI / 180) * zoom;
    camera.position.set(c.x + Math.sin(angle) * Math.cos(haut) * d, c.y + Math.sin(haut) * d, c.z + Math.cos(angle) * Math.cos(haut) * d);
    camera.near = d / 100; camera.far = d * 10; camera.updateProjectionMatrix(); camera.lookAt(c);
  }
  /** Construit le modele, et attend ses textures au plus un instant. */
  async function monter(chemin, detail, q, delai, habits) {
    const f = await forme(chemin, detail);
    if (!f.geo) throw new Error('rien à afficher');
    const attentes = [], mats = chemin[0] === '~' ? matiereDe(chemin) : f.sections.map((s) => M.texturee(matiereDuMorceau(f, s, habits), q, (p) => p && attentes.push(p)));
    if (delai) await Promise.race([Promise.all(attentes), new Promise((r) => setTimeout(r, delai))]);
    return { f, m: new THREE.Mesh(f.geo, mats) };
  }
  const poser = (m) => { if (objet) scene.remove(objet); objet = m; if (m) scene.add(m); };

  /** Dessine une vignette dans un canvas fourni. Une a la fois, dans l'ordre. */
  function vignette(chemin, canvas, encore) {
    const p = monter(chemin, 1, 128, /^\/Perso\//i.test(chemin) ? 8000 : 1500); p.catch(() => {}); // les images d'un modele importe se preparent a la demande
    file = file.then(async () => {
      if (!encore()) return;
      const { f, m } = await p;
      if (!encore()) return;
      preparer(); const avant = objet, taille = rendu.getSize(new THREE.Vector2());
      poser(m); rendu.setPixelRatio(1); rendu.setSize(PETIT, PETIT, false); camera.aspect = 1; viser(f.boite, 0.6, 0.35); rendu.render(scene, camera);
      canvas.width = canvas.height = PETIT; canvas.getContext('2d').drawImage(rendu.domElement, 0, 0); canvas.dataset.pret = '1';
      poser(avant); rendu.setSize(taille.x, taille.y, false);
    }).catch(() => { canvas.dataset.vide = '1'; });
    return file;
  }

  /** Plusieurs modeles ensemble : un personnage compose, un kit. l : [{ modele, habits, t }], t en coordonnees du jeu. */
  function vignetteGroupe(l, canvas, encore, cadrage, secours) {
    const monterTous = (l) => Promise.all(l.slice(0, 120).map(async (o) => {
      try {
        const { f, m } = await monter(o.modele, l.length > 3 ? 1 : 0, 128, 1500, o.habits ? lireHabits(o.habits) : null);
        const t = o.t; if (t) m.matrix.compose(new THREE.Vector3(t[0] / 100, t[2] / 100, t[1] / 100), new THREE.Quaternion(t[3], t[5], t[4], -t[6]), new THREE.Vector3(t[7], t[9], t[8])); else if (o.tourne) m.matrix.makeRotationY(o.tourne);
        m.matrixAutoUpdate = false; m.updateMatrixWorld(true);
        return { m, b: f.boite.clone().applyMatrix4(m.matrix) };
      } catch { return null; } // un modele illisible n'empeche pas de montrer les autres
    })).then((r) => r.filter(Boolean));
    const p = monterTous(l).then((r) => (r.length || !secours ? r : monterTous([secours])));
    file = file.then(async () => {
      if (!encore()) return;
      const lus = await p; if (!encore()) return;
      if (!lus.length) throw new Error('rien à afficher');
      const g = new THREE.Group(), b = new THREE.Box3(); for (const x of lus) { g.add(x.m); b.union(x.b); }
      if (cadrage === 'buste') { const h = b.max.y, c = b.getCenter(new THREE.Vector3()), r = h * 0.115; b.set(new THREE.Vector3(c.x - r, h * 0.72, -r), new THREE.Vector3(c.x + r, h, r)); }
      preparer(); const avant = objet, taille = rendu.getSize(new THREE.Vector2());
      poser(g); rendu.setPixelRatio(1); rendu.setSize(PETIT, PETIT, false); camera.aspect = 1; viser(b, cadrage === 'buste' ? 0.35 : 0.6, cadrage === 'buste' ? 0.05 : 0.35); rendu.render(scene, camera);
      canvas.width = canvas.height = PETIT; canvas.getContext('2d').drawImage(rendu.domElement, 0, 0); canvas.dataset.pret = '1';
      poser(avant); rendu.setSize(taille.x, taille.y, false);
    }).catch(() => { canvas.dataset.vide = '1'; });
    return file;
  }

  let boule;
  /** Une matiere, sur une boule. */
  function vignetteMatiere(chemin, canvas, encore) {
    const p = new Promise((r) => setTimeout(r, 0)).then(() => M.assurer([chemin])).then(async () => { const l = []; const m = M.texturee(chemin, 128, (x) => x && l.push(x)); await Promise.race([Promise.all(l), new Promise((r) => setTimeout(r, 1500))]); return m; }); p.catch(() => {});
    file = file.then(async () => {
      if (!encore()) return;
      const m = await p; if (!encore()) return;
      preparer(); boule ??= new THREE.SphereGeometry(0.5, 40, 24); const avant = objet, taille = rendu.getSize(new THREE.Vector2()), o = new THREE.Mesh(boule, m);
      poser(o); rendu.setPixelRatio(1); rendu.setSize(PETIT, PETIT, false); camera.aspect = 1; viser(new THREE.Box3(new THREE.Vector3(-0.3, -0.3, -0.3), new THREE.Vector3(0.3, 0.3, 0.3)), 0.6, 0.3); rendu.render(scene, camera);
      canvas.width = canvas.height = PETIT; canvas.getContext('2d').drawImage(rendu.domElement, 0, 0); canvas.dataset.pret = '1';
      poser(avant); rendu.setSize(taille.x, taille.y, false);
    }).catch(() => { canvas.dataset.vide = '1'; });
    return file;
  }

  /** Vue tournante dans un conteneur. Renvoie de quoi l'arreter. */
  async function montrer(chemin, boite) {
    const { f, m } = await monter(chemin, 0, 1024, 0);
    preparer(); poser(m);
    const c = rendu.domElement; let angle = 0.6, haut = 0.3, zoom = 1, glisse = null, vivant = true, repos = 0;
    c.className = 'tournant'; boite.replaceChildren(c);
    c.onpointerdown = (e) => { glisse = [e.clientX, e.clientY]; c.setPointerCapture(e.pointerId); };
    c.onpointermove = (e) => { if (!glisse) return; angle -= (e.clientX - glisse[0]) * 0.01; haut = Math.max(-1.5, Math.min(1.5, haut + (e.clientY - glisse[1]) * 0.01)); glisse = [e.clientX, e.clientY]; repos = performance.now(); };
    c.onpointerup = () => { glisse = null; };
    c.onwheel = (e) => { e.preventDefault(); zoom = Math.max(0.15, Math.min(4, zoom * Math.exp(e.deltaY * 0.001))); };
    const tour = () => {
      if (!vivant || !c.isConnected || objet !== m) return;
      const w = boite.clientWidth, h = boite.clientHeight;
      rendu.setPixelRatio(Math.min(devicePixelRatio, 1.5)); rendu.setSize(w, h, false); camera.aspect = w / h;
      if (!glisse && performance.now() - repos > 3000 && !matchMedia('(prefers-reduced-motion: reduce)').matches) angle += 0.004;
      viser(f.boite, angle, haut, zoom); rendu.render(scene, camera); requestAnimationFrame(tour);
    };
    tour();
    return { f, arreter: () => { vivant = false; poser(null); } };
  }
  return { vignette, vignetteGroupe, vignetteMatiere, montrer };
}
