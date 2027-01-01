using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace HLExtracteur.Natif;

/// <summary>Un sommet tel que la carte graphique le lit : 28 octets.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Sommet { public float X, Y, Z; public uint Normale; public float U, V; public uint Peinture; }

/// <summary>Place d'un objet : position en metres (X, Z, Y du jeu), rotation, taille.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Instance { public Vector3 P; public uint Groupe; public Quaternion Q; public Vector3 E; public uint Lot; }

public sealed record Partie(int Debut, int Nombre, string Matiere, int Numero);

/// <summary>Un modele a un niveau de detail, pret a partir vers la carte graphique.</summary>
public sealed class Maillage
{
    public Sommet[] Sommets = [];
    public uint[] Indices = [];
    public Partie[] Parties = [];
    public bool Peint; // ses sommets ont des couleurs a eux
    public Vector3 Bas, Haut;
    public int Detail, Details = 1;
    // Place dans les grands tampons.
    public int Page = -1, PremierSommet, PremierIndice;
    public int NbSommets, NbIndices;
    /// <summary>Une fois sur la carte graphique, la copie en memoire ne sert plus.</summary>
    public void Alleger() { if (Page >= 0) (Sommets, Indices) = ([], []); }
}

/// <summary>Un modele et ce qui en est charge. Niveau 3 : sa hitbox.</summary>
public sealed class Modele(string chemin)
{
    public readonly string Chemin = chemin;
    public readonly Maillage?[] Niveaux = new Maillage?[4];
    public int Details = 3; // combien il en existe, connu au premier chargement
    public bool Rate, HitboxVue;
    public Vector4 Boule; // centre et rayon, dans son repere
    // Tenu par le chargeur.
    public float Distance = float.MaxValue;
    public int Voulu = 3, Demandes, Absents; // Absents : niveaux que les fichiers n'ont pas
    public long VuA;
    public int Poses; // objets poses qui l'emploient
}

public enum Genre { Opaque, Decoupe, Marque, Transparent, Hitbox, Rien }

/// <summary>Une matiere du jeu et ses textures une fois chargees.</summary>
public sealed class MatiereNative(int numero)
{
    public readonly int Numero = numero;
    public Matiere? Jeu;
    public Genre Genre = Genre.Opaque;
    public Vector3 Teinte = new(.45f, .42f, .36f);
    public bool Mele => Sol is null && Couleur is not null && (Deux is not null || Trois is not null || Jeu?.Monde > 0 || Jeu?.Allee == true) && Genre <= Genre.Transparent;
    public TextureNative? Couleur, Opacite, Deux, Trois, Masque; // deux et trois : les images posees par-dessus, dosees entre autres par le masque
    public bool AlphaDansCouleur, Prete, Vive; // vive : toujours a pleine couleur, sans ombre
    public int[]? Sol; // morceau de terrain : les aspects que la peinture des sommets melange, voir Sol.Aspects
    public object? Suivi; // tenu par le chargeur
}

public sealed class TextureNative { public Etagere Etagere = null!; public int Couche; }

/// <summary>Des textures de meme format et de meme taille, empilees : on dessine des centaines d'objets sans changer de texture.</summary>
public sealed class Etagere
{
    public uint Texture; public int Couches; public readonly Stack<int> Libres = new(); // texture 0 : rendue
    public int Numero; public long ParCouche;
}

/// <summary>Un niveau de texture : largeur, hauteur, octets.</summary>
public sealed record ImageBrute(uint Format, bool Compressee, (int L, int H, byte[] D)[] Niveaux);

/// <summary>Des objets identiques, a la couleur pres.</summary>
public sealed class Groupe(int numero, Modele modele, string habits, int famille, bool loin, bool bloque)
{
    public readonly int Numero = numero;
    public readonly Modele Modele = modele;
    public readonly string Habits = habits;
    public readonly int Famille = famille;
    public readonly bool Loin = loin, Bloque = bloque;
    public readonly Dictionary<int, string> Par = habits.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(h => h.Split('=', 2)).Where(h => h.Length == 2 && int.TryParse(h[0], out _)).GroupBy(h => int.Parse(h[0])).ToDictionary(g => g.Key, g => g.First()[1]);
    /// <summary>Couleur moyenne dont cet objet a ete repeint, vide si aucune.</summary>
    public readonly string Peint = habits.Split('|').FirstOrDefault(h => h.StartsWith("*=#", StringComparison.Ordinal)) is { Length: 7 } p ? p[3..] : "";
    public int Total;
    /// <summary>Matieres de chaque partie, retrouvees une fois pour toutes.</summary>
    public readonly (Maillage De, MatiereNative[] Parties)[] Matieres = new (Maillage, MatiereNative[])[3];
}

/// <summary>
/// Dessine le monde. Tout est range dans quelques grands tampons ; chaque image, la carte graphique choisit elle-meme ce qui se voit et a quel niveau de detail,
/// puis dessine tout en quelques centaines d'appels, quel que soit le nombre d'objets.
/// </summary>
public sealed unsafe class Moteur : IDisposable
{
    private const int ParSommet = 28, PageSommets = 5 << 20, PageIndices = 20 << 20;
    private sealed class Page { public uint Vao, Sommets, Indices; public Reserve S = null!, I = null!; }
    [StructLayout(LayoutKind.Sequential)] private struct GroupeGpu { public Vector4 Boule; public uint Debut, Total, Carte, Famille; }
    [StructLayout(LayoutKind.Sequential)] private struct Commande { public uint N, Instances, Premier; public int Base; public uint Debut, Matiere, Compteur, Seau; }
    [StructLayout(LayoutKind.Sequential)] private struct MatiereGpu { public Vector4 Teinte; public uint Couleur, Opacite, Drapeaux, Rien; public Vector4 M0, M1, M2, M3; }
    private readonly record struct Seau(Genre Genre, bool Loin, int Page, int Couleur, int Opacite, int Deux, int Trois, bool Mele);
    /// <summary>Les reglages d'une couche, comme dans <see cref="Couche"/>.</summary>
    [StructLayout(LayoutKind.Sequential)] private struct CoucheGpu { public Vector4 Poids, Dose, Regle, Teinte, Place; }
    private uint _couches; private int _tailleCouches;
    private const int SeauSol = 8191; // a la place de la seconde image : ce seau est du terrain

    private readonly List<Page> _pages = [];
    private readonly Reserve _places = new(1 << 20);
    private uint _instances, _lots, _groupesGpu, _compteurs, _visibles, _source, _sortie, _rang, _blocs, _parSeau, _seaux, _matieres;
    private int _tailleLots = 1 << 16, _tailleMatieres, _tailleGroupes, _tailleVisibles, _tailleCommandes, _tailleSeaux;
    private uint[] _etatLots = new uint[1 << 16];
    private readonly Stack<int> _lotsLibres = new();
    private int _lotSuivant;

    public readonly List<Groupe> Groupes = [];
    public readonly List<MatiereNative> Matieres = [];
    private readonly List<Etagere> _etageres = [];
    private readonly Dictionary<(uint, int, int, int), List<Etagere>> _parTaille = [];
    private readonly Etagere _blanche;
    private (Seau Cle, int Debut, int Fin)[] _liste = [];
    private int _nbCommandes;
    public bool ARanger = true, MatieresChangees = true;

    private readonly uint _sol; private uint _imagesSol, _aspects; private readonly Vector4[] _table = new Vector4[Sol.Aspects.Length * 3];
    private readonly uint _trier, _tasser, _ciel, _fin, _pyramide, _videVao, _couverture;
    private readonly uint[] _dessiner = new uint[10], _reconnaitre = new uint[10], _meler = new uint[4];
    private readonly uint _silhouette, _contour;
    private readonly Dictionary<(uint, string), int> _u = [];
    private readonly bool _compter;

    // Images
    private int _l, _h, _echantillons = -1;
    private uint _fbo, _couleur, _profondeur, _fboSimple, _couleurSimple, _profondeurSimple, _hiz;
    private int _hizL, _hizH, _hizN;
    private bool _hizPret;
    private Matrix4x4 _vueAvant; private Vector3 _oeilAvant;
    private readonly uint[] _chronos = new uint[4]; private int _tour;

    // Reglages
    public int Echantillons = 4;
    public float Finesse = 1, Fov = 60, Pres = .05f, Clarte = 1, Brume = 8000;
    public bool Occlusion = true, Textures = true, Solides = true, Hitbox, LointainVisible = true, FilDeFer, Marques = true, ParNiveau;
    /// <summary>Decalage de la vue dans la fenetre, en pixels, depuis le coin en bas a gauche.</summary>
    public int ZoneX, ZoneY; public bool LointainCoupe;
    /// <summary>Rien ne se dessine au-dessus de cette hauteur : pour voir dans une piece sans son plafond.</summary>
    public float? Coupe;
    public Vector3 SoleilVers = new(60, 100, 35), SoleilCouleur = new Vector3(1, .88f, .70f) * 2.4f, CielCouleur = new(1.9f), FondBas = BrumeCouleur, FondHaut = new(.18f, .34f, .52f);
    public readonly record struct LampeVue(Vector3 P, float Portee, Vector3 Couleur, Vector3 Vers, float CosDedans, float CosDehors);
    public LampeVue[] Lampes = [];
    /// <summary>Traits et points ajoutes par-dessus le decor pour une image : trajets, portees, etincelles.</summary>
    [StructLayout(LayoutKind.Sequential)] public struct Trait { public Vector3 A; public float Large; public Vector3 B; public float Genre; public Vector4 Couleur; }
    public readonly List<Trait> Traits = [];
    public void Ligne(Vector3 a, Vector3 b, Vector4 c, float large = 2, bool devant = false) => Traits.Add(new Trait { A = a, B = b, Couleur = c, Large = large, Genre = devant ? 1 : 0 });
    public void Pastille(Vector3 p, Vector4 c, float taille, bool devant = true) => Traits.Add(new Trait { A = p, B = p, Couleur = c, Large = taille, Genre = devant ? 3 : 2 });
    /// <summary>Une etincelle ou un peu de fumee : taille en metres, bords doux.</summary>
    public void Lueur(Vector3 p, Vector4 c, float metres) => Traits.Add(new Trait { A = p, B = p, Couleur = c, Large = metres, Genre = 4 });
    private uint _traits, _tampTraits; private int _tailleTraits;

