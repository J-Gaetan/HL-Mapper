namespace HLExtracteur;

/// <summary>
/// Mouvement des scenes, a l'identique de mouvement.js, que la page et le serveur Arcane MP utilisent.
/// Une pose : [x, y, z, qx, qy, qz, qw, sx, sy, sz], en centimetres du jeu.
/// </summary>
public static class Mouvement
{
    private static double[] Mul(double[] a, double[] b, int i = 0, int j = 0)
    {
        var (ax, ay, az, aw) = (a[i], a[i + 1], a[i + 2], a[i + 3]); var (bx, by, bz, bw) = (b[j], b[j + 1], b[j + 2], b[j + 3]);
        return [aw * bx + ax * bw + ay * bz - az * by, aw * by - ax * bz + ay * bw + az * bx, aw * bz + ax * by - ay * bx + az * bw, aw * bw - ax * bx - ay * by - az * bz];
    }
    private static double[] Inverse(double[] q) => [-q[0], -q[1], -q[2], q[3]];
    private static double[] Norme(double[] q) { var n = Math.Sqrt(q.Sum(v => v * v)); if (n == 0) n = 1; return [.. q.Select(v => v / n)]; }
    private static double[] Tourner(double[] q, double x, double y, double z) { var r = Mul(Mul(q, [x, y, z, 0]), Inverse(q)); return [r[0], r[1], r[2]]; }
    public static double[] Mixer(double[] a, double[] b, double k) { var r = new double[a.Length]; for (var i = 0; i < r.Length; i++) r[i] = a[i] + (b[i] - a[i]) * k; return r; }
    private static double[] Pivoter(double[] a, double[] b, double k)
    {
        var c = a[0] * b[0] + a[1] * b[1] + a[2] * b[2] + a[3] * b[3];
        if (c < 0) { b = [.. b.Select(v => -v)]; c = -c; }
        if (c > .9995) return Norme(Mixer(a, b, k));
        var o = Math.Acos(c); var s = Math.Sin(o); var (u, w) = (Math.Sin((1 - k) * o) / s, Math.Sin(k * o) / s);
        return [a[0] * u + b[0] * w, a[1] * u + b[1] * w, a[2] * u + b[2] * w, a[3] * u + b[3] * w];
    }
    private static double Borner(double k) => Math.Min(1, Math.Max(0, k));
    private static double Doux(double k) { k = Borner(k); return k * k * (3 - 2 * k); }
    private static double Elan(double k) { k = Borner(k); return k < .5 ? 4 * k * k * k : 1 - Math.Pow(-2 * k + 2, 3) / 2; }

    /// <summary>Place d'un morceau par rapport a la racine de son objet.</summary>
    public static double[] Relatif(double[] r, double[] m)
    {
        var i = Inverse(r[3..7]); var p = Tourner(i, m[0] - r[0], m[1] - r[1], m[2] - r[2]); var q = Mul(i, m, 0, 3);
        return [p[0] / r[7], p[1] / r[8], p[2] / r[9], q[0], q[1], q[2], q[3], m[7] / r[7], m[8] / r[8], m[9] / r[9]];
    }
    public static double[] Composer(double[] r, double[] l)
    {
        var q = r[3..7]; var p = Tourner(q, l[0] * r[7], l[1] * r[8], l[2] * r[9]); var n = Norme(Mul(q, l, 0, 3));
        return [r[0] + p[0], r[1] + p[1], r[2] + p[2], n[0], n[1], n[2], n[3], r[7] * l[7], r[8] * l[8], r[9] * l[9]];
    }

    private static double[] Tour(double angle, double[] pose) => Norme(Mul([0, 0, Math.Sin(angle / 2), Math.Cos(angle / 2)], pose, 0, 3));

