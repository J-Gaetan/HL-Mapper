using System.Numerics;
using System.Text.RegularExpressions;
using CUE4Parse.UE4.Assets.Exports.Component.Landscape;
using CUE4Parse.UE4.Objects.Core.Math;
using CUE4Parse.UE4.Objects.UObject;
using CUE4Parse_Conversion.Dto;

namespace HLExtracteur;

/// <summary>
/// Le sol tel que le jeu le peint. Chaque metre de terrain porte le poids d'une vingtaine de couches (herbe, terre, eboulis, paves...), une couche de plus dit ou il est perce,
/// et les chemins y sont imprimes par-dessus : leurs modeles ne s'affichent jamais eux-memes.
/// </summary>
public static class Sol
{
    /// <summary>L'aspect d'une couche. Tuile : combien de fois l'image se repete par metre, de pres puis de loin. Raide : image posee aussi sur les cotes, pour la roche en pente.</summary>
    public sealed record Aspect(string Nom, string Image, float Tuile, string Loin, float TuileLoin, bool Raide = false);

    private const string G = "Overland_Common/Textures/Ground/", P = "Overland_Common/Textures/Landscape/", H = "Hogsmeade/Common/Textures/Ground_Surfaces/", M = "Overland_Common/Objects/Moss_Fungus/Textures/T_OL_HW_Moss_Main_D";
    // Images et repetitions : les reglages du materiau de terrain du jeu, M_OL_HW, et de MI_OL_HW qui le regle.
    public static readonly Aspect[] Aspects =
    [
        new("herbe", G + "T_OL_Grass_D", .5f, M, .2f), new("rocher", G + "T_OL_TopRock_A_D", .125f, "", .04f, true), new("strates", G + "T_OL_Stratified_Rock_A_D", .1f, "", .03f, true),
        new("herbe rase", G + "T_OL_GrassShort_D", .5f, M, .25f), new("mousse", M, .5f, "", .2f), new("bruyere", G + "T_OL_Heather_D", .3f, "", .1f),
        new("terre", G + "T_OL_Dirt_D", .25f, "", .1f), new("terre rouge", G + "T_OL_DirtRed_D", .25f, "", .1f), new("boue", G + "T_MudSmallRocks_A_D", .25f, "", .1f), new("vase", G + "T_OL_RiverMud_Spring_A_D", .2f, "", .1f),
        new("herbe morte", G + "T_OL_DeadGrass_D", .25f, "", .1f), new("feuilles mortes", G + "T_OL_DeadGrassLeaves_D", .25f, "", .1f), new("aiguilles", G + "T_OL_PineNeedles_A_D", .2f, "", .1f),
        new("eboulis", G + "T_OL_RockSlide_A1_D", .25f, "", .1f), new("eboulis b", G + "T_OL_RockSlide_B_D", .25f, "", .1f), new("glissade", G + "T_OL_ButtSlide_A_D", .25f, "", .1f), new("pierraille", G + "T_OL_SmallRockScree_A_D", .25f, "", .1f), new("gravier", G + "T_OL_Pebbles_D", .3f, "", .1f),
        new("galets", G + "T_OL_RiverRock_D", .2f, "", .1f), new("galets mouilles", G + "T_OL_RiverRockWet_D", .2f, "", .1f), new("galets moussus", G + "T_OL_RiverRockWetMoss_D", .2f, "", .1f), new("galets a algues", G + "T_OL_RiverRockAlgae_D", .4f, "", .1f),
        new("paves", H + "T_HM_Cobble_Street_D", .35f, "", .15f), new("dalles", H + "T_flagstone_angled_D", .4f, "", .15f), new("paves herbeux", G + "T_OL_CobbleGrass_D", .5f, "", .1f),
        new("brule", G + "T_OL_CharredGround_D", .25f, "", .08f), new("roche brulee", G + "T_OL_CharredGround_Rocky_D", .3f, "", .08f), new("roche de toundra", G + "T_OL_TopRock_A_D", .35f, "", .1f), new("boue de toundra", G + "T_OL_MuddyRocks_Spring_A_D", .4f, "", .1f),
        new("sable", P + "T_CoastSand_D", .35f, "", .1f), new("sable 2", P + "T_CoastSand_2_D", .35f, "", .1f), new("sable 3", P + "T_CoastSand_3_D", .4f, "", .1f), new("sable sombre", P + "T_CoastSandDrk_D", .35f, "", .1f), new("galets de plage", P + "T_CoastScotPebSnd_A3_D", .35f, "", .1f),
    ];
    private static readonly Dictionary<string, int> _numeros = Aspects.Select((a, i) => (a.Nom, i)).ToDictionary(x => x.Nom, x => x.i);
    public static int Numero(string nom) => _numeros[nom];

