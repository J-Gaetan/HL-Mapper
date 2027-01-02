using CUE4Parse_Conversion.Textures;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using CUE4Parse.UE4.Assets.Exports.Material;
using CUE4Parse.UE4.Assets.Exports.Material.Parameters;
using CUE4Parse.UE4.Assets.Exports.Texture;
using CUE4Parse.UE4.Assets.Objects;
using CUE4Parse.UE4.Objects.Core.Math;
using CUE4Parse.UE4.Objects.UObject;

namespace HLExtracteur;

/// <summary>Ce qu'il faut pour montrer un materiau du jeu. Echelle : combien de fois l'image se repete. Force : multiplie la transparence. Cadre : partie de l'image a montrer (debut et taille). Rond : s'efface vers les bords. Delave : part de gris ajoutee, negative pour des couleurs plus vives. Opacite : texture et canal ou lire la transparence. Motif : quatre couleurs (fond, puis rouge, vert et bleu de l'image).</summary>
public sealed record Matiere(string Chemin, string Couleur, string Normale, string Mro, string OrdreMro, string Opacite, string Canal, float[]? Teinte, string Fond, float Seuil, bool DeuxFaces, bool Gris = false, float[]? Iris = null, float[]? Motif = null, float Echelle = 1, float Delave = 0, float Force = 1, float[]? Cadre = null, bool Rond = false, Couche[]? Couches = null, string Masque = "", string CanalMasque = "", float EchelleMasque = 1, float Monde = 0, float Serre = .57f, bool Allee = false)
{
    /// <summary>Les arbres lointains, images posees en croix, ont un masque a l'envers : noir la ou il y a l'arbre.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Inverse { get; } = Regex.IsMatch(Opacite, @"/T_CC_\w+_A\.", RegexOptions.IgnoreCase);

    /// <summary>Deux materiaux de meme cle donnent la meme image une fois exportes.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string CleImage => $"c|{Couleur}|{(Fond == "opaque" ? "" : Opacite + Canal)}{(Motif is null && !Peinte ? "" : "|" + Chemin)}";

    /// <summary>Plus claire que son image, ou delavee : Blender ne sait pas le regler, la couleur est alors mise dans l'image.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Peinte => Couleur != "" && Motif is null && !Gris && (Cadre is not null || Delave != 0 || Teinte?.Any(v => v > 1) == true);
}

/// <summary>Resout les materiaux du jeu : chaque instance redefinit une partie de son parent.</summary>
public sealed class Matieres(Jeu jeu)
{
    public Jeu Jeu => jeu;

    private sealed class Brut
    {
        public readonly Dictionary<string, string> Textures = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, FLinearColor> Couleurs = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Ce que dit le materiau maitre quand personne ne le redefinit, et les images qu'il emploie sans leur donner de nom.</summary>
        public Dictionary<string, string> TexturesMaitre = [];
        public Dictionary<string, FLinearColor> CouleursMaitre = [];
        public List<string> Anonymes = [];
        public readonly Dictionary<string, float> Nombres = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, float> NombresMaitre = [];
        public readonly Dictionary<string, bool> Choix = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Ce que le materiau compile emploie vraiment : un reglage ecrit mais absent d'ici est sans effet. Null : inconnu.</summary>
        public HashSet<string>? Utiles;
        public EBlendMode Fond = EBlendMode.BLEND_Opaque;
        public bool DeuxFaces, Decal;
        public string Maitre = "";
        public float Seuil = .333f;
    }

    // Noms employes par les materiaux maitres du jeu, du plus sur au moins sur.
    private static readonly string[] NomsCouleur = ["Diffuse Map", "Base color", "Difuse", "Difuse_1", "Defuse", "ALB_TXTR", "Base_Diffuse", "Diffuse A Atlas", "Base_Color", "Skin Diffuse", "Diffuse", "Diffuse with alpha", "Diffuse A", "Diffuse A Map", "Albedo_Base", "BaseColor", "Base Color Map", "Albedo", "Object Diffuse",
        "Window_Surface_Diffuse", "WindowDiffuse", "Exterior Base", "RenderTarget", "Top Layer Base Color", "Lamp", "Diffuse Array[0]", "Color Map", "D", "Detail Diffuse", "Diffuse B", "Path D"];
    private static readonly string[] NomsNormale = ["Normal Map", "Normal", "Normal A", "Normal Map A", "Normal A Map", "Normal_Base", "Object Normal", "Object_Normal", "Window_Surface_Normal", "Normal Array[0]"];
    private static readonly string[] NomsMro = ["MRO Map", "SRO Map", "MROA", "MROA Map", "SROA Map", "SROA", "MRO", "SRO", "MROH/SROH Map A", "SROH A Map", "MROH_Base", "Object MRO/SRO", "MRO Array[0]"];
    private static readonly Regex Couleur = new("diffuse|albedo|base.?colou?r", RegexOptions.IgnoreCase);
    private static readonly Regex Secondaire = new("moss|blend|top|detail|lichen|cavity|interior|fake|subsurface|swatch|noise|snow|winter", RegexOptions.IgnoreCase);