    /// <summary>Anciennes scenes, d'avant la ligne de temps : pose a l'avancement k.</summary>
    public static (double[] Pose, double Taille) Etape(double[] a, double va, double[] b, double vb, double k, string style, double hauteur)
    {
        if (va == 0 && vb == 0) return (b, 0);
        if (style == "net") return k > 0 ? (b, vb) : (a, va);
        var leve = style is "soulever" or "tourbillon";
        if (va != vb)
        {
            var d = Doux(vb != 0 ? k : 1 - k); double[] s = [.. vb != 0 ? b : a];
            if (leve) s[2] += hauteur * (1 - d);
            if (style == "tourbillon") Tour((1 - d) * Math.PI * 2, s).CopyTo(s, 3);
            return (s, d);
        }
        if (style == "retrecir") return k < .5 ? (a, 1 - Doux(k * 2)) : (b, Doux(k * 2 - 1));
        var e = leve ? Elan((k - .15) / .7) : Elan(k);
        double[] pose = [.. Mixer(a[..3], b[..3], e), .. Pivoter(a[3..7], b[3..7], e), .. Mixer(a[7..], b[7..], e)];
        if (leve) pose[2] += hauteur * Doux(k / .25) * Doux((1 - k) / .25);
        if (style == "tourbillon") Tour(e * Math.PI * 2, pose).CopyTo(pose, 3);
        return (pose, 1);
    }

    /// <summary>Depart de chaque objet, en secondes : tous ensemble, ou l'un apres l'autre sur la duree d'etalement.</summary>
    public static double[] Departs(IReadOnlyList<double[]> positions, double etale, string ordre)
    {
        var n = positions.Count;
        if (etale == 0 || n < 2) return new double[n];
        double[] c = [positions.Sum(p => p[0]) / n, positions.Sum(p => p[1]) / n];
        double Large(int i) => positions.Max(p => p[i]) - positions.Min(p => p[i]);
        var axe = Large(0) >= Large(1) ? 0 : 1;
        var v = positions.Select(p => ordre switch
        {
            "centre" => Hypot(p[0] - c[0], p[1] - c[1]), "bords" => -Hypot(p[0] - c[0], p[1] - c[1]), "rang" => p[axe],
            "hasard" => Math.Sin(p[0] * 12.9898 + p[1] * 78.233) * 43758.5453 is var x ? x - Math.Floor(x) : 0, _ => 0,
        }).ToArray();
        var (bas, haut) = (v.Min(), v.Max());
        return [.. v.Select(x => haut - bas > 1e-6 ? (x - bas) / (haut - bas) * etale : 0)];
    }
    public static double Hypot(params ReadOnlySpan<double> l) { double s = 0; foreach (var v in l) s += v * v; return Math.Sqrt(s); }

    // ---------------------------------------------------------------- ligne de temps

    public sealed class Cle { public double T, V = 1; public double[] P = []; public string C = "fluide"; public string? E; public Cle Copie() => new() { T = T, V = V, P = [.. P], C = C, E = E }; }
    public sealed class Bande
    {
        public double Debut, Fin; public string C = "fluide"; public List<Cle> Points = [];
        public Bande Copie() => new() { Debut = Debut, Fin = Fin, C = C, Points = [.. Points.Select(p => p.Copie())] };
    }
    public sealed class Parcours { public Cle[] Pts = []; public double[][] Val = [], Pentes = []; }

    private static double Avance(string c, double u)
    {
        switch (c)
        {
            case "accelere": return u * u * u;
            case "freine": return 1 - Math.Pow(1 - u, 3);
            case "ressort": return 1 + 2.7 * Math.Pow(u - 1, 3) + 1.7 * Math.Pow(u - 1, 2);
            case "net": return u < 1 ? 0 : 1;
            case "rebond":
                const double n = 7.5625, d = 2.75;
                if (u < 1 / d) return n * u * u;
                if (u < 2 / d) return n * (u -= 1.5 / d) * u + .75;
                if (u < 2.5 / d) return n * (u -= 2.25 / d) * u + .9375;
                return n * (u -= 2.625 / d) * u + .984375;
            default: return u;
        }
    }
    private static double Pente(double a, double b, double c, double h0, double h1)
    {
        var (d0, d1) = ((b - a) / h0, (c - b) / h1);
        if (d0 * d1 <= 0) return 0;
        var (w0, w1) = (2 * h1 + h0, h1 + 2 * h0);
        return (w0 + w1) / (w0 / d0 + w1 / d1);
    }

