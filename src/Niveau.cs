using System.Reflection;
using CUE4Parse.UE4.Assets;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Component;
using CUE4Parse.UE4.Assets.Exports.Component.Landscape;
using CUE4Parse.UE4.Assets.Exports.Component.SkeletalMesh;
using CUE4Parse.UE4.Assets.Exports.Component.SplineMesh;
using CUE4Parse.UE4.Assets.Exports.Component.StaticMesh;
using CUE4Parse.UE4.Assets.Exports.StaticMesh;
using CUE4Parse.UE4.Assets.Objects;
using CUE4Parse.UE4.Objects.Core.Math;
using CUE4Parse.UE4.Objects.Engine;
using CUE4Parse.UE4.Objects.UObject;

namespace HLExtracteur;

/// <summary>Un modele a un endroit. Cle vide : morceau d'un objet compose, non modifiable seul.</summary>
/// Ancre : position de l'objet compose auquel le morceau appartient. Habits : materiaux remplaces, "0=/Game/...|2=/Game/...".
public sealed record Piece(string Cle, string Acteur, string Classe, string CheminMesh, FTransform Monde, string Parent = "", bool Visible = true, string Habits = "", bool Bloque = true)
{
    public FTransform Ancre { get; init; }
}

/// <summary>Morceau de sol. Niveau et Numero disent ou relire sa geometrie, Cote est sa largeur dans son repere.</summary>
public sealed record Terrain(string Niveau, string Nom, int Numero, float Cote, FTransform Monde);

/// <summary>Modele deforme le long d'une courbe : cloture, cable, chemin...</summary>
/// <summary>Volume d'un modele autour de son point d'ancrage. Les grands murs du chateau ont le leur a plus de 100 m d'eux : ce point ne dit pas ou est le mur.</summary>
public sealed record Emprise(FVector Centre, FVector Demi)
{
    public const float Limite = 30000; // au dela de 600 m, ce n'est plus un batiment : seul le point d'ancrage compte

    /// <summary>Volume droit occupe dans le monde : milieu et demi-tailles.</summary>
    public (FVector Milieu, FVector Demi) Dans(FTransform t)
    {
        var (x, y, z) = (t.Rotation.RotateVector(new FVector(Demi.X * t.Scale3D.X, 0, 0)), t.Rotation.RotateVector(new FVector(0, Demi.Y * t.Scale3D.Y, 0)), t.Rotation.RotateVector(new FVector(0, 0, Demi.Z * t.Scale3D.Z)));
        return (t.TransformPosition(Centre), new FVector(MathF.Abs(x.X) + MathF.Abs(y.X) + MathF.Abs(z.X), MathF.Abs(x.Y) + MathF.Abs(y.Y) + MathF.Abs(z.Y), MathF.Abs(x.Z) + MathF.Abs(y.Z) + MathF.Abs(z.Z)));
    }

    /// <summary>Le volume passe-t-il a moins de cette distance du point ? Sans hauteur, on juge a plat.</summary>
    public bool Pres(FTransform t, float x, float y, float? z, float rayon)
    {
        var e = MathF.Max(MathF.Abs(t.Scale3D.X), MathF.Max(MathF.Abs(t.Scale3D.Y), MathF.Abs(t.Scale3D.Z)));
        var portee = (Centre.Size() + Demi.Size()) * e;
        var (dx, dy) = (t.Translation.X - x, t.Translation.Y - y);
        if (dx * dx + dy * dy > (rayon + portee) * (rayon + portee)) return false; // le cas courant, sans calcul de rotation
        var (m, d) = Dans(t);
        if (MathF.Max(d.X, d.Y) > Limite) return false;
        var (px, py, pz) = (MathF.Max(0, MathF.Abs(m.X - x) - d.X), MathF.Max(0, MathF.Abs(m.Y - y) - d.Y), z is { } h ? MathF.Max(0, MathF.Abs(m.Z - h) - d.Z) : 0);
        return px * px + py * py + pz * pz <= rayon * rayon;
    }
}

