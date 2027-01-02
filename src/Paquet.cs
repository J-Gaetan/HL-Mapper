using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using CityHash = CUE4Parse.Utils.CityHash;

namespace HLExtracteur;

/// <summary>
/// Hogwarts Legacy tourne sur un Unreal 4.27 modifie : un modele fait par l'Unreal du commerce lui manque de quelques octets, et il ne sait pas lire ses materiaux.
/// Apres Unreal, on rouvre donc le paquet : les modeles recoivent ce que le jeu attend, leurs collisions passent au moteur physique du jeu, et chaque materiau devient une fiche posee sur un materiau du jeu, avec tes images.
/// </summary>
public static class Paquet
{
    // ---------------------------------------------------------------- materiaux du jeu sur lesquels on s'appuie

    private const string Base = "/Game/Environment/MasterMaterials/", Images = Base + "BaseTextures/";
    public const string Plat = Images + "base_flat_n", Noir = Images + "base_black_d";
    /// <summary>Le materiau du jeu qui convient : opaque, troue ou transparent, a une ou deux faces. Une fiche sans reglage propre se sert de ses calculs, deja prets dans le jeu.</summary>
    public static (string Parent, string Surface) Parent(string fond, bool deuxFaces) => fond switch
    {
        "transparent" => (Base + "MM_BasicTranslucent", ""),
        "masque" => (deuxFaces ? "/Game/Environment/BanditCamps/CampA/Materials/MI_CampA_Birdcage" : Base + "MM_BasicMROA", "MROA Map"),
        _ => (deuxFaces ? "/Game/Environment/Hogsmeade/Common/Materials/MiscProps/MI_HM_Salon_Pop_Items_Brassrack" : Base + "MM_BasicMRO", "MRO Map"),
    };
    /// <summary>Le jeu perce a ce seuil, qu'on ne peut pas changer sans refaire ses calculs.</summary>
    public const float Seuil = .3333f;

    // ---------------------------------------------------------------- empreintes : le jeu designe tout par l'empreinte de son chemin

    private const ulong Vide = ulong.MaxValue, Script = 1UL << 62, Ailleurs = 2UL << 62;
    private static ulong Chemin(string c, ulong genre) => CityHash.CityHash64(Encoding.Unicode.GetBytes(c.Replace('.', '/').Replace(':', '/').ToLowerInvariant())) & ~(3UL << 62) | genre;
    private static ulong NumeroDe(string paquet) => CityHash.CityHash64(Encoding.Unicode.GetBytes(paquet.ToLowerInvariant()));
    private static ulong Objet(string paquet) => Chemin($"{paquet}/{paquet[(paquet.LastIndexOf('/') + 1)..]}", Ailleurs);
    private static readonly ulong Modele = Chemin("/Script/Engine/StaticMesh", Script), Materiau = Chemin("/Script/Engine/Material", Script), Fiche = Chemin("/Script/Engine/MaterialInstanceConstant", Script), FicheModele = Chemin("/Script/Engine/Default__MaterialInstanceConstant", Script), Corps = Chemin("/Script/Engine/BodySetup", Script), Navigation = Chemin("/Script/NavigationSystem/NavCollision", Script);

    // ---------------------------------------------------------------- l'enveloppe : .utoc et .ucas

    private const int Bloc = 65536;
    private sealed class Morceau { public byte[] Id = []; public byte[] Octets = []; public byte Genre => Id[11]; public ulong Numero => BitConverter.ToUInt64(Id); public byte Drapeaux; }

