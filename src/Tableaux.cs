using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Engine;
using CUE4Parse.UE4.Assets.Exports.StaticMesh;
using CUE4Parse.UE4.Assets.Objects;
using CUE4Parse.UE4.Objects.UObject;

namespace HLExtracteur;

/// <summary>
/// Les tableaux animes de Poudlard sont des films : seize portraits par film, et une image fixe de chaque film pour les montrer de loin.
/// C'est cette image qu'on montre, decoupee a la case du portrait. Le materiau s'ecrit alors /Toile/cotes/case/chemin de l'image.
/// </summary>
public static class Tableaux
{
    public const string Prefixe = "/Toile/";
    private static readonly ConcurrentDictionary<string, int> Cadres = new(StringComparer.OrdinalIgnoreCase);

    public static string Habiller(UObject acteur, FPackageIndex cadre, string habits)
    {
        if (!acteur.TryGetValue(out FStructFallback portrait, "PaintingHandle") || Ligne(portrait) is not { } cle || Emplacement(cadre, habits) is not (>= 0 and var place)) return habits;
        try
        {
            if (!acteur.TryGetValue(out FStructFallback film, "AtlasHandle") || Ligne(film) is not { } atlas || !acteur.TryGetValue(out FPackageIndex lib, "AmbientPaintingsLibraryDT") || lib.Load() is not UDataTable films || Trouver(films, atlas) is not { } f) return habits;
            if (!f.TryGetValue(out FPackageIndex image, "Poster") || image.IsNull) return habits;
            var table = portrait.TryGetValue(out FPackageIndex t, "DataTable") && !t.IsNull ? t : f.GetOrDefault<FPackageIndex>("AtlasDataTable");
            var numero = table?.Load() is UDataTable cases && Trouver(cases, cle) is { } c ? c.GetOrDefault("Index", 0) : 0;
            var cotes = Math.Max(1, (int) Math.Ceiling(Math.Sqrt(f.GetOrDefault("Count", 1))));
            return string.Join('|', habits.Split('|', StringSplitOptions.RemoveEmptyEntries).Where(h => !h.StartsWith($"{place}=", StringComparison.Ordinal)).Append($"{place}={Prefixe}{cotes}/{numero}{Jeu.CheminAsset(image)}"));
        }
        catch (Exception e) { Serilog.Log.Warning(e, "Tableau illisible : {Acteur}", acteur.Name); return habits; }
    }

    /// <summary>Cotes de la grille, case et image d'un materiau de ce genre.</summary>
    public static (int Cotes, int Case, string Image)? Lire(string chemin)
    {
        if (!chemin.StartsWith(Prefixe, StringComparison.Ordinal)) return null;
        var m = chemin[Prefixe.Length..].Split('/', 3);
        return m.Length == 3 && int.TryParse(m[0], out var n) && int.TryParse(m[1], out var c) ? (n, c, "/" + m[2]) : null;
    }

    private static string? Ligne(FStructFallback h) => h.TryGetValue(out FName n, "RowName") && !n.IsNone ? n.Text : null;
    private static FStructFallback? Trouver(UDataTable t, string nom) => t.RowMap.FirstOrDefault(l => l.Key.Text.Equals(nom, StringComparison.OrdinalIgnoreCase)).Value;

    private static readonly Regex Toile = new("Ambient(Painting|Cloth)", RegexOptions.IgnoreCase);

    /// <summary>Numero de la toile parmi les materiaux du cadre, qu'elle y soit d'origine ou posee par le niveau ; -1 : ce modele n'en a pas.</summary>
    private static int Emplacement(FPackageIndex cadre, string habits)
    {
        foreach (var h in habits.Split('|', StringSplitOptions.RemoveEmptyEntries)) if (h.IndexOf('=') is > 0 and var i && Toile.IsMatch(h) && int.TryParse(h[..i], out var n)) return n;
        return Cadres.GetOrAdd(Jeu.CheminAsset(cadre), _ =>
        {
            try { return cadre.Load() is UStaticMesh m ? Array.FindIndex(m.StaticMaterials, x => x.MaterialInterface is { IsNull: false } i && Toile.IsMatch(Jeu.CheminAsset(i))) : -1; }
            catch { return -1; }
        });
    }
}
