using System.Collections.Concurrent;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CUE4Parse.UE4.Assets.Exports.Component.Landscape;
using CUE4Parse.UE4.Assets.Exports.Component.SplineMesh;
using CUE4Parse.UE4.Objects.Core.Math;
using CUE4Parse_Conversion.Dto;
using CUE4Parse_Conversion.Options;

namespace HLExtracteur.Natif;

/// <summary>
/// Choisit ce qui doit etre en memoire autour de la camera, le lit sur tous les coeurs du processeur, le plus proche d'abord, et le donne au moteur.
/// Trois sortes de fils : le planificateur decide, les ouvriers lisent, et la fenetre pose sur la carte graphique ce qui est pret.
/// </summary>
public sealed class Chargeur : IDisposable
{
    public const int Terrain = 4, Courbes = 5, Invisible = 7;
    public static readonly string[] NomsFamilles = ["Bâtiments et objets", "Végétation", "Rochers", "Eau", "Terrain", "Chemins, clôtures, câbles"];

    private enum Etat { Rien, EnCours, La, Rate }

    private sealed class NiveauVif
    {
        public Fiche Fiche = null!; public string Carte = ""; public bool Grotte;
        public (int X, int Y)[] Cases = [];
        public int X0, Y0, X1, Y1;
        public volatile Etat Etat;
        public Lot[] Lots = [];
        // Ou est dessine chaque objet du niveau. Fait a la premiere modification.
        private Lot[]? _vus; private Dictionary<string, List<(Lot L, int I)>> _ou = [];
        public List<(Lot L, int I)> Ou(string cle)
        {
            if (!ReferenceEquals(_vus, Lots))
            {
                (_vus, _ou) = (Lots, new(StringComparer.Ordinal));
                foreach (var l in _vus) for (var i = 0; i < l.Noms.Length; i++) { if (!_ou.TryGetValue(l.Noms[i].Cle, out var v)) _ou[l.Noms[i].Cle] = v = []; v.Add((l, i)); }
            }
            return _ou.GetValueOrDefault(cle) ?? [];
        }
    }

    /// <summary>Les objets d'un niveau tombes dans une meme case de 50 m : l'unite qu'on pose et qu'on retire.</summary>
    private sealed class Lot
    {
        public (Modele M, string Habits, int Famille, bool Bloque, float Rayon)[] Cles = [];
        public int[] De = []; // pour chaque objet, sa cle
        public Instance[] Objets = [];
        public (string Cle, int Morceau)[] Noms = []; // pour chaque objet : qui il est dans le jeu. Morceau : -1 l'objet lui-meme, -2 un mur invisible
        public string Niveau = "";
        public int X, Y, Numero, Debut;
        public Vector3 Milieu; public float Rayon;
        public bool Loin;
        public volatile bool Pose, EnRoute;
        public (int X, int Y)[] Sols = []; // cases de 50 m dont le milieu est sur une dalle de terrain de ce lot
    }

    private sealed class Carre { public string Nom = ""; public float X0, Y0, X1, Y1; public bool Uni; public Lot? Leger, Parure, Autre, Fin; public readonly EnCours Fins = new(), Plus = new(); public int Montre, Etat = -1; public string Sol = ""; public FTransform PoseSol; public Lazy<Peinture?> Peinture = null!; }
    private sealed record Peinture(string Matiere, double[] U, double[] V);
    private sealed class TextureSuivie { public TextureNative? T; public volatile Etat Etat; public string Chemin = ""; public int Taille; public bool EnCouleur; public float Rang; public readonly List<MatiereNative> Pour = []; }
    private sealed class MatiereSuivie { public volatile bool Demande; public long Vu; public MatiereNative M = null!; public string Chemin = ""; public bool Loin; public volatile Etat Etat; public float Rang = float.MaxValue, Proche = float.MaxValue; public int Taille; public TextureSuivie? Couleur, Opacite, Deux, Trois, Masque; public bool Porte(TextureSuivie t) => Couleur == t || Opacite == t || Deux == t || Trois == t || Masque == t; }

    private readonly Jeu _jeu; private readonly Repertoire _rep; private readonly Modeles _modeles; private readonly Matieres _matieres; private readonly Textures _textures; private readonly Moteur _moteur;
    private NiveauVif[] _niveaux = [];
    private readonly ConcurrentDictionary<string, Modele> _tous = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Func<Maillage>> _uniques = new();
    private readonly Dictionary<(Modele, string, int, bool, bool), Groupe> _groupes = [];
    private readonly ConcurrentDictionary<(string, bool), MatiereSuivie> _suivies = new();
    private readonly ConcurrentDictionary<(string, int, bool), TextureSuivie> _images = new();
    private List<Carre> _carres = [];
    private volatile bool _carresLus;

    private readonly ConcurrentQueue<Action> _prets = new(); // a faire par la fenetre, courts et dans l'ordre
    private readonly ConcurrentQueue<Lot> _aPoser = new(), _aRetirer = new();
    private (float Rang, Action Faire)[] _taches = [];
    private int _suivante;
    private readonly SemaphoreSlim _reveil = new(0);
    private readonly CancellationTokenSource _fin = new();
    private readonly List<Thread> _fils = [];
    private volatile int _occupes;

    // Demandes de la fenetre, relues par le planificateur.
    public Vector3 Oeil; public float Rayon = 250; public int TailleTextures = 512; public bool Hitbox; public float Echelle = 800;
    public long BudgetGeometrie = 2L << 30, BudgetTextures = 3L << 30;
    public volatile string Etape = "", Detail = "";
    public volatile int Attente, LotsVoulus, LotsPoses, Rates, CarresFaits, CarresTotal;
    public byte[] Couverture = new byte[1024 * 1024]; private readonly byte[] _plan = new byte[1024 * 1024]; private volatile byte[]? _nouvelleCouverture;

    public Chargeur(Jeu jeu, Repertoire rep, Moteur moteur)
    {
        (_jeu, _rep, _moteur) = (jeu, rep, moteur);
        _modeles = new Modeles(jeu); _matieres = new Matieres(jeu); _textures = new Textures(_matieres);
        (moteur.Habiller, moteur.Servir) = (Habiller, Servir);
        MatiereNative Simple(Vector3 c) { var m = moteur.NouvelleMatiere(); (m.Genre, m.Teinte, m.Prete) = (Genre.Hitbox, c, true); return m; }
        moteur.MatiereHitbox = Simple(new(.745f, .238f, .023f)); moteur.MatierePrecise = Simple(new(.539f, .060f, .026f)); moteur.MatiereMur = Simple(new(.527f, .069f, .631f));
        for (var i = 0; i < Math.Clamp(Environment.ProcessorCount - 2, 2, 12); i++) Lancer($"Lecture {i + 1}", Ouvrier, ThreadPriority.BelowNormal);
        Lancer("Planificateur", Planifier, ThreadPriority.Normal);
    }

    private void Lancer(string nom, Action f, ThreadPriority p) { var t = new Thread(() => { try { f(); } catch (OperationCanceledException) { } }) { IsBackground = true, Name = nom, Priority = p }; _fils.Add(t); t.Start(); }

    private void Ouvrier()
    {
        while (!_fin.IsCancellationRequested)
        {
            var l = _taches; var i = Interlocked.Increment(ref _suivante) - 1;
            if (i >= l.Length || !ReferenceEquals(l, _taches)) { _reveil.Wait(50, _fin.Token); continue; }
            Interlocked.Increment(ref _occupes);
            try { l[i].Faire(); } catch (Exception e) when (e is not OperationCanceledException) { Serilog.Log.Warning(e, "Lecture"); } finally { Interlocked.Decrement(ref _occupes); }
        }
    }

    // ---------------------------------------------------------------- planificateur

    private void Planifier()
    {
        Etape = "Plan du monde";
        _rep.Placer(_rep.Niveaux.Keys.First()); // relie les niveaux au monde ouvert
        _niveaux = _rep.Niveaux.Values.AsParallel().Where(f => f.Cases.Count > 0 && !Repertoire.EstSpecial(f.Chemin) && Repertoire.Role(f.Chemin) != "saisons").Select(f =>
        {
            var c = _rep.CasesDansLeMonde(f).Distinct().ToArray();
            return new NiveauVif { Fiche = f, Carte = _rep.Placer(f.Chemin).Carte, Grotte = _rep.EstGrotte(f.Chemin), Cases = c, X0 = c.Min(p => p.X), X1 = c.Max(p => p.X), Y0 = c.Min(p => p.Y), Y1 = c.Max(p => p.Y) };
        }).ToArray();
        new Thread(() => { try { LireCarres(); } catch (Exception e) { Serilog.Log.Error(e, "Carte lointaine"); } }) { IsBackground = true, Name = "Carte lointaine" }.Start();
        long tour = 0;
        while (!_fin.IsCancellationRequested)
        {
            var t0 = Environment.TickCount64;
            try { Tour(++tour); } catch (Exception e) when (e is not OperationCanceledException) { Serilog.Log.Error(e, "Planificateur"); }
            _fin.Token.WaitHandle.WaitOne((int) Math.Max(20, 140 - (Environment.TickCount64 - t0)));
        }
    }

    private static float Ecart((int X, int Y) c, Vector3 o) => MathF.Max(MathF.Max(c.X * 50f - o.X, o.X - (c.X + 1) * 50f), MathF.Max(c.Y * 50f - o.Z, o.Z - (c.Y + 1) * 50f)) is var d && d > 0
        ? MathF.Sqrt(MathF.Pow(MathF.Max(0, MathF.Max(c.X * 50f - o.X, o.X - (c.X + 1) * 50f)), 2) + MathF.Pow(MathF.Max(0, MathF.Max(c.Y * 50f - o.Z, o.Z - (c.Y + 1) * 50f)), 2)) : 0;

