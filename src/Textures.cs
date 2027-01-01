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
    public (byte[] Octets, string Type) Couleur(Matiere m, int maximum)
    {
        using var image = Image(m.Couleur, m.Cadre is null ? maximum : 4096);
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
        if (m.Peinte)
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
        var opaque = m.Fond == "opaque" || m.Opacite == "";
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
        return Coder(image, opaque);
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
