using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace HLExtracteur;

/// <summary>
/// Ecrit un modele importe en FBX binaire 7.4, le format que lit Unreal. Une seule forme, a l'origine, en centimetres, l'axe Y vers le haut :
/// Unreal le tourne lui-meme, et retombe exactement sur les axes du jeu (X, hauteur, Y devient X, Y, Z).
/// </summary>
public static class Fbx
{
    private const int Version = 7400;

    private sealed class Noeud(string nom, params object[] valeurs)
    {
        public readonly string Nom = nom; public readonly object[] Valeurs = valeurs; public readonly List<Noeud> Enfants = [];
        public Noeud Avec(params Noeud[] l) { Enfants.AddRange(l); return this; }

        public void Ecrire(BinaryWriter e, bool dernier)
        {
            var debut = e.BaseStream.Position; e.Write(0); e.Write(Valeurs.Length); e.Write(0); var nom = Encoding.ASCII.GetBytes(Nom); e.Write((byte) nom.Length); e.Write(nom);
            var avant = e.BaseStream.Position; foreach (var v in Valeurs) Valeur(e, v); var apres = e.BaseStream.Position;
            for (var i = 0; i < Enfants.Count; i++) Enfants[i].Ecrire(e, i == Enfants.Count - 1);
            if (Enfants.Count > 0 || Valeurs.Length == 0 && !dernier) e.Write(new byte[13]);
            var fin = e.BaseStream.Position; if (fin > uint.MaxValue) throw new Probleme("Ce modèle est trop lourd pour être converti."); e.BaseStream.Position = debut; e.Write((uint) fin); e.BaseStream.Position = debut + 8; e.Write((uint) (apres - avant)); e.BaseStream.Position = fin;
        }

        private static void Valeur(BinaryWriter e, object v)
        {
            void Suite(char c, int n, byte[] o)
            {
                e.Write((byte) c); e.Write(n); var serre = o;
                if (o.Length > 128) { using var m = new MemoryStream(); using (var z = new ZLibStream(m, CompressionLevel.Fastest, true)) z.Write(o); if (m.Length < o.Length) serre = m.ToArray(); }
                e.Write(ReferenceEquals(serre, o) ? 0 : 1); e.Write(serre.Length); e.Write(serre);
            }
            switch (v)
            {
                case int i: e.Write((byte) 'I'); e.Write(i); break;
                case long l: e.Write((byte) 'L'); e.Write(l); break;
                case double d: e.Write((byte) 'D'); e.Write(d); break;
                case bool b: e.Write((byte) 'C'); e.Write(b); break;
                case string s: { var o = Encoding.UTF8.GetBytes(s); e.Write((byte) 'S'); e.Write(o.Length); e.Write(o); break; }
                case byte[] o: e.Write((byte) 'R'); e.Write(o.Length); e.Write(o); break;
                case double[] t: Suite('d', t.Length, System.Runtime.InteropServices.MemoryMarshal.AsBytes(t.AsSpan()).ToArray()); break;
                case int[] t: Suite('i', t.Length, System.Runtime.InteropServices.MemoryMarshal.AsBytes(t.AsSpan()).ToArray()); break;
                default: throw new InvalidOperationException(v.GetType().Name);
            }
        }
    }

    private static Noeud P(string nom, string genre, string sorte, string drapeau, params object[] v) => new("P", [nom, genre, sorte, drapeau, .. v]);
    private static Noeud Reglages(params Noeud[] l) => new Noeud("Properties70").Avec(l);

