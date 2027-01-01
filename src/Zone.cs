using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using CUE4Parse.UE4.Objects.Core.Math;

namespace HLExtracteur;

/// <summary>Un element et le numero de son niveau dans la lecture.</summary>
public sealed record Ici<T>(T Quoi, int Niveau);

/// <summary>Lit ce qui se trouve autour d'un point, ou dans des niveaux choisis, en coordonnees du monde.</summary>
public sealed class Zone(Jeu jeu, Repertoire rep)
{
    public sealed record Lecture(List<Ici<Piece>> Objets, List<Ici<Piece>> Morceaux, List<Ici<Terrain>> Terrains, List<Ici<Courbe>> Courbes, List<Ici<Repere>> Reperes, string Carte, List<string> Niveaux, int Illisibles);

    public Lecture Lire(float x, float y, float? z, float rayon, string? carte = null, bool speciaux = false) =>
        // Une grotte ne se charge que si on la demande : vue du dehors, elle traverserait le chateau.
        Lire(rep.Autour(x, y, rayon, carte, speciaux).Where(f => speciaux || !rep.EstGrotte(f.Chemin)).ToList(),
            t => MathF.Sqrt(Carre(t.Translation.X - x) + Carre(t.Translation.Y - y) + (z is { } h ? Carre(t.Translation.Z - h) : 0)) <= rayon,
            p => jeu.Emprise(p.CheminMesh)?.Pres(p.Monde, x, y, z, rayon) ?? false,
            (t, monde) =>
            {
                var cote = t.Cote * MathF.Abs(monde.Scale3D.X);
                var m = monde.TransformPosition(new FVector(t.Cote / 2f, t.Cote / 2f, 0));
                return MathF.Sqrt(Carre(m.X - x) + Carre(m.Y - y)) <= rayon + cote * .71f;
            });

    /// <summary>Des niveaux entiers, ou qu'ils soient.</summary>
    public Lecture Lire(IEnumerable<string> chemins) =>
        Lire(chemins.Distinct(StringComparer.OrdinalIgnoreCase).Select(c => rep.Niveaux.GetValueOrDefault(c) ?? throw new Probleme($"Niveau inconnu : {c}")).ToList(), _ => true, _ => true, (_, _) => true);

