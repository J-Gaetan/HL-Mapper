using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using CUE4Parse.UE4.Assets.Exports.Material;
using CUE4Parse.UE4.Assets.Exports.Texture;
using CUE4Parse.UE4.Objects.Core.Math;
using CUE4Parse.UE4.Objects.UObject;

namespace HLExtracteur;

/// <summary>Ce qu'il faut pour montrer un materiau du jeu. Opacite : texture et canal ou lire la transparence. Motif : quatre couleurs (fond, puis rouge, vert et bleu de l'image).</summary>
public sealed record Matiere(string Chemin, string Couleur, string Normale, string Mro, string OrdreMro, string Opacite, string Canal, float[]? Teinte, string Fond, float Seuil, bool DeuxFaces, bool Gris = false, float[]? Iris = null, float[]? Motif = null)
{
    /// <summary>Les arbres lointains, images posees en croix, ont un masque a l'envers : noir la ou il y a l'arbre.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Inverse { get; } = Regex.IsMatch(Opacite, @"/T_CC_\w+_A\.", RegexOptions.IgnoreCase);

    /// <summary>Deux materiaux de meme cle donnent la meme image une fois exportes.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string CleImage => $"c|{Couleur}|{(Fond == "opaque" ? "" : Opacite + Canal)}{(Motif is null ? "" : "|" + Chemin)}";
}

/// <summary>Resout les materiaux du jeu : chaque instance redefinit une partie de son parent.</summary>
public sealed class Matieres(Jeu jeu)
{
    private sealed class Brut
    {
        public readonly Dictionary<string, string> Textures = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, FLinearColor> Couleurs = new(StringComparer.OrdinalIgnoreCase);
        public EBlendMode Fond = EBlendMode.BLEND_Opaque;
        public bool DeuxFaces, Decal;
        public float Seuil = .333f;
    }

    // Noms employes par les materiaux maitres du jeu, du plus sur au moins sur.
    private static readonly string[] NomsCouleur = ["Diffuse Map", "Base color", "Base_Color", "Skin Diffuse", "Diffuse", "Diffuse with alpha", "Diffuse A", "Diffuse A Map", "Albedo_Base", "BaseColor", "Base Color Map", "Albedo", "Object Diffuse",
        "Window_Surface_Diffuse", "WindowDiffuse", "Diffuse Array[0]", "Color Map", "D", "Detail Diffuse", "Diffuse B"];
    private static readonly string[] NomsNormale = ["Normal Map", "Normal", "Normal A", "Normal Map A", "Normal A Map", "Normal_Base", "Object Normal", "Object_Normal", "Window_Surface_Normal", "Normal Array[0]"];
    private static readonly string[] NomsMro = ["MRO Map", "SRO Map", "MROA", "MROA Map", "SROA Map", "SROA", "MRO", "SRO", "MROH/SROH Map A", "SROH A Map", "MROH_Base", "Object MRO/SRO", "MRO Array[0]"];
    private static readonly Regex Couleur = new("diffuse|albedo|base.?colou?r", RegexOptions.IgnoreCase);
    private static readonly Regex Secondaire = new("moss|blend|top|detail|lichen|cavity|interior|fake|subsurface|swatch|noise|snow|winter", RegexOptions.IgnoreCase);

    private readonly ConcurrentDictionary<string, Brut?> _bruts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Matiere> _matieres = new(StringComparer.OrdinalIgnoreCase);

    public Matiere Lire(string chemin) => _matieres.GetOrAdd(chemin, c =>
    {
        var cle = "4:" + c; // a changer quand la lecture des materiaux change
        if (jeu.CoffreMatieres.Lire(cle) is { } garde && System.Text.Json.JsonSerializer.Deserialize<Matiere>(garde) is { } connue) return connue;
        var m = Resoudre(c);
        jeu.CoffreMatieres.Ecrire(cle, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(m));
        return m;
    });