    /// <summary>Toutes les images du sol, une fois chacune.</summary>
    public static readonly string[] Images = [.. Aspects.SelectMany(a => new[] { a.Image, a.Loin }).Where(i => i != "").Distinct()];
    public static string Chemin(string image) => $"/Game/Environment/{image}.{image[(image.LastIndexOf('/') + 1)..]}";
    public static int ImageDe(string image) => Array.IndexOf(Images, image);

    // Ce qui ne se voit pas : humidite, neige, saison, son des pas.
    private static readonly Regex SansAspect = new("^(Wetness|Season|Snow|TEMP_|RockyWater|Rocky Water|Seaweed|DH_Dirt_Sound|DH_Puddles|Coast_Sand_Flatten)|^DataLayer$", RegexOptions.IgnoreCase);
    // Premiere regle qui convient. "Toutes" et l'herbe deviennent de la roche quand ca penche : voir Dalle.
    private static readonly (Regex Nom, string Aspect)[] Regles = [.. new (string, string)[]
    {
        ("^All$|^Grass|^Layer", "herbe"), ("^Heather", "bruyere"), ("^(DH_)?Moss", "mousse"), ("^(Bush|Birch|Fern|Flower|Gorse|Sapling|Forest_|OilSeed|Coast_Grass)", "herbe rase"), ("^DeadGrassLeaves", "feuilles mortes"), ("^(DeadGrass|Round-Up|Field)", "herbe morte"), ("^(PineNeedles|Roots)", "aiguilles"),
        ("^CobbleGrass", "paves herbeux"), ("^HogsCobble", "paves"), ("^HogsAngled", "dalles"), ("^FlatStone", "boue"), ("^DirtRed", "terre rouge"), ("^(TundraMudRock|MuddyRock|Muddy Rock)", "boue de toundra"), ("^TundraRock", "roche de toundra"),
        ("^RiverMud", "vase"), ("^Mud", "boue"), ("^(Dirt|PackedDirt|Path|Soil|DH_BaseDirt)", "terre"), ("^RockSlide_B", "eboulis b"), ("^RockSlide", "eboulis"), ("^ButtSlide", "glissade"), ("^(SmallRockScree|SmallRockBlood|Scree)", "pierraille"), ("^(Pebbles|SmallRock|Small Rock|DH_Gravel)", "gravier"),
        ("^RiverRockAlgae", "galets a algues"), ("^RiverRockWetMoss", "galets moussus"), ("^(RiverRockWet|RiverBed)", "galets mouilles"), ("^RiverRock", "galets"), ("^(CharredRocky)", "roche brulee"), ("^(Charred|Cinders)", "brule"),
        ("^Strata", "strates"), ("^CoastPeb", "galets de plage"), ("^CoastSand_2", "sable 2"), ("^CoastSand_3", "sable 3"), ("^CoastSand_DRK", "sable sombre"), ("^CoastSand|Sand", "sable"), ("Rock", "rocher"), ("Dirt|Soil|Ground", "terre"),
    }.Select(r => (new Regex(r.Item1, RegexOptions.IgnoreCase | RegexOptions.Compiled), r.Item2))];

    private static int AspectDe(string couche) => SansAspect.IsMatch(couche) ? -1 : Numero(Regles.FirstOrDefault(r => r.Nom.IsMatch(couche)).Aspect ?? "herbe");

