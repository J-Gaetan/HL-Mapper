using System.Numerics;
using System.Text.Json.Nodes;
using static HLExtracteur.Mouvement;

namespace HLExtracteur.Natif;

/// <summary>Lecture indulgente d'un projet : un champ absent ou d'un autre genre donne la valeur par defaut.</summary>
public static class Champs
{
    public static double D(this JsonObject? o, string k, double defaut = 0) => o?[k] is JsonValue v && v.TryGetValue<double>(out var x) && double.IsFinite(x) ? x : defaut;
    public static string S(this JsonObject? o, string k, string defaut = "") => o?[k] is JsonValue v && v.TryGetValue<string>(out var x) ? x : defaut;
    public static bool B(this JsonObject? o, string k, bool defaut = false) => o?[k] is JsonValue v && v.TryGetValue<bool>(out var x) ? x : defaut;
    public static JsonObject? O(this JsonObject? o, string k) => o?[k] as JsonObject;
    public static IEnumerable<JsonObject> L(this JsonObject? o, string k) => (o?[k] as JsonArray)?.OfType<JsonObject>() ?? [];
    public static double[]? T(this JsonObject? o, string k) => o?[k] is JsonArray a && a.All(v => v is JsonValue x && x.TryGetValue<double>(out _)) ? [.. a.Select(v => v!.GetValue<double>())] : null;
    public static JsonArray A(IEnumerable<double> l) => new([.. l.Select(v => (JsonNode) v)]);
    /// <summary>Arrondi comme toFixed en JavaScript, pour ecrire exactement ce qu'ecrit la page.</summary>
    public static double Fixe(double v, int n) => double.Parse(v.ToString("F" + n, System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture) + 0.0;
    public static double Arr(double t) => Math.Floor(t * 100 + .5) / 100;
}

/// <summary>Un effet magique ou un son, a un instant d'une ligne de temps.</summary>
public sealed class Effet
{
    public string Id = "", Nom = ""; public string? Son, Modele, Sur, Lie, Lot; public double T, Duree = 1, Echelle = 1, Portee = 5000, X, Y, Z; public bool Suit;
    public Effet Copie() => (Effet) MemberwiseClone();
    private static string? N(string s) => s == "" ? null : s;
    public static Effet Lire(JsonObject o) => new()
    {
        Id = o.S("id"), Nom = o.S("nom"), Son = N(o.S("son")), Modele = N(o.S("modele")), Sur = N(o.S("sur")), Lie = N(o.S("lie")), Lot = N(o.S("lot")), T = o.D("t"), Duree = o.D("duree", 1), Echelle = o.D("echelle", 1), Portee = o.D("portee", 5000), X = o.D("x"), Y = o.D("y"), Z = o.D("z"), Suit = o.B("suit"),
    };
    public JsonObject Ecrire()
    {
        var o = new JsonObject { ["id"] = Id, ["nom"] = Nom, ["t"] = T, ["duree"] = Duree, ["x"] = X, ["y"] = Y, ["z"] = Z };
        if (Son is not null) (o["son"], o["portee"]) = (Son, Portee); else (o["modele"], o["echelle"]) = (Modele, Echelle);
        if (Sur is not null) o["sur"] = Sur; if (Lie is not null) o["lie"] = Lie; if (Lot is not null) o["lot"] = Lot; if (Suit) o["suit"] = true;
        return o;
    }
}

/// <summary>Ce qui se passe pendant une etape : une piste par objet, des effets et des sons.</summary>
public sealed class Ligne
{
    public double Duree = 4; public OrderedDictionary<string, Bande> Pistes = new(StringComparer.Ordinal); public List<Effet> Effets = [];
    public Ligne Copie() { var l = new Ligne { Duree = Duree, Effets = [.. Effets.Select(e => e.Copie())] }; foreach (var (k, v) in Pistes) l.Pistes[k] = v.Copie(); return l; }
    public static Ligne Lire(JsonObject o)
    {
        var l = new Ligne { Duree = o.D("duree", 4), Effets = [.. o.L("effets").Select(Effet.Lire)] };
        foreach (var (id, n) in o.O("pistes") ?? [])
            if (n is JsonObject p) l.Pistes[id] = new Bande { Debut = p.D("debut"), Fin = p.D("fin"), C = p.S("c", "fluide"), Points = [.. p.L("points").Where(q => q.T("p") is { Length: 10 }).Select(q => new Cle { T = q.D("t"), P = q.T("p")!, V = q.D("v", 1), C = q.S("c", "fluide"), E = q.S("e") is { Length: > 0 } e ? e : null })] };
        return l;
    }
    public JsonObject Ecrire()
    {
        var p = new JsonObject();
        foreach (var (id, b) in Pistes) p[id] = new JsonObject { ["debut"] = b.Debut, ["fin"] = b.Fin, ["c"] = b.C, ["points"] = new JsonArray([.. b.Points.Select(q => { var o = new JsonObject { ["t"] = q.T, ["p"] = Champs.A(q.P), ["v"] = q.V, ["c"] = q.C }; if (q.E is not null) o["e"] = q.E; return (JsonNode) o; })]) };
        return new JsonObject { ["duree"] = Duree, ["pistes"] = p, ["effets"] = new JsonArray([.. Effets.Select(e => (JsonNode) e.Ecrire())]) };
    }
}

public sealed class Etape
{
    public string Id = "", Nom = ""; public OrderedDictionary<string, Element> Objets = new(StringComparer.Ordinal); public JsonObject Reglages = []; public Ligne? Ligne; public bool DunCoup; public JsonObject? Brut;
    public static readonly JsonObject Habituels = new() { ["style"] = "soulever", ["duree"] = 2, ["etale"] = 1.5, ["ordre"] = "centre", ["hauteur"] = 120, ["nuage"] = false, ["son"] = "", ["tenir"] = 60 };
    public static JsonObject Regles(JsonObject? r) { var o = (JsonObject) Habituels.DeepClone(); foreach (var (k, v) in r ?? []) o[k] = v?.DeepClone(); return o; }
}
public sealed class Scene { public string Id = "", Nom = ""; public List<Etape> Etats = []; public JsonObject Declencheur = new() { ["type"] = "commande" }; public JsonObject? Brut; }

/// <summary>Un modele d'apparition, de disparition ou d'animation.</summary>
public sealed record PointPret(double U, Func<double, double>? Z = null, double Tour = 0, double V = 1, string C = "fluide", double X = 0);
public sealed record Pret(string Id, string Nom, string Dit, double Duree, string C, PointPret[] Points, (double U, int Effet, bool Centre)? Effet = null, (double U, string Nom)? Son = null);

public static class Apparitions
{
    private static string Vfx(string d, string n) => $"/Game/VFX/{d}/{n}.{n}";
    public static readonly (string Nom, string Chemin, string Genre)[] Effets =
    [
        ("Transplanage, arrivée", Vfx("Particles/Magic/Apparition", "VFX_NS_Apparate_Universal_Master_Med_In_V1"), "fumee"), ("Transplanage, départ", Vfx("Particles/Magic/Apparition", "VFX_NS_Apparate_Universal_Master_Med_Out_V1"), "fumee"),
        ("Magie ancienne", Vfx("Items/Tentacula", "VFX_NS_AncMag_SpawnBurst"), "bleu"), ("Lueur du Patronus", Vfx("UI/Patronus", "VFX_NS_Patronus_Spawn"), "bleu"),
        ("Tourbillon magique", Vfx("Niagara/CinematicFX/CIN_HCP_01_EndOfYear_OWLs_DADA", "VFX_NS_CIN_EOY_Riddikulus_TransfigSwirl_LG"), "tourbillon"), ("Nuage de poussière", Vfx("Niagara/Basic/Dust", "VFX_NS_DustPoofSystem01"), "poussiere"),
        ("Étincelles", Vfx("Mechanics/Broom/AccentVFX", "VFX_NS_BrightSpark"), "etincelles"), ("Éclair", Vfx("Particles/Magic/Finisher3_Lightning", "VFX_NS_LightningIncinerate"), "eclair"),
        ("Fumée verte", Vfx("Niagara/Interactables", "VFX_NS_Alohamora_Smoke_Green"), "vert"), ("Fumée rouge", Vfx("Niagara/Interactables", "VFX_NS_Alohamora_Smoke_Red"), "rouge"),
        ("Feu d'artifice", Vfx("World_Events/Students/Fireworks", "VFX_NS_BCTIn_Firework_01"), "etincelles"), ("Confettis", Vfx("Kits/Hogsmeade", "VFX_NS_ZonkoShop_BalloonPopConfetti_A"), "confettis"),
    ];
    public static readonly (string Nom, string Son)[] Sons =
    [
        ("Transplanage", "Spell_Apparate_In"), ("Transplanage, départ", "Spell_Apparate_Out"), ("Pouf", "levioso_poof"), ("Métamorphose", "TransfigObs_1mFloor_Conjure_Play"), ("Métamorphose, gros objet", "TransfigObs_2mFloor_Conjure_Play"), ("Choc sourd", "Puzzle_Reparo_Statues_Repaired_Thud"),
        ("Réparation", "jt_reparo_end"), ("Souffle", "accio_whoosh"), ("Sort lancé", "accio_cast"), ("Tonnerre", "Amb3D_Storm_ThunderClaps_Play"), ("Carillon", "flying_paper_apper_chimes"),
    ];
    public static string NomDuSon(string son) => Sons.FirstOrDefault(s => s.Son == son).Nom ?? son;
    /// <summary>Apparence d'un effet dans l'apercu, devinee d'apres son nom.</summary>
    public static string Genre(string modele)
    {
        foreach (var e in Effets) if (e.Chemin == modele) return e.Genre;
        bool M(string motif) => System.Text.RegularExpressions.Regex.IsMatch(modele, motif, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return M("dust|debris|dirt|sand") ? "poussiere" : M("lightning|elec") ? "eclair" : M("fire|flame|incendio|ember") ? "feu" : M("smoke|steam|mist|fog|apparate") ? "fumee" : M("swirl|vortex") ? "tourbillon" : M("green") ? "vert" : M("ancmag|ancient|patronus|water") ? "bleu" : "etincelles";
    }
    private static PointPret[] Tours(int sens) => [.. new[] { .2, .4, .6, .8 }.Select(u => { var k = sens > 0 ? u : 1 - u; return new PointPret(u, h => h * .6 * Math.Sin(Math.PI * k), -540 * (1 - k), k); })];
    public static readonly Pret[] Entrees =
    [
        new("grandir", "Grandir", "Pousse sur place, avec un petit ressort", .9, "ressort", [], (0, 3, true), (0, "TransfigObs_1mFloor_Conjure_Play")),
        new("ciel", "Tomber du ciel", "Tombe et rebondit au sol", 1.2, "net", [new(0, h => Math.Max(400, h * 1.5), C: "rebond")], (.36, 5, false), (.36, "Puzzle_Reparo_Statues_Repaired_Thud")),
        new("sol", "Sortir du sol", "Monte depuis le sol, dans la poussière", 1.8, "net", [new(0, h => -h - 20, C: "freine")], (0, 5, false), (0, "TransfigObs_2mFloor_Conjure_Play")),
        new("tourbillon", "Tourbillonner", "Grandit en tournant sur lui-même", 1.8, "fluide", Tours(1), (0, 4, true), (0, "accio_whoosh")),
        new("transplaner", "Transplaner", "D'un coup, dans la fumée noire", .3, "net", [], (0, 0, false), (0, "Spell_Apparate_In")),
    ];
    public static readonly Pret[] Sorties =
    [
        new("retrecir", "Rétrécir", "Rapetisse sur place", .8, "accelere", [], (.5, 3, true), (0, "levioso_poof")),
        new("envoler", "S'envoler", "File vers le ciel", 1.2, "accelere", [new(1, h => Math.Max(800, h * 2), C: "net")], (0, 5, false), (0, "accio_whoosh")),
        new("enfoncer", "S'enfoncer dans le sol", "Descend sous le sol, dans la poussière", 1.8, "accelere", [new(1, h => -h - 20, C: "net")], (0, 5, false), (0, "TransfigObs_2mFloor_Conjure_Play")),
        new("tourbillon", "Tourbillonner", "Rapetisse en tournant sur lui-même", 1.8, "fluide", Tours(-1), (.6, 4, true), (0, "accio_whoosh")),
        new("transplaner", "Transplaner", "D'un coup, dans la fumée noire", .3, "net", [], (0, 1, false), (0, "Spell_Apparate_Out")),
    ];
    public static readonly Pret[] Animations =
    [
        new("flotter", "Flotter", "Monte et descend doucement", 4, "fluide", [new(.25, _ => 40), new(.5, _ => 5), new(.75, _ => 40)]),
        new("tourner", "Faire un tour", "Un tour complet sur lui-même", 3, "droit", [.. new[] { .25, .5, .75 }.Select(u => new PointPret(u, Tour: 360 * u, C: "droit"))]),
        new("sauter", "Sauter", "Un bond, puis il rebondit", 1.2, "freine", [new(.3, h => Math.Max(50, h * .5), C: "rebond")]),
        new("trembler", "Trembler", "Secoué pendant une seconde", 1, "droit", [.. Enumerable.Range(0, 11).Select(i => new PointPret((i + 1) / 12.0, X: i % 2 == 1 ? 3 : -3, Tour: i % 2 == 1 ? 1.5 : -1.5, C: "droit"))]),
    ];
    public static readonly (string Cle, string Nom)[] Courbes = [("fluide", "Fluide"), ("droit", "Vitesse constante"), ("accelere", "De plus en plus vite"), ("freine", "De plus en plus lent"), ("rebond", "En rebondissant"), ("ressort", "Avec un ressort"), ("net", "D'un coup")];

    /// <summary>Pose d'un point tout pret, autour du milieu de l'objet. En centimetres du jeu.</summary>
    public static double[] PoseDe(PointPret p, double[] pose, double haut, double cx, double cy)
    {
        var a = p.Tour * Math.PI / 180; var (s, c) = (Math.Sin(a), Math.Cos(a)); var (dx, dy) = (pose[0] - cx, pose[1] - cy); var (sz, cz) = (Math.Sin(a / 2), Math.Cos(a / 2)); var (x, y, z, w) = (pose[3], pose[4], pose[5], pose[6]);
        return [cx + dx * c - dy * s + p.X, cy + dx * s + dy * c, pose[2] + (p.Z?.Invoke(haut) ?? 0), cz * x - sz * y, cz * y + sz * x, cz * z + sz * w, cz * w - sz * z, pose[7], pose[8], pose[9]];
    }
}

/// <summary>Les scenes de la carte : des moments ou elle s'anime, regles sur une ligne de temps. Meme logique que la page, pour que les deux lisent et ecrivent la meme chose.</summary>
public sealed partial class Atelier
{
    public const double Eps = .011; // deux points plus proches que ca n'en font qu'un
    public sealed class Ici { public required Scene Scene; public required Etape Etat; public double T; }
    public sealed class Trajet { public Element? A, B; public int Va, Vb; public Element Ref = null!; public Bande? L; public Parcours? Courbe; }
    public readonly record struct Vise(string? Id, int N, string? Effet);
    private sealed class Photo { public required Scene Scene; public required Etape Etat; public double T; public required List<string> Ids; public required List<Element?> Base; public required List<(Etape E, List<Element?> Objets, Ligne? Ligne)> Etats; }
    private sealed class Lecture { public required List<(string Id, Trajet J, Dictionary<int, double[]> Places)> G; public required List<string> Choix; public double T, De, A, Debut; public bool Lit; public Action? Fini; }