    private static (byte[] Tete, List<Morceau> L, byte[] Dossiers) Ouvrir(string nom)
    {
        var t = File.ReadAllBytes(nom + ".utoc"); using var c = File.OpenRead(nom + ".ucas"); var s = t.AsSpan();
        int N(int o) => BinaryPrimitives.ReadInt32LittleEndian(t.AsSpan(o)); static long Gros(ReadOnlySpan<byte> x) { long v = 0; foreach (var b in x) v = v << 8 | b; return v; } static long Petit(ReadOnlySpan<byte> x) { long v = 0; for (var i = x.Length - 1; i >= 0; i--) v = v << 8 | x[i]; return v; }
        if (!s[..16].SequenceEqual("-==--==--==--==-"u8) || t[16] is not (2 or 3) || N(20) != 144 || N(32) != 12 || N(44) != Bloc || (t[80] & 7) != 0) throw new Probleme("Unreal a rendu un paquet d'une forme inattendue. Vérifie que c'est bien la version 4.27.");
        var (n, blocs, methodes) = (N(24), N(28), N(36) * N(40)); var (ids, places, cases) = (144, 144 + 12 * n, 144 + 22 * n); var dossiers = cases + 12 * blocs + methodes; var metas = dossiers + N(48); var l = new List<Morceau>();
        for (var i = 0; i < n; i++)
        {
            var (ou, reste) = (Gros(s.Slice(places + 10 * i, 5)), (int) Gros(s.Slice(places + 10 * i + 5, 5))); var o = new byte[reste]; var (k, fait) = ((int) (ou / Bloc), 0);
            while (fait < o.Length) { var b = s.Slice(cases + 12 * k++, 12); if (b[11] != 0) throw new Probleme("Unreal a compressé le paquet, l'Atelier ne sait pas le reprendre."); var m = (int) Petit(b.Slice(8, 3)); c.Position = Petit(b[..5]); c.ReadExactly(o, fait, Math.Min(m, o.Length - fait)); fait += m; }
            l.Add(new Morceau { Id = t[(ids + 12 * i)..(ids + 12 * i + 12)], Octets = o, Drapeaux = t[metas + 33 * i + 32] });
        }
        return (t[..144], l, t[dossiers..metas]);
    }

    private static void Ranger(string nom, byte[] tete, List<Morceau> l, byte[] dossiers)
    {
        using var t = new MemoryStream(); using var w = new BinaryWriter(t); using var c = File.Create(nom + ".ucas"); var cases = new List<byte[]>(); var places = new List<(long, long)>();
        void Gros(long v, int n) { for (var i = n - 1; i >= 0; i--) w.Write((byte) (v >> 8 * i)); } static void Petit(byte[] b, int o, long v, int n) { for (var i = 0; i < n; i++) b[o + i] = (byte) (v >> 8 * i); }
        foreach (var m in l)
        {
            while (c.Position % 2048 != 0) c.WriteByte(0); places.Add(((long) cases.Count * Bloc, m.Octets.Length));
            for (var o = 0; o == 0 || o < m.Octets.Length; o += Bloc) { var n = Math.Min(Bloc, m.Octets.Length - o); var b = new byte[12]; Petit(b, 0, c.Position, 5); Petit(b, 5, n, 3); Petit(b, 8, n, 3); cases.Add(b); c.Write(m.Octets, o, n); }
        }
        while (c.Position % 16 != 0) c.WriteByte(0);
        tete = [.. tete]; BitConverter.TryWriteBytes(tete.AsSpan(24), l.Count); BitConverter.TryWriteBytes(tete.AsSpan(28), cases.Count); BitConverter.TryWriteBytes(tete.AsSpan(36), 0); w.Write(tete);
        foreach (var m in l) w.Write(m.Id); foreach (var (a, b) in places) { Gros(a, 5); Gros(b, 5); } foreach (var b in cases) w.Write(b); w.Write(dossiers); foreach (var m in l) { w.Write(SHA1.HashData(m.Octets)); w.Write(new byte[12]); w.Write(m.Drapeaux); } w.Flush(); File.WriteAllBytes(nom + ".utoc", t.ToArray());
    }

    // ---------------------------------------------------------------- un objet : sa tete, puis ses donnees

