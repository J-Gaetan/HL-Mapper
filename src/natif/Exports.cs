using System.Numerics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static HLExtracteur.Mouvement;

namespace HLExtracteur.Natif;

/// <summary>Ce que la ressource Arcane MP doit recevoir, a l'identique de ce qu'envoie la page.</summary>
public sealed partial class Atelier
{
    private static double Rond(double v) => Champs.Fixe(v, 3);

    // ---------------------------------------------------------------- portes

    private static readonly Regex Porte0 = new("door|portcullis|(^|_)gate(_|s?$)", RegexOptions.IgnoreCase), Fixe0 = new("frame|jamb|trim|arch|lintel|threshold|doorway|doorstep|door_?(mat|bell|stop)|outdoor|indoor", RegexOptions.IgnoreCase);
    private static bool EstFixe(string modele) => Fixe0.IsMatch(NomDe(modele));
    private static bool EstBattant(string modele) => Porte0.IsMatch(NomDe(modele)) && !EstFixe(modele);
    public sealed record ReglagePorte(bool Active = true, string Cote = "deux", double Angle = 90, double Retour = 0, string Gond = "auto", bool Son = true);
    public static readonly ReglagePorte Habituel = new();
    public static bool PorteDuJeu(Element e) => e.Classe.StartsWith("BP_") && Porte0.IsMatch(e.Classe) && e.Pieces is { Count: > 0 };
    public static bool ASaPlace(Element e) => e.Cle is not null && !e.Masque && e.Collision && (e.Habits0 is null || e.Habits == e.Habits0) && !Bouge(e.T, e.T0 ?? e.T) && !(e.Pieces?.Any(p => p.T0 is not null && Bouge(p.T, p.T0) || p.Habits0 is not null && p.Habits != p.Habits0) ?? false) && !e.Partiel;
    public static bool RessembleAUnePorte(Element e) => PorteDuJeu(e) || e.Morceaux().Any(m => EstBattant(m.Modele));
    public static ReglagePorte LirePorte(JsonObject? p) => new(p.B("active", true), p.S("cote", "deux"), p.D("angle", 90), p.D("retour"), p.S("gond", "auto"), p.B("son", true));
    /// <summary>Comment s'ouvre une porte deplacee ou ajoutee. null si ce n'en est pas une.</summary>
    public static ReglagePorte? Ouverture(Element e) => e.Vivant || e.Masque || ASaPlace(e) ? null : e.Porte is { } p ? LirePorte(p) is { Active: true } r ? r : null : PorteDuJeu(e) ? Habituel : null;

    private sealed class Battant { public double[] Gond = [], C = []; public (double X, double Y) D; public double S; public List<(int N, double[] T)> L = []; public List<(int N, double[] Place)> Membres = []; }
    private sealed class GeometriePorte { public List<Battant> Battants = []; public (double X, double Y) N; public double[] Centre = []; public double Large; }
    private static (double X, double Y) Plat(double x, double y) { var n = Hypot(x, y); if (n == 0) n = 1; return (x / n, y / n); }
    /// <summary>Gonds, morceaux qui tournent et sens : tout en centimetres du jeu.</summary>
    private GeometriePorte? GeometrieDe(Element e, ReglagePorte r)
    {
        var lus = new List<(string Modele, double[] T, int N, Vector3 A, Vector3 B)>(); var n0 = e.Modele != "" ? -1 : 0;
        foreach (var (t, modele, _, _) in e.Morceaux()) { var n = n0++; if (chargeur.BoiteDe(modele) is { } b) lus.Add((modele, t, n, b.Bas, b.Haut)); }
        var portes = lus.Where(m => EstBattant(m.Modele)).ToList();
        if (portes.Count == 0) portes = [.. lus.Where(m => !EstFixe(m.Modele)).OrderByDescending(m => { var s = m.B - m.A; return (double) s.X * s.Y + (double) s.Z * s.Y; }).Take(1)];
        if (portes.Count == 0) return null;
        static double[] Monde(double[] t, double x, double y, double z) => Composer(t, [x * 100, y * 100, z * 100, 0, 0, 0, 1, 1, 1, 1])[..3];
        var battants = portes.Select(m =>
        {
            var (a, b) = (m.A, m.B); var enX = b.X - a.X >= b.Z - a.Z; double lo = enX ? a.X : a.Z, hi = enX ? b.X : b.Z, t = hi - lo;
            var v = r.Gond == "gauche" ? lo : r.Gond == "droite" ? hi : lo > -.12 * t || hi < .12 * t ? 0 : lo; var autre = v == 0 ? 0 : enX ? ((double) a.Z + b.Z) / 2 : ((double) a.X + b.X) / 2;
            var gond = enX ? Monde(m.T, v, autre, a.Y) : Monde(m.T, autre, v, a.Y); var c = Monde(m.T, ((double) a.X + b.X) / 2, ((double) a.Z + b.Z) / 2, ((double) a.Y + b.Y) / 2);
            return new Battant { Gond = [.. gond, 0, 0, 0, 1, 1, 1, 1], C = c, D = Plat(c[0] - gond[0], c[1] - gond[1]), L = [(m.N, m.T)] };
        }).ToList();
        foreach (var m in lus) if (!portes.Any(p => p.N == m.N) && !EstFixe(m.Modele)) { var c = Monde(m.T, 0, 0, 0); var (d, b) = battants.Select(k => (Hypot(c[0] - k.C[0], c[1] - k.C[1], c[2] - k.C[2]), k)).MinBy(x => x.Item1); if (d < 120) b.L.Add((m.N, m.T)); } // poignee, serrure, heurtoir
        var n1 = (X: -battants[0].D.Y, Y: battants[0].D.X);
        foreach (var b in battants) { b.S = -b.D.Y * n1.X + b.D.X * n1.Y < 0 ? -1 : 1; b.Membres = [.. b.L.Select(m => (m.N, Relatif(b.Gond, m.T)))]; }
        return new GeometriePorte { Battants = battants, N = n1, Centre = [battants.Average(b => b.C[0]), battants.Average(b => b.C[1]), battants.Average(b => b.C[2])], Large = battants.Max(b => 2 * Hypot(b.C[0] - b.Gond[0], b.C[1] - b.Gond[1])) };
    }

