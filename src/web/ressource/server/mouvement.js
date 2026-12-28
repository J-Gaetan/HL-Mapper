// Mouvement des scenes : le meme calcul sert a l'apercu de l'Atelier et au serveur Arcane MP.
// Une pose : [x, y, z, qx, qy, qz, qw, sx, sy, sz], en centimetres du jeu. visible : 0 ou 1.
const Mouvement = (() => {
  const mul = ([ax, ay, az, aw], [bx, by, bz, bw]) => [aw * bx + ax * bw + ay * bz - az * by, aw * by - ax * bz + ay * bw + az * bx, aw * bz + ax * by - ay * bx + az * bw, aw * bw - ax * bx - ay * by - az * bz];
  const inverse = ([x, y, z, w]) => [-x, -y, -z, w];
  const norme = (q) => { const n = Math.hypot(...q) || 1; return q.map((v) => v / n); };
  const tourner = (q, [x, y, z]) => { const r = mul(mul(q, [x, y, z, 0]), inverse(q)); return [r[0], r[1], r[2]]; };
  const mixer = (a, b, k) => a.map((v, i) => v + (b[i] - v) * k);
  function pivoter(a, b, k) {
    let c = a[0] * b[0] + a[1] * b[1] + a[2] * b[2] + a[3] * b[3];
    if (c < 0) { b = b.map((v) => -v); c = -c; }
    if (c > 0.9995) return norme(mixer(a, b, k));
    const o = Math.acos(c), s = Math.sin(o), u = Math.sin((1 - k) * o) / s, v = Math.sin(k * o) / s;
    return a.map((x, i) => x * u + b[i] * v);
  }
  const borner = (k) => Math.min(1, Math.max(0, k));
  const doux = (k) => { k = borner(k); return k * k * (3 - 2 * k); };
  const elan = (k) => { k = borner(k); return k < 0.5 ? 4 * k * k * k : 1 - Math.pow(-2 * k + 2, 3) / 2; };

  /** Place d'un morceau par rapport a la racine de son objet, et l'inverse. */
  function relatif(r, m) {
    const q = r.slice(3, 7), i = inverse(q), p = tourner(i, [m[0] - r[0], m[1] - r[1], m[2] - r[2]]);
    return [p[0] / r[7], p[1] / r[8], p[2] / r[9], ...mul(i, m.slice(3, 7)), m[7] / r[7], m[8] / r[8], m[9] / r[9]];
  }
  function composer(r, l) {
    const q = r.slice(3, 7), p = tourner(q, [l[0] * r[7], l[1] * r[8], l[2] * r[9]]);
    return [r[0] + p[0], r[1] + p[1], r[2] + p[2], ...norme(mul(q, l.slice(3, 7))), r[7] * l[7], r[8] * l[8], r[9] * l[9]];
  }

  /** Pose de la racine a l'avancement k (0 a 1). Renvoie { pose, taille } ; taille 0 : invisible. */
  function etape(a, va, b, vb, k, style, hauteur) {
    if (!va && !vb) return { pose: b, taille: 0 };
    if (style === "net") return k > 0 ? { pose: b, taille: vb } : { pose: a, taille: va };
    const leve = style === "soulever" || style === "tourbillon";
    if (va !== vb) {
      // Apparait ou disparait sur place, en montant ou descendant si l'etat souleve ses objets.
      const e = doux(vb ? k : 1 - k), pose = (vb ? b : a).slice();
      if (leve) pose[2] += hauteur * (1 - e);
      if (style === "tourbillon") { const [x, y, z, w] = tour((1 - e) * Math.PI * 2, pose); pose.splice(3, 4, x, y, z, w); }
      return { pose, taille: e };
    }
    if (style === "retrecir") return k < 0.5 ? { pose: a, taille: 1 - doux(k * 2) } : { pose: b, taille: doux(k * 2 - 1) };
    const e = leve ? elan((k - 0.15) / 0.7) : elan(k);
    const pose = [...mixer(a.slice(0, 3), b.slice(0, 3), e), ...pivoter(a.slice(3, 7), b.slice(3, 7), e), ...mixer(a.slice(7), b.slice(7), e)];
    if (leve) pose[2] += hauteur * doux(k / 0.25) * doux((1 - k) / 0.25);
    if (style === "tourbillon") { const [x, y, z, w] = tour(e * Math.PI * 2, pose); pose.splice(3, 4, x, y, z, w); }
    return { pose, taille: 1 };
  }
  const tour = (angle, pose) => norme(mul([0, 0, Math.sin(angle / 2), Math.cos(angle / 2)], pose.slice(3, 7)));

  /** Depart de chaque objet, en secondes : tous ensemble, ou l'un apres l'autre sur la duree d'etalement. */
  function departs(positions, etale, ordre) {
    const n = positions.length;
    if (!etale || n < 2) return positions.map(() => 0);
    const c = [0, 1].map((i) => positions.reduce((s, p) => s + p[i], 0) / n);
    const cle = {
      centre: (p) => Math.hypot(p[0] - c[0], p[1] - c[1]),
      bords: (p) => -Math.hypot(p[0] - c[0], p[1] - c[1]),
      rang: (() => { const large = [0, 1].map((i) => Math.max(...positions.map((p) => p[i])) - Math.min(...positions.map((p) => p[i]))), axe = large[0] >= large[1] ? 0 : 1; return (p) => p[axe]; })(),
      hasard: (p) => { const v = Math.sin(p[0] * 12.9898 + p[1] * 78.233) * 43758.5453; return v - Math.floor(v); },
    }[ordre] || (() => 0);
    const v = positions.map(cle), bas = Math.min(...v), haut = Math.max(...v);
    return v.map((x) => (haut - bas > 1e-6 ? ((x - bas) / (haut - bas)) * etale : 0));
  }

  /** Angles du jeu en degres, comme FRotator. */
  function rotator([x, y, z, w]) {
    const D = 180 / Math.PI, s = z * x - w * y, yaw = Math.atan2(2 * (w * z + x * y), 1 - 2 * (y * y + z * z)) * D;
    const n = (a) => ((a + 180) % 360 + 360) % 360 - 180;
    if (Math.abs(s) > 0.4999995) return { pitch: s < 0 ? -90 : 90, yaw, roll: n((s < 0 ? -yaw : yaw) - 2 * Math.atan2(x, w) * D) };
    return { pitch: Math.asin(2 * s) * D, yaw, roll: Math.atan2(-2 * (w * x + y * z), 1 - 2 * (x * x + y * y)) * D };
  }
  function depuisAngles({ pitch, yaw, roll }) {
    const [p, y, r] = [pitch, yaw, roll].map((a) => (a * Math.PI) / 360), [sp, cp, sy, cy, sr, cr] = [Math.sin(p), Math.cos(p), Math.sin(y), Math.cos(y), Math.sin(r), Math.cos(r)];
    return [cr * sp * sy - sr * cp * cy, -cr * sp * cy - sr * cp * sy, cr * cp * sy - sr * sp * cy, cr * cp * cy + sr * sp * sy];
  }
  return { relatif, composer, etape, departs, rotator, depuisAngles, mixer };
})();
if (typeof module !== "undefined" && module.exports) module.exports = Mouvement;
