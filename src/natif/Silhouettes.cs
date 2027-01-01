using System.Collections.Concurrent;
using System.Numerics;

namespace HLExtracteur.Natif;

/// <summary>Formes simples, faites ici, pour ce qui n'a pas de modele : une silhouette pour un personnage, une ampoule pour une lumiere. Memes formes et couleurs que la page.</summary>
public static class Silhouettes
{
    private const float Q = MathF.PI / 2;
    public static readonly HashSet<string> Connues = ["~personnage", "~ennemi", "~creature", "~lampe", "~projecteur", "~son", "~effet", "~texte", "~point", "~zone-boite", "~zone-boule", "~mur"];
    private sealed class Chantier
    {
        public readonly List<Sommet> S = []; public readonly List<uint> I = []; public readonly List<Partie> P = [];
        private int _debut; private uint _base;
        public void Point(Vector3 p, Vector3 n) { n = Vector3.Normalize(n); static uint B(float v) => (byte) (sbyte) Math.Clamp(MathF.Round(v * 127), -127, 127); S.Add(new Sommet { X = p.X, Y = p.Y, Z = p.Z, Normale = B(n.X) | B(n.Y) << 8 | B(n.Z) << 16 }); }
        public void Tri(uint a, uint b, uint c) { I.Add(_base + a); I.Add(_base + b); I.Add(_base + c); }
        public void Grille(int etages, int tours, Func<int, int, (Vector3 P, Vector3 N)> f)
        {
            for (var e = 0; e <= etages; e++) for (var k = 0; k <= tours; k++) { var (p, n) = f(e, k); Point(p, n); }
            for (uint e = 0; e < etages; e++) for (uint k = 0; k < tours; k++) { var d = e * ((uint) tours + 1) + k; var h = d + (uint) tours + 1; Tri(d, h, d + 1); Tri(d + 1, h, h + 1); }
        }
        /// <summary>Range la forme qui vient d'etre faite : sa couleur, sa place, ses angles, sa taille.</summary>
        public void Finir(string couleur, Vector3 place = default, Vector3 tourne = default, Vector3? taille = null)
        {
            var t = taille ?? Vector3.One; var m = Matrix4x4.CreateScale(t) * Matrix4x4.CreateRotationZ(tourne.Z) * Matrix4x4.CreateRotationY(tourne.Y) * Matrix4x4.CreateRotationX(tourne.X) * Matrix4x4.CreateTranslation(place); Matrix4x4.Invert(m, out var inv);
            for (var i = (int) _base; i < S.Count; i++)
            {
                var s = S[i]; var p = Vector3.Transform(new Vector3(s.X, s.Y, s.Z), m); var n = Vector3.TransformNormal(new Vector3((sbyte) s.Normale, (sbyte) (s.Normale >> 8), (sbyte) (s.Normale >> 16)), Matrix4x4.Transpose(inv)); S.RemoveAt(i); var nb = S.Count; Point(p, n); var x = S[nb]; S.RemoveAt(nb); S.Insert(i, x);
            }
            P.Add(new Partie(_debut, I.Count - _debut, couleur, P.Count)); _debut = I.Count; _base = (uint) S.Count;
        }
        public Chantier Cylindre(float haut, float bas, float h, int tours, bool ouvert = false)
        {
            var pente = (bas - haut) / h;
            Grille(1, tours, (e, k) => { var a = k * MathF.Tau / tours; var r = e == 0 ? bas : haut; var d = new Vector3(MathF.Cos(a), 0, MathF.Sin(a)); return (d * r + new Vector3(0, e == 0 ? -h / 2 : h / 2, 0), d + new Vector3(0, pente, 0)); });
            if (!ouvert) foreach (var (r, y) in new[] { (haut, h / 2), (bas, -h / 2) }) if (r > 0) { var c = (uint) S.Count - _base; Point(new(0, y, 0), new(0, y, 0)); for (var k = 0; k <= tours; k++) { var a = k * MathF.Tau / tours; Point(new(MathF.Cos(a) * r, y, MathF.Sin(a) * r), new(0, y, 0)); } for (uint k = 0; k < tours; k++) Tri(c, c + 1 + k, c + 2 + k); }
            return this;
        }
        public Chantier Cone(float r, float h, int tours) => Cylindre(0, r, h, tours);
        public Chantier Sphere(float r, int tours, int etages) { Grille(etages, tours, (e, k) => { var (a, b) = (e * MathF.PI / etages - Q, k * MathF.Tau / tours); var n = new Vector3(MathF.Cos(a) * MathF.Cos(b), MathF.Sin(a), MathF.Cos(a) * MathF.Sin(b)); return (n * r, n); }); return this; }
        public Chantier Tore(float r, float epais, int cotes, int tours, float arc = MathF.Tau) { Grille(tours, cotes, (e, k) => { var (a, b) = (e * arc / tours, k * MathF.Tau / cotes); var c = new Vector3(MathF.Cos(a), MathF.Sin(a), 0); var n = c * MathF.Cos(b) + new Vector3(0, 0, MathF.Sin(b)); return (c * r + n * epais, n); }); return this; }
        public Chantier Boite(float x, float y, float z)
        {
            var d = new Vector3(x, y, z) / 2;
            foreach (var n in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ })
            { var u = MathF.Abs(n.Y) > .5f ? Vector3.UnitX : Vector3.UnitY; var v = Vector3.Cross(n, u); var c = (uint) S.Count - _base; foreach (var (a, b) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }) Point((n + u * a + v * b) * d, n); Tri(c, c + 1, c + 2); Tri(c, c + 2, c + 3); }
            return this;
        }
        public Chantier Octaedre(float r)
        {
            foreach (var x in new[] { -1, 1 }) foreach (var y in new[] { -1, 1 }) foreach (var z in new[] { -1, 1 }) { var c = (uint) S.Count - _base; var n = new Vector3(x, y, z); Point(new(x * r, 0, 0), n); Point(new(0, y * r, 0), n); Point(new(0, 0, z * r), n); Tri(c, c + 1, c + 2); }
            return this;
        }
        public void Fleche(string c, float x) { Cone(.13f, .34f, 4); Finir(c, new(x, .03f, 0), new(0, 0, -Q), new(1, 1, .25f)); }
    }

    private static void Homme(Chantier c, string corps, string clair)
    {
        c.Cylindre(.17f, .31f, 1.32f, 18); c.Finir(corps, new(0, .66f, 0)); c.Sphere(.21f, 18, 12); c.Finir(corps, new(0, 1.3f, 0), default, new(.85f, .7f, 1.05f)); c.Sphere(.125f, 18, 14); c.Finir(clair, new(0, 1.6f, 0));
        c.Cone(.035f, .1f, 8); c.Finir(clair, new(.14f, 1.59f, 0), new(0, 0, -Q)); c.Fleche(clair, .52f);
    }
    private static void Construire(Chantier c, string forme)
    {
        switch (forme)
        {
            case "~personnage": Homme(c, "#2f8f6b", "#d9efe4"); break;
            case "~ennemi": Homme(c, "#a63d2f", "#f6d9d2"); break;
            case "~creature": c.Sphere(.3f, 18, 12); c.Finir("#8a6a34", new(0, .42f, 0), default, new(1.4f, .8f, .8f)); c.Sphere(.17f, 16, 12); c.Finir("#b08d50", new(.46f, .66f, 0)); c.Fleche("#f0e2c5", .8f); break;
            case "~lampe": c.Sphere(.1f, 18, 14); c.Finir("!ffe19a"); foreach (var d in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ }) foreach (var s in new[] { 1, -1 }) { c.Boite(.02f + d.X * .1f, .02f + d.Y * .1f, .02f + d.Z * .1f); c.Finir("!e0a526", d * s * .2f); } break;
            case "~projecteur": c.Cylindre(.17f, .07f, .3f, 20, true); c.Finir("#e0a526", new(.05f, 0, 0), new(0, 0, -Q)); c.Sphere(.08f, 14, 10); c.Finir("!ffe19a", new(.05f, 0, 0)); c.Cone(.03f, .16f, 8); c.Finir("#e0a526", new(.34f, 0, 0), new(0, 0, -Q)); break;
            case "~son": c.Boite(.1f, .14f, .14f); c.Finir("#3f7fb5", new(-.1f, 0, 0)); c.Cylindre(.16f, .06f, .14f, 16); c.Finir("#3f7fb5", new(.01f, 0, 0), new(0, 0, -Q)); foreach (var r in new[] { .16f, .24f }) { c.Tore(r, .012f, 6, 14, MathF.PI * .7f); c.Finir("!9cc5e5", new(.08f, 0, 0), new(0, 0, -MathF.PI * .35f)); } break;
            case "~effet": c.Octaedre(.14f); c.Finir("#9a5fb0"); c.Tore(.22f, .012f, 6, 28); c.Finir("!d3b1df", default, new(Q, 0, 0)); c.Tore(.22f, .012f, 6, 28); c.Finir("!d3b1df", default, new(0, .6f, 0)); break;
            case "~texte": c.Boite(.03f, .3f, .9f); c.Finir("!fbfaf6"); c.Boite(.035f, .03f, .6f); c.Finir("#22302c", new(0, .05f, 0)); c.Boite(.035f, .03f, .42f); c.Finir("#22302c", new(0, -.05f, 0)); break;
            case "~point": c.Sphere(.14f, 18, 12); c.Finir("#66737f", new(0, .62f, 0)); c.Cone(.1f, .5f, 16); c.Finir("#66737f", new(0, .27f, 0), new(MathF.PI, 0, 0)); c.Fleche("#c9d1d6", .4f); break;
            case "~zone-boite":
                const float e = .018f;
                foreach (var a in new[] { -.5f, .5f }) foreach (var b in new[] { 0f, 1f }) { c.Boite(1 + e, e, e); c.Finir("!6b7a2f", new(0, b, a)); c.Boite(e, e, 1 + e); c.Finir("!6b7a2f", new(a, b, 0)); }
                foreach (var a in new[] { -.5f, .5f }) foreach (var b in new[] { -.5f, .5f }) { c.Boite(e, 1 + e, e); c.Finir("!6b7a2f", new(a, .5f, b)); }
                break;
            case "~zone-boule": foreach (var r in new[] { Vector3.Zero, new(Q, 0, 0), new(0, Q, 0) }) { c.Tore(.5f, .008f, 6, 48); c.Finir("!6b7a2f", default, r); } break;
            case "~mur": c.Boite(1, 1, 1); c.Finir("~a63d2f", new(0, .5f, 0)); break;
            default: Construire(c, "~point"); break;
        }
    }

    private static readonly ConcurrentDictionary<string, (Vector3, Vector3)> Boites = new();
    public static (Vector3 Bas, Vector3 Haut) Boite(string forme) => Boites.GetOrAdd(forme, f => { var m = Maillage(f); return (m.Bas, m.Haut); });
    public static Maillage Maillage(string forme)
    {
        var c = new Chantier(); Construire(c, forme); var (bas, haut) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var s in c.S) { var p = new Vector3(s.X, s.Y, s.Z); bas = Vector3.Min(bas, p); haut = Vector3.Max(haut, p); }
        return new Maillage { Sommets = [.. c.S], Indices = [.. c.I], Parties = [.. c.P], Bas = bas, Haut = haut };
    }
    /// <summary>Couleur d'une partie : « # » eclairee par le soleil, « ! » toujours vive, « ~ » a travers laquelle on voit.</summary>
    public static bool Couleur(string matiere, out Vector3 teinte, out char genre)
    {
        (teinte, genre) = (default, ' '); if (matiere.Length != 7 || matiere[0] is not ('#' or '!' or '~') || !int.TryParse(matiere.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out var n)) return false;
        genre = matiere[0]; teinte = Chargeur.Lineaire(new((n >> 16 & 255) / 255f, (n >> 8 & 255) / 255f, (n & 255) / 255f)); return true;
    }
}
