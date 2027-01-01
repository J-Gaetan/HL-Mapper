using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.StaticMesh;
using CUE4Parse.UE4.Assets.Objects;
using CUE4Parse.UE4.Objects.Core.Math;
using CUE4Parse.UE4.Objects.PhysicsEngine;
using CUE4Parse.UE4.Objects.UObject;
using CUE4Parse_Conversion.Dto;

namespace HLExtracteur;

public sealed record Section(int Debut, int Nombre, string Matiere, string Nom)
{
    /// <summary>Certains materiaux servent a tous les modeles lointains du chateau : ils rangent cinquante images, et le rouge des sommets dit laquelle prendre. Ecrit "chemin@7".</summary>
    public static bool Range(string matiere) => matiere.Contains("/Proxies/MI_MaskedProxies", StringComparison.OrdinalIgnoreCase);

    /// <summary>La matiere a montrer quand l'objet en redit une : un materiau range garde le numero de l'image, connu du seul modele.</summary>
    public static string Choisir(string matiere, string? habit) => habit is null ? matiere : matiere.IndexOf('@') is >= 0 and var a && Range(habit) ? habit + matiere[a..] : habit;
}

/// <summary>Geometrie prete a afficher : metres, axes glTF (X, Z, Y du jeu).</summary>
public sealed class Forme
{
    public float[] Positions = [];
    public float[] Normales = [];
    public float[] Tangentes = [];
    public List<float[]> Uv = [];
    /// <summary>Peinture des sommets, quatre octets chacun : rouge, vert, bleu, alpha. Elle dit ou passent la mousse ou la seconde brique. Vide : tout blanc, comme le jeu.</summary>
    public byte[] Couleurs = [];
    public uint[] Indices = [];
    public List<Section> Sections = [];

    public int Sommets => Positions.Length / 3;

    /// <summary>detail : 0 le plus fin, 1 moyen, 2 leger. Un modele qui a moins de niveaux donne son dernier.</summary>
    public static Forme De(StaticMeshDto dto, int detail = 0) => De(dto, detail, v => (v.Position, v.Normal, v.Tangent, v.Uv));

    public static Forme De(SkeletalMeshDto dto, int detail = 0) => De(dto, detail, v => (v.Position, v.Normal, v.Tangent, v.Uv));

    private static Forme De<T>(MeshDto<T> dto, int detail, Func<T, (FVector Position, FVector4 Normal, FVector4 Tangent, CUE4Parse.UE4.Objects.Meshes.FMeshUVFloat Uv)> sommet) where T : struct, CUE4Parse_Conversion.Dto.IMeshVertex
    {
        if (dto.LODs.Count == 0) throw new InvalidDataException("modele sans geometrie");
        var lod = dto.LODs[Math.Min(detail, dto.LODs.Count - 1)];
        var n = lod.Vertices.Length;
        var f = new Forme { Positions = new float[n * 3], Normales = new float[n * 3], Tangentes = new float[n * 4] };
        for (var c = 0; c <= lod.ExtraUvs.Length; c++) f.Uv.Add(new float[n * 2]);
        for (var i = 0; i < n; i++)
        {
            var v = sommet(lod.Vertices[i]);
            f.Positions[i * 3] = v.Position.X / 100; f.Positions[i * 3 + 1] = v.Position.Z / 100; f.Positions[i * 3 + 2] = v.Position.Y / 100;
            Unitaire(f.Normales, i * 3, v.Normal.X, v.Normal.Z, v.Normal.Y, 1);
            Unitaire(f.Tangentes, i * 4, v.Tangent.X, v.Tangent.Z, v.Tangent.Y, 0);
            f.Tangentes[i * 4 + 3] = v.Normal.W < 0 ? 1 : -1; // l'echange d'axes inverse le sens de la bitangente
            f.Uv[0][i * 2] = v.Uv.U; f.Uv[0][i * 2 + 1] = v.Uv.V;
            for (var c = 0; c < lod.ExtraUvs.Length; c++) { f.Uv[c + 1][i * 2] = lod.ExtraUvs[c][i].U; f.Uv[c + 1][i * 2 + 1] = lod.ExtraUvs[c][i].V; }
        }
        if (lod.VertexColors is { Length: > 0 } peints && peints[0].Colors is { } teintes && teintes.Length >= n && Array.Exists(teintes, c => (c.R & c.G & c.B & c.A) != 255))
        {
            f.Couleurs = new byte[n * 4];
            for (var i = 0; i < n; i++) { var c = teintes[i]; (f.Couleurs[i * 4], f.Couleurs[i * 4 + 1], f.Couleurs[i * 4 + 2], f.Couleurs[i * 4 + 3]) = (c.R, c.G, c.B, c.A); }
        }
        // Le jeu tourne ses triangles dans l'autre sens, l'echange d'axes les remet a l'endroit.
        f.Indices = lod.Indices;
        foreach (var s in lod.Sections)
        {
            if (s.NumFaces <= 0 || s.FirstIndex + s.NumFaces * 3 > lod.Indices.Length) continue;
            var m = s.MaterialIndex >= 0 && s.MaterialIndex < dto.Materials.Length ? dto.Materials[s.MaterialIndex] : default;
            f.Sections.Add(new Section(s.FirstIndex, s.NumFaces * 3, m.Material is { IsNull: false } p ? Jeu.CheminAsset(p) : "", $"{Math.Max(0, s.MaterialIndex)}"));
        }
        if (f.Sections.Count == 0) throw new InvalidDataException("modele sans geometrie");
        if (f.Couleurs.Length > 0) f.Ranger();
        return f;
    }