    /// <summary>Un paquet d'Unreal 4.27 : des noms, ce qu'il emprunte ailleurs, ce qu'il contient.</summary>
    private sealed class Objets
    {
        public byte[] O; public int Noms, Imports, Exports, Lots, Graphe, Fin;
        public Objets(byte[] o) { O = o; int N(int p) => BitConverter.ToInt32(o, p); (Noms, Imports, Exports, Lots, Graphe) = (N(24), N(40), N(44), N(48), N(52)); Fin = Graphe + N(56); }
        public int Combien => (Lots - Exports) / 72;
        public ulong Classe(int i) => BitConverter.ToUInt64(O, Exports + 72 * i + 32);
        public long Taille(int i) => BitConverter.ToInt64(O, Exports + 72 * i + 8);
        /// <summary>Les objets, dans l'ordre ou le jeu lit leurs donnees : elles se suivent ainsi.</summary>
        public List<int> Ordre()
        {
            var (lots, vus, total) = (0, 0, (Graphe - Lots) / 8); while (vus < total - lots) { vus += BitConverter.ToInt32(O, Lots + 8 * lots + 4); lots++; }
            var l = new List<int>(); for (var p = Lots + 8 * lots; p < Graphe; p += 8) if (BitConverter.ToInt32(O, p + 4) == 1) l.Add(BitConverter.ToInt32(O, p)); return l.Count == Combien ? l : throw Etrange();
        }
        public byte[] Donnees(int i) { long d = Fin; foreach (var e in Ordre()) { if (e == i) return O.AsSpan((int) d, (int) Taille(i)).ToArray(); d += Taille(e); } throw Etrange(); }
        public List<string> ListeDesNoms() { var l = new List<string>(); for (var p = Noms; p < Noms + BitConverter.ToInt32(O, 28);) { var (n, large) = ((O[p] & 0x7f) << 8 | O[p + 1], O[p] >> 7 != 0); p += 2; if (large) { p += p & 1; l.Add(Encoding.Unicode.GetString(O, p, 2 * n)); p += 2 * n; } else { l.Add(Encoding.Latin1.GetString(O, p, n)); p += n; } } return l; }
        public string NomDuPaquet => BitConverter.ToInt32(O, 4) is > 0 and var k ? $"{ListeDesNoms()[BitConverter.ToInt32(O, 0)]}_{k - 1}" : ListeDesNoms()[BitConverter.ToInt32(O, 0)];
    }

    /// <summary>Reecrit un paquet avec d'autres donnees, et des noms en plus a la suite des siens : ceux d'avant gardent leur rang.</summary>
    private static byte[] Refaire(Objets p, string[] plus, Dictionary<int, Func<long, byte[]>> neuves)
    {
        int N(int o) => BitConverter.ToInt32(p.O, o); var vieux = N(20); using var m = new MemoryStream(); using var w = new BinaryWriter(m); w.Write(p.O, 0, 64); void Caler() { while (m.Position % 8 != 0) w.Write((byte) 0); }
        w.Write(p.O, p.Noms, N(28)); foreach (var x in plus) { w.Write((byte) 0); w.Write((byte) x.Length); w.Write(Encoding.ASCII.GetBytes(x)); } var finNoms = (int) m.Position; Caler();
        var oe = (int) m.Position; w.Write(p.O, N(32), N(36)); foreach (var x in plus) w.Write(CityHash.CityHash64(Encoding.ASCII.GetBytes(x.ToLowerInvariant()))); var oi = (int) m.Position; w.Write(p.O, p.Imports, p.Fin - p.Imports); var glisse = oi - p.Imports; var exports = p.Exports + glisse; var fin = (int) m.Position;
        long ou = vieux; foreach (var i in p.Ordre()) { var d = neuves.TryGetValue(i, out var f) ? f(ou) : p.Donnees(i); w.Write(d); var ici = m.Position; m.Position = exports + 72 * i; w.Write(ou); w.Write((long) d.Length); m.Position = ici; ou += d.Length; }
        m.Position = 24; w.Write(64); w.Write(finNoms - 64); w.Write(oe); w.Write(oi - oe); w.Write(oi); w.Write(exports); w.Write(p.Lots + glisse); w.Write(p.Graphe + glisse); w.Write(fin - p.Graphe - glisse); w.Flush(); return m.ToArray();
    }