    private Lecture Lire(List<Fiche> fiches, Func<FTransform, bool> dedans, Func<Piece, bool> touche, Func<Terrain, FTransform, bool> sol)
    {
        fiches = [.. fiches.OrderBy(f => f.Chemin, StringComparer.OrdinalIgnoreCase)];
        var lus = new (Contenu C, FTransform Pose, string Carte)?[fiches.Count];
        var rates = 0;
        Parallel.For(0, fiches.Count, i =>
        {
            try
            {
                if (jeu.Contenu(fiches[i].Chemin) is not { } contenu) return;
                var (pose, carte) = rep.Placer(fiches[i].Chemin);
                lus[i] = (contenu, pose, carte);
            }
            catch (Exception e)
            {
                // Un niveau abime ne doit pas empecher de voir les autres.
                Interlocked.Increment(ref rates);
                Serilog.Log.Warning(e, "Niveau illisible : {Chemin}", fiches[i].Chemin);
            }
        });
        var objets = new List<Ici<Piece>>();
        var morceaux = new List<Ici<Piece>>();
        var terrains = new List<Ici<Terrain>>();
        var courbes = new List<Ici<Courbe>>();
        var reperes = new List<Ici<Repere>>();
        var cartes = new Dictionary<string, int>();
        var illisibles = rates;
        for (var i = 0; i < lus.Length; i++)
        {
            if (lus[i] is not { } l) continue;
            var avant = objets.Count + morceaux.Count;
            var (tous, parts) = (l.C.Objets.Select(o => o with { Monde = Niveau.Fois(o.Monde, l.Pose) }).ToList(), l.C.Morceaux.Select(o => o with { Monde = Niveau.Fois(o.Monde, l.Pose), Ancre = Niveau.Fois(o.Ancre, l.Pose) }).ToList());
            // Un objet compose reste entier : des qu'un de ses morceaux est la, on les prend tous.
            var pris = tous.Where(o => dedans(o.Monde) || touche(o)).Select(o => o.Cle).Concat(parts.Where(o => dedans(o.Ancre) || touche(o)).Select(o => o.Parent)).ToHashSet(StringComparer.Ordinal);
            objets.AddRange(tous.Where(o => pris.Contains(o.Cle)).Select(o => new Ici<Piece>(o, i)));
            morceaux.AddRange(parts.Where(o => pris.Contains(o.Parent)).Select(o => new Ici<Piece>(o, i)));
            courbes.AddRange(l.C.Courbes.Select(o => o with { Monde = Niveau.Fois(o.Monde, l.Pose) }).Where(o => dedans(o.Monde)).Select(o => new Ici<Courbe>(o, i)));
            terrains.AddRange(l.C.Terrains.Select(t => t with { Monde = Niveau.Fois(t.Monde, l.Pose) }).Where(t => sol(t, t.Monde)).Select(t => new Ici<Terrain>(t, i)));
            reperes.AddRange(l.C.Reperes.Select(o => o with { Monde = Niveau.Fois(o.Monde, l.Pose) }).Where(o => dedans(o.Monde)).Select(o => new Ici<Repere>(o, i)));
            cartes[l.Carte] = cartes.GetValueOrDefault(l.Carte) + objets.Count + morceaux.Count - avant;
            illisibles += l.C.Illisibles;
        }
        var principale = cartes.Count > 0 ? cartes.MaxBy(c => c.Value).Key : "Overland";
        return new Lecture([.. objets.OrderBy(o => o.Quoi.Cle, StringComparer.Ordinal).DistinctBy(o => o.Quoi.Cle)], morceaux, terrains, courbes, reperes, principale, [.. fiches.Select(f => f.Chemin)], illisibles);
    }

    private static readonly Regex Vegetation = new(@"/(Plants?|Trees?|Foliage|Grass|Flowers?|GroundCover|Moss_Fungus|Ivy|Bushes|Shrubs?|Hedges?|CrosshatchImposters)/|_(Tree|Bush|Shrub|Ivy|Grass|Fern|Leaf|Leaves|Hedge|Moss|Flower)", RegexOptions.IgnoreCase);
    private static readonly Regex Roches = new(@"/(Rocks?|Cliffs?|Coast|RiverBanks|Boulders?)/|_(Rock|Cliff|Boulder|RiverBank)", RegexOptions.IgnoreCase);
    private static readonly Regex Eau = new(@"/(Water|Rivers?|Lakes?)/|SM_(Water|River(?!Bank)|Lake|Ocean)", RegexOptions.IgnoreCase);
    private static readonly Regex Aides = new(@"_COL(_|\.|$)|collision|_BLK|blockout|/EditorMeshes/|/Tech/|shadow_?(caster|box)|(light|sun)_?blocker|SM_Volume_|SM_(Free(Standing|Sitting)|HighLedge|BallToss)_\d|_NoProp|_PoseProp", RegexOptions.IgnoreCase);
    private static readonly Regex Eclairage = new(@"^[^:]*_Light(ing|s)?(_\d+)?:", RegexOptions.IgnoreCase); // les formes simples d'un niveau de lumieres arretent la lumiere derriere les murs

    /// <summary>Famille d'affichage d'un element place.</summary>
    public static string Nature(Piece p) =>
        !p.Visible || Aides.IsMatch(p.CheminMesh) || p.CheminMesh.StartsWith("/Engine/BasicShapes/", StringComparison.Ordinal) && Eclairage.IsMatch(p.Cle + p.Parent) ? "aides"
        : p.Classe == "InstancedFoliageActor" && !Roches.IsMatch(p.CheminMesh) || Vegetation.IsMatch(p.CheminMesh) ? "vegetation"
        : Roches.IsMatch(p.CheminMesh) ? "roches"
        : Eau.IsMatch(p.CheminMesh) ? "eau" : "objets";

    private static float Carre(float v) => v * v;
}
