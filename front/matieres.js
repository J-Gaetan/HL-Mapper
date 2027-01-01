// Materiaux : textures du jeu envoyees telles quelles a la carte graphique, ou couleurs simples.
import * as THREE from 'three';
import { deballer, nomDe } from './commun.js';
import { annoncer, demander, insister, quandMatieres } from './flux.js';

const TEINTES = [[/^(?!.*(stone|cobble|floor|rock|brick|wall_|ground|dirt|mud|blend|flake|wood|moss)).*(river|lake|ocean|waterfall|_water|water_)/i, 0x456470], [/leaf|leaves|foliage|ivy|grass|moss|bush|fern|tree|hedge|plant|pine/i, 0x7d9457], [/bark|branch|trunk|wood|plank|beam|timber|door|crate|barrel/i, 0x9b7a55],
  [/roof|slate|shingle|tile/i, 0x66737f], [/glass|window|water|ice/i, 0x8fb4bd], [/metal|iron|brass|gold|copper|steel/i, 0x7c7a74], [/cloth|fabric|banner|curtain|carpet|rug/i, 0x9c5f57],
  [/snow/i, 0xe9eef0], [/dirt|mud|ground|sand|soil|terrain/i, 0x9a8a6c], [/stone|rock|brick|cliff|cobble|plaster|wall/i, 0xb3ab9c]];
const SOURDES = [0xb9b09f, 0xa79f90, 0xc2b8a3, 0x9f9a8d, 0xaea595, 0xb0a68f];
export function teinte(nom) {
  for (const [motif, c] of TEINTES) if (motif.test(nom)) return new THREE.Color(c);
  let h = 0; for (const c of nom) h = (h * 31 + c.charCodeAt(0)) | 0;
  return new THREE.Color(SOURDES[Math.abs(h) % SOURDES.length]);
}

export const neutre = new THREE.MeshLambertMaterial({ vertexColors: true, side: THREE.DoubleSide });
export const vide = new THREE.MeshBasicMaterial({ visible: false });
export const aide = new THREE.MeshBasicMaterial({ color: 0x7a5a86, transparent: true, opacity: 0.4, side: THREE.DoubleSide, depthWrite: false });
export const verre = new THREE.MeshLambertMaterial({ color: 0x8fb4bd, transparent: true, opacity: 0.45, side: THREE.DoubleSide, depthWrite: false });
export const collisionSimple = new THREE.MeshLambertMaterial({ color: 0xe0862a, transparent: true, opacity: 0.5, side: THREE.DoubleSide, polygonOffset: true, polygonOffsetFactor: -1, polygonOffsetUnits: -1 });
export const collisionPrecise = new THREE.MeshLambertMaterial({ color: 0xc2452d, transparent: true, opacity: 0.4, side: THREE.DoubleSide, polygonOffset: true, polygonOffsetFactor: -1, polygonOffsetUnits: -1 });
const NIVEAUX = [0x5b8e7d, 0xc98b4a, 0x7c6fa8, 0xb5594f, 0x4f86a8, 0x9aa24f, 0xa8688f, 0x6b7f5a, 0xd0a94a, 0x5f6fa0, 0x8c6a4f, 0x4fa39a];
const parNiveau = new Map();
export function couleurNiveau(chemin) {
  let h = 7; for (const c of chemin) h = (h * 31 + c.charCodeAt(0)) | 0;
  return NIVEAUX[Math.abs(h) % NIVEAUX.length];
}
export function matiereNiveau(chemin) {
  const c = couleurNiveau(chemin);
  if (!parNiveau.has(c)) parNiveau.set(c, new THREE.MeshLambertMaterial({ color: c, side: THREE.DoubleSide, wireframe: filaire }));
  return parNiveau.get(c);
}

let rendu, qualite = 512, filaire = false;
const formats = {}; // format du jeu -> constante three, si la carte graphique l'accepte
export function preparer(r) {
  rendu = r;
  const a = (n) => r.extensions.has(n);
  if (a('WEBGL_compressed_texture_s3tc') && a('WEBGL_compressed_texture_s3tc_srgb')) Object.assign(formats, { dxt1: THREE.RGB_S3TC_DXT1_Format, dxt3: THREE.RGBA_S3TC_DXT3_Format, dxt5: THREE.RGBA_S3TC_DXT5_Format });
  if (a('EXT_texture_compression_rgtc')) formats.bc4 = THREE.RED_RGTC1_Format;
  if (a('EXT_texture_compression_bptc')) formats.bc7 = THREE.RGBA_BPTC_Format;
}
export const formatsConnus = () => Object.keys(formats);

