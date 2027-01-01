// Le sol de la page : chaque morceau de terrain melange cinq aspects au plus (herbe, terre, eboulis...), doses par la peinture de ses sommets. Memes regles que l'application, voir Sol.cs et Nuanceurs.cs.
import * as THREE from 'three';
import { api, deballer, O } from './commun.js';
import { insister, demander } from './flux.js';
import { formatsConnus, texture } from './matieres.js';

const COTE = 1024, NIVEAUX = 11;
let table = null, actif = () => {}; // { images: [...], aspects: [{ image, tuile, loin, tuileLoin, raide }] }
const sols = { value: null }, aspects = []; // pour chaque aspect, trois vecteurs remplis quand ses images arrivent
const origine = { v: new THREE.Vector3(), get value() { return this.v.set(O.x / 100, O.z / 100, O.y / 100); } };
const demandees = new Set();

export async function preparerSol(reveiller) {
  actif = reveiller; if (!formatsConnus().includes('dxt1')) return; // sans ce format, le sol garde l'image peinte pour lui
  const t = await api('sol');
  const mips = Array.from({ length: NIVEAUX }, (_, i) => { const c = COTE >> i, n = Math.max(1, c / 4) ** 2 * 8; return { width: c, height: c, data: new Uint8Array(n * t.images) }; });
  const a = new THREE.CompressedArrayTexture(mips, COTE, COTE, t.images, THREE.RGB_S3TC_DXT1_Format, THREE.UnsignedByteType);
  a.wrapS = a.wrapT = THREE.RepeatWrapping; a.minFilter = THREE.LinearMipmapLinearFilter; a.magFilter = THREE.LinearFilter; a.anisotropy = 8; a.colorSpace = THREE.SRGBColorSpace; a.needsUpdate = true; sols.value = a;
  for (const x of t.aspects) aspects.push([new THREE.Vector4(x.image, x.tuile, x.loin, x.tuileLoin), new THREE.Vector4(0, 0, 0, 0), new THREE.Vector4(0, 0, 0, 0)]);
  table = t; for (const f of attente.splice(0)) f();
}
const attente = [];

function demanderImage(k) {
  if (demandees.has(k)) return; demandees.add(k);
  insister(() => demander(`s${k}|sol`)).then((octets) => {
    const [j, debut] = deballer(octets); let o = debut;
    j.niveaux.forEach(([, , n], i) => { sols.value.mipmaps[i].data.set(new Uint8Array(octets, o, n), n * k); o += n; });
    sols.value.addLayerUpdate(k); sols.value.needsUpdate = true;
    table.aspects.forEach((a, i) => { if (a.image === k) aspects[i][1].set(...j.moyenne, a.raide ? 2 : 1); if (a.loin === k) aspects[i][2].set(...j.moyenne, 1); });
    actif(300);
  }).catch((e) => console.warn('sol', k, e.message));
}