public sealed record Courbe(string Niveau, string Nom, int Numero, string Acteur, FTransform Monde, string Habits);

/// <summary>Ce qui n'a pas de modele : lumiere, son, zone, place de personnage, trajet... Forme : voir Reperes.</summary>
public sealed record Repere(string Cle, string Classe, string Genre, string Info, FTransform Monde, float[] Forme);

public sealed class Contenu
{
    public readonly List<Piece> Objets = [];   // ce que l'addon sait modifier
    public readonly List<Piece> Morceaux = []; // decor : pieces des objets composes
    public readonly List<Terrain> Terrains = [];
    public readonly List<Courbe> Courbes = [];
    public readonly List<Repere> Reperes = [];
    public readonly List<(string Niveau, FTransform Pose, bool Dedans)> Appels = []; // niveaux charges par un volume du jeu ; Dedans : le jeu ne les montre qu'a qui s'y trouve
    public int Illisibles;
    public int Poids => Objets.Count + Morceaux.Count + Reperes.Count;
}

/// <summary>Lit les acteurs d'un niveau, dans le repere du niveau.</summary>
public static class Niveau
{
    public static UWorld? Monde(IPackage paquet)
    {
        for (var i = 0; i < paquet.ExportMapLength; i++)
        {
            var o = new FPackageIndex(paquet, i + 1).ResolvedObject;
            if (o?.Class?.Name.Text == "World" && o.Object?.Value is UWorld w) return w;
        }
        return null;
    }

    public static Contenu Lire(IPackage paquet, ULevel niveau, string nom, string chemin)
    {
        var sortie = new Contenu();
        var enfants = Enfants(paquet);
        foreach (var pointeur in niveau.Actors)
        {
            if (pointeur is null || pointeur.IsNull) continue;
            try
            {
                if (pointeur.Load() is { } acteur) LireActeur(acteur, pointeur, enfants, nom, chemin, sortie);
            }
            catch (Exception e)
            {
                sortie.Illisibles++;
                Serilog.Log.Warning(e, "Acteur illisible dans {Niveau} : {Acteur}", nom, pointeur.Name);
            }
        }
        return sortie;
    }

    /// <summary>Range les composants par acteur, sans les charger.</summary>
    private static Dictionary<int, List<int>> Enfants(IPackage paquet)
    {
        var d = new Dictionary<int, List<int>>();
        for (var i = 0; i < paquet.ExportMapLength; i++)
        {
            var o = new FPackageIndex(paquet, i + 1).ResolvedObject;
            if (o?.Outer is not { ExportIndex: >= 0 } parent) continue;
            if (!Saisons.Est(o.Class?.Name.Text ?? "") && (o.GetObjectType() is not { } type || !typeof(USceneComponent).IsAssignableFrom(type))) continue;
            if (!d.TryGetValue(parent.ExportIndex, out var liste)) d[parent.ExportIndex] = liste = [];
            liste.Add(i);
        }
        return d;
    }

