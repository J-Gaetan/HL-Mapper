using System.Collections.Concurrent;
using System.Numerics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace HLExtracteur.Natif;

/// <summary>Un modele a montrer en petit : ses habits, et sa place s'il y en a plusieurs.</summary>
public readonly record struct Montre(string Modele, string Habits = "", double[]? T = null);

/// <summary>
/// Petites images des modeles, pour la bibliotheque. Le processeur les dessine, sur ses propres fils : la vue ne ralentit pas pendant que la liste se remplit.
/// Une fois faites, elles sont gardees dans le cache et ressortent aussitot.
/// </summary>
public sealed unsafe partial class Vignettes : IDisposable
{
    public const int Cote = 128;
    private sealed class Fiche { public volatile byte[]? Octets; public volatile bool Faite, Vide; public uint Texture; public long Vue; public IReadOnlyList<Montre>? Pieces; public Func<IReadOnlyList<Montre>>? Lire; public bool Buste; public string Cle = ""; }
    private sealed class Peau { public Rgba32[]? Image; public int L, H; public Vector3 Teinte = Vector3.One; public float Seuil; public int Canal = 3; public bool Masque, Cachee, Gris; public Rgba32[]? Opacite; public int Lo, Ho; public Vector3[]? Motif; public float Voile = 1, Echelle = 1, Delave, Force = 1; public bool Trame, Decal, Inverse, Rond; public float[]? Cadre; public (Couche C, Rgba32[] Image, int L, int H, Vector3 Teinte)[] Couches = []; public Rgba32[]? Dosage; public int Lm, Hm, CanalMasque; public float EchelleMasque = 1, Monde, Serre; }
    private sealed class Solide { public Vector3[] P = [], N = []; public Vector2[] U = []; public uint[] I = [], C = []; public (int Debut, int Nombre, Peau Peau)[] Parties = []; }

    private readonly Jeu _jeu; private readonly Modeles _modeles; private readonly Matieres _matieres; private readonly Textures _textures; private readonly Coffre _coffre;
    private readonly ConcurrentDictionary<string, Fiche> _fiches = new(); private readonly ConcurrentStack<Fiche> _file = new(); private readonly SemaphoreSlim _reveil = new(0); private readonly CancellationTokenSource _fin = new();
    private readonly ConcurrentDictionary<string, Peau> _peaux = new(); public int Finesse = 128;

    public Vignettes(Jeu jeu, Modeles modeles, Matieres matieres, Textures textures, string dossier)
    {
        (_jeu, _modeles, _matieres, _textures) = (jeu, modeles, matieres, textures);
        _coffre = new Coffre(Path.Combine(dossier, "cache", "vignettes.coffre"), jeu.Signature + "|v3");
        for (var i = 0; i < Math.Clamp(Environment.ProcessorCount / 4, 1, 3); i++) new Thread(Ouvrier) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Vignettes" }.Start();
    }
    public void Dispose() { _fin.Cancel(); _coffre.Dispose(); }

    private void Ouvrier()
    {
        try
        {
            while (true)
            {
                _reveil.Wait(_fin.Token); if (!_file.TryPop(out var f)) continue;
                if (Environment.TickCount64 - f.Vue > 1500) { _fiches.TryRemove(f.Cle, out _); continue; } // la liste a defile : ce n'est plus demande
                try
                {
                    var garde = _coffre.Lire(f.Cle);
                    if (garde is null)
                    {
                        f.Pieces ??= f.Lire!(); var i = Dessiner(Solides(f.Pieces), Cote * 2, Cote * 2, f.Buste ? .35f : .6f, f.Buste ? .05f : .35f, 1, f.Buste);
                        if (i is null) garde = [0]; else { using var x = Image.LoadPixelData<Rgba32>(i, Cote * 2, Cote * 2); x.Mutate(c => c.Resize(Cote, Cote)); using var m = new MemoryStream(); x.SaveAsWebp(m, new() { Quality = 82 }); garde = m.ToArray(); }
                        _coffre.Ecrire(f.Cle, garde);
                    }
                    if (garde.Length < 8) f.Vide = true; else { using var x = Image.Load<Rgba32>(garde); var o = new byte[Cote * Cote * 4]; x.CopyPixelDataTo(o); f.Octets = o; }
                }
                catch (Exception e) when (e is not OperationCanceledException) { Serilog.Log.Debug(e, "Vignette {Cle}", f.Cle); f.Vide = true; }
                f.Faite = true;
            }
        }
        catch (OperationCanceledException) { }
    }

