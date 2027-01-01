using System.Numerics;
using System.Text.Json.Nodes;
using CUE4Parse.UE4.Objects.Core.Math;

namespace HLExtracteur.Natif;

/// <summary>Un modele a l'interieur d'un objet compose.</summary>
public sealed class Morceau
{
    public string Modele = "", Habits = "", G = "objets";
    public double[] T = []; public double[]? T0;
    public JsonObject? Brut;
    public Morceau Copie() => new() { Modele = Modele, Habits = Habits, G = G, T = [.. T], T0 = T0 is null ? null : [.. T0], Brut = Brut };
}

/// <summary>Un objet de la carte de l'utilisateur, tel qu'il est ecrit dans le projet : ajoute, deplace ou masque.</summary>
public sealed class Element
{
    public string Id = "", Modele = "", Habits = "", Classe = "", Nom = "", N = "", G = "objets", Couche = "Base";
    public string? Cle, Habits0;
    public double[] T = [0, 0, 0, 0, 0, 0, 1, 1, 1, 1]; public double[]? T0;
    public List<Morceau>? Pieces;
    public bool Masque, Collision = true;
    /// <summary>Ce que le projet dit d'autre : personnage, lumiere, porte, reglages de jeu. Garde tel quel.</summary>
    public JsonObject? Brut;

    public bool Vivant => Brut?["vif"] is JsonObject;
    public bool Mobile => Modele != "" || Pieces is { Count: > 0 } || Vivant;

    public Element Copie() => new()
    {
        Id = Id, Modele = Modele, Habits = Habits, Classe = Classe, Nom = Nom, N = N, G = G, Couche = Couche, Cle = Cle, Habits0 = Habits0, T = [.. T], T0 = T0 is null ? null : [.. T0],
        Pieces = Pieces?.Select(p => p.Copie()).ToList(), Masque = Masque, Collision = Collision, Brut = (JsonObject?) Brut?.DeepClone(),
    };

    public IEnumerable<(double[] T, string Modele, string Habits, string G)> Morceaux()
    {
        if (Modele != "") yield return (T, Modele, Habits, G);
        foreach (var p in Pieces ?? []) yield return (p.T, p.Modele, p.Habits, p.G);
    }

    private static bool Bouge(double[] a, double[]? b) { if (b is null) return true; for (var i = 0; i < 10; i++) if (Math.Abs(a[i] - b[i]) > (i < 3 ? .05 : 1e-5)) return true; return false; }
    /// <summary>Un objet du jeu revenu a son etat d'origine n'a plus sa place dans le projet.</summary>
    public bool Change => Cle is null || Masque || Habits0 is not null && Habits != Habits0 || !Collision || Bouge(T, T0) || Pieces?.Any(p => p.T0 is not null && Bouge(p.T, p.T0)) == true || Brut?["partiel"] is not null || Brut?["verrou"] is not null;

    private static double[]? Dix(JsonNode? n) => n is JsonArray { Count: 10 } a ? [.. a.Select(v => v!.GetValue<double>())] : null;
    private static string S(JsonNode? n) => n?.GetValueKind() == System.Text.Json.JsonValueKind.String ? n.GetValue<string>() : "";

    public static Element? Lire(JsonObject o)
    {
        if (S(o["id"]) is not { Length: > 0 } id || Dix(o["t"]) is not { } t) return null;
        return new Element
        {
            Id = id, Cle = S(o["cle"]) is { Length: > 0 } c ? c : null, Modele = S(o["modele"]), Habits = S(o["habits"]), Classe = S(o["classe"]), Nom = S(o["nom"]), N = S(o["n"]), G = S(o["g"]) is { Length: > 0 } g ? g : "objets",
            Couche = S(o["couche"]) is { Length: > 0 } k ? k : "Base", Habits0 = o["habits0"] is null ? null : S(o["habits0"]), T = t, T0 = Dix(o["t0"]), Masque = o["masque"]?.GetValue<bool>() == true, Collision = o["collision"]?.GetValue<bool>() != false,
            Pieces = (o["pieces"] as JsonArray)?.OfType<JsonObject>().Where(p => Dix(p["t"]) is not null).Select(p => new Morceau { Modele = S(p["modele"]), Habits = S(p["habits"]), G = S(p["g"]) is { Length: > 0 } h ? h : "objets", T = Dix(p["t"])!, T0 = Dix(p["t0"]), Brut = p }).ToList(),
            Brut = o,
        };
    }

