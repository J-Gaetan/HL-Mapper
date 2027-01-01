using System.Collections.Concurrent;
using System.Text.Json;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Engine;
using CUE4Parse.UE4.Objects.Core.Math;
using CUE4Parse.UE4.Objects.Engine;
using CUE4Parse.UE4.Objects.UObject;

namespace HLExtracteur;

public sealed class Pose // position d'un sous-niveau dans son parent
{
    public string Niveau { get; set; } = "";
    public float[] T { get; set; } = [0, 0, 0];
    public float[] Q { get; set; } = [0, 0, 0, 1];
    public float[] E { get; set; } = [1, 1, 1];
    public bool Dedans { get; set; } // montre par le jeu seulement a qui s'y trouve

    public static Pose De(string niveau, FTransform t, bool dedans = false) => new()
    {
        Niveau = niveau,
        Dedans = dedans,
        T = [t.Translation.X, t.Translation.Y, t.Translation.Z],
        Q = [t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W],
        E = [t.Scale3D.X, t.Scale3D.Y, t.Scale3D.Z],
    };

    public FTransform Vers() => new(new FQuat(Q[0], Q[1], Q[2], Q[3]), new FVector(T[0], T[1], T[2]), new FVector(E[0], E[1], E[2]));
}

public sealed class Fiche // un niveau du jeu
{
    public string Chemin { get; set; } = "";
    public int Objets { get; set; }
    public int Morceaux { get; set; }
    public int Terrains { get; set; }
    public bool Rocheux { get; set; } // une grotte : beaucoup de rochers, et presque que cela
    public string? Erreur { get; set; }
    public List<int[]> Cases { get; set; } = []; // cases de 50 m occupees, dans le repere du niveau
    public List<Pose> SousNiveaux { get; set; } = [];
}