const textures = new Map(); // "chemin|couleur" -> promesse de texture
function texture(chemin, enCouleur, q = qualite) {
  const cle = `${chemin}|${enCouleur}|${q}`;
  if (!textures.has(cle)) {
    const p = (async () => {
      let octets = await demander(`t${q}|${chemin}`).catch((e) => { if (e.abandon) throw e; return null; }), t;
      if (octets) {
        const [j, debut] = deballer(octets);
        if (formats[j.format] === undefined) octets = null;
        else {
          let o = debut;
          const mips = j.niveaux.map(([width, height, n]) => { const data = new Uint8Array(octets, o, n); o += n; return { width, height, data }; });
          t = new THREE.CompressedTexture(mips, mips[0].width, mips[0].height, formats[j.format], THREE.UnsignedByteType);
          t.minFilter = mips.length > 1 ? THREE.LinearMipmapLinearFilter : THREE.LinearFilter; t.magFilter = THREE.LinearFilter;
        }
      }
      if (!octets) {
        octets = await demander(`w${q}|${chemin}`);
        const image = await createImageBitmap(new Blob([octets], { type: 'image/webp' }), { premultiplyAlpha: 'none', colorSpaceConversion: 'none' });
        t = new THREE.Texture(image); t.flipY = false; t.generateMipmaps = true; t.minFilter = THREE.LinearMipmapLinearFilter;
      }
      t.wrapS = t.wrapT = THREE.RepeatWrapping; t.anisotropy = Math.min(4, rendu.capabilities.getMaxAnisotropy());
      if (enCouleur) t.colorSpace = THREE.SRGBColorSpace;
      t.poids = octets.byteLength; t.needsUpdate = true;
      return t;
    })();
    p.then((t) => { p.t = t; }, (e) => { if (e.abandon) textures.delete(cle); });
    textures.set(cle, p);
  }
  return textures.get(cle);
}

export const descriptions = new Map(); // chemin -> ce que le serveur sait du materiau
const manquants = new Set(); let rappel = () => {};
/** Previent quand un materiau deja demande a l'affichage est enfin decrit. */
export const quandDecrit = (f) => { rappel = f; };
quandMatieres((l) => { let utile = false; for (const d of l) { descriptions.set(d.c, d); const r = attendus.get(d.c); if (r) { attendus.delete(d.c); for (const f of r) f(); } if (manquants.delete(d.c)) { texturees.delete(d.c); texturees.delete(`loin|${d.c}`); utile = true; } } if (utile) rappel(); });
const attendus = new Map();
/** Attend que ces materiaux soient decrits. */
export function assurer(chemins) { annoncer(chemins); return Promise.all(chemins.filter((c) => !descriptions.has(c)).map((c) => new Promise((r) => { if (!attendus.has(c)) attendus.set(c, []); attendus.get(c).push(r); }))); }
export const inconnu = (chemin) => !!chemin && !descriptions.has(chemin);

// La carte lointaine s'efface la ou le detail est charge : des trous ronds, et un leger recul pour ne jamais passer devant lui.
export const TROUS = 24;
const trous = { value: Array.from({ length: TROUS }, () => new THREE.Vector3()) }, nbTrous = { value: 0 };
export function percer(l) { l.forEach((v, i) => trous.value[i].copy(v)); nbTrous.value = l.length; }
function eloigner(s) {
  s.uniforms.trous = trous; s.uniforms.nbTrous = nbTrous;
  s.vertexShader = s.vertexShader.replace('#include <common>', '#include <common>\nvarying vec2 vSol;').replace('#include <project_vertex>', '#include <project_vertex>\nvec4 auSol = vec4( transformed, 1.0 );\n#ifdef USE_INSTANCING\nauSol = instanceMatrix * auSol;\n#endif\nvSol = ( modelMatrix * auSol ).xz;');
  s.fragmentShader = s.fragmentShader.replace('#include <common>', `#include <common>\nvarying vec2 vSol; uniform vec3 trous[ ${TROUS} ]; uniform int nbTrous;`).replace('#include <logdepthbuf_fragment>', `#include <logdepthbuf_fragment>\nfor ( int i = 0; i < ${TROUS}; i ++ ) { if ( i >= nbTrous ) break; if ( distance( vSol, trous[ i ].xy ) < trous[ i ].z ) discard; }\n#ifdef USE_LOGDEPTHBUF\ngl_FragDepth += 0.0006;\n#endif`);
}
export const lointaine = (chemin) => texturee(chemin, 256, undefined, true);