    private readonly OrderedDictionary<string, Element> _base = new(StringComparer.Ordinal); // la carte au depart, sans aucune scene
    private List<Scene> _scenes = []; private Lecture? _joue;
    public Ici? Courant { get; private set; }
    public IReadOnlyList<Scene> Scenes => _scenes;
    public bool EnLecture => _joue is { Lit: true }; public bool Pris => _joue is not null;
    public Vise? Visee; public bool Auto = true;
    public Func<Vector3> Devant = () => default;
    private readonly HashSet<string> _scenesTouchees = new(StringComparer.Ordinal);

    public static bool Vu(Element? e) => e is { Masque: false };
    private static string Id7() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(4)).ToLowerInvariant()[..7];
    public int Rang => Courant is { } c ? c.Scene.Etats.IndexOf(c.Etat) : 0;
    private bool Autres(string id) => _scenes.Any(s => s.Etats.Any(e => e.Objets.ContainsKey(id) || e.Ligne?.Pistes.ContainsKey(id) == true));
    private static bool Bouge(double[] a, double[] b) => Element.Bouge(a, b);

    /// <summary>L'objet tel que le jeu le place, sans aucun changement.</summary>
    private Element? Natif(string id) => _niveauDe.TryGetValue(id, out var n) ? Natifs(n).GetValueOrDefault(id)?.Copie() : null;