/// <summary>Inventaire de tous les niveaux, construit une fois puis garde sur disque.</summary>
public sealed class Repertoire
{
    public const float Case = 5000;
    public string Signature { get; set; } = "";
    public Dictionary<string, Fiche> Niveaux { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    private static string Fichier(Reglages r) => Path.Combine(r.Sortie, "index.json");

    public static bool Existe(Reglages r) => File.Exists(Fichier(r));

    public static Repertoire Lire(Reglages r, Jeu jeu)
    {
        if (!File.Exists(Fichier(r))) throw new Probleme("Le repertoire des niveaux n'existe pas encore. Lance d'abord : index");
        var lu = Charger(r);
        if (lu.Signature != jeu.SignatureNiveaux) throw new Probleme("Le jeu a change depuis le dernier index. Relance : index");
        return lu;
    }

    private static Repertoire Charger(Reglages r)
    {
        var lu = JsonSerializer.Deserialize<Repertoire>(File.ReadAllText(Fichier(r))) ?? new Repertoire();
        lu.Niveaux = new Dictionary<string, Fiche>(lu.Niveaux, StringComparer.OrdinalIgnoreCase);
        return lu;
    }

    public static Repertoire Construire(Reglages r, Jeu jeu, Action<int, int>? suivi = null)
    {
        Directory.CreateDirectory(r.Sortie);
        var rep = new Repertoire { Signature = jeu.SignatureNiveaux };
        try { if (File.Exists(Fichier(r)) && Charger(r) is { } avant && avant.Signature == jeu.SignatureNiveaux) rep = avant; }
        catch (JsonException) { /* index interrompu en pleine ecriture : on repart de zero */ }
        var restants = jeu.Niveaux().Where(f => !rep.Niveaux.ContainsKey(f.PathWithoutExtension)).ToList();
        Console.WriteLine($"{rep.Niveaux.Count} niveaux deja lus, {restants.Count} a lire. Ctrl+C arrete sans rien perdre.");
        var faits = 0;
        var chrono = System.Diagnostics.Stopwatch.StartNew();
        foreach (var lot in restants.Chunk(200))
        {
            var fiches = new ConcurrentBag<Fiche>();
            Parallel.ForEach(lot, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) },
                f => fiches.Add(Examiner(jeu, f.PathWithoutExtension)));
            foreach (var f in fiches) rep.Niveaux[f.Chemin] = f;
            rep.Ecrire(r);
            faits += lot.Length;
            suivi?.Invoke(faits, restants.Count);
            var reste = TimeSpan.FromSeconds(chrono.Elapsed.TotalSeconds / faits * (restants.Count - faits));
            Console.WriteLine($"  {faits}/{restants.Count}, encore environ {reste:hh\\:mm\\:ss}");
        }
        rep.Ecrire(r);
        return rep;
    }

    private void Ecrire(Reglages r)
    {
        var temp = Fichier(r) + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this));
        File.Move(temp, Fichier(r), true);
    }

    private static Fiche Examiner(Jeu jeu, string chemin)
    {
        var fiche = new Fiche { Chemin = chemin };
        try
        {
            var paquet = jeu.Ouvrir(chemin);
            var monde = Niveau.Monde(paquet) ?? throw new Probleme("aucun monde dans ce fichier");
            fiche.SousNiveaux = Sous(monde, jeu);
            if (monde.PersistentLevel.Load() is ULevel niveau)
            {
                var c = Niveau.Lire(paquet, niveau, NomCourt(chemin), chemin);
                jeu.CoffreNiveaux.Ecrire(chemin, Contenus.Ecrire(c));
                fiche.SousNiveaux.AddRange(c.Appels.Select(a => Pose.De(Reel(jeu, a.Niveau), a.Pose, a.Dedans)));
                fiche.Objets = c.Objets.Count;
                fiche.Morceaux = c.Morceaux.Count;
                fiche.Terrains = c.Terrains.Count;
                var roches = c.Objets.Count(o => Zone.Nature(o) == "roches");
                fiche.Rocheux = roches >= 200 && roches * 4 >= c.Objets.Count;
                fiche.Cases = c.Objets.Where(o => o.CheminMesh != "").Concat(c.Morceaux).SelectMany(o => Couvrir(jeu, o))
                    .Concat(c.Terrains.Select(t => Case50(t.Monde.Translation.X, t.Monde.Translation.Y)))
                    .Distinct().Select(p => new[] { p.X, p.Y }).ToList();
            }
        }
        catch (Exception e)
        {
            fiche.Erreur = e.Message;
            Serilog.Log.Warning(e, "Niveau illisible : {Chemin}", chemin);
        }
        return fiche;
    }

    private static (int X, int Y) Case50(float x, float y) => ((int) MathF.Floor(x / Case), (int) MathF.Floor(y / Case));

    /// <summary>Cases ou se trouve vraiment un objet : celle de son point d'ancrage pour un petit, toutes celles qu'il occupe pour un grand.</summary>
    private static IEnumerable<(int X, int Y)> Couvrir(Jeu jeu, Piece p)
    {
        var t = p.Monde;
        if (jeu.Emprise(p.CheminMesh) is not { } e) return [Case50(t.Translation.X, t.Translation.Y)];
        var (m, d) = e.Dans(t);
        if (MathF.Max(d.X, d.Y) > Emprise.Limite) return [Case50(t.Translation.X, t.Translation.Y)];
        if (MathF.Max(d.X, d.Y) < Case / 2) return [Case50(m.X, m.Y)];
        var ((x0, y0), (x1, y1)) = (Case50(m.X - d.X, m.Y - d.Y), Case50(m.X + d.X, m.Y + d.Y));
        return Enumerable.Range(x0, x1 - x0 + 1).SelectMany(x => Enumerable.Range(y0, y1 - y0 + 1).Select(y => (x, y)));
    }

    private static List<Pose> Sous(UWorld monde, Jeu jeu)
    {
        var sortie = new List<Pose>();
        foreach (var p in monde.StreamingLevels ?? [])
        {
            if (p.Load() is not ULevelStreaming s) continue;
            var cible = s.WorldAsset?.AssetPathName.Text;
            if (string.IsNullOrEmpty(cible) || cible == "None") cible = s.PackageName?.Text;
            if (string.IsNullOrEmpty(cible) || cible == "None") continue;
            sortie.Add(Pose.De(Reel(jeu, cible), s.TryGetValue(out FTransform t, "LevelTransform") ? t : FTransform.Identity));
        }
        if (monde.TryGetValue(out FPackageIndex composition, "WorldComposition") && composition.Load() is UWorldComposition { Tiles: { Length: > 0 } tuiles })
        {
            var infos = tuiles.DistinctBy(t => t.PackageName.Text).ToDictionary(t => t.PackageName.Text, t => t.Info);
            foreach (var (nom, info) in infos)
            {
                var (x, y, z) = (0f, 0f, 0f);
                var courant = info;
                for (var garde = 0; garde < 32; garde++) // chaque tuile est placee par rapport a sa parente
                {
                    x += courant.Position.X; y += courant.Position.Y; z += courant.Position.Z;
                    if (string.IsNullOrEmpty(courant.ParentTilePackageName) || !infos.TryGetValue(courant.ParentTilePackageName, out var parent)) break;
                    courant = parent;
                }
                sortie.Add(Pose.De(Reel(jeu, nom), new FTransform(new FVector(x, y, z))));
            }
        }
        return sortie;
    }

    /// <summary>/Game/Levels/X.X -> chemin du fichier dans les archives.</summary>
    private static string Reel(Jeu jeu, string cible)
    {
        var barre = cible.LastIndexOf('/');
        var point = cible.IndexOf('.', barre + 1);
        return jeu.Fichiers.FixPath((point < 0 ? cible : cible[..point]) + ".umap")[..^".umap".Length];
    }

    public static string NomCourt(string chemin) => chemin[(chemin.LastIndexOf('/') + 1)..];

    private static readonly System.Text.RegularExpressions.Regex Suffixe = new(@"_(Render|Structure|Terrain|Tech|Lighting|Lights?|VFX|FX|Audio|Nav|EXT|INT|Interior|POP|Winter|Loot|COL|STREAM|LD|GEN|P|One|Two|Three|Four|Five|Six|Seven|Eight|Nine|Ten|Vol|Post)(_?\d{1,2})?$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Ensemble auquel un niveau appartient : SUB_HoneyDukes reunit l'exterieur, l'interieur et le mobilier de Honeydukes.</summary>
    public static string Lieu(string chemin)
    {
        var morceaux = chemin.Split('/');
        var dossier = morceaux.Length > 1 ? morceaux[^2] : "";
        var parDossier = dossier.StartsWith("SUB_", StringComparison.OrdinalIgnoreCase) || dossier.StartsWith("LOC_", StringComparison.OrdinalIgnoreCase)
            || morceaux.Length > 2 && morceaux[^3].StartsWith("Maps", StringComparison.OrdinalIgnoreCase);
        var nom = parDossier ? dossier : morceaux[^1];
        while (Suffixe.IsMatch(nom) && Suffixe.Replace(nom, "") is { Length: > 3 } court && court.Contains('_')) nom = court;
        return nom;
    }

    /// <summary>Role d'un niveau dans son ensemble, d'apres les conventions de nom du jeu.</summary>
    public static string Role(string chemin)
    {
        var n = "_" + NomCourt(chemin) + "_";
        bool A(string motif) => System.Text.RegularExpressions.Regex.IsMatch(n, $"_({motif})_", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return A("Winter|Snow|Season|Spring|Summer|Autumn|Fall") ? "saisons" : A("COL") ? "collisions" : A("Lighting|Lights?") ? "lumieres" : A("VFX|FX") ? "effets" : A("Audio") ? "sons" : A("Tech|Nav|Mission|LD") ? "technique"
            : A("POP|Loot") ? "mobilier" : A("INT|Interior") ? "interieur" : A("EXT") ? "exterieur" : "decor";
    }

    /// <summary>Copies lointaines, ombres, cinematiques, missions, decors de fete et brouillons archives que le jeu ne charge jamais : doublons du decor normal.</summary>
    public static bool EstSpecial(string chemin) => System.Text.RegularExpressions.Regex.IsMatch(chemin,
        @"_LOD\d|LODs?/|_LOD_|shadow_?caster|/Cinematics/|/Missions/|/WorldEvents/|/CQT|Christmas|Halloween|Valentine|Holiday|/Developers/|PrecomputedVisibility|_Blockout|_Archive$|/Test",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// Copies lointaines du monde ouvert, faites par le jeu : _LOD2 pour ce qui est loin, _LOD1 pour ce qui approche, et une version unie du chateau et de Pre-au-Lard.
    /// Rend, pour chacune, sa finesse (2 : lointaine, 1 : plus fine) et sa position.
    /// </summary>
    public IEnumerable<(Fiche Fiche, int Finesse, FTransform Pose)> Lointains()
    {
        var parNom = Niveaux.Values.Where(f => !EstSpecial(f.Chemin)).ToLookup(f => NomCourt(f.Chemin), StringComparer.OrdinalIgnoreCase);
        foreach (var f in Niveaux.Values)
        {
            var nom = NomCourt(f.Chemin);
            if (nom.EndsWith("_LOD_Unified", StringComparison.OrdinalIgnoreCase)) { yield return (f, 2, FTransform.Identity); continue; }
            if (!nom.EndsWith("_LOD1", StringComparison.OrdinalIgnoreCase) && !nom.EndsWith("_LOD2", StringComparison.OrdinalIgnoreCase)) continue;
            if (parNom[nom[..^5]].FirstOrDefault(b => _monde.Contains(b.Chemin) && !EstGrotte(b.Chemin)) is not { } source) continue;
            var d = nom[^1] - '0';
            var bati = !f.Chemin.Contains("/Overland/", StringComparison.OrdinalIgnoreCase); // chateau et village : leur version unie suffit de loin
            if (bati && d == 2) continue;
            // Le chateau et les maisons du village sont dessines dans leur propre repere ; le reste est deja a sa place dans le monde.
            yield return (f, d, bati ? Placer(source.Chemin).Pose : FTransform.Identity);
        }
    }

    /// <summary>Points d'entree du monde ouvert : tout ce qu'ils chargent est a sa vraie place.</summary>
    private static bool EstEntree(string chemin) => System.Text.RegularExpressions.Regex.IsMatch(chemin, @"/Levels/Overland/|/Hogwarts/Hogwarts(_Levels)?$|/LOC_Hogsmeade_STREAM$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private Dictionary<string, (string Parent, FTransform Pose)>? _parents;
    private readonly HashSet<string> _monde = new(StringComparer.OrdinalIgnoreCase); // niveaux relies au monde ouvert

    private Dictionary<string, (string Parent, FTransform Pose)> Relier()
    {
        var parents = new Dictionary<string, (string Parent, FTransform Pose)>(StringComparer.OrdinalIgnoreCase);
        var enfants = new HashSet<string>(Niveaux.Values.Where(f => !EstSpecial(f.Chemin)).SelectMany(f => f.SousNiveaux.Where(p => !p.Niveau.Equals(f.Chemin, StringComparison.OrdinalIgnoreCase)).Select(p => p.Niveau)), StringComparer.OrdinalIgnoreCase);
        // Un niveau peut etre appele aussi par des cartes de travail, posees n'importe ou : on part donc du monde ouvert.
        var file = new Queue<Fiche>(Niveaux.Values.Where(f => EstEntree(f.Chemin) && !EstSpecial(f.Chemin) && !enfants.Contains(f.Chemin)).OrderBy(f => f.Chemin, StringComparer.Ordinal));
        foreach (var f in file) _monde.Add(f.Chemin);
        while (file.TryDequeue(out var f))
            foreach (var p in f.SousNiveaux)
                if (!EstSpecial(p.Niveau) && _monde.Add(p.Niveau))
                {
                    parents[p.Niveau] = (f.Chemin, p.Vers());
                    if (Niveaux.TryGetValue(p.Niveau, out var suite)) file.Enqueue(suite);
                }
        // Neige et saisons : chargees par le code du jeu, au meme endroit que le reste de leur dossier.
        foreach (var f in Niveaux.Values.Where(f => !_monde.Contains(f.Chemin) && Role(f.Chemin) == "saisons" && !EstSpecial(f.Chemin)).ToList())
        {
            var dossier = f.Chemin[..(f.Chemin.LastIndexOf('/') + 1)];
            var voisin = parents.Where(p => p.Key.StartsWith(dossier, StringComparison.OrdinalIgnoreCase)).OrderBy(p => Role(p.Key) != "exterieur").ThenBy(p => p.Key, StringComparer.Ordinal).FirstOrDefault();
            if (voisin.Key is not null && _monde.Add(f.Chemin)) parents[f.Chemin] = voisin.Value;
        }
        // Donjons et autres cartes a part.
        foreach (var f in Niveaux.Values.OrderBy(f => EstSpecial(f.Chemin)).ThenByDescending(f => f.SousNiveaux.Count).ThenBy(f => f.Chemin, StringComparer.Ordinal))
            foreach (var p in f.SousNiveaux)
                if (!_monde.Contains(p.Niveau) && !p.Niveau.Equals(f.Chemin, StringComparison.OrdinalIgnoreCase)) parents.TryAdd(p.Niveau, (f.Chemin, p.Vers()));
        return parents;
    }

    private HashSet<string>? _grottes;

    /// <summary>
    /// Grotte sous le chateau, que le jeu ne charge qu'une fois dedans, en coupant l'exterieur : elle est plus haute que le sol, et ses rochers traversent les cours.
    /// Tout ce que le meme volume charge avec elle est concerne.
    /// </summary>
    public bool EstGrotte(string chemin)
    {
        lock (_monde)
            _grottes ??= new HashSet<string>(Niveaux.Values.SelectMany(f => f.SousNiveaux.Where(p => p.Dedans).GroupBy(p => (f.Chemin, Lieu(p.Niveau))))
                .Where(g => g.Any(p => Niveaux.TryGetValue(p.Niveau, out var n) && n.Rocheux)).SelectMany(g => g.Select(p => p.Niveau)), StringComparer.OrdinalIgnoreCase);
        return _grottes.Contains(chemin);
    }

    /// <summary>Une place du monde, redite dans le repere d'un niveau.</summary>
    public FTransform DansLeNiveau(string chemin, FTransform monde) => monde.GetRelativeTransform(Placer(chemin).Pose);

    /// <summary>Position du niveau dans le monde, et nom de la carte principale qui le contient.</summary>
    public (FTransform Pose, string Carte) Placer(string chemin)
    {
        lock (_monde) _parents ??= Relier();
        var monde = _monde.Contains(chemin);
        var pose = FTransform.Identity;
        var vus = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { chemin };
        while (_parents.TryGetValue(chemin, out var haut) && vus.Add(haut.Parent))
        {
            pose = Niveau.Fois(pose, haut.Pose);
            chemin = haut.Parent;
        }
        // Poudlard, Pre-au-Lard et les environs forment une seule carte, que le jeu nomme Overland.
        return (pose, monde || EstEntree(chemin) ? "Overland" : NomCourt(chemin));
    }

    /// <summary>Cases occupees par un niveau, en coordonnees du monde.</summary>
    public IEnumerable<(int X, int Y)> CasesDansLeMonde(Fiche f)
    {
        var pose = Placer(f.Chemin).Pose;
        foreach (var c in f.Cases)
        {
            var p = pose.TransformPosition(new FVector((c[0] + .5f) * Case, (c[1] + .5f) * Case, 0));
            yield return ((int) MathF.Floor(p.X / Case), (int) MathF.Floor(p.Y / Case));
        }
    }

    public List<Fiche> Autour(float x, float y, float rayon, string? carte = null, bool speciaux = false)
    {
        // Marge d'une diagonale de case : une case tournee ou decalee peut deborder.
        var limite = rayon + Case * 1.5f;
        return Niveaux.Values.Where(f => (speciaux || !EstSpecial(f.Chemin)) && (carte is null || Placer(f.Chemin).Carte == carte)).Where(f => CasesDansLeMonde(f).Any(c =>
            Math.Abs((c.X + .5f) * Case - x) <= limite && Math.Abs((c.Y + .5f) * Case - y) <= limite)).ToList();
    }

    public List<Fiche> Chercher(string texte) => Niveaux.Values
        .Where(f => f.Chemin.Contains(texte, StringComparison.OrdinalIgnoreCase))
        .OrderByDescending(f => NomCourt(f.Chemin).Equals(texte, StringComparison.OrdinalIgnoreCase))
        .ThenByDescending(f => f.Objets + f.Morceaux).ToList();
}