    private (string Id, double Debut, double Angle, Dictionary<int, (Battant B, double[] Place)> Par, Dictionary<int, double[]> Fixes)? _essai;
    public bool PorteEnEssai => _essai is not null;
    /// <summary>L'ouvre puis la referme dans la vue, sans rien changer a la carte.</summary>
    public void EssayerPorte(string id)
    {
        ArreterPorte(); if (_modifs.GetValueOrDefault(id) is not { } e) return;
        var r = Ouverture(e) ?? Habituel; if (GeometrieDe(e, r) is not { } g) return;
        _essai = (id, Maintenant, (r.Cote == "autre" ? -1 : 1) * r.Angle, g.Battants.SelectMany(b => b.Membres.Select(m => (m.N, b, m.Place))).ToDictionary(x => x.N, x => (x.b, x.Place)), Numerotes(e).ToDictionary(m => m.N, m => m.T));
    }
    private void ArreterPorte() { if (_essai is not { } e) return; _essai = null; Synchroniser(e.Id); }
    public void BattrePorte()
    {
        if (_essai is not { } e) return;
        var t = Maintenant - e.Debut; if (t > 3.05) { ArreterPorte(); return; }
        var k = t < .9 ? t / .9 : t < 2.2 ? 1 : 1 - (t - 2.2) / .9; var a = e.Angle * k * k * (3 - 2 * k);
        PlacerMorceaux(e.Id, n => { if (!e.Par.TryGetValue(n, out var p)) return e.Fixes[n]; var d = a * p.B.S * Math.PI / 360; return Composer([p.B.Gond[0], p.B.Gond[1], p.B.Gond[2], 0, 0, Math.Sin(d), Math.Cos(d), 1, 1, 1], p.Place); });
    }