    public readonly bool[] Familles = [true, true, true, true, true, true, true, true];

    // Mesures
    public double MsGpu, MsRangement;
    public int Appels, CommandesVues;
    public int CommandesTotal => _nbCommandes;
    public long OctetsGeometrie, OctetsTextures, OctetsReserves, OctetsImages, Triangles; // images : place prise sur la carte par toutes les textures, cases vides comprises
    public int ObjetsPoses => _places.Pris;

    public Moteur()
    {
        var ext = Gl.Extensions();
        if (!ext.Contains("GL_ARB_shader_draw_parameters")) throw new Probleme("Ta carte graphique ou son pilote est trop ancien pour l'application : il faut OpenGL 4.6. Mets le pilote a jour, ou garde la version dans la fenetre web.");
        _compter = ext.Contains("GL_ARB_indirect_parameters") && !Gl.Manquantes.Contains("glMultiDrawElementsIndirectCount");
        Gl.ClipControl(0x8CA1, 0x935F);
        Gl.PixelStorei(0x0CF5, 1);
        Gl.Enable(0x8DB9); // couleurs enregistrees comme l'ecran les attend
        _trier = Gl.Programme("tri", (Gl.COMPUTE, Nuanceurs.Trier));
        _tasser = Gl.Programme("tassage", (Gl.COMPUTE, Nuanceurs.Tasser));
        _pyramide = Gl.Programme("pyramide", (Gl.COMPUTE, Nuanceurs.Pyramide));
        _ciel = Gl.Programme("ciel", (Gl.VERTEX, Nuanceurs.PleinEcran), (Gl.FRAGMENT, Nuanceurs.Ciel));
        _fin = Gl.Programme("fin", (Gl.VERTEX, Nuanceurs.PleinEcran), (Gl.FRAGMENT, Nuanceurs.Fin));
        for (var g = 0; g < 4; g++) _meler[g] = Gl.Programme($"melange {g}", (Gl.VERTEX, Nuanceurs.Sommets(false, true)), (Gl.FRAGMENT, Nuanceurs.Pixels(g, false, false, true)));
        _sol = Gl.Programme("sol", (Gl.VERTEX, Nuanceurs.Sommets(false, true)), (Gl.FRAGMENT, Nuanceurs.Pixels(0, false, false, false, true)));
        for (var g = 0; g < 10; g++) _dessiner[g] = Gl.Programme($"dessin {g}", (Gl.VERTEX, Nuanceurs.Sommets(false)), (Gl.FRAGMENT, Nuanceurs.Pixels(g % 5, g >= 5)));
        for (var g = 0; g < 10; g++) _reconnaitre[g] = Gl.Programme($"choix {g}", (Gl.VERTEX, Nuanceurs.Sommets(true)), (Gl.FRAGMENT, Nuanceurs.Pixels(g % 5, g >= 5, true)));
        _silhouette = Gl.Programme("silhouette", (Gl.VERTEX, Nuanceurs.SilhouetteSommets), (Gl.FRAGMENT, Nuanceurs.SilhouettePixels));
        _contour = Gl.Programme("contour", (Gl.VERTEX, Nuanceurs.PleinEcran), (Gl.FRAGMENT, Nuanceurs.Contour));
        uint v; Gl.CreateVertexArrays(1, &v); _videVao = v;
        _instances = Neuf((long) _places.Taille * sizeof(Instance));
        _lots = Neuf(_tailleLots * 4);
        _couverture = Gl.Texture(0x0DE1); Gl.TextureStorage2D(_couverture, 1, 0x8229, 1024, 1024); Gl.TextureParameteri(_couverture, 0x2801, 0x2600); Gl.TextureParameteri(_couverture, 0x2800, 0x2600);
        fixed (uint* q = _chronos) Gl.CreateQueries(0x88BF, 4, q);
        _blanche = Ranger(new ImageBrute(0x8058, false, [(1, 1, [255, 255, 255, 255])]))!.Etagere;
    }

    private static uint Neuf(long octets) { var b = Gl.Tampon(); Gl.NamedBufferStorage(b, (nint) Math.Max(64, octets), null, 0x100); return b; }
    private int U(uint p, string nom) { if (!_u.TryGetValue((p, nom), out var l)) _u[(p, nom)] = l = Gl.Uniforme(p, nom); return l; }

    // ---------------------------------------------------------------- geometrie

    /// <summary>Envoie un modele a la carte graphique. Sans place, il garde Page = -1.</summary>
    public void Poser(Maillage m)
    {
        if (m.Page >= 0 || m.Indices.Length == 0) return;
        for (var k = 0; ; k++)
        {
            if (k == _pages.Count) { for (var n = 0; n < 8 && Gl.GetError() != 0; n++) { } var neuve = Ouvrir(Math.Max(PageSommets, m.Sommets.Length), Math.Max(PageIndices, m.Indices.Length)); if (Gl.GetError() == 0x0505) { uint v = neuve.Vao; Gl.DeleteVertexArrays(1, &v); Gl.Jeter(neuve.Sommets); Gl.Jeter(neuve.Indices); OctetsReserves -= (long) neuve.S.Taille * ParSommet + (long) neuve.I.Taille * 4; return; } _pages.Add(neuve); }
            var p = _pages[k];
            var s = p.S.Prendre(m.Sommets.Length);
            if (s < 0) continue;
            var i = p.I.Prendre(m.Indices.Length);
            if (i < 0) { p.S.Rendre(s, m.Sommets.Length); continue; }
            (m.Page, m.PremierSommet, m.PremierIndice, m.NbSommets, m.NbIndices) = (k, s, i, m.Sommets.Length, m.Indices.Length);
            fixed (Sommet* d = m.Sommets) Gl.NamedBufferSubData(p.Sommets, (nint) s * ParSommet, (nint) m.Sommets.Length * ParSommet, d);
            fixed (uint* d = m.Indices) Gl.NamedBufferSubData(p.Indices, (nint) i * 4, (nint) m.Indices.Length * 4, d);
            OctetsGeometrie += Poids(m);
            return;
        }
    }

    public static long Poids(Maillage m) => (long) m.NbSommets * ParSommet + (long) m.NbIndices * 4;

    public void Retirer(Maillage m)
    {
        if (m.Page < 0) return;
        _pages[m.Page].S.Rendre(m.PremierSommet, m.NbSommets);
        _pages[m.Page].I.Rendre(m.PremierIndice, m.NbIndices);
        OctetsGeometrie -= Poids(m);
        m.Page = -1;
        ARanger = true;
    }

    private Page Ouvrir(int sommets, int indices)
    {
        var p = new Page { S = new Reserve(sommets), I = new Reserve(indices), Sommets = Neuf((long) sommets * ParSommet), Indices = Neuf((long) indices * 4) };
        OctetsReserves += (long) sommets * ParSommet + (long) indices * 4;
        uint v; Gl.CreateVertexArrays(1, &v); p.Vao = v;
        Gl.VertexArrayVertexBuffer(v, 0, p.Sommets, 0, ParSommet);
        Gl.VertexArrayElementBuffer(v, p.Indices);
        for (uint a = 0; a < 4; a++) { Gl.EnableVertexArrayAttrib(v, a); Gl.VertexArrayAttribBinding(v, a, 0); }
        Gl.VertexArrayAttribFormat(v, 0, 3, 0x1406, 0, 0);
        Gl.VertexArrayAttribFormat(v, 1, 4, 0x1400, 1, 12);
        Gl.VertexArrayAttribFormat(v, 2, 2, 0x1406, 0, 16);
        Gl.VertexArrayAttribFormat(v, 3, 4, 0x1401, 1, 24);
        return p;
    }

    // ---------------------------------------------------------------- textures

    private static int Octets(uint format, int l, int h) => format switch
    {
        0x8C4D or 0x83F1 or 0x8DBB => Math.Max(1, (l + 3) / 4) * Math.Max(1, (h + 3) / 4) * 8, // BC1, BC4
        0x8C4E or 0x8C4F or 0x8E8D or 0x8E8C or 0x83F2 or 0x83F3 => Math.Max(1, (l + 3) / 4) * Math.Max(1, (h + 3) / 4) * 16, // BC2, BC3, BC7
        _ => l * h * 4,
    };