    /// <summary>Un objet tel qu'il est a une etape.</summary>
    private Element? Dans(string id, Etape? etat)
    {
        if ((etat?.Objets.GetValueOrDefault(id) ?? _base.GetValueOrDefault(id))?.Copie() is { } e) return e;
        if (Natif(id) is { } n) return n;
        foreach (var s in _scenes) foreach (var k in s.Etats) if (k.Objets.GetValueOrDefault(id) is { Cle: not null, T0: not null } d) { var x = d.Copie(); x.Masque = false; x.T = [.. d.T0]; foreach (var p in x.Pieces ?? []) p.T = [.. p.T0 ?? p.T]; return x; }
        return null;
    }
    private static bool MemeVif(Element? a, Element? b) => JsonNode.DeepEquals(a?.Vif, b?.Vif);
    private static bool Pareil(Element a, Element b) => a.Masque == b.Masque && a.Collision == b.Collision && !Bouge(a.T, b.T) && !(a.Pieces?.Where((p, i) => b.Pieces is null || i >= b.Pieces.Count || Bouge(p.T, b.Pieces[i].T)).Any() ?? false) && MemeVif(a, b);
    /// <summary>Donne une pose a un objet, morceaux compris.</summary>
    private static Element Mettre(Element e, double[] t) { foreach (var p in e.Pieces ?? []) p.T = Composer(t, Relatif(e.T, p.T)); e.T = [.. t]; return e; }

    // ---------------------------------------------------------------- lecture d'une piste

    /// <summary>Ce qui arrive a un objet pendant une etape : son etat avant et apres, et sa piste.</summary>
    public Trajet? Suivre(string id, Scene scene, int i)
    {
        var l0 = scene.Etats[i].Ligne; var (a, b) = (Dans(id, scene.Etats[i - 1]), Dans(id, scene.Etats[i])); var modele = Vu(a) ? a : Vu(b) ? b : b ?? a;
        if (modele is null || l0 is null) return null;
        var (va, vb) = (Vu(a) ? 1 : 0, Vu(b) ? 1 : 0); var r = modele.Copie(); r.Masque = false;
        var l = l0.Pistes.GetValueOrDefault(id) ?? (va != vb || va == 1 && !Pareil(a!, b!) ? new Bande { Fin = l0.Duree } : null);
        return new Trajet { A = a, B = b, Va = va, Vb = vb, Ref = r, L = l, Courbe = l is null ? null : Piste((a ?? r).T, va, (b ?? r).T, vb, l) };
    }
    public Trajet? Suivre(string id) => Courant is { } c ? Suivre(id, c.Scene, Rang) : null;
    private static (double[] Pose, double Taille) Instant(Trajet j, double t) => j.Courbe is { } c ? SurPiste(c, t) : (j.Ref.T, j.Va);
    private static double[] Agrandir((double[] Pose, double Taille) x) => [.. x.Pose[..7], .. x.Pose[7..].Select(s => s * Math.Max(1e-4, x.Taille))];
    /// <summary>L'objet tel qu'on le voit a un instant de l'etape.</summary>
    private Element? Vue(string id, Ici c)
    {
        if (Suivre(id, c.Scene, c.Scene.Etats.IndexOf(c.Etat)) is not { } j) return null;
        if (j.L is null || c.T >= j.L.Fin) return j.B;
        if (c.T <= j.L.Debut && !(j.L.Points.Count > 0 && j.L.Points[0].T <= c.T)) return j.A;
        var r = Instant(j, c.T); var e = Mettre(j.Ref.Copie(), Agrandir(r));
        if (j.B?.Vif is { } v) e.Vif = (JsonObject) v.DeepClone();
        e.Masque = r.Taille < .002; return e;
    }
    /// <summary>Les points d'un objet, bouts compris. null s'il ne bouge pas.</summary>
    public List<Cle>? Points(string id, Trajet? j = null)
    {
        j ??= Suivre(id); if (j?.L is null) return null;
        var n = j.Courbe!.Pts.Length;
        return [.. j.Courbe.Pts.Select((k, i) => new Cle { T = k.T, P = [.. k.P], V = k.V, C = k.C, E = i > 0 && i < n - 1 ? j.L.Points[i - 1].E : null })];
    }
    public static List<string> Participants(Scene s) { var l = new OrderedDictionary<string, bool>(StringComparer.Ordinal); foreach (var k in s.Etats) { foreach (var id in k.Objets.Keys) l.TryAdd(id, true); foreach (var id in k.Ligne?.Pistes.Keys ?? Enumerable.Empty<string>()) l.TryAdd(id, true); } return [.. l.Keys]; }

    // ---------------------------------------------------------------- ecriture

    /// <summary>Range la place d'un objet a chaque etape. V[0] est la carte au depart.</summary>
    private void Ranger(string id, List<Element?> v)
    {
        var etats = Courant!.Scene.Etats; var vit = v.Any(Vu) || etats.Any(e => e.Ligne?.Pistes.ContainsKey(id) == true);
        if (!vit && !v.Any(x => x?.Cle is not null)) { _base.Remove(id); foreach (var e in etats) { e.Objets.Remove(id); e.Ligne?.Pistes.Remove(id); } return; }
        if (v[0] is { } v0) { if (v0.Cle is not null && !v0.Change) _base.Remove(id); else _base[id] = v0.Copie(); }
        var b = v[0] ?? Natif(id);
        for (var m = 1; m < etats.Count; m++) if (v[m] is not { } x || b is not null && Pareil(x, b)) etats[m].Objets.Remove(id); else etats[m].Objets[id] = x.Copie();
    }
    private List<Element?> Partout(string id) => [.. Courant!.Scene.Etats.Select(e => Dans(id, e))];
    /// <summary>Change la place d'un objet a partir d'une etape ; les suivantes, ou il n'avait pas bouge, suivent.</summary>
    private void PoserDes(List<Element?> v, int m, Element e, string id)
    {
        var etats = Courant!.Scene.Etats; var avant = v[m]?.Copie();
        v[m] = e.Copie();
        for (var k = m + 1; k < v.Count && avant is not null && v[k] is { } x && Pareil(x, avant) && !etats[k].Ligne!.Pistes.ContainsKey(id); k++) v[k] = e.Copie();
    }
    /// <summary>Ecrit les points d'un objet, bouts compris. depart : sa nouvelle place au debut, si elle change.</summary>
    private void EcrirePoints(string id, List<Cle> l, Element? depart = null, Element? vif = null)
    {
        var i = Rang; var ligne = Courant!.Etat.Ligne!; var etats = Courant.Scene.Etats; var v = Partout(id); var j = Suivre(id); var (un, bout) = (l[0], l[^1]);
        foreach (var k in l) k.T = Champs.Arr(k.T);
        if (depart is not null)
        {
            if (!depart.Masque) PoserDes(v, i - 1, depart, id);
            else { var vieux = v[i - 1]; for (var m = i - 1; m >= 0; m--) { if (m < i - 1 && !(v[m] is { } vm && vieux is not null && Pareil(vm, vieux) && !etats[m + 1].Ligne!.Pistes.ContainsKey(id))) break; v[m] = depart.Copie(); } } // cache avant aussi
        }
        var fin = Mettre((vif ?? (Vu(v[i]) ? v[i]! : j?.Ref ?? v[i]!)).Copie(), bout.P); fin.Masque = bout.V == 0;
        PoserDes(v, i, fin, id);
        ligne.Pistes[id] = new Bande { Debut = un.T, Fin = bout.T, C = un.C, Points = [.. l.Skip(1).Take(l.Count - 2).Select(k => k.Copie())] };
        if (l.Count == 2 && v[i - 1] is { } a && Pareil(a, v[i]!)) ligne.Pistes.Remove(id);
        if (bout.T > ligne.Duree) ligne.Duree = Math.Ceiling(bout.T * 2) / 2;
        Ranger(id, v);
    }
    /// <summary>Les points d'une apparition ou d'une animation toute prete suivent l'objet quand on le replace.</summary>
    private static void Entrainer(List<Cle> l, int i, double[] avant, double[] apres)
    {
        void Lie(Cle c) => c.P = Composer(apres, Relatif(avant, c.P));
        for (var q = i - 1; q >= 0 && l[q].E == "entree"; q--) Lie(l[q]);
        var k = i + 1; for (; k < l.Count && l[k].E is { } e && e != "entree"; k++) Lie(l[k]);
        if (k > i + 1 && k < l.Count && l[k].V != 0 && !Bouge(l[k].P, avant)) l[k].P = [.. apres]; // une animation finit ou elle a commence
    }
    private void Effacer(string id)
    {
        var etats = Courant!.Scene.Etats; var n = Natif(id) ?? _base.GetValueOrDefault(id);
        foreach (var e in etats) if (e.Ligne is { } l) { l.Pistes.Remove(id); l.Effets.RemoveAll(k => k.Sur == id); }
        Ranger(id, [.. etats.Select(_ => { var x = n?.Copie(); if (x is not null) x.Masque = true; return x; })]);
    }