    private Matiere Resoudre(string chemin)
    {
        var b = Heriter(chemin, 0) ?? new Brut();
        string Prendre(string[] noms) => noms.Select(n => b.Textures.GetValueOrDefault(n, "")).FirstOrDefault(c => c != "" && !Vide(c)) ?? "";
        var motif = Motif(b, chemin);
        var couleur = motif is null ? Prendre(NomsCouleur) : b.Textures.GetValueOrDefault("Color Mask", TapisParDefaut);
        if (couleur == "")
            couleur = b.Textures.Where(t => Couleur.IsMatch(t.Key) && !Vide(t.Value)).OrderBy(t => Secondaire.IsMatch(t.Key)).ThenBy(t => t.Key, StringComparer.Ordinal).Select(t => t.Value).FirstOrDefault()
                ?? b.Textures.Values.Where(t => Regex.IsMatch(t, "_(D|BC|Albedo|Color)$", RegexOptions.IgnoreCase) && !Vide(t)).Order(StringComparer.Ordinal).FirstOrDefault() ?? "";
        if (b.Decal && Regex.IsMatch(couleur, @"_(MSK|Masks?)(_\w+)?$", RegexOptions.IgnoreCase)) couleur = ""; // un masque n'est pas une image
        var mro = Prendre(NomsMro);
        var nomMro = b.Textures.Where(t => t.Value == mro).Select(t => t.Key).FirstOrDefault() ?? "";

        var fond = b.Decal ? "decal" : b.Fond switch
        {
            EBlendMode.BLEND_Opaque => "opaque",
            EBlendMode.BLEND_Masked => "masque",
            _ => "transparent",
        };
        // Ombre posee sur l'oeil et cils : des voiles translucides qui, sans les calculs du jeu, cacheraient le regard.
        if (fond == "transparent" && Regex.IsMatch(chemin, "EyeOcclusion|Eyelash|TearLine", RegexOptions.IgnoreCase)) fond = "rien";
        if (chemin.Contains("ShadowCaster", StringComparison.OrdinalIgnoreCase)) fond = "rien"; // ne sert qu'a faire de l'ombre
        // Touffes de poils posees sur le corps : leur couleur vient d'un second depliage. Le corps est deja peint, il suffit.
        if (b.Textures.ContainsKey("TVOA Mask") && b.Textures.ContainsKey("Diffuse_Multiply")) fond = "rien";
        var (opacite, canal) = ("", "");
        if (fond != "opaque")
        {
            // La decoupe est soit une texture a part, soit le canal A de la texture MROA, soit celui de la couleur.
            opacite = b.Textures.Where(t => Regex.IsMatch(t.Key, "opacity|alpha.?mask", RegexOptions.IgnoreCase) && !Vide(t.Value)).Select(t => t.Value).FirstOrDefault() ?? "";
            if (opacite != "") canal = "r";
            else if (b.Textures.GetValueOrDefault("DAO Mask", "") is { Length: > 0 } meches && !Vide(meches)) (opacite, canal) = (meches, "g"); // cheveux : profondeur, alpha, occlusion
            else if (b.Textures.GetValueOrDefault("TVOA Mask", "") is { Length: > 0 } poils && !Vide(poils)) (opacite, canal) = (poils, "a"); // fourrure
            else if (Regex.IsMatch(nomMro, "[MS]ROA", RegexOptions.IgnoreCase) && AvecAlpha(mro)) (opacite, canal) = (mro, "a");
            else if (couleur != "" && AvecAlpha(couleur)) (opacite, canal) = (couleur, "a");
        }
        // Vetements : l'image ne donne que le relief du tissu, en gris ; le jeu y ajoute des etoffes choisies ailleurs.
        var gris = couleur != "" && b.Textures.ContainsKey("Swatch_Diffuse[0]") && EnGris(couleur);
        return new Matiere(chemin, couleur, Prendre(NomsNormale), mro, (Regex.Match(mro[(mro.LastIndexOf('.') + 1)..] + " " + nomMro, "[MS]RO", RegexOptions.IgnoreCase) is { Success: true } o ? o.Value.ToUpperInvariant() : "MRO"),
            opacite, canal, Teinte(b) ?? (gris ? Etoffe(chemin) : couleur == "" ? Cheveux(b) : null), fond, b.Seuil, b.DeuxFaces, gris, Iris(b), motif);
    }

    private const string TapisParDefaut = "/Game/Environment/Hogwarts/Meshes/Props/Rugs/Textures/T_Circular_Rug_01_MSK.T_Circular_Rug_01_MSK";

    /// <summary>Tapis : l'image n'est qu'un plan de coloriage, chaque tapis a ses quatre couleurs.</summary>
    private static float[]? Motif(Brut b, string chemin) => b.Couleurs.ContainsKey("Color 1") && b.Couleurs.ContainsKey("color 2") && (b.Textures.ContainsKey("Color Mask") || chemin.Contains("/Rugs/", StringComparison.OrdinalIgnoreCase))
        ? [.. Enumerable.Range(1, 4).SelectMany(i => b.Couleurs.TryGetValue($"color {i}", out var c) ? new[] { c.R, c.G, c.B } : [1, 1, 1]).Select(v => Math.Clamp(v, 0, 1))] : null;

    private static float[]? Teinte(Brut b)
    {
        foreach (var nom in new[] { "Diffuse Color Multiplier", "Leaf Color Tint", "D_Tint" })
            if (b.Couleurs.TryGetValue(nom, out var c) && c.R + c.G + c.B is > .05f and < 2.95f) return [Math.Clamp(c.R, 0, 1), Math.Clamp(c.G, 0, 1), Math.Clamp(c.B, 0, 1)];
        return null;
    }

