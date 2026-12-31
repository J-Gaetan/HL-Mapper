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
  // ---- ligne de temps : des points, et un mouvement fluide entre eux

  const COURBES = {
    droit: (u) => u,
    accelere: (u) => u * u * u,
    freine: (u) => 1 - Math.pow(1 - u, 3),
    ressort: (u) => 1 + 2.7 * Math.pow(u - 1, 3) + 1.7 * Math.pow(u - 1, 2),
    rebond: (u) => { const n = 7.5625, d = 2.75; if (u < 1 / d) return n * u * u; if (u < 2 / d) return n * (u -= 1.5 / d) * u + 0.75; if (u < 2.5 / d) return n * (u -= 2.25 / d) * u + 0.9375; return n * (u -= 2.625 / d) * u + 0.984375; },
    net: (u) => (u < 1 ? 0 : 1),
  };
  /** Pente d'une valeur a un point : nulle a un sommet, douce ailleurs, pour ne jamais depasser les points poses. */
  function pente(a, b, c, h0, h1) {
    const d0 = (b - a) / h0, d1 = (c - b) / h1;
    if (d0 * d1 <= 0) return 0;
    const w0 = 2 * h1 + h0, w1 = h1 + 2 * h0;
    return (w0 + w1) / (w0 / d0 + w1 / d1);
  }
  /**
   * Prepare la piste d'un objet. de, vers : { p: pose, v: taille de 0 a 1 }.
   * l : { debut, fin, c, points: [{ t, p, v, c }] } ; c est la courbe suivie apres un point.
   */
  function piste(de, vers, l) {
    // Cache au bout, l'objet n'a pas de place a lui : il prend celle du point voisin.
    if (!de.v) de = { p: l.points?.[0]?.p || (vers.v ? vers.p : de.p), v: 0 };
    if (!vers.v) vers = { p: l.points?.[l.points.length - 1]?.p || de.p, v: 0 };
    const pts = [{ t: l.debut, p: de.p, v: de.v, c: l.c || "fluide" }, ...(l.points || []).map((x) => ({ t: x.t, p: x.p, v: x.v ?? 1, c: x.c || "fluide" })), { t: Math.max(l.fin, l.debut), p: vers.p, v: vers.v, c: "fluide" }];
    const val = pts.map((x) => [...x.p, x.v]);
    for (let i = 1; i < val.length; i++) if ([3, 4, 5, 6].reduce((s, k) => s + val[i][k] * val[i - 1][k], 0) < 0) for (const k of [3, 4, 5, 6]) val[i][k] = -val[i][k]; // le tour le plus court
    const pentes = val.map((v, i) => v.map((x, k) => {
      if (!i || i === val.length - 1 || pts[i - 1].c !== "fluide" || pts[i].c !== "fluide") return 0;
      const h0 = pts[i].t - pts[i - 1].t, h1 = pts[i + 1].t - pts[i].t;
      return h0 > 1e-4 && h1 > 1e-4 ? pente(val[i - 1][k], x, val[i + 1][k], h0, h1) : 0;
    }));
    return { pts, val, pentes };
  }
  /** Pose et taille d'une piste a l'instant t, en secondes. */
  function surPiste({ pts, val, pentes }, t) {
    const n = pts.length - 1, rendre = (v) => ({ pose: [...v.slice(0, 3), ...norme(v.slice(3, 7)), ...v.slice(7, 10)], taille: borner(v[10]) });
    if (t <= pts[0].t && t < pts[1].t) return rendre(val[0]);
    if (t >= pts[n].t) return rendre(val[n]);
    let i = 0;
    while (i < n - 1 && t >= pts[i + 1].t) i++;
    const h = pts[i + 1].t - pts[i].t, u = h > 0 ? borner((t - pts[i].t) / h) : 1, a = val[i], b = val[i + 1];
    if (pts[i].c === "fluide") {
      const u2 = u * u, u3 = u2 * u, ha = 2 * u3 - 3 * u2 + 1, hb = 1 - ha, ga = (u3 - 2 * u2 + u) * h, gb = (u3 - u2) * h;
      return rendre(a.map((x, k) => ha * x + hb * b[k] + ga * pentes[i][k] + gb * pentes[i + 1][k]));
    }
    const k = (COURBES[pts[i].c] || COURBES.droit)(u), v = mixer(a, b, k);
    v.splice(3, 4, ...pivoter(a.slice(3, 7), b.slice(3, 7), borner(k)));
    const r = rendre(v);
    if (k > 1) r.taille = Math.max(0, v[10]); // le ressort depasse un peu avant de se poser
    return r;
  }
  return { relatif, composer, etape, departs, rotator, depuisAngles, mixer, piste, surPiste, COURBES };
})();
if (typeof module !== "undefined" && module.exports) module.exports = Mouvement;
