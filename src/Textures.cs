using CUE4Parse.UE4.Assets.Exports.Texture;
using CUE4Parse_Conversion.Textures;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace HLExtracteur;

/// <summary>Textures du jeu : telles quelles pour la carte graphique, ou en image pour Blender.</summary>
public sealed class Textures(Matieres matieres)
{
    private UTexture2D Lire(string chemin) => matieres.Texture(chemin) ?? throw new Probleme($"Texture introuvable : {chemin}");

    /// <summary>Niveaux compresses du jeu, sans conversion. Null si ce format n'est pas connu des navigateurs.</summary>
    public byte[]? Brute(string chemin, int maximum)
    {
        if (Perso.Est(chemin)) return null; // une image de ton fichier : pas un format du jeu
        var t = Lire(chemin);
        var format = t.Format switch { EPixelFormat.PF_DXT1 => "dxt1", EPixelFormat.PF_DXT3 => "dxt3", EPixelFormat.PF_DXT5 => "dxt5", EPixelFormat.PF_BC4 => "bc4", EPixelFormat.PF_BC7 => "bc7", _ => "" };
        if (format == "" || t.PlatformData.Mips is not { Length: > 0 } mips) return null;
        var bloc = format is "dxt1" or "bc4" ? 8 : 16;
        var choisis = new List<(int L, int H, byte[] D)>();
        foreach (var m in mips.Where(m => Math.Max(m.SizeX, m.SizeY) <= maximum || ReferenceEquals(m, mips[^1])))
        {
            // Le jeu arrondit les derniers niveaux a 4 pixels ; la carte graphique attend la moitie exacte du precedent.
            var (l, h) = choisis.Count == 0 ? (m.SizeX, m.SizeY) : (Math.Max(1, choisis[^1].L / 2), Math.Max(1, choisis[^1].H / 2));
            if (choisis.Count > 0 && choisis[^1] is { L: 1, H: 1 }) break;
            var taille = Math.Max(1, (l + 3) / 4) * Math.Max(1, (h + 3) / 4) * bloc;
            // Un niveau peut manquer si le jeu n'est pas entierement installe : on garde les suivants.
            if (m.BulkData?.Data is not { } d || d.Length < taille) { choisis.Clear(); continue; }
            choisis.Add((l, h, d.Length == taille ? d : d[..taille]));
        }
        if (choisis.Count == 0) return null;
        var json = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { format, niveaux = choisis.Select(c => new[] { c.L, c.H, c.D.Length }) });
        using var s = new MemoryStream();
        using var e = new BinaryWriter(s);
        var vide = (4 - json.Length % 4) % 4;
        e.Write(json.Length + vide); e.Write(json);
        for (var i = 0; i < vide; i++) e.Write((byte) ' ');
        foreach (var c in choisis) e.Write(c.D);
        e.Flush();
        return s.ToArray();
    }

    /// <summary>Texture prete pour l'application native : les niveaux du jeu s'ils sont compresses, sinon une image et ses reductions.</summary>
    public Natif.ImageBrute PourCarte(string chemin, int maximum, bool enCouleur)
    {
        if (Brute(chemin, maximum) is { } o)
        {
            var tete = BitConverter.ToInt32(o);
            using var j = System.Text.Json.JsonDocument.Parse(o.AsMemory(4, tete));
            var format = j.RootElement.GetProperty("format").GetString() switch
            {
                "dxt1" => enCouleur ? 0x8C4Du : 0x83F1u, "dxt3" => enCouleur ? 0x8C4Eu : 0x83F2u, "dxt5" => enCouleur ? 0x8C4Fu : 0x83F3u, "bc4" => 0x8DBBu, _ => enCouleur ? 0x8E8Du : 0x8E8Cu,
            };
            var d = 4 + tete;
            return new Natif.ImageBrute(format, true, [.. j.RootElement.GetProperty("niveaux").EnumerateArray().Select(n =>
            {
                var (l, h, t) = (n[0].GetInt32(), n[1].GetInt32(), n[2].GetInt32());
                d += t;
                return (l, h, o.AsSpan(d - t, t).ToArray());
            })]);
        }
        using var image = Image(chemin, maximum);
        var niveaux = new List<(int, int, byte[])>();
        for (var (l, h) = (image.Width, image.Height); ; (l, h) = (Math.Max(1, l / 2), Math.Max(1, h / 2)))
        {
            if (l != image.Width || h != image.Height) image.Mutate(x => x.Resize(new ResizeOptions { Size = new Size(l, h), Sampler = KnownResamplers.Box, PremultiplyAlpha = false }));
            var octets = new byte[l * h * 4];
            image.CopyPixelDataTo(octets);
            niveaux.Add((l, h, octets));
            if (l == 1 && h == 1) break;
        }
        return new Natif.ImageBrute(enCouleur ? 0x8C43u : 0x8058u, false, [.. niveaux]);
    }

    private const int CoteSol = 1024;
    /// <summary>Une image du sol, toujours au meme format et a la meme taille, avec sa couleur moyenne : elles sont toutes empilees dans une seule texture.</summary>
    public (Natif.ImageBrute Image, float[] Moyenne) PourSol(string chemin)
    {
        if (PourCarte(chemin, CoteSol, true) is { Format: 0x8C4D } i && i.Niveaux[0] is { L: CoteSol, H: CoteSol } && i.Niveaux.Length == 11) return (i, Moyenne(chemin));
        var cle = "sol|" + chemin; var niveaux = new List<(int, int, byte[])>();
        if (matieres.Jeu.CoffreModeles.Lire(cle) is { } garde) { var d = 0; for (var c = CoteSol; c > 0; c /= 2) { var n = Math.Max(1, c / 4) * Math.Max(1, c / 4) * 8; niveaux.Add((c, c, garde[d..(d + n)])); d += n; } return (new(0x8C4D, true, [.. niveaux]), Moyenne(chemin)); }
        using var image = Image(chemin, CoteSol); if (image.Width != CoteSol || image.Height != CoteSol) image.Mutate(x => x.Resize(new ResizeOptions { Size = new Size(CoteSol, CoteSol), Mode = ResizeMode.Stretch, PremultiplyAlpha = false }));
        for (var c = CoteSol; c > 0; c /= 2) { if (c < CoteSol) image.Mutate(x => x.Resize(new ResizeOptions { Size = new Size(c, c), Mode = ResizeMode.Stretch, Sampler = KnownResamplers.Box, PremultiplyAlpha = false })); var p = new Rgba32[c * c]; image.CopyPixelDataTo(p); niveaux.Add((c, c, Serrer(p, c))); }
        matieres.Jeu.CoffreModeles.Ecrire(cle, [.. niveaux.SelectMany(n => n.Item3)]);
        return (new(0x8C4D, true, [.. niveaux]), Moyenne(chemin));
    }

    /// <summary>Compresse une image opaque par carres de quatre points : deux couleurs, et seize choix entre elles (DXT1).</summary>
    private static byte[] Serrer(Rgba32[] p, int cote)
    {
        var l = Math.Max(1, cote / 4); var o = new byte[l * l * 8];
        Parallel.For(0, l, by =>
        {
            Span<Rgba32> b = stackalloc Rgba32[16];
            for (var bx = 0; bx < l; bx++)
            {
                for (var k = 0; k < 16; k++) b[k] = p[Math.Min(cote - 1, by * 4 + k / 4) * cote + Math.Min(cote - 1, bx * 4 + k % 4)];
                // L'axe ou les couleurs s'etalent le plus, et ses deux bouts.
                float mr = 0, mv = 0, mb = 0; foreach (var c in b) { mr += c.R / 16f; mv += c.G / 16f; mb += c.B / 16f; }
                float rr = 0, rv = 0, rb = 0, vv = 0, vb = 0, bb = 0; foreach (var c in b) { var (x, y, z) = (c.R - mr, c.G - mv, c.B - mb); rr += x * x; rv += x * y; rb += x * z; vv += y * y; vb += y * z; bb += z * z; }
                var (ax, ay, az) = (.577f, .577f, .577f);
                for (var n = 0; n < 4; n++) { var (x, y, z) = (rr * ax + rv * ay + rb * az, rv * ax + vv * ay + vb * az, rb * ax + vb * ay + bb * az); var t = MathF.Sqrt(x * x + y * y + z * z); if (t < 1e-6f) break; (ax, ay, az) = (x / t, y / t, z / t); }
                var (bas, haut) = (float.MaxValue, float.MinValue); foreach (var c in b) { var t = (c.R - mr) * ax + (c.G - mv) * ay + (c.B - mb) * az; bas = MathF.Min(bas, t); haut = MathF.Max(haut, t); }
                var marge = (haut - bas) / 20; bas += marge; haut -= marge;
                int Coder(float t) => (int) Math.Clamp(MathF.Round((mr + ax * t) * 31 / 255), 0, 31) << 11 | (int) Math.Clamp(MathF.Round((mv + ay * t) * 63 / 255), 0, 63) << 5 | (int) Math.Clamp(MathF.Round((mb + az * t) * 31 / 255), 0, 31);
                var (c0, c1) = (Coder(haut), Coder(bas)); if (c0 < c1) (c0, c1) = (c1, c0);
                static (float, float, float) Lire(int c) => ((c >> 11) * 255 / 31f, (c >> 5 & 63) * 255 / 63f, (c & 31) * 255 / 31f);
                var (e, f) = (Lire(c0), Lire(c1)); uint choix = 0;
                if (c0 != c1) for (var k = 0; k < 16; k++)
                {
                    var (mieux, ecart) = (0u, float.MaxValue);
                    for (var q = 0u; q < 4; q++) { var t = q switch { 0 => 0f, 1 => 1f, 2 => 1 / 3f, _ => 2 / 3f }; var (x, y, z) = (e.Item1 + (f.Item1 - e.Item1) * t - b[k].R, e.Item2 + (f.Item2 - e.Item2) * t - b[k].G, e.Item3 + (f.Item3 - e.Item3) * t - b[k].B); var d = x * x + y * y * 2 + z * z; if (d < ecart) (mieux, ecart) = (q, d); }
                    choix |= mieux << (k * 2);
                }
                var i = (by * l + bx) * 8; BitConverter.TryWriteBytes(o.AsSpan(i), (ushort) c0); BitConverter.TryWriteBytes(o.AsSpan(i + 2), (ushort) c1); BitConverter.TryWriteBytes(o.AsSpan(i + 4), choix);
            }
        });
        return o;
    }

    /// <summary>L'image telle quelle, pour ce que le processeur dessine.</summary>
    public (Rgba32[] Points, int L, int H) Points(string chemin, int maximum)
    {
        using var image = Image(chemin, maximum); var o = new Rgba32[image.Width * image.Height]; image.CopyPixelDataTo(o); return (o, image.Width, image.Height);
    }

    /// <summary>Couleur moyenne d'une image, en lumiere lineaire.</summary>
    public float[] Moyenne(string chemin)
    {
        using var image = Image(chemin, 64);
        var (r, v, b, n) = (0.0, 0.0, 0.0, 0);
        static double Lin(byte o) { var x = o / 255.0; return x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4); }
        Chaque(image, (ref Rgba32 p) => { r += Lin(p.R); v += Lin(p.G); b += Lin(p.B); n++; });
        return [(float) (r / n), (float) (v / n), (float) (b / n)];
    }

    private Image<Rgba32> Image(string chemin, int maximum)
    {
        if (Perso.Est(chemin))
        {
            var (octets, genre) = matieres.Jeu.Perso.Image(chemin); Image<Rgba32> i;
            try { i = SixLabors.ImageSharp.Image.Load<Rgba32>(octets); } catch (Exception e) when (e is UnknownImageFormatException or InvalidImageContentException or NotSupportedException) { throw new InvalidDataException($"image illisible : {chemin}"); }
            if (Math.Max(i.Width, i.Height) > maximum) i.Mutate(x => x.Resize(new ResizeOptions { Size = new Size(maximum, maximum), Mode = ResizeMode.Max, PremultiplyAlpha = false }));
            if (genre == 'N') Chaque(i, (ref Rgba32 p) => p.G = (byte) (255 - p.G)); else if (genre == 'S') Chaque(i, (ref Rgba32 p) => (p.R, p.B) = (p.B, p.R));
            return i;
        }
        var t = Lire(chemin);
        CTexture? lue = null;
        for (var taille = maximum; lue is null && taille >= 32; taille /= 2)
        {
            // Les plus grandes tailles sont dans un telechargement facultatif du jeu : sinon, on descend.
            try { lue = t.Decode(taille); }
            catch (Exception e) when (taille >= 64) { Serilog.Log.Warning("Texture {Chemin} en {Taille} : {Cause}", chemin, taille, e.Message); }
        }
        switch (lue?.PixelFormat)
        {
            case EPixelFormat.PF_R8G8B8A8: return SixLabors.ImageSharp.Image.LoadPixelData<Rgba32>(lue.Data, lue.Width, lue.Height);
            case EPixelFormat.PF_B8G8R8A8:
                using (var i = SixLabors.ImageSharp.Image.LoadPixelData<Bgra32>(lue.Data, lue.Width, lue.Height)) return i.CloneAs<Rgba32>();
            case EPixelFormat.PF_G8:
                using (var i = SixLabors.ImageSharp.Image.LoadPixelData<L8>(lue.Data, lue.Width, lue.Height)) return i.CloneAs<Rgba32>();
            default: throw new InvalidDataException($"texture illisible : {chemin} ({lue?.PixelFormat.ToString() ?? "vide"})");
        }
    }

    private delegate void Retouche(ref Rgba32 pixel);

    private static void Chaque(Image<Rgba32> image, Retouche f) => image.ProcessPixelRows(lignes =>
    {
        for (var y = 0; y < lignes.Height; y++)
            foreach (ref var p in lignes.GetRowSpan(y)) f(ref p);
    });

    /// <summary>Couleur, avec sa transparence prise la ou le materiau la range.</summary>
    public (byte[] Octets, string Type) Couleur(Matiere m, int maximum) { using var image = Voir(m, maximum, false, out var opaque); return Coder(image, opaque); }

    private Image<Rgba32> Voir(Matiere m, int maximum, bool teinte, out bool opaque)
    {
        var image = Image(m.Couleur, m.Cadre is null ? maximum : 4096);
        if (m.Cadre is { } k)
        {
            image.Mutate(x => x.Crop(new Rectangle((int) (k[0] * image.Width), (int) (k[1] * image.Height), Math.Max(1, (int) (k[2] * image.Width)), Math.Max(1, (int) (k[3] * image.Height)))));
            if (image.Width > maximum) image.Mutate(x => x.Resize(maximum, 0));
        }
        if (m.Motif is { } c)
        {
            static byte Ecran(float v) => (byte) MathF.Round(255 * (v <= .0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1 / 2.4f) - .055f));
            Chaque(image, (ref Rgba32 p) =>
            {
                var (r, v, b) = (p.R / 255f, p.G / 255f, p.B / 255f);
                float Mele(int i) => float.Lerp(float.Lerp(float.Lerp(c[i], c[3 + i], r), c[6 + i], v), c[9 + i], b);
                p = new Rgba32(Ecran(Mele(0)), Ecran(Mele(1)), Ecran(Mele(2)), 255);
            });
        }
        if (m.Peinte || teinte && m.Motif is null && m.Teinte?.Any(v => MathF.Abs(v - 1) > .004f) == true)
        {
            static float Lin(byte o) { var x = o / 255f; return x <= .04045f ? x / 12.92f : MathF.Pow((x + .055f) / 1.055f, 2.4f); }
            static byte Ecr(float v) => (byte) MathF.Round(255 * Math.Clamp(v <= .0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1 / 2.4f) - .055f, 0, 1));
            var t = m.Teinte ?? [1, 1, 1];
            Chaque(image, (ref Rgba32 p) =>
            {
                var (r, v, b) = (Lin(p.R), Lin(p.G), Lin(p.B)); var g = .3f * r + .59f * v + .11f * b;
                p = new Rgba32(Ecr(MathF.Max(0, float.Lerp(r, g, m.Delave)) * t[0]), Ecr(MathF.Max(0, float.Lerp(v, g, m.Delave)) * t[1]), Ecr(MathF.Max(0, float.Lerp(b, g, m.Delave)) * t[2]), p.A);
            });
        }
        opaque = m.Fond == "opaque" || m.Opacite == "";
        if (opaque) Chaque(image, (ref Rgba32 p) => p.A = 255);
        else if (m.Opacite != m.Couleur || m.Canal != "a")
        {
            using var masque = Image(m.Opacite, maximum);
            if (masque.Size != image.Size) masque.Mutate(x => x.Resize(image.Size));
            image.ProcessPixelRows(masque, (a, b) =>
            {
                for (var y = 0; y < a.Height; y++)
                {
                    var vers = a.GetRowSpan(y);
                    var de = b.GetRowSpan(y);
                    for (var x = 0; x < vers.Length; x++) { var v = m.Canal switch { "r" => de[x].R, "g" => de[x].G, "b" => de[x].B, _ => de[x].A }; vers[x].A = m.Inverse ? (byte) (255 - v) : v; }
                }
            });
        }
        return image;
    }

    /// <summary>La couleur d'une matiere telle qu'on la voit, teinte comprise, en PNG : de quoi la repeindre.</summary>
    public byte[] PngVu(Matiere m)
    {
        using var image = Voir(m, 4096, true, out _); using var s = new MemoryStream(); image.Save(s, new PngEncoder { TransparentColorMode = PngTransparentColorMode.Preserve }); return s.ToArray();
    }

    /// <summary>Relief : le jeu range le vert a l'envers de Blender.</summary>
    public (byte[] Octets, string Type) Normale(string chemin, int maximum)
    {
        using var image = Image(chemin, maximum);
        Chaque(image, (ref Rgba32 p) =>
        {
            float x = p.R / 127.5f - 1, y = p.G / 127.5f - 1;
            p = new Rgba32(p.R, (byte) (255 - p.G), (byte) Math.Clamp((MathF.Sqrt(Math.Max(0, 1 - x * x - y * y)) + 1) * 127.5f + .5f, 0, 255), 255);
        });
        return Coder(image, true);
    }

    /// <summary>Range occlusion, rugosite et metal dans l'ordre attendu par glTF.</summary>
    public (byte[] Octets, string Type) Surface(string chemin, string ordre, int maximum)
    {
        using var image = Image(chemin, maximum);
        var metal = ordre == "MRO"; // SRO : la premiere couche est une brillance, pas du metal
        Chaque(image, (ref Rgba32 p) => p = new Rgba32(p.B, p.G, metal ? p.R : (byte) 0, 255));
        return Coder(image, true);
    }

    /// <summary>Image affichable quand la carte graphique refuse le format du jeu.</summary>
    public byte[] Webp(string chemin, int maximum)
    {
        using var image = Image(chemin, maximum);
        using var s = new MemoryStream();
        image.Save(s, new WebpEncoder { Quality = 82, FileFormat = WebpFileFormatType.Lossy, Method = WebpEncodingMethod.Fastest, TransparentColorMode = WebpTransparentColorMode.Preserve });
        return s.ToArray();
    }

    /// <summary>
    /// Les images d'une matiere importee, telles que les materiaux du jeu les attendent : couleur ; relief ; metal, rugosite et ombre, avec la decoupe dans l'alpha ; lueur.
    /// Teintes et forces sont mises dans les images, car ces materiaux n'ont pas de reglage pour elles. Une image absente n'est pas rendue, sauf la couleur et la surface.
    /// </summary>
    public Dictionary<char, byte[]> PourJeu(Perso.Fiche f, MatiereGlb m)
    {
        var r = new Dictionary<char, byte[]>(); static float Lin(byte o) { var x = o / 255f; return x <= .04045f ? x / 12.92f : MathF.Pow((x + .055f) / 1.055f, 2.4f); } static byte Ecr(float v) => (byte) MathF.Round(255 * Math.Clamp(v <= .0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1 / 2.4f) - .055f, 0, 1)); static byte Oct(float v) => (byte) MathF.Round(Math.Clamp(v, 0, 1) * 255);
        // Des cotes en puissances de deux, 4096 au plus : sinon l'image scintillerait de loin.
        static int Rond(int v) => Math.Clamp((int) Math.Pow(2, Math.Round(Math.Log2(Math.Max(1, v)))), 4, 4096);
        static void Caler(Image<Rgba32> i, int l, int h) { if (l != i.Width || h != i.Height) i.Mutate(x => x.Resize(new ResizeOptions { Size = new Size(l, h), Mode = ResizeMode.Stretch, PremultiplyAlpha = false })); }
        Image<Rgba32> Prendre(string quoi, Rgba32 sinon) { if (quoi[1] == '-') return new Image<Rgba32>(8, 8, sinon); var i = Image(f.Sous(quoi), 4096); Caler(i, Rond(i.Width), Rond(i.Height)); return i; }
        static byte[] Png(Image<Rgba32> i, bool alpha) { using var s = new MemoryStream(); i.Save(s, new PngEncoder { ColorType = alpha ? PngColorType.RgbWithAlpha : PngColorType.Rgb, BitDepth = PngBitDepth.Bit8, TransparentColorMode = PngTransparentColorMode.Preserve }); return s.ToArray(); }

        using var couleur = Prendre("T" + m.Couleur, new Rgba32(255, 255, 255, 255)); var (t, verre) = (m.Teinte, m.Fond == "transparent");
        using var decoupe = m.Fond == "masque" ? couleur.Clone() : null;
        if (t[0] != 1 || t[1] != 1 || t[2] != 1 || verre && t[3] != 1) Chaque(couleur, (ref Rgba32 p) => p = new Rgba32(Ecr(Lin(p.R) * t[0]), Ecr(Lin(p.G) * t[1]), Ecr(Lin(p.B) * t[2]), Oct(p.A / 255f * t[3])));
        r['C'] = Png(couleur, verre); if (m.Normale >= 0) { using var relief = Prendre("N" + m.Normale, default); r['N'] = Png(relief, false); }
        if (verre) return r;
        using var surface = Prendre("S" + m.Surface, new Rgba32(255, 255, 255, 255)); Chaque(surface, (ref Rgba32 p) => p = new Rgba32(Oct(p.R / 255f * m.Metal), Oct(p.G / 255f * m.Rugosite), 255, 255));
        if (decoupe is not null)
        {
            Caler(surface, Math.Max(surface.Width, decoupe.Width), Math.Max(surface.Height, decoupe.Height)); Caler(decoupe, surface.Width, surface.Height); var k = Paquet.Seuil / Math.Clamp(m.Seuil, .02f, 1) * t[3];
            surface.ProcessPixelRows(decoupe, (a, b) => { for (var y = 0; y < a.Height; y++) { var vers = a.GetRowSpan(y); var de = b.GetRowSpan(y); for (var x = 0; x < vers.Length; x++) vers[x].A = Oct(de[x].A / 255f * k); } });
        }
        r['S'] = Png(surface, decoupe is not null);
        if (m.Eclat.Max() is > 0 and var fort) { using var lueur = Prendre("T" + m.Lueur, new Rgba32(255, 255, 255, 255)); Chaque(lueur, (ref Rgba32 p) => p = new Rgba32(Ecr(Lin(p.R) * m.Eclat[0] / fort), Ecr(Lin(p.G) * m.Eclat[1] / fort), Ecr(Lin(p.B) * m.Eclat[2] / fort), 255)); r['E'] = Png(lueur, false); }
        return r;
    }

    /// <summary>Texture entiere en PNG, a la plus grande taille installee.</summary>
    public byte[] Png(string chemin)
    {
        using var image = Image(chemin, 8192);
        using var s = new MemoryStream();
        image.Save(s, new PngEncoder { TransparentColorMode = PngTransparentColorMode.Preserve });
        return s.ToArray();
    }

    private static (byte[], string) Coder(Image<Rgba32> image, bool opaque)
    {
        using var s = new MemoryStream();
        if (opaque) image.Save(s, new JpegEncoder { Quality = 92 });
        else image.Save(s, new PngEncoder { CompressionLevel = PngCompressionLevel.BestSpeed, TransparentColorMode = PngTransparentColorMode.Preserve });
        return (s.ToArray(), opaque ? "image/jpeg" : "image/png");
    }
}