const texturees = new Map();
/** Materiau texture. Il s'affiche en couleur simple tant que ses images arrivent. */
export function texturee(chemin, q = qualite, prete, loin) {
  const cle = loin ? `loin|${chemin}` : q === qualite ? chemin : `${q}|${chemin}`;
  if (texturees.has(cle)) { prete?.(texturees.get(cle).attente ?? null); return texturees.get(cle); }
  const d = descriptions.get(chemin), base = teinte(nomDe(chemin || 'pierre'));
  const m = new THREE.MeshLambertMaterial({ color: base, side: THREE.DoubleSide, wireframe: filaire });
  texturees.set(cle, m);
  if (loin) { m.onBeforeCompile = eloigner; m.customProgramCacheKey = () => 'loin'; }
  if (!d) { if (chemin) manquants.add(chemin); return m; }
  if (d.fond === 'decal') { m.transparent = true; m.depthWrite = false; m.polygonOffset = true; m.polygonOffsetFactor = -4; m.polygonOffsetUnits = -4; m.opacity = 0; }
  else if (d.fond === 'transparent') { m.transparent = true; m.depthWrite = false; m.opacity = 0.5; }
  if (d.fond === 'rien') { m.visible = false; return m; }
  if (!d.couleur && !d.opacite) { if (d.teinte) m.color.setRGB(...d.teinte); return m; }
  m.attente = (async () => {
    const separee = d.opacite && (d.opacite !== d.couleur || d.canal !== 'a');
    const prendre = (c, enCouleur) => (loin ? insister(() => texture(c, enCouleur, q)) : texture(c, enCouleur, q));
    const [couleur, masque] = await Promise.all([d.couleur ? prendre(d.couleur, !d.motif) : null, separee ? prendre(d.opacite, false) : null]);
    if (texturees.get(cle) !== m) return;
    m.map = couleur;
    const retouches = [];
    if (d.motif) { // plan de coloriage : fond, puis une couleur par canal
      const c = (i) => `vec3( ${d.motif.slice(i * 3, i * 3 + 3).map((v) => v.toFixed(4)).join(', ')} )`;
      retouches.push(['#include <map_fragment>', `vec3 plan = texture2D( map, vMapUv ).rgb; diffuseColor.rgb *= mix( mix( mix( ${c(0)}, ${c(1)}, plan.r ), ${c(2)}, plan.g ), ${c(3)}, plan.b );`]);
    }
    if (d.gris) retouches.push(['#include <map_fragment>', 'diffuseColor.rgb *= texture2D( map, vMapUv ).r * 2.0;']); // relief du tissu seulement, sur la couleur de l'etoffe
    if (d.iris) retouches.push(['#include <map_fragment>', `#include <map_fragment>\n float rIris = length( vMapUv - 0.5 ); diffuseColor.rgb = mix( vec3( ${d.iris.map((v) => Math.min(1, v * 2.2).toFixed(3)).join(', ')} ), diffuseColor.rgb, smoothstep( 0.13, 0.15, rIris ) ); diffuseColor.rgb *= smoothstep( 0.045, 0.06, rIris );`]); // le jeu dessine l'iris par calcul
    if (d.teinte) m.color.setRGB(...d.teinte); else if (couleur) m.color.set(0xffffff);
    if (masque) {
      m.alphaMap = masque;
      retouches.push(['#include <alphamap_fragment>', `diffuseColor.a *= ${d.inverse ? '1.0 - ' : ''}texture2D( alphaMap, vAlphaMapUv ).${d.canal};`]);
    }
    if (retouches.length) {
      m.onBeforeCompile = (s) => { for (const [a, b] of retouches) s.fragmentShader = s.fragmentShader.replace(a, b); if (loin) eloigner(s); };
      const cle = (loin ? 'loin' : '') + retouches.map((r) => r[1]).join(); m.customProgramCacheKey = () => cle;
    }
    if (d.fond === 'masque' && d.opacite) m.alphaTest = Math.max(0.05, d.seuil);
    if (d.fond === 'decal' || d.fond === 'transparent') m.opacity = d.opacite ? 1 : 0.5;
    m.needsUpdate = true;
  })().catch((e) => { if (e.abandon) texturees.delete(cle); else console.warn(chemin, e.message); });
  prete?.(m.attente);
  return m;
}
export function changerQualite(q) {
  if (q === qualite) return;
  qualite = q;
  oublierTextures();
}
export function oublierTextures() {
  for (const p of textures.values()) p.then((t) => t.dispose(), () => {});
  for (const m of texturees.values()) m.dispose();
  textures.clear(); texturees.clear();
}
/** Libere ce que rien n'affiche, le plus ancien d'abord, des que les textures depassent la place prevue. */
export function menage(utiles, place = 900e6) {
  let total = 0; for (const p of textures.values()) total += p.t?.poids || 0;
  if (total < place && texturees.size < 6000) return;
  for (const [k, m] of texturees) if (!utiles.has(m)) { m.dispose(); texturees.delete(k); }
  const vues = new Set(); for (const m of texturees.values()) { vues.add(m.map); vues.add(m.alphaMap); }
  for (const [k, p] of textures) { if (total < place * 0.6) break; if (p.t && !vues.has(p.t)) { total -= p.t.poids; p.t.dispose(); textures.delete(k); } }
}
export const compte = () => [texturees.size, textures.size];
export function mettreEnFil(v) {
  filaire = v;
  for (const m of [neutre, verre, ...parNiveau.values(), ...texturees.values()]) m.wireframe = v;
}
