using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Component;
using CUE4Parse.UE4.Assets.Objects;
using CUE4Parse.UE4.Assets.Objects.Properties;
using CUE4Parse.UE4.Objects.UObject;

namespace HLExtracteur;

/// <summary>
/// Toits enneiges, arbres nus, guirlandes de fleurs : certains objets portent la liste de leurs aspects selon la saison, et le niveau est enregistre avec l'un ou
/// l'autre, au hasard du dernier travail de ses auteurs. On montre tout en automne, la saison ou commence le jeu et celle du reste du decor.
/// </summary>
public static class Saisons
{
    private const string Voulue = "Fall";

    public static bool Est(string classe) => classe == "SeasonSelectorComponent";

    /// <summary>La piece que ce choix concerne, par son numero dans le niveau.</summary>
    public static int Porteur(UObject choix) => choix.TryGetValue(out FPackageIndex p, "AttachParent") && !p.IsNull ? p.ResolvedObject?.ExportIndex ?? -1 : -1;

    /// <summary>Le modele et les matieres de la saison voulue. modele vide : l'objet n'est pas la en cette saison.</summary>
    public static (string Modele, string Habits) Appliquer(UObject choix, string modele, string habits)
    {
        try
        {
            if (choix.TryGetValue(out UScriptMap modeles, "SeasonMeshes") && modeles.Properties.Count > 0)
            {
                var trouve = modeles.Properties.FirstOrDefault(p => $"{p.Key.GenericValue}".EndsWith("_" + Voulue, StringComparison.Ordinal)); if (trouve.Key is null) return ("", habits);
                var c = trouve.Value?.GenericValue switch { FSoftObjectPath s => s.AssetPathName.Text, FPackageIndex i when !i.IsNull => Jeu.CheminAsset(i), FScriptStruct { StructType: FSoftObjectPath s } => s.AssetPathName.Text, _ => "" };
                if (c.StartsWith('/')) modele = c; else if (c is "" or "None") return ("", habits);
            }
            static string[] L(UObject x, string n) => x.TryGetValue(out FSoftObjectPath[] l, n) ? [.. l.Select(s => s.AssetPathName.Text is { } t && t.StartsWith('/') ? t : "")] : [];
            var hiver = L(choix, "WinterMaterials"); var bonnes = L(choix, Voulue + "Materials"); if (bonnes.Length == 0) bonnes = L(choix, "SummerMaterials"); if (bonnes.Length == 0) bonnes = L(choix, "SpringMaterials");
            var h = habits.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split('=', 2)).ToDictionary(x => x[0], x => x[1]);
            for (var i = 0; i < Math.Max(bonnes.Length, hiver.Length); i++)
            {
                var n = i.ToString(); var b = i < bonnes.Length ? bonnes[i] : "";
                if (b != "") h[n] = b; else if (i < hiver.Length && hiver[i] != "" && h.GetValueOrDefault(n) == hiver[i]) h.Remove(n); // rien de prevu hors de l'hiver : la matiere d'origine du modele
            }
            return (modele, string.Join('|', h.OrderBy(x => int.TryParse(x.Key, out var k) ? k : int.MaxValue).Select(x => x.Key + "=" + x.Value)));
        }
        catch (Exception e) { Serilog.Log.Warning(e, "Choix de saison illisible : {Nom}", choix.Name); return (modele, habits); }
    }
}
