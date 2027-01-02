using System.Numerics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ImGuiNET;
using Cle = HLExtracteur.Mouvement.Cle;

namespace HLExtracteur.Natif;

/// <summary>Panneau des scenes : la ligne de temps, a la maniere d'un logiciel de montage. Une piste par objet, une pour les effets, une pour les sons.</summary>
public sealed unsafe partial class Application
{
    private bool _ligneVoulue, _lignePresente; private float _ligneHaut;
    private (double Etale, string Ordre, bool Effets) _recent = (1, "centre", true);
    private static readonly (string, string)[] Ordres = [("centre", "du centre vers les bords"), ("bords", "des bords vers le centre"), ("rang", "d'un bout à l'autre"), ("hasard", "au hasard"), ("ensemble", "tous ensemble")];
    private sealed class PisteVue { public string Id = "", Nom = "", Entier = ""; public List<Cle> L = []; public bool Entre, Sort; }
    private List<PisteVue> _pistes = []; private (int, Etape?) _pistesDe;
    private sealed class Tenue { public char Genre; public string Id = ""; public int N; public Atelier.Prise? Prise; public double T0, T1, Depart, Ici; public float X0; public bool Bouge; public List<string> Ids = []; }
    private Tenue? _tenue; private string _chercheEffet = "", _effetFait = "?"; private List<string> _effetsTrouves = []; private double _effetA;

    private void BasculerScenes(Atelier a) { _ligneVoulue = !_ligneVoulue; if (!_ligneVoulue && a.Courant is not null) { a.ArretTotal(); a.MontrerScene(null, null); } }

    private static List<PisteVue> Pister(Atelier a)
    {
        var l = Atelier.Participants(a.Courant!.Scene).Select(id => (Id: id, J: a.Suivre(id))).Where(x => x.J?.L is not null).Select(x => (x.Id, J: x.J!, L: a.Points(x.Id, x.J)!)).OrderBy(x => x.L[0].T).ThenBy(x => x.L[^1].T).ToList();
        static string Court(string n) => Regex.Replace(Regex.Match(n, @"\((.+)\)$") is { Success: true } m ? m.Groups[1].Value : n, "^(SM|SK|BP)_", ""); var compte = l.GroupBy(x => Court(x.J.Ref.Nom)).ToDictionary(g => g.Key, g => g.Count()); var vus = new Dictionary<string, int>();
        return [.. l.Select(x => { var n = Court(x.J.Ref.Nom); vus[n] = vus.GetValueOrDefault(n) + 1; return new PisteVue { Id = x.Id, Nom = compte[n] > 1 ? $"{vus[n]}. {n}" : n, Entier = x.J.Ref.Nom, L = x.L, Entre = x.J.Va == 0, Sort = x.J.Vb == 0 }; })];
    }
    /// <summary>Un point tout pret peut tomber au meme instant que l'apparition ou la disparition : on n'en montre qu'un.</summary>
    private static bool DebutDouble(List<Cle> l) => l.Count > 2 && l[0].V == 0 && l[1].T - l[0].T < Atelier.Eps;
    private static bool FinDouble(List<Cle> l) => l.Count > 2 && l[^1].V == 0 && l[^1].T - l[^2].T < Atelier.Eps;
    private static string Role(List<Cle> l, int n) => n == 0 ? l[0].V != 0 ? "Départ" : "Apparition" : n == 1 && DebutDouble(l) ? "Apparition" : n == l.Count - 1 && l[n].V == 0 || n == l.Count - 2 && FinDouble(l) ? "Disparition" : "Point";