    private static void LireActeur(UObject acteur, FPackageIndex pointeur, Dictionary<int, List<int>> enfants, string niveau, string fichier, Contenu sortie)
    {
        // Le chateau est assemble ainsi : un volume nomme un niveau, un acteur vide dit ou le poser.
        if (acteur.TryGetValue(out FSoftObjectPath appel, "LevelToStream") && appel.AssetPathName.Text is { Length: > 0 } cible && cible != "None")
        {
            var pose = acteur.TryGetValue(out FPackageIndex place, "LevelPlacementActor") && place.Load() is { } repere
                && repere.TryGetValue(out FPackageIndex r, "RootComponent") && r.Load() is USceneComponent c0 ? EnMonde(c0) : FTransform.Identity;
            var dedans = acteur.GetOrDefault("bPreventExteriorRendering", false) && !acteur.GetOrDefault("bIsExterior", false);
            sortie.Appels.Add((cible, pose, dedans));
            // Le meme volume entraine d'autres niveaux, poses au meme endroit : c'est le cas de la plupart des tours.
            if (acteur.TryGetValue(out FSoftObjectPath[] suivants, "DependentLevelsToStream"))
                sortie.Appels.AddRange(suivants.Select(d => d.AssetPathName.Text).Where(d => d.Length > 0 && d != "None").Select(d => (d, pose, dedans)));
        }
        if (!acteur.TryGetValue(out FPackageIndex racinePtr, "RootComponent") || racinePtr.Load() is not USceneComponent racine) return;
        var cle = $"{niveau}:{acteur.Name}";
        var classe = pointeur.ResolvedObject?.Class?.Name.Text ?? acteur.ExportType;
        var composants = new List<(USceneComponent C, int Numero)> { (racine, racinePtr.ResolvedObject?.ExportIndex ?? -1) };
        Dictionary<int, UObject>? saisons = null;
        foreach (var i in enfants.GetValueOrDefault(pointeur.ResolvedObject?.ExportIndex ?? -1, []))
        {
            var paquet = pointeur.ResolvedObject!.Package;
            try
            {
                if (paquet.ExportsLazy[i].Value is USceneComponent c && !ReferenceEquals(c, racine)) composants.Add((c, i));
                else if (paquet.ExportsLazy[i].Value is { } autre && Saisons.Est(autre.ExportType)) (saisons ??= [])[Saisons.Porteur(autre)] = autre;
            }
            catch (Exception e)
            {
                sortie.Illisibles++;
                Serilog.Log.Warning(e, "Composant illisible : {Cle}", cle);
            }
        }

        var ancre = EnMonde(racine);
        var montre = !acteur.GetOrDefault("bHidden", false);
        var instancie = false;
        Piece? principal = null;
        try { Reperes.Lire(acteur, cle, classe, racine, ancre, composants.Select(c => c.C), sortie); }
        catch (Exception e) { Serilog.Log.Warning(e, "Repere illisible : {Cle}", cle); } // l'objet lui-meme reste lisible
        foreach (var (c, numero) in composants)
        {
            var monde = EnMonde(c);
            if (c is ULandscapeComponent terrain) { sortie.Terrains.Add(new Terrain(fichier, terrain.GetPathName(), numero, terrain.ComponentSizeQuads, monde)); continue; }
            if (c is USkinnedMeshComponent && Peau(c) is { } peau)
            {
                // Personnages, tentures, objets animes : affiches dans leur pose de base.
                var vu = montre && Montre(c);
                var p = new Piece(cle, acteur.Name, classe, Jeu.CheminAsset(peau), monde, "", vu, HabitsDe(c), false);
                if (ReferenceEquals(c, racine)) principal = p; else sortie.Morceaux.Add(p with { Cle = "", Parent = cle, Ancre = ancre });
                continue;
            }
            if (c is not UStaticMeshComponent sm || Mesh(sm) is not { } mesh)
            {
                if (ReferenceEquals(c, racine)) principal = new Piece(cle, acteur.Name, classe, "", monde);
                continue;
            }
            var chemin = Jeu.CheminAsset(mesh);
            var visible = montre && Montre(sm);
            var habits = Tableaux.Habiller(acteur, mesh, HabitsDe(sm)) is var h && Peinture(sm) is { Length: > 0 } peint ? (h == "" ? "" : h + "|") + "*=#" + peint : h;
            if (saisons?.GetValueOrDefault(numero) is { } saison)
            {
                (chemin, habits) = Saisons.Appliquer(saison, chemin, habits);
                if (chemin == "") (chemin, visible) = (Jeu.CheminAsset(mesh), false);
            }
            var bloque = !sm.TryGetValue(out FStructFallback corps, "BodyInstance") || Collisions.Bloque(corps);
            if (c is USplineMeshComponent courbe)
            {
                // Le trace des routes est garde dans le jeu sous forme de rubans caches : un outil de ses auteurs, qu'on n'y voit jamais.
                if (visible) sortie.Courbes.Add(new Courbe(fichier, courbe.GetPathName(), numero, acteur.Name, monde, habits));
                if (ReferenceEquals(c, racine)) principal = new Piece(cle, acteur.Name, classe, "", monde);
                continue;
            }
            if (c is UInstancedStaticMeshComponent ism)
            {
                instancie = true;
                var instances = ism.GetInstances();
                for (var i = 0; i < instances.Length; i++)
                    sortie.Objets.Add(new Piece($"{cle}.{c.Name}#{i}", acteur.Name, classe, chemin, Copie(instances[i], monde), "", visible, habits, bloque));
            }
            else if (ReferenceEquals(c, racine)) principal = new Piece(cle, acteur.Name, classe, chemin, monde, "", visible, habits, bloque);
            else sortie.Morceaux.Add(new Piece("", acteur.Name, classe, chemin, monde, cle, visible, habits, bloque) { Ancre = ancre });
        }
        // Comme le scan en jeu : un conteneur d'instances n'est pas liste, seules ses copies le sont.
        if (principal is not null && !instancie) sortie.Objets.Add(principal);
    }