    /// <summary>Le jeu garde, apres chaque distance d'affichage, un reglage de plus que l'Unreal du commerce. Il vaut -1 quand personne ne s'en sert.</summary>
    private static byte[] Completer(byte[] d)
    {
        var motif = new byte[64]; for (var k = 0; k < 8; k++) motif[8 * k] = 1; BitConverter.TryWriteBytes(motif.AsSpan(4), 1f);
        var ou = d.AsSpan().IndexOf(motif); if (ou < 0 || d.AsSpan(ou + 1).IndexOf(motif) >= 0) throw Etrange();
        var r = new byte[d.Length + 64]; d.AsSpan(0, ou).CopyTo(r); for (var k = 0; k < 8; k++) { d.AsSpan(ou + 8 * k, 8).CopyTo(r.AsSpan(ou + 16 * k)); r[ou + 16 * k + 8] = 1; r.AsSpan(ou + 16 * k + 12, 4).Fill(255); } d.AsSpan(ou + 64).CopyTo(r.AsSpan(ou + 128)); return r;
    }
    private static Probleme Etrange() => new("Le modèle fait par Unreal n'a pas la forme attendue : l'Atelier ne peut pas l'adapter au jeu. Vérifie que c'est bien Unreal Engine 4.27.");

    /// <summary>Remplace, dans un objet, les donnees physiques ecrites par Unreal. ou : la place de l'objet, dont le jeu se sert pour les retrouver.</summary>
    private static byte[] Physique(byte[] d, int nom, int neuf, byte[] donnees, long ou)
    {
        Span<byte> motif = stackalloc byte[16]; BitConverter.TryWriteBytes(motif, 1); BitConverter.TryWriteBytes(motif[4..], nom); BitConverter.TryWriteBytes(motif[8..], 0); BitConverter.TryWriteBytes(motif[12..], 0x48);
        var k = d.AsSpan().IndexOf(motif); if (k < 0 || k + 32 > d.Length) throw Etrange(); var n = BitConverter.ToInt32(d, k + 20); if (k + 32 + n > d.Length) throw Etrange();
        using var m = new MemoryStream(); using var w = new BinaryWriter(m); w.Write(d, 0, k + 4); w.Write(neuf); w.Write(0); w.Write(0x48); w.Write(donnees.Length); w.Write(donnees.Length); w.Write(ou + k + 32); w.Write(donnees); w.Write(d, k + 32 + n, d.Length - k - 32 - n); w.Flush(); return m.ToArray();
    }

    private static byte[] Mesurer(Objets p, byte[] chocs)
    {
        var neuves = new Dictionary<int, Func<long, byte[]>>(); var noms = p.ListeDesNoms();
        for (var i = 0; i < p.Combien; i++)
        {
            var d = p.Donnees(i);
            if (p.Classe(i) == Modele) { var r = Completer(d); neuves[i] = _ => r; }
            else if (p.Classe(i) == Corps) neuves[i] = ou => Physique(d, noms.IndexOf("PhysXPC"), noms.IndexOf("PhysXPC"), chocs, ou);
            else if (p.Classe(i) == Navigation) neuves[i] = ou => Physique(d, noms.IndexOf("NavCollision_X"), noms.Count, [1, .. new byte[20]], ou); // rien a contourner pour les personnages du jeu
            else throw Etrange();
        }
        if (!neuves.Keys.Any(i => p.Classe(i) == Corps)) throw Etrange(); return Refaire(p, ["NavCollision_Chaos"], neuves);
    }

    // ---------------------------------------------------------------- une fiche de materiau, ecrite a la main

