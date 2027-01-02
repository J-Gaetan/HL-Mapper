namespace HLExtracteur;

/// <summary>
/// Les collisions d'un modele importe, au format de Chaos, le moteur physique du jeu : on marche dessus et on s'y cogne triangle par triangle.
/// L'Unreal du commerce ecrit les siennes pour PhysX, un autre moteur : le jeu planterait en les lisant.
/// </summary>
public static class Chocs
{
    private const int ParFeuille = 12, Profondeur = 16; // comme le jeu
    private sealed record Noeud(float[] A, float[] B, int Un, int Deux, bool Feuille);

    public static byte[] Ecrire(Forme f)
    {
        // Centimetres, axes du jeu. Les sommets au meme endroit n'en font qu'un, et les triangles vides s'en vont.
        var points = new List<(float X, float Y, float Z)>(); var rangs = new Dictionary<(float, float, float), int>(); var qui = new int[f.Positions.Length / 3];
        for (var i = 0; i < qui.Length; i++) { var p = (X: f.Positions[3 * i] * 100, Y: f.Positions[3 * i + 2] * 100, Z: f.Positions[3 * i + 1] * 100); if (!rangs.TryGetValue(p, out var r)) { rangs[p] = r = points.Count; points.Add(p); } qui[i] = r; }
        var faces = new List<(int A, int B, int C)>();
        for (var i = 0; i + 2 < f.Indices.Length; i += 3) { var (a, b, c) = (qui[f.Indices[i]], qui[f.Indices[i + 1]], qui[f.Indices[i + 2]]); if (a != b && b != c && a != c && Aire(points[a], points[b], points[c]) > 1e-4f) faces.Add((b, a, c)); } // le jeu les tourne dans l'autre sens que ses images
        using var m = new MemoryStream(); using var w = new BinaryWriter(m); void E(params int[] l) { foreach (var v in l) w.Write(v); } void R(float[] l) { foreach (var v in l) w.Write(v); }
        E(4, 0); if (faces.Count == 0) { E(0, 0, 0, 0, 0); w.Flush(); return m.ToArray(); } // rien de solide
        E(1, 1, 0); w.Write((byte) 11); E(0, 0); w.Write((byte) 11); E(1, points.Count); foreach (var p in points) { w.Write(p.X); w.Write(p.Y); w.Write(p.Z); }
        var large = points.Count > ushort.MaxValue; E(large ? 1 : 0, faces.Count); foreach (var (a, b, c) in faces) if (large) E(a, b, c); else { w.Write((ushort) a); w.Write((ushort) b); w.Write((ushort) c); }

        var boites = new float[faces.Count][]; for (var i = 0; i < boites.Length; i++) { var (a, b, c) = (points[faces[i].A], points[faces[i].B], points[faces[i].C]); boites[i] = [Min(a.X, b.X, c.X), Min(a.Y, b.Y, c.Y), Min(a.Z, b.Z, c.Z), Max(a.X, b.X, c.X), Max(a.Y, b.Y, c.Y), Max(a.Z, b.Z, c.Z)]; }
        var tous = Enumerable.Range(0, faces.Count).ToArray(); R(Autour(boites, tous));
        // L'arbre qui evite de regarder tous les triangles : chaque noeud coupe les siens en deux, par le milieu de leur plus grand cote.
        var noeuds = new List<Noeud?> { null }; var feuilles = new List<int[]>(); var attente = new Queue<(int N, int[] L, int P)>([(0, tous, 0)]); float[] rien = [float.MaxValue, float.MaxValue, float.MaxValue, -float.MaxValue, -float.MaxValue, -float.MaxValue];
        while (attente.TryDequeue(out var t))
        {
            if (t.L.Length <= ParFeuille || t.P >= Profondeur) { noeuds[t.N] = new(rien, rien, feuilles.Count, -1, true); feuilles.Add(t.L); continue; }
            var b = Autour(boites, t.L); var axe = b[3] - b[0] >= b[4] - b[1] && b[3] - b[0] >= b[5] - b[2] ? 0 : b[4] - b[1] >= b[5] - b[2] ? 1 : 2; var l = t.L.OrderBy(i => boites[i][axe] + boites[i][axe + 3]).ToArray(); var (un, deux) = (l[..(l.Length / 2)], l[(l.Length / 2)..]);
            noeuds[t.N] = new(Autour(boites, un), Autour(boites, deux), noeuds.Count, noeuds.Count + 1, false); noeuds.Add(null); noeuds.Add(null); attente.Enqueue((noeuds.Count - 2, un, t.P + 1)); attente.Enqueue((noeuds.Count - 1, deux, t.P + 1));
        }
        E(noeuds.Count); foreach (var n in noeuds) { R(n!.A); R(n.B); E(n.Un, n.Deux, n.Feuille ? 1 : 0); }
        E(feuilles.Count); foreach (var l in feuilles) { E(l.Length); foreach (var i in l) { E(i); R(boites[i]); } }
        E(0, 0, 1, 0, ParFeuille, Profondeur); w.Write(100000f);
        E(faces.Count); w.Write(new byte[2 * faces.Count]); E(faces.Count); for (var i = 0; i < faces.Count; i++) E(i); E(points.Count); for (var i = 0; i < points.Count; i++) E(i);
        E(0, 0, 0, 0); w.Flush(); return m.ToArray(); // pas de depliage a retrouver sous un choc
    }

    private static float Min(float a, float b, float c) => MathF.Min(a, MathF.Min(b, c));
    private static float Max(float a, float b, float c) => MathF.Max(a, MathF.Max(b, c));
    private static float Aire((float X, float Y, float Z) a, (float X, float Y, float Z) b, (float X, float Y, float Z) c)
    {
        var (u, v) = (new System.Numerics.Vector3(b.X - a.X, b.Y - a.Y, b.Z - a.Z), new System.Numerics.Vector3(c.X - a.X, c.Y - a.Y, c.Z - a.Z)); return System.Numerics.Vector3.Cross(u, v).Length() / 2;
    }
    private static float[] Autour(float[][] boites, int[] l)
    {
        float[] r = [float.MaxValue, float.MaxValue, float.MaxValue, -float.MaxValue, -float.MaxValue, -float.MaxValue]; foreach (var i in l) for (var k = 0; k < 3; k++) { r[k] = MathF.Min(r[k], boites[i][k]); r[k + 3] = MathF.Max(r[k + 3], boites[i][k + 3]); } return r;
    }
}