    private int _envoyees; private long _menage;
    /// <summary>A appeler une fois par image, avant les panneaux.</summary>
    public void Commencer()
    {
        _envoyees = 0; var t = Environment.TickCount64; if (t - _menage < 2000) return; _menage = t;
        foreach (var (k, f) in _fiches) if (f.Texture != 0 && t - f.Vue > 20000) { var x = f.Texture; Gl.DeleteTextures(1, &x); _fiches.TryRemove(k, out _); }
    }
    /// <summary>L'image d'un modele, ou 0 si elle n'est pas encore prete. vide : il n'y a rien a montrer.</summary>
    public nint Image1(string cle, Func<IReadOnlyList<Montre>> pieces, out bool vide, bool buste = false)
    {
        if (!_fiches.TryGetValue(cle, out var f)) { _fiches[cle] = f = new Fiche { Cle = cle, Lire = pieces, Buste = buste, Vue = Environment.TickCount64 }; _file.Push(f); _reveil.Release(); }
        f.Vue = Environment.TickCount64; vide = f.Vide;
        if (f.Texture == 0 && f.Octets is { } o && _envoyees++ < 12) { f.Texture = Envoyer(0, Cote, Cote, o); f.Octets = null; }
        return (nint) f.Texture;
    }
    public nint DeModele(string chemin, out bool vide) => Image1("m|" + (Perso.Est(chemin) ? _jeu.Perso.Verser(chemin) : chemin), () => [new Montre(chemin)], out vide);
    public nint DeMatiere(string chemin, out bool vide) => Image1("x|" + chemin, () => [new Montre("~boule", "0=" + chemin)], out vide);

    private static uint Envoyer(uint t, int l, int h, byte[] o)
    {
        if (t == 0) { t = Gl.Texture(0x0DE1); Gl.TextureStorage2D(t, 1, 0x8058, l, h); Gl.TextureParameteri(t, 0x2801, 0x2601); Gl.TextureParameteri(t, 0x2800, 0x2601); Gl.TextureParameteri(t, 0x2802, 0x812F); Gl.TextureParameteri(t, 0x2803, 0x812F); }
        fixed (byte* p = o) Gl.TextureSubImage2D(t, 0, 0, 0, l, h, 0x1908, 0x1401, p);
        return t;
    }

    // ---------------------------------------------------------------- apercu qui tourne

    private string _apercu = ""; private volatile bool _dessine; private volatile byte[]? _pret; private uint _tex; private int _al, _ah; private List<Solide>? _solides; private float _angle = .6f, _haut = .3f, _zoom = 1; private long _touche, _vuA;
    public string Infos { get; private set; } = ""; public bool ApercuVide { get; private set; }
    /// <summary>Le modele choisi, qui tourne lentement ; on le fait tourner a la souris.</summary>
    public nint Tourner(string modele, string habits, int l, int h, Vector2 glisse, float molette)
    {
        var t = Environment.TickCount64; if (Perso.Est(modele)) modele = _jeu.Perso.Verser(modele); var cle = modele + "|" + habits;
        if (glisse != Vector2.Zero) { _angle -= glisse.X * .01f; _haut = Math.Clamp(_haut + glisse.Y * .01f, -1.5f, 1.5f); _touche = t; }
        if (molette != 0) _zoom = Math.Clamp(_zoom * MathF.Exp(-molette * .12f), .25f, 3);
        if (_apercu != cle) { (_apercu, _solides, _angle, _haut, _zoom, _touche, Infos, ApercuVide, _pret) = (cle, null, .6f, .3f, 1, 0, "Lecture…", false, null); }
        if (_al != l || _ah != h) { if (_tex != 0) { var x = _tex; Gl.DeleteTextures(1, &x); } (_tex, _al, _ah, _pret) = (0, l, h, null); }
        if (_pret is { } o && o.Length == l * h * 4) { _tex = Envoyer(_tex, l, h, o); _pret = null; }
        if (!_dessine && _pret is null && !ApercuVide && t - _vuA > 30)
        {
            if (t - _touche > 3000) _angle += Math.Min(.1f, (t - _vuA) * .0009f);
            _vuA = t; _dessine = true; var (a, b, z) = (_angle, _haut, _zoom);
            Task.Run(() =>
            {
                try
                {
                    var s = _solides;
                    if (s is null)
                    {
                        s = Solides([new Montre(modele, habits)], true); if (_apercu != cle) return; _solides = s; var (bas, haut) = Boite(s); var d = haut - bas; static string M(float v) => (MathF.Round(v * 100) / 100).ToString("0.##").Replace('.', ',');
                        ApercuVide = s.Count == 0; Infos = ApercuVide ? "Ce modèle n'a rien à afficher." : $"{M(d.X)} × {M(d.Z)} × {M(d.Y)} m, {s.Sum(x => x.I.Length / 3).ToString("N0").Replace(',', ' ')} triangles".Replace(' ', ' ');
                    }
                    if (Dessiner(s, l, h, a, b, z, false) is { } i && _apercu == cle) { var r = new byte[l * h * 4]; i.CopyTo(r, 0); _pret = r; }
                }
                catch (Exception e) { Serilog.Log.Debug(e, "Apercu"); if (_apercu == cle) { ApercuVide = true; Infos = "Ce modèle n'a rien à afficher."; } }
                finally { _dessine = false; }
            });
        }
        return (nint) _tex;
    }