    private sealed class Ecrivain
    {
        private readonly List<string> _noms = []; private readonly MemoryStream _m = new(); private readonly BinaryWriter _w; public Ecrivain() => _w = new(_m);
        /// <summary>« Mur_3 » est, pour Unreal, le nom « Mur » et le nombre 3.</summary>
        public static (string Nom, int Suite) Couper(string n) { var k = n.LastIndexOf('_'); return k > 0 && k < n.Length - 1 && n.Length - k < 11 && n.AsSpan(k + 1).IndexOfAnyExceptInRange('0', '9') < 0 && (n[k + 1] != '0' || k == n.Length - 2) && int.TryParse(n.AsSpan(k + 1), out var v) && v < int.MaxValue ? (n[..k], v + 1) : (n, 0); }
        public (int, int) Nom(string n) { var (a, s) = Couper(n); var i = _noms.FindIndex(x => x.Equals(a, StringComparison.OrdinalIgnoreCase)); if (i < 0) { i = _noms.Count; _noms.Add(a); } return (i, s); }
        public void N(string n) { var (i, s) = Nom(n); _w.Write(i); _w.Write(s); }
        public void Entier(int v) => _w.Write(v); public void Reel(float v) => _w.Write(v); public void Zeros(int n) => _w.Write(new byte[n]); public void Octet(byte v) => _w.Write(v);
        /// <summary>Une etiquette, puis ce qu'elle annonce, dont on ne connait la taille qu'apres l'avoir ecrit.</summary>
        public void Champ(string nom, string genre, Action contenu, string structure = "", string element = "")
        {
            N(nom); N(genre); var ou = _m.Position; _w.Write(0); _w.Write(0); if (structure != "") { N(structure); Zeros(16); } if (element != "") N(element); Octet(0);
            var debut = _m.Position; contenu(); var fin = _m.Position; _m.Position = ou; _w.Write((int) (fin - debut)); _m.Position = fin;
        }
        public void Liste(string nom, string structure, int n, Action<int> un) => Champ(nom, "ArrayProperty", () => { Entier(n); Champ(nom, "StructProperty", () => { for (var i = 0; i < n; i++) { un(i); N("None"); } }, structure); }, element: "StructProperty");
        public byte[] Donnees => _m.ToArray();
        public (byte[] Noms, byte[] Empreintes) Table()
        {
            using var n = new MemoryStream(); using var h = new MemoryStream(); h.Write(BitConverter.GetBytes(0xC1640000UL));
            foreach (var x in _noms) { if (x.Any(c => c > 126)) throw new InvalidDataException("nom accentue : " + x); n.WriteByte((byte) (x.Length >> 8)); n.WriteByte((byte) x.Length); n.Write(Encoding.ASCII.GetBytes(x)); h.Write(BitConverter.GetBytes(CityHash.CityHash64(Encoding.ASCII.GetBytes(x.ToLowerInvariant())))); }
            return (n.ToArray(), h.ToArray());
        }
    }

    private static (byte[] Octets, List<ulong> Empruntes) Fabriquer(string paquet, JsonObject j, uint drapeaux, HashSet<ulong> la)
    {
        var parent = j["parent"]!.GetValue<string>(); var images = j["images"]!.AsObject().Select(x => (Nom: x.Key, Paquet: x.Value!.GetValue<string>())).ToList(); var nombres = j["nombres"]!.AsObject().Select(x => (Nom: x.Key, V: x.Value!.GetValue<float>())).ToList();
        foreach (var (_, p) in images) if (p == "" || p.StartsWith("/Game/Mods/", StringComparison.OrdinalIgnoreCase) && !la.Contains(NumeroDe(p))) throw new Probleme($"Une image manque dans le paquet d'Unreal : {(p == "" ? paquet : p)}");
        var ailleurs = images.Select(x => x.Paquet).Prepend(parent).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); int Renvoi(string p) => -(ailleurs.FindIndex(a => a.Equals(p, StringComparison.OrdinalIgnoreCase)) + 3); // les deux premiers emprunts sont la classe et son modele
        static string Court(string p) => p[(p.LastIndexOf('/') + 1)..]; var e = new Ecrivain(); e.Nom(paquet);
        void Reglage(string nom) => e.Champ("ParameterInfo", "StructProperty", () =>
        {
            e.Champ("Name", "NameProperty", () => e.N(nom)); e.Champ("Association", "ByteProperty", () => e.N("GlobalParameter"), element: "EMaterialParameterAssociation"); e.Champ("Index", "IntProperty", () => e.Entier(-1)); e.N("None");
        }, "MaterialParameterInfo");
        void Marque() => e.Champ("ExpressionGUID", "StructProperty", () => e.Zeros(16), "Guid");