    /// <summary>Range une texture parmi celles de sa taille. Null si la carte graphique n'a plus de place.</summary>
    public TextureNative? Ranger(ImageBrute i)
    {
        var (l, h, _) = i.Niveaux[0];
        var cle = (i.Format, l, h, i.Niveaux.Length);
        if (!_parTaille.TryGetValue(cle, out var rangee)) _parTaille[cle] = rangee = [];
        var e = rangee.FirstOrDefault(x => x.Libres.Count > 0);
        if (e is null)
        {
            var poids = i.Niveaux.Sum(n => (long) Octets(i.Format, n.L, n.H));
            // Chaque etagere pese au plus 24 Mo, et la premiere d'une taille rare reste petite.
            var couches = (int) Math.Clamp((24L << 20) / poids, 1, rangee.Count == 0 ? 16 : rangee.Count == 1 ? 64 : 512);
            e = new Etagere { Texture = Gl.Texture(0x8C1A), Couches = couches, ParCouche = poids };
            for (var n = 0; n < 8 && Gl.GetError() != 0; n++) { }
            Gl.TextureStorage3D(e.Texture, i.Niveaux.Length, i.Format, l, h, couches);
            if (Gl.GetError() == 0x0505) { Gl.JeterTexture(e.Texture); return null; }
            Gl.TextureParameteri(e.Texture, 0x2801, i.Niveaux.Length > 1 ? 0x2703 : 0x2601);
            Gl.TextureParameteri(e.Texture, 0x2800, 0x2601);
            Gl.TextureParameterf(e.Texture, 0x84FE, 4);
            if (i.Format == 0x8DBB) { Gl.TextureParameteri(e.Texture, 0x8E43, 0x1903); Gl.TextureParameteri(e.Texture, 0x8E44, 0x1903); } // une seule couche : du gris
            for (var k = couches - 1; k >= 0; k--) e.Libres.Push(k);
            // Les numeros resservent : ils doivent rester petits pour tenir dans l'ordre de dessin.
            var place = _etageres.FindIndex(1 <= _etageres.Count ? 1 : 0, x => x.Texture == 0);
            if (place >= 0) { e.Numero = place; _etageres[place] = e; } else { e.Numero = _etageres.Count; _etageres.Add(e); }
            OctetsReserves += poids * couches; OctetsImages += poids * couches;
            rangee.Add(e);
        }
        var c = e.Libres.Pop();
        for (var n = 0; n < i.Niveaux.Length; n++)
        {
            var (x, y, d) = i.Niveaux[n];
            fixed (byte* o = d)
                if (i.Compressee) Gl.CompressedTextureSubImage3D(e.Texture, n, 0, 0, c, x, y, 1, i.Format, Octets(i.Format, x, y), o);
                else Gl.TextureSubImage3D(e.Texture, n, 0, 0, c, x, y, 1, 0x1908, 0x1401, o);
        }
        OctetsTextures += e.ParCouche;
        return new TextureNative { Etagere = e, Couche = c };
    }

    /// <summary>Une image du sol est lue : elle prend sa place parmi les autres, toutes de la meme taille.</summary>
    public void PoserSol(int k, ImageBrute i, float[] moyenne)
    {
        var (l, n) = (i.Niveaux[0].L, i.Niveaux.Length);
        if (_imagesSol == 0)
        {
            _imagesSol = Gl.Texture(0x8C1A); Gl.TextureStorage3D(_imagesSol, n, i.Format, l, l, Sol.Images.Length);
            Gl.TextureParameteri(_imagesSol, 0x2801, 0x2703); Gl.TextureParameteri(_imagesSol, 0x2800, 0x2601); Gl.TextureParameterf(_imagesSol, 0x84FE, 8);
            var poids = i.Niveaux.Sum(x => (long) Octets(i.Format, x.L, x.H)) * Sol.Images.Length; OctetsReserves += poids; OctetsImages += poids;
        }
        for (var q = 0; q < n; q++) { var (x, y, d) = i.Niveaux[q]; fixed (byte* o = d) Gl.CompressedTextureSubImage3D(_imagesSol, q, 0, 0, k, x, y, 1, i.Format, Octets(i.Format, x, y), o); }
        for (var a = 0; a < Sol.Aspects.Length; a++)
        {
            var s = Sol.Aspects[a]; var (pres, loin) = (Sol.ImageDe(s.Image), Sol.ImageDe(s.Loin == "" ? s.Image : s.Loin)); // image et repetition de pres, de loin, puis couleurs moyennes
            _table[a * 3] = new(pres, s.Tuile, loin, s.TuileLoin);
            if (pres == k) _table[a * 3 + 1] = new(moyenne[0], moyenne[1], moyenne[2], s.Raide ? 2 : 1); if (loin == k) _table[a * 3 + 2] = new(moyenne[0], moyenne[1], moyenne[2], 1);
        }
        MatieresChangees = true;
    }

    public void Retirer(TextureNative t)
    {
        var e = t.Etagere; e.Libres.Push(t.Couche); OctetsTextures -= e.ParCouche;
        if (e.Libres.Count < e.Couches || e == _blanche) return;
        // Plus rien dedans : on rend la place, et on refait la liste de dessin avant la prochaine image.
        foreach (var l in _parTaille.Values) l.Remove(e);
        Gl.JeterTexture(e.Texture); e.Texture = 0; OctetsReserves -= e.ParCouche * e.Couches; OctetsImages -= e.ParCouche * e.Couches; (ARanger, MatieresChangees) = (true, true);
    }

    // ---------------------------------------------------------------- objets et lots

    public MatiereNative NouvelleMatiere() { var m = new MatiereNative(Matieres.Count); Matieres.Add(m); MatieresChangees = true; return m; }
    public Groupe NouveauGroupe(Modele modele, string habits, int famille, bool loin, bool bloque) { var g = new Groupe(Groupes.Count, modele, habits, famille, loin, bloque); Groupes.Add(g); ARanger = true; return g; }

    public int NouveauLot(bool loin)
    {
        var n = _lotsLibres.Count > 0 ? _lotsLibres.Pop() : _lotSuivant++;
        if (n >= _tailleLots)
        {
            Array.Resize(ref _etatLots, _tailleLots *= 2);
            var b = Neuf(_tailleLots * 4); Gl.CopyNamedBufferSubData(_lots, b, 0, 0, _tailleLots * 2); Gl.Jeter(_lots); _lots = b;
        }
        Montrer(n, false, loin);
        return n;
    }

    public void Montrer(int lot, bool visible, bool loin, uint teinte = 0)
    {
        var v = (visible ? 1u : 0u) | (loin ? 2u : 0u) | teinte << 8; // teinte : couleur du niveau, pour les distinguer
        _etatLots[lot] = v;
        Gl.NamedBufferSubData(_lots, lot * 4, 4, &v);
    }

    /// <summary>Pose des objets et rend leur place, a garder pour les retirer.</summary>
    public int Ajouter(Instance[] l)
    {
        if (l.Length == 0) return 0;
        var d = _places.Prendre(l.Length);
        if (d < 0)
        {
            var avant = _places.Taille;
            _places.Agrandir(Math.Max(avant * 2, avant + l.Length));
            var b = Neuf((long) _places.Taille * sizeof(Instance)); Gl.CopyNamedBufferSubData(_instances, b, 0, 0, (nint) avant * sizeof(Instance)); Gl.Jeter(_instances); _instances = b;
            d = _places.Prendre(l.Length);
        }
        fixed (Instance* p = l) Gl.NamedBufferSubData(_instances, (nint) d * sizeof(Instance), (nint) l.Length * sizeof(Instance), p);
        foreach (var i in l) { var g = Groupes[(int) i.Groupe]; g.Total++; g.Modele.Poses++; }
        _dernier = Math.Max(_dernier, d + l.Length);
        ARanger = true;
        return d;
    }
    private int _dernier;

    /// <summary>Change un objet deja pose, sans rien ranger : c'est ce qui rend un deplacement a la souris instantane.</summary>
    public void Retoucher(int place, Instance i) => Gl.NamedBufferSubData(_instances, (nint) place * sizeof(Instance), sizeof(Instance), &i);

    /// <summary>Cache ou remontre un objet pose, sans rien ranger.</summary>
    public void Cacher(int place, uint groupe, bool cache) { var v = cache ? uint.MaxValue : groupe; Gl.NamedBufferSubData(_instances, (nint) place * sizeof(Instance) + 12, 4, &v); }


    /// <summary>Retire un seul objet, sans toucher a son lot.</summary>
    public void Rendre(int place, Instance i)
    {
        var rien = uint.MaxValue;
        Gl.NamedBufferSubData(_instances, (nint) place * sizeof(Instance) + 12, 4, &rien);
        _places.Rendre(place, 1);
        var g = Groupes[(int) i.Groupe]; g.Total--; g.Modele.Poses--;
        ARanger = true;
    }

    public void Enlever(int lot, int debut, Instance[] l)
    {
        if (l.Length > 0)
        {
            var rien = uint.MaxValue;
            Gl.ClearNamedBufferSubData(_instances, 0x8236, (nint) debut * sizeof(Instance), (nint) l.Length * sizeof(Instance), 0x8D94, 0x1405, &rien);
            _places.Rendre(debut, l.Length);
            foreach (var i in l) { var g = Groupes[(int) i.Groupe]; g.Total--; g.Modele.Poses--; }
        }
        Montrer(lot, false, false);
        _lotsLibres.Push(lot);
        ARanger = true;
    }