    /// <summary>Nom de la couche, d'apres son fichier : "ML_OL_Dirt_LayerInfo" donne "Dirt".</summary>
    private static string Nom(FPackageIndex info)
    {
        var c = Jeu.CheminAsset(info); var n = c[(c.LastIndexOf('.') + 1)..];
        return Regex.Replace(n, "^ML_(OL_)?(COAST_)?|(_NoWeight)?(_COAST)?(_LayerInfo)?$", "");
    }

    public const string Prefixe = "~sol|";
    /// <summary>"~sol|3,0,7|/Game/..." : les aspects melanges par la peinture des sommets, puis le materiau du sol lointain au meme endroit. Le premier aspect prend ce que les autres laissent.</summary>
    public static (int[] Aspects, string Lointain)? Lire(string matiere)
    {
        if (!matiere.StartsWith(Prefixe, StringComparison.Ordinal)) return null;
        var l = matiere[Prefixe.Length..].Split('|', 2); return ([.. l[0].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)], l.Length > 1 ? l[1] : "");
    }

    /// <summary>Au-dela, le sol est perce : caves, escaliers, ponts. Le jeu cache ce qui pese plus des deux tiers.</summary>
    private const float Perce = 1 - .3333f;

    /// <summary>Hauteurs, normales, trous et couches d'une dalle, un point par metre. Les normales sont celles du sol a sa vraie taille.</summary>
    private sealed class Releve
    {
        public int N; public Vector3[] Points = [], Normales = []; public float[] Trous = []; public bool Troue; public uint[] Indices = [];
        public Dictionary<int, float[]> Poids = [];
    }

    private static Releve Relever(ULandscapeComponent d, Vector3 echelle, bool couches)
    {
        using var dto = new LandscapeMeshDto(d);
        var f = Forme.De(dto); var p = d.GetRelativeLocation(); var q = d.ComponentSizeQuads; var n = q + 1;
        var r = new Releve { N = n, Points = new Vector3[n * n], Normales = new Vector3[n * n], Trous = new float[n * n], Indices = new uint[f.Indices.Length] };
        var ou = new int[f.Sommets];
        for (var i = 0; i < f.Sommets; i++)
        {
            var v = new Vector3(f.Positions[i * 3] - p.X / 100, f.Positions[i * 3 + 1] - p.Z / 100, f.Positions[i * 3 + 2] - p.Y / 100);
            var k = Math.Clamp((int) MathF.Round(v.Z * 100), 0, q) * n + Math.Clamp((int) MathF.Round(v.X * 100), 0, q);
            (r.Points[k], r.Normales[k], ou[i]) = (v, Vector3.Normalize(new Vector3(f.Normales[i * 3], f.Normales[i * 3 + 1], f.Normales[i * 3 + 2]) * echelle), k); // gardees trop penchees dans les fichiers, de l'etirement du terrain
        }
        for (var i = 0; i < r.Indices.Length; i++) r.Indices[i] = (uint) ou[f.Indices[i]];
        var cote = (d.SubsectionSizeQuads + 1) * d.NumSubsections; var images = d.WeightmapTextures.Value;
        foreach (var a in d.WeightmapLayerAllocations)
        {
            var nom = Nom(a.LayerInfo); var trou = nom == "DataLayer"; var aspect = trou ? -1 : AspectDe(nom);
            if (!trou && (aspect < 0 || !couches) || a.WeightmapTextureIndex >= images.Length) continue;
            if (images[a.WeightmapTextureIndex]?.PlatformData.Mips is not { Length: > 0 } mips || mips[0].BulkData?.Data is not { } o || o.Length < cote * cote * 4) continue;
            var canal = a.WeightmapTextureChannel switch { 0 => 2, 1 => 1, 2 => 0, _ => 3 }; // rangees bleu, vert, rouge, alpha
            var t = trou ? r.Trous : r.Poids.TryGetValue(aspect, out var deja) ? deja : r.Poids[aspect] = new float[n * n];
            for (var y = 0; y < n; y++)
            {
                var ly = Texel(y);
                for (var x = 0; x < n; x++) t[y * n + x] += o[(ly * cote + Texel(x)) * 4 + canal] / 255f;
            }
            if (trou) r.Troue = t.Any(v => v >= Perce);
        }
        // L'herbe ne tient pas sur une forte pente : le materiau du jeu y met de la roche.
        if (couches && r.Poids.TryGetValue(Numero("herbe"), out var herbe))
        {
            var roche = r.Poids.TryGetValue(Numero("rocher"), out var g) ? g : r.Poids[Numero("rocher")] = new float[n * n];
            for (var i = 0; i < herbe.Length; i++)
            {
                if (herbe[i] == 0) continue;
                var haut = r.Normales[i].Y; var tient = Math.Clamp(-12 + 13.5f * haut, 0, 1); // "Grass Blend Min", "Top Blend Max"
                roche[i] += herbe[i] * (1 - tient); herbe[i] *= tient;
            }
        }
        return r;
        int Texel(int v) { var s = Math.Min(v / d.SubsectionSizeQuads, d.NumSubsections - 1); return s * (d.SubsectionSizeQuads + 1) + v - s * d.SubsectionSizeQuads; }
    }

    private static Vector3 Taille(FTransform t) => new(MathF.Abs(t.Scale3D.X) / 100, MathF.Abs(t.Scale3D.Z) / 100, MathF.Abs(t.Scale3D.Y) / 100);

    /// <summary>
    /// Une dalle de terrain, dans son propre repere : percee la ou le jeu la perce, et partagee en morceaux de cinq aspects au plus, doses par la peinture des sommets.
    /// </summary>
    public static Forme Dalle(ULandscapeComponent d, FTransform monde)
    {
        var echelle = Taille(monde); var r = Relever(d, echelle, true); var n = r.N; const int pas = 14;
        var cases = (n - 1 + pas - 1) / pas;
        // Les aspects qui comptent dans chaque carre de quatorze metres.
        var choix = new List<int>[cases * cases];
        for (var cy = 0; cy < cases; cy++) for (var cx = 0; cx < cases; cx++)
        {
            var l = new List<(int A, float P)>(); var points = 0f;
            foreach (var (a, t) in r.Poids) { var s = 0f; points = 0; for (var y = cy * pas; y <= Math.Min(n - 1, (cy + 1) * pas); y++) for (var x = cx * pas; x <= Math.Min(n - 1, (cx + 1) * pas); x++) { s += t[y * n + x]; points++; } if (s > .004f * points) l.Add((a, s)); }
            choix[cy * cases + cx] = [.. l.OrderByDescending(x => x.P).Take(5).Select(x => x.A)];
        }
        // Peu de morceaux : on reunit les carres dont les aspects tiennent ensemble.
        var lots = new List<HashSet<int>>(); var lot = new int[choix.Length];
        foreach (var k in Enumerable.Range(0, choix.Length).OrderByDescending(k => choix[k].Count))
        {
            var mieux = -1; for (var i = 0; i < lots.Count && mieux < 0; i++) if (choix[k].All(lots[i].Contains)) mieux = i;
            for (var i = 0; i < lots.Count && mieux < 0; i++) if (lots[i].Union(choix[k]).Count() <= 5) mieux = i;
            if (mieux < 0) { mieux = lots.Count; lots.Add([]); }
            lots[mieux].UnionWith(choix[k]); lot[k] = mieux;
        }
        var s2 = new Sortie(); var sections = new List<Section>();
        var parLot = new List<uint>[lots.Count]; for (var i = 0; i < lots.Count; i++) parLot[i] = [];
        for (var t = 0; t + 2 < r.Indices.Length; t += 3)
        {
            var (a, b, c) = ((int) r.Indices[t], (int) r.Indices[t + 1], (int) r.Indices[t + 2]);
            var (x, y) = (Math.Min(a % n, Math.Min(b % n, c % n)), Math.Min(a / n, Math.Min(b / n, c / n)));
            parLot[lot[Math.Min(y / pas, cases - 1) * cases + Math.Min(x / pas, cases - 1)]].AddRange([(uint) a, (uint) b, (uint) c]);
        }
        for (var i = 0; i < lots.Count; i++)
        {
            var aspects = lots[i].OrderByDescending(a => { var s = 0f; foreach (var v in parLot[i]) s += r.Poids[a][v]; return s; }).ToArray(); if (aspects.Length == 0) aspects = [Numero("herbe")];
            var debut = s2.Indices.Count; var deja = new Dictionary<uint, uint>();
            Point P(uint v)
            {
                Span<float> w = stackalloc float[5]; var somme = 0f; for (var k = 0; k < aspects.Length; k++) if (r.Poids.TryGetValue(aspects[k], out var t)) somme += w[k] = t[v];
                return new(r.Points[v], r.Normales[v] * echelle, new(v % n / (float) (n - 1), v / n / (float) (n - 1)), somme < .02f ? Vector4.Zero : new Vector4(w[1], w[2], w[3], w[4]) / somme, r.Trous[v]);
            }
            uint Garder(uint v) => deja.TryGetValue(v, out var k) ? k : deja[v] = s2.Ajouter(P(v));
            for (var t = 0; t < parLot[i].Count; t += 3)
            {
                var (a, b, c) = (parLot[i][t], parLot[i][t + 1], parLot[i][t + 2]);
                if (!r.Troue || r.Trous[a] < Perce && r.Trous[b] < Perce && r.Trous[c] < Perce) { s2.Indices.AddRange([Garder(a), Garder(b), Garder(c)]); continue; }
                if (r.Trous[a] >= Perce && r.Trous[b] >= Perce && r.Trous[c] >= Perce) continue;
                var poly = Couper([P(a), P(b), P(c)], p => Perce - p.Trou); if (poly.Count < 3) continue;
                var premier = s2.Ajouter(poly[0]); var avant = s2.Ajouter(poly[1]);
                for (var k = 2; k < poly.Count; k++) { var ici = s2.Ajouter(poly[k]); s2.Indices.AddRange([premier, avant, ici]); avant = ici; }
            }
            if (s2.Indices.Count > debut) sections.Add(new Section(debut, s2.Indices.Count - debut, Prefixe + string.Join(',', aspects), $"{i}"));
        }
        return s2.Finir(sections);
    }

    private readonly record struct Point(Vector3 P, Vector3 N, Vector2 U, Vector4 C, float Trou = 0)
    {
        public static Point Entre(in Point a, in Point b, float t) => new(Vector3.Lerp(a.P, b.P, t), Vector3.Lerp(a.N, b.N, t), Vector2.Lerp(a.U, b.U, t), Vector4.Lerp(a.C, b.C, t), a.Trou + (b.Trou - a.Trou) * t);
    }

    private sealed class Sortie
    {
        public readonly List<Point> Points = []; public readonly List<uint> Indices = [];
        private readonly Dictionary<(int, int, int, int, int), uint> _deja = [];
        public void Oublier() => _deja.Clear();
        /// <summary>Le meme point pour tous les triangles qui s'y touchent.</summary>
        public uint Partager(Point p)
        {
            var cle = ((int) MathF.Round(p.P.X * 500), (int) MathF.Round(p.P.Y * 500), (int) MathF.Round(p.P.Z * 500), (int) MathF.Round(p.U.X * 1000), (int) MathF.Round(p.U.Y * 1000));
            return _deja.TryGetValue(cle, out var k) ? k : _deja[cle] = Ajouter(p);
        }
        public uint Ajouter(Point p) { Points.Add(p); return (uint) Points.Count - 1; }
        public Forme Finir(List<Section> sections)
        {
            var n = Points.Count; var f = new Forme { Positions = new float[n * 3], Normales = new float[n * 3], Tangentes = new float[n * 4], Uv = [new float[n * 2]], Couleurs = new byte[n * 4], Indices = [.. Indices], Sections = sections };
            for (var i = 0; i < n; i++)
            {
                var p = Points[i]; var m = p.N.LengthSquared() > 1e-12f ? Vector3.Normalize(p.N) : Vector3.UnitY;
                (f.Positions[i * 3], f.Positions[i * 3 + 1], f.Positions[i * 3 + 2]) = (p.P.X, p.P.Y, p.P.Z); (f.Normales[i * 3], f.Normales[i * 3 + 1], f.Normales[i * 3 + 2]) = (m.X, m.Y, m.Z);
                (f.Tangentes[i * 4], f.Tangentes[i * 4 + 3]) = (1, 1); (f.Uv[0][i * 2], f.Uv[0][i * 2 + 1]) = (p.U.X, p.U.Y);
                for (var k = 0; k < 4; k++) f.Couleurs[i * 4 + k] = (byte) MathF.Round(255 * Math.Clamp(p.C[k], 0, 1));
            }
            return f;
        }
    }

    /// <summary>Garde la partie d'un polygone ou la mesure est positive.</summary>
    private static List<Point> Couper(List<Point> poly, Func<Point, float> mesure)
    {
        var s = new List<Point>(poly.Count + 2);
        for (var i = 0; i < poly.Count; i++)
        {
            var (a, b) = (poly[i], poly[(i + 1) % poly.Count]); var (ma, mb) = (mesure(a), mesure(b));
            if (ma >= 0) s.Add(a);
            if (ma >= 0 != mb >= 0) s.Add(Point.Entre(a, b, ma / (ma - mb)));
        }
        return s;
    }

    // ---------------------------------------------------------------- chemins imprimes dans le sol

    private static readonly Regex DeChemin = new(@"VirtualTextur[^/]*\.|/SM_Path_Mesh_\d+\.", RegexOptions.IgnoreCase | RegexOptions.Compiled), PeauDeChemin = new(@"/MI_OL_[^/]*VirtualTexturing_?(Cart)?_?Path[^/]*\.", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    /// <summary>Ce modele n'est pas affiche par le jeu : il est imprime dans le sol.</summary>
    public static bool EstChemin(string modele) => DeChemin.IsMatch(modele);
    public static bool EstPeauDeChemin(string matiere) => PeauDeChemin.IsMatch(matiere);

    /// <summary>Le relief autour d'un niveau, pour y poser les chemins. Les dalles sont lues a la demande, et gardees tant qu'on s'en sert.</summary>
    public sealed class Relief(Jeu jeu, IReadOnlyList<Terrain> dalles)
    {
        internal sealed class Dalle { public required FTransform Pose; public required float Cote; public required Lazy<(Vector3[] P, Vector3[] N, float[] T, int Cote, bool Montante)?> Points; }
        internal readonly Dalle[] Dalles = [.. dalles.Select(t => new Dalle
        {
            Pose = t.Monde, Cote = t.Cote, Points = new(() =>
            {
                try
                {
                    var r = Relever(jeu.Composant<ULandscapeComponent>(t.Niveau, t.Numero), Taille(t.Monde), false); var n = r.N;
                    // Dans quel sens chaque carre est coupe en deux : il manque un coin au premier triangle.
                    var (a, b, c) = (r.Indices[0], r.Indices[1], r.Indices[2]); var o = Math.Min(a % (uint) n, Math.Min(b % (uint) n, c % (uint) n)) + Math.Min(a / (uint) n, Math.Min(b / (uint) n, c / (uint) n)) * (uint) n;
                    bool Manque(uint v) => a != v && b != v && c != v; return (r.Points, r.Normales, r.Trous, n, Manque(o + 1) || Manque(o + (uint) n));
                }
                catch (Exception e) { Serilog.Log.Debug(e, "Relief illisible : {Nom}", t.Nom); return null; }
            }),
        })];
    }

    private static readonly List<(string Niveau, Relief R)> _reliefs = []; // les derniers niveaux qui ont servi
    private static Relief ReliefDe(Jeu jeu, string niveau)
    {
        lock (_reliefs)
        {
            var i = _reliefs.FindIndex(x => x.Niveau == niveau); var r = i >= 0 ? _reliefs[i].R : new Relief(jeu, jeu.Contenu(niveau)?.Terrains ?? []);
            if (i >= 0) _reliefs.RemoveAt(i); _reliefs.Add((niveau, r)); if (_reliefs.Count > 4) _reliefs.RemoveAt(0); return r;
        }
    }

    /// <summary>Un objet du jeu qui n'est qu'un chemin imprime, pose sur le sol de son niveau. ici : sa place dans le niveau.</summary>
    public static Forme Chemin(Jeu jeu, string niveau, string modele, FTransform ici) => Couler(Modeles.Formes(jeu, modele, 1)[0], ici, ReliefDe(jeu, niveau));
    /// <summary>Une courbe du jeu : une cloture ou un cable tels quels, un chemin pose sur le sol.</summary>
    public static Forme Courbe(Jeu jeu, Courbe c, FTransform ici)
    {
        using var dto = new StaticMeshDto(jeu.Composant<CUE4Parse.UE4.Assets.Exports.Component.SplineMesh.USplineMeshComponent>(c.Niveau, c.Numero), CUE4Parse_Conversion.Options.EMeshQuality.Highest); var f = Forme.De(dto);
        return (f.Sections.Any(x => EstPeauDeChemin(x.Matiere)) ? Couler(f, ici, ReliefDe(jeu, c.Niveau)) : f).Habiller(c.Habits);
    }

    /// <summary>Fait epouser le sol a un chemin : chacun de ses triangles est decoupe sur les carres du terrain, et prend leur hauteur. Le resultat reste dans le repere de l'objet.</summary>
    public static Forme Couler(Forme f, FTransform pose, Relief relief)
    {
        var s = new Sortie(); var sections = new List<Section>(); var t = pose.Translation; var rot = new Quaternion(pose.Rotation.X, pose.Rotation.Z, pose.Rotation.Y, -pose.Rotation.W); var ech = new Vector3(pose.Scale3D.X, pose.Scale3D.Z, pose.Scale3D.Y); var inverse = Quaternion.Inverse(rot);
        Vector3 Dehors(Vector3 v) => Vector3.Transform(v * ech, rot); Vector3 Dedans(Vector3 v) => Vector3.Transform(v, inverse) / ech; // metres, autour de l'objet
        foreach (var sec in f.Sections)
        {
            var debut = s.Indices.Count; var long1 = Regex.IsMatch(sec.Matiere, "Simple|CartTrack|Forest") ? 1f : .12f; s.Oublier();
            for (var i = sec.Debut; i + 2 < sec.Debut + sec.Nombre; i += 3)
            {
                // Le chemin est fait de troncons numerotes par le bleu de leurs sommets : mis bout a bout, l'image file d'un troncon a l'autre.
                Point L(uint v) => new(Dehors(new(f.Positions[v * 3], f.Positions[v * 3 + 1], f.Positions[v * 3 + 2])), Dehors(new(f.Normales[v * 3], f.Normales[v * 3 + 1], f.Normales[v * 3 + 2])), new(f.Uv[0][v * 2], f.Couleurs.Length == 0 ? f.Uv[0][v * 2 + 1] : (f.Couleurs[v * 4 + 2] - f.Uv[0][v * 2 + 1]) * long1), f.Couleurs.Length == 0 ? Vector4.One : new Vector4(f.Couleurs[v * 4], f.Couleurs[v * 4 + 1], f.Couleurs[v * 4 + 2], f.Couleurs[v * 4 + 3]) / 255);
                List<Point> tri = [L(f.Indices[i]), L(f.Indices[i + 1]), L(f.Indices[i + 2])];
                var aire = (tri[1].P.X - tri[0].P.X) * (tri[2].P.Z - tri[0].P.Z) - (tri[2].P.X - tri[0].P.X) * (tri[1].P.Z - tri[0].P.Z); if (MathF.Abs(aire) < 1e-5f) continue;
                var (x0, x1, z0, z1) = (tri.Min(p => p.P.X), tri.Max(p => p.P.X), tri.Min(p => p.P.Z), tri.Max(p => p.P.Z)); var pose2 = false;
                foreach (var d in relief.Dalles)
                {
                    // Le triangle dans les carres de cette dalle.
                    var (ox, oz, kx, kz) = ((float) (d.Pose.Translation.X - t.X) / 100, (float) (d.Pose.Translation.Y - t.Y) / 100, d.Pose.Scale3D.X / 100, d.Pose.Scale3D.Y / 100); if (kx <= 0 || kz <= 0) continue;
                    var (cx0, cx1, cz0, cz1) = ((x0 - ox) / kx, (x1 - ox) / kx, (z0 - oz) / kz, (z1 - oz) / kz); if (cx1 <= 0 || cz1 <= 0 || cx0 >= d.Cote || cz0 >= d.Cote || d.Points.Value is not { } g) continue;
                    var oy = (float) (d.Pose.Translation.Z - t.Z) / 100; var ky = d.Pose.Scale3D.Z / 100; var q = g.Cote - 1; pose2 = true;
                    for (var y = Math.Max(0, (int) cz0); y <= Math.Min(q - 1, (int) cz1); y++) for (var x = Math.Max(0, (int) cx0); x <= Math.Min(q - 1, (int) cx1); x++)
                    {
                        var (a, b, c, e) = (y * g.Cote + x, y * g.Cote + x + 1, (y + 1) * g.Cote + x + 1, (y + 1) * g.Cote + x);
                        for (var moitie = 0; moitie < 2; moitie++)
                        {
                            var (i0, i1, i2) = g.Montante ? moitie == 0 ? (a, b, c) : (a, c, e) : moitie == 0 ? (a, b, e) : (b, c, e);
                            if (g.T[i0] >= Perce && g.T[i1] >= Perce && g.T[i2] >= Perce) continue;
                            Vector3 S(int k) => new(ox + g.P[k].X * 100 * kx, oy + g.P[k].Y * 100 * ky, oz + g.P[k].Z * 100 * kz); var (p0, p1, p2) = (S(i0), S(i1), S(i2));
                            var poly = tri; var sens = (p1.X - p0.X) * (p2.Z - p0.Z) - (p2.X - p0.X) * (p1.Z - p0.Z); if (sens == 0) continue;
                            foreach (var (u, v) in new[] { (p0, p1), (p1, p2), (p2, p0) }) { if (poly.Count < 3) break; poly = Couper(poly, p => ((v.X - u.X) * (p.P.Z - u.Z) - (p.P.X - u.X) * (v.Z - u.Z)) * MathF.Sign(sens)); }
                            if (poly.Count < 3) continue;
                            uint avant = 0, premier = 0;
                            for (var k = 0; k < poly.Count; k++)
                            {
                                var p = poly[k]; var w1 = ((p.P.X - p0.X) * (p2.Z - p0.Z) - (p2.X - p0.X) * (p.P.Z - p0.Z)) / sens; var w2 = ((p1.X - p0.X) * (p.P.Z - p0.Z) - (p.P.X - p0.X) * (p1.Z - p0.Z)) / sens; var w0 = 1 - w1 - w2;
                                var haut = p0.Y * w0 + p1.Y * w1 + p2.Y * w2; var normale = g.N[i0] * w0 + g.N[i1] * w1 + g.N[i2] * w2;
                                // La normale d'un objet est divisee par sa taille a l'affichage : on la multiplie ici.
                                var ici = s.Partager(new Point(Dedans(new(p.P.X, haut, p.P.Z)), Vector3.Transform(normale, inverse) * ech, p.U, p.C));
                                if (k == 0) premier = ici; else if (k > 1) s.Indices.AddRange(aire > 0 ? [premier, ici, avant] : [premier, avant, ici]);
                                avant = ici;
                            }
                        }
                    }
                }
                if (pose2) continue; // hors du terrain connu : tel quel
                var d0 = (uint) s.Points.Count; foreach (var p in tri) s.Ajouter(p with { P = Dedans(p.P), N = Vector3.Transform(p.N, inverse) * ech }); s.Indices.AddRange([d0, d0 + 1, d0 + 2]);
            }
            if (s.Indices.Count > debut) sections.Add(sec with { Debut = debut, Nombre = s.Indices.Count - debut });
        }
        return sections.Count == 0 ? f : s.Finir(sections);
    }
}