    private sealed class PorteFaite { public required GeometriePorte G; public string Nom = ""; public required JsonArray Battants; public double[] Centre = []; public double Rayon; public required ReglagePorte R; public bool Double; }
    /// <summary>Les deux battants voisins d'une porte double s'ouvrent ensemble.</summary>
    private JsonArray PortesPourArcane(IEnumerable<Element> l, Dictionary<string, Dictionary<int, string>> renvois)
    {
        var faites = new List<PorteFaite>();
        foreach (var e in l)
        {
            if (Ouverture(e) is not { } r || !renvois.TryGetValue(e.Id, out var refs) || GeometrieDe(e, r) is not { } g) continue;
            var jumelle = faites.Find(p => !p.Double && Math.Abs(p.G.N.X * g.N.X + p.G.N.Y * g.N.Y) > .94 && Hypot(p.G.Centre[0] - g.Centre[0], p.G.Centre[1] - g.Centre[1], p.G.Centre[2] - g.Centre[2]) < .6 * (p.G.Large + g.Large) && Math.Abs(p.G.Centre[2] - g.Centre[2]) < 60);
            var sens = jumelle is not null && jumelle.G.N.X * g.N.X + jumelle.G.N.Y * g.N.Y < 0 ? -1 : 1;
            var battants = g.Battants.Select(b => (JsonNode) new JsonObject { ["gond"] = Champs.A(b.Gond[..3].Select(Rond)), ["s"] = b.S * sens, ["membres"] = new JsonArray([.. b.Membres.Where(m => refs.ContainsKey(m.N)).Select(m => (JsonNode) new JsonObject { ["ref"] = refs[m.N], ["place"] = Champs.A(m.Place.Select(v => Champs.Fixe(v, 6))) })]) }).ToList();
            if (jumelle is not null) { jumelle.Double = true; foreach (var b in battants) jumelle.Battants.Add(b); jumelle.Centre = [.. jumelle.Centre.Select((v, i) => (v + g.Centre[i]) / 2)]; jumelle.Rayon += 60; continue; }
            faites.Add(new PorteFaite { G = g, Nom = e.Nom, Battants = new JsonArray([.. battants]), Centre = g.Centre, Rayon = Math.Max(170, g.Large + 70), R = r });
        }
        return new JsonArray([.. faites.Select((p, i) => (JsonNode) new JsonObject
        {
            ["id"] = $"p{i + 1}", ["nom"] = p.Nom, ["x"] = Rond(p.Centre[0]), ["y"] = Rond(p.Centre[1]), ["z"] = Rond(p.Centre[2]), ["rayon"] = Math.Floor(p.Rayon + .5), ["n"] = Champs.A([Champs.Fixe(p.G.N.X, 5), Champs.Fixe(p.G.N.Y, 5)]), ["cote"] = p.R.Cote, ["angle"] = p.R.Angle, ["retour"] = p.R.Retour,
            ["sons"] = p.R.Son ? new JsonArray("wood_doors_opening", "wood_doors_closed") : [], ["battants"] = p.Battants,
        })]);
    }
    /// <summary>Portes du jeu laissees a leur place, avec l'etat voulu.</summary>
    private static JsonArray Verrous(IEnumerable<Element> l) => new([.. l.Where(e => e.Verrou is not null && ASaPlace(e)).Select(e =>
    {
        var (etat, niveau) = (e.Verrou.S("etat"), e.Verrou.D("niveau")); var o = new JsonObject();
        if (etat != "") o["locked"] = etat == "verrou"; if (etat == "ouverte") o["open"] = true; else if (etat is "fermee" or "verrou") o["open"] = false; if (niveau != 0) o["lockLevel"] = niveau;
        return (JsonNode) new JsonObject { ["niveau"] = e.N, ["acteur"] = e.Cle![(e.Cle!.IndexOf(':') + 1)..], ["nom"] = e.Nom, ["x"] = Rond(e.T[0]), ["y"] = Rond(e.T[1]), ["z"] = Rond(e.T[2]), ["etat"] = o };
    })]);

    // ---------------------------------------------------------------- elements vivants

