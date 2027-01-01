using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HLExtracteur;

/// <summary>Une matiere d'un fichier glTF. Les images sont des numeros dans Glb.Images, -1 : aucune.</summary>
public sealed record MatiereGlb(string Nom, float[] Teinte, int Couleur, int Normale, int Surface, int Lueur, float[] Eclat, float Metal, float Rugosite, string Fond, float Seuil, bool DeuxFaces);

/// <summary>
/// Un modele fait dans Blender ou ailleurs, au format glTF binaire (.glb). Tout ce que contient sa scene est reuni en une seule forme, une section par matiere.
/// Ce format range deja ses axes comme l'Atelier : X, hauteur, Y du jeu, en metres.
/// </summary>
public sealed class Glb
{
    public const int TropDeSommets = 6_000_000;
    public readonly Forme Forme = new();
    public readonly List<MatiereGlb> Matieres = [];
    public readonly List<byte[]> Images = [];
    /// <summary>Ce qu'il vaut mieux savoir avant de s'en servir.</summary>
    public readonly List<string> Notes = [];

    private readonly JsonElement _j;
    private readonly byte[][] _tampons;

    // Ces extensions n'ajoutent que des reglages : les ignorer ne change pas la forme.
    private static readonly Regex Connues = new("^(KHR_materials_\\w+|KHR_texture_transform|KHR_mesh_quantization|KHR_lights_punctual|EXT_texture_webp|KHR_xmp\\w*)$");

    public Glb(byte[] o)
    {
        if (o.Length < 20 || BinaryPrimitives.ReadUInt32LittleEndian(o) != 0x46546C67) throw new Probleme("Ce n'est pas un fichier .glb. Dans Blender : Fichier > Exporter > glTF 2.0, format « glTF binaire (.glb) ».");
        if (BinaryPrimitives.ReadUInt32LittleEndian(o.AsSpan(4)) != 2) throw new Probleme("Ce fichier .glb est d'une version trop ancienne : réexporte-le en glTF 2.0.");
        byte[]? json = null, bin = null;
        for (var i = 12; i + 8 <= o.Length;)
        {
            var (n, genre) = (BinaryPrimitives.ReadUInt32LittleEndian(o.AsSpan(i)), BinaryPrimitives.ReadUInt32LittleEndian(o.AsSpan(i + 4)));
            if (n > o.Length - i - 8) throw new Probleme("Ce fichier .glb est incomplet : réexporte-le.");
            var c = o.AsSpan(i + 8, (int) n).ToArray();
            if (genre == 0x4E4F534A) json ??= c; else if (genre == 0x004E4942) bin ??= c;
            i += 8 + (int) n;
        }
        try { _j = JsonDocument.Parse(json ?? throw new Probleme("Ce fichier .glb est vide.")).RootElement; }
        catch (JsonException) { throw new Probleme("Ce fichier .glb est abîmé : réexporte-le."); }
        foreach (var x in Liste(_j, "extensionsRequired").Select(x => x.GetString() ?? ""))
        {
            if (x is "KHR_draco_mesh_compression" or "EXT_meshopt_compression") throw new Probleme("Ce fichier est compressé, l'Atelier ne sait pas le lire. Dans Blender, à l'export, décoche « Compression » (Données > Maillage), puis recommence.");
            if (x == "KHR_texture_basisu") throw new Probleme("Ses images sont au format KTX2. Réexporte-le avec des images PNG ou JPEG.");
            if (!Connues.IsMatch(x)) throw new Probleme($"Ce fichier demande une fonction que l'Atelier n'a pas : {x}.");
        }
        try
        {
            _tampons = [.. Liste(_j, "buffers").Select((b, i) => Texte(b, "uri") is { } u ? Adresse(u) : i == 0 && bin is not null ? bin : throw new Probleme("Ses données sont dans un autre fichier. Exporte au format « glTF binaire (.glb) », qui range tout ensemble."))];
            LireImages(); LireMatieres(); Assembler();
        }
        catch (Exception e) when (e is InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException or ArgumentException or FormatException or OverflowException) { Serilog.Log.Warning(e, "glb"); throw new Probleme("Ce fichier .glb est abîmé : réexporte-le."); }
    }