    /// <summary>Le jeu dessine-t-il cette piece ? Certaines ne servent qu'a faire de l'ombre, a cacher ce qui est derriere ou a bloquer le passage.</summary>
    private static bool Montre(USceneComponent c) => c.GetOrDefault("bVisible", true) && !c.GetOrDefault("bHiddenInGame", false) && c.GetOrDefault("bRenderInMainPass", true);

    private static FPackageIndex? Peau(USceneComponent c) => c.TryGetValue(out FPackageIndex m, "SkeletalMesh", "SkinnedAsset") && !m.IsNull ? m : null;

    /// <summary>Un objet peut etre repeint a sa place : on en garde la couleur moyenne, un chiffre de 0 a F pour rouge, vert, bleu et alpha.</summary>
    private static string Peinture(UStaticMeshComponent c)
    {
        if (c.LODData is not { Length: > 0 } l || l[0].OverrideVertexColors is not { Data.Length: > 0 } p) return "";
        long r = 0, v = 0, b = 0, a = 0; foreach (var x in p.Data) { r += x.R; v += x.G; b += x.B; a += x.A; }
        string C(long s) => ((int) Math.Round(s / 17.0 / p.Data.Length)).ToString("X"); return C(r) + C(v) + C(b) + C(a);
    }

    private static string HabitsDe(USceneComponent c) => !c.TryGetValue(out FPackageIndex?[] m, "OverrideMaterials") ? ""
        : string.Join('|', m.Select((x, i) => x is { IsNull: false } && Materiau(x) is { Length: > 0 } p ? $"{i}={p}" : "").Where(t => t != ""));

    /// <summary>Un materiau cree dans le niveau meme n'a pas de fichier : on prend celui dont il derive.</summary>
    private static string Materiau(FPackageIndex x) => !x.IsExport ? Jeu.CheminAsset(x)
        : x.Load() is CUE4Parse.UE4.Assets.Exports.Material.UMaterialInstance { Parent: { IsNull: false } parent } && !parent.IsExport ? Jeu.CheminAsset(parent) : "";

    private static FPackageIndex? Mesh(UStaticMeshComponent c) =>
        c.TryGetValue(out FPackageIndex m, "StaticMesh") && !m.IsNull ? m : null;

    /// <summary>Position dans le niveau. Chaque propriete est cherchee a part : une seule peut etre redefinie.</summary>
    /// L'ordre compte : le jeu place d'abord le parent, puis l'enfant dedans. L'inverse deplace les pieces des que le parent est etire dans un seul sens.
    public static FTransform EnMonde(UObject composant) => EnMonde(composant, 0);