    private void Tour(long tour)
    {
        var (oeil, rayon, echelle) = (Oeil, Rayon, Echelle);
        var aFaire = new List<(float, Action)>();
        var touches = new List<Modele>();
        var cases = new Dictionary<(int, int), bool>(); // case -> tout y est pose et lisible
        var (voulus, poses) = (0, 0);

        void Toucher(Lot l, float d)
        {
            foreach (var (m, _, famille, bloque, r) in l.Cles)
            {
                if (m.VuA != tour) { m.VuA = tour; m.Distance = float.MaxValue; m.Voulu = 2; m.HitboxVue = false; touches.Add(m); }
                m.Distance = MathF.Min(m.Distance, d);
                var px = r * echelle / MathF.Max(d, 1);
                m.Voulu = Math.Min(m.Voulu, px > 140 ? 0 : px > 45 ? 1 : 2);
                if (bloque || famille == Invisible) m.HitboxVue = true;
            }
        }

        var (carte, isoles, masques) = (Carte, Isoles, Masques);
        foreach (var n in _niveaux)
        {
            var dans = false; var mieux = float.MaxValue;
            // Une grotte sous le chateau ne se voit que de l'interieur : on ne la charge que si on y est entre.
            if (Admis(n, carte, isoles, masques) && n.X0 * 50f - oeil.X <= rayon + 60 && oeil.X - (n.X1 + 1) * 50f <= rayon + 60 && n.Y0 * 50f - oeil.Z <= rayon + 60 && oeil.Z - (n.Y1 + 1) * 50f <= rayon + 60)
                foreach (var c in n.Cases) { var d = Ecart(c, oeil); if (d < mieux) mieux = d; }
            dans = mieux <= rayon;
            if (!dans)
            {
                if (n.Etat != Etat.La) continue;
                var reste = false;
                foreach (var l in n.Lots) if (l.Pose && !l.EnRoute) { if (mieux > rayon + 60) { l.EnRoute = true; _aRetirer.Enqueue(l); } else Toucher(l, Ecart((l.X, l.Y), oeil)); reste = true; }
                if (!reste && mieux > rayon + 400) { n.Lots = []; n.Etat = Etat.Rien; }
                continue;
            }
            if (n.Etat == Etat.Rien) { var v = n; aFaire.Add((mieux - 2000, () => Preparer(v))); }
            if (n.Etat is Etat.Rien or Etat.EnCours) { foreach (var c in n.Cases) if (Ecart(c, oeil) <= rayon) cases[c] = false; continue; }
            foreach (var l in n.Lots)
            {
                var d = Ecart((l.X, l.Y), oeil);
                if (d > rayon) { if (l.Pose && !l.EnRoute) { if (d > rayon + 60) { l.EnRoute = true; _aRetirer.Enqueue(l); } else Toucher(l, d); } continue; }
                voulus++;
                Toucher(l, d);
                if (!l.Pose && !l.EnRoute) { l.EnRoute = true; _aPoser.Enqueue(l); }
                if (l.Pose) poses++;
                var ok = l.Pose && l.Cles.All(c => c.M.Rate || c.Famille == Invisible || c.M.Niveaux[0] is not null || c.M.Niveaux[1] is not null || c.M.Niveaux[2] is not null);
                cases[(l.X, l.Y)] = ok && cases.GetValueOrDefault((l.X, l.Y), true);
                if (ok) foreach (var k in l.Sols) cases.TryAdd(k, true);
            }
        }
        if (_carresLus && carte == "Overland" && isoles is null) Carres(oeil, Toucher);
        foreach (var (m, ou, r, bloque) in Edites)
        {
            var d = MathF.Max(0, (ou - oeil).Length() - r);
            if (m.VuA != tour) { m.VuA = tour; m.Distance = float.MaxValue; m.Voulu = 2; m.HitboxVue = false; touches.Add(m); }
            m.Distance = MathF.Min(m.Distance, d);
            var px = r * echelle / MathF.Max(d, 1);
            m.Voulu = Math.Min(m.Voulu, px > 140 ? 0 : px > 45 ? 1 : 2);
            if (bloque) m.HitboxVue = true;
        }

        var nbNiveaux = aFaire.Count;
        // Modeles : d'abord une version, meme legere, de tout ; ensuite la finesse voulue.
        foreach (var m in touches)
        {
            if (m.Rate) continue;
            var un = m.Niveaux[0] ?? m.Niveaux[1] ?? m.Niveaux[2];
            if (!m.Chemin.StartsWith('~') || Silhouettes.Connues.Contains(m.Chemin))
            {
                if (un is null) Demander(aFaire, m, 2, m.Distance);
                else if (Math.Min(m.Voulu, m.Details - 1) is var v && m.Niveaux[v] is null && (m.Absents >> v & 1) == 0 && !Enumerable.Range(0, v).Any(k => m.Niveaux[k] is not null)) Demander(aFaire, m, v, m.Distance + 150);
            }
            if (Hitbox && m.HitboxVue && m.Niveaux[3] is null) Demander(aFaire, m, 3, m.Distance + 60);
        }
        var nbModeles = aFaire.Count;
        foreach (var s in _suivies.Values)
        {
            if (s.Etat == Etat.Rien && s.Demande) { var v = s; aFaire.Add((s.Rang - 500, () => Decrire(v))); }
        }
        foreach (var (k, pris) in _sols) if (!pris) { var v = k; aFaire.Add((-300, () => LireSol(v))); }
        var nbMatieres = aFaire.Count;
        foreach (var t in _images.Values)
            if (t.Etat == Etat.Rien) { var v = t; aFaire.Add((t.Rang + 40, () => Imager(v))); }
        Detail = $"{nbNiveaux} niveaux, {nbModeles - nbNiveaux} modèles, {nbMatieres - nbModeles} matières, {aFaire.Count - nbMatieres} textures";
        aFaire.Sort((a, b) => a.Item1.CompareTo(b.Item1));
        _taches = [.. aFaire];
        Interlocked.Exchange(ref _suivante, 0);
        if (aFaire.Count > 0) try { _reveil.Release(Math.Min(aFaire.Count, _fils.Count)); } catch (SemaphoreFullException) { }
        (Attente, LotsVoulus, LotsPoses) = (aFaire.Count + _occupes, voulus, poses);

        // La ou le vrai decor est entierement pose, avec ses voisins, la copie lointaine s'efface.
        var plan = _plan; Array.Clear(plan);
        foreach (var ((x, y), ok) in cases)
        {
            if (!ok || Ecart((x, y), oeil) > rayon - 75) continue;
            var tout = true;
            for (var i = -1; i <= 1 && tout; i++) for (var j = -1; j <= 1 && tout; j++) if (cases.TryGetValue((x + i, y + j), out var v) && !v) tout = false;
            if (tout && x + 512 is >= 0 and < 1024 && y + 512 is >= 0 and < 1024) plan[(y + 512) * 1024 + x + 512] = 255;
        }
        if (!plan.AsSpan().SequenceEqual(Couverture)) { Couverture = _nouvelleCouverture = (byte[]) plan.Clone(); }

        // Trop de geometrie : on rend d'abord ce qu'on n'a pas vu depuis longtemps, puis le detail devenu inutile.
        if (_moteur.OctetsGeometrie > BudgetGeometrie)
        {
            var vieux = _tous.Values.Where(m => m.VuA < tour - 20 && m.Niveaux.Any(k => k is not null)).OrderBy(m => m.VuA).Take(200).ToList();
            foreach (var m in vieux) { var v = m; _prets.Enqueue(() => { if (v.Poses > 0) return; for (var k = 0; k < 4; k++) if (v.Niveaux[k] is { } x) { _moteur.Retirer(x); v.Niveaux[k] = null; } }); }
            if (vieux.Count == 0)
                foreach (var m in touches.Where(m => m.Voulu > 0 && m.Niveaux[0] is not null && (m.Niveaux[1] ?? m.Niveaux[2]) is not null).OrderByDescending(m => m.Distance).Take(100)) { var v = m; _prets.Enqueue(() => { if (v.Niveaux[0] is { } x && (v.Niveaux[1] ?? v.Niveaux[2]) is not null) { _moteur.Retirer(x); v.Niveaux[0] = null; } }); }
        }
    }