    private readonly ConcurrentDictionary<string, Brut?> _bruts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Matiere> _matieres = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>"chemin#F0A8" : la matiere sur un objet peint d'une seule couleur, quatre chiffres pour rouge, vert, bleu et alpha.</summary>
    public Matiere Lire(string chemin) => Perso.Est(chemin) ? jeu.Perso.Matiere(chemin.Split('#', '@')[0]) : _matieres.GetOrAdd(chemin, c => // les tiennes peuvent changer d'une minute a l'autre : jamais gardees
    {
        if (c.IndexOf('#') is >= 0 and var diese) return Melanges.Peindre(Lire(c[..diese]), c[(diese + 1)..]);
        if (c.IndexOf('@') is >= 0 and var a) // une image parmi celles d'un materiau qui en range des dizaines : voir Section.Ranger
        {
            var b = Heriter(c[..a], 0); var nom = $"Base Color Array[{c[(a + 1)..]}]"; var image = b?.Textures.GetValueOrDefault(nom) ?? b?.TexturesMaitre.GetValueOrDefault(nom) ?? "";
            return image == "" || Vide(image) ? new Matiere(c, "", "", "", "MRO", "", "", null, "rien", .333f, false) : new Matiere(c, image, "", "", "MRO", AvecAlpha(image) ? image : "", "a", null, AvecAlpha(image) ? "masque" : "opaque", b!.Seuil > 0 ? b.Seuil : .333f, true);
        }
        if (Section.Range(c)) return new Matiere(c, "", "", "", "MRO", "", "", null, "rien", .333f, false); // sans numero, on ne sait pas quelle image
        var cle = "8:" + c; // a changer quand la lecture des materiaux change
        if (jeu.CoffreMatieres.Lire(cle) is { } garde && System.Text.Json.JsonSerializer.Deserialize<Matiere>(garde) is { } connue) return connue;
        var m = Resoudre(c);
        jeu.CoffreMatieres.Ecrire(cle, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(m));
        return m;
    });

    /// <summary>Vrai si on sait deja que cette matiere n'a qu'une image.</summary>
    public bool Simple(string chemin) => _matieres.TryGetValue(chemin, out var m) && m.Couches is null;

    private static readonly Regex JamaisVue = new(@"(^|_)(Invisible|Null|ShadowProxy|ShadowCaster|SunBlocker|WaterOccluder|ClothSim|SkyCard|PortalRefr|RadialMotionBlur|Godrays?\w*|FogSheet\w*|AnteFogSheet|VolFog\w*|FakeVolumeFog|FakeFog\w*|DepthLight\w*|PensieveLightWall\w*|TransOrange|\w*Skybox\w*|NoiseFog\w*|EyeOcclusion|Eye_Occlusion|EyeAO|Eyelash\w*|TearLine)(_|$)", RegexOptions.IgnoreCase);
    private static readonly Regex Accessoire = new("noise|mask|distor|detail|emis|moss|lichen|cavity|topgrass|topblend|ground|wind|foam|rain|dissolve|erosion|gradient|swatch|normal|dirt|glow|flow|caustic", RegexOptions.IgnoreCase);
    private static readonly string[] Multiplie = ["Diffuse Tint", "DiffuseTint", "Albedo_Tint", "Diffuse Color Multiplier", "Leaf Color Tint", "Leaf Color", "Leaf Colorization", "D_Tint", "Color Tint", "DO NOT MODIFY_Base_Tint", "Diffuese_Color_Tint", "Diffuse Color", "Base Color Tint", "Diffuse Adjuster"];
    private static readonly string[] Eclaire = ["Diffuse Brightness", "Diffuse Brightness A", "Diffuse A Brightness", "Base Color Brightness", "D_Brightness"];
    private static readonly string[] Delavent = ["Diffuse Desaturation", "Diffuse Desaturation A", "Diffuse A Desaturation", "Desaturation", "D_Desaturation"];
    private static readonly string[] Transparait = ["Opacity Global", "Opacity_Multiplier", "Opacity", "Alpha strength", "Base Opacity"];
    private static readonly string[] Unies = ["Base Color", "BaseColor", "Diffuse Color", "Surface Color", "Content Color", "Color", "Colour", "Diffuse Tint", "Tint", "color1", "Foliage_General_Colour", "Color Glass", "GlassColor_Center"];