    /// <summary>Prepare la piste d'un objet, de sa pose au depart a celle d'arrivee, en passant par ses points.</summary>
    public static Parcours Piste(double[] de, double vde, double[] vers, double vvers, Bande l)
    {
        // Cache au bout, l'objet n'a pas de place a lui : il prend celle du point voisin.
        if (vde == 0) de = l.Points.Count > 0 ? l.Points[0].P : vvers != 0 ? vers : de;
        if (vvers == 0) vers = l.Points.Count > 0 ? l.Points[^1].P : de;
        Cle[] pts = [new() { T = l.Debut, P = de, V = vde, C = l.C }, .. l.Points.Select(x => new Cle { T = x.T, P = x.P, V = x.V, C = x.C }), new() { T = Math.Max(l.Fin, l.Debut), P = vers, V = vvers }];
        double[][] val = [.. pts.Select(x => (double[]) [.. x.P, x.V])];
        for (var i = 1; i < val.Length; i++) { double s = 0; for (var k = 3; k < 7; k++) s += val[i][k] * val[i - 1][k]; if (s < 0) for (var k = 3; k < 7; k++) val[i][k] = -val[i][k]; } // le tour le plus court
        var pentes = new double[val.Length][];
        for (var i = 0; i < val.Length; i++)
        {
            pentes[i] = new double[11];
            if (i == 0 || i == val.Length - 1 || pts[i - 1].C != "fluide" || pts[i].C != "fluide") continue;
            var (h0, h1) = (pts[i].T - pts[i - 1].T, pts[i + 1].T - pts[i].T); if (h0 <= 1e-4 || h1 <= 1e-4) continue;
            for (var k = 0; k < 11; k++) pentes[i][k] = Pente(val[i - 1][k], val[i][k], val[i + 1][k], h0, h1);
        }
        return new Parcours { Pts = pts, Val = val, Pentes = pentes };
    }

    /// <summary>Pose et taille d'une piste a l'instant t, en secondes.</summary>
    public static (double[] Pose, double Taille) SurPiste(Parcours l, double t)
    {
        var (pts, val) = (l.Pts, l.Val); var n = pts.Length - 1;
        static (double[], double) Rendre(double[] v) => ([v[0], v[1], v[2], .. Norme(v[3..7]), v[7], v[8], v[9]], Borner(v[10]));
        if (t <= pts[0].T && t < pts[1].T) return Rendre(val[0]);
        if (t >= pts[n].T) return Rendre(val[n]);
        var i = 0; while (i < n - 1 && t >= pts[i + 1].T) i++;
        var h = pts[i + 1].T - pts[i].T; var u = h > 0 ? Borner((t - pts[i].T) / h) : 1; var (a, b) = (val[i], val[i + 1]);
        if (pts[i].C == "fluide")
        {
            var u2 = u * u; var u3 = u2 * u; var ha = 2 * u3 - 3 * u2 + 1; var (hb, ga, gb) = (1 - ha, (u3 - 2 * u2 + u) * h, (u3 - u2) * h);
            var r = new double[11]; for (var k = 0; k < 11; k++) r[k] = ha * a[k] + hb * b[k] + ga * l.Pentes[i][k] + gb * l.Pentes[i + 1][k];
            return Rendre(r);
        }
        var q = Avance(pts[i].C, u); var v = Mixer(a, b, q); Pivoter(a[3..7], b[3..7], Borner(q)).CopyTo(v, 3);
        var (pose, taille) = Rendre(v);
        return (pose, q > 1 ? Math.Max(0, v[10]) : taille); // le ressort depasse un peu avant de se poser
    }
}