    /// <summary>Carte du jeu affichee, niveaux a montrer seuls, et niveaux caches par l'utilisateur.</summary>
    public volatile string Carte = "Overland"; public volatile HashSet<string>? Isoles; public volatile HashSet<string> Masques = new(StringComparer.OrdinalIgnoreCase);
    private static bool Admis(NiveauVif n, string carte, HashSet<string>? isoles, HashSet<string> masques) => n.Carte == carte && (isoles is null ? !n.Grotte && !masques.Contains(n.Fiche.Chemin) : isoles.Contains(n.Fiche.Chemin));
    /// <summary>Les niveaux lus autour de la camera, avec leur nombre d'objets. Ceux qu'on a caches restent dans la liste.</summary>
    public List<(string Chemin, int N)> Charges()
    {
        var (carte, oeil, r, isoles) = (Carte, Oeil, Rayon, Isoles);
        return [.. _niveaux.Where(n => n.Carte == carte && (!n.Grotte || isoles?.Contains(n.Fiche.Chemin) == true) && (n.Lots.Length > 0 || Masques.Contains(n.Fiche.Chemin) && n.Cases.Any(c => Ecart(c, oeil) <= r))).Select(n => (n.Fiche.Chemin, n.Fiche.Objets + n.Fiche.Morceaux))];
    }
    /// <summary>Tous les niveaux proches, pour y lire ce qui n'a pas de modele.</summary>
    public List<string> Proches(Vector3 ou, float rayon) { var (carte, isoles, masques) = (Carte, Isoles, Masques); return [.. _niveaux.Where(n => Admis(n, carte, isoles, masques) && n.Cases.Any(c => Ecart(c, ou) <= rayon)).Select(n => n.Fiche.Chemin)]; }
    /// <summary>L'emprise des objets poses d'un niveau, en metres.</summary>
    public (Vector3 Bas, Vector3 Haut)? Limites(string chemin)
    {
        if (_parChemin.Count == 0) foreach (var n in _niveaux) _parChemin[n.Fiche.Chemin] = n;
        if (!_parChemin.TryGetValue(chemin, out var v)) return null; var (a, b) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var l in v.Lots) foreach (var o in l.Objets) { a = Vector3.Min(a, o.P); b = Vector3.Max(b, o.P); }
        return a.X > b.X ? null : (a, b);
    }

    private void Demander(List<(float, Action)> l, Modele m, int niveau, float rang)
    {
        if ((m.Demandes >> niveau & 1) != 0) return;
        l.Add((rang, () =>
        {
            lock (m) { if ((m.Demandes >> niveau & 1) != 0) return; m.Demandes |= 1 << niveau; }
            Maillage? x = null;
            try { x = m.Chemin[0] == '~' ? niveau == 3 ? null : Silhouettes.Maillage(m.Chemin) : niveau == 3 ? Collision(m.Chemin) : _uniques.TryGetValue(m.Chemin, out var faire) ? faire() : Lire(_modeles.Lire(m.Chemin, niveau)); }
            catch (Exception e) { if (niveau < 3) { if (!m.Rate) Interlocked.Increment(ref Rates0); Serilog.Log.Debug(e, "Modele illisible : {Chemin}", m.Chemin); } }
            _prets.Enqueue(() => Recevoir(m, niveau, x));
        }));
    }
    private int Rates0;

    private void Recevoir(Modele m, int niveau, Maillage? x)
    {
        m.Demandes &= ~(1 << niveau);
        if (x is null || x.Indices.Length == 0) { m.Absents |= 1 << niveau; if (niveau < 3) { m.Rate = m.Niveaux.Take(3).All(k => k is null); Rates = Rates0; } else m.Niveaux[3] = new Maillage(); return; }
        if (niveau < 3)
        {
            m.Details = Math.Min(3, x.Details);
            if (x.Detail != niveau) m.Absents |= 1 << niveau;
            niveau = Math.Min(x.Detail, 2);
            if (m.Niveaux[niveau] is not null) return;
        }
        if (m.Boule.W == 0) { var c = (x.Bas + x.Haut) / 2; m.Boule = new(c, (x.Haut - x.Bas).Length() / 2); }
        _moteur.Poser(x);
        if (x.Page < 0)
        {
            // La carte graphique est pleine : on prend moins de place aux textures, et ce modele sera redemande.
            BudgetTextures = Math.Max(400L << 20, Math.Min(BudgetTextures, _moteur.OctetsImages) * 8 / 10); _budget = Math.Min(_budget == 0 ? long.MaxValue : _budget, BudgetTextures);
            Serilog.Log.Warning("Plus de place pour les modeles : textures ramenees a {Mo} Mo", BudgetTextures >> 20); return;
        }
        m.Niveaux[niveau] = x;
        x.Alleger();
        _change = true;
    }

    // ---------------------------------------------------------------- cote fenetre

    private bool _change; private long _dernierRang, _dernierMenage;

    /// <summary>Pose ce qui est pret, sans depasser le temps donne : l'image reste fluide pendant le chargement.</summary>
    public void Avancer(double ms)
    {
        var chrono = System.Diagnostics.Stopwatch.StartNew();
        while (_prets.TryDequeue(out var f)) { f(); if (chrono.Elapsed.TotalMilliseconds > ms) break; }
        // Poser ou retirer un lot refait le rangement : on les groupe.
        var presse = Environment.TickCount64 - _dernierRang > (_moteur.ObjetsPoses < 20000 ? 120 : 350);
        if (!presse) return;
        while (chrono.Elapsed.TotalMilliseconds < ms * 2 && _aRetirer.TryDequeue(out var l)) { if (l.Pose) { _moteur.Enlever(l.Numero, l.Debut, l.Objets); l.Pose = false; _change = true; _ordre = null; } l.EnRoute = false; }
        while (chrono.Elapsed.TotalMilliseconds < ms * 2 && _aPoser.TryDequeue(out var l)) { Poser(l); _change = true; }
        if (_nouvelleCouverture is { } c) { _nouvelleCouverture = null; _moteur.Couvrir(c); }
        _maintenant = Environment.TickCount64;
        if (_maintenant - _dernierMenage > 3000) { _dernierMenage = _maintenant; Menage(); }
        if (_change) { _change = false; _moteur.ARanger = true; }
        _dernierRang = Environment.TickCount64;
    }

    // Grands plans d'eau : d'une seule piece sur des kilometres, on ne les perce pas la ou le decor est charge.
    private static readonly Regex Eau = new("/BasicShapes/Plane|LakeLod|_Lake_|_Ocean", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private void Poser(Lot l)
    {
        if (!l.Pose)
        {
            var g = new uint[l.Cles.Length];
            var garde = l.Cles.Select(c => l.Loin && Eau.IsMatch(c.M.Chemin)).ToArray();
            for (var i = 0; i < g.Length; i++)
            {
                var (m, habits, famille, bloque, _) = l.Cles[i];
                if (!_groupes.TryGetValue((m, habits, famille, l.Loin, bloque), out var v)) _groupes[(m, habits, famille, l.Loin, bloque)] = v = _moteur.NouveauGroupe(m, habits, famille, l.Loin, bloque);
                g[i] = (uint) v.Numero;
            }
            l.Numero = _moteur.NouveauLot(l.Loin);
            for (var i = 0; i < l.Objets.Length; i++) { l.Objets[i].Groupe = g[l.De[i]]; l.Objets[i].Lot = (uint) l.Numero | (garde[l.De[i]] ? 0x80000000u : 0); }
            l.Debut = _moteur.Ajouter(l.Objets);
            l.Pose = true;
            if (!l.Loin) _moteur.Montrer(l.Numero, true, false, (uint) (l.Niveau.GetHashCode() & 0xffffff) | 1);
            if (!l.Loin && _caches.TryGetValue(l.Niveau, out var caches)) for (var i = 0; i < l.Noms.Length; i++) if (caches.Contains(l.Noms[i].Cle)) _moteur.Cacher(l.Debut + i, 0, true);
            _ordre = null;
        }
        l.EnRoute = false;
    }

    private (MatiereNative[] L, bool Sur) Habiller(Groupe g, Maillage x)
    {
        var (l, sur) = (new MatiereNative[x.Parties.Length], true);
        for (var i = 0; i < l.Length; i++)
        {
            var p = x.Parties[i];
            var s = Trouver(Teindre(p.Matiere, g, x), g.Loin);
            if (g.Par.TryGetValue(p.Numero, out var h) && (h = Section.Choisir(p.Matiere, h)) != p.Matiere)
            {
                // Le sol lointain porte en jeu une matiere de saison, sans image : on garde celle qui a ete peinte pour lui.
                var a = Trouver(Teindre(h, g, x), g.Loin);
                if (!g.Loin) s = a;
                else
                {
                    if (a.Etat != Etat.La || s.Etat != Etat.La) { sur = false; Servir(s.M); Servir(a.M); }
                    if (a.Etat != Etat.La || a.M.Jeu?.Couleur is { Length: > 0 } || s.Etat != Etat.La || s.M.Jeu?.Couleur is not { Length: > 0 }) s = a;
                }
            }
            s.Rang = MathF.Min(s.Rang, g.Modele.Distance);
            l[i] = s.M;
        }
        return (l, sur);
    }

    /// <summary>Une matiere faite de plusieurs images se melange selon la peinture des sommets. Un objet repeint, ou un modele sans peinture, a sa propre version.</summary>
    private string Teindre(string chemin, Groupe g, Maillage x)
    {
        if (g.Loin || chemin == "" || chemin[0] == '~' || chemin.Contains('@')) return chemin;
        var code = g.Peint != "" ? g.Peint : x.Peint ? "" : "FFFF";
        return code == "" || _matieres.Simple(chemin) ? chemin : chemin + "#" + code;
    }

    /// <summary>Cette matiere est portee par un objet pose : elle doit etre chargee, et le rester.</summary>
    private void Servir(MatiereNative m)
    {
        if (m.Suivi is not MatiereSuivie s) return;
        s.Vu = _servis = _maintenant;
        s.Demande = true;
    }
    private long _maintenant, _servis; // _servis : dernier rangement

    private MatiereSuivie Trouver(string chemin, bool loin)
    {
        if (_suivies.TryGetValue((chemin, loin), out var s)) return s;
        s = new MatiereSuivie { Chemin = chemin, Loin = loin, M = _moteur.NouvelleMatiere() };
        s.M.Suivi = s;
        s.M.Genre = Genre.Rien; // rien a montrer avant de savoir ce que c'est
        return _suivies[(chemin, loin)] = s;
    }

    /// <summary>Change la taille des textures les plus proches : tout se recharge, le plus proche d'abord.</summary>
    public void Retexturer(int taille) { if (taille != TailleTextures) { TailleTextures = taille; Ajuster(); } }

    /// <summary>De combien de crans les textures sont baissees, faute de place sur la carte graphique.</summary>
    public int Serre { get; private set; }
    private readonly Dictionary<string, (float ParPoint, int Cote)> _poids = new(StringComparer.OrdinalIgnoreCase); // ce que pese une image, et sa plus grande taille si on l'a atteinte
    private long _budget;

    /// <summary>La taille utile a cette distance. Au loin, une grande image ne se verrait pas et prendrait la place des autres.</summary>
    private int Utile(float distance, int actuelle, int serre)
    {
        int T(float d) => Math.Max(Math.Min(TailleTextures, serre > 3 ? 128 : serre > 1 ? 256 : 512), TailleTextures >> ((d < 20 ? 0 : d < 50 ? 1 : d < 120 ? 2 : 3) + serre / 3));
        var d = distance * (1 + serre * .5f); var voulue = T(d);
        return actuelle > voulue && T(d / 1.35f) >= actuelle && actuelle <= TailleTextures ? actuelle : voulue; // on ne change pas a chaque pas
    }

    /// <summary>Le plus petit nombre de crans qui fait tenir toutes les images voulues dans la place prevue.</summary>
    private int Serrer()
    {
        if (_budget == 0) _budget = BudgetTextures;
        // Le jeu et les autres programmes prennent aussi de la place : on leur en laisse, et on la reprend quand ils la rendent.
        if (Application.MemoireLibre() is > 0 and var libre) { if (libre < 500) BudgetTextures = Math.Max(400L << 20, Math.Min(BudgetTextures, _moteur.OctetsImages) - (700L - libre << 20)); else if (libre > 2500) BudgetTextures = Math.Min(_budget, BudgetTextures + (256L << 20)); }
        var voulues = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); long loin = 0;
        foreach (var t in _images.Values) if (t.T is not null && t.Pour.All(m => m.Suivi is MatiereSuivie { Loin: true })) loin += t.T.Etagere.ParCouche;
        for (var k = 0; ; k++)
        {
            voulues.Clear(); double total = loin;
            foreach (var s in _suivies.Values)
            {
                if (s.Loin || s.Etat != Etat.La || s.Proche == float.MaxValue) continue;
                var taille = Utile(s.Proche, 0, k); foreach (var t in new[] { s.Couleur, s.Opacite, s.Deux, s.Trois }) if (t is not null && voulues.GetValueOrDefault(t.Chemin) < taille) voulues[t.Chemin] = taille;
            }
            foreach (var (c, t) in voulues) { var (p, cote) = _poids.GetValueOrDefault(c, (1, 4096)); var l = (double) Math.Min(t, cote); total += l * l * p * 1.34; }
            if (k >= 6 || total < BudgetTextures * (k < Serre ? .7 : .9)) return k;
        }
    }

    /// <summary>Donne a chaque matiere des images a la mesure de l'objet le plus proche qui la porte.</summary>
    private void Ajuster()
    {
        var oeil = Oeil; var d = new float[_moteur.Groupes.Count]; Array.Fill(d, float.MaxValue);
        foreach (var n in _niveaux) foreach (var l in n.Lots) if (l.Pose) for (var i = 0; i < l.Objets.Length; i++) { ref var o = ref l.Objets[i]; if (o.Groupe < d.Length) d[o.Groupe] = MathF.Min(d[o.Groupe], MathF.Max(0, Vector3.Distance(o.P, oeil) - l.Cles[l.De[i]].Rayon)); }
        foreach (var s in _suivies.Values) s.Proche = float.MaxValue;
        foreach (var g in _moteur.Groupes)
        {
            if (g.Loin || g.Total == 0 || g.Numero >= d.Length) continue;
            var proche = d[g.Numero] < float.MaxValue ? d[g.Numero] : g.Modele.Distance;
            foreach (var (_, parties) in g.Matieres) if (parties is not null) foreach (var m in parties) if (m.Suivi is MatiereSuivie s) s.Proche = MathF.Min(s.Proche, proche);
        }
        if (Serrer() is var cran && cran != Serre) { Serilog.Log.Information("Textures serrees de {Cran} crans, {Prise} Mo prises", cran, _moteur.OctetsImages >> 20); Serre = cran; }
        foreach (var s in _suivies.Values)
        {
            if (s.Loin || s.Etat != Etat.La || s.M.Sol is not null || s.Proche == float.MaxValue) continue;
            var t = Utile(s.Proche, s.Taille, Serre); if (t == s.Taille) continue;
            s.Taille = t; s.Rang = s.Proche;
            TextureSuivie? Autre(TextureSuivie? x, int plafond = 4096) => x is null ? null : Image(x.Chemin, Math.Min(t, plafond), x.EnCouleur, s, s.Proche);
            (s.Couleur, s.Opacite, s.Deux, s.Trois, s.Masque) = (Autre(s.Couleur), Autre(s.Opacite), Autre(s.Deux), Autre(s.Trois), Autre(s.Masque, 512));
            Vetir(s.M);
        }
    }

    /// <summary>Rend la place des textures qui ne servent plus : celles d'une autre taille tout de suite, les autres quand la memoire se remplit.</summary>
    private void Menage()
    {
        Ajuster();
        var plein = _moteur.OctetsImages > BudgetTextures;
        foreach (var (cle, t) in _images)
        {
            if (t.Etat == Etat.Rien && !t.Pour.Any(m => m.Suivi is MatiereSuivie s && s.Porte(t))) lock (t) if (t.Etat == Etat.Rien) { t.Etat = Etat.Rate; _images.TryRemove(cle, out _); continue; } // demandee, puis plus voulue avant d'etre lue
            if (t.Etat != Etat.La || t.T is null) continue;
            // Une matiere garde son ancienne image tant que la nouvelle n'est pas la.
            t.Pour.RemoveAll(m => (m.Suivi is not MatiereSuivie s || !s.Porte(t)) && m.Couleur != t.T && m.Opacite != t.T && m.Deux != t.T && m.Trois != t.T && m.Masque != t.T);
            if (t.Pour.Count > 0)
            {
                if (!plein || t.Pour.Any(m => ((MatiereSuivie) m.Suivi!).Vu >= _servis - 30000)) continue;
                foreach (var m in t.Pour)
                {
                    var s = (MatiereSuivie) m.Suivi!;
                    (s.Couleur, s.Opacite, s.Deux, s.Trois, s.Masque, s.Demande, s.Etat, s.Rang) = (null, null, null, null, null, false, Etat.Rien, float.MaxValue);
                    (m.Couleur, m.Opacite, m.Deux, m.Trois, m.Masque, m.Prete, m.Genre) = (null, null, null, null, null, false, Genre.Rien);
                }
            }
            _moteur.Retirer(t.T);
            _images.TryRemove(cle, out _);
            _moteur.MatieresChangees = true;
        }
    }

    // ---------------------------------------------------------------- ouvriers : matieres et textures

    private void Decrire(MatiereSuivie s)
    {
        lock (s) { if (s.Etat != Etat.Rien) return; s.Etat = Etat.EnCours; }
        Matiere? j = null;
        if (Sol.Lire(s.Chemin) is var (aspects, lointain))
        {
            if (lointain != "") try { j = _matieres.Lire(lointain); } catch (Exception e) { Serilog.Log.Debug(e, "Matiere illisible : {Chemin}", lointain); }
            foreach (var a in aspects) foreach (var i in new[] { Sol.Aspects[a].Image, Sol.Aspects[a].Loin }) if (i != "") _sols.TryAdd(Sol.ImageDe(i), false);
            _prets.Enqueue(() =>
            {
                (s.M.Sol, s.M.Jeu, s.M.Genre, s.M.Teinte, s.M.Prete) = (aspects, j, Genre.Opaque, Vector3.One, true);
                if (j is { Couleur.Length: > 0 }) { s.Couleur = Image(j.Couleur, 1024, true, s, s.Rang); Vetir(s.M); }
                s.Etat = Etat.La; (_change, _moteur.MatieresChangees) = (true, true);
            });
            return;
        }
        if (Silhouettes.Couleur(s.Chemin, out var teinte, out var genre))
        {
            _prets.Enqueue(() => { (s.M.Teinte, s.M.Genre, s.M.Prete, s.M.Vive) = (teinte, genre == '~' ? Genre.Transparent : Genre.Opaque, true, genre == '!'); s.Etat = Etat.La; (_change, _moteur.MatieresChangees) = (true, true); });
            return;
        }
        if (s.Chemin != "") try { j = _matieres.Lire(s.Chemin); } catch (Exception e) { Serilog.Log.Debug(e, "Matiere illisible : {Chemin}", s.Chemin); }
        _prets.Enqueue(() =>
        {
            var m = s.M;
            m.Jeu = j;
            m.Genre = j?.Fond switch { "masque" => Genre.Decoupe, "decal" => Genre.Marque, "transparent" => Genre.Transparent, "rien" => Genre.Rien, _ => Genre.Opaque };
            m.Teinte = Teintes.De(s.Chemin);
            if (j is not null && m.Genre != Genre.Rien)
            {
                var taille = s.Chemin.Contains("LandscapeStreamingProxy") ? 1024 : s.Loin ? Math.Min(512, TailleTextures) : Utile(s.Rang, 0, Serre); s.Taille = taille;
                if (j.Couleur == "" && j.Opacite == "") { if (j.Teinte is { } t) m.Teinte = new(t[0], t[1], t[2]); m.Prete = true; }
                if (j.Couleur != "") s.Couleur = Image(j.Couleur, taille, j.Motif is null, s, s.Rang);
                if (j.Opacite != "" && (j.Opacite != j.Couleur || j.Canal != "a")) s.Opacite = Image(j.Opacite, taille, false, s, s.Rang);
                if (m.Genre == Genre.Decoupe && j.Opacite == "") m.Genre = Genre.Opaque;
                if (!s.Loin && j.Couches is { } l)
                {
                    if (l.Length > 0) s.Deux = Image(l[0].Couleur, taille, true, s, s.Rang + 5);
                    if (l.Length > 1) s.Trois = Image(l[1].Couleur, taille, true, s, s.Rang + 5);
                    if (j.Masque != "" && s.Opacite is null) s.Masque = Image(j.Masque, Math.Min(taille, 512), false, s, s.Rang + 5);
                }
                if (s.Couleur is not null || s.Opacite is not null) Vetir(m); // des textures deja la pour une autre matiere
            }
            s.Etat = Etat.La;
            (_change, _moteur.MatieresChangees) = (true, true);
        });
    }

    private readonly ConcurrentDictionary<int, bool> _sols = new(); // images du sol demandees, et si quelqu'un s'en occupe
    private void LireSol(int k)
    {
        if (!_sols.TryUpdate(k, true, false)) return;
        try { var (i, moyenne) = _textures.PourSol(Sol.Chemin(Sol.Images[k])); _prets.Enqueue(() => _moteur.PoserSol(k, i, moyenne)); }
        catch (Exception e) { Serilog.Log.Warning(e, "Image de sol illisible : {Nom}", Sol.Images[k]); }
    }

    private TextureSuivie Image(string chemin, int taille, bool enCouleur, MatiereSuivie s, float rang)
    {
        var t = _images.GetOrAdd((chemin, taille, enCouleur), k => new TextureSuivie { Chemin = chemin, Taille = taille, EnCouleur = enCouleur, Rang = rang });
        t.Rang = MathF.Min(t.Rang, rang);
        t.Pour.Add(s.M); // lu et ecrit par la fenetre seulement
        return t;
    }

    private void Imager(TextureSuivie t)
    {
        lock (t) { if (t.Etat != Etat.Rien) return; t.Etat = Etat.EnCours; }
        ImageBrute? i = null;
        try { i = _textures.PourCarte(t.Chemin, t.Taille, t.EnCouleur); } catch (Exception e) { Serilog.Log.Debug(e, "Texture illisible : {Chemin}", t.Chemin); }
        _prets.Enqueue(() =>
        {
            if (i is not null && (t.T = _moteur.Ranger(i)) is null)
            {
                // Plus de place sur la carte graphique : une image plus petite vaut mieux qu'une tache noire, et on retient la limite.
                BudgetTextures = Math.Min(BudgetTextures, _moteur.OctetsImages * 9 / 10); _budget = Math.Min(_budget, BudgetTextures);
                if (i.Niveaux.Length > 3) t.T = _moteur.Ranger(i with { Niveaux = i.Niveaux[2..] });
            }
            if (i is not null) { var (l, h, _) = i.Niveaux[0]; _poids[t.Chemin] = (i.Niveaux.Sum(n => n.D.Length) / 1.34f / l / h, Math.Max(l, h) < t.Taille ? Math.Max(l, h) : 4096); }
            t.Etat = t.T is null ? Etat.Rate : Etat.La;
            foreach (var m in t.Pour) Vetir(m);
        });
    }

    private void Vetir(MatiereNative m)
    {
        if (m.Jeu is not { } j || m.Suivi is not MatiereSuivie s) return;
        if (s.Couleur is { Etat: not (Etat.La or Etat.Rate) } || s.Opacite is { Etat: not (Etat.La or Etat.Rate) }) return;
        (m.Couleur, m.Opacite, m.Deux, m.Trois, m.Masque) = (s.Couleur?.T, s.Opacite?.T, s.Deux?.T, s.Trois?.T, s.Masque?.T); // les couches arrivent apres la premiere image
        // Sans son masque, une feuille serait un carre plein : mieux vaut ne pas la dessiner.
        if (m.Genre == Genre.Decoupe && (s.Opacite is { Etat: Etat.Rate } || s.Opacite is null && s.Couleur is { Etat: Etat.Rate })) m.Genre = Genre.Rien;
        m.AlphaDansCouleur = m.Couleur is not null && m.Genre != Genre.Opaque && m.Opacite is null && j.Opacite != "" && j.Canal == "a";
        if (j.Teinte is { } t) m.Teinte = new(t[0], t[1], t[2]); else if (m.Couleur is not null) m.Teinte = Vector3.One;
        m.Prete = true;
        (_change, _moteur.MatieresChangees) = (true, true);
    }

    // ---------------------------------------------------------------- ouvriers : niveaux

    private static readonly Regex Mur = new(@"^(Collision_(Box|Capsule|Sphere|Cylinder)|InvisibleWall|BlockingVolume)", RegexOptions.IgnoreCase);

    internal static Instance Placer(FTransform t) => new()
    {
        P = new(t.Translation.X / 100, t.Translation.Z / 100, t.Translation.Y / 100),
        Q = new(t.Rotation.X, t.Rotation.Z, t.Rotation.Y, -t.Rotation.W),
        E = new(t.Scale3D.X, t.Scale3D.Z, t.Scale3D.Y),
    };

    private sealed class EnCours // objets ranges par modele
    {
        public readonly Dictionary<(Modele, string, int, bool), int> Cles = []; public readonly List<float> Rayons = []; public readonly List<int> De = []; public readonly List<Instance> L = []; public readonly List<(string, int)> Noms = []; public Vector3 Bas = new(float.MaxValue), Haut = new(float.MinValue); }

    private static void Mettre(EnCours e, Modele m, string habits, int famille, bool bloque, Instance i, float rayon, string nom = "", int morceau = -1)
    {
        var cle = (m, habits, famille, bloque);
        if (!e.Cles.TryGetValue(cle, out var k)) { e.Cles[cle] = k = e.Cles.Count; e.Rayons.Add(0); }
        e.Rayons[k] = MathF.Max(e.Rayons[k], rayon);
        e.De.Add(k); e.L.Add(i); e.Noms.Add((nom, morceau));
        e.Bas = Vector3.Min(e.Bas, i.P); e.Haut = Vector3.Max(e.Haut, i.P);
    }
    private static Lot Finir(EnCours e, int x, int y, bool loin) => new()
    {
        X = x, Y = y, Loin = loin, Objets = [.. e.L], Noms = loin ? [] : [.. e.Noms], De = [.. e.De], Cles = [.. e.Cles.OrderBy(c => c.Value).Select(c => (c.Key.Item1, c.Key.Item2, c.Key.Item3, c.Key.Item4, e.Rayons[c.Value]))],
        Milieu = (e.Bas + e.Haut) / 2, Rayon = (e.Haut - e.Bas).Length() / 2,
    };

    private Modele Modele(string chemin) => _tous.GetOrAdd(Verser(chemin), c => new Modele(c));
    // Un modele importe porte la version de son fichier : une nouvelle version est un autre modele, et l'ancienne s'en va d'elle-meme.
    private readonly ConcurrentDictionary<string, string> _verses = new(StringComparer.OrdinalIgnoreCase);
    private string Verser(string chemin) => Perso.Est(chemin) ? _verses.GetOrAdd(chemin, _jeu.Perso.Verser) : chemin;
    public void OublierImportes() => _verses.Clear();
    public string Actualiser(string habits) => _jeu.Perso.Actualiser(habits);
    /// <summary>Combien de fois une matiere repete son image.</summary>
    public float FoisDe(string matiere) { try { return matiere == "" || matiere[0] == '~' ? 1 : _matieres.Lire(matiere) is { Monde: 0 } m ? m.Echelle : 1; } catch (Exception e) { Serilog.Log.Debug(e, "Matiere illisible : {Chemin}", matiere); return 1; } }

    private static int Famille(string nature) => nature switch { "vivants" => 6, "vegetation" => 1, "roches" => 2, "eau" => 3, "aides" => Invisible, _ => 0 };

    private void Preparer(NiveauVif n)
    {
        lock (n) { if (n.Etat != Etat.Rien) return; n.Etat = Etat.EnCours; }
        try
        {
            if (_jeu.Contenu(n.Fiche.Chemin) is not { } c) { n.Etat = Etat.La; return; }
            var pose = _rep.Placer(n.Fiche.Chemin).Pose;
            var cases = new Dictionary<(int, int), EnCours>();
            EnCours En(float x, float y) { var k = ((int) MathF.Floor(x / 5000), (int) MathF.Floor(y / 5000)); if (!cases.TryGetValue(k, out var e)) cases[k] = e = new EnCours(); return e; }
            var rangs = new Dictionary<string, int>(StringComparer.Ordinal); // meme numerotation que l'editeur : les morceaux d'un objet, dans l'ordre
            foreach (var (p, morceau) in c.Objets.Select(p => (p, false)).Concat(c.Morceaux.Select(p => (p, true))))
            {
                if (p.CheminMesh == "") continue;
                var rang = -1;
                if (morceau) { rang = rangs.GetValueOrDefault(p.Parent); rangs[p.Parent] = rang + 1; }
                var t = Niveau.Fois(p.Monde, pose);
                var (mx, my, r) = (t.Translation.X, t.Translation.Y, 1f);
                if (_jeu.Emprise(p.CheminMesh) is { } e) { var (m, d) = e.Dans(t); (mx, my, r) = (m.X, m.Y, MathF.Max(d.X, MathF.Max(d.Y, d.Z)) / 100); }
                var famille = Famille(Zone.Nature(p));
                if (famille == Invisible && !p.Bloque) continue;
                var modele = Modele(p.CheminMesh);
                // Un chemin n'existe pas au-dessus du sol : le jeu l'y imprime.
                if (Sol.EstChemin(p.CheminMesh) && p.Visible) (modele, famille) = (Unique("chemin", p.CheminMesh, t, () => Sol.Chemin(_jeu, n.Fiche.Chemin, p.CheminMesh, p.Monde), null), Courbes);
                Mettre(En(mx, my), modele, p.Habits, famille, p.Bloque, Placer(t), r, morceau ? p.Parent : p.Cle, rang);
            }
            foreach (var s in c.Terrains)
            {
                var (t, v) = (Niveau.Fois(s.Monde, pose), s);
                var m = Unique("sol2", s.Nom, t, () => Sol.Dalle(_jeu.Composant<ULandscapeComponent>(v.Niveau, v.Numero), t), t);
                var milieu = t.TransformPosition(new FVector(s.Cote / 2f, s.Cote / 2f, 0));
                Mettre(En(milieu.X, milieu.Y), m, "", Terrain, false, Placer(t), s.Cote * MathF.Abs(t.Scale3D.X) / 100);
            }
            foreach (var s in c.Courbes)
            {
                var (t, v) = (Niveau.Fois(s.Monde, pose), s);
                var m = Unique("courbe2", s.Nom, t, () => Sol.Courbe(_jeu, v, v.Monde), null);
                Mettre(En(t.Translation.X, t.Translation.Y), m, "", Courbes, false, Placer(t), 5);
            }
            foreach (var r in c.Reperes)
            {
                if (r.Genre != "zones" || r.Forme.Length == 0 || r.Forme[0] > 3 || r.Classe != "BlockingVolume" && !Mur.IsMatch(r.Cle[(r.Cle.IndexOf(':') + 1)..])) continue;
                var t = Niveau.Fois(r.Monde, pose);
                var i = Placer(t); var f = r.Forme; Modele m; float taille;
                if (f[0] == 1) { m = Volume("~boite"); i.P += Vector3.Transform(new Vector3(f[1], f[3], f[2]) / 100 * i.E, i.Q); i.E *= new Vector3(f[4], f[6], f[5]) / 100; taille = MathF.Max(f[4], MathF.Max(f[5], f[6])) / 100; }
                else if (f[0] == 2) { m = Volume("~boule"); i.E *= f[1] / 100; taille = f[1] / 100; }
                else { m = Volume(FormattableString.Invariant($"~capsule {f[1] / 100:0.###} {f[2] / 100:0.###}")); taille = f[2] / 100; }
                Mettre(En(t.Translation.X, t.Translation.Y), m, "", Invisible, true, i, taille, r.Cle, -2);
            }
            n.Lots = [.. cases.Select(k => Finir(k.Value, k.Key.Item1, k.Key.Item2, false))];
            foreach (var l in n.Lots) l.Niveau = n.Fiche.Chemin;
            foreach (var s in c.Terrains)
            {
                // Un champ sans un seul objet a tout de meme son sol : la copie lointaine doit s'y effacer aussi.
                var t = Niveau.Fois(s.Monde, pose); var (a, b) = (t.TransformPosition(new FVector(0, 0, 0)), t.TransformPosition(new FVector(s.Cote, s.Cote, 0))); var (x0, x1, y0, y1) = (MathF.Min(a.X, b.X) / 100, MathF.Max(a.X, b.X) / 100, MathF.Min(a.Y, b.Y) / 100, MathF.Max(a.Y, b.Y) / 100);
                var k = ((int) MathF.Floor((x0 + x1) / 100), (int) MathF.Floor((y0 + y1) / 100)); if (n.Lots.FirstOrDefault(l => (l.X, l.Y) == k) is not { } lot) continue;
                var l2 = new List<(int, int)>(lot.Sols); for (var x = (int) MathF.Floor(x0 / 50); x <= x1 / 50; x++) for (var y = (int) MathF.Floor(y0 / 50); y <= y1 / 50; y++) if (x * 50 + 25 >= x0 && x * 50 + 25 <= x1 && y * 50 + 25 >= y0 && y * 50 + 25 <= y1) l2.Add((x, y));
                lot.Sols = [.. l2];
            }
            n.Etat = Etat.La;
        }
        catch (Exception e) { n.Etat = Etat.Rate; Serilog.Log.Warning(e, "Niveau illisible : {Chemin}", n.Fiche.Chemin); }
    }

    /// <summary>Pour les essais : ce qui n'a pas pu etre lu, et l'etat des matieres.</summary>
    public string Bilan() => string.Join('\n', _tous.Values.Where(m => m.Rate).Select(m => "modele\t" + m.Chemin + "\t" + m.Distance).Concat(_suivies.Values.Where(s => s.M.Jeu?.Fond == "masque").Select(s => $"masque\t{s.M.Genre}\t{s.Chemin[(s.Chemin.LastIndexOf('/') + 1)..]}\t{s.M.Jeu!.Couleur[(s.M.Jeu.Couleur.LastIndexOf('/') + 1)..]} {s.Couleur?.Etat}\t{s.M.Jeu.Opacite[(s.M.Jeu.Opacite.LastIndexOf('/') + 1)..]} {s.Opacite?.Etat} canal {s.M.Jeu.Canal} seuil {s.M.Jeu.Seuil} alpha {s.M.AlphaDansCouleur} loin {s.Loin}"))
        .Concat(_suivies.Values.Where(s => s.Couleur?.Etat == Etat.Rate || s.Opacite?.Etat == Etat.Rate || s.M.Jeu is null).Select(s => $"matiere\t{s.Chemin}\t{s.M.Genre}\t{s.Couleur?.Chemin} {s.Couleur?.Etat}\t{s.Opacite?.Chemin} {s.Opacite?.Etat}\t{s.M.Jeu?.Canal} {s.M.Jeu?.Opacite}"))
        .Concat(_carres.Select(k => $"carre\t{k.Nom}\tmontre {k.Montre}\t{string.Join(" | ", new[] { k.Leger, k.Parure, k.Autre, k.Fin }.Select(l => l is null ? "-" : $"{l.Objets.Length} objets, {l.Cles.Count(c => c.M.Rate)} rates sur {l.Cles.Length}, pose {l.Pose}"))}"))
        .Concat(_carres.Where(k => k.Uni && k.Fin is not null).SelectMany(k => k.Fin!.Cles.Select((c, n) => $"ici\t{k.Nom}\t{c.M.Chemin[(c.M.Chemin.LastIndexOf('/') + 1)..]}\t{c.Rayon}\t{c.M.Boule}\tx{k.Fin.De.Count(d => d == n)} {k.Fin.Objets[k.Fin.De.ToList().IndexOf(n)].P} {k.Fin.Objets[k.Fin.De.ToList().IndexOf(n)].E}\t{string.Join(",", c.M.Niveaux.Select(v => v is null ? "-" : $"p{v.Page}:{v.NbIndices / 3}"))}\t{(c.M.Niveaux.FirstOrDefault(v => v is not null) is { } v2 ? string.Join(" ", v2.Parties.Select(p => $"{p.Matiere[(p.Matiere.LastIndexOf('.') + 1)..]}={Trouver(p.Matiere, true).M.Genre}/{Trouver(p.Matiere, true).Etat}")) : "")}\t{c.Habits}"))));

    // ---------------------------------------------------------------- identite des objets, pour les modifier

    /// <summary>Objets modifies ou ajoutes, a garder charges. Remplace en entier par la fenetre.</summary>
    public volatile (Modele M, Vector3 P, float Rayon, bool Bloque)[] Edites = [];
    private readonly Dictionary<string, HashSet<string>> _caches = new(StringComparer.OrdinalIgnoreCase); // niveau -> objets du jeu qu'on ne dessine plus a leur place
    private Lot[]? _ordre; private readonly Dictionary<string, NiveauVif> _parChemin = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>L'objet du jeu dessine a cette place du grand tampon. Null : un objet modifie, du sol, ou rien.</summary>
    public (string Cle, int Morceau, string Niveau)? Qui(uint place)
    {
        _ordre ??= [.. _niveaux.Where(n => n.Etat == Etat.La).SelectMany(n => n.Lots).Where(l => l.Pose).OrderBy(l => l.Debut)];
        var (a, b) = (0, _ordre.Length);
        while (a < b) { var m = (a + b) / 2; if (_ordre[m].Debut <= place) a = m + 1; else b = m; }
        if (a == 0 || place >= _ordre[a - 1].Debut + _ordre[a - 1].Objets.Length) return null;
        var l = _ordre[a - 1]; var nom = l.Noms[place - l.Debut];
        return nom.Cle == "" ? null : (nom.Cle, nom.Morceau, l.Niveau);
    }

    /// <summary>Retire un objet du jeu de sa place d'origine, ou l'y remet.</summary>
    public void Cacher(string cle, string niveau, bool cache)
    {
        if (!_caches.TryGetValue(niveau, out var s)) _caches[niveau] = s = new(StringComparer.Ordinal);
        if (!(cache ? s.Add(cle) : s.Remove(cle))) return;
        if (_parChemin.Count == 0) foreach (var n in _niveaux) _parChemin[n.Fiche.Chemin] = n;
        if (_parChemin.TryGetValue(niveau, out var v)) foreach (var (l, i) in v.Ou(cle)) if (l.Pose) _moteur.Cacher(l.Debut + i, l.Objets[i].Groupe, cache);
    }

    /// <summary>Place dans la scene d'un objet decrit comme dans les projets : X, Y, Z, rotation, taille.</summary>
    public static Instance Instancier(double[] t) => new()
    {
        P = new((float) (t[0] / 100), (float) (t[2] / 100), (float) (t[1] / 100)), Q = new((float) t[3], (float) t[5], (float) t[4], (float) -t[6]), E = new((float) t[7], (float) t[9], (float) t[8]),
    };

    public Modele Charger(string chemin) => Modele(chemin);
    public static int FamilleDe(string nature) => Famille(nature);
    public Groupe Grouper(string modele, string habits, int famille, bool bloque)
    {
        var cle = (Modele(modele), habits, famille, false, bloque);
        if (!_groupes.TryGetValue(cle, out var g)) _groupes[cle] = g = _moteur.NouveauGroupe(cle.Item1, habits, famille, false, bloque);
        return g;
    }
    private readonly ConcurrentDictionary<string, (Vector3 Bas, Vector3 Haut)?> _boites = new();
    /// <summary>La boite exacte d'un modele, dans son repere, en metres. Lit le modele s'il le faut. null s'il n'a pas de geometrie.</summary>
    public (Vector3 Bas, Vector3 Haut)? BoiteDe(string modele) => _boites.GetOrAdd(Verser(modele), c =>
    {
        if (c.StartsWith('~')) return Silhouettes.Boite(c);
        byte[] o; try { o = _modeles.Lire(c, 0); } catch (Exception e) { Serilog.Log.Debug(e, "Modele illisible : {Chemin}", c); return null; }
        using var j = System.Text.Json.JsonDocument.Parse(o.AsMemory(4, BitConverter.ToInt32(o))); if (!j.RootElement.TryGetProperty("boite", out var b) || b.ValueKind != System.Text.Json.JsonValueKind.Array) return null;
        Vector3 V(int i) => new(b[i][0].GetSingle(), b[i][1].GetSingle(), b[i][2].GetSingle()); return (V(0), V(1));
    });
    /// <summary>Matieres d'origine d'un modele, emplacement par emplacement.</summary>
    public List<(int I, string M)> MatieresDe(string modele) => [.. Lire(_modeles.Lire(modele, 0)).Parties.Where(p => p.Numero >= 0).GroupBy(p => p.Numero).Select(g => (g.Key, g.First().Matiere))];
    /// <summary>Tout ce que le jeu pose autour de la camera, tel qu'on le voit.</summary>
    public List<(string Cle, string Niveau)> Affiches()
    {
        var r = new List<(string, string)>(); var vus = new HashSet<string>(StringComparer.Ordinal);
        foreach (var n in _niveaux) foreach (var l in n.Lots) if (l.Pose) for (var i = 0; i < l.Noms.Length; i++) if (l.Noms[i].Morceau > -2 && l.Cles[l.De[i]].Famille != Invisible && !(_caches.TryGetValue(l.Niveau, out var c) && c.Contains(l.Noms[i].Cle)) && vus.Add(l.Noms[i].Cle)) r.Add((l.Noms[i].Cle, l.Niveau));
        return r;
    }
    public static Vector3 Lineaire(Vector3 c) { static float L(float v) => v <= .04045f ? v / 12.92f : MathF.Pow((v + .055f) / 1.055f, 2.4f); return new(L(c.X), L(c.Y), L(c.Z)); }

    /// <summary>Volume d'un modele, en metres, dans les axes de la scene.</summary>
    public (Vector3 Centre, Vector3 Demi)? Volume(string modele, Instance i, bool exact = false)
    {
        Vector3 c, d;
        if (exact) { if (BoiteDe(modele) is not { } b) return null; (c, d) = ((b.Bas + b.Haut) / 2, (b.Haut - b.Bas) / 2); }
        else if (modele.StartsWith('~')) { var (bas, haut) = Silhouettes.Boite(modele); (c, d) = ((bas + haut) / 2, (haut - bas) / 2); }
        else if (_jeu.Emprise(modele) is { } e) (c, d) = (new Vector3(e.Centre.X, e.Centre.Z, e.Centre.Y) / 100, new Vector3(e.Demi.X, e.Demi.Z, e.Demi.Y) / 100);
        else return null;
        var m = Matrix4x4.CreateScale(i.E) * Matrix4x4.CreateFromQuaternion(i.Q);
        static Vector3 A(float x, float y, float z) => Vector3.Abs(new(x, y, z));
        return (Vector3.Transform(c, m) + i.P, A(m.M11, m.M12, m.M13) * d.X + A(m.M21, m.M22, m.M23) * d.Y + A(m.M31, m.M32, m.M33) * d.Z);
    }

    /// <summary>Ou poser la camera pour voir un endroit : au-dessus du decor, ou a hauteur d'homme a l'interieur.</summary>
    public (Vector3 P, float Lacet, float Tangage) Arriver(float x, float y, string? chemin, bool dedans)
    {
        var c = ((int) MathF.Floor(x / 50), (int) MathF.Floor(y / 50));
        // Chaque objet : son milieu et sa demi-taille, en metres.
        List<(Vector3 P, Vector3 D)> Objets(IEnumerable<string> l, float rayon) => [.. l.AsParallel().SelectMany(n =>
        {
            if (_jeu.Contenu(n) is not { } k) return [];
            var pose = _rep.Placer(n).Pose;
            return k.Objets.Where(o => o.CheminMesh != "" && o.Visible).Select(o => (T: Niveau.Fois(o.Monde, pose), o.CheminMesh))
                .Select(o => _jeu.Emprise(o.CheminMesh)?.Dans(o.T) is { } b ? (new Vector3(b.Milieu.X, b.Milieu.Z, b.Milieu.Y) / 100, new Vector3(b.Demi.X, b.Demi.Z, b.Demi.Y) / 100) : (new Vector3(o.T.Translation.X, o.T.Translation.Z, o.T.Translation.Y) / 100, Vector3.Zero))
                .Where(o => MathF.Abs(o.Item1.X - x) < rayon && MathF.Abs(o.Item1.Z - y) < rayon).ToArray();
        })];
        List<Vector3> Points(IEnumerable<string> l, float rayon) => [.. Objets(l, rayon).Select(o => o.P)];
        var l = chemin is not null ? Points([chemin], dedans ? 1e6f : 60) : [];
        if (l.Count < 5) l = Points(_niveaux.Where(n => n.Cases.Contains(c)).Select(n => n.Fiche.Chemin), 60);
        if (l.Count == 0) return (new(x, Oeil.Y, y), 0, -.3f);
        float Rang(Func<Vector3, float> f, float k) => l.Select(f).Order().ElementAt((int) ((l.Count - 1) * k));
        if (!dedans)
        {
            // Du dehors : parmi plusieurs points de vue, le plus degage entre la camera et le but.
            var but = new Vector3(x, Rang(p => p.Y, .5f) + 2, y);
            var gene = Objets(_niveaux.Where(n => n.Cases.Any(k => Math.Abs(k.X - c.Item1) <= 1 && Math.Abs(k.Y - c.Item2) <= 1)).Select(n => n.Fiche.Chemin), 75).Where(o => o.D.X + o.D.Z > 1).ToList();
            var (mieux, note) = (but + new Vector3(-28, 20, -28), float.MaxValue);
            foreach (var (loin, haut) in new[] { (40f, 20f), (45f, 40f), (35f, 60f) })
                for (var k = 0; k < 8; k++)
                {
                    var o2 = but + new Vector3(MathF.Cos((k + 4.5f) * MathF.PI / 4) * loin, haut, MathF.Sin((k + 4.5f) * MathF.PI / 4) * loin);
                    var n = haut * .3f + k * .01f;
                    foreach (var g in gene)
                        for (var q = 0; q < 6; q++) { var v2 = Vector3.Abs(Vector3.Lerp(o2, but, q * .15f) - g.P) - g.D; if (v2.X < 1 && v2.Y < 1 && v2.Z < 1) n += q == 0 ? 20 : 4; }
                    if (n < note) (mieux, note) = (o2, n);
                }
            var vers = but - mieux;
            return (mieux, MathF.Atan2(-vers.X, -vers.Z), MathF.Atan2(vers.Y, MathF.Sqrt(vers.X * vers.X + vers.Z * vers.Z)));
        }
        // Dedans : a l'endroit le plus degage pres du mobilier, tourne vers le centre de la piece.
        var tas = l.GroupBy(p => ((int) MathF.Floor(p.X / 12), (int) MathF.Floor(p.Z / 12), (int) MathF.Floor(p.Y / 5))).MaxBy(g => g.Count())!;
        var centre = new Vector3(tas.Average(p => p.X), tas.Select(p => p.Y).Order().ElementAt(tas.Count() / 4) + 1.7f, tas.Average(p => p.Z));
        var autour = _niveaux.Where(n => n.Cases.Any(k => Math.Abs((k.X + .5f) * 50 - centre.X) < 75 && Math.Abs((k.Y + .5f) * 50 - centre.Z) < 75)).Select(n => n.Fiche.Chemin).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (chemin is not null) autour.Add(chemin);
        (x, y) = (centre.X, centre.Z);
        var boites = Objets(autour, 40).Where(o => o.D != Vector3.Zero && MathF.Max(o.D.X, o.D.Z) < 15).ToList();
        float Libre(Vector3 p) { var d = 3f; foreach (var m in boites) { if (MathF.Abs(m.P.Y - p.Y) > m.D.Y + 3) continue; d = MathF.Min(d, Vector3.Max(Vector3.Abs(p - m.P) - m.D, Vector3.Zero).Length()); if (d == 0) break; } return d; }
        // La vue la plus longue sans rien toucher, dans seize directions.
        (float Loin, float Lacet) Regard(Vector3 p)
        {
            var (loin, angle) = (0f, 0f);
            for (var k = 0; k < 16; k++)
            {
                var (a, q) = (k * MathF.Tau / 16, 1f); var d = new Vector3(-MathF.Sin(a), -.04f, -MathF.Cos(a));
                while (q < 30 && !boites.Any(m => { var e = Vector3.Abs(p + d * q - m.P) - m.D; return e.X < .2f && e.Y < .2f && e.Z < .2f; })) q += .7f;
                if (q > loin) (loin, angle) = (q, a);
            }
            return (loin, angle);
        }
        var essais = new List<(Vector3 P, float N)>();
        for (var i = -7; i <= 7; i++) for (var j = -7; j <= 7; j++) { var p = centre + new Vector3(i, 0, j); essais.Add((p, MathF.Min(Libre(p), 1.5f) * 3 - (p - centre).Length() * .25f)); }
        var (place, lacet, note2) = (centre, 0f, float.MinValue);
        foreach (var (p, n) in essais.OrderByDescending(e => e.N).Take(30)) { var (loin, angle) = Regard(p); if (n + MathF.Min(loin, 18) * .25f is var t && t > note2) (place, lacet, note2) = (p, angle, t); }
        return (place, lacet, -.04f);
    }

    private Modele Unique(string nature, string nom, FTransform t, Func<Forme> creer, FTransform? sol)
    {
        // Meme identifiant que la version web : ce qui a deja ete converti sert aux deux.
        var id = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{nature}|{nom}|{t}")))[..16];
        _uniques.TryAdd(id, () =>
        {
            var m = Lire(_modeles.Unique(id, creer));
            if (sol is { } pose) Peindre(m, pose);
            return m;
        });
        return Modele(id);
    }

    private Modele Volume(string nom) => _tous.GetOrAdd(nom, n =>
    {
        var m = new Modele(n);
        if (n == "~boite") m.Boule = new(0, 0, 0, MathF.Sqrt(3)); else if (n == "~boule") m.Boule = new(0, 0, 0, 1); else m.Boule = new(0, 0, 0, float.Parse(n.Split(' ')[2], System.Globalization.CultureInfo.InvariantCulture));
        return m;
    });

    private Maillage Collision(string chemin)
    {
        if (!chemin.StartsWith('~'))
        {
            if (_uniques.ContainsKey(chemin)) return new Maillage();
            return Lire(_modeles.Collision(chemin));
        }
        var (r, h) = (1f, 1f);
        if (chemin.StartsWith("~capsule")) { var l = chemin.Split(' '); (r, h) = (float.Parse(l[1], System.Globalization.CultureInfo.InvariantCulture), float.Parse(l[2], System.Globalization.CultureInfo.InvariantCulture)); }
        var (s, ind) = (new List<Sommet>(), new List<uint>());
        void Point(Vector3 p, Vector3 n) => s.Add(new Sommet { X = p.X, Y = p.Y, Z = p.Z, Normale = (uint) (byte) (sbyte) (n.X * 127) | (uint) (byte) (sbyte) (n.Y * 127) << 8 | (uint) (byte) (sbyte) (n.Z * 127) << 16 });
        if (chemin == "~boite")
            foreach (var n in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ })
            {
                var a = n.X != 0 ? Vector3.UnitY : Vector3.UnitX; var b = Vector3.Cross(n, a); var d = (uint) s.Count;
                Point(n - a - b, n); Point(n + a - b, n); Point(n + a + b, n); Point(n - a + b, n); ind.AddRange([d, d + 1, d + 2, d, d + 2, d + 3]);
            }
        else
        {
            const int tours = 18, etages = 12;
            for (var e = 0; e <= etages; e++) for (var k = 0; k <= tours; k++)
            {
                var (a, b) = (e * MathF.PI / etages - MathF.PI / 2, k * MathF.Tau / tours); var n = new Vector3(MathF.Cos(a) * MathF.Cos(b), MathF.Sin(a), MathF.Cos(a) * MathF.Sin(b));
                Point(n * r + new Vector3(0, MathF.Sign(n.Y) * MathF.Max(0, h - r) * (e == etages / 2 ? 0 : 1), 0), n);
            }
            for (uint e = 0; e < etages; e++) for (uint k = 0; k < tours; k++) { var d = e * (tours + 1) + k; ind.AddRange([d, d + 1, d + tours + 1, d + 1, d + tours + 2, d + tours + 1]); }
        }
        return new Maillage { Sommets = [.. s], Indices = [.. ind], Parties = [new Partie(0, ind.Count, "mur", 0)], Bas = -Vector3.One, Haut = Vector3.One };
    }

    /// <summary>Lit un modele au format garde en cache, commun aux deux versions.</summary>
    public static Maillage Lire(byte[] o)
    {
        var tete = BitConverter.ToInt32(o);
        using var j = JsonDocument.Parse(o.AsMemory(4, tete));
        var r = j.RootElement;
        var (n, ni) = (r.GetProperty("sommets").GetInt32(), r.GetProperty("indices").GetInt32());
        var m = new Maillage { Detail = r.GetProperty("d").GetInt32(), Details = r.GetProperty("dn").GetInt32() };
        if (n == 0 || ni == 0) return m;
        var genre = r.TryGetProperty("infos", out var infos) && infos.ValueKind == JsonValueKind.Object && infos.TryGetProperty("genre", out var g) ? g.GetString() ?? "" : null;
        m.Parties = [.. r.GetProperty("sections").EnumerateArray().Select(s => new Partie(s.GetProperty("d").GetInt32(), s.GetProperty("n").GetInt32(), genre ?? s.GetProperty("m").GetString() ?? "", s.GetProperty("i").GetInt32()))];
        var b = r.GetProperty("boite");
        Vector3 V(JsonElement e) => new(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle());
        (m.Bas, m.Haut) = (V(b[0]), V(b[1]));
        var d = 4 + tete; var uv = r.GetProperty("uv").GetBoolean();
        var p = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(o.AsSpan(d, n * 12));
        var normales = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(o.AsSpan(d + n * 12, n * 4));
        var u = uv ? System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(o.AsSpan(d + n * 16, n * 8)) : default;
        m.Sommets = new Sommet[n];
        for (var i = 0; i < n; i++) m.Sommets[i] = new Sommet { X = p[i * 3], Y = p[i * 3 + 1], Z = p[i * 3 + 2], Normale = normales[i], U = uv ? u[i * 2] : 0, V = uv ? u[i * 2 + 1] : 0 };
        var q = d + n * (uv ? 24 : 16); m.Peint = r.TryGetProperty("peints", out var pe) && pe.GetBoolean();
        if (m.Peint) { var c = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(o.AsSpan(q, n * 4)); for (var i = 0; i < n; i++) m.Sommets[i].Peinture = c[i]; q += n * 4; }
        else for (var i = 0; i < n; i++) m.Sommets[i].Peinture = uint.MaxValue;
        m.Indices = new uint[ni];
        if (r.GetProperty("petits").GetBoolean()) { var s = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(o.AsSpan(q, ni * 2)); for (var i = 0; i < ni; i++) m.Indices[i] = s[i]; }
        else System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(o.AsSpan(q, ni * 4)).CopyTo(m.Indices);
        return m;
    }

    // ---------------------------------------------------------------- carte lointaine

    private sealed record Lointain(string Nom, int Finesse, float X0, float Y0, float X1, float Y1, EnCours Sol, EnCours Reste, string CheminSol, FTransform PoseSol);

    private void LireCarres()
    {
        var lus = new ConcurrentBag<Lointain>();
        var tous = _rep.Lointains().ToList();
        CarresTotal = tous.Count;
        Parallel.ForEach(tous, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 2), CancellationToken = _fin.Token }, x =>
        {
            var (f, finesse, pose) = x;
            try
            {
                if (_jeu.Contenu(f.Chemin) is not { } c) return;
                var (sol, reste) = (new EnCours(), new EnCours());
                var (x0, y0, x1, y1) = (float.MaxValue, float.MaxValue, float.MinValue, float.MinValue); var (chemin, poseSol) = ("", FTransform.Identity);
                foreach (var p in c.Objets.Concat(c.Morceaux))
                {
                    if (p.CheminMesh == "" || !p.Visible) continue;
                    var t = Niveau.Fois(p.Monde, pose);
                    var terrain = p.CheminMesh.Contains("LandscapeStreamingProxy");
                    // Modele absent : on le garde, pour savoir que cette copie est incomplete et preferer l'autre.
                    if (_jeu.Emprise(p.CheminMesh)?.Dans(t) is not { } b) { Mettre(terrain ? sol : reste, Modele(p.CheminMesh), p.Habits, 0, false, Placer(t), 1); continue; }
                    (x0, y0, x1, y1) = (MathF.Min(x0, b.Milieu.X - b.Demi.X), MathF.Min(y0, b.Milieu.Y - b.Demi.Y), MathF.Max(x1, b.Milieu.X + b.Demi.X), MathF.Max(y1, b.Milieu.Y + b.Demi.Y));
                    if (terrain) (chemin, poseSol) = (p.CheminMesh, t);
                    Mettre(terrain ? sol : reste, Modele(p.CheminMesh), p.Habits, 0, false, Placer(t), MathF.Max(b.Demi.X, MathF.Max(b.Demi.Y, b.Demi.Z)) / 100);
                }
                if (x1 > x0) lus.Add(new Lointain(Repertoire.NomCourt(f.Chemin), finesse, x0, y0, x1, y1, sol, reste, chemin, poseSol));
            }
            catch (Exception e) { Serilog.Log.Warning(e, "Niveau illisible : {Chemin}", f.Chemin); }
            finally { CarresFaits = Interlocked.Increment(ref _carresFaits); }
        });
        // Chaque grand carre du monde, et chaque version unie du chateau et du village, recoit les versions fines qui tombent chez lui.
        var ordonnes = lus.OrderBy(l => l.Nom, StringComparer.Ordinal).ToList();
        bool Dalle(Lointain l) => l.Finesse == 2 && Regex.IsMatch(l.Nom, "^[A-Z]{2}_[A-Z]{2}_LOD2$|_Unified$", RegexOptions.IgnoreCase);
        var carres = ordonnes.Where(Dalle).Select(l => new Carre
        {
            Nom = l.Nom, Uni = l.Nom.EndsWith("_Unified", StringComparison.OrdinalIgnoreCase), X0 = l.X0, Y0 = l.Y0, X1 = l.X1, Y1 = l.Y1, Sol = l.CheminSol, PoseSol = l.PoseSol,
            Leger = Lot2(l.Sol), Parure = Lot2(l.Reste),
        }).ToList();
        foreach (var l in ordonnes.Where(l => !Dalle(l)))
        {
            var bati = Regex.IsMatch(l.Nom, "_EXT_LOD1$|^SUB_|^LOC_", RegexOptions.IgnoreCase); var (x, y) = ((l.X0 + l.X1) / 2, (l.Y0 + l.Y1) / 2);
            var k = carres.Where(k => k.Uni == bati).MinBy(k => MathF.Sqrt(MathF.Pow(x - (k.X0 + k.X1) / 2, 2) + MathF.Pow(y - (k.Y0 + k.Y1) / 2, 2)) - (x >= k.X0 && x <= k.X1 && y >= k.Y0 && y <= k.Y1 ? 1e7f : 0));
            if (k is null) continue;
            if (l.Finesse == 1) { Fondre(k.Fins, l.Sol); Fondre(k.Fins, l.Reste); if (l.CheminSol != "") (k.Sol, k.PoseSol) = (l.CheminSol, l.PoseSol); }
            else { Fondre(k.Plus, l.Sol); Fondre(k.Plus, l.Reste); }
        }
        foreach (var k in carres) { var v = k; k.Fin = Lot2(k.Fins); k.Autre = Lot2(k.Plus); k.Peinture = new Lazy<Peinture?>(() => LirePeinture(v)); }
        _carres = carres;
        _carresLus = true;

        static Lot? Lot2(EnCours e) => e.L.Count == 0 ? null : Finir(e, 0, 0, true);
        static void Fondre(EnCours vers, EnCours de)
        {
            var cles = de.Cles.OrderBy(c => c.Value).Select(c => c.Key).ToList();
            for (var i = 0; i < de.L.Count; i++) { var c = cles[de.De[i]]; Mettre(vers, c.Item1, c.Item2, c.Item3, c.Item4, de.L[i], de.Rayons[de.De[i]]); }
        }
    }
    private int _carresFaits;

    private void Carres(Vector3 oeil, Action<Lot, float> toucher)
    {
        foreach (var k in _carres)
        {
            var (dx, dy) = (MathF.Max(0, MathF.Max(k.X0 / 100 - oeil.X, oeil.X - k.X1 / 100)), MathF.Max(0, MathF.Max(k.Y0 / 100 - oeil.Z, oeil.Z - k.Y1 / 100)));
            var d = MathF.Sqrt(dx * dx + dy * dy);
            var fin = k.Fin is not null && d < (k.Montre == 1 ? 820 : 700);
            foreach (var l in new[] { k.Leger, k.Parure, k.Autre }) if (l is not null) { if (!l.Pose && !l.EnRoute) { l.EnRoute = true; _aPoser.Enqueue(l); } toucher(l, d + 300); } // le vrai decor passe avant
            if (k.Fin is { } f)
            {
                if (fin && !f.Pose && !f.EnRoute) { f.EnRoute = true; _aPoser.Enqueue(f); }
                if (f.Pose && !f.EnRoute && d > 1500) { f.EnRoute = true; _aRetirer.Enqueue(f); }
                else if (fin || f.Pose) toucher(f, d + 300);
            }
            // On ne change de copie qu'une fois la nouvelle entiere : jamais de trou.
            var montre = fin && Pret(k.Fin) ? 1 : 2;
            var (leger, parure, autre) = (Pose(k.Leger), Pose(k.Parure), Pose(k.Autre));
            var etat = montre | (leger ? 4 : 0) | (parure ? 8 : 0) | (autre ? 16 : 0);
            if (etat == k.Etat) continue;
            (k.Etat, k.Montre) = (etat, montre);
            _prets.Enqueue(() =>
            {
                void V(Lot? l, bool on) { if (l is { Pose: true }) _moteur.Montrer(l.Numero, on, true); }
                // Les rochers et les bois n'existent que dans la copie legere : on les garde avec la fine. Le chateau et le village, eux, sont refaits en entier.
                V(k.Leger, montre == 2); V(k.Parure, montre == 2 || !k.Uni); V(k.Autre, montre == 2); V(k.Fin, montre == 1);
            });
        }
        static bool Pose(Lot? l) => l is { Pose: true, EnRoute: false };
        static bool Pret(Lot? l) => Pose(l) && l!.Cles.All(c => c.M.Rate || (c.M.Niveaux[0] ?? c.M.Niveaux[1] ?? c.M.Niveaux[2]) is not null) && l.Cles.Count(c => c.M.Rate) * 5 <= l.Cles.Length && !l.Cles.Any(c => c.M.Rate && c.M.Chemin.Contains("LandscapeStreamingProxy"));
    }

    /// <summary>Le sol detaille n'a pas d'image. Celui des copies lointaines en a une, peinte pour lui, posee a plat vue de dessus : on retrouve comment.</summary>
    private Peinture? LirePeinture(Carre k)
    {
        if (k.Sol == "") return null;
        try
        {
            var m = Lire(_modeles.Lire(k.Sol, 2)); var e = Placer(k.PoseSol);
            if (m.Parties.Length == 0 || _matieres.Lire(m.Parties[0].Matiere).Couleur == "") return null;
            var n = m.Sommets.Length; double mx = 0, my = 0, mu = 0, mv = 0;
            var p = m.Sommets.Select(s => { var w = Vector3.Transform(new Vector3(s.X, s.Y, s.Z) * e.E, e.Q) + e.P; return (X: (double) w.X, Y: (double) w.Z, U: (double) s.U, V: (double) s.V); }).ToArray();
            foreach (var s in p) { mx += s.X / n; my += s.Y / n; mu += s.U / n; mv += s.V / n; }
            double xx = 0, yy = 0, xy = 0, xu = 0, yu = 0, xv = 0, yv = 0;
            foreach (var s in p) { var (a, b, u, v) = (s.X - mx, s.Y - my, s.U - mu, s.V - mv); xx += a * a; yy += b * b; xy += a * b; xu += a * u; yu += b * u; xv += a * v; yv += b * v; }
            var det = xx * yy - xy * xy; if (det == 0) return null;
            double[] Droite(double q, double r, double c) { var (a, b) = ((q * yy - r * xy) / det, (r * xx - q * xy) / det); return [a, b, c - a * mx - b * my]; }
            var (du, dv) = (Droite(xu, yu, mu), Droite(xv, yv, mv));
            return p.Max(s => Math.Max(Math.Abs(du[0] * s.X + du[1] * s.Y + du[2] - s.U), Math.Abs(dv[0] * s.X + dv[1] * s.Y + dv[2] - s.V))) > .05 ? null : new Peinture(m.Parties[0].Matiere, du, dv);
        }
        catch (Exception e) { Serilog.Log.Debug(e, "Sol peint : {Nom}", k.Nom); return null; }
    }

    private void Peindre(Maillage m, FTransform pose)
    {
        for (var i = 0; i < 100 && !_carresLus; i++) Thread.Sleep(50); // les premiers sols attendent le plan du monde
        var c = (m.Bas + m.Haut) / 2; var e = Placer(pose); var w = Vector3.Transform(c * e.E, e.Q) + e.P;
        var k = _carres.FirstOrDefault(k => k.Sol != "" && w.X * 100 >= k.X0 && w.X * 100 <= k.X1 && w.Z * 100 >= k.Y0 && w.Z * 100 <= k.Y1);
        if (k?.Peinture.Value is not { } p) return;
        if (m.Parties.All(x => !x.Matiere.StartsWith(Sol.Prefixe, StringComparison.Ordinal))) return;
        for (var i = 0; i < m.Sommets.Length; i++)
        {
            ref var s = ref m.Sommets[i];
            var v = Vector3.Transform(new Vector3(s.X, s.Y, s.Z) * e.E, e.Q) + e.P;
            (s.U, s.V) = ((float) (p.U[0] * v.X + p.U[1] * v.Z + p.U[2]), (float) (p.V[0] * v.X + p.V[1] * v.Z + p.V[2]));
        }
        m.Parties = [.. m.Parties.Select(x => x with { Matiere = x.Matiere + "|" + p.Matiere })];
    }

    public void Dispose() { _fin.Cancel(); foreach (var t in _fils) t.Join(500); }
}