    // ---------------------------------------------------------------- lecture

    private static Solide Boule(Peau p)
    {
        var s = new List<Vector3>(); var u = new List<Vector2>(); var i = new List<uint>(); const int tours = 40, etages = 24;
        for (var e = 0; e <= etages; e++) for (var k = 0; k <= tours; k++) { var (a, b) = (e * MathF.PI / etages - MathF.PI / 2, k * MathF.Tau / tours); s.Add(new(MathF.Cos(a) * MathF.Cos(b), MathF.Sin(a), MathF.Cos(a) * MathF.Sin(b))); u.Add(new(k * 2f / tours, 1 - (float) e / etages)); }
        for (uint e = 0; e < etages; e++) for (uint k = 0; k < tours; k++) { var d = e * (tours + 1) + k; i.AddRange([d, d + tours + 1, d + 1, d + 1, d + tours + 1, d + tours + 2]); }
        return new Solide { P = [.. s.Select(v => v * .26f)], N = [.. s], U = [.. u], I = [.. i], Parties = [(0, i.Count, p)] };
    }
    private List<Solide> Solides(IReadOnlyList<Montre> l, bool fin = false)
    {
        var r = new List<Solide>();
        foreach (var m in l)
        {
            var habits = m.Habits.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(h => h.Split('=', 2)).Where(h => h.Length == 2).GroupBy(h => h[0]).ToDictionary(g => g.Key, g => g.First()[1]);
            if (m.Modele == "~boule") { r.Add(Boule(PeauDe(habits.GetValueOrDefault("0") ?? ""))); continue; }
            Maillage x; try { x = m.Modele.StartsWith('~') ? Silhouettes.Maillage(m.Modele) : Chargeur.Lire(_modeles.Lire(m.Modele, fin ? 0 : l.Count > 30 ? 2 : 1)); } catch (Exception e) { Serilog.Log.Debug(e, "Modele illisible : {Chemin}", m.Modele); continue; }
            if (x.Indices.Length == 0) continue;
            var s = new Solide { P = new Vector3[x.Sommets.Length], N = new Vector3[x.Sommets.Length], U = new Vector2[x.Sommets.Length], I = x.Indices, C = x.Peint ? [.. x.Sommets.Select(v => v.Peinture)] : [] }; var i = m.T is { } t ? Chargeur.Instancier(t) : new Instance { Q = Quaternion.Identity, E = Vector3.One };
            for (var k = 0; k < x.Sommets.Length; k++) { var v = x.Sommets[k]; s.P[k] = Vector3.Transform(new Vector3(v.X, v.Y, v.Z) * i.E, i.Q) + i.P; var n = new Vector3((sbyte) v.Normale, (sbyte) (v.Normale >> 8), (sbyte) (v.Normale >> 16)); s.N[k] = Vector3.Normalize(Vector3.Transform(n / i.E, i.Q)); s.U[k] = new(v.U, v.V); }
            s.Parties = [.. x.Parties.Select(p => (p.Debut, p.Nombre, PeauDe(Teindre(Section.Choisir(p.Matiere, habits.GetValueOrDefault(p.Numero.ToString())), habits.GetValueOrDefault("*"), x))))]; r.Add(s);
        }
        return r;
    }
    private static string Teindre(string chemin, string? peint, Maillage x) => chemin == "" || chemin[0] == '~' || chemin.Contains('@') ? chemin : peint is { Length: > 0 } ? chemin + peint : x.Peint ? chemin : chemin + "#FFFF";

