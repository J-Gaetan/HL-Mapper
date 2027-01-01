using System.Numerics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static HLExtracteur.Mouvement;

namespace HLExtracteur.Natif;

/// <summary>Un choix de l'onglet Vivants : un personnage, une creature, une lumiere, un son…</summary>
public sealed record Modele3(string Id, string Nom, string Corps = "", string Tenue = "", string Modele = "", string Sorte = "", string Couleur = "", double Force = 0, double Portee = 0, double Angle = 50, string Dit = "");
public sealed record GenreVif(string Nom, string Un, string Kind, string Modele, double Haut = 0, bool Marche = false);

/// <summary>Ce qu'Arcane MP fait vivre sans modele pose : personnages, creatures, ennemis, lumieres, sons, effets, textes, zones, murs.</summary>
public static class Catalogue
{
    public static readonly OrderedDictionary<string, GenreVif> Genres = new()
    {
        ["personnage"] = new("Personnages", "Personnage", "characters", "~personnage", Marche: true), ["creature"] = new("Créatures et animaux", "Créature", "beasts", "~creature", Marche: true), ["ennemi"] = new("Ennemis et alliés", "Combattant", "npcs", "~ennemi", Marche: true),
        ["lumiere"] = new("Lumières", "Lumière", "lights", "~lampe", 2), ["son"] = new("Sons", "Son", "sounds", "~son", 1.2), ["effet"] = new("Effets magiques", "Effet", "effects", "~effet", .3), ["autre"] = new("Textes, zones, murs invisibles", "", "", ""),
        ["texte"] = new("", "Texte", "labels", "~texte", 2), ["zone"] = new("", "Zone", "zones", "~zone-boite"), ["mur"] = new("", "Mur invisible", "barriers", "~mur"), ["point"] = new("", "Point nommé", "points", "~point"),
    };
    public static readonly (string Cle, string Nom, double Vitesse)[] Allures = [("walk", "Marche", 150), ("jog", "Trot", 350), ("sprint", "Course", 600)];
    public static readonly (string Cle, string Nom)[] Boucles = [("pingpong", "Aller-retour"), ("loop", "En boucle"), ("once", "Une fois")];
    /// <summary>Par genre, des groupes : Professeurs, Eleves…</summary>
    public static readonly Dictionary<string, List<(string Titre, List<Modele3> L)>> Listes = Lire();

    private static Dictionary<string, List<(string, List<Modele3>)>> Lire()
    {
        using var f = typeof(Catalogue).Assembly.GetManifestResourceStream("web/catalogue.json")!; var o = JsonNode.Parse(f)!.AsObject(); var r = new Dictionary<string, List<(string, List<Modele3>)>>();
        static Modele3 M(JsonObject m) => new(m.S("id"), m.S("nom"), m.S("corps"), m.S("tenue"), m.S("modele"), m.S("sorte"), m.S("couleur"), m.D("force"), m.D("portee"), m.D("angle", 50));
        foreach (var (genre, cle) in new[] { ("personnage", "PERSONNES"), ("creature", "BETES"), ("ennemi", "ENNEMIS") }) r[genre] = [.. o[cle]!.AsObject().Select(g => (g.Key, g.Value!.AsArray().Select(m => M(m!.AsObject())).ToList()))];
        r["lumiere"] = [("", o["LUEURS"]!.AsArray().Select(m => M(m!.AsObject())).ToList())];
        r["autre"] = [("", [new("texte", "Texte flottant", Dit: "Un panneau que les joueurs lisent en approchant"), new("zone-boite", "Zone carrée", Dit: "Dangereuse ou suivie par tes scripts"), new("zone-boule", "Zone ronde", Dit: "Dangereuse ou suivie par tes scripts"), new("mur", "Mur invisible", Dit: "Bloque les joueurs, les sorts, ou les deux"), new("point", "Point nommé", Dit: "Une destination pour la commande tp et tes scripts")])];
        return r;
    }
    public static string Lisible(string nom) => Regex.Replace(Regex.Replace(nom, "^VFX_NS_", "", RegexOptions.IgnoreCase), "^(Play|Stop)_", "", RegexOptions.IgnoreCase).Replace('_', ' ').Trim();
}

public sealed partial class Atelier
{
    private const double Debout = 90; // Arcane MP place un corps par son centre, 90 cm au-dessus du sol
    public const int MaxPoints = 63; // 64 avec le depart
    /// <summary>Compose l'apparence d'un personnage : ses modeles, la place de sa tete, et si le jeu a son corps entier.</summary>
    public Func<string, string, string, (List<string> Modeles, float[]? Tete, bool Exact)>? Figurer;
    private static readonly double[] Face = Angles.Vers(0, -90, 0); // les modeles animes du jeu regardent vers Y, les personnages vers X