    public JsonObject Ecrire()
    {
        static JsonArray? A(double[]? t) => t is null ? null : new JsonArray([.. t.Select(v => (JsonNode) v)]);
        var o = (JsonObject?) Brut?.DeepClone() ?? [];
        (o["id"], o["cle"], o["modele"], o["habits"], o["classe"], o["nom"], o["n"], o["g"], o["t"], o["t0"]) = (Id, Cle, Modele, Habits, Classe, Nom, N, G, A(T), A(T0));
        (o["masque"], o["collision"], o["couche"]) = (Masque, Collision, Couche);
        if (Habits0 is not null) o["habits0"] = Habits0; else o.Remove("habits0");
        if (Pieces is null) o.Remove("pieces");
        else o["pieces"] = new JsonArray([.. Pieces.Select(p =>
        {
            var x = (JsonObject?) p.Brut?.DeepClone() ?? [];
            (x["modele"], x["habits"], x["g"], x["t"]) = (p.Modele, p.Habits, p.G, A(p.T));
            if (p.T0 is null) x.Remove("t0"); else x["t0"] = A(p.T0);
            return (JsonNode) x;
        })]);
        return o;
    }
}

/// <summary>Un changement de place, autour d'un point : deplacer, tourner, agrandir. En metres, dans les axes de la scene.</summary>
public readonly record struct Geste(Vector3 Pivot, Vector3 Deplace, Quaternion Tourne, Vector3 Agrandi, Quaternion Axes)
{
    public static Geste De(Vector3 pivot) => new(pivot, Vector3.Zero, Quaternion.Identity, Vector3.One, Quaternion.Identity);

    /// <summary>Applique le geste a une place. Calcule en double : une carte fait dix kilometres et on veut le dixieme de millimetre.</summary>
    public double[] Sur(double[] t)
    {
        var (px, py, pz) = (t[0] / 100 - Pivot.X, t[2] / 100 - Pivot.Y, t[1] / 100 - Pivot.Z);
        var q = new Quaternion((float) t[3], (float) t[5], (float) t[4], (float) -t[6]); var e = new Vector3((float) t[7], (float) t[9], (float) t[8]);
        if (Agrandi != Vector3.One)
        {
            var inverse = Quaternion.Conjugate(Axes);
            var l = Vector3.Transform(new Vector3((float) px, (float) py, (float) pz), inverse) * Agrandi; l = Vector3.Transform(l, Axes);
            (px, py, pz) = (l.X, l.Y, l.Z);
            if (Agrandi.X == Agrandi.Y && Agrandi.Y == Agrandi.Z) e *= Agrandi;
            else
            {
                // Chaque axe de l'objet s'allonge, puis on les remet d'equerre : un objet de travers par rapport aux axes ne peut pas etre penche.
                var (r, agrandi, axes) = (Matrix4x4.CreateFromQuaternion(q), Agrandi, Axes);
                Vector3 Axe(float x, float y, float z) => Vector3.Transform(Vector3.Transform(new Vector3(x, y, z), inverse) * agrandi, axes);
                var (a, b, c) = (Axe(r.M11, r.M12, r.M13), Axe(r.M21, r.M22, r.M23), Axe(r.M31, r.M32, r.M33));
                e *= new Vector3(a.Length(), b.Length(), c.Length());
                if (Agrandi.X * Agrandi.Y * Agrandi.Z < 0) { e.X = -e.X; a = -a; }
                a = Vector3.Normalize(a); b = Vector3.Normalize(b - a * Vector3.Dot(a, b)); c = Vector3.Cross(a, b);
                q = Quaternion.CreateFromRotationMatrix(new Matrix4x4(a.X, a.Y, a.Z, 0, b.X, b.Y, b.Z, 0, c.X, c.Y, c.Z, 0, 0, 0, 0, 1));
            }
        }
        if (!Tourne.IsIdentity)
        {
            var (x, y, z, w) = ((double) Tourne.X, (double) Tourne.Y, (double) Tourne.Z, (double) Tourne.W);
            var (cx, cy, cz) = (y * pz - z * py + w * px, z * px - x * pz + w * py, x * py - y * px + w * pz);
            (px, py, pz) = (px + 2 * (y * cz - z * cy), py + 2 * (z * cx - x * cz), pz + 2 * (x * cy - y * cx));
            q = Quaternion.Normalize(Tourne * q);
        }
        var bouge = Agrandi != Vector3.One || !Tourne.IsIdentity;
        var s = new double[10];
        if (!bouge) { t.CopyTo(s, 0); s[0] += Deplace.X * 100.0; s[1] += Deplace.Z * 100.0; s[2] += Deplace.Y * 100.0; return s; }
        (s[0], s[1], s[2]) = ((px + Pivot.X + Deplace.X) * 100, (pz + Pivot.Z + Deplace.Z) * 100, (py + Pivot.Y + Deplace.Y) * 100);
        (s[3], s[4], s[5], s[6]) = (q.X, q.Z, q.Y, -q.W);
        (s[7], s[8], s[9]) = (e.X, e.Z, e.Y);
        return s;
    }

    public void Sur(Element e, Element de) { e.T = Sur(de.T); for (var i = 0; i < (e.Pieces?.Count ?? 0); i++) e.Pieces![i].T = Sur(de.Pieces![i].T); }
}