    private static FTransform EnMonde(UObject c, int profondeur)
    {
        var ici = Relatif(c);
        // Le parent peut etre d'une classe propre au jeu, que la bibliotheque ne connait pas : il a quand meme une position.
        if (profondeur > 64 || !c.TryGetValue(out FPackageIndex lien, "AttachParent") || lien.IsNull || lien.Load() is not { } parent) return ici;
        var dehors = EnMonde(parent, profondeur + 1);
        if (c.TryGetValue(out FName prise, "AttachSocketName") && !prise.IsNone && Accroches.Trouver(parent, prise.Text) is { } p) dehors = Fois(p, dehors);
        var monde = Fois(ici, dehors);
        // Une piece peut ignorer une partie de ce que fait son parent.
        if (c.GetOrDefault("bAbsoluteLocation", false)) monde.Translation = ici.Translation;
        if (c.GetOrDefault("bAbsoluteRotation", false)) monde.Rotation = ici.Rotation;
        if (c.GetOrDefault("bAbsoluteScale", false)) monde.Scale3D = ici.Scale3D;
        return monde;
    }

    private static FTransform Relatif(UObject c) => new(
        c.GetOrDefault("RelativeRotation", FRotator.ZeroRotator),
        c.GetOrDefault("RelativeLocation", FVector.ZeroVector),
        c.GetOrDefault("RelativeScale3D", FVector.OneVector));

    public static FTransform Fois(FTransform enfant, FTransform parent)
    {
        enfant.Rotation = Norme(enfant.Rotation);
        parent.Rotation = Norme(parent.Rotation);
        if (!Miroir(enfant.Scale3D) && !Miroir(parent.Scale3D)) return enfant * parent;
        // Avec une echelle negative, le jeu passe par les matrices, et garde comme echelle le simple produit des deux.
        var (e, m) = (enfant.Scale3D * parent.Scale3D, enfant.ToMatrixWithScale() * parent.ToMatrixWithScale());
        return new FTransform(Orientation(m, e), new FVector(m.M30, m.M31, m.M32), e);
    }

    /// <summary>Rotation contenue dans une matrice, chaque axe etant remis dans le sens de cette echelle.</summary>
    private static FQuat Orientation(FMatrix m, FVector signes)
    {
        double[][] a = [[m.M00, m.M01, m.M02], [m.M10, m.M11, m.M12], [m.M20, m.M21, m.M22]];
        for (var i = 0; i < 3; i++)
        {
            var n = Math.Sqrt(a[i][0] * a[i][0] + a[i][1] * a[i][1] + a[i][2] * a[i][2]);
            if (n < 1e-8) return FQuat.Identity;
            if ((i == 0 ? signes.X : i == 1 ? signes.Y : signes.Z) < 0) n = -n;
            for (var j = 0; j < 3; j++) a[i][j] /= n;
        }
        return Quaternion(a);
    }

    /// <summary>Le Normalize() de la bibliotheque est une approximation, visible sur un grand modele.</summary>
    public static FQuat Norme(FQuat q)
    {
        var n = Math.Sqrt((double) q.X * q.X + (double) q.Y * q.Y + (double) q.Z * q.Z + (double) q.W * q.W);
        return n < 1e-8 ? FQuat.Identity : new FQuat((float) (q.X / n), (float) (q.Y / n), (float) (q.Z / n), (float) (q.W / n));
    }

    private static bool Miroir(FVector e) => e.X < 0 || e.Y < 0 || e.Z < 0;