    private static string Silhouette(string genre, Modele3 r) => r.Sorte == "spot" ? "~projecteur" : r.Id == "zone-boule" ? "~zone-boule" : Catalogue.Genres[genre].Modele;
    private bool Lisible(string modele) => chargeur.BoiteDe(modele) is not null;
    /// <summary>Donne a un element son apparence dans la vue. Peut lire des fichiers du jeu : a appeler hors de la fenetre.</summary>
    private void Habiller(Element e, string genre, Modele3 r)
    {
        var l = new List<(string Modele, float[]? T)>(); var exact = false;
        if (r.Modele != "") l.Add((r.Modele, null));
        else if (genre == "personnage" && r.Corps != "" && Figurer is not null) try { var f = Figurer(r.Id, r.Corps, r.Tenue); exact = f.Exact; for (var i = 0; i < f.Modeles.Count; i++) l.Add((f.Modeles[i], f.Tete is not null && i == f.Modeles.Count - 1 ? f.Tete : null)); } catch (Probleme) { /* la silhouette suffira */ }
        l = [.. l.Where(m => Lisible(m.Modele))];
        if (l.Count > 0)
        {
            e.Modele = ""; double[] face = [0, 0, 0, .. Face, 1, 1, 1];
            e.Pieces = [.. l.Select(m => new Morceau { Modele = m.Modele, G = "vivants", T = Composer(e.T, Composer(face, [m.T?[0] ?? 0, m.T?[1] ?? 0, m.T?[2] ?? 0, 0, 0, 0, 1, 1, 1, 1])) })];
        }
        else (e.Modele, e.Pieces) = (Silhouette(genre, r), null);
        if (genre == "personnage") e.Noter("approche", r.Modele == "" && !exact);
    }
    private static JsonObject Defauts(string genre, Modele3 r) => genre switch
    {
        "personnage" => new() { ["ref"] = r.Id, ["nom"] = "", ["trajet"] = null },
        "creature" => new() { ["ref"] = r.Id, ["nom"] = "", ["attitude"] = "friendly", ["repos"] = "wander", ["immobile"] = false, ["capturable"] = false, ["trajet"] = null },
        "ennemi" => new() { ["ref"] = r.Id, ["attitude"] = "hostile", ["repos"] = "native", ["immobile"] = false, ["vie"] = 0, ["retour"] = 0, ["trajet"] = null },
        "lumiere" => new() { ["sorte"] = r.Sorte, ["couleur"] = r.Couleur, ["force"] = r.Force, ["portee"] = r.Portee, ["angle"] = r.Angle, ["ombres"] = false },
        "son" => new() { ["ref"] = NomDe(r.Id), ["portee"] = 2000 }, "effet" => new() { ["ref"] = r.Id, ["portee"] = 10000 },
        "texte" => new() { ["texte"] = "Mon texte", ["taille"] = 22, ["portee"] = 3000 }, "zone" => new() { ["forme"] = r.Id == "zone-boule" ? "boule" : "boite", ["degats"] = 0 },
        "mur" => new() { ["joueurs"] = true, ["sorts"] = false }, _ => [],
    };

    /// <summary>Prepare un nouvel element a cet endroit, tourne vers la camera.</summary>
    public Element Creer(string genre, Modele3 r, Vector3 ou, Vector3 oeil)
    {
        if (genre == "autre") genre = r.Id.Split('-')[0];
        var g = Catalogue.Genres[genre]; ou.Y += (float) g.Haut; var lacet = Math.Atan2(oeil.Z - ou.Z, oeil.X - ou.X) * 180 / Math.PI;
        double[] taille = genre == "mur" ? [.2, 4, 3] : genre == "zone" ? r.Id == "zone-boule" ? [6, 6, 6] : [6, 6, 3] : [1, 1, 1];
        var e = new Element
        {
            Modele = Silhouette(genre, r), Classe = g.Un, Nom = r.Nom != "" ? r.Nom : Catalogue.Lisible(NomDe(r.Id)), G = "vivants",
            T = [ou.X * 100.0, ou.Z * 100.0, ou.Y * 100.0, .. r.Sorte == "spot" ? Angles.Vers(-90, 0, 0) : genre == "zone" ? Angles.Vers(0, 0, 0) : Angles.Vers(0, lacet, 0), .. taille],
        };
        var vif = Defauts(genre, r); vif["genre"] = genre; e.Vif = vif;
        Habiller(e, genre, r);
        return e;
    }
    /// <summary>Change ce qu'est un element, sans toucher a sa place, son trajet ni ses autres reglages.</summary>
    public Element? Changer(Element depuis, Modele3 r)
    {
        var e = depuis.Copie(); if (e.Vif is not { } v) return null;
        var g = v.S("genre"); var d = Defauts(g, r);
        if (g == "lumiere") { foreach (var (k, x) in d) if (k != "ombres") v[k] = x?.DeepClone(); } else v["ref"] = d["ref"]?.DeepClone();
        e.Nom = r.Nom != "" ? r.Nom : Catalogue.Lisible(NomDe(r.Id));
        Habiller(e, g, r);
        return e;
    }
    public void Remplacer(Element e) { Modifier([(e.Id, e)]); Choisir([e.Id]); }
    public void Regler(string id, Action<JsonObject> f) => Editer(id, e => { if (e.Vif is { } v) f(v); });