    private static Vector4 Peinture(uint c) => new((c & 255) / 255f, (c >> 8 & 255) / 255f, (c >> 16 & 255) / 255f, (c >> 24) / 255f);
    private static Vector3 Triple(Rgba32 m) => new(m.R / 255f, m.G / 255f, m.B / 255f);
    private static Vector3 Projeter(Rgba32[] i, int l, int h, Vector3 monde, Vector3 n, float taille, float serre)
    {
        var p = -monde / taille; var k = Vector3.Max(Vector3.Abs(n) - new Vector3(serre), Vector3.Zero); var t = k.X + k.Y + k.Z; if (t < 1e-4f) return Triple(Lire(i, l, h, new(p.X, p.Z))); k /= t; var s = Vector3.Zero;
        if (k.X > .01f) s += k.X * Triple(Lire(i, l, h, new(p.Z, p.Y))); if (k.Z > .01f) s += k.Z * Triple(Lire(i, l, h, new(p.X, p.Y))); if (k.Y > .01f) s += k.Y * Triple(Lire(i, l, h, new(p.X, p.Z))); return s;
    }

    /// <summary>Pose les autres images d'une matiere sur la premiere, avec les memes regles que la carte graphique. n : vers l'exterieur ; face : 1 quand on regarde la surface bien en face.</summary>
    private static Vector3 Melanger(Vector3 couleur, Peau p, Vector2 uv, Vector4 peint, Vector3 n, Vector3 monde, float face)
    {
        if (p.Couches.Length == 0) return couleur; var masque = .5f; if (p.Dosage is { } d) { var m = Lire(d, p.Lm, p.Hm, uv * p.EchelleMasque); masque = (p.CanalMasque switch { 0 => m.R, 1 => m.G, 2 => m.B, _ => m.A }) / 255f; }
        foreach (var (c, im, l, h, teinte) in p.Couches)
        {
            var k = c.Dosage(peint.X, peint.Y, peint.Z, peint.W, masque, n.Y); if (k < .004f) continue; var t = c.Monde > 0 ? Projeter(im, l, h, monde, n, c.Monde, p.Serre) : Triple(Lire(im, l, h, uv * c.Echelle));
            if (c.Delave != 0) t = Vector3.Max(Vector3.Lerp(t, new(Vector3.Dot(t, new(.3f, .59f, .11f))), c.Delave), Vector3.Zero);
            couleur = Vector3.Lerp(couleur, Vector3.Min(t * teinte * MathF.Pow(MathF.Max(0, 1 - c.Coeur * face + c.Bord * MathF.Pow(1 - face, 6)), 1 / 2.2f), Vector3.One), k);
        }
        return couleur;
    }

    private Peau PeauDe(string chemin) => _peaux.GetOrAdd(chemin, c =>
    {
        if (_peaux.Count > 400) _peaux.Clear();
        var p = new Peau { Teinte = new(.6f, .57f, .52f) };
        if (Silhouettes.Couleur(c, out var t, out var g)) { p.Teinte = Sombre(t); if (g == '~') p.Voile = .5f; return p; }
        try
        {
            var m = _matieres.Lire(c); p.Cachee = m.Fond is "rien" or "decal"; p.Masque = m.Fond == "masque"; p.Voile = m.Fond == "transparent" ? .6f * MathF.Min(1, m.Force) : 1; p.Force = m.Force; (p.Inverse, p.Rond, p.Cadre) = (m.Inverse, m.Rond, m.Cadre); p.Seuil = m.Seuil; p.Gris = m.Gris; (p.Echelle, p.Delave, p.Decal) = (m.Echelle, m.Delave, m.Fond == "decal");
            if (m.Teinte is { } q) p.Teinte = Sombre(new(q[0], q[1], q[2])); else p.Teinte = m.Couleur != "" ? Vector3.One : Sombre(Teintes.De(c));
            (Rgba32[]?, int, int) I(string ch) { if (ch == "") return (null, 0, 0); try { return _textures.Points(ch, m.Cadre is null ? Finesse : 1024); } catch (Exception e) { Serilog.Log.Debug(e, "Texture illisible : {Chemin}", ch); return (null, 0, 0); } }
            (p.Image, p.L, p.H) = I(m.Couleur); if (m.Motif is { Length: >= 12 } z && p.Image is not null) p.Motif = [Sombre(new(z[0], z[1], z[2])), Sombre(new(z[3], z[4], z[5])), Sombre(new(z[6], z[7], z[8])), Sombre(new(z[9], z[10], z[11]))];
            (p.Monde, p.Serre) = (m.Monde, m.Serre);
            if (m.Couches is { } couches)
            {
                p.Couches = [.. couches.Select(c => (c, I(c.Couleur), Sombre(new(c.Teinte[0], c.Teinte[1], c.Teinte[2])))).Where(c => c.Item2.Item1 is not null).Select(c => (c.c, c.Item2.Item1!, c.Item2.Item2, c.Item2.Item3, c.Item3))];
                if (m.Masque != "" && m.Fond == "opaque") { (p.Dosage, p.Lm, p.Hm) = I(m.Masque); (p.EchelleMasque, p.CanalMasque) = (m.EchelleMasque, m.CanalMasque switch { "g" => 1, "b" => 2, "a" => 3, _ => 0 }); }
            }
            if (m.Fond != "opaque" && m.Opacite != "") { p.Canal = m.Canal switch { "r" => 0, "g" => 1, "b" => 2, _ => 3 }; if (m.Opacite == m.Couleur) (p.Opacite, p.Lo, p.Ho) = (p.Image, p.L, p.H); else (p.Opacite, p.Lo, p.Ho) = I(m.Opacite); if (p.Opacite is null) p.Cachee = true; p.Trame = m.Fond is "transparent" or "decal"; }
        }
        catch (Exception e) { Serilog.Log.Debug(e, "Matiere illisible : {Chemin}", c); }
        return p;
    });
    private static Vector3 Sombre(Vector3 v) { static float S(float x) => x <= .0031308f ? x * 12.92f : 1.055f * MathF.Pow(x, 1 / 2.4f) - .055f; return new(S(v.X), S(v.Y), S(v.Z)); }