        e.Champ("Parent", "ObjectProperty", () => e.Entier(Renvoi(parent)));
        if (nombres.Count > 0) e.Liste("ScalarParameterValues", "ScalarParameterValue", nombres.Count, i => { Reglage(nombres[i].Nom); e.Champ("ParameterValue", "FloatProperty", () => e.Reel(nombres[i].V)); Marque(); });
        e.Liste("TextureParameterValues", "TextureParameterValue", images.Count, i => { Reglage(images[i].Nom); e.Champ("ParameterValue", "ObjectProperty", () => e.Entier(Renvoi(images[i].Paquet))); Marque(); });
        // Dit au jeu combien de fois chaque image se repete : il choisit ainsi la finesse a charger.
        var fois = nombres.Where(n => n.Nom == "UV scale").Select(n => n.V).FirstOrDefault(1); e.Liste("TextureStreamingData", "MaterialTextureInfo", images.Count, i => { e.Champ("SamplingScale", "FloatProperty", () => e.Reel(fois)); e.Champ("TextureName", "NameProperty", () => e.N(Court(images[i].Paquet))); });
        e.N("None"); e.Zeros(4); e.Zeros(20); // l'empreinte que le jeu ajoute a tous ses materiaux

        var donnees = e.Donnees; var (i0, s0) = e.Nom(paquet); var (i1, s1) = e.Nom(Court(paquet)); var (noms, empreintes) = e.Table();
        using var m = new MemoryStream(); using var w = new BinaryWriter(m); void Caler(int n) { while (m.Position % n != 0) w.Write((byte) 0); } w.Write(new byte[64]);
        w.Write(noms); Caler(8); var oe = (int) m.Position; w.Write(empreintes); var oi = (int) m.Position; w.Write(Fiche); w.Write(FicheModele); foreach (var a in ailleurs) w.Write(Objet(a));
        var ox = (int) m.Position; w.Write(0L); w.Write((long) donnees.Length); w.Write(i1); w.Write(s1); w.Write(Vide); w.Write(Fiche); w.Write(Vide); w.Write(FicheModele); w.Write(Objet(paquet)); w.Write(0xB); w.Write(0);
        var ol = (int) m.Position; foreach (var v in new[] { 0, 2, 0, 0, 0, 1 }) w.Write(v); // un seul lot : creer l'objet, puis le remplir
        var og = (int) m.Position; var empruntes = ailleurs.Select(NumeroDe).Order().ToList(); w.Write(empruntes.Count); foreach (var a in empruntes) { w.Write(a); w.Write(1); w.Write(0); w.Write(0); } var fin = (int) m.Position;
        m.Position = 0; w.Write(i0); w.Write(s0); w.Write(i0); w.Write(s0); w.Write(drapeaux); w.Write(fin); w.Write(64); w.Write(noms.Length); w.Write(oe); w.Write(empreintes.Length); w.Write(oi); w.Write(ox); w.Write(ol); w.Write(og); w.Write(fin - og); w.Write(0);
        m.Position = ox; w.Write((long) fin); m.Position = fin; w.Write(donnees); w.Flush(); return (m.ToArray(), empruntes);
    }

    // ---------------------------------------------------------------- le sommaire que le jeu lit en premier

    private static byte[] Sommaire(byte[] o, Dictionary<ulong, (long Taille, List<ulong>? Emprunts)> neufs)
    {
        using var r = new BinaryReader(new MemoryStream(o)); using var s = new MemoryStream(); using var w = new BinaryWriter(s);
        w.Write(r.ReadUInt64()); w.Write(r.ReadInt32()); for (var k = 0; k < 2; k++) { var n = r.ReadInt32(); w.Write(n); w.Write(r.ReadBytes(n)); }
        var c = r.ReadInt32(); var ids = Enumerable.Range(0, c).Select(_ => r.ReadUInt64()).ToArray(); var l = r.ReadInt32(); var fiches = r.ReadBytes(l); var reste = r.ReadBytes((int) (o.Length - r.BaseStream.Position));
        using var f = new MemoryStream(); using var g = new BinaryWriter(f); var suite = new List<ulong>();
        for (var i = 0; i < c; i++)
        {
            var x = fiches.AsSpan(32 * i, 32); var (n, ou) = (BitConverter.ToInt32(x[24..]), BitConverter.ToInt32(x[28..])); var emprunts = Enumerable.Range(0, n).Select(k => BitConverter.ToUInt64(fiches, 32 * i + 24 + ou + 8 * k)).ToList();
            var (taille, autres) = neufs.TryGetValue(ids[i], out var v) ? (v.Taille, v.Emprunts ?? emprunts) : (BitConverter.ToInt64(x), emprunts);
            g.Write(taille); g.Write(x[8..24]); g.Write(autres.Count); g.Write(autres.Count == 0 ? 0 : 32 * c + 8 * suite.Count - (32 * i + 24)); suite.AddRange(autres);
        }
        foreach (var v in suite) g.Write(v); g.Flush(); w.Write(c); foreach (var i in ids) w.Write(i); w.Write((int) f.Length); w.Write(f.ToArray()); w.Write(reste); w.Flush(); return s.ToArray();
    }

    /// <summary>nom : le paquet, sans son extension. travail : ce qu'on avait demande a Unreal, avec les materiaux voulus.</summary>
    public static int Adapter(string nom, JsonObject travail, string vers)
    {
        var (tete, l, dossiers) = Ouvrir(nom); var neufs = new Dictionary<ulong, (long, List<ulong>?)>(); var (modeles, materiaux) = (0, 0);
        var voulus = travail["meshes"]!.AsArray().SelectMany(m => m!["materials"]!.AsArray()).ToDictionary(m => m!["name"]!.GetValue<string>(), m => m!["game"]!.AsObject(), StringComparer.OrdinalIgnoreCase);
        var formes = travail["meshes"]!.AsArray().ToDictionary(m => m!["name"]!.GetValue<string>(), m => m!["collision"]!.GetValue<string>(), StringComparer.OrdinalIgnoreCase); var la = l.Where(m => m.Genre == 2).Select(m => m.Numero).ToHashSet();
        foreach (var m in l.Where(m => m.Genre == 2))
        {
            var p = new Objets(m.Octets); if (p.Combien == 0) continue; var classes = Enumerable.Range(0, p.Combien).Select(p.Classe).ToList(); var paquet = p.NomDuPaquet; var nu = paquet[(paquet.LastIndexOf('/') + 1)..];
            if (classes.Contains(Modele)) { if (!formes.TryGetValue(nu, out var chocs)) throw new Probleme($"Modèle inattendu dans le paquet : {paquet}"); m.Octets = Mesurer(p, File.ReadAllBytes(chocs)); modeles++; neufs[m.Numero] = (m.Octets.Length, null); }
            else if (classes.Contains(Materiau)) { if (!voulus.TryGetValue(nu, out var j)) throw new Probleme($"Matériau inattendu dans le paquet : {paquet}"); (m.Octets, var emprunts) = Fabriquer(paquet, j, BitConverter.ToUInt32(p.O, 16), la); materiaux++; neufs[m.Numero] = (m.Octets.Length, emprunts); }
        }
        if (modeles != travail["meshes"]!.AsArray().Count || materiaux != voulus.Count) throw new Probleme($"Le paquet d'Unreal est incomplet : {modeles} modèles et {materiaux} matériaux, au lieu de {travail["meshes"]!.AsArray().Count} et {voulus.Count}.");
        foreach (var m in l.Where(m => m.Genre == 10)) m.Octets = Sommaire(m.Octets, neufs);
        Ranger(vers, tete, l, dossiers); return modeles;
    }
}
