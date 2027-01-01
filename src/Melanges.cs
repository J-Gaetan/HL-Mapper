using System.Text.RegularExpressions;
using CUE4Parse.UE4.Objects.Core.Math;

namespace HLExtracteur;

/// <summary>
/// Une image posee par-dessus la premiere : mousse, salissure, seconde brique... Son dosage se calcule en chaque point comme dans le jeu :
/// a = Base + Masque × image de masque + Haut × borne(Pente × n + Decalage), n disant si la surface regarde le ciel ;
/// g = Fixe + Poids · couleur peinte sur les sommets ; dosage = borne(Somme ? a + g : a × g).
/// Echelle : repetitions de l'image. Monde : si non nul, l'image est projetee selon la place dans le monde, et couvre tant de metres.
/// Coeur et Bord : velours de la mousse, plus sombre de face et plus clair de biais.
/// </summary>
public sealed record Couche(string Couleur, float[] Teinte, float Delave, float Echelle, float Monde, float[] Poids, float Fixe, float Base, float Masque = 0, float Haut = 0, float Pente = 0, float Decalage = 0, bool Somme = false, float Coeur = 0, float Bord = 0)
{
    public float Dosage(float r, float v, float b, float a, float masque, float n)
    {
        var x = Base + Masque * masque + Haut * Math.Clamp(Pente * n + Decalage, 0, 1); var g = Fixe + Poids[0] * r + Poids[1] * v + Poids[2] * b + Poids[3] * a;
        return Math.Clamp(Somme ? x + g : x * g, 0, 1);
    }

    [System.Text.Json.Serialization.JsonIgnore] public bool Constante => Masque == 0 && Haut == 0 && Poids.All(p => p == 0);
}

/// <summary>Retrouve, dans les reglages d'un materiau, les couches que le jeu melange et la regle de chaque melange. Les regles viennent des programmes du jeu, lus un maitre apres l'autre.</summary>
public static class Melanges
{
    public sealed record Trouve(List<Couche> Couches, string Masque, string Canal, float EchelleMasque, float Monde, float Serre, float[]? Teinte);