/// <summary>Couleur plausible d'une matiere sans image, d'apres son nom.</summary>
public static class Teintes
{
    private static readonly (Regex Motif, int Couleur)[] Connues = [.. new (string, int)[]
    {
        ("^(?!.*(stone|cobble|floor|rock|brick|wall_|ground|dirt|mud|blend|flake|wood|moss)).*(river|lake|ocean|waterfall|_water|water_)", 0x456470),
        ("leaf|leaves|foliage|ivy|grass|moss|bush|fern|tree|hedge|plant|pine", 0x7d9457), ("bark|branch|trunk|wood|plank|beam|timber|door|crate|barrel", 0x9b7a55), ("roof|slate|shingle|tile", 0x66737f),
        ("glass|window|water|ice", 0x8fb4bd), ("metal|iron|brass|gold|copper|steel", 0x7c7a74), ("cloth|fabric|banner|curtain|carpet|rug", 0x9c5f57), ("snow", 0xe9eef0), ("dirt|mud|ground|sand|soil|terrain", 0x9a8a6c),
        ("stone|rock|brick|cliff|cobble|plaster|wall", 0xb3ab9c),
    }.Select(x => (new Regex(x.Item1, RegexOptions.IgnoreCase | RegexOptions.Compiled), x.Item2))];

    public static Vector3 De(string chemin)
    {
        var nom = chemin[(chemin.LastIndexOf('.') + 1)..];
        foreach (var (motif, c) in Connues) if (motif.IsMatch(nom)) return Lineaire(c);
        return Lineaire(0xb3aa99);
    }

    public static Vector3 Lineaire(int c)
    {
        static float L(int v) { var x = (v & 255) / 255f; return x <= .04045f ? x / 12.92f : MathF.Pow((x + .055f) / 1.055f, 2.4f); }
        return new(L(c >> 16), L(c >> 8), L(c));
    }
}
