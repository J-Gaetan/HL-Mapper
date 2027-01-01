using CUE4Parse.UE4.Objects.Core.Math;

namespace HLExtracteur;

/// <summary>
/// Les portes du jeu ont une classe d'origine ecrite en C++, « Door », qui tourne le battant et son cadre d'un quart de tour.
/// Les fichiers n'en disent rien, puisque c'est la valeur par defaut : sans cette reprise, chaque porte serait en travers du mur.
/// Verifie sur les 45 portes doubles du jeu, dont les deux battants ne se rejoignent qu'ainsi.
/// </summary>
public static class Portes
{
    private static readonly HashSet<string> Classes = ["BP_Door_Template_C", "BP_Door_Template_Inside_Outside_C", "BP_PearDoor_C", "BP_ClockTower_Door_C"];
    private static readonly FTransform Quart = new(new FRotator(0, -90, 0), FVector.ZeroVector, FVector.OneVector);

    public static Contenu Redresser(Contenu c)
    {
        for (var i = 0; i < c.Morceaux.Count; i++)
        {
            var m = c.Morceaux[i];
            if (!Classes.Contains(m.Classe)) continue;
            var (a, b) = (Niveau.Norme(m.Monde.Rotation), Niveau.Norme(m.Ancre.Rotation));
            if (MathF.Abs(a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W) < .9999f) continue; // le niveau dit lui-meme comment cette piece est tournee
            c.Morceaux[i] = m with { Monde = Niveau.Fois(Quart, m.Monde) };
        }
        return c;
    }
}