    // ---------------------------------------------------------------- trajets

    private static double R1(double v) => Champs.Fixe(v, 1);
    public static List<double[]> PointsDuTrajet(Element e) => [.. (e.Vif.O("trajet")?["points"] as JsonArray)?.Select(p => p!.AsArray().Select(v => v!.GetValue<double>()).ToArray()) ?? []];
    /// <summary>Depart compris, en centimetres du jeu.</summary>
    public static List<double[]> Absolus(Element e) => [[e.T[0], e.T[1], e.T[2]], .. PointsDuTrajet(e).Select(p => new[] { p[0] + e.T[0], p[1] + e.T[1], p[2] + e.T[2] })];
    public string? Trace { get; private set; } // l'element dont on dessine le trajet a la souris
    public void Tracer(string? id) { Animer(null); Trace = id; Version++; }
    private static double[] Relatif3(Element e, Vector3 p) => [R1(p.X * 100.0 - e.T[0]), R1(p.Z * 100.0 - e.T[1]), R1(p.Y * 100.0 - e.T[2])];
    public void AjouterPointTrajet(Vector3 p)
    {
        if (Trace is not { } id || _modifs.GetValueOrDefault(id)?.Copie() is not { Vif: { } v } e) { Trace = null; return; }
        if (v.O("trajet") is not { } t) v["trajet"] = t = new JsonObject { ["points"] = new JsonArray(), ["boucle"] = "pingpong", ["allure"] = "walk", ["pause"] = 0 };
        var l = (JsonArray) t["points"]!; if (l.Count >= MaxPoints) throw new Probleme($"Un trajet a {MaxPoints} points au plus.");
        l.Add((JsonNode) Champs.A(Relatif3(e, p))); Modifier([(id, e)]);
    }
    public void RetirerPointTrajet(string id) => Regler(id, v => { if (v.O("trajet")?["points"] is JsonArray { Count: > 0 } l) { l.RemoveAt(l.Count - 1); if (l.Count == 0) v["trajet"] = null; } });
    private Element? _trajetAvant; private int _trajetSaisi = -1;
    public bool PointSaisi => _trajetSaisi >= 0;
    public void SaisirPoint(int i) { _trajetSaisi = i; _trajetAvant = _modifs.GetValueOrDefault(Trace!)?.Copie(); }
    public void GlisserPoint(Vector3 p) { if (Trace is { } id && _modifs.GetValueOrDefault(id) is { } e && e.Vif.O("trajet")?["points"] is JsonArray l && _trajetSaisi < l.Count) { l[_trajetSaisi] = Champs.A(Relatif3(e, p)); Version++; } }
    public void LacherPoint() { var id = Trace!; _trajetSaisi = -1; Noter([(id, _trajetAvant)]); _trajetAvant = null; }