    /// <summary>couleurs : teinte de chaque emplacement, pour un materiau de secours. images : son image, ou "".</summary>
    public static void Ecrire(string fichier, string nom, Forme f, IReadOnlyList<(string Nom, float[] Teinte, string Image)> matieres)
    {
        var n = f.Sommets; var (pos, nor, uv, coins, dessus) = (new double[n * 3], new double[f.Indices.Length * 3], new double[n * 2], new int[f.Indices.Length], new int[f.Indices.Length / 3]);
        for (var i = 0; i < pos.Length; i++) pos[i] = f.Positions[i] * 100.0;
        for (var i = 0; i < n; i++) (uv[i * 2], uv[i * 2 + 1]) = (f.Uv[0][i * 2], 1.0 - f.Uv[0][i * 2 + 1]); // le FBX compte du bas de l'image
        for (var i = 0; i < coins.Length; i++) { var s = (int) f.Indices[i]; coins[i] = i % 3 == 2 ? ~s : s; for (var k = 0; k < 3; k++) nor[i * 3 + k] = f.Normales[s * 3 + k]; }
        for (var s = 0; s < f.Sections.Count; s++) Array.Fill(dessus, s, f.Sections[s].Debut / 3, f.Sections[s].Nombre / 3);

        const long forme = 1000, modele = 2000, document = 900; var objets = new Noeud("Objects"); var liens = new Noeud("Connections").Avec(new Noeud("C", "OO", modele, 0L), new Noeud("C", "OO", forme, modele));
        objets.Avec(new Noeud("Geometry", forme, $"{nom}\0\x01Geometry", "Mesh").Avec(
            new Noeud("Properties70"), new Noeud("GeometryVersion", 124), new Noeud("Vertices", pos), new Noeud("PolygonVertexIndex", coins),
            new Noeud("LayerElementNormal", 0).Avec(new Noeud("Version", 101), new Noeud("Name", ""), new Noeud("MappingInformationType", "ByPolygonVertex"), new Noeud("ReferenceInformationType", "Direct"), new Noeud("Normals", nor)),
            new Noeud("LayerElementUV", 0).Avec(new Noeud("Version", 101), new Noeud("Name", "UVMap"), new Noeud("MappingInformationType", "ByPolygonVertex"), new Noeud("ReferenceInformationType", "IndexToDirect"), new Noeud("UV", uv), new Noeud("UVIndex", f.Indices.Select(i => (int) i).ToArray())),
            new Noeud("LayerElementMaterial", 0).Avec(new Noeud("Version", 101), new Noeud("Name", ""), new Noeud("MappingInformationType", "ByPolygon"), new Noeud("ReferenceInformationType", "IndexToDirect"), new Noeud("Materials", dessus)),
            new Noeud("Layer", 0).Avec([new Noeud("Version", 100), .. new[] { "LayerElementNormal", "LayerElementUV", "LayerElementMaterial" }.Select(t => new Noeud("LayerElement").Avec(new Noeud("Type", t), new Noeud("TypedIndex", 0)))])));
        objets.Avec(new Noeud("Model", modele, $"{nom}\0\x01Model", "Mesh").Avec(new Noeud("Version", 232),
            Reglages(P("DefaultAttributeIndex", "int", "Integer", "", 0), P("InheritType", "enum", "", "", 1)), new Noeud("MultiLayer", 0), new Noeud("MultiTake", 0), new Noeud("Shading", true), new Noeud("Culling", "CullingOff")));
        var textures = 0;
        for (var i = 0; i < matieres.Count; i++)
        {
            var (m, t, image) = matieres[i]; var id = 3000L + i; double[] c = [t[0], t[1], t[2]];
            objets.Avec(new Noeud("Material", id, $"{m}\0\x01Material", "").Avec(new Noeud("Version", 102), new Noeud("ShadingModel", "Phong"), new Noeud("MultiLayer", 0),
                Reglages(P("DiffuseColor", "Color", "", "A", c[0], c[1], c[2]), P("DiffuseFactor", "Number", "", "A", 1.0), P("SpecularFactor", "Number", "", "A", .25), P("TransparencyFactor", "Number", "", "A", 0.0), P("Opacity", "double", "Number", "", 1.0), P("ShininessExponent", "Number", "", "A", 10.0))));
            liens.Avec(new Noeud("C", "OO", id, modele)); if (image == "") continue;
            var (tex, court, video) = (4000L + i, Path.GetFileName(image), 5000L + i); textures++;
            objets.Avec(new Noeud("Texture", tex, $"{Path.GetFileNameWithoutExtension(court)}\0\x01Texture", "").Avec(new Noeud("Type", "TextureVideoClip"), new Noeud("Version", 202), new Noeud("TextureName", $"{Path.GetFileNameWithoutExtension(court)}\0\x01Texture"), new Noeud("Media", $"{Path.GetFileNameWithoutExtension(court)}\0\x01Video"),
                new Noeud("FileName", image), new Noeud("RelativeFilename", court), new Noeud("ModelUVTranslation", 0.0, 0.0), new Noeud("ModelUVScaling", 1.0, 1.0), new Noeud("Texture_Alpha_Source", "None"), new Noeud("Cropping", 0, 0, 0, 0)));
            objets.Avec(new Noeud("Video", video, $"{Path.GetFileNameWithoutExtension(court)}\0\x01Video", "Clip").Avec(new Noeud("Type", "Clip"), Reglages(P("Path", "KString", "XRefUrl", "", image)), new Noeud("UseMipMap", 0), new Noeud("Filename", image), new Noeud("RelativeFilename", court)));
            liens.Avec(new Noeud("C", "OP", tex, id, "DiffuseColor"), new Noeud("C", "OO", video, tex));
        }

        var t0 = new DateTime(1970, 1, 1, 10, 0, 0); var auteur = "Atelier de carte"; Noeud Sorte(string g, int combien) => new Noeud("ObjectType", g).Avec(new Noeud("Count", combien));
        List<Noeud> sortes = [Sorte("GlobalSettings", 1), Sorte("Geometry", 1), Sorte("Model", 1), Sorte("Material", matieres.Count)]; if (textures > 0) sortes.AddRange([Sorte("Texture", textures), Sorte("Video", textures)]);
        Noeud[] tout =
        [
            new Noeud("FBXHeaderExtension").Avec(new Noeud("FBXHeaderVersion", 1003), new Noeud("FBXVersion", Version), new Noeud("EncryptionType", 0),
                new Noeud("CreationTimeStamp").Avec(new Noeud("Version", 1000), new Noeud("Year", t0.Year), new Noeud("Month", 1), new Noeud("Day", 1), new Noeud("Hour", 10), new Noeud("Minute", 0), new Noeud("Second", 0), new Noeud("Millisecond", 0)), new Noeud("Creator", auteur)),
            new Noeud("FileId", new byte[] { 0x28, 0xb3, 0x2a, 0xeb, 0xb6, 0x24, 0xcc, 0xc2, 0xbf, 0xc8, 0xb0, 0x2a, 0xa9, 0x2b, 0xfc, 0xf1 }), new Noeud("CreationTime", "1970-01-01 10:00:00:000"), new Noeud("Creator", auteur),
            new Noeud("GlobalSettings").Avec(new Noeud("Version", 1000), Reglages(P("UpAxis", "int", "Integer", "", 1), P("UpAxisSign", "int", "Integer", "", 1), P("FrontAxis", "int", "Integer", "", 2), P("FrontAxisSign", "int", "Integer", "", 1), P("CoordAxis", "int", "Integer", "", 0), P("CoordAxisSign", "int", "Integer", "", 1),
                P("OriginalUpAxis", "int", "Integer", "", -1), P("OriginalUpAxisSign", "int", "Integer", "", 1), P("UnitScaleFactor", "double", "Number", "", 1.0), P("OriginalUnitScaleFactor", "double", "Number", "", 1.0), P("AmbientColor", "ColorRGB", "Color", "", 0.0, 0.0, 0.0), P("DefaultCamera", "KString", "", "", "Producer Perspective"), P("TimeMode", "enum", "", "", 11), P("TimeSpanStart", "KTime", "Time", "", 0L), P("TimeSpanStop", "KTime", "Time", "", 46186158000L), P("CustomFrameRate", "double", "Number", "", 24.0))),
            new Noeud("Documents").Avec(new Noeud("Count", 1), new Noeud("Document", document, "Scene", "Scene").Avec(Reglages(P("SourceObject", "object", "", ""), P("ActiveAnimStackName", "KString", "", "", "")), new Noeud("RootNode", 0L))),
            new Noeud("References"), new Noeud("Definitions").Avec([new Noeud("Version", 100), new Noeud("Count", 3 + matieres.Count + textures * 2), .. sortes]), objets, liens,
        ];
        using var s2 = File.Create(fichier); using var e = new BinaryWriter(s2);
        e.Write(Encoding.ASCII.GetBytes("Kaydara FBX Binary  ")); e.Write(new byte[] { 0, 0x1a, 0 }); e.Write(Version); foreach (var x in tout) x.Ecrire(e, false); e.Write(new byte[13]);
        e.Write(new byte[] { 0xfa, 0xbc, 0xab, 0x09, 0xd0, 0xc8, 0xd4, 0x66, 0xb1, 0x76, 0xfb, 0x83, 0x1c, 0xf7, 0x26, 0x7e }); e.Write(0); var reste = (int) (16 - s2.Position % 16); e.Write(new byte[reste]);
        e.Write(Version); e.Write(new byte[120]); e.Write(new byte[] { 0xf8, 0x5a, 0x8c, 0x6a, 0xde, 0xf5, 0xd9, 0x7e, 0xec, 0xe9, 0x0c, 0xe3, 0x75, 0x8f, 0x29, 0x0b });
    }
}