    /// <summary>Separe les morceaux d'un modele lointain selon l'image que le rouge de leurs sommets designe.</summary>
    private void Ranger()
    {
        for (var i = 0; i < Sections.Count; i++)
        {
            var s = Sections[i]; if (!Section.Range(s.Matiere)) continue;
            var par = new SortedDictionary<int, List<uint>>();
            for (var t = s.Debut; t + 2 < s.Debut + s.Nombre; t += 3) { var n = (int) Couleurs[Indices[t] * 4]; if (!par.TryGetValue(n, out var l)) par[n] = l = []; l.Add(Indices[t]); l.Add(Indices[t + 1]); l.Add(Indices[t + 2]); }
            var d = s.Debut; var neuves = new List<Section>(); if (par.Count > 1) Indices = [.. Indices];
            foreach (var (n, l) in par) { l.CopyTo(Indices, d); neuves.Add(new Section(d, l.Count, $"{s.Matiere}@{n}", s.Nom)); d += l.Count; }
            Sections.RemoveAt(i); Sections.InsertRange(i, neuves); i += neuves.Count - 1;
        }
    }

    /// <summary>
    /// Une dalle de terrain, dans son propre repere. La bibliotheque y ajoute la place de la dalle dans le terrain, que notre
    /// position contient deja : sans la retirer, chaque dalle serait decalee deux fois.
    /// </summary>
    public static Forme DuSol(CUE4Parse.UE4.Assets.Exports.Component.Landscape.ULandscapeComponent dalle)
    {
        using var dto = new LandscapeMeshDto(dalle);
        var f = De(dto);
        var p = dalle.GetRelativeLocation();
        for (var i = 0; i < f.Positions.Length; i += 3) { f.Positions[i] -= p.X / 100; f.Positions[i + 1] -= p.Z / 100; f.Positions[i + 2] -= p.Y / 100; }
        return f;
    }

    /// <summary>Applique des materiaux remplaces : "0=/Game/...|2=/Game/...".</summary>
    public Forme Habiller(string habits)
    {
        foreach (var h in habits.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(h => h.Split('=', 2)))
            Sections = [.. Sections.Select(s => s.Nom == h[0] ? s with { Matiere = Section.Choisir(s.Matiere, h[1]) } : s)];
        return this;
    }

    /// <summary>Couleur moyenne de la peinture, un chiffre de 0 a F pour rouge, vert, bleu et alpha.</summary>
    public string Peinture()
    {
        if (Couleurs.Length == 0) return "FFFF";
        var s = new long[4]; for (var i = 0; i < Couleurs.Length; i++) s[i & 3] += Couleurs[i];
        return string.Concat(s.Select(v => ((int) Math.Round(v / 17.0 / Sommets)).ToString("X")));
    }

    private static void Unitaire(float[] t, int i, float x, float y, float z, float repli)
    {
        var l = MathF.Sqrt(x * x + y * y + z * z);
        if (l < 1e-6f || !float.IsFinite(l)) { t[i] = 0; t[i + 1] = repli; t[i + 2] = 0; if (repli == 0) t[i] = 1; return; }
        t[i] = x / l; t[i + 1] = y / l; t[i + 2] = z / l;
    }