    public void Couvrir(byte[] cases) { fixed (byte* p = cases) Gl.TextureSubImage2D(_couverture, 0, 0, 0, 1024, 1024, 0x1903, 0x1401, p); }

    // ---------------------------------------------------------------- rangement : des groupes aux commandes de dessin

    /// <summary>Donne les matieres d'un modele. Null tant que le choix peut encore changer : on redemande au prochain rangement.</summary>
    public Func<Groupe, Maillage, (MatiereNative[] L, bool Sur)> Habiller = null!;
    public Action<MatiereNative> Servir = null!;
    public MatiereNative MatiereHitbox = null!, MatierePrecise = null!, MatiereMur = null!;

    public void RangerMaintenant() { Ranger(); if (MatieresChangees) EnvoyerMatieres(); }

    private void Ranger()
    {
        ARanger = false;
        var groupes = new GroupeGpu[Math.Max(1, Groupes.Count)];
        _seauxVus.Clear(); _nouvelles.Clear(); var ordres = _ordres; ordres.Clear();
        uint debut = 0;
        for (var n = 0; n < Groupes.Count; n++)
        {
            var g = Groupes[n];
            ref var e = ref groupes[n];
            if (g.Total == 0) continue;
            var m = g.Modele;
            (e.Boule, e.Debut, e.Total, e.Famille) = (m.Boule, debut, (uint) g.Total, (uint) g.Famille);
            var visible = Familles[g.Famille] && (!g.Loin || LointainVisible && !LointainCoupe);
            uint carte = 0;
            if (Solides && visible && g.Famille != 7)
            {
                // Pour chaque niveau voulu, le plus proche qui soit charge : d'abord plus fin, sinon plus leger.
                int un = -1;
                for (var v = 0; v < 3; v++)
                {
                    var k = -1;
                    for (var ecart = 0; ecart < 3 && k < 0; ecart++)
                        if (v - ecart >= 0 && m.Niveaux[v - ecart] is { Page: >= 0 }) k = v - ecart; else if (v + ecart < 3 && m.Niveaux[v + ecart] is { Page: >= 0 }) k = v + ecart;
                    if (k >= 0) { carte |= (uint) k << (v * 2); un = k; }
                }
                if (un >= 0) carte |= 64 | 256;
            }
            if (Hitbox && g.Bloque && !g.Loin && m.Niveaux[3] is { Page: >= 0 }) carte |= 64 | 128;
            e.Carte = carte;
            if ((carte & 64) == 0) continue;
            var servis = (carte & 256) != 0 ? 1u << (int) (carte & 3) | 1u << (int) (carte >> 2 & 3) | 1u << (int) (carte >> 4 & 3) : 0;
            if ((carte & 128) != 0) servis |= 8;
            for (var k = 0; k < 4; k++)
            {
                if ((servis >> k & 1) == 0) continue;
                var l = m.Niveaux[k]!;
                MatiereNative[]? mats = null;
                if (k < 3 && !ReferenceEquals(g.Matieres[k].De, l)) { (mats, var sur) = Habiller(g, l); if (sur) g.Matieres[k] = (l, mats); }
                else if (k < 3) mats = g.Matieres[k].Parties;
                for (var q = 0; q < l.Parties.Length; q++)
                {
                    var p = l.Parties[q];
                    var mat = mats is null ? p.Matiere switch { "precise" => MatierePrecise, "mur" => MatiereMur, _ => MatiereHitbox } : mats[q];
                    if (mats is not null) Servir(mat);
                    if (mat.Genre == Genre.Rien) continue;
                    var s = new Seau(mat.Genre, g.Loin, l.Page, mat.Couleur?.Etagere.Numero ?? 0, (mat.Opacite ?? mat.Masque)?.Etagere.Numero ?? 0, mat.Sol is not null ? SeauSol : mat.Deux?.Etagere.Numero ?? 0, mat.Trois?.Etagere.Numero ?? 0, mat.Mele && !g.Loin);
                    var ordre = (ulong) s.Genre << 61 | (ulong) (s.Mele ? 1 : 0) << 51 | (ulong) (s.Loin ? 1 : 0) << 60 | (ulong) (uint) s.Page << 52 | (ulong) (uint) s.Couleur << 38 | (ulong) (uint) s.Opacite << 25 | (ulong) (uint) s.Deux << 12 | (uint) s.Trois;
                    ordres.Add(ordre); _seauxVus[ordre] = s;
                    _nouvelles.Add(new Commande { N = (uint) p.Nombre, Premier = (uint) (l.PremierIndice + p.Debut), Base = l.PremierSommet, Debut = debut + (uint) k * (uint) g.Total, Matiere = (uint) mat.Numero, Compteur = (uint) (n * 4 + k) });
                }
            }
            debut += (uint) g.Total * 4;
        }
        var cles = ordres.ToArray(); var rangs = new int[cles.Length];
        for (var i = 0; i < rangs.Length; i++) rangs[i] = i;
        Array.Sort(cles, rangs);
        var cmds = new Commande[cles.Length];
        var seaux = new List<(Seau Cle, int Debut, int Fin)>();
        for (var i = 0; i < cmds.Length; i++)
        {
            if (i == 0 || cles[i] != cles[i - 1]) { if (seaux.Count > 0) seaux[^1] = seaux[^1] with { Fin = i }; seaux.Add((_seauxVus[cles[i]], i, cmds.Length)); }
            cmds[i] = _nouvelles[rangs[i]];
            cmds[i].Seau = (uint) seaux.Count - 1;
        }
        _liste = [.. seaux];
        _nbCommandes = cmds.Length;

        if (_tailleGroupes < groupes.Length) { _tailleGroupes = groupes.Length * 3 / 2 + 256; Refaire(ref _groupesGpu, (long) _tailleGroupes * sizeof(GroupeGpu)); Refaire(ref _compteurs, (long) _tailleGroupes * 16); }
        fixed (GroupeGpu* p = groupes) Gl.NamedBufferSubData(_groupesGpu, 0, (nint) groupes.Length * sizeof(GroupeGpu), p);
        if (_tailleVisibles < debut || _visibles == 0) { _tailleVisibles = (int) (debut * 3 / 2) + 1024; Refaire(ref _visibles, (long) _tailleVisibles * 4); }
        if (_tailleCommandes < cmds.Length + 512 || _source == 0)
        {
            _tailleCommandes = cmds.Length * 3 / 2 + 1024;
            Refaire(ref _source, (long) _tailleCommandes * sizeof(Commande)); Refaire(ref _sortie, (long) _tailleCommandes * sizeof(Commande)); Refaire(ref _rang, (long) _tailleCommandes * 4 + 2048); Refaire(ref _blocs, _tailleCommandes / 64 + 1024);
        }
        if (cmds.Length > 0) fixed (Commande* p = cmds) Gl.NamedBufferSubData(_source, 0, (nint) cmds.Length * sizeof(Commande), p);
        if (_tailleSeaux < _liste.Length || _seaux == 0) { _tailleSeaux = _liste.Length * 3 / 2 + 64; Refaire(ref _seaux, _tailleSeaux * 8); Refaire(ref _parSeau, _tailleSeaux * 4); }
        var bornes = _liste.SelectMany(s => new[] { (uint) s.Debut, (uint) s.Fin }).ToArray();
        if (bornes.Length > 0) fixed (uint* p = bornes) Gl.NamedBufferSubData(_seaux, 0, bornes.Length * 4, p);
    }

    private readonly List<ulong> _ordres = []; private readonly List<Commande> _nouvelles = []; private readonly Dictionary<ulong, Seau> _seauxVus = [];

    private static void Refaire(ref uint b, long octets) { if (b != 0) Gl.Jeter(b); b = Neuf(octets); }

    /// <summary>Pour les essais : duree moyenne d'un rangement, sans rien d'autre autour.</summary>
    public double Chronometrer() { Gl.Finish(); var t = System.Diagnostics.Stopwatch.StartNew(); for (var i = 0; i < 20; i++) Ranger(); Gl.Finish(); return t.Elapsed.TotalMilliseconds / 20; }