    /// <summary>Range chaque modification la ou elle compte : sur la carte, ou sur la ligne de temps, a l'instant affiche.</summary>
    private void Inscrire(List<string> ids)
    {
        foreach (var id in ids) _touches.Add(id);
        if (Courant is null)
        {
            foreach (var id in ids)
            {
                if (_modifs.GetValueOrDefault(id) is { } e) _base[id] = e.Copie();
                else if (_base.GetValueOrDefault(id) is { Cle: null } b && Autres(id)) { var m = b.Copie(); m.Masque = true; _base[id] = m; _modifs[id] = m.Copie(); Synchroniser(id); }
                else _base.Remove(id);
            }
            return;
        }
        _scenesTouchees.Add(Courant.Scene.Id);
        var dit = ""; Visee = null;
        foreach (var id in ids) if (InscrireUn(id, _modifs.GetValueOrDefault(id) ?? Natif(id)) is { Length: > 0 } x) dit = x;
        foreach (var id in ids) PoserDans(id);
        if (dit != "") Dire?.Invoke(dit);
    }
    private string InscrireUn(string id, Element? e)
    {
        var (scene, etat, t) = (Courant!.Scene, Courant.Etat, Courant.T); var i = Rang; var j = Suivre(id); var debut = t <= Eps; var quand = $"à {EnSecondes(t)}"; var ligne = etat.Ligne!;
        if (j is null)
        { // il vient d'etre ajoute
            if (!Vu(e)) return "";
            var cache = e!.Copie(); cache.Masque = true; var m0 = debut ? i - 1 : i;
            if (m0 > 0) { var l0 = scene.Etats[m0].Ligne!; var q = debut ? l0.Duree : t; l0.Pistes[id] = new Bande { Debut = q, Fin = q, C = "net" }; }
            Ranger(id, [.. scene.Etats.Select((_, m) => m < m0 ? cache : e.Copie())]);
            return m0 > 0 ? $"Il apparaît {quand}. « Faire apparaître » règle comment." : "";
        }
        var vu = Vue(id, Courant); var v = Partout(id);
        if (!Vu(e))
        {
            if (!Vu(vu)) return "";
            if (debut || j.Va == 0 && j.Ref.Cle is null) { Effacer(id); return ""; }
            var l1 = (Points(id, j) ?? [new Cle { T = t, P = j.Ref.T, C = "net" }]).Where((k, n) => n == 0 || k.T < t - Eps).ToList(); var p1 = Instant(j, t).Pose;
            if (l1[^1].T < t - Eps) l1.Add(new Cle { T = t, P = p1, C = "net" });
            EcrirePoints(id, [.. l1, new Cle { T = t, P = p1, V = 0 }]);
            return $"Il disparaît {quand}. Ctrl+Z pour revenir.";
        }
        if (Vu(vu) && !Bouge(e!.T, vu!.T) && MemeVif(e, vu) && !(e.Pieces?.Where((p, k) => vu.Pieces is null || k >= vu.Pieces.Count || Bouge(p.T, vu.Pieces[k].T)).Any() ?? false))
        { // collision, matiere, nom : pour toute la scene
            foreach (var k in v) if (k is not null) { k.PrendreReglages(e); for (var n = 0; n < Math.Min(e.Pieces?.Count ?? 0, k.Pieces?.Count ?? 0); n++) k.Pieces![n].Habits = e.Pieces![n].Habits; }
            if (v[0] is { Cle: not null, Change: false }) _base.Remove(id); else if (v[0] is { } v0) _base[id] = v0.Copie();
            for (var m = 1; m < scene.Etats.Count; m++) if (scene.Etats[m].Objets.ContainsKey(id)) scene.Etats[m].Objets[id] = v[m]!.Copie();
            return "";
        }
        var r = Instant(j, t); var f = r.Taille > .01 ? r.Taille : 1; double[] pose = [.. e!.T[..7], .. e.T[7..].Select(s => s / f)]; var l = Points(id, j);
        if (e.Vivant)
        { // une lumiere ou un personnage va d'un etat a l'autre, sans points au milieu
            if (j.Va == 1 && (debut || l is not null && t <= l[0].T)) { PoserDes(v, i - 1, e, id); Ranger(id, v); return ""; }
            EcrirePoints(id, [new Cle { T = l is not null && l[0].T < t - Eps ? l[0].T : j.Va == 1 ? 0 : t, P = j.A?.T ?? pose, V = j.Va, C = l?[0].C ?? "fluide" }, new Cle { T = t, P = pose }], vif: e); return "";
        }
        var place = Mettre(j.Ref.Copie(), pose);
        if (!Auto && l is not null)
        { // tout son trajet suit
            var p0 = r.Pose; double[] Lie(double[] p) => Composer(pose, Relatif(p0, p)); foreach (var q in l) q.P = Lie(q.P);
            EcrirePoints(id, l, j.Va == 1 ? Mettre(j.A!.Copie(), Lie(j.A.T)) : null); return "";
        }
        if (l is null)
        {
            if (debut) { PoserDes(v, i - 1, place, id); Ranger(id, v); return ""; }
            EcrirePoints(id, [new Cle { T = 0, P = j.A!.T }, new Cle { T = t, P = pose }]); return $"Point posé {quand}.";
        }
        var ou = l.FindLastIndex(q => Math.Abs(q.T - t) <= Eps && q.V != 0);
        if (ou < 0 && t < l[0].T) ou = 0;
        if (ou == 0 && j.Va == 1) { var p0 = l[0].P; l[0].P = pose; Entrainer(l, 0, p0, pose); EcrirePoints(id, l, Mettre(j.A!.Copie(), pose)); return ""; }
        if (ou >= 0) { var p0 = l[ou].P; l[ou].P = pose; l[ou].E = null; Entrainer(l, ou, p0, pose); EcrirePoints(id, l); return ""; }
        var apres = l.FindIndex(q => q.T > t); var c = new Cle { T = t, P = pose, V = r.Taille > .99 ? 1 : r.Taille };
        if (apres < 0) l.Add(c); else l.Insert(apres, c);
        EcrirePoints(id, l); return $"Point posé {quand}.";
    }

    // ---------------------------------------------------------------- affichage a un instant

    private void PoserDans(string id)
    {
        var e = Courant is { } c ? Vue(id, c) : _base.GetValueOrDefault(id);
        if (e is not null && (e.Cle is null || e.Change)) _modifs[id] = e.Copie(); else _modifs.Remove(id);
        if (e?.Cle is not null && e.N != "") _niveauDe[id] = e.N;
        Synchroniser(id);
    }
    /// <summary>Affiche la scene a un instant d'une etape. Sans instant : a la fin.</summary>
    public void MontrerScene(Scene? scene, Etape? etat, double? t = null, IEnumerable<string>? encore = null)
    {
        Arreter(true);
        if (scene is not null && etat == scene.Etats[0]) (etat, t) = (scene.Etats[1], 0);
        var touches = new HashSet<string>([.. encore ?? [], .. Courant is { } c ? Participants(c.Scene) : [], .. scene is null ? [] : Participants(scene)]);
        Courant = scene is null ? null : new Ici { Scene = scene, Etat = etat!, T = Math.Min(t ?? etat!.Ligne!.Duree, etat!.Ligne!.Duree) };
        foreach (var id in touches) PoserDans(id);
        var v = Visee; Choisir(Choix.Where(id => Fiche(id) is { Masque: false }).ToList()); Visee = v;
        Annoncer(); Version++;
    }
    public void AllerAu(double t) { if (Courant is { } c) MontrerScene(c.Scene, c.Etat, Math.Max(0, Champs.Arr(t))); }
    private double[] LieuDe(Effet e, Scene s, int i, double? t = null) { var p = e.Sur is not null && Suivre(e.Sur, s, i) is { } j ? Instant(j, t ?? e.T).Pose : [0, 0, 0]; return [p[0] + e.X, p[1] + e.Y, p[2] + e.Z]; }
    /// <summary>Les effets qui se voient maintenant : genre, place dans la scene, age, duree, taille, numero.</summary>
    public IEnumerable<(string Genre, Vector3 P, double Age, double Duree, double Echelle, int Graine)> EffetsVus()
    {
        if (Courant is not { } c) yield break;
        var (l, i, t) = (c.Etat.Ligne!.Effets, Rang, c.T); var choisis = _joue is null && Visee?.Effet is { } v ? Ensemble(v) : [];
        for (var n = 0; n < l.Count; n++)
        {
            var e = l[n]; var choisi = choisis.Contains(e); var age = choisi ? Math.Max(.3, t - e.T) : t - e.T;
            if (e.Modele is null || !choisi && (age < 0 || age >= e.Duree)) continue;
            var p = LieuDe(e, c.Scene, i, e.Suit && e.Sur is not null ? Math.Max(e.T, t) : null);
            yield return (Apparitions.Genre(e.Modele), new((float) (p[0] / 100), (float) (p[2] / 100), (float) (p[1] / 100)), age, e.Duree, e.Echelle, n);
        }
    }