    public float[][]? Boite()
    {
        if (Sommets == 0) return null;
        var (mi, ma) = (new[] { float.MaxValue, float.MaxValue, float.MaxValue }, new[] { float.MinValue, float.MinValue, float.MinValue });
        for (var i = 0; i < Positions.Length; i++) { var a = i % 3; if (Positions[i] < mi[a]) mi[a] = Positions[i]; if (Positions[i] > ma[a]) ma[a] = Positions[i]; }
        return [mi, ma];
    }

    /// <summary>
    /// Format lu par la page : taille du JSON, JSON, puis positions (reels), normales (4 octets signes), UV (reels), peinture (4 octets, si le JSON le dit) et indices (16 bits si possible), chacun aligne sur 4 octets.
    /// d : niveau de detail contenu ici, sur dn niveaux qui existent.
    /// </summary>
    public byte[] Octets(object? infos = null, int d = 0, int dn = 1, float[][]? boite = null)
    {
        boite ??= Boite();
        var petits = Sommets <= 65535;
        var json = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
        {
            sommets = Sommets, indices = Indices.Length, uv = Uv.Count > 0, peints = Couleurs.Length > 0, infos, d, dn, petits, boite,
            sections = Sections.Select(s => new { d = s.Debut, n = s.Nombre, m = s.Matiere, i = int.TryParse(s.Nom, out var i) ? i : -1 }),
        });
        var vide = (4 - json.Length % 4) % 4;
        using var m = new MemoryStream();
        using var e = new BinaryWriter(m);
        e.Write(json.Length + vide);
        e.Write(json);
        for (var i = 0; i < vide; i++) e.Write((byte) ' ');
        e.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(Positions.AsSpan()));
        for (var i = 0; i < Normales.Length; i += 3)
        {
            for (var k = 0; k < 3; k++) e.Write((sbyte) Math.Clamp(MathF.Round(Normales[i + k] * 127), -127, 127));
            e.Write((byte) 0);
        }
        if (Uv.Count > 0) e.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(Uv[0].AsSpan()));
        e.Write(Couleurs);
        if (petits) { foreach (var i in Indices) e.Write((ushort) i); if (Indices.Length % 2 == 1) e.Write((ushort) 0); }
        else e.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(Indices.AsSpan()));
        e.Flush();
        return m.ToArray();
    }
}

/// <summary>Formes de collision enregistrees avec un modele : boites, spheres, capsules, enveloppes, ou le modele lui-meme.</summary>
public static class Collisions
{
    public static (Forme? Forme, string Genre) De(UStaticMesh mesh)
    {
        if (mesh.BodySetup is not { IsNull: false } p || p.Load<UBodySetup>() is not { } corps) return (null, "aucune");
        // Le modele peut declarer lui-meme qu'il ne bloque rien.
        if (corps.TryGetValue(out FStructFallback defaut, "DefaultInstance") && !Bloque(defaut)) return (null, "aucune");
        var regle = corps.TryGetValue(out FName r, "CollisionTraceFlag") ? r.Text : "";
        var exact = regle.EndsWith("UseComplexAsSimple", StringComparison.Ordinal);
        var g = corps.AggGeom;
        var c = new Constructeur();
        if (!exact && g is not null)
        {
            foreach (var b in g.BoxElems) c.Boite(b.Center, b.Rotation, b.X / 2, b.Y / 2, b.Z / 2);
            foreach (var s in g.SphereElems) c.Capsule(s.Center, FRotator.ZeroRotator, s.Radius, 0);
            foreach (var s in g.SphylElems) c.Capsule(s.Center, s.Rotation, s.Radius, s.Length);
            foreach (var x in g.ConvexElems) c.Enveloppe(x);
        }
        if (exact)
        {
            // Le modele sert lui-meme de collision, triangle par triangle : sols et escaliers "_COL" du jeu.
            using var dto = new StaticMeshDto(mesh, CUE4Parse_Conversion.Options.EMeshQuality.Highest);
            return (Forme.De(dto), "precise");
        }
        // Sans forme simple, un joueur passe au travers : feuilles, tuiles, vitres...
        return c.Vide ? (null, "aucune") : (c.Finir(), "simple");
    }

    /// <summary>Lit un bloc BodyInstance : faux si les collisions y sont coupees.</summary>
    public static bool Bloque(FStructFallback corps)
    {
        var actif = corps.TryGetValue(out FName a, "CollisionEnabled") ? a.Text : "";
        var profil = corps.TryGetValue(out FName b, "CollisionProfileName") ? b.Text : "";
        return !actif.EndsWith("NoCollision", StringComparison.Ordinal) && profil != "NoCollision" && !profil.StartsWith("OverlapOnly", StringComparison.Ordinal);
    }