    private void EnvoyerMatieres()
    {
        MatieresChangees = false;
        var l = new MatiereGpu[Math.Max(1, Matieres.Count)]; var couches = new List<CoucheGpu>();
        for (var i = 0; i < Matieres.Count; i++)
        {
            var m = Matieres[i]; var j = m.Jeu;
            uint f = 0;
            if (m.Couleur is not null) f |= 1;
            if (m.Opacite is not null) f |= 2 | (uint) (j?.Canal switch { "g" => 1, "b" => 2, "a" => 3, _ => 0 }) << 8;
            if (m.AlphaDansCouleur) f |= 32;
            if (j?.Inverse == true) f |= 64;
            if (j?.Motif is { Length: >= 12 } t && m.Couleur is not null) { f |= 4; (l[i].M0, l[i].M1, l[i].M2, l[i].M3) = (new(t[0], t[1], t[2], 0), new(t[3], t[4], t[5], 0), new(t[6], t[7], t[8], 0), new(t[9], t[10], t[11], 0)); }
            else if (j?.Iris is { } r) { f |= 16; l[i].M0 = new(MathF.Min(1, r[0] * 2.2f), MathF.Min(1, r[1] * 2.2f), MathF.Min(1, r[2] * 2.2f), 0); }
            if (j?.Gris == true) f |= 8;
            if (m.Vive) f |= 128;
            if (j?.Cadre is { Length: 4 } c) { f |= 1024; l[i].M0 = new(c[0], c[1], c[2], 0); l[i].M1 = new(c[3], 0, 0, 0); }
            if (j?.Rond == true) f |= 2048; if (j?.Allee == true) f |= 32768;
            (l[i].M1.W, l[i].M2.W) = (j?.Echelle ?? 1, j?.Delave ?? 0);
            l[i].M3.W = m.Genre switch { Genre.Transparent => m.Opacite is not null || m.AlphaDansCouleur ? 1 : j is null ? .32f : .5f, Genre.Marque => m.Prete ? m.Opacite is not null || m.AlphaDansCouleur ? 1 : .5f : 0, Genre.Hitbox => .45f, _ => 1 };
            if (m.Genre is Genre.Transparent or Genre.Marque) l[i].M3.W *= j?.Force ?? 1;
            l[i].Teinte = new(m.Teinte, MathF.Max(.05f, j?.Seuil ?? .333f));
            if (j is not null && m.Mele)
            {
                f |= 4096; var masque = m.Opacite is null && m.Masque is not null;
                if (masque) f |= 8192;
                l[i].M0 = new(j.Monde, j.Serre, j.EchelleMasque, j.CanalMasque switch { "g" => 1, "b" => 2, "a" => 3, _ => 0 });
                var premier = couches.Count; var n = 0;
                foreach (var (k, x) in (j.Couches ?? []).Zip([m.Deux, m.Trois]))
                    couches.Add(x is null ? default : new CoucheGpu { Poids = new(k.Poids[0], k.Poids[1], k.Poids[2], k.Poids[3]), Dose = new(k.Fixe, k.Base + (masque ? 0 : k.Masque * .5f), masque ? k.Masque : 0, k.Haut), Regle = new(k.Pente, k.Decalage, k.Somme ? 1 : 0, x.Couche), Teinte = new(k.Teinte[0], k.Teinte[1], k.Teinte[2], k.Delave), Place = new(k.Echelle, k.Monde, k.Coeur, k.Bord) });
                n = couches.Count - premier; l[i].Rien = n == 0 ? 0 : (uint) n << 24 | (uint) premier;
            }
            if (m.Sol is { } sol) { float A(int k) => k < sol.Length ? sol[k] : sol[0]; (l[i].M0, l[i].M1, l[i].M2, l[i].M3, l[i].Teinte) = (new(A(0), A(1), A(2), A(3)), new(A(4), 0, 0, 1), default, new(0, 0, 0, 1), new(1, 1, 1, .333f)); f &= 1; }
            (l[i].Couleur, l[i].Opacite, l[i].Drapeaux) = ((uint) (m.Couleur?.Couche ?? 0), (uint) ((m.Opacite ?? m.Masque)?.Couche ?? 0), f);
        }
        if (_aspects == 0) _aspects = Neuf(_table.Length * 16);
        fixed (Vector4* p = _table) Gl.NamedBufferSubData(_aspects, 0, _table.Length * 16, p);
        if (_tailleMatieres < l.Length || _matieres == 0) { _tailleMatieres = l.Length * 3 / 2 + 256; Refaire(ref _matieres, (long) _tailleMatieres * sizeof(MatiereGpu)); }
        fixed (MatiereGpu* p = l) Gl.NamedBufferSubData(_matieres, 0, (nint) l.Length * sizeof(MatiereGpu), p);
        if (_tailleCouches < couches.Count || _couches == 0) { _tailleCouches = couches.Count * 3 / 2 + 256; Refaire(ref _couches, (long) _tailleCouches * sizeof(CoucheGpu)); }
        if (couches.Count > 0) fixed (CoucheGpu* p = CollectionsMarshal.AsSpan(couches)) Gl.NamedBufferSubData(_couches, 0, (nint) couches.Count * sizeof(CoucheGpu), p);
    }

    // ---------------------------------------------------------------- une image

    private void Dimensionner(int l, int h)
    {
        if (_l == l && _h == h && _echantillons == Echantillons) return;
        if (_l > 0) { uint a = _couleur, b = _profondeur, c = _fbo, d = _fboSimple; Gl.DeleteRenderbuffers(1, &a); Gl.DeleteRenderbuffers(1, &b); Gl.DeleteFramebuffers(1, &c); Gl.DeleteFramebuffers(1, &d); Gl.JeterTexture(_couleurSimple); Gl.JeterTexture(_profondeurSimple); Gl.JeterTexture(_hiz); }
        (_l, _h, _echantillons, _hizPret) = (l, h, Echantillons, false);
        uint v;
        Gl.CreateRenderbuffers(1, &v); _couleur = v; Gl.NamedRenderbufferStorageMultisample(v, Echantillons, 0x8C43, l, h);
        Gl.CreateRenderbuffers(1, &v); _profondeur = v; Gl.NamedRenderbufferStorageMultisample(v, Echantillons, 0x8CAC, l, h);
        Gl.CreateFramebuffers(1, &v); _fbo = v; Gl.NamedFramebufferRenderbuffer(v, 0x8CE0, 0x8D41, _couleur); Gl.NamedFramebufferRenderbuffer(v, 0x8D00, 0x8D41, _profondeur);
        _couleurSimple = Gl.Texture(0x0DE1); Gl.TextureStorage2D(_couleurSimple, 1, 0x8C43, l, h);
        _profondeurSimple = Gl.Texture(0x0DE1); Gl.TextureStorage2D(_profondeurSimple, 1, 0x8CAC, l, h); Gl.TextureParameteri(_profondeurSimple, 0x2801, 0x2600); Gl.TextureParameteri(_profondeurSimple, 0x2800, 0x2600);
        Gl.CreateFramebuffers(1, &v); _fboSimple = v; Gl.NamedFramebufferTexture(v, 0x8CE0, _couleurSimple, 0); Gl.NamedFramebufferTexture(v, 0x8D00, _profondeurSimple, 0);
        (_hizL, _hizH) = (Moitie(l), Moitie(h)); _hizN = 1 + (int) MathF.Log2(Math.Max(_hizL, _hizH));
        _hiz = Gl.Texture(0x0DE1); Gl.TextureStorage2D(_hiz, _hizN, 0x822E, _hizL, _hizH);
        Gl.TextureParameteri(_hiz, 0x2801, 0x2700); Gl.TextureParameteri(_hiz, 0x2800, 0x2600); Gl.TextureParameteri(_hiz, 0x2802, 0x812F); Gl.TextureParameteri(_hiz, 0x2803, 0x812F);
        static int Moitie(int v) { var p = 1; while (p * 2 < v) p *= 2; return p; }
    }

    public Matrix4x4 VueProjection(float lacet, float tangage, int l, int h)
    {
        var tourne = Matrix4x4.CreateRotationX(tangage) * Matrix4x4.CreateRotationY(lacet);
        var f = 1 / MathF.Tan(Fov * MathF.PI / 360);
        return Matrix4x4.Transpose(tourne) * new Matrix4x4(f * h / l, 0, 0, 0, 0, f, 0, 0, 0, 0, 0, -1, 0, 0, Pres, 0);
    }