    // ---------------------------------------------------------------- lecture du JSON

    private static IEnumerable<JsonElement> Liste(JsonElement e, string k) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var l) && l.ValueKind == JsonValueKind.Array ? l.EnumerateArray() : [];
    private static JsonElement? Objet(JsonElement? e, string k) => e is { ValueKind: JsonValueKind.Object } x && x.TryGetProperty(k, out var v) ? v : null;
    private static string? Texte(JsonElement e, string k) => e.TryGetProperty(k, out var v) ? v.GetString() : null;
    private static int Entier(JsonElement? e, string k, int repli = -1) => Objet(e, k) is { ValueKind: JsonValueKind.Number } v ? v.GetInt32() : repli;
    private static float Nombre(JsonElement? e, string k, float repli) => Objet(e, k) is { ValueKind: JsonValueKind.Number } v ? v.GetSingle() : repli;
    private static float[] Nombres(JsonElement? e, string k, float[] repli) => Objet(e, k) is { ValueKind: JsonValueKind.Array } v && v.GetArrayLength() >= repli.Length ? [.. v.EnumerateArray().Select(x => x.GetSingle())] : repli;
    private static byte[] Adresse(string uri)
    {
        var v = uri.StartsWith("data:", StringComparison.Ordinal) ? uri.IndexOf(";base64,", StringComparison.Ordinal) : -1;
        return v < 0 ? throw new Probleme("Ses données sont dans un autre fichier. Exporte au format « glTF binaire (.glb) », qui range tout ensemble.") : Convert.FromBase64String(uri[(v + 8)..]);
    }
    private ReadOnlySpan<byte> Vue(int numero)
    {
        var v = _j.GetProperty("bufferViews")[numero];
        return _tampons[v.GetProperty("buffer").GetInt32()].AsSpan(Entier(v, "byteOffset", 0), v.GetProperty("byteLength").GetInt32());
    }

    /// <summary>Lit un tableau de nombres, quel que soit le format choisi par le logiciel : reels, entiers ramenes entre 0 et 1, valeurs creuses.</summary>
    private float[] Reels(int numero, int parts)
    {
        var a = _j.GetProperty("accessors")[numero]; var (n, genre, norme) = (a.GetProperty("count").GetInt32(), a.GetProperty("componentType").GetInt32(), a.TryGetProperty("normalized", out var x) && x.GetBoolean());
        var dedans = Texte(a, "type") switch { "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, _ => throw new FormatException("type") };
        if (n < 0 || n > TropDeSommets * 3L) throw new Probleme("Ce modèle est trop lourd pour le jeu. Allège-le dans Blender, avec le modificateur Décimer.");
        var r = new float[n * parts]; if (dedans < parts && parts == 4) for (var i = 3; i < r.Length; i += 4) r[i] = 1;
        void Copier(ReadOnlySpan<byte> d, int pas, int combien, Func<int, int> ou)
        {
            var t = genre switch { 5120 or 5121 => 1, 5122 or 5123 => 2, 5125 or 5126 => 4, _ => throw new FormatException("composant") }; if (pas == 0) pas = t * dedans;
            for (var i = 0; i < combien; i++)
                for (var c = 0; c < Math.Min(parts, dedans); c++)
                {
                    var s = d[(i * pas + c * t)..];
                    r[ou(i) * parts + c] = genre switch
                    {
                        5126 => BinaryPrimitives.ReadSingleLittleEndian(s), 5125 => BinaryPrimitives.ReadUInt32LittleEndian(s),
                        5123 => norme ? BinaryPrimitives.ReadUInt16LittleEndian(s) / 65535f : BinaryPrimitives.ReadUInt16LittleEndian(s), 5122 => norme ? MathF.Max(-1, BinaryPrimitives.ReadInt16LittleEndian(s) / 32767f) : BinaryPrimitives.ReadInt16LittleEndian(s),
                        5121 => norme ? s[0] / 255f : s[0], _ => norme ? MathF.Max(-1, (sbyte) s[0] / 127f) : (sbyte) s[0],
                    };
                }
        }
        if (Entier(a, "bufferView") is >= 0 and var v) Copier(Vue(v)[Entier(a, "byteOffset", 0)..], Entier(_j.GetProperty("bufferViews")[v], "byteStride", 0), n, i => i);
        if (Objet(a, "sparse") is { } creux)
        {
            var (ou, valeurs, m) = (creux.GetProperty("indices"), creux.GetProperty("values"), creux.GetProperty("count").GetInt32());
            var places = Entiers(Vue(ou.GetProperty("bufferView").GetInt32())[Entier(ou, "byteOffset", 0)..], ou.GetProperty("componentType").GetInt32(), m);
            Copier(Vue(valeurs.GetProperty("bufferView").GetInt32())[Entier(valeurs, "byteOffset", 0)..], 0, m, i => (int) places[i]);
        }
        return r;
    }
    private static uint[] Entiers(ReadOnlySpan<byte> d, int genre, int n)
    {
        var r = new uint[n];
        for (var i = 0; i < n; i++) r[i] = genre switch { 5121 => d[i], 5123 => BinaryPrimitives.ReadUInt16LittleEndian(d[(i * 2)..]), 5125 => BinaryPrimitives.ReadUInt32LittleEndian(d[(i * 4)..]), _ => throw new FormatException("indices") };
        return r;
    }

    // ---------------------------------------------------------------- images et matieres

    private void LireImages()
    {
        foreach (var i in Liste(_j, "images")) Images.Add(Texte(i, "uri") is { } u ? Adresse(u) : Vue(i.GetProperty("bufferView").GetInt32()).ToArray());
    }

    private int ImageDe(JsonElement? t)
    {
        if (Entier(t, "index") is not (>= 0 and var n)) return -1;
        var x = _j.GetProperty("textures")[n]; var i = Entier(x, "source"); if (i < 0) i = Entier(Objet(Objet(x, "extensions"), "EXT_texture_webp"), "source");
        return i >= 0 && i < Images.Count ? i : -1;
    }

    private void LireMatieres()
    {
        foreach (var m in Liste(_j, "materials"))
        {
            var p = Objet(m, "pbrMetallicRoughness"); var ext = Objet(m, "extensions"); var vieux = Objet(ext, "KHR_materials_pbrSpecularGlossiness");
            var teinte = vieux is null ? Nombres(p, "baseColorFactor", [1, 1, 1, 1]) : Nombres(vieux, "diffuseFactor", [1, 1, 1, 1]); var couleur = ImageDe(vieux is null ? Objet(p, "baseColorTexture") : Objet(vieux, "diffuseTexture"));
            var eclat = Nombres(m, "emissiveFactor", [0, 0, 0]); var force = Nombre(Objet(ext, "KHR_materials_emissive_strength"), "emissiveStrength", 1);
            // Un verre de Blender sort « opaque » avec un reglage de transmission : on le montre transparent.
            var verre = Nombre(Objet(ext, "KHR_materials_transmission"), "transmissionFactor", 0); var fond = (Objet(m, "alphaMode")?.GetString() ?? "OPAQUE") switch { "MASK" => "masque", "BLEND" => "transparent", _ => verre > .3f ? "transparent" : "opaque" }; if (fond == "transparent" && verre > .3f) teinte[3] = MathF.Min(teinte[3], .35f);
            Matieres.Add(new MatiereGlb(Texte(m, "name") ?? "", teinte, couleur, ImageDe(Objet(m, "normalTexture")), vieux is null ? ImageDe(Objet(p, "metallicRoughnessTexture")) : -1, ImageDe(Objet(m, "emissiveTexture")), [eclat[0] * force, eclat[1] * force, eclat[2] * force],
                vieux is null ? Nombre(p, "metallicFactor", 1) : 0, vieux is null ? Nombre(p, "roughnessFactor", 1) : 1 - Nombre(vieux, "glossinessFactor", 1), fond, Nombre(m, "alphaCutoff", .5f), Objet(m, "doubleSided")?.GetBoolean() == true));
        }
    }

    // ---------------------------------------------------------------- forme

    private sealed class Tas { public readonly List<float> P = [], N = [], U = []; public readonly List<uint> I = []; }

    private void Assembler()
    {
        var tas = new SortedDictionary<int, Tas>(); var noeuds = Liste(_j, "nodes").ToArray(); var maillages = Liste(_j, "meshes").ToArray(); var (os, sansUv, peint, total) = (false, false, false, 0L);
        var racines = Liste(_j, "scenes").ElementAtOrDefault(Entier(_j, "scene", 0)) is { ValueKind: JsonValueKind.Object } scene ? Liste(scene, "nodes").Select(x => x.GetInt32()).ToList()
            : Enumerable.Range(0, noeuds.Length).Except(noeuds.SelectMany(x => Liste(x, "children").Select(c => c.GetInt32()))).ToList();
        var poses = new List<(JsonElement M, Matrix4x4 T, bool Aide)>();
        void Descendre(int i, Matrix4x4 parent, int fond)
        {
            if (fond > 200) throw new FormatException("noeuds en boucle");
            var x = noeuds[i]; var t = Pose(x) * parent; var nom = Texte(x, "name") ?? "";
            if (Entier(x, "mesh") is >= 0 and var m) { os |= Entier(x, "skin") >= 0; poses.Add((maillages[m], t, Regex.IsMatch(nom, "^(UCX|UBX|USP|UCP|COL)_", RegexOptions.IgnoreCase))); }
            foreach (var c in Liste(x, "children")) Descendre(c.GetInt32(), t, fond + 1);
        }
        foreach (var i in racines) Descendre(i, Matrix4x4.Identity, 0);
        if (poses.Any(p => !p.Aide) && poses.RemoveAll(p => p.Aide) is > 0 and var aides) Notes.Add($"{aides} forme{(aides > 1 ? "s" : "")} de collision (nom en UCX_ ou COL_) laissée{(aides > 1 ? "s" : "")} de côté.");
        foreach (var (m, t, _) in poses)
            foreach (var p in Liste(m, "primitives"))
            {
                var mode = Entier(p, "mode", 4); var a = p.GetProperty("attributes"); if (mode is < 4 or > 6 || Entier(a, "POSITION") < 0) continue;
                var matiere = Entier(p, "material"); if (matiere >= Matieres.Count) matiere = -1;
                var pos = Reels(Entier(a, "POSITION"), 3); var n = pos.Length / 3; if (n < 3) continue; if ((total += n) > TropDeSommets) throw new Probleme("Ce modèle est trop lourd pour le jeu. Allège-le dans Blender, avec le modificateur Décimer.");
                uint[] brut; if (Entier(p, "indices") is >= 0 and var ii) { var acces = _j.GetProperty("accessors")[ii]; brut = Entiers(Vue(acces.GetProperty("bufferView").GetInt32())[Entier(acces, "byteOffset", 0)..], acces.GetProperty("componentType").GetInt32(), acces.GetProperty("count").GetInt32()); } else brut = [.. Enumerable.Range(0, n).Select(i => (uint) i)];
                if (Array.Exists(brut, i => i >= n)) throw new FormatException("indice hors du modele");
                var tri = new List<uint>(); if (mode == 4) tri.AddRange(brut[..(brut.Length / 3 * 3)]); else for (var i = 0; i + 2 < brut.Length; i++) { if (mode == 6) { tri.Add(brut[0]); tri.Add(brut[i + 1]); tri.Add(brut[i + 2]); } else { tri.Add(brut[i]); tri.Add(brut[i + 1 + (i & 1)]); tri.Add(brut[i + 2 - (i & 1)]); } }
                if (t.GetDeterminant() < 0) for (var i = 0; i < tri.Count; i += 3) (tri[i + 1], tri[i + 2]) = (tri[i + 2], tri[i + 1]); // objet en miroir
                var nor = Entier(a, "NORMAL") is >= 0 and var k ? Reels(k, 3) : null;
                var image = ImageUv(matiere); var canal = Entier(Objet(image, "extensions") is { } e && Objet(e, "KHR_texture_transform") is { } tt && Entier(tt, "texCoord") >= 0 ? tt : image, "texCoord", 0);
                var uv = Entier(a, $"TEXCOORD_{canal}") is >= 0 and var u ? Reels(u, 2) : Entier(a, "TEXCOORD_0") is >= 0 and var u0 ? Reels(u0, 2) : null;
                if (uv is null && matiere >= 0 && Matieres[matiere].Couleur >= 0) sansUv = true; if (uv is not null) Transformer(uv, Objet(Objet(image, "extensions"), "KHR_texture_transform"));
                if (Entier(a, "COLOR_0") is >= 0 and var c0 && (matiere < 0 || Matieres[matiere].Couleur < 0) && Peint(Reels(c0, 4)) is { } moyenne) { peint = true; matiere = Teindre(matiere, moyenne); }
                if (!tas.TryGetValue(matiere, out var s)) tas[matiere] = s = new();
                Ranger(s, pos, nor, uv, tri, t);
            }
        var f = Forme; var (fp, fn, fu, fi, debut) = (new List<float>(), new List<float>(), new List<float>(), new List<uint>(), 0u);
        foreach (var (matiere, s) in tas)
        {
            if (s.I.Count == 0) continue;
            f.Sections.Add(new Section(fi.Count, s.I.Count, $"{matiere}", $"{f.Sections.Count}")); fp.AddRange(s.P); fn.AddRange(s.N); fu.AddRange(s.U); foreach (var i in s.I) fi.Add(i + debut); debut += (uint) (s.P.Count / 3);
        }
        if (fi.Count == 0) throw new Probleme("Ce fichier ne contient aucun modèle. Dans Blender, sélectionne ton objet, puis exporte avec « Objets sélectionnés » coché.");
        if (f.Sections.Count > 64) throw new Probleme($"Ce modèle a {f.Sections.Count} matières, 64 au plus. Réunis-en quelques-unes dans Blender.");
        (f.Positions, f.Normales, f.Indices) = ([.. fp], [.. fn], [.. fi]); f.Uv.Add([.. fu]);
        if (f.Positions.Any(v => !float.IsFinite(v))) throw new FormatException("position invalide");
        if (sansUv) Notes.Add("Une partie n'a pas de dépliage UV : son image ne s'affichera pas bien.");
        if (os) Notes.Add("Il a un squelette : l'Atelier le prend immobile, dans sa pose de repos.");
        if (Liste(_j, "animations").Any()) Notes.Add("Ses animations ne sont pas reprises. Pour le faire bouger, place-le puis crée une scène.");
        if (peint) Notes.Add("Il est peint sommet par sommet, sans image : l'Atelier en garde la couleur moyenne. Pour tout garder, fais cuire la couleur dans une image, dans Blender.");
        // Sans matiere, la sienne est grise, comme dans Blender.
    }

    private static Matrix4x4 Pose(JsonElement x)
    {
        var m = Nombres(x, "matrix", []); if (m.Length == 16) return new(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15]);
        var (t, r, s) = (Nombres(x, "translation", [0, 0, 0]), Nombres(x, "rotation", [0, 0, 0, 1]), Nombres(x, "scale", [1, 1, 1]));
        return Matrix4x4.CreateScale(s[0], s[1], s[2]) * Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(new(r[0], r[1], r[2], r[3]))) * Matrix4x4.CreateTranslation(t[0], t[1], t[2]);
    }

    /// <summary>L'image dont le depliage compte : la couleur, sinon le relief.</summary>
    private JsonElement? ImageUv(int matiere)
    {
        if (matiere < 0 || Liste(_j, "materials").ElementAtOrDefault(matiere) is not { ValueKind: JsonValueKind.Object } m) return null;
        return Objet(Objet(Objet(m, "extensions"), "KHR_materials_pbrSpecularGlossiness"), "diffuseTexture") ?? Objet(Objet(m, "pbrMetallicRoughness"), "baseColorTexture") ?? Objet(m, "normalTexture") ?? Objet(m, "emissiveTexture");
    }
    private static void Transformer(float[] uv, JsonElement? t)
    {
        if (t is null) return; var (d, e, r) = (Nombres(t, "offset", [0, 0]), Nombres(t, "scale", [1, 1]), Nombre(t, "rotation", 0)); var (c, s) = (MathF.Cos(r), MathF.Sin(r));
        for (var i = 0; i < uv.Length; i += 2) { var (u, v) = (uv[i] * e[0], uv[i + 1] * e[1]); (uv[i], uv[i + 1]) = (c * u + s * v + d[0], c * v - s * u + d[1]); }
    }
    private static float[]? Peint(float[] c)
    {
        var s = new double[3]; var n = c.Length / 4; if (n == 0) return null; for (var i = 0; i < n; i++) for (var k = 0; k < 3; k++) s[k] += c[i * 4 + k];
        return s.All(v => v / n > .98) ? null : [(float) (s[0] / n), (float) (s[1] / n), (float) (s[2] / n)];
    }
    private int Teindre(int matiere, float[] c)
    {
        var m = matiere >= 0 ? Matieres[matiere] : new MatiereGlb("", [1, 1, 1, 1], -1, -1, -1, -1, [0, 0, 0], 0, .8f, "opaque", .5f, false); var t = m with { Teinte = [m.Teinte[0] * c[0], m.Teinte[1] * c[1], m.Teinte[2] * c[2], m.Teinte[3]] };
        for (var i = 0; i < Matieres.Count; i++) if (Matieres[i].Nom == t.Nom && Matieres[i].Teinte.Zip(t.Teinte).All(x => MathF.Abs(x.First - x.Second) < .02f) && Matieres[i].Fond == t.Fond) return i;
        if (Matieres.Count >= 48) return matiere; Matieres.Add(t); return Matieres.Count - 1;
    }

    private static void Ranger(Tas s, float[] pos, float[]? nor, float[]? uv, List<uint> tri, Matrix4x4 t)
    {
        var debut = (uint) (s.P.Count / 3); Vector3 P(uint i) => Vector3.Transform(new Vector3(pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2]), t);
        void Un(Vector3 p, Vector3 n, uint i) { s.P.Add(p.X); s.P.Add(p.Y); s.P.Add(p.Z); s.N.Add(n.X); s.N.Add(n.Y); s.N.Add(n.Z); s.U.Add(uv is null ? 0 : uv[i * 2]); s.U.Add(uv is null ? 0 : uv[i * 2 + 1]); }
        static Vector3 Droit(Vector3 v) { var l = v.Length(); return l > 1e-12f && float.IsFinite(l) ? v / l : Vector3.UnitY; }
        if (nor is null)
        {
            // Sans normales, le format veut des faces plates.
            for (var i = 0; i + 2 < tri.Count; i += 3) { var (a, b, c) = (P(tri[i]), P(tri[i + 1]), P(tri[i + 2])); var n = Droit(Vector3.Cross(b - a, c - a)); Un(a, n, tri[i]); Un(b, n, tri[i + 1]); Un(c, n, tri[i + 2]); for (var k = 0u; k < 3; k++) s.I.Add(debut + (uint) i + k); }
            return;
        }
        if (!Matrix4x4.Invert(t, out var inverse)) inverse = Matrix4x4.Identity; var droite = Matrix4x4.Transpose(inverse);
        for (var i = 0u; i < pos.Length / 3; i++) Un(P(i), Droit(Vector3.TransformNormal(new(nor[i * 3], nor[i * 3 + 1], nor[i * 3 + 2]), droite)), i);
        foreach (var i in tri) s.I.Add(debut + i);
    }
}