    // ---------------------------------------------------------------- jouer

    private static double Maintenant => Environment.TickCount64 / 1000.0;
    /// <summary>Prend la main sur les objets de l'etape, pour les faire bouger sans toucher a la carte.</summary>
    public void Prendre()
    {
        if (_joue is not null || Courant is not { } c) return;
        var g = new List<(string, Trajet, Dictionary<int, double[]>)>(); var choix = Choix.ToList();
        foreach (var id in Participants(c.Scene)) if (Suivre(id) is { L: not null } j) g.Add((id, j, Numerotes(j.Ref).ToDictionary(m => m.N, m => Relatif(j.Ref.T, m.T))));
        _joue = new Lecture { G = g, Choix = choix, T = c.T };
        var v = Visee; Choisir([]); Visee = v;
        foreach (var (id, j, _) in g) { _modifs[id] = j.Ref.Copie(); if (j.Ref.Cle is not null) { _niveauDe[id] = j.Ref.N; chargeur.Cacher(id, j.Ref.N, true); } Retirer(id); Poser(id, _modifs[id]); }
        Annoncer(); Image(c.T);
    }
    private static IEnumerable<(int N, double[] T)> Numerotes(Element e) { if (e.Modele != "") yield return (-1, e.T); for (var i = 0; i < (e.Pieces?.Count ?? 0); i++) yield return (i, e.Pieces![i].T); }
    public void Image(double t)
    {
        if (_joue is not { } j || Courant is null) return;
        j.T = Courant.T = t; _eclats.Clear();
        foreach (var (id, v, places) in j.G)
        {
            var e = Instant(v, t); var l = v.L!;
            if (v.Ref.Vif.S("genre") == "lumiere") { var k = l.Fin > l.Debut ? Math.Clamp((t - l.Debut) / (l.Fin - l.Debut), 0, 1) : t >= l.Fin ? 1 : 0; Eclat(id, v.Va == 1 ? v.A!.Vif : null, v.Vb == 1 ? v.B!.Vif : null, k, e.Pose); }
            var p0 = e.Taille == 1 ? e.Pose : Agrandir(e); PlacerMorceaux(id, n => Composer(p0, places[n]));
        }
    }
    /// <summary>Rend la main : la carte montre l'instant ou l'on s'est arrete.</summary>
    public void Arreter(bool sansChoix = false)
    {
        if (_joue is not { } j) return;
        _joue = null; _eclats.Clear(); Courant!.T = Champs.Arr(j.T);
        foreach (var (id, _, _) in j.G) PoserDans(id);
        if (!sansChoix && j.Choix.Count > 0) { var v = Visee; Choisir(j.Choix.Where(id => Fiche(id) is { Masque: false }).ToList()); Visee = v; }
        Annoncer(); Version++;
        j.Fini?.Invoke();
    }
    /// <summary>Joue la ligne entre deux instants, a l'endroit ou a l'envers.</summary>
    public void LireLigne(double de, double a, Action? fini = null)
    {
        Arreter(true); if (Courant is null) return;
        if (Math.Abs(a - de) < Eps) { fini?.Invoke(); return; }
        Courant.T = de; Prendre();
        var j = _joue!; (j.De, j.A, j.Lit, j.Fini) = (de, a, true, fini); j.Debut = Maintenant;
    }
    /// <summary>Appele a chaque image.</summary>
    public void Battre()
    {
        if (_joue is { Lit: true } j)
        {
            var sens = Math.Sign(j.A - j.De); var t = j.De + sens * Math.Max(0, Maintenant - j.Debut);
            if ((j.A - t) * sens <= 0) { Image(j.A); Arreter(); } else Image(t);
        }
        Marcher();
    }
    private int _marche;
    public void JouerDepuisIci() { if (EnLecture) ArretTotal(); else if (Courant is { } c) LireLigne(c.T >= c.Etat.Ligne!.Duree - Eps ? 0 : c.T, c.Etat.Ligne.Duree); }
    public void ALEnvers() { if (Courant is { } c) LireLigne(c.T <= Eps ? c.Etat.Ligne!.Duree : c.T, 0); }
    public void ArretTotal() { _marche++; if (_joue is { } j) j.Fini = null; Arreter(); }
    /// <summary>Toutes les etapes a la suite.</summary>
    public void Enchainer()
    {
        if (Courant is not { } c) return;
        var (ici, s) = (++_marche, c.Scene);
        void Suite(int k) { if (_marche != ici || Courant?.Scene != s || k >= s.Etats.Count) return; MontrerScene(s, s.Etats[k], 0); LireLigne(0, s.Etats[k].Ligne!.Duree, () => Suite(k + 1)); }
        Suite(1);
    }

    // ---------------------------------------------------------------- annuler, refaire

    private Photo Photographier(IEnumerable<string> ids)
    {
        var l = ids.ToList(); var c = Courant!;
        return new Photo { Scene = c.Scene, Etat = c.Etat, T = c.T, Ids = l, Base = [.. l.Select(id => _base.GetValueOrDefault(id)?.Copie())], Etats = [.. c.Scene.Etats.Select(e => (e, l.Select(id => e.Objets.GetValueOrDefault(id)?.Copie()).ToList(), e.Ligne?.Copie()))] };
    }
    private void Remettre(Photo p)
    {
        Arreter(true); Visee = null;
        for (var i = 0; i < p.Ids.Count; i++) { _touches.Add(p.Ids[i]); if (p.Base[i] is { } b) _base[p.Ids[i]] = b.Copie(); else _base.Remove(p.Ids[i]); }
        foreach (var (e, objets, ligne) in p.Etats) { e.Ligne = ligne?.Copie(); for (var i = 0; i < p.Ids.Count; i++) if (objets[i] is { } o) e.Objets[p.Ids[i]] = o.Copie(); else e.Objets.Remove(p.Ids[i]); }
        _scenesTouchees.Add(p.Scene.Id);
        MontrerScene(p.Scene, p.Etat, p.T, p.Ids);
    }
    /// <summary>Fait un changement sur la ligne, annulable.</summary>
    private void ChangerLigne(IEnumerable<string> ids, Action f, double? t = null, Photo? avant = null)
    {
        Arreter(); var l = ids.ToList(); var p = avant ?? Photographier(l);
        try { f(); } catch { Remettre(p); throw; }
        var c = Courant!; if (t is { } x) c.T = Champs.Arr(x);
        c.T = Math.Min(c.T, c.Etat.Ligne!.Duree); foreach (var id in l) _touches.Add(id); _scenesTouchees.Add(c.Scene.Id);
        Historique(new Pas { A = p, B = Photographier(l) }); MontrerScene(c.Scene, c.Etat, c.T, l); ADeposer();
    }

    // ---------------------------------------------------------------- apparitions toutes pretes

    public List<string> Mobiles() => [.. Choix.Where(id => Fiche(id) is { } e && (e.Modele != "" || e.Pieces is { Count: > 0 }))];
    private (double Haut, double Large, double Cx, double Cy, double Bas) Mesurer(string id, double[] pose) => Boite([id], true) is not { } b ? (100, 100, pose[0], pose[1], pose[2])
        : ((b.Haut.Y - b.Bas.Y) * 100.0, Math.Max(b.Haut.X - b.Bas.X, b.Haut.Z - b.Bas.Z) * 100.0, (b.Bas.X + b.Haut.X) * 50.0, (b.Bas.Z + b.Haut.Z) * 50.0, b.Bas.Y * 100.0);

