using System.IO.Compression;
using System.Text;
using CUE4Parse.UE4.Objects.Core.Math;

namespace HLExtracteur;

/// <summary>Range le contenu d'un niveau en quelques octets par objet, et le relit sans ouvrir les archives du jeu.</summary>
public static class Contenus
{
    private sealed class Textes
    {
        public readonly List<string> Liste = [""];
        private readonly Dictionary<string, int> _n = new() { [""] = 0 };
        public int this[string t] { get { if (!_n.TryGetValue(t, out var i)) { _n[t] = i = Liste.Count; Liste.Add(t); } return i; } }
    }

    public static byte[] Ecrire(Contenu c)
    {
        var t = new Textes();
        using var corps = new MemoryStream();
        var e = new BinaryWriter(corps);
        void Pose(FTransform f)
        {
            e.Write(f.Translation.X); e.Write(f.Translation.Y); e.Write(f.Translation.Z);
            e.Write(f.Rotation.X); e.Write(f.Rotation.Y); e.Write(f.Rotation.Z); e.Write(f.Rotation.W);
            e.Write(f.Scale3D.X); e.Write(f.Scale3D.Y); e.Write(f.Scale3D.Z);
        }
        void Pieces(List<Piece> l, bool ancre)
        {
            e.Write(l.Count);
            foreach (var p in l)
            {
                // "niveau:acteur.composant#12" : seul le numero change d'une copie a l'autre.
                var diese = p.Cle.LastIndexOf('#');
                var numero = diese > 0 && int.TryParse(p.Cle.AsSpan(diese + 1), out var n) && $"{n}".Length == p.Cle.Length - diese - 1 ? n : -1;
                e.Write7BitEncodedInt(t[numero < 0 ? p.Cle : p.Cle[..diese]]); e.Write7BitEncodedInt(numero + 1);
                e.Write7BitEncodedInt(t[p.Acteur]); e.Write7BitEncodedInt(t[p.Classe]); e.Write7BitEncodedInt(t[p.CheminMesh]); e.Write7BitEncodedInt(t[p.Parent]); e.Write7BitEncodedInt(t[p.Habits]);
                e.Write((byte) ((p.Visible ? 1 : 0) | (p.Bloque ? 2 : 0)));
                Pose(p.Monde);
                if (ancre) Pose(p.Ancre);
            }
        }
        Pieces(c.Objets, false);
        Pieces(c.Morceaux, true);
        e.Write(c.Terrains.Count);
        foreach (var x in c.Terrains) { e.Write7BitEncodedInt(t[x.Nom]); e.Write(x.Numero); e.Write(x.Cote); Pose(x.Monde); }
        e.Write(c.Courbes.Count);
        foreach (var x in c.Courbes) { e.Write7BitEncodedInt(t[x.Nom]); e.Write(x.Numero); e.Write7BitEncodedInt(t[x.Acteur]); e.Write7BitEncodedInt(t[x.Habits]); Pose(x.Monde); }
        e.Write(c.Reperes.Count);
        foreach (var x in c.Reperes)
        {
            e.Write7BitEncodedInt(t[x.Cle]); e.Write7BitEncodedInt(t[x.Classe]); e.Write7BitEncodedInt(t[x.Genre]); e.Write7BitEncodedInt(t[x.Info]); Pose(x.Monde);
            e.Write7BitEncodedInt(x.Forme.Length); foreach (var v in x.Forme) e.Write(v);
        }
        e.Write(c.Illisibles);
        using var sortie = new MemoryStream();
        using (var z = new DeflateStream(sortie, CompressionLevel.Fastest, true))
        {
            using var f = new BinaryWriter(z, Encoding.UTF8, true);
            f.Write(t.Liste.Count); foreach (var s in t.Liste) f.Write(s);
            f.Flush();
            corps.Position = 0; corps.CopyTo(z);
        }
        return sortie.ToArray();
    }

    public static Contenu Lire(byte[] octets, string chemin)
    {
        using var clair = new MemoryStream();
        using (var z = new DeflateStream(new MemoryStream(octets), CompressionMode.Decompress)) z.CopyTo(clair);
        clair.Position = 0;
        using var l = new BinaryReader(clair);
        var t = new string[l.ReadInt32()];
        for (var i = 0; i < t.Length; i++) t[i] = l.ReadString();
        string T() => t[l.Read7BitEncodedInt()];
        FTransform Pose()
        {
            var p = new FVector(l.ReadSingle(), l.ReadSingle(), l.ReadSingle());
            var q = new FQuat(l.ReadSingle(), l.ReadSingle(), l.ReadSingle(), l.ReadSingle());
            return new FTransform(q, p, new FVector(l.ReadSingle(), l.ReadSingle(), l.ReadSingle()));
        }
        var c = new Contenu();
        void Pieces(List<Piece> vers, bool ancre)
        {
            var n = l.ReadInt32();
            vers.EnsureCapacity(n);
            for (var i = 0; i < n; i++)
            {
                var cle = T(); var numero = l.Read7BitEncodedInt() - 1;
                var (acteur, classe, mesh, parent, habits, drapeaux) = (T(), T(), T(), T(), T(), l.ReadByte());
                var p = new Piece(numero < 0 ? cle : $"{cle}#{numero}", acteur, classe, mesh, Pose(), parent, (drapeaux & 1) != 0, habits, (drapeaux & 2) != 0);
                vers.Add(ancre ? p with { Ancre = Pose() } : p);
            }
        }
        Pieces(c.Objets, false);
        Pieces(c.Morceaux, true);
        for (var n = l.ReadInt32(); n > 0; n--) c.Terrains.Add(new Terrain(chemin, T(), l.ReadInt32(), l.ReadSingle(), Pose()));
        for (var n = l.ReadInt32(); n > 0; n--) { var (nom, numero, acteur, habits) = (T(), l.ReadInt32(), T(), T()); c.Courbes.Add(new Courbe(chemin, nom, numero, acteur, Pose(), habits)); }
        for (var n = l.ReadInt32(); n > 0; n--)
        {
            var (cle, classe, genre, info, pose) = (T(), T(), T(), T(), Pose());
            var forme = new float[l.Read7BitEncodedInt()];
            for (var i = 0; i < forme.Length; i++) forme[i] = l.ReadSingle();
            c.Reperes.Add(new Repere(cle, classe, genre, info, pose, forme));
        }
        c.Illisibles = l.ReadInt32();
        return c;
    }
}