    private Matiere Resoudre(string chemin)
    {
        if (Tableaux.Lire(chemin) is var (cotes, numero, toile))
            return new Matiere(chemin, toile, "", "", "MRO", "", "", null, "opaque", .333f, false, Cadre: [(float) (numero % cotes) / cotes, (float) (numero / cotes) / cotes, 1f / cotes, 1f / cotes]);
        var b = Heriter(chemin, 0) ?? new Brut();
        // Seul compte ce que le materiau compile emploie : beaucoup de reglages ecrits dans les fichiers sont des restes sans effet.
        bool Actif(string nom) => b.Utiles is null || b.Utiles.Contains(nom);
        var textures = new Dictionary<string, string>(b.Utiles is null ? [] : b.TexturesMaitre, StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in b.Textures) textures[k] = v;
        foreach (var k in textures.Keys.Where(k => !Actif(k)).ToList()) textures.Remove(k);
        float Nombre(string nom, float defaut) => !Actif(nom) ? defaut : b.Nombres.TryGetValue(nom, out var v) || b.NombresMaitre.TryGetValue(nom, out v) ? v : defaut;
        FLinearColor? Vecteur(string nom) => !Actif(nom) ? null : b.Couleurs.TryGetValue(nom, out var v) || b.Utiles is not null && b.CouleursMaitre.TryGetValue(nom, out v) ? v : null;
        string Prendre(string[] noms) => noms.Select(n => textures.GetValueOrDefault(n, "")).FirstOrDefault(c => c != "" && !Vide(c)) ?? "";
        static string Nu(string c) => c[(c.LastIndexOf('.') + 1)..];
        var motif = Motif(b, chemin);
        // Une image de salissure peut servir de premiere couche a un mur : ce n'est pas elle qu'on voit, mais ce qu'elle salit.
        bool Montrable(string c) => c != "" && !Vide(c) && (b.Decal || !Regex.IsMatch(Nu(c), "Decal_Soot", RegexOptions.IgnoreCase));
        var couleur = motif is null ? NomsCouleur.Select(n => textures.GetValueOrDefault(n, "")).FirstOrDefault(Montrable) ?? "" : b.Textures.GetValueOrDefault("Color Mask", TapisParDefaut);
        if (couleur == "")
            couleur = textures.Where(t => Couleur.IsMatch(t.Key) && Montrable(t.Value)).OrderBy(t => Secondaire.IsMatch(t.Key)).ThenBy(t => t.Key, StringComparer.Ordinal).Select(t => t.Value).FirstOrDefault()
                ?? textures.Where(t => Regex.IsMatch(t.Value, "_(D|BC|Albedo|Color)$", RegexOptions.IgnoreCase) && Montrable(t.Value) && !Accessoire.IsMatch(t.Key) && !Nu(t.Value).StartsWith("VFX_T_", StringComparison.OrdinalIgnoreCase)).Select(t => t.Value).Order(StringComparer.Ordinal).FirstOrDefault()
                ?? b.Anonymes.Where(t => Regex.IsMatch(t, @"_(D|DA|BC|Albedo|Color)$", RegexOptions.IgnoreCase) && Montrable(t) && !Regex.IsMatch(Nu(t), "^(VFX_T_|T_Forageable_Horklump_Gradient|T_ColorNoise|T_Cairn_Moss|Mix_|T_Noise)", RegexOptions.IgnoreCase)).FirstOrDefault() ?? "";
        if (b.Decal && Regex.IsMatch(couleur, @"_(MSK|Masks?)(_\w+)?$", RegexOptions.IgnoreCase)) couleur = ""; // un masque n'est pas une image
        var mro = Prendre(NomsMro);
        var nomMro = textures.Where(t => t.Value == mro).Select(t => t.Key).FirstOrDefault() ?? "";

        var fond = b.Decal ? "decal" : b.Fond switch
        {
            EBlendMode.BLEND_Opaque => "opaque",
            EBlendMode.BLEND_Masked => "masque",
            _ => "transparent",
        };
        // Flaques et traces d'humidite : le jeu n'y change que la brillance, jamais la couleur.
        if (fond == "decal" && couleur == "") fond = "rien";
        // Ce qui n'est fait que d'ombre, de brume ou de lueur calculee : sans ces calculs, ce serait une vitre ou un bloc gris au milieu du decor.
        if (fond == "transparent" && Regex.IsMatch(chemin, "EyeOcclusion|Eyelash|TearLine", RegexOptions.IgnoreCase) || JamaisVue.IsMatch(Nu(chemin)) || couleur == "" && JamaisVue.IsMatch(b.Maitre)) fond = "rien";
        // Touffes de poils posees sur le corps : leur couleur vient d'un second depliage. Le corps est deja peint, il suffit.
        if (b.Textures.ContainsKey("TVOA Mask") && b.Textures.ContainsKey("Diffuse_Multiply")) fond = "rien";
        var (opacite, canal) = ("", "");
        if (fond != "opaque")
        {
            // La decoupe est soit une texture a part, soit le canal A de la texture MROA, soit celui de la couleur.
            opacite = textures.Where(t => Regex.IsMatch(t.Key, "opacity|alpha.?mask", RegexOptions.IgnoreCase) && !Vide(t.Value)).Select(t => t.Value).FirstOrDefault() ?? "";
            if (opacite != "") canal = "r";
            else if (b.Textures.GetValueOrDefault("DAO Mask", "") is { Length: > 0 } meches && !Vide(meches)) (opacite, canal) = (meches, "g"); // cheveux : profondeur, alpha, occlusion
            else if (b.Textures.GetValueOrDefault("TVOA Mask", "") is { Length: > 0 } poils && !Vide(poils)) (opacite, canal) = (poils, "a"); // fourrure
            // Certains feuillages gardent leur decoupe avec la couleur, et autre chose dans l'alpha de l'image de surface : seule une vraie decoupe a des trous.
            else if (Regex.IsMatch(nomMro, "[MS]ROA", RegexOptions.IgnoreCase) && AvecAlpha(mro) && (Troue(mro) || couleur == "" || !AvecAlpha(couleur) || !Troue(couleur))) (opacite, canal) = (mro, "a");
            else if (couleur != "" && AvecAlpha(couleur)) (opacite, canal) = (couleur, "a");
        }
        // Vetements : l'image ne donne que le relief du tissu, en gris ; le jeu y ajoute des etoffes choisies ailleurs.
        var gris = couleur != "" && b.Textures.ContainsKey("Swatch_Diffuse[0]") && EnGris(couleur);
        // Chemins imprimes dans le sol : une terre etalee sur le monde, la forme du chemin a part, et la peinture des sommets qui l'efface aux deux bouts.
        float[]? chemise = null; var (allee, etale) = (Sol.EstPeauDeChemin(chemin), 0f);
        if (allee)
        {
            fond = "decal";
            if (b.Maitre.Contains("Simple", StringComparison.OrdinalIgnoreCase)) couleur = textures.GetValueOrDefault("Albedo", couleur); // ornieres : l'image a sa propre decoupe
            else if (b.Maitre.Contains("SingleLayer", StringComparison.OrdinalIgnoreCase)) (couleur, opacite, canal, etale) = (textures.GetValueOrDefault("Albedo", couleur), "", "", 4); // traces de pas, legeres
            else if (textures.GetValueOrDefault("Path_Shape_Mask", "") is { Length: > 0 } trace) (opacite, canal, couleur, etale, chemise) = (trace, "r", textures.GetValueOrDefault("Base_Colour", couleur), 2, Vecteur("Path_Tint") is { } c ? [c.R, c.G, c.B] : null);
            else (couleur, opacite, canal, etale) = (textures.GetValueOrDefault("Path D", couleur), textures.GetValueOrDefault("Path_Mask", b.TexturesMaitre.GetValueOrDefault("Path_Mask", "")), "r", 1 / Math.Clamp(Nombre("Path Tile", .2f), .05f, 1));
        }
        var rond = fond == "decal" && opacite == "" && (b.Utiles?.Contains("Radial size") == true || b.Utiles?.Contains("Radial_gradient_position") == true);
        var force = allee ? b.Maitre.Contains("SingleLayer", StringComparison.OrdinalIgnoreCase) ? .55f : 1 : fond is "decal" or "transparent" ? Math.Clamp(Transparait.Aggregate(1f, (x, n) => x * Nombre(n, 1)), 0, 1.5f) : 1;
        // L'image est ensuite teintee, eclaircie, delavee et repetee par les reglages du materiau.
        var (teinte, echelle, delave) = ((float[]?) null, 1f, 0f);
        if (couleur != "" && motif is null && !gris)
        {
            var (r, v, l) = (1f, 1f, 1f);
            foreach (var n in Multiplie) if (Vecteur(n) is { } c && c.R + c.G + c.B > .01f) (r, v, l) = (r * c.R, v * c.G, l * c.B);
            // Deux teintes de la meme roche, que le jeu melange selon l'endroit : on prend le milieu.
            if (Vecteur("DO NOT MODIFY_Base_Tint") is { } t1 && Vecteur("DO NOT MODIFY_Blend_Tint") is { } t2) (r, v, l) = (r * (t1.R + t2.R) / 2 / MathF.Max(t1.R, .01f), v * (t1.G + t2.G) / 2 / MathF.Max(t1.G, .01f), l * (t1.B + t2.B) / 2 / MathF.Max(t1.B, .01f));
            foreach (var n in Eclaire) if (Nombre(n, 1) is > 0 and var k) (r, v, l) = (r * k, v * k, l * k);
            if (MathF.Abs(r - 1) + MathF.Abs(v - 1) + MathF.Abs(l - 1) > .01f) teinte = [Math.Clamp(r, 0, 12), Math.Clamp(v, 0, 12), Math.Clamp(l, 0, 12)];
            delave = Math.Clamp(1 - (1 - Delavent.Aggregate(0f, (x, n) => x != 0 ? x : Nombre(n, 0))) * Nombre("Saturation", 1), -1, 1);
            var nom = textures.FirstOrDefault(t => t.Value == couleur).Key ?? "";
            echelle = nom == "Albedo_Base" ? Nombre("Tiling_Base", 1) : Nombre("UV scale", 1) * (nom is "Diffuse A" or "Diffuse A Map" or "Detail Diffuse A" ? Nombre("UV scale A", 1) : nom is "Diffuse B" or "Diffuse B Map" ? Nombre("UV scale B", 1) : 1);
            if (echelle is <= 0 or > 60) echelle = 1;
            teinte = chemise ?? teinte;
        }
        else if (gris) teinte = Etoffe(chemin);
        else if (couleur == "") teinte = Cheveux(b) ?? Unies.Select(n => Vecteur(n) is { } c && c.R + c.G + c.B > .002f ? new[] { Math.Clamp(c.R, 0, 1), Math.Clamp(c.G, 0, 1), Math.Clamp(c.B, 0, 1) } : null).FirstOrDefault(c => c is not null);
        // Le jeu melange souvent plusieurs images : on garde ses regles.
        var melange = couleur == "" || motif is not null || gris || fond is "rien" or "decal" ? null : Melanges.Lire(n => textures.GetValueOrDefault(n, "") is { } c && c != "" && !Vide(c) ? c : "", Nombre, Vecteur, Actif);
        if (melange?.Teinte is { } propre) teinte = propre.All(v => MathF.Abs(v - 1) < .005f) ? null : propre;
        if (melange?.Monde > 0) echelle = 1;
        return new Matiere(chemin, couleur, Prendre(NomsNormale), mro, (Regex.Match(mro[(mro.LastIndexOf('.') + 1)..] + " " + nomMro, "[MS]RO", RegexOptions.IgnoreCase) is { Success: true } o ? o.Value.ToUpperInvariant() : "MRO"),
            opacite, canal, teinte, fond, b.Seuil > 0 ? b.Seuil : .333f, b.DeuxFaces, gris, Iris(b), motif, echelle, delave, force, null, rond,
            melange is { Couches.Count: > 0 } ? [.. melange.Couches] : null, melange?.Masque ?? "", melange?.Canal ?? "", melange?.EchelleMasque ?? 1, allee ? etale : melange?.Monde ?? 0, allee ? 0 : melange?.Serre ?? .57f, allee);
    }