    private static (Vector3 Bas, Vector3 Haut) Boite(List<Solide> l) { var (a, b) = (new Vector3(float.MaxValue), new Vector3(float.MinValue)); foreach (var s in l) foreach (var p in s.P) { a = Vector3.Min(a, p); b = Vector3.Max(b, p); } return l.Count == 0 ? default : (a, b); }

    // ---------------------------------------------------------------- dessin

    /// <summary>Dessine des solides, vus d'un peu au-dessus, sur un fond transparent. null : rien a montrer.</summary>
    private static byte[]? Dessiner(List<Solide> l, int w, int h, float angle, float haut, float zoom, bool buste)
    {
        if (l.Count == 0) return null;
        var (bas, sommet) = Boite(l); var centre = (bas + sommet) / 2; var rayon = MathF.Max(.02f, (sommet - bas).Length() / 2);
        if (buste) { centre = new(centre.X, sommet.Y - (sommet.Y - bas.Y) * .19f, centre.Z); rayon = (sommet.Y - bas.Y) * .25f; }
        var tan = MathF.Tan(16 * MathF.PI / 180); var d = rayon / MathF.Sin(16 * MathF.PI / 180) * zoom * (w < h ? (float) h / w : 1) * (buste ? .95f : .92f);
        var oeil = centre + new Vector3(MathF.Sin(angle) * MathF.Cos(haut), MathF.Sin(haut), MathF.Cos(angle) * MathF.Cos(haut)) * d; var devant = Vector3.Normalize(centre - oeil); var droite = Vector3.Normalize(Vector3.Cross(devant, Vector3.UnitY)); var dessus = Vector3.Cross(droite, devant);
        var z = new float[w * h]; var o = new byte[w * h * 4]; var soleil = Vector3.Normalize(droite * .45f + dessus * .75f - devant * .55f); var k = h / 2f / tan; var vu = false;
        foreach (var s in l)
        {
            var e = new Vector3[s.P.Length]; for (var i = 0; i < e.Length; i++) { var v = s.P[i] - oeil; var p = Vector3.Dot(v, devant); e[i] = new(w / 2f + Vector3.Dot(v, droite) / p * k, h / 2f - Vector3.Dot(v, dessus) / p * k, p); }
            foreach (var (debut, nombre, peau) in s.Parties)
            {
                if (peau.Cachee) continue;
                for (var t = debut; t + 2 < debut + nombre; t += 3)
                {
                    var (ia, ib, ic) = (s.I[t], s.I[t + 1], s.I[t + 2]); var (a, b, c) = (e[ia], e[ib], e[ic]); if (a.Z < .001f || b.Z < .001f || c.Z < .001f) continue;
                    var aire = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y); if (MathF.Abs(aire) < 1e-6f) continue;
                    var (x0, x1) = (Math.Max(0, (int) MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X)))), Math.Min(w - 1, (int) MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))))); var (y0, y1) = (Math.Max(0, (int) MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y)))), Math.Min(h - 1, (int) MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y)))));
                    for (var y = y0; y <= y1; y++) for (var x = x0; x <= x1; x++)
                    {
                        var (px, py) = (x + .5f, y + .5f); var wa = ((b.X - px) * (c.Y - py) - (c.X - px) * (b.Y - py)) / aire; var wb = ((c.X - px) * (a.Y - py) - (a.X - px) * (c.Y - py)) / aire; var wc = 1 - wa - wb; if (wa < 0 || wb < 0 || wc < 0) continue;
                        var (qa, qb, qc) = (wa / a.Z, wb / b.Z, wc / c.Z); var q = qa + qb + qc; var n0 = y * w + x; if (q <= z[n0]) continue;
                        (qa, qb, qc) = (qa / q, qb / q, qc / q); var uv = s.U[ia] * qa + s.U[ib] * qb + s.U[ic] * qc; var uv0 = uv; var couleur = peau.Teinte; if (peau.Echelle != 1) uv *= peau.Echelle; if (peau.Cadre is { } ca) uv = new(ca[0] + (uv.X - MathF.Floor(uv.X)) * ca[2], ca[1] + (uv.Y - MathF.Floor(uv.Y)) * ca[3]);
                        if (peau.Opacite is { } op) { var m = Lire(op, peau.Lo, peau.Ho, uv); var op1 = peau.Canal switch { 0 => m.R, 1 => m.G, 2 => m.B, _ => m.A }; if ((peau.Inverse ? 255 - op1 : op1) < (peau.Trame ? ((x & 1) * 2 + (y & 1) * 3) % 4 * 64 + 8 : peau.Seuil * 255)) continue; }
                        if (peau.Image is { } im) { var m = Lire(im, peau.L, peau.H, uv); var tx = new Vector3(m.R, m.G, m.B) / 255; couleur = peau.Motif is { } mo ? Vector3.Lerp(Vector3.Lerp(Vector3.Lerp(mo[0], mo[1], tx.X), mo[2], tx.Y), mo[3], tx.Z) : peau.Gris ? couleur * MathF.Min(1, tx.X * 2) : couleur * (peau.Delave == 0 ? tx : Vector3.Lerp(tx, new(.3f * tx.X + .59f * tx.Y + .11f * tx.Z), peau.Delave)); }
                        var n = Vector3.Normalize(s.N[ia] * qa + s.N[ib] * qb + s.N[ic] * qc); if (peau.Monde > 0 && peau.Image is { } ip) couleur = Vector3.Min(peau.Teinte * Projeter(ip, peau.L, peau.H, s.P[ia] * qa + s.P[ib] * qb + s.P[ic] * qc, n, peau.Monde, peau.Serre), Vector3.One); if (peau.Couches.Length > 0) couleur = Melanger(couleur, peau, uv0, s.C.Length == 0 ? Vector4.One : Peinture(s.C[ia]) * qa + Peinture(s.C[ib]) * qb + Peinture(s.C[ic]) * qc, n, s.P[ia] * qa + s.P[ib] * qb + s.P[ic] * qc, MathF.Abs(Vector3.Dot(n, devant))); if (Vector3.Dot(n, devant) > 0) n = -n;
                        var lum = .55f + .25f * n.Y + .75f * MathF.Max(0, Vector3.Dot(n, soleil)); couleur = Vector3.Clamp(couleur * lum * 1.12f, Vector3.Zero, Vector3.One) * 255;
                        if (peau.Voile < 1 && o[n0 * 4 + 3] > 0) couleur = Vector3.Lerp(new(o[n0 * 4], o[n0 * 4 + 1], o[n0 * 4 + 2]), couleur, peau.Voile); else z[n0] = q;
                        (o[n0 * 4], o[n0 * 4 + 1], o[n0 * 4 + 2], o[n0 * 4 + 3]) = ((byte) couleur.X, (byte) couleur.Y, (byte) couleur.Z, peau.Voile < 1 && o[n0 * 4 + 3] == 0 ? (byte) 150 : (byte) 255); vu = true;
                    }
                }
            }
        }
        return vu ? o : null;
    }
    private static Rgba32 Lire(Rgba32[] i, int l, int h, Vector2 uv) { var (x, y) = ((int) MathF.Floor((uv.X - MathF.Floor(uv.X)) * l), (int) MathF.Floor((uv.Y - MathF.Floor(uv.Y)) * h)); return i[Math.Clamp(y, 0, h - 1) * l + Math.Clamp(x, 0, l - 1)]; }
}