    private bool EnGris(string texture)
    {
        try { return Texture(texture)?.Format is EPixelFormat.PF_BC4 or EPixelFormat.PF_G8; }
        catch (Exception e) { Serilog.Log.Warning(e, "Texture illisible : {Chemin}", texture); return false; }
    }

    private static readonly int[] Etoffes = [0x5a3b47, 0x2f3d55, 0x2f4a3c, 0x5b4632, 0x55565c, 0x6a2f33, 0x7d6434, 0x2e5560];
    /// <summary>Une couleur d'etoffe plausible, toujours la meme pour un vetement donne. Les uniformes d'eleves sont sombres.</summary>
    private static float[] Etoffe(string chemin)
    {
        var n = 0; foreach (var c in chemin) n = (n * 31 + c) & 0xffff;
        var t = chemin.Contains("StuUni", StringComparison.OrdinalIgnoreCase) ? 0x3c3d46 : Etoffes[n % Etoffes.Length];
        return [Lineaire(t >> 16), Lineaire(t >> 8), Lineaire(t)];
        static float Lineaire(int v) => MathF.Pow((v & 255) / 255f, 2.2f);
    }

    private static float[]? Iris(Brut b) => b.Couleurs.TryGetValue("Iris Color A", out var a) ? [a.R, a.G, a.B] : null;

    /// <summary>Les cheveux n'ont pas d'image : une couleur a la racine, une a la pointe.</summary>
    private static float[]? Cheveux(Brut b) => b.Couleurs.TryGetValue("RootColor", out var r) && b.Couleurs.TryGetValue("TipColor", out var p)
        ? [Math.Clamp((r.R + p.R) / 2, .01f, 1), Math.Clamp((r.G + p.G) / 2, .01f, 1), Math.Clamp((r.B + p.B) / 2, .01f, 1)] : null;

    /// <summary>Textures unies que le jeu met quand il n'y a rien a montrer.</summary>
    private static bool Vide(string chemin) => Regex.IsMatch(chemin, @"/(base_|T_Blank|T_cm_Blank|T_Default|Default)[^/]*$", RegexOptions.IgnoreCase);

    private bool AvecAlpha(string texture)
    {
        try { return Texture(texture)?.Format is EPixelFormat.PF_DXT5 or EPixelFormat.PF_BC7 or EPixelFormat.PF_B8G8R8A8 or EPixelFormat.PF_DXT3; }
        catch (Exception e) { Serilog.Log.Warning(e, "Texture illisible : {Chemin}", texture); return false; }
    }

    public UTexture2D? Texture(string chemin) => jeu.Objet(chemin) as UTexture2D;

    private Brut? Heriter(string chemin, int profondeur)
    {
        if (chemin == "" || profondeur > 12) return null;
        if (_bruts.TryGetValue(chemin, out var connu)) return connu;
        Brut? b = null;
        try
        {
            switch (jeu.Objet(chemin))
            {
                case UMaterialInstanceConstant mi:
                    var parent = Heriter(mi.Parent is null ? "" : Jeu.CheminAsset(mi.Parent), profondeur + 1);
                    b = Copier(parent);
                    foreach (var t in mi.TextureParameterValues)
                        if (t.ParameterValue is { IsNull: false } p && Jeu.CheminAsset(p) is { Length: > 0 } c) b.Textures[t.Name] = c;
                    foreach (var v in mi.VectorParameterValues)
                        if (v.ParameterValue is { } c) b.Couleurs[v.Name] = c;
                    if (mi.BasePropertyOverrides is { } r)
                    {
                        if (r.bOverride_BlendMode || parent is null) b.Fond = r.BlendMode;
                        if (r.bOverride_TwoSided || parent is null) b.DeuxFaces = r.TwoSided;
                        if (r.bOverride_OpacityMaskClipValue) b.Seuil = r.OpacityMaskClipValue;
                    }
                    break;
                case UMaterial m:
                    b = new Brut { Fond = m.BlendMode, DeuxFaces = m.TwoSided, Seuil = m.OpacityMaskClipValue, Decal = m.MaterialDomain == EMaterialDomain.MD_DeferredDecal };
                    break;
            }
        }
        catch (Exception e) { Serilog.Log.Warning(e, "Materiau illisible : {Chemin}", chemin); }
        _bruts[chemin] = b;
        return b;
    }

    private static Brut Copier(Brut? de)
    {
        var b = new Brut();
        if (de is null) return b;
        (b.Fond, b.DeuxFaces, b.Decal, b.Seuil) = (de.Fond, de.DeuxFaces, de.Decal, de.Seuil);
        foreach (var (k, v) in de.Textures) b.Textures[k] = v;
        foreach (var (k, v) in de.Couleurs) b.Couleurs[k] = v;
        return b;
    }
}
