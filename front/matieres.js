// Materiaux : textures du jeu envoyees telles quelles a la carte graphique, ou couleurs simples.
import * as THREE from 'three';
import { deballer, nomDe, O } from './commun.js';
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
export function texture(chemin, enCouleur, q = qualite) {
  const cle = `${chemin}|${enCouleur}|${q}`;
  if (!textures.has(cle)) {
    const p = (async () => {
      let octets = /^\/Perso\//i.test(chemin) ? null : await demander(`t${q}|${chemin}`).catch((e) => { if (e.abandon) throw e; return null; }), t;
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
quandMatieres((l) => { let utile = false; for (const d of l) { descriptions.set(d.c, d); const r = attendus.get(d.c); if (r) { attendus.delete(d.c); for (const f of r) f(); } if (manquants.delete(d.c)) { for (const k of variantes.get(d.c) ?? []) texturees.delete(k); variantes.delete(d.c); texturees.delete(d.c); texturees.delete(`loin|${d.c}`); utile = true; } } if (utile) rappel(); });
const attendus = new Map(), variantes = new Map(); // variantes : materiau -> versions peintes deja affichees sans savoir ce qu'il est
/** Attend que ces materiaux soient decrits. */
export function assurer(chemins) { annoncer(chemins); return Promise.all(chemins.filter((c) => !descriptions.has(c)).map((c) => new Promise((r) => { if (!attendus.has(c)) attendus.set(c, []); attendus.get(c).push(r); }))); }
const nu = (chemin) => { const i = chemin.indexOf('#'); return i < 0 ? chemin : chemin.slice(0, i); };
export const inconnu = (chemin) => !!chemin && !descriptions.has(nu(chemin));
export const decrite = (chemin) => descriptions.get(nu(chemin));

/** Part d'une image posee par-dessus la premiere. Memes regles que Melanges.cs : a = base + masque + ce qui regarde le ciel, g = fixe + peinture des sommets. */
const dosage = (c, r, v, b, a, masque, n) => { const x = c.base + c.masque * masque + c.haut * Math.min(1, Math.max(0, c.pente * n + c.decalage)), g = c.fixe + c.poids[0] * r + c.poids[1] * v + c.poids[2] * b + c.poids[3] * a; return Math.min(1, Math.max(0, c.somme ? x + g : x * g)); };
/** La matiere portee par un objet dont la peinture est partout la meme (#F0A8) : une image qui recouvre tout prend la place de la premiere, une image invisible disparait. */
function peindre(d, code) {
  if (!d?.couches) return d;
  const t = [...code].map((x) => parseInt(x, 16) / 15), l = d.couches.map((c) => ({ ...c, fixe: c.fixe + c.poids.reduce((s, p, i) => s + p * t[i], 0), poids: [0, 0, 0, 0] })); let r = { ...d };
  for (let i = 0; i < l.length; i++) {
    const c = l[i]; if (c.masque || c.haut) continue;
    const k = dosage(c, 0, 0, 0, 0, 0, 0);
    if (k <= 0.01) l.splice(i--, 1);
    else if (k >= 0.985) { const f = c.coeur + c.bord > 0 ? 1 - 0.62 * c.coeur + 0.06 * c.bord : 1; r = { ...r, couleur: c.couleur, teinte: c.teinte.map((v) => v * f), delave: c.delave, echelle: c.echelle, monde: c.monde }; l.splice(0, i + 1); i = -1; }
  }
  return { ...r, couches: l.length ? l : undefined, masque: l.some((c) => c.masque) ? r.masque : '' };
}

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

/** Ajoute les autres images d'un materiau : mousse, salissure, seconde brique. Elles arrivent apres la premiere, sans recompiler. */
const origine = { v: new THREE.Vector3(), get value() { return this.v.set(O.x / 100, O.z / 100, O.y / 100); } }; // la scene est recentree ou l'on est : les images projetees, elles, ne bougent pas
function melanger(m, d, prendre, encore) {
  const l = d.couches ?? [], peinte = !!d.allee || l.some((c) => c.poids.some(Boolean)), V = () => [new THREE.Vector4(), new THREE.Vector4()];
  const u = { origine, deux: { value: null }, trois: { value: null }, dosages: { value: null }, poids: { value: V() }, dose: { value: V() }, regle: { value: V() }, teintes: { value: V() }, place: { value: V() }, suite: { value: new THREE.Vector4(0, d.echelleMasque ?? 1, d.monde ?? 0, d.serre ?? 0.57) } };
  m.userData.images = [];
  const masque = d.masque && !d.opacite ? prendre(d.masque, false).then((t) => { u.dosages.value = t; m.userData.images.push(t); return true; }).catch(() => false) : Promise.resolve(false);
  l.forEach(async (c, i) => {
    try {
      const [t, avec] = await Promise.all([prendre(c.couleur, true), masque]); if (!encore()) return; m.userData.images.push(t); (i ? u.trois : u.deux).value = t;
      u.poids.value[i].fromArray(c.poids); u.regle.value[i].set(c.pente, c.decalage, c.somme ? 1 : 0, 1); u.teintes.value[i].set(...c.teinte, c.delave); u.place.value[i].set(c.echelle, c.monde, c.coeur, c.bord); u.dose.value[i].set(c.fixe, c.base + (avec ? 0 : c.masque * 0.5), avec ? c.masque : 0, c.haut);
    } catch (e) { if (!e.abandon) console.warn(c.couleur, e.message); }
  });
  return {
    cle: `couches${d.allee ? `a${d.opacite ? 'o' : ''}` : ''}${peinte ? 'p' : ''}${d.masque && !d.opacite ? d.canalMasque : ''}${d.monde ? 'm' : ''}`,
    poser(s) {
      Object.assign(s.uniforms, u);
      s.vertexShader = s.vertexShader.replace('#include <common>', `#include <common>\nvarying vec3 vLieu; varying vec3 vFace; ${peinte ? 'attribute vec4 peinture; varying vec4 vPeinture;' : ''}`).replace('#include <project_vertex>', `#include <project_vertex>
        vec4 lieu = vec4( transformed, 1.0 ); vec3 face = objectNormal; mat4 pose = modelMatrix;
        #ifdef USE_INSTANCING
        pose = pose * instanceMatrix;
        #endif
        vLieu = ( pose * lieu ).xyz; vFace = mat3( pose ) * ( face / max( vec3( dot( pose[ 0 ].xyz, pose[ 0 ].xyz ), dot( pose[ 1 ].xyz, pose[ 1 ].xyz ), dot( pose[ 2 ].xyz, pose[ 2 ].xyz ) ), 1e-8 ) );${peinte ? '\nvPeinture = peinture;' : ''}`);
      s.fragmentShader = s.fragmentShader.replace('#include <map_pars_fragment>', `#include <map_pars_fragment>
        varying vec3 vLieu; varying vec3 vFace; ${peinte ? 'varying vec4 vPeinture;' : 'const vec4 vPeinture = vec4( 1.0 );'} uniform sampler2D deux, trois, dosages; uniform vec4 poids[ 2 ], dose[ 2 ], regle[ 2 ], teintes[ 2 ], place[ 2 ], suite; uniform vec3 origine;
        vec3 projeter( sampler2D t, vec3 n, float taille ) {
          vec3 p = -( vLieu + origine ) / taille, a = dFdx( vLieu ) / -taille, b = dFdy( vLieu ) / -taille, k = max( abs( n ) - suite.w, 0.0 ); k /= max( k.x + k.y + k.z, 1e-4 );
          return k.x * textureGrad( t, p.zy, a.zy, b.zy ).rgb + k.z * textureGrad( t, p.xy, a.xy, b.xy ).rgb + k.y * textureGrad( t, p.xz, a.xz, b.xz ).rgb;
        }
        vec3 couche( vec3 c, sampler2D t, int i, float m, vec3 n ) {
          float a = dose[ i ].y + dose[ i ].z * m + dose[ i ].w * clamp( regle[ i ].x * n.y + regle[ i ].y, 0.0, 1.0 ), g = dose[ i ].x + dot( poids[ i ], vPeinture ), k = regle[ i ].w * clamp( regle[ i ].z > 0.5 ? a + g : a * g, 0.0, 1.0 );
          vec3 v = place[ i ].y > 0.0 ? projeter( t, n, place[ i ].y ) : texture2D( t, vMapUv * place[ i ].x ).rgb; float face = abs( dot( n, normalize( cameraPosition - vLieu ) ) );
          v = max( mix( v, vec3( dot( v, vec3( 0.3, 0.59, 0.11 ) ) ), teintes[ i ].w ), 0.0 ) * teintes[ i ].rgb * max( 1.0 - place[ i ].z * face + place[ i ].w * pow( 1.0 - face, 6.0 ), 0.0 );
          return mix( c, min( v, 1.0 ), k );
        }`).replace('#include <color_fragment>', `vec3 versDehors = normalize( vFace );
        ${d.monde ? `diffuseColor.rgb = min( diffuse * max( projeter( map, versDehors, suite.z ), 0.0 ), 1.0 );` : ''}
        float part = ${d.masque && !d.opacite ? `texture2D( dosages, vMapUv * suite.y ).${d.canalMasque}` : '0.0'};
        ${l.length ? 'diffuseColor.rgb = couche( diffuseColor.rgb, deux, 0, part, versDehors );' : ''}${l.length > 1 ? ' diffuseColor.rgb = couche( diffuseColor.rgb, trois, 1, part, versDehors );' : ''}
        #include <color_fragment>`);
      if (d.allee) s.fragmentShader = s.fragmentShader.replace('#include <alphatest_fragment>', `${d.opacite ? 'diffuseColor.a = smoothstep( 0.08, 0.5, diffuseColor.a );' : ''} diffuseColor.a *= smoothstep( 0.0, 0.22, min( vMapUv.x, 1.0 - vMapUv.x ) ) * vPeinture.r;\n#include <alphatest_fragment>`); // chemin imprime dans le sol : il s'efface sur ses bords et a ses deux bouts
    },
  };
}

const texturees = new Map();
/** Materiau texture. Il s'affiche en couleur simple tant que ses images arrivent. */
export function texturee(chemin, q = qualite, prete, loin) {
  const teint = chemin.indexOf('#'); if (teint >= 0 && (loin || descriptions.has(nu(chemin)) && !decrite(chemin).couches)) return texturee(nu(chemin), q, prete, loin); // une seule image : rien a doser
  const cle = loin ? `loin|${chemin}` : q === qualite ? chemin : `${q}|${chemin}`;
  if (texturees.has(cle)) { prete?.(texturees.get(cle).attente ?? null); return texturees.get(cle); }
  const d = teint >= 0 ? peindre(decrite(chemin), chemin.slice(teint + 1)) : descriptions.get(chemin), base = teinte(nomDe(nu(chemin) || 'pierre'));
  const m = new THREE.MeshLambertMaterial({ color: base, side: THREE.DoubleSide, wireframe: filaire });
  texturees.set(cle, m);
  if (loin) { m.onBeforeCompile = eloigner; m.customProgramCacheKey = () => 'loin'; }
  if (!d) { if (chemin) { const c = nu(chemin); manquants.add(c); if (c !== chemin) { if (!variantes.has(c)) variantes.set(c, new Set()); variantes.get(c).add(cle); } } return m; }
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
    const fois = (d.echelle ?? 1).toFixed(4);
    // Le materiau du jeu repete son image, la delave et l'eclaircit.
    const c4 = d.cadre?.map((v) => v.toFixed(5));
    if (couleur && !d.motif && !d.gris && !d.iris && (d.echelle || d.delave || d.cadre || d.rond || d.teinte?.some((v) => v > 1))) retouches.push(['#include <map_fragment>', `${c4 ? `vec4 vue = textureGrad( map, vec2( ${c4[0]}, ${c4[1]} ) + clamp( fract( vMapUv ), 0.004, 0.996 ) * vec2( ${c4[2]}, ${c4[3]} ), dFdx( vMapUv ) * ${c4[2]}, dFdy( vMapUv ) * ${c4[3]} );` : `vec4 vue = texture2D( map, vMapUv * ${fois} );`} diffuseColor.a *= vue.a${d.rond ? ' * smoothstep( 0.5, 0.2, length( fract( vMapUv ) - 0.5 ) )' : ''}; diffuseColor.rgb = min( diffuseColor.rgb * max( mix( vue.rgb, vec3( dot( vue.rgb, vec3( 0.3, 0.59, 0.11 ) ) ), ${(d.delave ?? 0).toFixed(4)} ), 0.0 ), 1.0 );`]);
    if (masque) {
      m.alphaMap = masque;
      retouches.push(['#include <alphamap_fragment>', `diffuseColor.a *= ${d.inverse ? '1.0 - ' : ''}texture2D( alphaMap, vAlphaMapUv * ${fois} ).${d.canal};`]);
    }
    const mele = !loin && couleur && !d.motif && !d.gris && !d.iris && !d.cadre && (d.couches || d.monde || d.allee) ? melanger(m, d, prendre, () => texturees.get(cle) === m) : null;
    if (retouches.length || mele) {
      m.onBeforeCompile = (s) => { for (const [a, b] of retouches) s.fragmentShader = s.fragmentShader.replace(a, b); mele?.poser(s); if (loin) eloigner(s); };
      const cle = (loin ? 'loin' : '') + retouches.map((r) => r[1]).join() + (mele?.cle ?? ''); m.customProgramCacheKey = () => cle;
    }
    if (d.fond === 'masque' && d.opacite) m.alphaTest = Math.max(0.05, d.seuil);
    if (d.fond === 'decal' || d.fond === 'transparent') m.opacity = (d.opacite ? 1 : 0.5) * (d.force ?? 1);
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
export function menage(utiles, place = 900e6, autres = []) {
  let total = 0; for (const p of textures.values()) total += p.t?.poids || 0;
  if (total < place && texturees.size < 6000) return;
  for (const [k, m] of texturees) if (!utiles.has(m)) { m.dispose(); texturees.delete(k); }
  const vues = new Set(autres); for (const m of texturees.values()) { vues.add(m.map); vues.add(m.alphaMap); for (const t of m.userData.images ?? []) vues.add(t); }
  for (const [k, p] of textures) { if (total < place * 0.6) break; if (p.t && !vues.has(p.t)) { total -= p.t.poids; p.t.dispose(); textures.delete(k); } }
}
export const compte = () => [texturees.size, textures.size];
export function mettreEnFil(v) {
  filaire = v;
  for (const m of [neutre, verre, ...parNiveau.values(), ...texturees.values()]) m.wireframe = v;
}