    public static Trouve? Lire(Func<string, string> image, Func<string, float, float> nombre, Func<string, FLinearColor?> vecteur, Func<string, bool> actif)
    {
        var l = new List<Couche>(); var (masque, canal, echelleMasque) = ("", "", 1f); float[]? teinte = null;
        float N(string n, float d = 1) => nombre(n, d); string I(params string[] noms) => noms.Select(image).FirstOrDefault(c => c != "") ?? "";
        float[] T(FLinearColor? c, float k = 1) => c is { } x ? [Math.Clamp(x.R * k, 0, 12), Math.Clamp(x.G * k, 0, 12), Math.Clamp(x.B * k, 0, 12)] : [k, k, k];
        float[] P(float r = 0, float v = 0, float b = 0, float a = 0) => [r, v, b, a];
        void Ajouter(Couche c) { if (c.Couleur != "" && l.Count < 2) l.Add(c); }
        // Repetition plus grande que tout ce qui a un sens : un reglage sans rapport.
        static float E(float v) => v is > 0 and <= 80 ? v : 1;
        var serre = N("Tightening", .57f); var monde = 0f; var uv = E(N("UV scale"));

        // Images projetees selon la place dans le monde, seconde couche dosee par une hauteur.
        if (actif("Texture SizeA") && I("Diffuse", "Diffuse A") != "")
        {
            monde = MathF.Ceiling(N("Texture SizeA", 128)) / 100;
            if (I("Diffuse B") is { Length: > 0 } b)
            {
                var (force, c, inverse) = (N("Layer Opcity Multiplier"), 0f, 0f); float k, zero;
                if (actif("Height Strength")) { (masque, canal, c, inverse) = (I("Displacement", "MROH/SROH"), "g", N("Height Strength"), N("Invert Height Map", 0)); k = c * (1 - 2 * inverse); zero = 1 + c * (inverse + N("MaskOffset", 0) * (1 - 2 * inverse) - 1); }
                else
                {
                    (masque, canal, c, inverse) = (I("Displacement", "MROH/SROH"), "g", N("MaskContrast", 0), N("Invert Displacement", 0)); var s = N("Mask Strength");
                    k = s * (1 + 2 * c) * (1 - 2 * inverse); zero = 1 + s * ((1 + 2 * c) * (inverse + N("MaskOffset", 0)) - c - 1);
                }
                Ajouter(new Couche(b, T(null, N("Diffuse Brightness B")), 0, 1, MathF.Ceiling(N("Texture Size B", 128)) / 100, actif("Height Strength") ? P(1) : P(), actif("Height Strength") ? 0 : 1, force * zero, masque == "" ? 0 : force * k));
            }
        }
        // Deux ou trois roches, la premiere selon le modele, les autres selon la place dans le monde.
        else if (actif("C Size") || actif("B Size"))
        {
            (serre, monde) = (.33f, I("Diffuse A Atlas") == "" && actif("A Size") ? MathF.Ceiling(N("A Size", 256)) / 100 : 0);
            void Roche(string x, int rang) { if (I("Diffuse " + x) is not { Length: > 0 } c) return; var k = N($"Mask {x} {(x == "B" ? "c" : "C")}ontrast"); var p = P(); p[rang] = 2 * (1 + 2 * k); Ajouter(new Couche(c, T(null, N($"Diffuse {x} Brightness")), N($"Diffuse {x} Desaturation", 0), 1, MathF.Ceiling(N(x + " Size", 256)) / 100, p, -.5f - 2 * k, 1)); }
            Roche("B", 0); Roche("C", 1);
        }
        // Couche du dessus dosee par la hauteur de la premiere.
        else if (actif("Top Layer Opacity") && I("Diffuse B") is { Length: > 0 } dessus)
        {
            (masque, canal, echelleMasque) = (I("MROH/SROH", "MROH/SROH Map A", "MROH/SROH A"), "a", 1); var (force, c, inverse) = (N("Top Layer Opacity"), N("Height Strength"), N("Invert Height Map", 0));
            Ajouter(new Couche(dessus, T(null, N("Diffuse Brightness B")), 0, E(N("UV scale B")), 0, P(1), 0, force * (1 + c * (inverse - 1)), masque == "" ? 0 : force * c * (1 - 2 * inverse)));
        }
        // Dalles abimees et salies.
        else if (I("Diffuse Damaged", "Dirt Diffuse") != "")
        {
            if (actif("Damage Layer Opacity")) Ajouter(new Couche(I("Diffuse Damaged"), T(null, N("Diffuse Brightness Damaged")), 0, E(N("Damaged UV scale")), 0, P(1), 0, N("Damage Layer Opacity")));
            if (actif("Dirt Layer Opacity")) Ajouter(new Couche(I("Dirt Diffuse"), T(null), 0, E(N("Dirt Tiling")), 0, P(0, 1), 0, N("Dirt Layer Opacity")));
            else if (actif("Height Strength") && I("Dirt Diffuse") != "")
            {
                (masque, canal) = (I("MROH/SROH A", "MROH/SROH"), "a"); var (force, c, inverse) = (N("Layer Opcity Multiplier"), N("Height Strength"), N("Invert Height Map", 0));
                Ajouter(new Couche(I("Dirt Diffuse"), T(null), 0, E(N("Dirt Tiling")), 0, P(1), 0, force * (1 + c * (inverse - 1)), masque == "" ? 0 : force * c * (1 - 2 * inverse)));
            }
        }
        // Falaises : deux pierres dosees par un masque, puis ce qui pousse dessus.
        else if (I("Albedo_Blend") is { Length: > 0 } autre && I("RGBA_Mask") is { Length: > 0 } rvb)
        {
            (masque, canal) = (rvb, "r"); teinte = T(vecteur("DO NOT MODIFY_Base_Tint"));
            Ajouter(new Couche(autre, T(vecteur("DO NOT MODIFY_Blend_Tint")), 0, E(N("TIle_ Mat_Blend")), 0, P(), 1, 0, 1));
        }
        // Seconde brique, seconde ecorce : la ou les sommets sont peints en rouge, ou en vert quand il y a une troisieme couche.
        else if (I("Diffuse B", "Diffuse B Map") is { Length: > 0 } seconde && (actif("Opcity B") || actif("Opacity B") || actif("B_Ammount")))
        {
            var force = N(actif("Opcity B") ? "Opcity B" : "Opacity B"); var e = E(uv * E(N("UV scale B"))); var clair = T(null, N("Diffuse Brightness B"));
            if (actif("B_Ammount"))
            {
                var (b, c) = (N("B_Ammount", .75f), N("WorldLandMask_Contrast", .5f));
                Ajouter(new Couche(seconde, clair, 0, e, 0, P(b * N("Vert Red Strength", 0)), 0, 0, 0, b, c, c * N("WorldLandMask"), true));
            }
            else Ajouter(new Couche(seconde, clair, 0, e, 0, actif("Opcity C") ? P(0, 1) : P(1), 0, force));
        }

        // Mousse et herbe : sur ce qui regarde le ciel, ou la ou les sommets sont peints.
        var (coeur, bord) = (actif("CoreDarkness (S)") ? N("CoreDarkness (S)", .8f) : actif("Core Darkness") ? N("Core Darkness", .8f) : 0, actif("EdgeBrightness (S)") ? N("EdgeBrightness (S)", .8f) : actif("Edge Brightness") ? N("Edge Brightness") : 0);
        var mousse = I("Moss Diffuse", "Moss_Diffuse"); var herbe = I("TopBlend_Albedo");
        var teinteMousse = T(vecteur("Moss Color") ?? vecteur("Moss Color Multiplier"), N("Moss Brightness"));
        if (mousse != "" && actif("Opcity C"))
        {
            var c = vecteur("Layer C Vertex Channel") ?? new FLinearColor(1, 0, 0, 0);
            Ajouter(new Couche(mousse, teinteMousse, 0, E(uv * E(N("UV scale C"))), 0, P(c.R, c.G, c.B), 0, N("Opcity C"), 0, 0, 0, 0, false, coeur, bord));
        }
        else if ((mousse != "" || herbe != "") && (actif("WorldLandMask") || actif("PID_WorldLandMask")))
        {
            var k = N(actif("PID_WorldLandMask") ? "PID_WorldLandMask" : "WorldLandMask", 2); var force = new[] { "TopBlend Opacity", "MossOpacity", "SnowOpacity" }.Where(actif).Select(n => N(n, n == "TopBlend Opacity" ? 0 : 1)).FirstOrDefault(1f);
            var (m, e) = actif("Tiling_1") && mousse != "" ? (100.24f / MathF.Max(.1f, N("Tiling_1", 10)), 1f) : (0f, E(N("TopBlend Tiling")));
            Ajouter(new Couche(mousse != "" ? mousse : herbe, mousse != "" ? teinteMousse : T(vecteur("DO NOT MODIFY_TopBlend_Colour")), 0, e, m, P(0, 0, 0, actif("PID_WorldLandMask") ? 0 : 1), actif("PID_WorldLandMask") ? 1 : 0, 0, 0, force, k + 4, -4, false, mousse != "" ? coeur : 0, mousse != "" ? bord : 0));
        }
        else if (mousse != "" && actif("MossOpacity"))
            Ajouter(new Couche(mousse, teinteMousse, 0, E(N("Moss Tiling", 10)), actif("Moss Texture Size") ? MathF.Ceiling(N("Moss Texture Size", 1024)) / 100 : 0, P(0, 0, 0, 1), 0, N("MossOpacity", 0), 0, 0, 0, 0, false, actif("Moss Texture Size") ? .8f : coeur, actif("Moss Texture Size") ? .8f : bord));
        else if (herbe != "" && I("GrassTopMask") is { Length: > 0 } talus && masque == "")
        {
            (masque, canal) = (talus, "a");
            Ajouter(new Couche(herbe, T(vecteur("DO NOT MODIFY_TopBlend_Colour")), 0, E(N("TopBlend Tiling")), 0, P(), 1, 0, N("GrassTopMask Opacity")));
        }
        if (l.All(c => c.Masque == 0)) (masque, canal) = ("", "");
        l.RemoveAll(c => c.Constante && c.Dosage(1, 1, 1, 1, 0, 0) <= .01f || c.Base == 0 && c.Masque == 0 && c.Haut == 0 && !c.Somme);
        return l.Count == 0 && monde == 0 ? null : new Trouve(l, masque, canal, echelleMasque, monde, Math.Clamp(serre, 0, .57f), teinte);
    }