const matieres = new Map();
/** La matiere d'un morceau de terrain. peint : materiau de la copie lointaine au meme endroit, dont l'image donne la couleur d'ensemble. */
export function matiereSol(chemin, peint, couleur) {
  const cle = `${chemin}|${peint ?? ''}`; if (matieres.has(cle)) return matieres.get(cle);
  const numeros = chemin.split('|')[1].split(',').map(Number), cinq = Array.from({ length: 5 }, (_, i) => numeros[i] ?? numeros[0]), vide = () => new THREE.Vector4();
  const m = new THREE.MeshLambertMaterial({ color: 0xffffff, side: THREE.DoubleSide });
  const u = { sols, origine, grand: { value: null }, avecGrand: { value: 0 }, pose: { value: cinq.map(vide) }, pres: { value: cinq.map(vide) }, loin: { value: cinq.map(vide) } };
  const remplir = () => { cinq.forEach((a, i) => { [u.pose.value[i], u.pres.value[i], u.loin.value[i]] = aspects[a]; }); for (const a of numeros) { demanderImage(table.aspects[a].image); demanderImage(table.aspects[a].loin); } actif(200); };
  if (table) remplir(); else attente.push(remplir);
  m.userData.images = [];
  if (couleur) insister(() => texture(couleur, true, COTE)).then((t) => { u.grand.value = t; u.avecGrand.value = 1; m.userData.images = [t]; actif(300); }).catch(() => {});
  m.customProgramCacheKey = () => 'sol';
  m.onBeforeCompile = (s) => {
    Object.assign(s.uniforms, u);
    s.vertexShader = s.vertexShader.replace('#include <common>', '#include <common>\nattribute vec4 peinture; varying vec4 vPeinture; varying vec3 vLieu; varying vec3 vFace; varying vec2 vGrand;')
      .replace('#include <project_vertex>', '#include <project_vertex>\nvPeinture = peinture; vGrand = uv; vLieu = ( modelMatrix * vec4( transformed, 1.0 ) ).xyz; vFace = inverseTransformDirection( normalMatrix * objectNormal, viewMatrix );');
    s.fragmentShader = s.fragmentShader.replace('#include <common>', `#include <common>
      precision highp sampler2DArray;
      varying vec4 vPeinture; varying vec3 vLieu; varying vec3 vFace; varying vec2 vGrand; uniform sampler2DArray sols; uniform sampler2D grand; uniform float avecGrand; uniform vec3 origine; uniform vec4 pose[ 5 ], pres[ 5 ], loin[ 5 ];
      vec3 etaler( float image, float tuile, bool raide, vec3 p, vec3 n, vec3 dx, vec3 dy ) {
        p *= tuile; dx *= tuile; dy *= tuile;
        if ( ! raide ) return textureGrad( sols, vec3( p.xz, image ), dx.xz, dy.xz ).rgb;
        vec3 k = max( abs( n ) - 0.35, 0.0 ), s = vec3( 0.0 ); k /= max( k.x + k.y + k.z, 1e-4 );
        if ( k.x > 0.01 ) s += k.x * textureGrad( sols, vec3( p.zy, image ), dx.zy, dy.zy ).rgb;
        if ( k.z > 0.01 ) s += k.z * textureGrad( sols, vec3( p.xy, image ), dx.xy, dy.xy ).rgb;
        if ( k.y > 0.01 ) s += k.y * textureGrad( sols, vec3( p.xz, image ), dx.xz, dy.xz ).rgb;
        return s;
      }
      vec3 peindreSol() {
        vec3 p = vLieu + origine, n = normalize( vFace ), dx = dFdx( vLieu ), dy = dFdy( vLieu ); float d = distance( vLieu, cameraPosition ), part = smoothstep( 12.0, 70.0, d );
        vec3 ensemble = texture2D( grand, vGrand ).rgb, c = vec3( 0.0 ), m = vec3( 0.0 ); float somme = 0.0;
        for ( int i = 0; i < 5; i ++ ) {
          float w = i == 0 ? max( 1.0 - dot( vPeinture, vec4( 1.0 ) ), 0.0 ) : vPeinture[ i - 1 ]; if ( w < 0.012 || pres[ i ].w < 0.5 ) continue;
          bool raide = pres[ i ].w > 1.5; float l = loin[ i ].w < 0.5 ? 0.0 : part; vec3 t = vec3( 0.0 ), u = mix( pres[ i ].rgb, loin[ i ].rgb, l );
          if ( l < 0.99 ) t += ( 1.0 - l ) * etaler( pose[ i ].x, pose[ i ].y, raide, p, n, dx, dy );
          if ( l > 0.01 ) t += l * etaler( pose[ i ].z, pose[ i ].w, raide, p, n, dx, dy );
          float g = w * ( 0.35 + dot( t, vec3( 0.333 ) ) / max( dot( u, vec3( 0.333 ) ), 0.004 ) ); g *= g; c += g * t; m += g * u; somme += g;
        }
        if ( somme < 1e-6 ) return avecGrand > 0.5 ? ensemble : vec3( 0.19, 0.16, 0.10 );
        c /= somme; m /= somme; return avecGrand > 0.5 ? c * clamp( ensemble / max( m, vec3( 0.006 ) ), 0.3, 3.2 ) : c;
      }`).replace('#include <map_fragment>', 'diffuseColor.rgb = peindreSol();');
  };
  matieres.set(cle, m); return m;
}
/** Rend ce que rien n'affiche plus. */
export function menageSol(utiles) { for (const [k, m] of matieres) if (!utiles.has(m)) { m.dispose(); matieres.delete(k); } }
export const imagesDuSol = () => [...matieres.values()].flatMap((m) => m.userData.images);
export const matieresSol = () => matieres.values();
