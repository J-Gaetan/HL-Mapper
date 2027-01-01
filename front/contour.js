// Contour orange de la selection, visible aussi derriere un mur. Un masque blanc des objets choisis, puis son bord.
import * as THREE from 'three';

export function creerContour(rendu, camera) {
  const objets = new THREE.Scene(), ecran = new THREE.Scene(), plat = new THREE.Camera(), taille = new THREE.Vector2(), fond = new THREE.Color();
  const cible = new THREE.WebGLRenderTarget(4, 4, { depthBuffer: false });
  const blanc = new THREE.MeshBasicMaterial({ color: 0xffffff, side: THREE.DoubleSide, fog: false, toneMapped: false, depthTest: false, depthWrite: false });
  const u = { masque: { value: cible.texture }, pas: { value: new THREE.Vector2() }, couleur: { value: new THREE.Color(0xff9a2e) } };
  ecran.add(new THREE.Mesh(new THREE.PlaneGeometry(2, 2), new THREE.ShaderMaterial({
    uniforms: u, transparent: true, depthTest: false, depthWrite: false,
    vertexShader: 'varying vec2 vu; void main() { vu = uv; gl_Position = vec4( position.xy, 0.0, 1.0 ); }',
    fragmentShader: `varying vec2 vu; uniform sampler2D masque; uniform vec2 pas; uniform vec3 couleur;
      void main() {
        float ici = texture2D( masque, vu ).r, loin = 0.0, pres = 0.0;
        for ( int i = 0; i < 12; i ++ ) { float a = float( i ) * 0.5235988; vec2 d = vec2( cos( a ), sin( a ) ) * pas; loin = max( loin, texture2D( masque, vu + d * 2.2 ).r ); pres = max( pres, texture2D( masque, vu + d * 1.2 ).r ); }
        float bord = max( pres, loin * 0.55 ) * ( 1.0 - ici );
        gl_FragColor = vec4( couleur, max( bord, ici * 0.16 ) );
        if ( gl_FragColor.a < 0.01 ) discard;
        #include <colorspace_fragment>
      }` })));
  ecran.children[0].frustumCulled = false;
  return {
    objets, blanc,
    dessiner() {
      if (!objets.children.some((g) => g.children.length)) return;
      const r = rendu.getPixelRatio(), auto = rendu.autoClear, alpha = rendu.getClearAlpha(); rendu.getSize(taille).multiplyScalar(r).floor(); rendu.getClearColor(fond);
      if (cible.width !== taille.x || cible.height !== taille.y) cible.setSize(taille.x, taille.y);
      u.pas.value.set(r / taille.x, r / taille.y);
      rendu.setRenderTarget(cible); rendu.setClearColor(0x000000, 1); rendu.clear(); rendu.autoClear = false; rendu.render(objets, camera);
      rendu.setRenderTarget(null); rendu.setClearColor(fond, alpha); rendu.render(ecran, plat); rendu.autoClear = auto;
    },
  };
}