    private sealed class Constructeur
    {
        private readonly List<float> _p = [];
        private readonly List<uint> _i = [];
        public bool Vide => _i.Count == 0;

        private uint Point(FVector v)
        {
            _p.Add(v.X / 100); _p.Add(v.Z / 100); _p.Add(v.Y / 100);
            return (uint) (_p.Count / 3 - 1);
        }

        private void Face(uint a, uint b, uint c) { _i.Add(a); _i.Add(b); _i.Add(c); }

        public void Boite(FVector centre, FRotator rotation, float x, float y, float z)
        {
            var t = new FTransform(rotation, centre, FVector.OneVector);
            var s = new uint[8];
            for (var i = 0; i < 8; i++) s[i] = Point(t.TransformPosition(new FVector((i & 1) != 0 ? x : -x, (i & 2) != 0 ? y : -y, (i & 4) != 0 ? z : -z)));
            foreach (var (a, b, c, d) in new[] { (0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3) }) { Face(s[a], s[b], s[c]); Face(s[a], s[c], s[d]); }
        }

        public void Capsule(FVector centre, FRotator rotation, float rayon, float longueur)
        {
            const int tours = 14, etages = 5;
            var t = new FTransform(rotation, centre, FVector.OneVector);
            var debut = (uint) (_p.Count / 3);
            for (var e = 0; e <= 2 * etages + 1; e++)
            {
                var haut = e > etages;
                var angle = (haut ? e - 1 : e) * MathF.PI / (2 * etages) - MathF.PI / 2;
                for (var k = 0; k < tours; k++)
                {
                    var a = k * 2 * MathF.PI / tours;
                    Point(t.TransformPosition(new FVector(MathF.Cos(angle) * MathF.Cos(a) * rayon, MathF.Cos(angle) * MathF.Sin(a) * rayon, MathF.Sin(angle) * rayon + (haut ? longueur : -longueur) / 2)));
                }
            }
            for (uint e = 0; e <= 2 * etages; e++)
                for (uint k = 0; k < tours; k++)
                {
                    uint a = debut + e * tours + k, b = debut + e * tours + (k + 1) % tours, c = a + tours, d = b + tours;
                    Face(a, d, b); Face(a, c, d);
                }
        }

        public void Enveloppe(FKConvexElem x)
        {
            if (x.VertexData.Length < 4) return;
            // Les sommets sont deja dans le repere du modele quand la transformation enregistree est vide.
            var t = x.Transform.Scale3D.SizeSquared() < 1e-6f ? FTransform.Identity : x.Transform;
            var debut = (uint) (_p.Count / 3);
            foreach (var v in x.VertexData) Point(t.TransformPosition(v));
            for (var i = 0; i + 2 < x.IndexData.Length; i += 3)
                if (x.IndexData[i] < x.VertexData.Length && x.IndexData[i + 1] < x.VertexData.Length && x.IndexData[i + 2] < x.VertexData.Length)
                    Face(debut + (uint) x.IndexData[i], debut + (uint) x.IndexData[i + 1], debut + (uint) x.IndexData[i + 2]);
        }

        public Forme Finir()
        {
            // Sommets separes par face : des aretes nettes, lisibles a l'ecran.
            var p = new float[_i.Count * 3];
            var n = new float[_i.Count * 3];
            for (var i = 0; i < _i.Count; i++) for (var k = 0; k < 3; k++) p[i * 3 + k] = _p[(int) _i[i] * 3 + k];
            for (var i = 0; i < p.Length; i += 9)
            {
                var (ux, uy, uz) = (p[i + 3] - p[i], p[i + 4] - p[i + 1], p[i + 5] - p[i + 2]);
                var (vx, vy, vz) = (p[i + 6] - p[i], p[i + 7] - p[i + 1], p[i + 8] - p[i + 2]);
                for (var k = 0; k < 3; k++) Unitaire(n, i + k * 3, uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx, 1);
            }
            return new Forme { Positions = p, Normales = n, Indices = Enumerable.Range(0, _i.Count).Select(i => (uint) i).ToArray(), Sections = [new Section(0, _i.Count, "", "0")] };
        }

        private static void Unitaire(float[] t, int i, float x, float y, float z, float repli)
        {
            var l = MathF.Sqrt(x * x + y * y + z * z);
            if (l < 1e-9f) { t[i + 1] = repli; return; }
            t[i] = x / l; t[i + 1] = y / l; t[i + 2] = z / l;
        }
    }
}