    private const string TapisParDefaut = "/Game/Environment/Hogwarts/Meshes/Props/Rugs/Textures/T_Circular_Rug_01_MSK.T_Circular_Rug_01_MSK";

    /// <summary>Tapis : l'image n'est qu'un plan de coloriage, chaque tapis a ses quatre couleurs.</summary>
    private static float[]? Motif(Brut b, string chemin) => b.Couleurs.ContainsKey("Color 1") && b.Couleurs.ContainsKey("color 2") && (b.Textures.ContainsKey("Color Mask") || chemin.Contains("/Rugs/", StringComparison.OrdinalIgnoreCase))
        ? [.. Enumerable.Range(1, 4).SelectMany(i => b.Couleurs.TryGetValue($"color {i}", out var c) ? new[] { c.R, c.G, c.B } : [1, 1, 1]).Select(v => Math.Clamp(v, 0, 1))] : null;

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

    /// <summary>L'alpha de cette image a-t-il des zones vides ?</summary>
    private bool Troue(string texture)
    {
        try
        {
            if (Texture(texture)?.Decode(128) is not { } t || t.PixelFormat is not (EPixelFormat.PF_R8G8B8A8 or EPixelFormat.PF_B8G8R8A8)) return true;
            var (vides, n) = (0, t.Width * t.Height); for (var i = 0; i < n; i++) if (t.Data[i * 4 + 3] < 50) vides++;
            return vides > n / 100;
        }
        catch (Exception e) { Serilog.Log.Debug(e, "Texture illisible : {Chemin}", texture); return true; }
    }