    private static JsonObject Pos(Element e, double h = 0) => new() { ["x"] = R1(e.T[0]), ["y"] = R1(e.T[1]), ["z"] = R1(e.T[2] + h) };
    /// <summary>L'element au format de la ressource Arcane MP.</summary>
    private static (string Kind, JsonObject Item) Vivant(Element e)
    {
        var v = e.Vif!; var genre = v.S("genre"); var g = Catalogue.Genres[genre]; var (p0, y0, r0) = Angles.De(e.T); var (pitch, yaw, roll) = (Champs.Fixe(p0, 2), Champs.Fixe(y0, 2), Champs.Fixe(r0, 2)); var s = e.T[7..].Select(Math.Abs).ToArray();
        JsonObject Base() => new() { ["name"] = e.Nom, ["layer"] = e.Couche, ["position"] = Pos(e) };
        JsonObject Avec(JsonObject o, params (string, JsonNode?)[] l) { foreach (var (k, x) in l) o[k] = x; return o; }
        JsonObject Corps() { var o = Avec(Base(), ("position", Pos(e, Debout)), ("gameId", v.S("ref")), ("yaw", yaw), ("scale", Champs.Fixe(s[0], 3))); return o; }
        JsonObject Chemin(JsonObject o)
        {
            if (v.O("trajet") is not { } t || PointsDuTrajet(e).Count == 0 || v.B("immobile")) return o;
            var pause = t.D("pause"); o["path"] = new JsonObject { ["loop"] = t.S("boucle"), ["gait"] = t.S("allure"), ["points"] = new JsonArray([.. Absolus(e).Select(p => { var q = new JsonObject { ["x"] = R1(p[0]), ["y"] = R1(p[1]), ["z"] = R1(p[2] + Debout) }; if (pause != 0) q["wait"] = pause; return (JsonNode) q; })]) };
            return o;
        }
        JsonObject Boite() => new() { ["type"] = "box", ["center"] = Pos(e, s[2] * 50), ["size"] = new JsonObject { ["x"] = R1(s[0] * 100), ["y"] = R1(s[1] * 100), ["z"] = R1(s[2] * 100) }, ["yaw"] = yaw };
        JsonObject Tourne() => new() { ["pitch"] = pitch, ["yaw"] = yaw, ["roll"] = roll };
        JsonNode? V(string k) => v[k]?.DeepClone();
        return (g.Kind, genre switch
        {
            "personnage" => Chemin(Avec(Corps(), ("label", V("nom")))),
            "creature" => Chemin(Avec(Corps(), ("label", V("nom")), ("disposition", V("attitude")), ("idle", V("repos")), ("frozen", V("immobile")), ("capturable", V("capturable")))),
            "ennemi" => Chemin(Avec(Corps(), ("disposition", V("attitude")), ("idle", V("repos")), ("frozen", V("immobile")), ("health", V("vie")), ("respawn", V("retour")))),
            "lumiere" => Avec(Base(), ("kind", V("sorte")), ("rotation", Tourne()), ("options", Lumiere())),
            "son" => Avec(Base(), ("sound", V("ref")), ("range", V("portee"))),
            "effet" => Avec(Base(), ("model", V("ref")), ("rotation", Tourne()), ("scale", Champs.Fixe(s[0], 3)), ("range", V("portee"))),
            "texte" => Avec(Base(), ("text", V("texte")), ("options", new JsonObject { ["fontSize"] = V("taille"), ["drawDistance"] = V("portee"), ["style"] = "box" })),
            "zone" => v.D("degats") > 0 ? Avec(Zone(), ("hazard", new JsonObject { ["damagePerSecond"] = V("degats") })) : Zone(),
            "mur" => Avec(Base(), ("shape", Boite()), ("blocks", Blocs())),
            _ => Avec(Base(), ("position", Pos(e, Debout)), ("yaw", yaw)),
        });
        JsonObject Zone() => Avec(Base(), ("shape", v.S("forme") == "boule" ? new JsonObject { ["type"] = "sphere", ["center"] = Pos(e), ["radius"] = R1(s.Max() * 50) } : Boite()));
        JsonObject Lumiere()
        {
            var portee = v.D("portee"); var o = new JsonObject { ["color"] = V("couleur"), ["intensity"] = V("force"), ["radius"] = V("portee"), ["shadows"] = V("ombres"), ["drawDistance"] = Math.Max(4000, portee * 4), ["streamRange"] = Math.Min(100000, Math.Max(10000, portee * 5)) };
            if (v.S("sorte") == "spot") (o["outerCone"], o["innerCone"]) = (v.D("angle") / 2, R1(v.D("angle") * .35));
            return o;
        }
        JsonArray Blocs() { var l = new JsonArray(); if (v.B("joueurs")) l.Add((JsonNode) "characters"); if (v.B("sorts")) l.Add((JsonNode) "spells"); return l.Count > 0 ? l : throw new Probleme($"« {e.Nom} » ne bloque rien : coche au moins une case dans sa fiche."); }
    }

    // ---------------------------------------------------------------- scenes