    // La matrice d'origine d'une instance n'est pas exposee ; sa version decomposee est imprecise.
    private static readonly FieldInfo MatriceInstance = typeof(FInstancedStaticMeshInstanceData)
        .GetField("Transform", BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new MissingFieldException("Transform");

    private static FTransform Instance(FInstancedStaticMeshInstanceData i) =>
        MatriceInstance.GetValue(i) is FMatrix m ? DepuisMatrice(m) : i.TransformData;

    /// <summary>Une copie dans un groupe etire : le jeu multiplie les matrices telles quelles, sans les decomposer d'abord.</summary>
    private static FTransform Copie(FInstancedStaticMeshInstanceData i, FTransform groupe)
    {
        var e = groupe.Scale3D;
        return e.X == e.Y && e.Y == e.Z && e.X > 0 || MatriceInstance.GetValue(i) is not FMatrix m ? Fois(Instance(i), groupe)
            : DepuisMatrice(m * (groupe with { Rotation = Norme(groupe.Rotation) }).ToMatrixWithScale());
    }

    /// <summary>Decompose une matrice Unreal (axes en lignes) en position, rotation et echelle.</summary>
    public static FTransform DepuisMatrice(FMatrix m)
    {
        double[][] a = [[m.M00, m.M01, m.M02], [m.M10, m.M11, m.M12], [m.M20, m.M21, m.M22]];
        var e = a.Select(l => Math.Sqrt(l[0] * l[0] + l[1] * l[1] + l[2] * l[2])).ToArray();
        for (var i = 0; i < 3; i++)
            for (var j = 0; j < 3; j++) a[i][j] = e[i] > 1e-8 ? a[i][j] / e[i] : i == j ? 1 : 0;
        var det = a[0][0] * (a[1][1] * a[2][2] - a[1][2] * a[2][1]) - a[0][1] * (a[1][0] * a[2][2] - a[1][2] * a[2][0]) + a[0][2] * (a[1][0] * a[2][1] - a[1][1] * a[2][0]);
        if (det < 0)
        {
            e[0] = -e[0];
            for (var j = 0; j < 3; j++) a[0][j] = -a[0][j];
        }
        return new FTransform(Quaternion(a), new FVector(m.M30, m.M31, m.M32), new FVector((float) e[0], (float) e[1], (float) e[2]));
    }

    private static FQuat Quaternion(double[][] a)
    {
        double x, y, z, w;
        var trace = a[0][0] + a[1][1] + a[2][2];
        if (trace > 0)
        {
            var s = Math.Sqrt(trace + 1) * 2;
            (w, x, y, z) = (s / 4, (a[1][2] - a[2][1]) / s, (a[2][0] - a[0][2]) / s, (a[0][1] - a[1][0]) / s);
        }
        else if (a[0][0] > a[1][1] && a[0][0] > a[2][2])
        {
            var s = Math.Sqrt(1 + a[0][0] - a[1][1] - a[2][2]) * 2;
            (w, x, y, z) = ((a[1][2] - a[2][1]) / s, s / 4, (a[0][1] + a[1][0]) / s, (a[0][2] + a[2][0]) / s);
        }
        else if (a[1][1] > a[2][2])
        {
            var s = Math.Sqrt(1 + a[1][1] - a[0][0] - a[2][2]) * 2;
            (w, x, y, z) = ((a[2][0] - a[0][2]) / s, (a[0][1] + a[1][0]) / s, s / 4, (a[1][2] + a[2][1]) / s);
        }
        else
        {
            var s = Math.Sqrt(1 + a[2][2] - a[0][0] - a[1][1]) * 2;
            (w, x, y, z) = ((a[0][1] - a[1][0]) / s, (a[0][2] + a[2][0]) / s, (a[1][2] + a[2][1]) / s, s / 4);
        }
        return Norme(new FQuat((float) x, (float) y, (float) z, (float) w));
    }

    /// <summary>Boite englobante du modele, en cm locaux.</summary>
    public static FBox? Boite(UStaticMesh mesh)
    {
        if (mesh.RenderData?.Bounds is { } b) return b.GetBox();
        return mesh.TryGetValue(out FBoxSphereBounds e, "ExtendedBounds") ? e.GetBox() : null;
    }
}