    public UTexture2D? Texture(string chemin) => jeu.Objet(chemin) as UTexture2D;

    /// <summary>Pour la mise au point : d'ou vient un materiau, et ce qu'il donne.</summary>
    public string Lignee(string chemin)
    {
        var l = new List<string>(); var c = chemin;
        for (var n = 0; n < 12 && c != ""; n++) { l.Add(c[(c.LastIndexOf('.') + 1)..]); try { c = jeu.Objet(c) is UMaterialInstanceConstant { Parent: { } p } ? Jeu.CheminAsset(p) : ""; } catch { break; } }
        var b = Heriter(chemin, 0); return string.Join(" < ", l) + "\t" + (b is null ? "" : string.Join(" ; ", b.Textures.Select(t => $"{t.Key}={t.Value[(t.Value.LastIndexOf('.') + 1)..]}")) + " // " + string.Join(" ; ", b.Couleurs.Select(t => $"{t.Key}={t.Value.R:0.##},{t.Value.G:0.##},{t.Value.B:0.##}"))
            + " MAITRE " + string.Join(" ; ", b.TexturesMaitre.Select(t => $"{t.Key}={t.Value[(t.Value.LastIndexOf('.') + 1)..]}")) + " // " + string.Join(" ; ", b.CouleursMaitre.Select(t => $"{t.Key}={t.Value.R:0.##},{t.Value.G:0.##},{t.Value.B:0.##}")) + " SANS NOM " + string.Join(" ; ", b.Anonymes.Except(b.TexturesMaitre.Values).Select(t => t[(t.LastIndexOf('.') + 1)..]))
            + "\t" + string.Join(" ; ", b.Nombres.Select(t => FormattableString.Invariant($"{t.Key}={t.Value:0.####}|{(b.NombresMaitre.TryGetValue(t.Key, out var d) ? d : float.NaN):0.####}"))) + " // " + string.Join(" ; ", b.Choix.Select(t => $"{t.Key}={t.Value}")) + "\t" + (b.Utiles is null ? "?" : string.Join(" ; ", b.Utiles)));
    }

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
                    b.Utiles = Employes(mi) ?? b.Utiles;
                    foreach (var t in mi.TextureParameterValues)
                        if (t.ParameterValue is { IsNull: false } p && Jeu.CheminAsset(p) is { Length: > 0 } c) b.Textures[t.Name] = c;
                    foreach (var v in mi.VectorParameterValues)
                        if (v.ParameterValue is { } c) b.Couleurs[v.Name] = c;
                    foreach (var v in mi.ScalarParameterValues) b.Nombres[v.Name] = v.ParameterValue;
                    foreach (var v in mi.StaticParameters?.StaticSwitchParameters ?? []) if (v.bOverride) b.Choix[v.ParameterInfo.Name.Text] = v.Value;
                    if (mi.BasePropertyOverrides is { } r)
                    {
                        if (r.bOverride_BlendMode || parent is null) b.Fond = r.BlendMode;
                        if (r.bOverride_TwoSided || parent is null) b.DeuxFaces = r.TwoSided;
                        if (r.bOverride_OpacityMaskClipValue) b.Seuil = r.OpacityMaskClipValue;
                    }
                    break;
                case UMaterial m:
                    b = new Brut { Fond = m.BlendMode, DeuxFaces = m.TwoSided, Seuil = m.OpacityMaskClipValue, Decal = m.MaterialDomain == EMaterialDomain.MD_DeferredDecal };
                    Maitre(m, b);
                    b.Utiles = Employes(m);
                    b.Maitre = m.Name;
                    break;
            }
        }
        catch (Exception e) { Serilog.Log.Warning(e, "Materiau illisible : {Chemin}", chemin); }
        _bruts[chemin] = b;
        return b;
    }

    /// <summary>Un materiau maitre garde la liste de ses reglages et leur valeur d'origine : sans elle, tout ce qui n'est pas redefini serait inconnu.</summary>
    private static void Maitre(UMaterial m, Brut b)
    {
        b.Anonymes = m.ReferencedTextures.Where(t => t is { IsNull: false }).Select(t => Jeu.CheminAsset(t!)).Where(t => t != "").Distinct().ToList();
        if (m.CachedExpressionData?.TryGetValue(out FStructFallback p, "Parameters") != true || !p.TryGetAllValues(out FStructFallback[] noms, "RuntimeEntries")) return;
        string[] Noms(int i) => i < noms.Length && noms[i].TryGetValue(out FMaterialParameterInfo[] l, "ParameterInfos") ? [.. l.Select(x => x.Name.Text)] : [];
        if (p.TryGetValue(out float[] nombres, "ScalarValues")) foreach (var (n, c) in Noms(0).Zip(nombres)) b.NombresMaitre[n] = c;
        if (p.TryGetValue(out FLinearColor[] couleurs, "VectorValues")) foreach (var (n, c) in Noms(1).Zip(couleurs)) b.CouleursMaitre[n] = c;
        if (p.TryGetValue(out FPackageIndex[] textures, "TextureValues")) foreach (var (n, t) in Noms(2).Zip(textures)) if (t is { IsNull: false } && Jeu.CheminAsset(t) is { Length: > 0 } c) b.TexturesMaitre[n] = c;
    }

    private static HashSet<string>? Employes(UMaterialInterface m)
    {
        var u = m.LoadedMaterialResources?.Select(r => (r.LoadedShaderMap?.Content as FMaterialShaderMapContent)?.MaterialCompilationOutput?.UniformExpressionSet).FirstOrDefault(x => x is not null);
        return u is null ? null : new(u.UniformScalarParameters.Cast<FMaterialBaseParameterInfo>().Concat(u.UniformVectorParameters).Concat(u.UniformTextureParameters.SelectMany(t => t ?? [])).Select(x => x.ParameterInfo?.Name.Text ?? "").Where(n => n != ""), StringComparer.OrdinalIgnoreCase);
    }

    private static Brut Copier(Brut? de)
    {
        var b = new Brut();
        if (de is null) return b;
        (b.Utiles, b.Maitre) = (de.Utiles, de.Maitre);
        (b.TexturesMaitre, b.CouleursMaitre, b.Anonymes, b.NombresMaitre) = (de.TexturesMaitre, de.CouleursMaitre, de.Anonymes, de.NombresMaitre);
        foreach (var (k, v) in de.Nombres) b.Nombres[k] = v;
        foreach (var (k, v) in de.Choix) b.Choix[k] = v;
        (b.Fond, b.DeuxFaces, b.Decal, b.Seuil) = (de.Fond, de.DeuxFaces, de.Decal, de.Seuil);
        foreach (var (k, v) in de.Textures) b.Textures[k] = v;
        foreach (var (k, v) in de.Couleurs) b.Couleurs[k] = v;
        return b;
    }
}