    public void Dessiner(int l, int h, Vector3 oeil, float lacet, float tangage)
    {
        Dimensionner(l, h);
        var debut = System.Diagnostics.Stopwatch.GetTimestamp();
        if (ARanger) Ranger();
        if (MatieresChangees) EnvoyerMatieres();
        MsRangement = Math.Max(MsRangement, System.Diagnostics.Stopwatch.GetElapsedTime(debut).TotalMilliseconds);
        // Temps passe par la carte graphique, lu quelques images plus tard.
        ulong ns; int pret;
        var q = _chronos[_tour & 3];
        if (_tour >= 4) { Gl.GetQueryObjectiv(q, 0x8867, &pret); if (pret != 0) { Gl.GetQueryObjectui64v(q, 0x8866, &ns); MsGpu = MsGpu * .9 + ns / 1e6 * .1; } }
        Gl.BeginQuery(0x88BF, q);

        var vue = VueProjection(lacet, tangage, l, h);
        var echelle = h / 2f / MathF.Tan(Fov * MathF.PI / 360);
        var tourne = Matrix4x4.CreateRotationX(tangage) * Matrix4x4.CreateRotationY(lacet);
        var (droite, haut, devant) = (new Vector3(tourne.M11, tourne.M12, tourne.M13), new Vector3(tourne.M21, tourne.M22, tourne.M23), -new Vector3(tourne.M31, tourne.M32, tourne.M33));

        if (_nbCommandes > 0) { Trier(vue, oeil, echelle, l, h); }

        Gl.BindFramebuffer(0x8D40, _fbo);
        Gl.Viewport(0, 0, l, h);
        Gl.Disable(0x0C11); Gl.Disable(0x0BE2); Gl.Disable(0x0B44);
        Gl.DepthMask(1); Gl.ClearDepth(0); Gl.Clear(0x100);
        Gl.Disable(0x0B71);
        Gl.UseProgram(_ciel);
        var t = MathF.Tan(Fov * MathF.PI / 360);
        V(_ciel, "droite", droite * t * l / h); V(_ciel, "haut", haut * t); V(_ciel, "devant", devant); V(_ciel, "brume", FondBas); V(_ciel, "zenith", FondHaut);
        Gl.BindVertexArray(_videVao); Gl.DrawArrays(4, 0, 3);
        Gl.Enable(0x0B71); Gl.DepthFunc(0x0206); // plus proche ou egal, en profondeur inversee

        Appels = 0; if (Coupe is not null) Gl.Enable(0x3000);
        if (_nbCommandes > 0)
        {
            if (FilDeFer) Gl.PolygonMode(0x0408, 0x1B01);
            Passer(Genre.Opaque, vue, oeil);
            Passer(Genre.Decoupe, vue, oeil);
            Gl.Enable(0x0BE2); Gl.BlendFunc(0x0302, 0x0303); Gl.DepthMask(0);
            Gl.Enable(0x8037); Gl.PolygonOffset(4, 4);
            if (Marques) Passer(Genre.Marque, vue, oeil);
            Gl.Disable(0x8037);
            Passer(Genre.Transparent, vue, oeil);
            if (Hitbox) { Gl.Enable(0x8037); Gl.PolygonOffset(1, 1); Passer(Genre.Hitbox, vue, oeil); Gl.Disable(0x8037); }
            Gl.DepthMask(1); Gl.Disable(0x0BE2);
            if (FilDeFer) Gl.PolygonMode(0x0408, 0x1B02);
        }
        if (Coupe is not null) Gl.Disable(0x3000);
        Tracer(vue, oeil, l, h);
        Gl.BlitNamedFramebuffer(_fbo, _fboSimple, 0, 0, l, h, 0, 0, l, h, 0x4000, 0x2600);
        if (Occlusion) { Gl.BlitNamedFramebuffer(_fbo, _fboSimple, 0, 0, l, h, 0, 0, l, h, 0x100, 0x2600); Empiler(); (_vueAvant, _oeilAvant, _hizPret) = (vue, oeil, true); } else _hizPret = false;
        Gl.BindFramebuffer(0x8D40, 0);
        Gl.Disable(0x0B71);
        Gl.Disable(0x8DB9);
        Gl.Viewport(ZoneX, ZoneY, l, h);
        Gl.UseProgram(_fin); Gl.BindTextureUnit(0, _couleurSimple); Gl.BindVertexArray(_videVao); Gl.DrawArrays(4, 0, 3);
        Entourer(vue, oeil, l, h);
        Gl.Enable(0x8DB9);
        Gl.EndQuery(0x88BF);
        _tour++;
    }

    public static readonly Vector3 BrumeCouleur = new(.584f, .672f, .701f); // 0xc9d6da en lumiere

    private void V(uint p, string nom, Vector3 v) => Gl.Uniform3f(U(p, nom), v.X, v.Y, v.Z);

    private void Trier(Matrix4x4 vue, Vector3 oeil, float echelle, int l, int h)
    {
        var zero = 0u;
        Gl.ClearNamedBufferSubData(_compteurs, 0x8236, 0, (nint) Groupes.Count * 16, 0x8D94, 0x1405, &zero);
        Gl.UseProgram(_trier);
        uint[] b = [_instances, _groupesGpu, _lots, _compteurs, _visibles];
        for (uint i = 0; i < b.Length; i++) Gl.BindBufferBase(Gl.SSBO, i, b[i]);
        Gl.Uniform1ui(U(_trier, "nb"), (uint) _dernier); V(_trier, "oeil", oeil);
        var p = stackalloc float[20];
        void Plan(int k, float x, float y, float z, float w) { var n = MathF.Sqrt(x * x + y * y + z * z); (p[k * 4], p[k * 4 + 1], p[k * 4 + 2], p[k * 4 + 3]) = (x / n, y / n, z / n, w / n); }
        Plan(0, vue.M14 + vue.M11, vue.M24 + vue.M21, vue.M34 + vue.M31, vue.M44 + vue.M41); Plan(1, vue.M14 - vue.M11, vue.M24 - vue.M21, vue.M34 - vue.M31, vue.M44 - vue.M41);
        Plan(2, vue.M14 + vue.M12, vue.M24 + vue.M22, vue.M34 + vue.M32, vue.M44 + vue.M42); Plan(3, vue.M14 - vue.M12, vue.M24 - vue.M22, vue.M34 - vue.M32, vue.M44 - vue.M42);
        Plan(4, vue.M14, vue.M24, vue.M34, -Pres);
        Gl.Uniform4fv(U(_trier, "plans"), 5, p);
        Gl.Uniform1f(U(_trier, "echelle"), echelle); Gl.Uniform1f(U(_trier, "seuil"), 1.1f / Finesse); Gl.Uniform1f(U(_trier, "fin"), 140 / Finesse); Gl.Uniform1f(U(_trier, "moyen"), 45 / Finesse);
        Gl.BindTextureUnit(3, _couverture); Gl.BindTextureUnit(4, _hiz);
        Gl.Uniform1i(U(_trier, "occlusion"), Occlusion && _hizPret && !Hitbox && !FilDeFer ? 1 : 0); Gl.Uniform1f(U(_trier, "pres"), Pres);
        var avant = _vueAvant; Gl.UniformMatrix4fv(U(_trier, "vuAvant"), 1, 0, (float*) &avant); V(_trier, "oeilAvant", _oeilAvant);
        Gl.Uniform2f(U(_trier, "tailleHiz"), _hizL, _hizH); Gl.Uniform2f(U(_trier, "ecran"), l, h);
        Gl.DispatchCompute((uint) (_dernier + 127) / 128, 1, 1);
        Gl.MemoryBarrier(0x2000);

        if (!_compter) Gl.ClearNamedBufferSubData(_sortie, 0x8236, 0, (nint) _nbCommandes * sizeof(Commande), 0x8D94, 0x1405, &zero);
        Gl.UseProgram(_tasser);
        uint[] c = [_source, _sortie, _rang, _blocs, _parSeau, _seaux];
        for (uint i = 0; i < c.Length; i++) Gl.BindBufferBase(Gl.SSBO, 5 + i, c[i]);
        Gl.Uniform1ui(U(_tasser, "nb"), (uint) _nbCommandes); Gl.Uniform1ui(U(_tasser, "nbSeaux"), (uint) _liste.Length);
        var lots = (uint) _nbCommandes / 256 + 1;
        for (var e = 0; e < 4; e++)
        {
            Gl.Uniform1i(U(_tasser, "etape"), e);
            Gl.DispatchCompute(e == 1 ? 1 : e == 3 ? Math.Max(lots, (uint) _liste.Length / 256 + 1) : lots, 1, 1);
            Gl.MemoryBarrier(0x2000);
        }
        Gl.MemoryBarrier(0x2000 | 0x40 | 0x1);
    }

    private void Passer(Genre genre, Matrix4x4 vue, Vector3 oeil, bool choix = false, bool saute = false)
    {
        uint courant = 0; var (page, tc, to, t2, t3) = (-1, -1, -1, -1, -1);
        var clarte = (Textures ? 1.75f : 1) * Clarte; // les textures du jeu sont sombres
        for (var i = 0; i < _liste.Length; i++)
        {
            var ((g, loin, pg, ec, eo, e2, e3, mele), debut, fin) = _liste[i];
            if (g != genre) continue;
            if (choix && loin && genre == Genre.Marque) continue;
            var prog = e2 == SeauSol && !choix ? _sol : mele && !choix ? _meler[(int) genre] : (choix ? _reconnaitre : _dessiner)[(int) genre + (loin ? 5 : 0)];
            if (prog != courant)
            {
                courant = prog;
                Gl.UseProgram(prog);
                Gl.BindBufferBase(Gl.SSBO, 0, _instances); Gl.BindBufferBase(Gl.SSBO, 2, _lots); Gl.BindBufferBase(Gl.SSBO, 4, _visibles); Gl.BindBufferBase(Gl.SSBO, 6, _sortie); Gl.BindBufferBase(Gl.SSBO, 11, _matieres); Gl.BindBufferBase(Gl.SSBO, 12, prog == _sol ? _aspects : _couches);
                Gl.BindTextureUnit(3, _couverture);
                Gl.BindBuffer(Gl.INDIRECT, _sortie); if (_compter) Gl.BindBuffer(Gl.PARAMETRES, _parSeau);
                Gl.UniformMatrix4fv(U(prog, "vue"), 1, 0, (float*) &vue); V(prog, "oeil", oeil);
                V(prog, "soleil", SoleilCouleur * clarte); V(prog, "ciel", CielCouleur * clarte); V(prog, "brume", FondBas); V(prog, "soleilVers", Vector3.Normalize(SoleilVers)); Gl.Uniform1f(U(prog, "coupe"), Coupe ?? 1e9f);
                if (!choix) Eclairer(prog, oeil);
                if (choix) Gl.Uniform1i(U(prog, "saute"), saute ? 1 : 0);
                Gl.Uniform2f(U(prog, "porteeBrume"), Brume * .09f, Brume); Gl.Uniform1i(U(prog, "sansTexture"), Textures && !ParNiveau ? 0 : 1); if (!choix) Gl.Uniform1i(U(prog, "parNiveau"), ParNiveau ? 1 : 0);
            }
            if (pg != page) Gl.BindVertexArray(_pages[page = pg].Vao);
            if (ec != tc) Gl.BindTextureUnit(0, _etageres[tc = ec].Texture);
            if (eo != to) Gl.BindTextureUnit(1, _etageres[to = eo].Texture);
            if (e2 == SeauSol) { if (!choix) Gl.BindTextureUnit(5, _imagesSol); t2 = -1; }
            else if (e2 != t2) Gl.BindTextureUnit(5, _etageres[t2 = e2].Texture);
            if (e3 != t3) Gl.BindTextureUnit(6, _etageres[t3 = e3].Texture);
            Gl.Uniform1ui(U(prog, "seau"), (uint) debut);
            if (_compter) Gl.MultiDrawElementsIndirectCount(4, 0x1405, (nint) debut * sizeof(Commande), i * 4, fin - debut, sizeof(Commande));
            else Gl.MultiDrawElementsIndirect(4, 0x1405, (nint) debut * sizeof(Commande), fin - debut, sizeof(Commande));
            Appels++;
        }
    }