public static class Angles
{
    private const double Deg = 180 / Math.PI;
    /// <summary>Tangage, lacet et roulis comme le jeu les affiche.</summary>
    public static (double Pitch, double Yaw, double Roll) De(double[] t)
    {
        var (x, y, z, w) = (t[3], t[4], t[5], t[6]);
        var s = z * x - w * y; var yaw = Math.Atan2(2 * (w * z + x * y), 1 - 2 * (y * y + z * z)) * Deg;
        static double N(double a) => ((a + 180) % 360 + 360) % 360 - 180;
        if (Math.Abs(s) > .4999995) return (s < 0 ? -90 : 90, yaw, N((s < 0 ? -yaw : yaw) - 2 * Math.Atan2(x, w) * Deg));
        return (Math.Asin(2 * s) * Deg, yaw, Math.Atan2(-2 * (w * x + y * z), 1 - 2 * (x * x + y * y)) * Deg);
    }
    public static double[] Vers(double pitch, double yaw, double roll)
    {
        var (p, y, r) = (pitch / Deg / 2, yaw / Deg / 2, roll / Deg / 2);
        var (sp, cp, sy, cy, sr, cr) = (Math.Sin(p), Math.Cos(p), Math.Sin(y), Math.Cos(y), Math.Sin(r), Math.Cos(r));
        return [cr * sp * sy - sr * cp * cy, -cr * sp * cy - sr * cp * sy, cr * cp * sy - sr * sp * cy, cr * cp * cy + sr * sp * sy];
    }
}

/// <summary>La carte de l'utilisateur dans l'application : ce qui est change, ce qui est choisi, et de quoi revenir en arriere.</summary>
public sealed class Atelier(Jeu jeu, Repertoire rep, Chargeur chargeur, Moteur moteur, Projets projets)
{
    public const string Brouillon = "brouillon";
    private sealed class Place { public Groupe Groupe = null!; public int Ou; public Instance I; }

    private readonly OrderedDictionary<string, Element> _modifs = new(StringComparer.Ordinal); // dans l'ordre ou les choses ont ete faites
    private readonly Dictionary<string, List<Place>> _places = new(StringComparer.Ordinal);
    private readonly int _lot = NouveauLot(moteur);
    private static int NouveauLot(Moteur m) { var l = m.NouveauLot(false); m.Montrer(l, true, false); return l; }

    public List<string> Choix { get; private set; } = [];
    private HashSet<string> _choisis = [];
    private readonly List<List<(string Id, Element? Avant, Element? Apres)>> _passe = [], _futur = [];
    public bool PeutAnnuler => _passe.Count > 0; public bool PeutRefaire => _futur.Count > 0;
    public IReadOnlyCollection<Element> Modifs => _modifs.Values;
    public int Version { get; private set; } // change a chaque modification, pour rafraichir les listes

    // ---------------------------------------------------------------- fiches

    private readonly Dictionary<string, Dictionary<string, Element>> _natifs = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Tous les objets d'un niveau, tels que le jeu les place.</summary>
    private Dictionary<string, Element> Natifs(string niveau)
    {
        if (_natifs.TryGetValue(niveau, out var deja)) return deja;
        var l = new Dictionary<string, Element>(StringComparer.Ordinal);
        if (niveau != "" && jeu.Contenu(niveau) is { } c)
        {
            var pose = rep.Placer(niveau).Pose;
            static double[] M(FTransform t) => [t.Translation.X, t.Translation.Y, t.Translation.Z, t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W, t.Scale3D.X, t.Scale3D.Y, t.Scale3D.Z];
            foreach (var p in c.Objets)
            {
                var t = M(Niveau.Fois(p.Monde, pose));
                l.TryAdd(p.Cle, new Element { Id = p.Cle, Cle = p.Cle, Modele = p.CheminMesh, Habits = p.Habits, Habits0 = p.Habits, Classe = p.Classe, Nom = NomDe(p.CheminMesh), N = niveau, G = Zone.Nature(p), T = t, T0 = [.. t] });
            }
            foreach (var p in c.Morceaux.Where(p => p.CheminMesh != ""))
            {
                var g = Zone.Nature(p); var t = M(Niveau.Fois(p.Monde, pose));
                if (!l.TryGetValue(p.Parent, out var e)) { l[p.Parent] = e = new Element { Id = p.Parent, Cle = p.Parent, Classe = p.Classe, N = niveau, G = g, T = t, T0 = [.. t] }; e.Habits0 = ""; }
                (e.Pieces ??= []).Add(new Morceau { Modele = p.CheminMesh, Habits = p.Habits, G = g, T = [.. t], T0 = [.. t] });
                if (e.Nom == "") e.Nom = $"{(p.Classe.EndsWith("_C") ? p.Classe[..^2] : p.Classe)} ({NomDe(p.CheminMesh)})";
                if (e.G == "aides" && g != "aides") e.G = g;
            }
            foreach (var r in c.Reperes.Where(r => r.Genre == "zones" && r.Forme.Length > 0))
            {
                var t = M(Niveau.Fois(r.Monde, pose));
                l.TryAdd(r.Cle, new Element { Id = r.Cle, Cle = r.Cle, Classe = r.Classe, Nom = "Mur invisible", N = niveau, G = "aides", T = t, T0 = [.. t], Habits0 = "" });
            }
        }
        if (_natifs.Count > 80) _natifs.Clear();
        return _natifs[niveau] = l;
    }
    public static string NomDe(string chemin) => chemin[(chemin.LastIndexOf('.') + 1)..];