    private void LigneDeTemps(Atelier a)
    {
        if (a.Courant is not null) _ligneVoulue = true; if (_lignePresente = _ligneVoulue && _panneauxVisibles) { } else return;
        var large = _zone.Z - E(20); ImGui.SetNextWindowPos(new(_zone.X + E(10), _zone.Y + _zone.W - E(10)), ImGuiCond.Always, new(0, 1)); ImGui.SetNextWindowSize(new(large, 0)); ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(.11f, .125f, .137f, .985f)); ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, E(8));
        ImGui.Begin("##scenes", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing); ImGui.PopStyleVar(); ImGui.PopStyleColor(); Essayer(() => DessinerLigne(a, large)); _ligneHaut = ImGui.GetWindowHeight(); ImGui.End();
    }

    private void DessinerLigne(Atelier a, float large)
    {
        var c = a.Courant; ImGui.SetNextItemWidth(E(190));
        if (ImGui.BeginCombo("##scene", c?.Scene.Nom ?? (a.Scenes.Count > 0 ? "Choisir une scène" : "Aucune scène")))
        {
            if (c is not null && ImGui.Selectable("Aucune : la carte au départ")) { a.ArretTotal(); a.Visee = null; a.MontrerScene(null, null); }
            foreach (var s in a.Scenes) if (ImGui.Selectable(s.Nom + "##" + s.Id, c?.Scene == s)) OuvrirScene(a, s); ImGui.EndCombo(); if (a.Courant != c) return;
        }
        ImGui.SameLine(); if (Bout("Nouvelle scène")) Nommer("Nouvelle scène", a.Scenes.Count > 0 ? $"Scène {a.Scenes.Count + 1}" : "Salle de duel", "Créer", a.NouvelleScene); if (c is null) { ImGui.SameLine(); if (Bout("Voir un exemple")) { FaireExemple(); return; } Info("Pose devant toi une petite scène toute faite, à lire puis à modifier"); }
        if (c is null) { PetitTexte("Une scène, c'est un moment où ta carte s'anime : des objets apparaissent, bougent ou disparaissent, avec des effets et des sons. Crée-en une, ou pars d'un exemple : sa ligne de temps s'ouvre ici."); return; }
        var (scene, etat, t) = (c.Scene, c.Etat, c.T); var etats = scene.Etats; var ligne = etat.Ligne!; var lit = a.EnLecture; var rang = a.Rang; var plusieurs = etats.Count > 2;
        if (plusieurs)
        {
            for (var n = 1; n < etats.Count; n++) { var e = etats[n]; ImGui.SameLine(0, E(4)); if (Actif($"{n}. {e.Nom}", e == etat)) { a.ArretTotal(); a.Visee = null; a.MontrerScene(scene, e, 0); return; } if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) { var x = e; Nommer("Renommer l'étape", x.Nom, "Valider", v => a.RenommerEtape(x, v)); } Info($"De « {etats[n - 1].Nom} » à « {e.Nom} ». Double-clic pour renommer."); }
            ImGui.SameLine(); if (BIcone("chaine", "Joue toutes les étapes à la suite", mot: "Tout", cote: 26)) { a.Enchainer(); return; }
        }
        ImGui.SameLine(); if (Bout("+ Étape")) Nommer("Ajouter une étape", $"Étape {etats.Count}", "Créer", a.NouvelleEtape); Info("Une autre ligne de temps à la suite, jouée quand on déclenche la scène de nouveau");
        var supprimer = plusieurs ? "Supprimer…" : "Supprimer la scène"; var bout = ImGui.CalcTextSize("Déclencheur").X + ImGui.CalcTextSize(supprimer).X + E(46); ImGui.SameLine(MathF.Max(ImGui.GetItemRectMax().X - ImGui.GetWindowPos().X + E(8), large - bout)); if (Bout("Déclencheur")) Declencheur(a, scene); Info("Ce qui lance la scène en jeu : touche, zone, heure, commande"); ImGui.SameLine();
        if (Bout(supprimer)) { if (plusieurs) ImGui.OpenPopup("supprimer"); else Oter(false); } void Oter(bool etape) => Confirmer("Supprimer", etape ? $"Supprimer l'étape « {etat.Nom} » et sa ligne de temps ?" : $"Supprimer la scène « {scene.Nom} » ? Les objets reprennent leur place de départ.", "Supprimer", () => a.SupprimerScene(etape));
        if (ImGui.BeginPopup("supprimer")) { if (ImGui.Selectable($"L'étape « {etat.Nom} »")) Oter(true); if (ImGui.Selectable("Toute la scène")) Oter(false); ImGui.EndPopup(); }

        if (BIcone(lit ? "pause" : "lire", "Barre d’espace", fort: true, mot: lit ? "Arrêter" : "Lire", cote: 28)) { a.JouerDepuisIci(); return; } if (BIcone("debut", "Revenir au début", cote: 28)) { a.ArretTotal(); a.AllerAu(0); return; } if (BIcone("envers", "Voir à l'envers : le retour au départ en jeu", cote: 28)) { a.ArretTotal(); a.ALEnvers(); return; }
        ImGui.AlignTextToFramePadding(); ImGui.PushFont(_panneaux.Gras); ImGui.TextColored(Vif, t.ToString("0.0#", Virgule)); ImGui.PopFont(); ImGui.SameLine(0, E(6)); ImGui.TextColored(Doux, "sur"); ImGui.SameLine(0, E(6)); if (Nombre2("duree", ligne.Duree, .5, 600, E(58), "%.3g") is { } d) { a.Durer(d); return; } Info("Durée totale en secondes"); ImGui.SameLine(0, E(6)); ImGui.TextColored(Doux, "s"); ImGui.SameLine(0, E(14));
        foreach (var (sorte, titre) in new[] { ("entree", "Faire apparaître"), ("sortie", "Faire disparaître"), ("anim", "Animer") }) { if (Bout(titre)) { if (a.Mobiles().Count == 0) Mal($"« {titre} » : clique d'abord sur un objet dans la vue."); else ImGui.OpenPopup(sorte); } MenuPret(a, sorte); ImGui.SameLine(0, E(5)); }
        if (Bout("+ Effet")) OuvrirEffets("effet"); MenuEffets("effet", false, a.AjouterEffet); ImGui.SameLine(0, E(5)); if (Bout("+ Son")) OuvrirEffets("son"); MenuEffets("son", true, a.AjouterEffet); if (a.Courant is null || a.EnLecture != lit) return;

        if (_pistesDe != (a.Version, etat) || _tenue is not null) { _pistes = Pister(a); _pistesDe = (a.Version, etat); }
        Pistes(a, ligne, large - E(24)); if (a.Courant is not { } ici || ici.Etat != etat) return; Details(a, ligne);
        ImGui.AlignTextToFramePadding(); var conseil = lit ? "Espace pour arrêter." : _pistes.Count == 0 && ligne.Effets.Count == 0 ? "Pour commencer : clique sur un objet, puis sur « Faire apparaître ». Ou avance le curseur sur la règle et déplace l'objet : son mouvement se crée tout seul."
            : t <= Atelier.Eps && rang == 1 ? "Le curseur est au début : ce que tu bouges ici change la place de départ, pour toute la carte. Avance-le pour créer un mouvement." : t <= Atelier.Eps ? $"Le curseur est au début : ce que tu bouges ici change la fin de « {etats[rang - 1].Nom} »." : a.Auto ? $"À {Atelier.EnSecondes(t)} : déplace, tourne ou agrandis un objet, et un point se pose ici." : $"À {Atelier.EnSecondes(t)} : ce que tu bouges emmène tout son mouvement avec lui.";
        var droite = ImGui.CalcTextSize("Poser un point").X + ImGui.CalcTextSize("Bouger crée un point").X + E(90); ImGui.PushFont(_panneaux.Petit); ImGui.PushTextWrapPos(MathF.Max(E(200), large - droite - E(10))); ImGui.TextColored(Doux, conseil); ImGui.PopTextWrapPos(); ImGui.PopFont(); ImGui.SameLine(large - droite);
        if (Bout("Poser un point")) a.AjouterPoint(); Info("Pose un point à cet instant pour l'objet choisi, sans le bouger : il y restera jusque-là"); ImGui.SameLine(); Coche2("Bouger crée un point", ref a.Auto); Info("Décoché, bouger un objet déplace tout son mouvement au lieu de poser un point");
    }
    private static readonly System.Globalization.NumberFormatInfo Virgule = new() { NumberDecimalSeparator = "," };
    private bool Actif(string t, bool on) { if (on) { ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(.227f, .184f, .125f, 1)); ImGui.PushStyleColor(ImGuiCol.Text, Vif); } var c = Bout(t); if (on) ImGui.PopStyleColor(2); return c; }
    private void OuvrirScene(Atelier a, Scene s) { a.ArretTotal(); a.Visee = null; a.MontrerScene(s, s.Etats[1], 0); var l = Atelier.Participants(s).Select(id => a.Suivre(id, s, 1)?.Ref).Where(r => r is not null).Select(r => Chargeur.Instancier(r!.T).P).ToList(); if (l.Count == 0) return; var m = l.Aggregate(Vector3.Zero, (x, y) => x + y) / l.Count; if ((m - _oeil).Length() > 60) Voler(m + new Vector3(-9, 7, -9), MathF.Atan2(-9, -9), -.5f); }

    private void MenuPret(Atelier a, string sorte)
    {
        if (!ImGui.BeginPopup(sorte)) return; var n = a.Mobiles().Count; var l = sorte == "entree" ? Apparitions.Entrees : sorte == "sortie" ? Apparitions.Sorties : Apparitions.Animations; ImGui.PushItemWidth(E(150));
        foreach (var m in l) { var p = ImGui.GetCursorScreenPos(); var clic = ImGui.Selectable("##" + m.Id, false, 0, new(E(330), E(38))); var d = ImGui.GetWindowDrawList(); d.AddText(p + new Vector2(E(6), E(2)), Encre, m.Nom); ImGui.PushFont(_panneaux.Petit); d.AddText(p + new Vector2(E(6), E(20)), DouxU, m.Dit); ImGui.PopFont(); if (clic) a.AppliquerPret(sorte, m, _recent.Ordre == "ensemble" ? 0 : _recent.Etale, _recent.Ordre, _recent.Effets); }
        if (sorte != "anim") Coche2("Avec effet magique et son", ref _recent.Effets);
        if (n > 1) { Etiquette($"Les {n} objets, étalés sur (s)"); ImGui.SameLine(E(200)); if (Nombre2("etale", _recent.Etale, 0, 60, E(130)) is { } e) _recent.Etale = e; Etiquette("Ordre"); ImGui.SameLine(E(120)); if (Liste("ordre", Ordres, _recent.Ordre, out var o, E(210))) _recent.Ordre = o; }
        ImGui.PopItemWidth(); ImGui.EndPopup();
    }
    private void OuvrirEffets(string popup) { (_chercheEffet, _effetFait) = ("", "?"); ImGui.OpenPopup(popup); }
    /// <summary>Choix d'un effet ou d'un son : les plus utiles d'abord, tout le jeu en cherchant.</summary>
    private void MenuEffets(string popup, bool son, Action<bool, string, string> prendre)
    {
        if (!ImGui.BeginPopup(popup)) return; if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere(); ImGui.SetNextItemWidth(E(340)); ImGui.InputTextWithHint("##q", son ? "Chercher un son du jeu (en anglais)" : "Chercher un effet du jeu (en anglais)", ref _chercheEffet, 60); var q = _chercheEffet.Trim();
        if (q != _effetFait && ImGui.GetTime() > _effetA) { _effetFait = q; _effetA = ImGui.GetTime() + .2; if (q != "") Faire(() => Trouver(q, son ? "sons" : "VFX_NS_", false).L.Take(300).ToList(), l => { if (_effetFait == q) _effetsTrouves = l; }); }
        ImGui.BeginChild("##l", new(E(340), E(290))); var base_ = son ? Apparitions.Sons.Select(s => (s.Nom, s.Son)) : Apparitions.Effets.Select(s => (s.Nom, s.Chemin)); var trouves = _effetsTrouves.Select(c => { var n = Atelier.NomDe(c); return (Regex.Replace(n, "^VFX_NS_|_Play$", "").Replace('_', ' '), son ? n : c); }); var liste = (q == "" ? base_ : trouves).ToList();
        foreach (var (nom, chemin) in liste) if (Ligne(chemin, nom, aide: chemin)) { ImGui.CloseCurrentPopup(); prendre(son, nom, chemin); } if (liste.Count == 0) PetitTexte("Rien trouvé. Essaie un mot anglais : smoke, fire, spark, thunder…"); ImGui.EndChild(); ImGui.EndPopup();
    }

    // ---------------------------------------------------------------- pistes

    private void Pistes(Atelier a, Ligne ligne, float large)
    {
        var io = ImGui.GetIO(); var (colonne, rangee, marge) = (E(160), E(24), E(10)); var duree = ligne.Duree;
        List<(Effet E, int N, double Fin, int Rang)> Ranger(bool son) { var r = new List<(Effet, int, double, int)>(); var rangs = new List<double>(); foreach (var e in ligne.Effets.Where(e => e.Son is not null == son && a.Ensemble(e.Id)[0] == e).OrderBy(e => e.T)) { var tous = a.Ensemble(e.Id); var fin = tous.Max(k => k.T + k.Duree); var l = Math.Max(fin - e.T, duree * .13); var k = rangs.FindIndex(x => x <= e.T + 1e-6); if (k < 0) { k = Math.Min(rangs.Count, 5); if (k == rangs.Count) rangs.Add(0); } rangs[k] = Math.Max(rangs[k], e.T + l); r.Add((e, tous.Count, fin, k)); } return r; } // ceux qui se chevauchent se mettent l'un sous l'autre
        var (effets, sons) = (Ranger(false), Ranger(true)); float Haut(List<(Effet E, int N, double Fin, int Rang)> l) => E(3) + Math.Max(1, l.Count == 0 ? 1 : l.Max(x => x.Rang) + 1) * E(21); var total = rangee + Haut(effets) + Haut(sons) + _pistes.Count * rangee; var visible = MathF.Min(total + 2, MathF.Min(E(240), _zone.W * .3f));
        ImGui.PushStyleColor(ImGuiCol.ChildBg, 0xff171512); ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero); ImGui.BeginChild("##pistes", new(large, visible)); ImGui.PopStyleVar(); ImGui.PopStyleColor(); var d = ImGui.GetWindowDrawList(); var p0 = ImGui.GetCursorScreenPos(); var w = ImGui.GetContentRegionAvail().X; var (x0, x1) = (p0.X + colonne + marge, p0.X + w - marge);
        float X(double t) => x0 + (float) Math.Clamp(t / duree, 0, 1) * (x1 - x0); double T(float x) => (x - x0) / (x1 - x0) * duree; double Cran(double t) { t = Math.Clamp(t, 0, duree); return io.KeyAlt ? t : Math.Round(t / .05) * .05; } var s = io.MousePos; var vise = (Genre: ' ', Id: "", N: 0); var y = p0.Y;
        void Nom(string n, float h, bool on = false) { if (on) d.AddRectFilled(new(p0.X, y), new(p0.X + colonne, y + h), 0xff202f3a); d.PushClipRect(new(p0.X, y), new(p0.X + colonne - E(4), y + h), true); ImGui.PushFont(_panneaux.Petit); d.AddText(new(p0.X + E(8), y + (MathF.Min(h, rangee) - ImGui.GetTextLineHeight()) / 2), on ? VifU : DouxU, n); ImGui.PopFont(); d.PopClipRect(); d.AddLine(new(p0.X, y + h), new(p0.X + w, y + h), 0xff2c2823); }
        ImGui.InvisibleButton("##tout", new(w, total)); var dessus = ImGui.IsItemHovered(); var presse = ImGui.IsItemClicked(ImGuiMouseButton.Left);
        y += rangee; var bulle = "";
        foreach (var (titre, l, son) in new[] { ("Effets", effets, false), ("Sons", sons, true) })
        {
            var h = Haut(l); Nom(titre, h);
            foreach (var (e, n, fin, rang) in l)
            {
                var t = _tenue is { Genre: 'f' } te && te.Id == e.Id ? te.T1 : e.T; var (a0, b0) = (new Vector2(X(t), y + E(3) + rang * E(21)), new Vector2(MathF.Max(X(t) + E(16), X(t + fin - e.T)), y + E(21) + rang * E(21))); var on = a.Visee?.Effet == e.Id; d.AddRectFilled(a0, b0, son ? 0xff59442cu : 0xff57364au, E(5)); d.AddRectFilled(a0, new(a0.X + E(3), b0.Y), son ? 0xffc59a5cu : 0xffca7cb0u, E(2)); if (on) d.AddRect(a0, b0, VifU, E(5), 0, 2);
                ImGui.PushFont(_panneaux.Petit); var nom = n > 1 ? $"{n} × {e.Nom}" : e.Nom; d.AddText(a0 + new Vector2(E(7), E(1)), son ? 0xfff7e7d5u : 0xfff5d9eau, nom); var bord = MathF.Max(b0.X, a0.X + ImGui.CalcTextSize(nom).X + E(10)); ImGui.PopFont(); if (dessus && s.X >= a0.X && s.X <= bord && s.Y >= a0.Y && s.Y <= b0.Y) { vise = ('f', e.Id, 0); bulle = $"{e.Nom} à {Atelier.EnSecondes(t)}"; }
            }
            y += h;
        }
        foreach (var p in _pistes)
        {
            Nom(p.Nom, rangee, a.EstChoisi(p.Id)); var l = p.L; var (a0, b0) = (X(l[0].T), X(l[^1].T)); var m = y + rangee / 2; d.AddRectFilled(new(a0, m - E(4)), new(MathF.Max(a0 + E(4), b0), m + E(4)), 0xff305d7d, E(4)); if (dessus && s.Y >= y && s.Y < y + rangee && s.X >= a0 && s.X <= MathF.Max(a0 + E(4), b0) && MathF.Abs(s.Y - m) < E(7)) { vise = ('b', p.Id, 0); bulle = $"{p.Entier} : glisse pour décaler tout son mouvement"; }
            for (var n = 0; n < l.Count; n++)
            {
                if (n == 0 && DebutDouble(l) || n == l.Count - 1 && FinDouble(l)) continue; var role = Role(l, n); var x = X(l[n].T); var r = E(6.5f); var on = a.Visee is { } vi && vi.Id == p.Id && vi.N == n; var creux = role is "Apparition" or "Disparition"; Vector2[] q = [new(x, m - r), new(x + r, m), new(x, m + r), new(x - r, m)]; d.AddConvexPolyFilled(ref q[0], 4, creux ? 0xff171512u : on ? 0xffffffffu : VifU); d.AddPolyline(ref q[0], 4, on ? 0xffffffffu : VifU, ImDrawFlags.Closed, E(2));
                if (dessus && MathF.Abs(s.X - x) < E(8) && MathF.Abs(s.Y - m) < E(9)) { vise = ('c', p.Id, n); bulle = $"{role} à {Atelier.EnSecondes(l[n].T)}"; }
            }
            if (dessus && s.X < p0.X + colonne && s.Y >= y && s.Y < y + rangee) { vise = ('n', p.Id, 0); bulle = $"Choisir {p.Entier} dans la vue"; } y += rangee;
        }
        // La regle reste en haut quand on fait defiler.
        y = p0.Y + ImGui.GetScrollY(); d.AddRectFilled(new(p0.X, y), new(p0.X + w, y + rangee), Leve); ImGui.PushFont(_panneaux.Petit); d.AddText(new(p0.X + E(8), y + E(5)), DouxU, "secondes"); var pas = new[] { .5, 1, 2, 5, 10, 30, 60, 120 }.FirstOrDefault(k => duree / k <= 12, 300); for (var t = 0.0; t <= duree + 1e-6; t += pas) { var x = X(t); var n = t.ToString("0.#", Virgule); d.AddLine(new(x, y + E(17)), new(x, y + rangee), 0xff5d5750); d.AddText(new(x - ImGui.CalcTextSize(n).X / 2, y + E(2)), DouxU, n); } ImGui.PopFont(); if (dessus && s.Y < y + rangee) vise = (s.X >= p0.X + colonne ? 'r' : ' ', "", 0);
        var k0 = X(a.Courant!.T); d.AddLine(new(k0, y), new(k0, p0.Y + MathF.Max(total, visible)), 0xff576ae2, E(2)); d.AddTriangleFilled(new(k0 - E(6), y), new(k0 + E(6), y), new(k0, y + E(9)), 0xff576ae2);
        ImGui.EndChild(); if (bulle != "" && _tenue is null && dessus) { ImGui.BeginTooltip(); ImGui.TextUnformatted(bulle); ImGui.EndTooltip(); } if (vise.Genre is 'b' or 'c' or 'f' && _tenue is null) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);

        // ---- gestes
        bool Choisir(List<string> l, IEnumerable<string> avec) { var v = l.Where(id => a.Fiche(id) is { Masque: false }).ToList(); if (v.Count == 0) return false; a.Choisir([.. avec, .. v]); return true; }
        if (presse && _tenue is null)
        {
            if (a.EnLecture) { a.ArretTotal(); return; } var t = T(s.X);
            switch (vise.Genre)
            {
                case 'n': { a.Visee = null; var deja = io.KeyShift ? a.Choix.ToList() : []; a.ArretTotal(); if (!Choisir([vise.Id], deja)) Dire("Il est caché à cet instant : avance le curseur pour le voir."); return; }
                case 'f': { var e = ligne.Effets.Find(k => k.Id == vise.Id)!; _tenue = new Tenue { Genre = 'f', Id = e.Id, T0 = e.T, T1 = e.T, Depart = t, X0 = s.X }; break; }
                case 'c': { var g = a.Saisir([vise.Id]); var t0 = a.Points(vise.Id)![vise.N].T; _tenue = new Tenue { Genre = 'c', Id = vise.Id, N = vise.N, Prise = g, T0 = t0, T1 = t0, Depart = t, X0 = s.X }; break; }
                case 'b': { var ids = a.EstChoisi(vise.Id) ? a.Choix.Where(id => a.Points(id) is not null).ToList() : [vise.Id]; var ici = a.Courant.T; _tenue = new Tenue { Genre = 'b', Id = vise.Id, Ids = ids, Prise = a.Saisir(ids), T0 = a.Points(vise.Id)![0].T, Depart = t, X0 = s.X, Ici = ici }; break; }
                default: if (s.X < p0.X + colonne) break; a.Visee = null; _tenue = new Tenue { Genre = 'r', T1 = Cran(t), X0 = s.X }; a.Prendre(); a.Image(_tenue.T1); break;
            }
        }
        if (_tenue is not { } h1) return; var tm = T(s.X); if (MathF.Abs(s.X - h1.X0) >= 3) h1.Bouge = true;
        if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            if (h1.Genre == 'r') { h1.T1 = Cran(tm); a.Image(h1.T1); } else if (!h1.Bouge) { } else if (h1.Genre == 'f') h1.T1 = Cran(h1.T0 + tm - h1.Depart); else if (h1.Genre == 'c') h1.T1 = a.GlisserPoint(h1.Prise!, h1.Id, h1.N, Cran(h1.T0 + tm - h1.Depart)); else a.Glisser(h1.Prise!, Cran(h1.T0 + tm - h1.Depart) - h1.T0); return;
        }
        _tenue = null;
        switch (h1.Genre)
        {
            case 'r': a.Arreter(); break;
            case 'f': if (h1.Bouge) a.ReglerEffet(h1.Id, null, Champs.Arr(h1.T1)); a.AllerAu(h1.T1); a.Visee = new(null, 0, h1.Id); break;
            case 'c': if (h1.Bouge) a.Lacher(h1.Prise!, h1.T1); else a.AllerAu(h1.T0); Choisir([h1.Id], []); a.Visee = new(h1.Id, h1.N, null); break;
            case 'b': if (h1.Bouge) a.Lacher(h1.Prise!, h1.Ici); else { a.Visee = null; a.AllerAu(Cran(tm)); } Choisir([h1.Id], h1.Ids.Count > 1 ? h1.Ids : []); break;
        }
    }

    /// <summary>Reglages du point ou de l'effet choisi.</summary>
    private void Details(Atelier a, Ligne ligne)
    {
        if (a.Visee is not { } v || a.Pris || _tenue is not null) return; var p = ImGui.GetCursorScreenPos(); ImGui.GetWindowDrawList().AddRectFilled(p, p + new Vector2(ImGui.GetContentRegionAvail().X, E(36)), 0xff202f3a, E(6)); ImGui.SetCursorScreenPos(p + new Vector2(E(10), E(5))); ImGui.BeginGroup(); ImGui.AlignTextToFramePadding();
        void Mot(string t) { ImGui.SameLine(0, E(10)); ImGui.AlignTextToFramePadding(); ImGui.TextColored(Doux, t); ImGui.SameLine(0, E(5)); }
        if (v.Effet is { } id)
        {
            if (ligne.Effets.Find(k => k.Id == id) is not { } e) { a.Visee = null; ImGui.EndGroup(); return; } var n = a.Ensemble(id).Count; void Regler(Action<Effet>? f, double? t = null) { a.ReglerEffet(id, f, t); a.Visee = v; } ImGui.TextUnformatted(n > 1 ? $"{n} × {e.Nom}" : e.Nom);
            Mot("à"); if (Nombre2("t", e.T, 0, 600, E(58), "%.3g") is { } t) Regler(null, t); Mot("s");
            if (e.Son is null) { Mot("dure"); if (Nombre2("d", e.Duree, .1, 120, E(58), "%.3g") is { } d) Regler(k => k.Duree = d); Mot("s     taille"); if (Nombre2("e", e.Echelle, .05, 50, E(58), "%.3g") is { } k2) Regler(k => k.Echelle = k2); if (e.Sur is not null) { ImGui.SameLine(0, E(10)); var suit = e.Suit; if (Coche2("suit l'objet", ref suit)) Regler(k => k.Suit = suit); } }
            else { Mot("entendu à"); if (Nombre2("p", e.Portee / 100, 1, 1000, E(64)) is { } m) Regler(k => k.Portee = m * 100); Mot("m"); }
            if (n == 1) { ImGui.SameLine(); if (Bout("Placer au centre de la vue")) { a.PlacerEffet(id); } Info("L'effet se joue là où tu regardes, au lieu de rester sur l'objet"); }
            ImGui.SameLine(); if (Bout("Changer")) OuvrirEffets("changer"); MenuEffets("changer", e.Son is not null, (son, nom, c) => Regler(k => { k.Nom = nom; if (son) k.Son = c; else k.Modele = c; })); ImGui.SameLine(); if (Bout("Supprimer")) a.OterEffet(id);
        }
        else if (a.Points(v.Id!) is { } l && v.N < l.Count)
        {
            var role = Role(l, v.N); ImGui.TextUnformatted(role); Mot($"à {Atelier.EnSecondes(l[v.N].T)}");
            if (role is "Point" or "Disparition") { Mot("   Arrive ici"); if (Liste("courbe", Apparitions.Courbes, l[v.N - 1].C, out var c, E(190))) a.Courber(v.Id!, v.N, c); if (role == "Point") { ImGui.SameLine(); if (Bout("Supprimer le point")) a.OterPoint(v.Id!, v.N); Info("Touche Suppr"); } }
            else if (role == "Apparition") { ImGui.SameLine(); if (Bout("Changer d'apparition") && a.Mobiles().Count > 0) ImGui.OpenPopup("entree"); MenuPret(a, "entree"); } else Mot("sa place au début");
        }
        else a.Visee = null;
        ImGui.EndGroup(); ImGui.SetCursorScreenPos(p + new Vector2(0, E(42)));
    }

    // ---------------------------------------------------------------- declencheur

    private void Declencheur(Atelier a, Scene s)
    {
        var d = s.Declencheur; var type = d.S("type", "commande"); var texte = d.S("texte", "Transformer la salle"); var rayon = (d.D("rayon") is > 0 and var r0 ? r0 : type == "zone" ? 800 : 250) / 100; var retour = d.D("retour"); var (de, vers) = (d.D("de", 20), d.D("a", 6)); double[]? lieu = d["x"] is null ? null : [d.D("x"), d.D("y"), d.D("z")]; var touche = d.D("rayon") > 0; var tenir = s.Etats.Select(e => e.Reglages.D("tenir", 60)).ToArray(); var net = s.Etats[0].DunCoup; var mal = ""; var heures = string.Concat(Enumerable.Range(0, 48).Select(i => $"{i / 2} h {(i % 2 == 1 ? "30" : "00")}\0"));
        Fenetrer($"Déclencheur de « {s.Nom} »", () =>
        {
            PetitTexte("La commande et tes scripts marchent toujours. Choisis en plus comment les joueurs la déclenchent.");
            foreach (var (cle, nom) in new[] { ("commande", "Commande seulement"), ("touche", "Touche F près d'un point : joue l'étape suivante, puis revient au départ"), ("zone", "Quand un joueur entre dans une zone : joue la scène, puis revient quand elle est vide"), ("auto", "Toute seule, en boucle : une étape après l'autre, puis retour au départ"), ("heure", "Selon l'heure du jeu : se joue au début de ces heures, et revient à la fin") }) if (Rond(nom, type == cle)) { type = cle; if (!touche) rayon = cle == "zone" ? 8 : 2.5; }
            ImGui.Spacing(); if (type == "touche") { Etiquette("Texte de l'invite"); ImGui.SetNextItemWidth(-1); ImGui.InputText("##t", ref texte, 60); }
            if (type is "touche" or "zone") { Etiquette("Distance (m)"); if (Nombre2("r", rayon, 1, 100, E(120)) is { } r) (rayon, touche) = (r, true); PetitTexte(lieu is null ? "Aucun point choisi." : $"Point : X {lieu[0]:0}, {lieu[1]:0}, {lieu[2]:0}"); if (Bout("Prendre le point au centre de la vue")) { var p = Devant(); lieu = [p.X * 100.0, p.Z * 100.0, p.Y * 100.0]; } }
            if (type == "heure") { var (i, j) = ((int) (de * 2), (int) (vers * 2)); Etiquette("De"); ImGui.SameLine(); ImGui.SetNextItemWidth(E(120)); if (ImGui.Combo("##de", ref i, heures)) de = i / 2.0; ImGui.SameLine(); Etiquette("à"); ImGui.SameLine(); ImGui.SetNextItemWidth(E(120)); if (ImGui.Combo("##a", ref j, heures)) vers = j / 2.0; }
            if (type == "auto") for (var i = 0; i < tenir.Length; i++) { Etiquette($"Rester sur « {s.Etats[i].Nom} » (s)"); if (Nombre2("p" + i, tenir[i], 1, 86400, E(120)) is { } x) tenir[i] = x; } else if (type != "heure") { Etiquette("Revenir au départ après (secondes, 0 = jamais)"); if (Nombre2("retour", retour, 0, 3600, E(120)) is { } x) retour = x; }
            Etiquette("Le retour au départ se fait"); var k = net ? 1 : 0; ImGui.SetNextItemWidth(E(280)); if (ImGui.Combo("##net", ref k, "En rejouant la scène à l'envers\0D'un coup\0")) net = k == 1; if (mal != "") PetitTexte(mal, Alerte); ImGui.Spacing();
            if (Fort("Enregistrer"))
            {
                if (type is "touche" or "zone" && lieu is null) { mal = "Vise le sol de la pièce, puis clique sur « Prendre le point »."; return; }
                a.ReglerScene(x => { var o = new JsonObject { ["type"] = type, ["retour"] = type is "auto" or "heure" ? 0 : retour }; if (type == "heure") (o["de"], o["a"]) = (de, vers); if (type is "touche" or "zone") (o["x"], o["y"], o["z"], o["rayon"], o["texte"]) = (lieu![0], lieu[1], lieu[2], rayon * 100, texte.Trim() is { Length: > 0 } t ? t : "Transformer la salle"); x.Declencheur = o; if (type == "auto") for (var i = 0; i < tenir.Length; i++) x.Etats[i].Reglages["tenir"] = tenir[i]; x.Etats[0].DunCoup = net; }); Fermer();
            }
            ImGui.SameLine(); if (Bout("Annuler")) Fermer();
        }, 680);
    }
}