    private void Eclairer(uint prog, Vector3 oeil)
    {
        var n = Math.Min(16, Lampes.Length); Gl.Uniform1i(U(prog, "nbLampes"), n); if (n == 0) return;
        var v = stackalloc Vector4[48];
        for (var i = 0; i < n; i++) { var x = Lampes[i]; v[i] = new(x.P - oeil, x.Portee); v[16 + i] = new(x.Couleur, x.CosDehors); v[32 + i] = new(x.Vers, x.CosDedans); }
        Gl.Uniform4fv(U(prog, "lampes"), 48, (float*) v);
    }

    private void Tracer(Matrix4x4 vue, Vector3 oeil, int l, int h)
    {
        if (Traits.Count == 0) return;
        if (_traits == 0) _traits = Gl.Programme("traits", (Gl.VERTEX, Nuanceurs.TraitsSommets), (Gl.FRAGMENT, Nuanceurs.TraitsPixels));
        if (_tailleTraits < Traits.Count) { _tailleTraits = Traits.Count * 2; Refaire(ref _tampTraits, (long) _tailleTraits * sizeof(Trait)); }
        var s = CollectionsMarshal.AsSpan(Traits); fixed (Trait* p = s) Gl.NamedBufferSubData(_tampTraits, 0, (nint) s.Length * sizeof(Trait), p);
        Gl.Enable(0x0BE2); Gl.BlendFunc(0x0302, 0x0303); Gl.DepthMask(0);
        Gl.UseProgram(_traits); Gl.BindVertexArray(_videVao); Gl.BindBufferBase(Gl.SSBO, 0, _tampTraits);
        Gl.UniformMatrix4fv(U(_traits, "vue"), 1, 0, (float*) &vue); V(_traits, "oeil", oeil); Gl.Uniform2f(U(_traits, "ecran"), l, h); Gl.Uniform1f(U(_traits, "echelle"), h / 2f / MathF.Tan(Fov * MathF.PI / 360));
        Gl.DrawArrays(4, 0, Traits.Count * 6);
        Gl.DepthMask(1); Gl.Disable(0x0BE2);
    }

    private void Empiler()
    {
        Gl.UseProgram(_pyramide);
        for (var n = 0; n < _hizN; n++)
        {
            Gl.BindTextureUnit(4, n == 0 ? _profondeurSimple : _hiz);
            Gl.Uniform1i(U(_pyramide, "niveau"), Math.Max(0, n - 1));
            Gl.BindImageTexture(0, _hiz, n, 0, 0, 0x88B9, 0x822E);
            Gl.DispatchCompute((uint) (Math.Max(1, _hizL >> n) + 7) / 8, (uint) (Math.Max(1, _hizH >> n) + 7) / 8, 1);
            Gl.MemoryBarrier(0x8 | 0x20);
        }
    }

    // ---------------------------------------------------------------- ce qui est sous la souris

    private uint _fboChoix, _objets2, _profondeur2; private int _cl, _ch;

    /// <summary>Numero de chaque objet visible dans ce rectangle de l'image (0 : rien qui se choisisse), de bas en haut, et profondeur du point du milieu. A appeler apres Dessiner, avec la meme vue.</summary>
    public (uint[] Objets, float Profondeur) Reconnaitre(int x, int y, int w, int h, Vector3 oeil, float lacet, float tangage, bool saute)
    {
        if (_nbCommandes == 0 || _l == 0) return ([], 0);
        return Reconnaitre(x, y, w, h, _l, _h, VueProjection(lacet, tangage, _l, _h), oeil, saute);
    }

    private (uint[], float) Reconnaitre(int x, int y, int w, int h, int l, int hauteur, Matrix4x4 vue, Vector3 oeil, bool saute)
    {
        if (_cl != w || _ch != h)
        {
            uint a = _fboChoix, b = _objets2, c = _profondeur2, v;
            if (a != 0) { Gl.DeleteFramebuffers(1, &a); Gl.DeleteRenderbuffers(1, &b); Gl.DeleteRenderbuffers(1, &c); }
            Gl.CreateRenderbuffers(1, &v); _objets2 = v; Gl.NamedRenderbufferStorageMultisample(v, 0, 0x8236, w, h);
            Gl.CreateRenderbuffers(1, &v); _profondeur2 = v; Gl.NamedRenderbufferStorageMultisample(v, 0, 0x8CAC, w, h);
            Gl.CreateFramebuffers(1, &v); _fboChoix = v; Gl.NamedFramebufferRenderbuffer(v, 0x8CE0, 0x8D41, _objets2); Gl.NamedFramebufferRenderbuffer(v, 0x8D00, 0x8D41, _profondeur2);
            (_cl, _ch) = (w, h);
        }
        Gl.BindFramebuffer(0x8D40, _fboChoix);
        Gl.Viewport(-x, -y, l, hauteur); // seul le rectangle demande tombe dans la petite image
        Gl.Disable(0x0C11); Gl.Disable(0x0BE2); Gl.Disable(0x0B44); Gl.DepthMask(1); Gl.ClearDepth(0);
        var rien = stackalloc uint[4]; Gl.ClearNamedFramebufferuiv(_fboChoix, 0x1800, 0, rien); Gl.Clear(0x100);
        Gl.Enable(0x0B71); Gl.DepthFunc(0x0206);
        foreach (var g in new[] { Genre.Opaque, Genre.Decoupe, Genre.Marque, Genre.Transparent, Genre.Hitbox })
        {
            if (g == Genre.Hitbox && !Hitbox) continue;
            if (g is Genre.Marque or Genre.Hitbox) { Gl.Enable(0x8037); Gl.PolygonOffset(4, 4); }
            Passer(g, vue, oeil, true, saute);
            Gl.Disable(0x8037);
        }
        var o = new uint[w * h]; float z;
        Gl.PixelStorei(0x0D05, 1);
        fixed (uint* p = o) Gl.ReadPixels(0, 0, w, h, 0x8D94, 0x1405, p);
        Gl.ReadPixels(w / 2, h / 2, 1, 1, 0x1902, 0x1406, &z);
        Gl.BindFramebuffer(0x8D40, 0);
        for (var i = 0; i < o.Length; i++) o[i]--; // uint.MaxValue : rien
        return (o, z);
    }

    /// <summary>Distance du premier objet rencontre vers le bas, sans compter les objets marques comme choisis. Null si rien.</summary>
    public float? Sonder(Vector3 depuis) => Distance(depuis, 0, -MathF.PI / 2 + 1e-4f);
    /// <summary>A quelle distance se trouve le premier solide dans cette direction. null : rien.</summary>
    public float? Distance(Vector3 depuis, float lacet, float tangage)
    {
        if (_nbCommandes == 0) return null;
        var (fov, occlusion) = (Fov, Occlusion);
        (Fov, Occlusion) = (4, false);
        try
        {
            var vue = VueProjection(lacet, tangage, 16, 16);
            Trier(vue, depuis, 4000, 16, 16);
            var (_, z) = Reconnaitre(7, 7, 3, 3, 16, 16, vue, depuis, true);
            return z > 0 ? Pres / z : null;
        }
        finally { (Fov, Occlusion) = (fov, occlusion); }
    }

    // ---------------------------------------------------------------- contour de la selection

    private uint _choisis, _masque, _fboMasque; private int _tailleChoisis, _ml, _mh;
    private (Maillage M, int Debut, int Nombre)[] _silhouettes = [];

    /// <summary>Objets a entourer. Vide : plus de contour.</summary>
    public void Souligner(IEnumerable<(Modele M, Instance I)> l)
    {
        var groupes = l.Select(x => (M: x.M.Niveaux[0] is { Page: >= 0 } a ? a : x.M.Niveaux[1] is { Page: >= 0 } b ? b : x.M.Niveaux[2] is { Page: >= 0 } c ? c : x.M.Niveaux[3] is { Page: >= 0 } d ? d : null, x.I)).Where(x => x.M is not null).GroupBy(x => x.M!).ToList();
        var tous = new List<Instance>(); var s = new List<(Maillage, int, int)>();
        foreach (var g in groupes) { var d = tous.Count; tous.AddRange(g.Select(x => x.I)); s.Add((g.Key, d, tous.Count - d)); }
        _silhouettes = [.. s];
        if (tous.Count == 0) return;
        if (_tailleChoisis < tous.Count) { _tailleChoisis = tous.Count * 2; Refaire(ref _choisis, (long) _tailleChoisis * sizeof(Instance)); }
        fixed (Instance* p = tous.ToArray()) Gl.NamedBufferSubData(_choisis, 0, (nint) tous.Count * sizeof(Instance), p);
    }