    private readonly Dictionary<string, string> _niveauDe = new(StringComparer.Ordinal); // objets du jeu deja vus -> leur niveau
    public Element? Fiche(string id)
    {
        if (_modifs.TryGetValue(id, out var e)) return e;
        return _niveauDe.TryGetValue(id, out var n) ? Natifs(n).GetValueOrDefault(id)?.Copie() : null;
    }

    /// <summary>L'objet dessine a cette place du grand tampon.</summary>
    public string? Qui(uint place)
    {
        if (chargeur.Qui(place) is { } q) { _niveauDe[q.Cle] = q.Niveau; return q.Cle; }
        _parPlace ??= _places.SelectMany(p => p.Value.Select(x => (x.Ou, p.Key))).ToDictionary(x => x.Ou, x => x.Key);
        return _parPlace.GetValueOrDefault((int) place);
    }
    private Dictionary<int, string>? _parPlace;

    // ---------------------------------------------------------------- dessin des objets modifies

    private void Retirer(string id)
    {
        if (!_places.Remove(id, out var l)) return;
        foreach (var p in l) moteur.Rendre(p.Ou, p.I);
        _parPlace = null;
    }

    private void Synchroniser(string id)
    {
        Retirer(id);
        if (_modifs.TryGetValue(id, out var e))
        {
            if (!e.Change) { _modifs.Remove(id); chargeur.Cacher(id, e.N, false); _niveauDe[id] = e.N; return; }
            if (e.Cle is not null) { chargeur.Cacher(e.Cle, e.N, true); _niveauDe[e.Cle] = e.N; }
            if (!e.Masque) Poser(id, e);
        }
        else if (_niveauDe.TryGetValue(id, out var n)) chargeur.Cacher(id, n, false);
    }

    private void Poser(string id, Element e)
    {
        var l = new List<Place>();
        foreach (var (t, modele, habits, g) in e.Morceaux())
        {
            var i = Chargeur.Instancier(t); var groupe = chargeur.Grouper(modele, habits, Chargeur.FamilleDe(g), e.Collision && !e.Vivant);
            i.Groupe = (uint) groupe.Numero; i.Lot = Lot(id);
            l.Add(new Place { Groupe = groupe, I = i, Ou = moteur.Ajouter([i]) });
        }
        if (l.Count > 0) { _places[id] = l; _parPlace = null; }
    }
    private uint Lot(string id) => (uint) _lot | (_choisis.Contains(id) ? 0x40000000u : 0);

    /// <summary>Suit un objet pendant qu'on le deplace : rien n'est range, seule sa place change.</summary>
    private void Suivre(string id, Element e)
    {
        if (!_places.TryGetValue(id, out var l)) return;
        var k = 0;
        foreach (var (t, _, _, _) in e.Morceaux()) { if (k >= l.Count) break; var p = l[k++]; var i = Chargeur.Instancier(t); (i.Groupe, i.Lot) = (p.I.Groupe, p.I.Lot); p.I = i; moteur.Retoucher(p.Ou, i); }
    }

    /// <summary>Dit au chargeur ce qu'il doit garder en memoire.</summary>
    private void Annoncer()
    {
        var l = new List<(Modele, Vector3, float, bool)>();
        IEnumerable<Element> tous = _modifs.Values.Where(e => !e.Masque);
        foreach (var id in Choix.Take(3000)) if (!_modifs.ContainsKey(id) && Fiche(id) is { } f) tous = tous.Append(f); // l'objet choisi, pour son contour
        if (Fantome is { } x) tous = tous.Append(x);
        foreach (var e in tous)
            foreach (var (t, modele, _, _) in e.Morceaux())
            {
                var i = Chargeur.Instancier(t); var (ou, r) = chargeur.Volume(modele, i) is { } v ? (v.Centre, MathF.Max(v.Demi.X, MathF.Max(v.Demi.Y, v.Demi.Z))) : (i.P, 1f);
                l.Add((chargeur.Charger(modele), ou, r, e.Collision));
            }
        chargeur.Edites = [.. l];
    }