    /// <summary>Etapes d'un tour complet, en secondes : marcher de A a B, ou attendre en B.</summary>
    public static List<(double[]? A, double[] B, double D)> Tour(Element e)
    {
        var s = new List<(double[]?, double[], double)>(); if (PointsDuTrajet(e).Count == 0) return s;
        var t = e.Vif.O("trajet"); var boucle = t.S("boucle", "pingpong"); var l = Absolus(e); if (boucle == "loop") l.Add(l[0]); else if (boucle == "pingpong") l.AddRange(l.SkipLast(1).Reverse().ToList());
        var v = Catalogue.Allures.FirstOrDefault(a => a.Cle == t.S("allure"), Catalogue.Allures[0]).Vitesse; var pause = t.D("pause");
        for (var i = 1; i < l.Count; i++) { var d = Hypot(l[i][0] - l[i - 1][0], l[i][1] - l[i - 1][1], l[i][2] - l[i - 1][2]); if (d > 1) s.Add((l[i - 1], l[i], d / v)); if (pause > 0) s.Add((null, l[i], pause)); }
        if (boucle == "once") s.Add((null, l[^1], 2));
        return s;
    }
    private sealed class Marcheur { public required Element E; public required List<(double[]? A, double[] B, double D)> Etapes; public double Total, Cap; public required Dictionary<int, double[]> Places; }
    private Dictionary<string, Marcheur>? _marcheurs; private double _departMarche;
    public bool EnMarche => _marcheurs is not null;
    /// <summary>Fait marcher ceux qui ont un trajet, sans rien changer a la carte. null : arrete.</summary>
    public void Animer(IEnumerable<string>? ids)
    {
        if (_marcheurs is { } m) { _marcheurs = null; foreach (var id in m.Keys) Synchroniser(id); Version++; }
        if (ids is null) return;
        var l = ids.Where(id => _modifs.GetValueOrDefault(id) is { Masque: false, Vivant: true } e && PointsDuTrajet(e).Count > 0).ToList();
        if (l.Count == 0) { Dire?.Invoke("Personne n'a de trajet pour le moment."); return; }
        Choisir([]); Trace = null;
        _marcheurs = l.ToDictionary(id => id, id => { var e = _modifs[id].Copie(); var etapes = Tour(e); return new Marcheur { E = e, Etapes = etapes, Total = etapes.Sum(x => x.D), Cap = Angles.De(e.T).Yaw, Places = Numerotes(e).ToDictionary(x => x.N, x => Relatif(e.T, x.T)) }; });
        _departMarche = Maintenant; Version++;
    }
    public void AnimerTous() => Animer(EnMarche ? null : _modifs.Keys.ToList());
    private void Marcher()
    {
        if (_marcheurs is null) return;
        foreach (var (id, a) in _marcheurs)
        {
            if (!_modifs.ContainsKey(id) || a.Total <= 0) continue;
            var t = (Maintenant - _departMarche) % a.Total; var i = 0; while (i < a.Etapes.Count - 1 && t > a.Etapes[i].D) t -= a.Etapes[i++].D;
            var s = a.Etapes[i]; var p = s.A is null ? s.B : Mixer(s.A, s.B, Math.Min(1, t / s.D));
            if (s.A is not null && Hypot(s.B[0] - s.A[0], s.B[1] - s.A[1]) > 1) { var but = Math.Atan2(s.B[1] - s.A[1], s.B[0] - s.A[0]) * 180 / Math.PI; a.Cap += (((but - a.Cap + 540) % 360 + 360) % 360 - 180) * .15; }
            double[] pose = [.. p, .. Angles.Vers(0, a.Cap, 0), .. a.E.T[7..]]; PlacerMorceaux(id, n => Composer(pose, a.Places[n]));
        }
    }

    // ---------------------------------------------------------------- lumieres de la vue

    public readonly record struct Lampe(Vector3 P, Vector3 Couleur, float Force, float Portee, Vector3? Vers, float Angle);
    private readonly Dictionary<string, (JsonObject V, double[] T)> _eclats = new(StringComparer.Ordinal); // reglage passager d'une lumiere pendant l'apercu d'une scene
    private static Vector3 Rvb(string c) { try { var n = Convert.ToInt32(c.TrimStart('#'), 16); return new((n >> 16 & 255) / 255f, (n >> 8 & 255) / 255f, (n & 255) / 255f); } catch (Exception e) when (e is FormatException or OverflowException or ArgumentException) { return Vector3.One; } }
    private void Eclat(string id, JsonObject? a, JsonObject? b, double k, double[] t)
    {
        var v = (JsonObject) (b ?? a)!.DeepClone(); var c = Vector3.Lerp(Rvb((a ?? v).S("couleur")), Rvb((b ?? v).S("couleur")), (float) k); double N(JsonObject? o, string cle) => o is not null ? o.D(cle) : cle == "force" ? 0 : v.D(cle);
        v["couleur"] = $"#{(int) MathF.Round(c.X * 255):x2}{(int) MathF.Round(c.Y * 255):x2}{(int) MathF.Round(c.Z * 255):x2}"; v["force"] = N(a, "force") * (1 - k) + N(b, "force") * k; v["portee"] = N(a, "portee") * (1 - k) + N(b, "portee") * k;
        _eclats[id] = (v, t);
    }
    public IEnumerable<Lampe> Lampes()
    {
        foreach (var (id, e) in _modifs)
        {
            if (e.Vif is not { } v || v.S("genre") != "lumiere") continue;
            var t = e.T; if (_eclats.TryGetValue(id, out var x)) (v, t) = x; else if (e.Masque) continue;
            var i = Chargeur.Instancier(t); if (v.D("force") > 0) yield return new(i.P, Chargeur.Lineaire(Rvb(v.S("couleur", "#ffffff"))), (float) v.D("force"), (float) v.D("portee", 1000) / 100, v.S("sorte") == "spot" ? Vector3.Transform(Vector3.UnitX, i.Q) : null, (float) v.D("angle", 50));
        }
    }
}