    /// <summary>Applique un modele aux objets choisis. sorte : entree, sortie ou anim.</summary>
    public void AppliquerPret(string sorte, Pret m, double etale, string ordre, bool effets)
    {
        var ids = Mobiles(); if (ids.Count == 0) throw new Probleme("Choisis d'abord un objet dans la vue.");
        var ligne = Courant!.Etat.Ligne!; var t0 = Courant.T;
        var seuls = ids.Select(id => { var j = Suivre(id)!; var r = Instant(j, t0); return (Id: id, J: j, r.Pose, B: Mesurer(id, r.Pose)); }).ToList();
        if (sorte == "anim" && seuls.Any(s => s.J.Ref.Vivant)) throw new Probleme("Un personnage ou une lumière ne prend pas de points au milieu.");
        var debuts = Departs([.. seuls.Select(s => s.Pose)], ids.Count > 1 ? etale : 0, ordre); var (de, a) = (double.MaxValue, 0.0); var lot = ids.Count > 1 ? Id7() : null;
        ChangerLigne(ids, () =>
        {
            for (var n = 0; n < seuls.Count; n++)
            {
                var (id, j, pose, b) = seuls[n]; var d = m.Duree; var retour = ligne.Duree - d; var l = Points(id, j); var p = pose; var t = t0 >= ligne.Duree - Eps ? Math.Max(0, retour) : t0; var vif = j.Ref.Vivant;
                List<Cle> Pts(double[] p2, double t2) => vif ? [] : [.. m.Points.Select(q => new Cle { T = t2 + q.U * d, P = Apparitions.PoseDe(q, p2, b.Haut, b.Cx, b.Cy), V = q.V, C = q.C, E = sorte })];
                if (sorte == "entree")
                {
                    var cache = l is not null && j.Va == 0; var reste = (l ?? []).Where((q, k) => q.E != "entree" && !(cache && k == 0)).ToList();
                    if (cache) { t = l![0].T >= ligne.Duree - Eps ? Math.Max(0, retour) : l[0].T; p = reste.Count > 0 ? reste[0].P : j.Ref.T; } else { t += debuts[n]; reste = [.. reste.Where(q => q.T > t + Eps)]; }
                    if (cache && reste.Count > 0 && reste[0].V != 0 && (reste.Count == 1 || reste[1].V != 0 && !Bouge(reste[0].P, reste[1].P))) reste.RemoveAt(0); // l'ancienne arrivee
                    reste = [.. reste.Where(q => q.T > t + d + Eps || q.V == 0)]; if (reste.Count > 0 && reste[0].T <= t + d) { var dt = t + d + .5 - reste[0].T; foreach (var q in reste) q.T += dt; }
                    Element? depart = null; if (j.Va == 1) { depart = j.A!.Copie(); depart.Masque = true; }
                    EcrirePoints(id, [new Cle { T = t, P = p, V = 0, C = m.C }, .. Pts(p, t), new Cle { T = t + d, P = p }, .. reste], depart);
                }
                else if (sorte == "sortie")
                {
                    var parti = l is not null && j.Vb == 0; if (parti) l!.RemoveAt(l.Count - 1);
                    if (l is not null) l = [.. l.Where(q => q.E != "sortie")];
                    if (parti && l!.Count > 0) { var q = l[^1]; (t, p) = (q.T, q.P); l.RemoveAt(l.Count - 1); if (l.Count == 0) l = null; } else t += debuts[n];
                    l = [.. (l ?? []).Where(q => q.T < t - Eps), new Cle { T = t, P = p, C = m.C }, .. Pts(p, t), new Cle { T = t + d, P = p, V = 0 }];
                    if (j.Va == 1 && l[0].T > Eps && !parti && j.L is null) l[0].T = t;
                    EcrirePoints(id, l);
                }
                else
                {
                    t += debuts[n]; var avant = (l ?? []).Where(q => q.T < t - Eps).ToList(); var apres = (l ?? []).Where(q => q.T > t + d + Eps || q.V == 0 && q.T > t).ToList();
                    if (apres.Count > 0 && apres[0].T <= t + d) { var dt = t + d + .1 - apres[0].T; foreach (var q in apres) q.T += dt; }
                    EcrirePoints(id, [.. avant, new Cle { T = t, P = p, C = m.C }, .. Pts(p, t), new Cle { T = t + d, P = p }, .. apres]);
                }
                (de, a) = (Math.Min(de, t), Math.Max(a, t + d));
                ligne.Effets.RemoveAll(e => e.Sur == id && e.Lie == sorte);
                if (!effets || m.Effet is not { } ef || n >= 12) continue;
                var (cx, cy, cz) = (Champs.Arr(b.Cx - pose[0]), Champs.Arr(b.Cy - pose[1]), Champs.Arr(b.Bas - pose[2] + (ef.Centre ? b.Haut / 2 : 0))); var (nom, chemin, _) = Apparitions.Effets[ef.Effet];
                ligne.Effets.Add(new Effet { Id = Id7(), Nom = nom, Modele = chemin, T = Champs.Arr(t + ef.U * d), Duree = 3, Echelle = Champs.Arr(Math.Min(8, Math.Max(.5, Math.Max(b.Haut, b.Large) / 200))), Sur = id, X = cx, Y = cy, Z = cz, Lie = sorte, Lot = lot });
                if (n < 3 && m.Son is { } son) ligne.Effets.Add(new Effet { Id = Id7(), Nom = Apparitions.NomDuSon(son.Nom), Son = son.Nom, T = Champs.Arr(t + son.U * d), Duree = 1, Portee = 5000, Sur = id, X = cx, Y = cy, Z = cz, Lie = sorte, Lot = lot });
            }
            foreach (var e in ligne.Effets) ligne.Duree = Math.Max(ligne.Duree, Math.Ceiling(e.T * 2) / 2);
        }, 0);
        // On le voit tout de suite, puis le curseur se pose la ou l'objet est en place.
        var fin = sorte == "sortie" ? de : a;
        LireLigne(Math.Max(0, de - .3), Math.Min(Courant.Etat.Ligne!.Duree, a + .4), () => { if (Courant is not null && _joue is null) { AllerAu(fin); Choisir(ids.Where(id => _modifs.GetValueOrDefault(id)?.Masque != true).ToList()); } });
    }

    // ---------------------------------------------------------------- effets et sons

    private (double X, double Y, double Z) PointDevant() { var v = Devant(); return (Champs.Arr(v.X * 100.0), Champs.Arr(v.Z * 100.0), Champs.Arr(v.Y * 100.0)); }
    public void AjouterEffet(bool son, string nom, string chemin)
    {
        var id = Mobiles().FirstOrDefault(); var ligne = Courant!.Etat.Ligne!; var t = Courant.T >= ligne.Duree - Eps ? Math.Max(0, ligne.Duree - 1) : Courant.T; var e = new Effet { Id = Id7(), Nom = nom, T = Champs.Arr(t) };
        if (son) (e.Son, e.Duree, e.Portee) = (chemin, 1, 5000); else (e.Modele, e.Duree, e.Echelle) = (chemin, 3, 1);
        if (id is not null) { var pose = Instant(Suivre(id)!, t).Pose; var b = Mesurer(id, pose); (e.Sur, e.X, e.Y, e.Z) = (id, Champs.Arr(b.Cx - pose[0]), Champs.Arr(b.Cy - pose[1]), Champs.Arr(b.Bas - pose[2] + b.Haut / 2)); } else (e.X, e.Y, e.Z) = PointDevant();
        ChangerLigne([], () => { ligne.Effets.Add(e); }, t); Visee = new Vise(null, 0, e.Id);
    }
    /// <summary>Les effets poses ensemble, pour plusieurs objets, se montrent et se reglent d'un bloc.</summary>
    public List<Effet> Ensemble(string id) { var l = Courant?.Etat.Ligne!.Effets ?? []; var e = l.Find(k => k.Id == id); return e is null ? [] : e.Lot is null ? [e] : [.. l.Where(k => k.Lot == e.Lot && k.Son is null == e.Son is null).OrderBy(k => k.T)]; }
    public void ReglerEffet(string id, Action<Effet>? f, double? t = null)
    {
        var l = Ensemble(id).Select(e => e.Id).ToHashSet(); if (l.Count == 0) return;
        ChangerLigne([], () =>
        {
            var ligne = Courant!.Etat.Ligne!; var tous = ligne.Effets.Where(e => l.Contains(e.Id)).ToList(); var t0 = tous.First(e => e.Id == id).T;
            var dt = t is { } x ? Math.Max(-tous.Min(k => k.T), Math.Min(ligne.Duree - tous.Max(k => k.T), x - t0)) : 0;
            foreach (var k in tous) { f?.Invoke(k); k.T = Champs.Arr(k.T + dt); }
        });
    }
    public void PlacerEffet(string id) { var l = Ensemble(id).Select(e => e.Id).ToHashSet(); var v = Visee; ChangerLigne([], () => { var ligne = Courant!.Etat.Ligne!; ligne.Effets.RemoveAll(k => k.Id != id && l.Contains(k.Id)); var e = ligne.Effets.First(k => k.Id == id); (e.Sur, e.Suit, e.Lie, e.Lot) = (null, false, null, null); (e.X, e.Y, e.Z) = PointDevant(); }); Visee = v; }
    public void OterEffet(string id) { Visee = null; var l = Ensemble(id).Select(e => e.Id).ToHashSet(); ChangerLigne([], () => Courant!.Etat.Ligne!.Effets.RemoveAll(k => l.Contains(k.Id))); }