    /// <summary>La meme matiere, portee par un objet dont la couleur de sommets est partout la meme : code de quatre chiffres, rouge vert bleu alpha.</summary>
    public static Matiere Peindre(Matiere m, string code)
    {
        if (m.Couches is null || code.Length != 4 || !Regex.IsMatch(code, "^[0-9A-Fa-f]{4}$")) return m;
        var c = code.Select(x => Convert.ToInt32(x.ToString(), 16) / 15f).ToArray();
        return Simplifier(m with { Couches = [.. m.Couches.Select(x => x with { Fixe = x.Fixe + x.Poids[0] * c[0] + x.Poids[1] * c[1] + x.Poids[2] * c[2] + x.Poids[3] * c[3], Poids = [0, 0, 0, 0] })] });
    }

    /// <summary>Une couche qui recouvre tout prend la place de la premiere ; une couche qu'on ne voit nulle part disparait.</summary>
    public static Matiere Simplifier(Matiere m)
    {
        if (m.Couches is null) return m;
        var l = m.Couches.ToList();
        for (var i = 0; i < l.Count; i++)
        {
            if (!l[i].Constante) continue;
            var d = l[i].Dosage(0, 0, 0, 0, 0, 0);
            if (d <= .01f) l.RemoveAt(i--);
            else if (d >= .985f) { m = Devenir(m, l[i]); l.RemoveRange(0, i + 1); i = -1; }
        }
        var masque = l.Any(c => c.Masque != 0);
        return m with { Couches = l.Count == 0 ? null : [.. l], Masque = masque ? m.Masque : "", CanalMasque = masque ? m.CanalMasque : "" };
    }

    private static Matiere Devenir(Matiere m, Couche c)
    {
        var velours = c.Coeur + c.Bord > 0 ? 1 - .62f * c.Coeur + .06f * c.Bord : 1; var t = c.Teinte.Select(v => v * velours).ToArray();
        return m with { Couleur = c.Couleur, Teinte = t.All(v => MathF.Abs(v - 1) < .005f) ? null : t, Delave = c.Delave, Echelle = c.Echelle, Monde = c.Monde };
    }

    /// <summary>Une seule image, pour Blender et les vignettes : celle de la couche qu'on voit le plus.</summary>
    public static Matiere Aplatir(Matiere m, float r = 1, float v = 1, float b = 1, float a = 1)
    {
        if (m.Couches is not { } l) return m;
        // Une seconde brique compte des qu'elle domine ; de la mousse, seulement si elle cache tout : la pierre dessous dit mieux ce qu'est l'objet.
        for (var i = 0; i < l.Length; i++) if (l[i].Dosage(r, v, b, a, .5f, .3f) >= (i > 0 || l[i].Haut != 0 || l[i].Coeur + l[i].Bord > 0 ? .9f : .5f)) m = Devenir(m, l[i]);
        return m with { Couches = null, Masque = "", CanalMasque = "" };
    }
}