    private sealed record ScenesPretes(Dictionary<string, string> Pris, JsonArray Objets, List<string> Cacher, JsonArray Scenes);
    private static double[] Finir(double[] p) => [.. p.Select((v, i) => Champs.Fixe(v, i < 3 ? 2 : 6))];
    private static IEnumerable<(int N, double[] T, string Modele, string Habits)> Membres(Element e) { var n = e.Modele != "" ? -1 : 0; foreach (var (t, modele, habits, _) in e.Morceaux()) yield return (n++, t, modele, habits); }
    /// <summary>Tout ce que la ressource Arcane MP doit savoir des scenes.</summary>
    private ScenesPretes ScenesPourArcane()
    {
        var pris = new Dictionary<string, string>(); var objets = new JsonArray(); var cacher = new List<string>(); var sortie = new JsonArray();
        foreach (var s in _scenes)
        {
            var ids = Participants(s); if (ids.Count == 0 && !s.Etats.Any(e => e.Ligne?.Effets.Count > 0)) continue;
            var (groupes, vivants) = (new JsonArray(), new JsonArray()); var numero = new Dictionary<string, int>(); var centre = new double[3]; var compte = 0;
            void Compter(double[] p) { compte++; for (var i = 0; i < 3; i++) centre[i] += p[i]; }
            foreach (var id in ids)
            {
                var js = s.Etats.Select((_, i) => i > 0 ? Suivre(id, s, i) : null).ToList(); var v = s.Etats.Select(e => Dans(id, e)).ToList(); var r = v.Find(Vu) ?? js.Find(j => j is not null)?.Ref;
                if (pris.TryGetValue(id, out var ou)) throw new Probleme($"« {r?.Nom ?? id} » est dans deux scènes, « {ou} » et « {s.Nom} ». Retire-le de l'une des deux.");
                pris[id] = s.Nom;
                if (v[0]?.Cle is { } cle0 && !cacher.Contains(cle0)) cacher.Add(cle0);
                if (r is null || !v.Any(Vu) && !js.Any(j => j?.L?.Points.Count > 0)) continue;
                Compter(r.T);
                var pistes = new JsonArray([.. js.Select(j => j?.L is not { } l ? null : (JsonNode) new JsonObject { ["debut"] = l.Debut, ["fin"] = l.Fin, ["c"] = l.C, ["points"] = new JsonArray([.. l.Points.Select(q => (JsonNode) new JsonObject { ["t"] = q.T, ["p"] = Champs.A(Finir(q.P)), ["v"] = Rond(q.V), ["c"] = q.C })]) })]);
                if (r.Vivant)
                {
                    var l = v.Select(x => Vu(x) ? Vivant(x!) : ((string, JsonObject)?) null).ToList(); if (l.Find(x => x is not null) is not { } un) continue;
                    if (un.Item1 == "points") throw new Probleme($"« {r.Nom} » est un point : il ne change pas pendant une scène.");
                    vivants.Add((JsonNode) new JsonObject { ["kind"] = un.Item1, ["etats"] = new JsonArray([.. l.Select(x => (JsonNode?) x?.Item2)]), ["pistes"] = pistes }); continue;
                }
                var membres = Membres(r).Select(m => (m.Modele, m.Habits, Place: Relatif(r.T, m.T))).ToList();
                if (membres.Count == 0) { if (js.Any(j => j?.L is not null && j.Va == 1 && j.Vb == 1)) throw new Probleme($"« {r.Nom} » n'a pas de modèle : il peut être masqué, pas déplacé."); continue; }
                // Cache, il attend deja la ou il reapparaitra : personne ne le voit filer a travers la piece.
                var poses = v.Select((x, m) => Vu(x) ? (double[]) [.. Finir(x!.T), 1] : [.. Finir((m + 1 < js.Count ? js[m + 1]?.Courbe?.Pts[0].P : null) ?? js[m]?.Courbe?.Pts[^1].P ?? r.T), 0]).ToList(); var visible = poses[0][10] != 0;
                numero[id] = groupes.Count;
                groupes.Add((JsonNode) new JsonObject
                {
                    ["poses"] = new JsonArray([.. poses.Select(p => (JsonNode) Champs.A(p))]), ["pistes"] = pistes, ["membres"] = new JsonArray([.. membres.Select(m =>
                    {
                        var cle = $"s{objets.Count}"; var p = Composer(poses[0], m.Place);
                        objets.Add((JsonNode) Placer(cle, r.Nom, m.Modele, m.Habits, [.. p[..7], .. p[7..].Select(q => visible ? q : Math.Sign(q == 0 ? 1 : q) * .001)], r.Collision, s.Nom, r.Plus));
                        return (JsonNode) new JsonObject { ["ref"] = cle, ["place"] = Champs.A(m.Place) };
                    })]),
                });
            }
            var etats = new JsonArray();
            for (var i = 0; i < s.Etats.Count; i++)
            {
                var e = s.Etats[i]; var o = (JsonObject) e.Reglages.DeepClone(); (o["nom"], o["son"], o["nuage"]) = (e.Nom, "", false);
                if (i == 0) { if (e.DunCoup) o["envers"] = false; etats.Add((JsonNode) o); continue; }
                o["ligne"] = new JsonObject { ["duree"] = e.Ligne!.Duree, ["effets"] = new JsonArray([.. e.Ligne.Effets.Select(k =>
                {
                    var suit = k.Suit && k.Sur is not null && numero.ContainsKey(k.Sur); var p = LieuDe(k, s, i); if (ids.Count == 0) Compter(p);
                    var x = new JsonObject { ["t"] = k.T }; if (k.Son is not null) (x["son"], x["portee"]) = (k.Son, k.Portee); else (x["modele"], x["duree"], x["echelle"]) = (k.Modele, k.Duree, k.Echelle);
                    if (suit) (x["g"], x["suit"], x["x"], x["y"], x["z"]) = (numero[k.Sur!], true, k.X, k.Y, k.Z); else (x["x"], x["y"], x["z"]) = (R1(p[0]), R1(p[1]), R1(p[2]));
                    return (JsonNode) x;
                })]) };
                etats.Add((JsonNode) o);
            }
            double C(int i) => R1(centre[i] / Math.Max(1, compte));
            sortie.Add((JsonNode) new JsonObject { ["id"] = s.Id, ["nom"] = s.Nom, ["etats"] = etats, ["groupes"] = groupes, ["vivants"] = vivants, ["centre"] = new JsonObject { ["x"] = C(0), ["y"] = C(1), ["z"] = C(2) }, ["declencheur"] = s.Declencheur.DeepClone() });
        }
        return new ScenesPretes(pris, objets, cacher, sortie);
    }

