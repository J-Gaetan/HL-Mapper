// Apercu des effets magiques : de simples particules, a la bonne place et au bon moment. Les vrais effets du jeu ne se voient qu'en jeu.
import * as THREE from 'three';

const TEINTES = { fumee: [0x2a2a33, 0x55525f], bleu: [0x7fd6ff, 0xe8fbff], tourbillon: [0xc58bff, 0xffd98a], poussiere: [0xb9a98c, 0x8f8069], etincelles: [0xffc65c, 0xfff3c4], eclair: [0xcfe6ff, 0xffffff], vert: [0x5fd47a, 0xc9f7c8], rouge: [0xe2574c, 0xffb199], feu: [0xff7a2b, 0xffd25a], confettis: [0xff5d8f, 0x4fc3f7] };
const N = 70, MAX = 40;
const hasard = (i) => { const x = Math.sin(i * 127.1 + 311.7) * 43758.5453; return x - Math.floor(x); };

export function creerEtincelles(monde) {
  const geo = new THREE.BufferGeometry(), place = new Float32Array(N * MAX * 3), teinte = new Float32Array(N * MAX * 4), taille = new Float32Array(N * MAX);
  geo.setAttribute('position', new THREE.BufferAttribute(place, 3)); geo.setAttribute('teinte', new THREE.BufferAttribute(teinte, 4)); geo.setAttribute('taille', new THREE.BufferAttribute(taille, 1));
  const mat = new THREE.ShaderMaterial({
    transparent: true, depthWrite: false,
    vertexShader: '#include <common>\n#include <logdepthbuf_pars_vertex>\nattribute vec4 teinte;attribute float taille;varying vec4 v;void main(){v=teinte;vec4 p=modelViewMatrix*vec4(position,1.);gl_PointSize=min(400.,taille*900./max(.1,-p.z));gl_Position=projectionMatrix*p;\n#include <logdepthbuf_vertex>\n}',
    fragmentShader: '#include <common>\n#include <logdepthbuf_pars_fragment>\nvarying vec4 v;void main(){\n#include <logdepthbuf_fragment>\nfloat d=length(gl_PointCoord-.5)*2.;if(d>1.)discard;gl_FragColor=vec4(v.rgb,v.a*(1.-d*d));}',
  });
  const nuee = new THREE.Points(geo, mat); nuee.frustumCulled = false; nuee.raycast = () => {}; nuee.visible = false; nuee.renderOrder = 5; monde.add(nuee);
  const a = new THREE.Color(), b = new THREE.Color(), c = new THREE.Color();
  /** l : [{ genre, p: position de scene, age, duree, echelle, graine }] */
  function montrer(l) {
    let n = 0;
    for (const e of l.slice(0, MAX)) {
      const [x, y] = TEINTES[e.genre] ?? TEINTES.etincelles, brume = ['fumee', 'poussiere', 'vert', 'rouge'].includes(e.genre), t = e.age, s = e.echelle || 1, k = Math.min(1, t / Math.max(0.1, Math.min(e.duree, brume ? 2 : 3)));
      a.setHex(x); b.setHex(y);
      for (let i = 0; i < N; i++) {
        const h = (j) => hasard(i * 7 + j + (e.graine || 0) * 97), ang = h(1) * Math.PI * 2, haut = h(2), r = h(3);
        let px, py, pz, d = 0.05, o = 1 - k;
        if (brume) { const g = 1 - Math.exp(-3 * t); px = Math.cos(ang) * (0.25 + r * 0.8) * g; pz = Math.sin(ang) * (0.25 + r * 0.8) * g; py = haut * (e.genre === 'poussiere' ? 0.5 : 1.5) * g + t * 0.15; d = 0.16 + 0.24 * g * h(4); o = 0.5 * (1 - k) * (1 - k); }
        else if (e.genre === 'tourbillon' || e.genre === 'feu') { const w = ang + t * 5, q = (0.25 + r * 0.7) * (e.genre === 'feu' ? 0.5 : 1); px = Math.cos(w) * q; pz = Math.sin(w) * q; py = ((haut + t * 0.6) % 1) * 1.8; o = Math.min(1, 4 * k, 3 * (1 - k)); d = 0.05 + 0.05 * h(4); }
        else if (e.genre === 'eclair') { py = haut * 5; px = Math.sin(py * 3 + Math.floor(t * 14)) * 0.14; pz = Math.cos(py * 4 + Math.floor(t * 14)) * 0.14; o = t < 0.45 ? 1 : 0; d = 0.1; }
        else { const v = 1.2 + r * 2.4, g = e.genre === 'bleu' ? 0.4 : 3; px = Math.cos(ang) * v * (1 - haut * 0.8) * t; pz = Math.sin(ang) * v * (1 - haut * 0.8) * t; py = 0.3 + haut * v * 1.6 * t - g * t * t; d = 0.05 + 0.04 * h(4); }
        const j = n++; place.set([e.p.x + px * s, e.p.y + py * s, e.p.z + pz * s], j * 3);
        if (e.genre === 'confettis') c.setHSL(h(5), 0.8, 0.6); else c.copy(a).lerp(b, h(5));
        teinte.set([c.r, c.g, c.b, o], j * 4); taille[j] = d * s;
      }
    }
    nuee.visible = n > 0; geo.setDrawRange(0, n);
    for (const q of Object.values(geo.attributes)) q.needsUpdate = true;
  }
  return { montrer, vider: () => montrer([]), get nombre() { return nuee.visible ? geo.drawRange.count / N : 0; } };
}