    // ---------------------------------------------------------------- points et pistes

    /// <summary>Ajoute un point a l'instant du curseur, sans rien bouger.</summary>
    public void AjouterPoint()
    {
        var ids = Mobiles(); if (ids.Count == 0) throw new Probleme("Choisis d'abord un objet dans la vue.");
        var t = Courant!.T;
        ChangerLigne(ids, () =>
        {
            foreach (var id in ids)
            {
                var j = Suivre(id)!; var l = Points(id, j); var r = Instant(j, t); if (j.Ref.Vivant) continue;
                if (l is null) { if (t > Eps) Courant.Etat.Ligne!.Pistes[id] = new Bande { Debut = t, Fin = t, Points = [new Cle { T = t, P = [.. j.Ref.T] }] }; continue; } // il restera en place jusque-la
                if (l.Any(q => Math.Abs(q.T - t) <= Eps)) continue;
                var p = new Cle { T = t, P = r.Pose, V = r.Taille }; var k = l.FindIndex(q => q.T > t);
                if (k < 0) { if (l[^1].V != 0) l.Add(p); } else if (k == 0) { if (j.Va == 1) l[0].T = t; } else l.Insert(k, p);
                EcrirePoints(id, l);
            }
        });
        if (ids.Count == 1) { var n = Points(ids[0])?.FindIndex(q => Math.Abs(q.T - t) <= Eps) ?? -1; Visee = n >= 0 ? new Vise(ids[0], n, null) : null; }
    }
    public void OterPoint(string id, int n)
    {
        if (Points(id) is not { } l || Suivre(id) is not { } j || n >= l.Count) return;
        if (n == 0) throw new Probleme("Le premier point est le départ de l'objet. Pour qu'il ne bouge plus, retire-le de la ligne.");
        if (n == l.Count - 1) { if (l.Count == 2) { RetirerDeLaLigne([id]); return; } if (j.Vb == 0) throw new Probleme("C'est l'instant où il disparaît. Retire-le de la ligne pour qu'il reste."); }
        Visee = null; ChangerLigne([id], () => { l.RemoveAt(n); EcrirePoints(id, l); });
    }
    public void Courber(string id, int n, string c) { var v = Visee; ChangerLigne([id], () => { var l = Points(id)!; l[n - 1].C = c; EcrirePoints(id, l); }); Visee = v; }
    /// <summary>L'objet ne bouge plus : il reste en place du debut a la fin.</summary>
    public void RetirerDeLaLigne(List<string> ids)
    {
        Visee = null;
        ChangerLigne(ids, () =>
        {
            foreach (var id in ids)
            {
                if (Suivre(id) is not { } j) continue;
                var i = Rang; var v = Partout(id); var p = Points(id, j); var ligne = Courant!.Etat.Ligne!;
                var e = j.Va == 1 ? j.A! : Mettre(j.Ref.Copie(), p?.Where((q, n) => n > 0 && q.V != 0 && q.E != "entree").FirstOrDefault()?.P ?? j.Ref.T);
                if (j.Va == 0) for (var m = i - 1; m >= 0 && !Vu(v[m]); m--) { v[m] = e.Copie(); if (m < i - 1) Courant.Scene.Etats[m + 1].Ligne!.Pistes.Remove(id); }
                PoserDes(v, i, e, id); ligne.Pistes.Remove(id); ligne.Effets.RemoveAll(k => k.Sur == id && k.Lie is not null); Ranger(id, v);
            }
        });
    }
    /// <summary>Un glisser sur la ligne de temps : ses valeurs au debut, pour decaler et pour annuler.</summary>
    public sealed class Prise { internal object Photo = null!; internal List<string> Ids = []; internal Ligne Ligne = null!; }
    public Prise Saisir(IEnumerable<string> ids)
    {
        Arreter(); var l = ids.ToList(); var ligne = Courant!.Etat.Ligne!; var p = Photographier(l);
        foreach (var id in l) if (Suivre(id) is { L: { } b } && !ligne.Pistes.ContainsKey(id)) ligne.Pistes[id] = b.Copie();
        return new Prise { Photo = p, Ids = l, Ligne = ligne.Copie() };
    }
    public double Glisser(Prise g, double dt)
    {
        var ligne = Courant!.Etat.Ligne!; var l = g.Ids.Select(id => g.Ligne.Pistes.GetValueOrDefault(id)).Where(q => q is not null).ToList(); if (l.Count == 0) return 0;
        dt = Math.Max(-l.Min(q => q!.Debut), Math.Min(ligne.Duree - l.Max(q => q!.Fin), dt));
        foreach (var id in g.Ids) if (g.Ligne.Pistes.GetValueOrDefault(id) is { } a) { var q = ligne.Pistes[id]; (q.Debut, q.Fin) = (Champs.Arr(a.Debut + dt), Champs.Arr(a.Fin + dt)); for (var n = 0; n < q.Points.Count; n++) q.Points[n].T = Champs.Arr(a.Points[n].T + dt); }
        for (var n = 0; n < ligne.Effets.Count; n++) if (g.Ligne.Effets[n] is { Sur: { } sur, Lie: not null } a && g.Ids.Contains(sur)) ligne.Effets[n].T = Champs.Arr(Math.Max(0, a.T + dt));
        return dt;
    }
    /// <summary>Deplace un seul point dans le temps, sans depasser ses voisins.</summary>
    public double GlisserPoint(Prise g, string id, int n, double t)
    {
        var a = g.Ligne.Pistes[id]; double[] ts = [a.Debut, .. a.Points.Select(k => k.T), a.Fin]; var ligne = Courant!.Etat.Ligne!; var q = ligne.Pistes[id]; var bout = ts.Length - 1;
        if (n == 1 && bout > 1 && ts[1] - ts[0] < Eps) n = 0; if (n == bout - 1 && n > 0 && ts[bout] - ts[n] < Eps) n = bout; // deux points au meme instant avancent ensemble
        var avant = n == 0 ? 0 : n == bout && n > 1 && ts[n] - ts[n - 1] < Eps ? ts[n - 2] : ts[n - 1]; var apres = n == 0 && bout > 1 && ts[1] - ts[0] < Eps ? ts[2] : n < bout ? ts[n + 1] : 0;
        t = Champs.Arr(Math.Max(n > 0 ? avant + .05 : 0, Math.Min(n < bout ? Math.Max(ts[n], apres - .05) : ligne.Duree, t)));
        if (n == 0) { q.Debut = t; if (a.Points.Count > 0 && a.Points[0].T - a.Debut < Eps) q.Points[0].T = t; }
        else if (n == bout) { q.Fin = t; if (a.Points.Count > 0 && a.Fin - a.Points[^1].T < Eps) q.Points[^1].T = t; } else q.Points[n - 1].T = t;
        return t;
    }
    public void Lacher(Prise g, double t) => ChangerLigne(g.Ids, () => { }, t, (Photo) g.Photo);
    public void Durer(double d)
    {
        var ligne = Courant!.Etat.Ligne!; var mini = ligne.Pistes.Values.Select(q => q.Fin).Concat(ligne.Effets.Select(e => e.T)).Append(.5).Max(); d = Math.Clamp(d, .5, 600);
        if (d < mini) Dire?.Invoke($"Le dernier point est à {EnSecondes(mini)} : la durée s'arrête là. Avance-le pour raccourcir.");
        var colle = Courant.T >= ligne.Duree - Eps; d = Math.Max(d, mini); ChangerLigne([], () => ligne.Duree = Champs.Arr(d), colle ? d : null);
    }
    private static readonly System.Globalization.CultureInfo Francais = new(System.Globalization.CultureInfo.InvariantCulture.Name) { NumberFormat = { NumberDecimalSeparator = "," } };
    public static string EnSecondes(double t) => (Math.Floor(t * 100 + .5) / 100).ToString("0.##", Francais) + " s";
    /// <summary>Suppr : le point ou l'effet choisi sur la ligne passe avant l'objet.</summary>
    public bool EffacerVisee()
    {
        if (Visee is not { } v || Courant is null || _joue is not null) return false;
        if (v.Effet is { } e) OterEffet(e); else OterPoint(v.Id!, v.N);
        return true;
    }