    private static JsonObject Placer(string cle, string nom, string modele, string habits, double[] t, bool collision, string couche, JsonObject? plus)
    {
        var o = new JsonObject { ["ref"] = cle, ["nom"] = nom, ["modele"] = modele, ["habits"] = habits, ["t"] = Champs.A(t), ["collision"] = collision, ["couche"] = couche };
        if (plus is not null) o["plus"] = plus.DeepClone(); return o;
    }

    public bool RienAEnvoyer => _base.Count == 0 && _scenes.Count == 0;
    /// <summary>La demande complete a la ressource, et ce qu'elle contient.</summary>
    public (JsonObject Demande, List<string> Scenes, int Portes) PourArcane(string nom)
    {
        var s = ScenesPourArcane(); var tous = _base.Values.Where(e => !s.Pris.ContainsKey(e.Id)).ToList(); var verrous = Verrous(tous); var l = tous.Where(e => !(e.Verrou is not null && ASaPlace(e))).ToList();
        var renvois = new Dictionary<string, Dictionary<int, string>>(); var vivants = new JsonArray([.. l.Where(e => e.Vivant && !e.Masque).Select(e => { var (k, i) = Vivant(e); return (JsonNode) new JsonObject { ["kind"] = k, ["item"] = i }; })]);
        foreach (var e in l.Where(e => !e.Masque && !e.Vivant))
        {
            var refs = renvois[e.Id] = [];
            foreach (var m in Membres(e))
            {
                var cle = $"o{s.Objets.Count}"; refs[m.N] = cle; var plus = e.Plus;
                if (refs.Count > 1 && plus is not null) { plus = (JsonObject) plus.DeepClone(); foreach (var k in plus.Select(x => x.Key).ToList()) if (k is not ("vu" or "charge" or "monde")) plus.Remove(k); } // une invite ou un son ne se repete pas a chaque morceau
                s.Objets.Add((JsonNode) Placer(cle, m.N < 0 ? e.Nom : NomDe(m.Modele), m.Modele, m.Habits, m.T, e.Collision, e.Couche, plus));
            }
        }
        var portes = PortesPourArcane(l, renvois);
        return (new JsonObject
        {
            ["nom"] = nom, ["carte"] = chargeur.Carte, ["cacher"] = new JsonArray([.. l.Where(e => e.Cle is not null).Select(e => e.Cle!).Concat(s.Cacher).Select(c => (JsonNode) c)]),
            ["objets"] = s.Objets, ["vivants"] = vivants, ["scenes"] = s.Scenes, ["portes"] = portes, ["verrous"] = verrous,
        }, [.. s.Scenes.Select(x => x!["nom"]!.GetValue<string>())], portes.Count + verrous.Count);
    }
}