    private void Entourer(Matrix4x4 vue, Vector3 oeil, int l, int h)
    {
        if (_silhouettes.Length == 0) return;
        if (_ml != l || _mh != h)
        {
            uint v = _fboMasque; if (v != 0) { Gl.DeleteFramebuffers(1, &v); Gl.JeterTexture(_masque); }
            _masque = Gl.Texture(0x0DE1); Gl.TextureStorage2D(_masque, 1, 0x8229, l, h);
            Gl.TextureParameteri(_masque, 0x2801, 0x2601); Gl.TextureParameteri(_masque, 0x2800, 0x2601); Gl.TextureParameteri(_masque, 0x2802, 0x812F); Gl.TextureParameteri(_masque, 0x2803, 0x812F);
            Gl.CreateFramebuffers(1, &v); _fboMasque = v; Gl.NamedFramebufferTexture(v, 0x8CE0, _masque, 0);
            (_ml, _mh) = (l, h);
        }
        Gl.BindFramebuffer(0x8D40, _fboMasque); Gl.Viewport(0, 0, l, h); Gl.ClearColor(0, 0, 0, 0); Gl.Clear(0x4000); Gl.Disable(0x0B71); Gl.Disable(0x0BE2);
        Gl.UseProgram(_silhouette); Gl.BindBufferBase(Gl.SSBO, 0, _choisis);
        Gl.UniformMatrix4fv(U(_silhouette, "vue"), 1, 0, (float*) &vue); V(_silhouette, "oeil", oeil);
        foreach (var (m, debut, nombre) in _silhouettes)
        {
            if (m.Page < 0) continue;
            Gl.BindVertexArray(_pages[m.Page].Vao); Gl.Uniform1ui(U(_silhouette, "debut"), (uint) debut);
            Gl.DrawElementsInstancedBaseVertex(4, m.NbIndices, 0x1405, (nint) m.PremierIndice * 4, nombre, m.PremierSommet);
        }
        Gl.BindFramebuffer(0x8D40, 0); Gl.Viewport(ZoneX, ZoneY, l, h); Gl.Enable(0x0BE2); Gl.BlendFunc(0x0302, 0x0303);
        Gl.UseProgram(_contour); Gl.BindTextureUnit(0, _masque); Gl.Uniform2f(U(_contour, "pas"), 1f / l, 1f / h);
        Gl.BindVertexArray(_videVao); Gl.DrawArrays(4, 0, 3); Gl.Disable(0x0BE2);
    }

    /// <summary>Point du decor sous ce point de l'image, par rapport a l'oeil. Null dans le ciel.</summary>
    public Vector3? Viser(int x, int y, float lacet, float tangage)
    {
        if (_l == 0 || x < 0 || y < 0 || x >= _l || y >= _h) return null;
        Gl.BlitNamedFramebuffer(_fbo, _fboSimple, 0, 0, _l, _h, 0, 0, _l, _h, 0x100, 0x2600);
        float z; Gl.BindFramebuffer(0x8CA8, _fboSimple); Gl.ReadPixels(x, y, 1, 1, 0x1902, 0x1406, &z); Gl.BindFramebuffer(0x8D40, 0);
        return z <= 0 ? null : Point(x, y, z, lacet, tangage);
    }

    /// <summary>Place, par rapport a l'oeil, de ce point de l'image a cette profondeur.</summary>
    public Vector3 Point(int x, int y, float z, float lacet, float tangage)
    {
        var (d, t) = (Pres / z, MathF.Tan(Fov * MathF.PI / 360));
        return Vector3.Transform(new Vector3((2 * (x + .5f) / _l - 1) * t * _l / _h * d, (2 * (y + .5f) / _h - 1) * t * d, -d), Matrix4x4.CreateRotationX(tangage) * Matrix4x4.CreateRotationY(lacet));
    }

    /// <summary>Triangles et commandes de la derniere image. Lent : seulement pour l'affichage des mesures, de temps en temps.</summary>
    private uint _lecture; private long _tailleLecture; private int _nbLus; private (Seau Cle, int Debut, int Fin)[]? _lus;
    public void Compter(bool toutDeSuite = false)
    {
        if (_nbCommandes == 0 || _liste.Length == 0) return;
        // Lus au passage suivant : relire tout de suite obligerait le processeur a attendre la carte graphique.
        if (_lus is { } l && !toutDeSuite || (toutDeSuite && Demander() is var _ && (l = _lus!) is not null))
        {
            var n = new uint[l.Length];
            fixed (uint* p = n) Gl.GetNamedBufferSubData(_lecture, 0, n.Length * 4, p);
            var c = new Commande[_nbLus];
            fixed (Commande* p = c) Gl.GetNamedBufferSubData(_lecture, n.Length * 4, (nint) c.Length * sizeof(Commande), p);
            long t = 0; var v = 0;
            for (var i = 0; i < n.Length; i++) for (var k = 0; k < n[i]; k++) { var x = c[l[i].Debut + k]; t += (long) x.N / 3 * x.Instances; v++; }
            (Triangles, CommandesVues) = (t, v);
        }
        Demander();
        bool Demander()
        {
            var (a, b) = (_liste.Length * 4, (long) _nbCommandes * sizeof(Commande));
            if (_tailleLecture < a + b) { _tailleLecture = (a + b) * 3 / 2; if (_lecture != 0) Gl.Jeter(_lecture); _lecture = Gl.Tampon(); Gl.NamedBufferStorage(_lecture, (nint) _tailleLecture, null, 0x200); }
            Gl.CopyNamedBufferSubData(_parSeau, _lecture, 0, 0, a); Gl.CopyNamedBufferSubData(_sortie, _lecture, 0, a, (nint) b);
            (_lus, _nbLus) = (_liste, _nbCommandes);
            return true;
        }
    }

    /// <summary>Pour les essais : ce que coute l'image, modele par modele, du plus cher au moins cher.</summary>
    public string Couts()
    {
        var n = new uint[Groupes.Count * 4];
        fixed (uint* p = n) Gl.GetNamedBufferSubData(_compteurs, 0, (nint) n.Length * 4, p);
        var l = new List<(string Modele, int Niveau, long Objets, long Triangles, string Genre, bool Loin, int Famille, int Par)>();
        foreach (var g in Groupes)
            for (var k = 0; k < 4; k++)
                if (n[g.Numero * 4 + k] is > 0 and var c && g.Modele.Niveaux[k] is { } m)
                    l.Add((g.Modele.Chemin[(g.Modele.Chemin.LastIndexOf('/') + 1)..].Split('.')[0], k, c, c * (long) m.NbIndices / 3, k < 3 && g.Matieres[k].Parties is { Length: > 0 } q ? string.Join("+", q.Select(x => x.Genre).Distinct()) : "?", g.Loin, g.Famille, m.NbIndices / 3));
        string S(IEnumerable<(string Modele, int Niveau, long Objets, long Triangles, string Genre, bool Loin, int Famille, int Par)> x) => $"{x.Sum(v => v.Objets),9} objets {x.Sum(v => v.Triangles) / 1e6,8:0.00} M triangles";
        return "TOTAL " + S(l) + "\n" + string.Join("\n", l.GroupBy(v => (v.Loin, v.Famille)).OrderByDescending(g => g.Sum(v => v.Triangles)).Select(g => $"{(g.Key.Loin ? "loin " : "pres ")}famille {g.Key.Famille} {S(g)}")) + "\n"
            + string.Join("\n", l.GroupBy(v => (v.Loin, v.Niveau)).OrderBy(g => g.Key).Select(g => $"{(g.Key.Loin ? "loin " : "pres ")}niveau {g.Key.Niveau} {S(g)}")) + "\n" + string.Join("\n", l.GroupBy(v => v.Genre).OrderByDescending(g => g.Sum(v => v.Triangles)).Select(g => $"{g.Key,-24} {S(g)}")) + "\n\n"
            + string.Join("\n", l.GroupBy(v => (v.Modele, v.Niveau)).OrderByDescending(g => g.Sum(v => v.Triangles)).Take(40).Select(g => $"{g.Key.Modele,-52} niveau {g.Key.Niveau} {g.First().Par,7} tri {S(g)} {g.First().Genre}"));
    }

    /// <summary>Image de la fenetre, de haut en bas, quatre octets par point.</summary>
    public static byte[] Photographier(int l, int h)
    {
        var o = new byte[l * h * 4]; var r = new byte[o.Length];
        Gl.BindFramebuffer(0x8D40, 0);
        fixed (byte* p = o) Gl.ReadPixels(0, 0, l, h, 0x1908, 0x1401, p);
        for (var y = 0; y < h; y++) Buffer.BlockCopy(o, (h - 1 - y) * l * 4, r, y * l * 4, l * 4);
        return r;
    }

    public void Dispose() { }
}