    // ---------------------------------------------------------------- scenes et etapes

    private static string Propre(string nom, IEnumerable<string> pris)
    {
        nom = nom.Trim(); if (nom.Length is 0 or > 30 || !System.Text.RegularExpressions.Regex.IsMatch(nom, @"^[\p{L}\p{N} _\-]+$")) throw new Probleme("Nom : lettres, chiffres, espaces, - et _, trente au plus.");
        return pris.Any(p => p.Equals(nom, StringComparison.CurrentCultureIgnoreCase)) ? throw new Probleme("Ce nom est déjà pris.") : nom;
    }
    public void NouvelleScene(string nom)
    {
        var s = new Scene { Id = Id7(), Nom = Propre(nom, _scenes.Select(x => x.Nom)), Etats = [new Etape { Id = Id7(), Nom = "Départ", Reglages = Etape.Regles(null) }, new Etape { Id = Id7(), Nom = "Fin", Reglages = Etape.Regles(null), Ligne = new Ligne() }] };
        _scenes.Add(s); _scenesTouchees.Add(s.Id); MontrerScene(s, s.Etats[1], 0); ADeposer();
    }
    /// <summary>Une etape de plus, qui part de la fin de celle qu'on regarde.</summary>
    public void NouvelleEtape(string nom)
    {
        var (s, ici, i) = (Courant!.Scene, Courant.Etat, Rang); var e = new Etape { Id = Id7(), Nom = Propre(nom, s.Etats.Select(x => x.Nom)), Reglages = (JsonObject) ici.Reglages.DeepClone(), Ligne = new Ligne() };
        foreach (var (k, v) in ici.Objets) e.Objets[k] = v.Copie();
        s.Etats.Insert(i + 1, e); OublierHistorique(); _scenesTouchees.Add(s.Id); MontrerScene(s, e, 0); ADeposer();
    }
    public void RenommerEtape(Etape e, string nom) { var s = Courant!.Scene; e.Nom = Propre(nom, s.Etats.Where(x => x != e).Select(x => x.Nom)); _scenesTouchees.Add(s.Id); ADeposer(); }
    public void ReglerScene(Action<Scene> f) { var s = Courant!.Scene; f(s); _scenesTouchees.Add(s.Id); ADeposer(); }
    public void SupprimerScene(bool etape)
    {
        var (s, e) = (Courant!.Scene, Courant.Etat); var ids = Participants(s); Arreter(true); _scenesTouchees.Add(s.Id);
        if (etape) { s.Etats.Remove(e); MontrerScene(s, s.Etats[1], null, ids); } else { _scenes.Remove(s); MontrerScene(null, null, null, ids); }
        // Un ajout qui n'existait que la disparait avec.
        foreach (var id in ids) if (_base.GetValueOrDefault(id) is { Cle: null, Masque: true } && !Autres(id)) { _touches.Add(id); _base.Remove(id); _modifs.Remove(id); Synchroniser(id); }
        OublierHistorique(); ADeposer(); Version++;
    }

    // ---------------------------------------------------------------- fichier

    /// <summary>Une etape reglee avant la ligne de temps : ses reglages deviennent des points.</summary>
    private void Convertir(Scene s, int i)
    {
        var e = s.Etats[i]; var r = e.Reglages; e.Ligne = new Ligne { Duree = 1 };
        var ids = s.Etats[i - 1].Objets.Keys.Concat(e.Objets.Keys).Distinct().Select(id => (Id: id, J: Suivre(id, s, i))).Where(v => v.J?.L is not null).ToList();
        var debuts = Departs([.. ids.Select(v => (v.J!.Va == 1 ? v.J.A! : v.J.B!).T)], r.D("etale"), r.S("ordre")); var duree = r.D("duree");
        for (var n = 0; n < ids.Count; n++)
        {
            var (id, j) = (ids[n].Id, ids[n].J!); var o = e.Objets.GetValueOrDefault(id)?.Brut; var style = j.Ref.Vivant ? "glisser" : o.S("style") is { Length: > 0 } st ? st : r.S("style"); var debut = Champs.Arr(debuts[n] + o.D("retard")); var net = style == "net" || duree == 0; var fin = net ? debut : Champs.Arr(debut + duree);
            double[] pas = net || style == "glisser" ? [] : style == "tourbillon" ? [.. Enumerable.Range(1, 7).Select(k => k / 8.0)] : [.25, .5, .75];
            var (a, b) = (j.Va == 1 ? j.A!.T : j.B!.T, j.Vb == 1 ? j.B!.T : j.A!.T);
            e.Ligne.Pistes[id] = new Bande { Debut = debut, Fin = fin, C = net ? "net" : "fluide", Points = [.. pas.Select(k => { var q = Mouvement.Etape(a, j.Va, b, j.Vb, k, style, r.D("hauteur")); return new Cle { T = Champs.Arr(debut + k * duree), P = q.Pose, V = q.Taille }; })] };
            e.Ligne.Duree = Math.Max(e.Ligne.Duree, Math.Ceiling(fin * 2) / 2);
            if (r.B("nuage") && j.Va != j.Vb && n < 12) e.Ligne.Effets.Add(new Effet { Id = Id7(), Nom = Apparitions.Effets[3].Nom, Modele = Apparitions.Effets[3].Chemin, T = debut, Duree = 3, Sur = id });
        }
        if (r.S("son") is { Length: > 0 } son && ids.Count > 0) e.Ligne.Effets.Add(new Effet { Id = Id7(), Nom = Apparitions.NomDuSon(son), Son = son, Duree = 1, X = Champs.Arr(ids.Average(v => v.J!.Ref.T[0])), Y = Champs.Arr(ids.Average(v => v.J!.Ref.T[1])), Z = Champs.Arr(ids.Average(v => v.J!.Ref.T[2])) });
    }
    private static Scene LireScene(JsonObject o)
    {
        var s = new Scene { Id = o.S("id"), Nom = o.S("nom"), Declencheur = (JsonObject?) o.O("declencheur")?.DeepClone() ?? new JsonObject { ["type"] = "commande" } };
        foreach (var k in o.L("etats"))
        {
            var e = new Etape { Id = k.S("id"), Nom = k.S("nom"), Reglages = Etape.Regles(k.O("reglages")), Ligne = s.Etats.Count > 0 && k.O("ligne") is { } l ? Ligne.Lire(l) : null, DunCoup = k["envers"] is JsonValue v && v.TryGetValue<bool>(out var x) && !x };
            foreach (var c in k.L("objets")) if (Element.Lire((JsonObject) c.DeepClone()) is { } el) e.Objets[el.Id] = el;
            k.Remove("objets"); e.Brut = (JsonObject) k.DeepClone(); s.Etats.Add(e);
        }
        o.Remove("etats"); s.Brut = (JsonObject) o.DeepClone();
        return s;
    }
    private void LireScenes(JsonArray? l)
    {
        _scenes = [.. (l ?? []).OfType<JsonObject>().Select(LireScene)];
        foreach (var s in _scenes) foreach (var e in s.Etats) foreach (var o in e.Objets.Values) if (o.Cle is not null && o.N != "") _niveauDe[o.Id] = o.N;
        foreach (var s in _scenes)
        {
            while (s.Etats.Count < 2) s.Etats.Add(new Etape { Id = Id7(), Nom = s.Etats.Count == 0 ? "Départ" : "Fin", Reglages = Etape.Regles(null), Ligne = s.Etats.Count == 0 ? null : new Ligne() });
            for (var i = 1; i < s.Etats.Count; i++) if (s.Etats[i].Ligne is null) Convertir(s, i);
        }
    }
    private static JsonObject EcrireScene(Scene s)
    {
        var o = (JsonObject?) s.Brut?.DeepClone() ?? [];
        (o["id"], o["nom"], o["declencheur"]) = (s.Id, s.Nom, s.Declencheur.DeepClone());
        o["etats"] = new JsonArray([.. s.Etats.Select(e =>
        {
            var k = (JsonObject?) e.Brut?.DeepClone() ?? [];
            (k["id"], k["nom"], k["reglages"]) = (e.Id, e.Nom, e.Reglages.DeepClone()); k["objets"] = new JsonArray([.. e.Objets.Values.Select(x => (JsonNode) x.Ecrire())]);
            if (e.Ligne is not null) k["ligne"] = e.Ligne.Ecrire(); if (e.DunCoup) k["envers"] = false; else k.Remove("envers");
            return (JsonNode) k;
        })]);
        return o;
    }
}