    // ---------------------------------------------------------------- choisir

    public void Choisir(IEnumerable<string> ids)
    {
        var avant = _choisis;
        Choix = [.. ids.Distinct()]; _choisis = [.. Choix];
        foreach (var id in avant.Concat(_choisis)) if (avant.Contains(id) != _choisis.Contains(id) && _places.TryGetValue(id, out var l)) foreach (var p in l) { p.I = p.I with { Lot = Lot(id) }; moteur.Retoucher(p.Ou, p.I); }
        Souligner(); Annoncer(); Version++;
    }
    public bool EstChoisi(string id) => _choisis.Contains(id);

    /// <summary>Refait le contour : apres un choix, un deplacement, ou l'arrivee d'un modele.</summary>
    public void Souligner() => moteur.Souligner(Choix.Take(6000).Select(Fiche).Where(e => e is { Masque: false }).SelectMany(e => e!.Morceaux()).Select(m => (chargeur.Charger(m.Modele), Chargeur.Instancier(m.T))).ToList());

    public (Vector3 Bas, Vector3 Haut)? Boite(IEnumerable<string> ids)
    {
        var (bas, haut) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var id in ids) if (Fiche(id) is { } e) Boite(e, ref bas, ref haut);
        return bas.X > haut.X ? null : (bas, haut);
    }
    private void Boite(Element e, ref Vector3 bas, ref Vector3 haut)
    {
        var vu = false;
        foreach (var (t, modele, _, _) in e.Morceaux()) if (chargeur.Volume(modele, Chargeur.Instancier(t)) is { } v) { bas = Vector3.Min(bas, v.Centre - v.Demi); haut = Vector3.Max(haut, v.Centre + v.Demi); vu = true; }
        if (!vu) { var p = Chargeur.Instancier(e.T).P; bas = Vector3.Min(bas, p); haut = Vector3.Max(haut, p); }
    }

    /// <summary>Etend un objet a son ensemble : ce qui se touche, tous les memes, son niveau, ou son lieu entier.</summary>
    public List<string> Etendre(string id, string portee)
    {
        if (Fiche(id) is not { } e || portee == "objet") return [id];
        if (e.N == "") return [id];
        var lieu = Repertoire.Lieu(e.N);
        var chemins = portee == "niveau" ? [e.N] : rep.Niveaux.Keys.Where(c => Repertoire.Lieu(c) == lieu && !Repertoire.EstSpecial(c) && Repertoire.Role(c) != "saisons" && rep.Placer(c).Carte == "Overland" && !rep.EstGrotte(c)).ToList();
        var tous = new List<Element>();
        foreach (var c in chemins) foreach (var f in Natifs(c).Values.Where(f => f.Mobile && f.G != "aides")) { _niveauDe[f.Id] = c; if (!_modifs.ContainsKey(f.Id)) tous.Add(f); }
        tous.AddRange(_modifs.Values.Where(f => !f.Masque && chemins.Contains(f.N, StringComparer.OrdinalIgnoreCase)));
        var modele = e.Modele != "" ? e.Modele : e.Pieces?.FirstOrDefault()?.Modele;
        return portee switch
        {
            "modele" => [.. tous.Where(f => (f.Modele != "" ? f.Modele : f.Pieces?.FirstOrDefault()?.Modele) == modele).Select(f => f.Id)],
            "bloc" => Voisins(id, tous),
            _ => [.. tous.Select(f => f.Id)],
        };
    }

    /// <summary>De proche en proche, tout ce qui se touche. Un grand objet plat (rue, place) arrete la propagation.</summary>
    private List<string> Voisins(string depart, List<Element> tous)
    {
        var boites = new Dictionary<string, (Vector3 A, Vector3 B)>(); var grille = new Dictionary<(int, int), List<string>>(); const float cote = 4;
        static IEnumerable<(int, int)> Cases((Vector3 A, Vector3 B) b) { for (var x = (int) MathF.Floor(b.A.X / cote); x <= (int) MathF.Floor(b.B.X / cote); x++) for (var z = (int) MathF.Floor(b.A.Z / cote); z <= (int) MathF.Floor(b.B.Z / cote); z++) yield return (x, z); }
        foreach (var f in tous)
        {
            if (f.Id != depart && f.G != "objets") continue;
            var (a, b) = (new Vector3(float.MaxValue), new Vector3(float.MinValue)); Boite(f, ref a, ref b);
            var t = b - a; var large = MathF.Max(t.X, t.Z);
            if (f.Id != depart && large > 12 && t.Y < large * .15f) continue;
            boites[f.Id] = (a, b) = (a - new Vector3(.03f), b + new Vector3(.03f));
            if (large < 200) foreach (var k in Cases((a, b))) { if (!grille.TryGetValue(k, out var l)) grille[k] = l = []; l.Add(f.Id); }
        }
        var pris = new HashSet<string> { depart }; var file = new Stack<string>([depart]);
        while (file.Count > 0 && pris.Count < 6000)
            if (boites.TryGetValue(file.Pop(), out var b))
                foreach (var k in Cases(b)) foreach (var v in grille.GetValueOrDefault(k) ?? [])
                    if (!pris.Contains(v) && boites[v] is var c && c.A.X <= b.B.X && c.B.X >= b.A.X && c.A.Y <= b.B.Y && c.B.Y >= b.A.Y && c.A.Z <= b.B.Z && c.B.Z >= b.A.Z) { pris.Add(v); file.Push(v); }
        return [.. pris];
    }

    // ---------------------------------------------------------------- modifier

    private void Modifier(List<(string Id, Element? Apres)> l)
    {
        var pas = l.Select(x => (x.Id, _modifs.GetValueOrDefault(x.Id)?.Copie(), x.Apres?.Copie())).ToList();
        foreach (var (id, apres) in l) { if (apres is null) _modifs.Remove(id); else _modifs[id] = apres; Synchroniser(id); }
        Noter(pas);
    }
    private void Noter(List<(string, Element?, Element?)> pas)
    {
        _passe.Add(pas); if (_passe.Count > 200) _passe.RemoveAt(0);
        _futur.Clear();
        foreach (var (id, _, _) in pas) _touches.Add(id);
        Change();
    }
    private void Change() { Souligner(); Annoncer(); Version++; _aGarder = Environment.TickCount64 + 1200; }

    private void Rejouer(List<List<(string Id, Element? Avant, Element? Apres)>> de, List<List<(string, Element?, Element?)>> vers, bool avant)
    {
        if (de.Count == 0) return;
        var pas = de[^1]; de.RemoveAt(de.Count - 1); vers.Add(pas);
        foreach (var (id, a, b) in pas) { var e = avant ? a : b; if (e is null) _modifs.Remove(id); else _modifs[id] = e.Copie(); Synchroniser(id); _touches.Add(id); }
        Choisir(Choix.Where(id => Fiche(id) is { Masque: false }).ToList());
        Change();
    }
    public void Annuler() => Rejouer(_passe, _futur, true);
    public void Refaire() => Rejouer(_futur, _passe, false);

    // Geste a la souris
    private List<(string Id, Element? Avant, Element Depart)>? _geste;
    public void CommencerGeste(bool copie)
    {
        if (copie) Ajouter([.. Choix.Select(Fiche).Where(e => e is { Mobile: true }).Select(e => e!.Copie())]);
        _geste = [];
        foreach (var id in Choix)
        {
            if (Fiche(id) is not { Mobile: true } e) continue;
            var avant = _modifs.GetValueOrDefault(id)?.Copie();
            _geste.Add((id, avant, e.Copie()));
            if (_modifs.ContainsKey(id)) continue;
            // L'objet du jeu quitte sa place : il devient un objet de la carte.
            _modifs[id] = e.Copie();
            if (e.Cle is not null) { _niveauDe[e.Cle] = e.N; chargeur.Cacher(e.Cle, e.N, true); }
            Poser(id, _modifs[id]);
        }
    }
    public void Gester(Geste g)
    {
        if (_geste is null) return;
        foreach (var (id, _, depart) in _geste)
            if (_modifs.TryGetValue(id, out var e))
            {
                g.Sur(e, depart);
                if (_geste.Count == 1 && g.Deplace == Vector3.Zero) Array.Copy(depart.T, e.T, 3); // tourne sur lui-meme : il ne bouge pas, meme d'un cheveu
                Suivre(id, e);
            }
        Souligner(); Version++;
    }
    public void FinirGeste(bool garde)
    {
        if (_geste is not { } l) return;
        _geste = null;
        if (!garde) { foreach (var (id, avant, _) in l) { if (avant is null) _modifs.Remove(id); else _modifs[id] = avant; Synchroniser(id); } Souligner(); Annoncer(); return; }
        var pas = l.Select(x => (x.Id, x.Avant, (Element?) _modifs.GetValueOrDefault(x.Id)?.Copie())).ToList();
        foreach (var (id, _, _) in l) Synchroniser(id);
        Noter(pas);
    }
    public bool EnGeste => _geste is not null;

    public void Appliquer(Geste g) { CommencerGeste(false); Gester(g); FinirGeste(true); }
    public void Editer(string id, Action<Element> f) { if (Fiche(id)?.Copie() is not { } e) return; f(e); Modifier([(id, e)]); }

    private static string Neuf() => "n" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
    public List<string> Ajouter(List<Element> l)
    {
        var cree = new List<(string, Element?)>();
        foreach (var e in l)
        {
            var x = e.Copie(); x.Id = Neuf(); (x.Cle, x.T0, x.Masque, x.Habits0) = (null, null, false, null);
            foreach (var p in x.Pieces ?? []) p.T0 = null;
            foreach (var k in new[] { "partiel", "verrou", "habits0" }) x.Brut?.Remove(k);
            cree.Add((x.Id, x));
        }
        Modifier(cree);
        Choisir(cree.Select(c => c.Item1).ToList());
        return Choix;
    }
    public void Dupliquer(Vector3 d) => Ajouter([.. Decaler(Choix.Select(Fiche).Where(e => e is { Mobile: true })!, d)]);
    private static IEnumerable<Element> Decaler(IEnumerable<Element?> l, Vector3 d) => l.Select(e => { var x = e!.Copie(); (Geste.De(Vector3.Zero) with { Deplace = d }).Sur(x, e); return x; }).ToList();

    private List<Element> _presse = [];
    public bool PeutColler => _presse.Count > 0;
    public int Copier() { var l = Choix.Select(Fiche).Where(e => e is { Mobile: true }).Select(e => e!.Copie()).ToList(); if (l.Count > 0) _presse = l; return l.Count; }
    public void Coller(Vector3 ou) { if (_presse.Count > 0) Ajouter([.. Decaler(_presse, ou - Chargeur.Instancier(_presse[0].T).P)]); }

    /// <summary>Masque un objet du jeu, ou supprime un ajout.</summary>
    public int Supprimer()
    {
        var l = Choix.Select(Fiche).Where(e => e is not null).Select(e => (e!.Id, e.Cle is null ? null : Masquer(e))).ToList();
        Choisir([]);
        if (l.Count > 0) Modifier(l);
        return l.Count;
        static Element Masquer(Element e) { var x = e.Copie(); x.Masque = true; return x; }
    }
    public void Restaurer(IEnumerable<string> ids) { var l = ids.Where(_modifs.ContainsKey).Select(id => (id, (Element?) null)).ToList(); foreach (var (id, _) in l) if (_modifs[id].Cle is not null) _niveauDe[id] = _modifs[id].N; if (l.Count > 0) Modifier(l); Choisir(Choix.Where(id => Fiche(id) is { Masque: false }).ToList()); }

    // ---------------------------------------------------------------- poser un nouvel objet

    public Element? Fantome { get; private set; }
    private float _fantomeTour;
    public void Presenter(string? modele)
    {
        Retirer("fantome");
        Fantome = modele is null ? null : new Element { Id = "fantome", Modele = modele, Nom = NomDe(modele), Classe = "Ajout" };
        _fantomeTour = 0;
        if (Fantome is not null) { Choisir([]); Poser("fantome", Fantome); foreach (var p in _places.GetValueOrDefault("fantome") ?? []) { p.I = p.I with { Lot = (uint) _lot | 0x40000000u }; moteur.Retoucher(p.Ou, p.I); } }
        Annoncer();
    }
    public void Tourner(float degres) => _fantomeTour += degres;
    public void Viser(Vector3 ou)
    {
        if (Fantome is not { } f) return;
        var bas = jeu.Emprise(f.Modele) is { } e ? (e.Centre.Z - e.Demi.Z) / 100 : 0;
        var q = Angles.Vers(0, _fantomeTour, 0);
        f.T = [ou.X * 100.0, ou.Z * 100.0, (ou.Y - bas) * 100.0, q[0], q[1], q[2], q[3], 1, 1, 1];
        Suivre("fantome", f);
    }
    public void Confirmer(bool encore)
    {
        if (Fantome is not { } f) return;
        var x = f.Copie(); var (modele, tour) = (f.Modele, _fantomeTour);
        Presenter(null);
        Ajouter([x]);
        if (encore) { Presenter(modele); _fantomeTour = tour; }
    }

    // ---------------------------------------------------------------- projet

    public string? Nom { get; private set; }
    public string Etat { get; private set; } = "Nouvelle carte";
    private JsonObject _reste = []; // scenes et tout ce que l'application ne modifie pas
    private string _marque = ""; private string? _depuis; private bool _archiver;
    private readonly HashSet<string> _touches = new(StringComparer.Ordinal); // change ici depuis la derniere lecture du fichier
    private long _aGarder, _vu;
    public int Scenes => (_reste["scenes"] as JsonArray)?.Count ?? 0;
    public event Action<string>? Dire;

    private void Vider()
    {
        FinirGeste(false); Presenter(null); Choisir([]);
        foreach (var id in _modifs.Keys.ToList()) { var n = _modifs[id].N; if (_modifs[id].Cle is not null) _niveauDe[id] = n; _modifs.Remove(id); Synchroniser(id); }
        _passe.Clear(); _futur.Clear(); _touches.Clear(); _aGarder = 0;
    }

    public void Ouvrir(string nom)
    {
        if (_aGarder > 0) Garder(default);
        var p = projets.Lire(nom);
        Vider(); Reprendre(p, nom);
        Etat = "ouvert";
    }
    private void Reprendre(JsonObject p, string nom)
    {
        Nom = nom; _marque = p["marque"]?.GetValue<string>() ?? ""; _depuis = null; _archiver = false;
        var l = (p["modifs"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        p.Remove("modifs"); p.Remove("marque"); _reste = p;
        foreach (var o in l) if (Element.Lire(o) is { } e) { _modifs[e.Id] = e; if (e.Cle is not null) _niveauDe[e.Id] = e.N; }
        foreach (var id in _modifs.Keys.ToList()) Synchroniser(id);
        Annoncer(); Version++;
    }
    public Vector3? Lieu => _reste["lieu"] is JsonObject o && o["x"] is { } x && o["y"] is { } y ? new Vector3((float) (x.GetValue<double>() / 100), 0, (float) (y.GetValue<double>() / 100)) : null;

    public void Nouvelle() { if (_aGarder > 0) Garder(default); Vider(); (Nom, _reste, _marque, _depuis, _archiver, Etat) = (null, [], "", null, true, "Nouvelle carte"); Annoncer(); Version++; }

    public void Renommer(string nom)
    {
        nom = Projets.Nom(nom);
        if (nom == Nom) return;
        if (projets.Marque(nom) != "") throw new Probleme("Ce projet existe déjà : ouvre-le dans la liste.");
        if (Nom == Brouillon) _depuis = Brouillon;
        (Nom, _marque) = (nom, "");
        _aGarder = 1;
    }

    /// <summary>Enregistre un peu apres chaque changement, et reprend ce que l'editeur a change de son cote.</summary>
    public void Suivi(Vector3 oeil)
    {
        var t = Environment.TickCount64;
        if (EnGeste) return;
        if (_aGarder > 0 && t >= _aGarder) { Garder(oeil); return; }
        if (_aGarder > 0 || Nom is null || t - _vu < 1000) return;
        _vu = t;
        if (projets.Marque(Nom) is { Length: > 0 } m && _marque != "" && m != _marque)
        {
            var choix = Choix; var p = projets.Lire(Nom);
            Vider(); Reprendre(p, Nom);
            Choisir(choix.Where(id => Fiche(id) is { Masque: false }).ToList());
            Etat = "à jour"; Dire?.Invoke("Changements faits dans l'éditeur : repris.");
        }
    }

    public void Garder(Vector3 oeil)
    {
        _aGarder = 0;
        Nom ??= Brouillon;
        for (var essai = 0; essai < 3; essai++)
        {
            var o = (JsonObject) _reste.DeepClone();
            (o["format"], o["nom"]) = (3, Nom);
            o["carte"] ??= "Overland";
            if (oeil != default) o["lieu"] = new JsonObject { ["x"] = Math.Round(oeil.X * 100.0), ["y"] = Math.Round(oeil.Z * 100.0) };
            o["modifs"] = new JsonArray([.. _modifs.Values.Select(e => (JsonNode) e.Ecrire())]);
            o["scenes"] ??= new JsonArray();
            if (_marque != "") o["marque"] = _marque;
            if (_depuis is not null) o["depuis"] = _depuis;
            if (_archiver) o["archiver"] = true;
            // L'editeur a enregistre entre-temps : on reprend sa version, et on y remet ce qu'on a change ici.
            if (_marque != "" && projets.Marque(Nom) is { Length: > 0 } m && m != _marque)
            {
                var miens = _touches.ToDictionary(id => id, id => _modifs.GetValueOrDefault(id)?.Copie()); var (passe, futur, choix) = (_passe.ToList(), _futur.ToList(), Choix);
                var p = projets.Lire(Nom);
                Vider(); Reprendre(p, Nom);
                foreach (var (id, e) in miens) { if (e is null) _modifs.Remove(id); else _modifs[id] = e; Synchroniser(id); _touches.Add(id); }
                _passe.AddRange(passe); _futur.AddRange(futur); Choisir(choix.Where(id => Fiche(id) is { Masque: false }).ToList());
                continue;
            }
            if (projets.Garder(o).conflit) { _marque = "?"; continue; }
            (_marque, _depuis, _archiver) = (projets.Marque(Nom), null, false);
            _touches.Clear();
            Etat = "enregistré";
            return;
        }
    }
    public bool AGarder => _aGarder > 0;
}
