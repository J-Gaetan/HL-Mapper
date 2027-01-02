using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using ImGuiNET;

namespace HLExtracteur.Natif;

/// <summary>Onglets Monde et Affichage : le plan, les lieux, ce qui se voit et comment.</summary>
public sealed unsafe partial class Application
{
    // ---------------------------------------------------------------- monde

    private string _recherche = "", _carteVue = ""; private float _planX, _planY, _planE = 1; private bool _planBouge; private List<(int X, int Y, int N)> _casesPlan = [];
    private string[] _cartes = [];
    private void OngletMonde()
    {
        var c = _chargeur!; if (_carteVue != c.Carte) PreparerPlan(c.Carte); DessinerPlan(); ImGui.Spacing();
        if (_cartes.Length > 1) { ImGui.SetNextItemWidth(-1); if (ImGui.BeginCombo("##carte", c.Carte == "Overland" ? "Monde ouvert" : Propre(c.Carte))) { foreach (var n in _cartes) if (ImGui.Selectable(n == "Overland" ? "Monde ouvert" : Propre(n), n == c.Carte)) AllerSurCarte(n); ImGui.EndCombo(); } }
        if (_viserRecherche) { ImGui.SetKeyboardFocusHere(); _viserRecherche = false; } ImGui.SetNextItemWidth(-1); var entree = ImGui.InputTextWithHint("##recherche", "Chercher un lieu, ou x, y, z", ref _recherche, 100, ImGuiInputTextFlags.EnterReturnsTrue);
        var nombres = Regex.Matches(_recherche, @"-?\d+(\.\d+)?"); var coord = nombres.Count >= 2 && !Regex.IsMatch(_recherche, "[a-zA-Z]{3}"); if (coord && (Bout("Aller à ces coordonnées", new(-1, 0)) || entree)) AllerPoint([.. nombres.Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture))]);
        var mots = coord ? [] : _recherche.Split(' ', StringSplitOptions.RemoveEmptyEntries); var cherches = coord ? [] : Mots.Couper(_recherche, true); ImGui.BeginChild("##liste"); ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(E(4), E(1))); var vus = 0;
        foreach (var famille in Familles)
        {
            var l = _endroits.Where(e => e.Carte == c.Carte && e.Famille == famille && (mots.Length > 0 || !e.Dedans || e.Grotte) && mots.All(m => e.Nom.Contains(m, StringComparison.OrdinalIgnoreCase) || Repertoire.NomCourt(e.Chemin).Contains(m, StringComparison.OrdinalIgnoreCase)) || mots.Length > 0 && e.Carte == c.Carte && e.Famille == famille && cherches.All(m => m.Va(Repertoire.NomCourt(e.Chemin)))).ToList(); if (l.Count == 0) continue; vus += l.Count;
            ImGui.PushFont(_panneaux.Gras); var ouvert = ImGui.CollapsingHeader($"{famille} ({l.Count})###{famille}", mots.Length > 0 || famille == "Poudlard" || c.Carte != "Overland" ? ImGuiTreeNodeFlags.DefaultOpen : 0); ImGui.PopFont(); if (!ouvert) continue;
            Parcourir(l.Count, E(26), i =>
            {
                var e = l[i]; var place = ImGui.GetContentRegionAvail().X - E(50); if (Ligne(e.Chemin + e.Dedans, e.Nom + (e.Grotte ? " (grotte)" : ""), Nombre(e.N), retrait: e.Dedans && !e.Grotte ? 14 : 0, large: place, aide: e.Grotte ? "Grotte sous le château : le jeu ne la montre que de l'intérieur. Clique pour y entrer." : Repertoire.NomCourt(e.Chemin))) Aller(e);
                ImGui.SameLine(); ImGui.PushID("s" + e.Chemin + e.Dedans); if (ImGui.SmallButton("Seul")) { Aller(e); Isoler(e.Lieu); } Info("Ouvrir ce lieu en entier, sans ce qui l'entoure"); ImGui.PopID();
            });
        }
        if (vus == 0) PetitTexte("Aucun lieu trouvé."); ImGui.PopStyleVar(); ImGui.EndChild();
    }

    private void PreparerPlan(string carte)
    {
        _carteVue = carte; if (_cartes.Length == 0) _cartes = [.. _endroits.GroupBy(e => e.Carte).Where(g => g.Key != "").OrderBy(g => g.Key == "Overland" ? 0 : 1).ThenByDescending(g => g.Sum(e => e.N)).Select(g => g.Key)];
        var par = new Dictionary<(int, int), int>(); foreach (var e in _endroits) if (e.Carte == carte && !e.Dedans) foreach (var k in e.Cases) par[k] = par.GetValueOrDefault(k) + 1; _casesPlan = [.. par.Select(x => (x.Key.Item1, x.Key.Item2, x.Value))]; if (_casesPlan.Count == 0) return;
        int Q(Func<(int X, int Y, int N), int> f, float k) => _casesPlan.Select(f).Order().ElementAt((int) ((_casesPlan.Count - 1) * k)); var (a, b, c, d) = (Q(x => x.X, .02f), Q(x => x.X, .98f), Q(x => x.Y, .02f), Q(x => x.Y, .98f)); (_planX, _planY, _planE) = ((a + b + 1) / 2f, (c + d + 1) / 2f, MathF.Max(.3f, MathF.Min(290f / (b - a + 4), 200f / (d - c + 4))));
    }
    private void DessinerPlan()
    {
        var (l, h) = (E(290), E(200)); var p = ImGui.GetCursorScreenPos(); ImGui.InvisibleButton("##plan", new(l, h)); var d = ImGui.GetWindowDrawList(); var io = ImGui.GetIO(); var e = _planE * _panneaux.Echelle; var m = p + new Vector2(l, h) / 2; d.AddRectFilled(p, p + new Vector2(l, h), 0xff171512, E(5)); d.PushClipRect(p, p + new Vector2(l, h), true); var s = MathF.Max(1, e + .4f);
        foreach (var (x, y, n) in _casesPlan) { var q = m + new Vector2(x - _planX, y - _planY) * e; if (q.X < p.X - s || q.Y < p.Y - s || q.X > p.X + l || q.Y > p.Y + h) continue; d.AddRectFilled(q, q + new Vector2(s), ((uint) (MathF.Min(.85f, .12f + MathF.Log2(1 + n) * .12f) * 255) << 24) | 0x9eac96); }
        var ici = m + new Vector2(_oeil.X / 50 - _planX, _oeil.Z / 50 - _planY) * e; var av = Vector3.Normalize(Avant with { Y = 0 } + new Vector3(1e-5f, 0, 0)); d.AddCircleFilled(ici, E(4), 0xff2e9aff); d.AddLine(ici, ici + new Vector2(av.X, av.Z) * E(14), 0xff2e9aff, E(2)); d.PopClipRect(); Info("Clique pour t'y rendre, glisse pour bouger le plan, molette pour l'agrandir");
        if (ImGui.IsItemActive()) { if (ImGui.IsMouseDragging(ImGuiMouseButton.Left, E(4))) { _planBouge = true; _planX -= io.MouseDelta.X / e; _planY -= io.MouseDelta.Y / e; } } else if (ImGui.IsItemDeactivated()) { if (!_planBouge) { var q = (io.MousePos - m) / e; Aller((q.X + _planX) * 50, (q.Y + _planY) * 50, null, false); } _planBouge = false; }
        if (ImGui.IsItemHovered() && io.MouseWheel != 0) { var q = (io.MousePos - m) / e; var (x, y) = (q.X + _planX, q.Y + _planY); _planE = Math.Clamp(_planE * MathF.Exp(io.MouseWheel * .18f), .1f, 60); e = _planE * _panneaux.Echelle; q = (io.MousePos - m) / e; (_planX, _planY) = (x - q.X, y - q.Y); ImGui.SetItemKeyOwner(ImGuiKey.MouseWheelY); }
    }

    private void Aller(Endroit e)
    {
        if (_chargeur!.Carte != e.Carte) _chargeur.Carte = e.Carte; if (e.Grotte) Isoler(e.Lieu); else if (_chargeur.Isoles is not null) ToutAfficher();
        Aller(e.X, e.Y, e.Chemin, e.Dedans);
    }
    private void AllerSurCarte(string carte) { ToutAfficher(); _chargeur!.Carte = carte; PreparerPlan(carte); if (_endroits.Where(e => e.Carte == carte).MaxBy(e => e.N) is { } e && carte != "Overland") Aller(e.X, e.Y, e.Chemin, false); else if (carte == "Overland" && _atelier?.Lieu is { } p) Aller(p.X, p.Z, null, false); }
    private void AllerPoint(double[] n) { _vol = null; if (n.Length >= 3) Voler(new((float) n[0] / 100, (float) n[2] / 100 + 2, (float) n[1] / 100), _lacet, _tangage); else Aller((float) n[0] / 100, (float) n[1] / 100, null, false); }
    private void AllerA() { var v = ""; var mal = ""; var vise = true; Fenetrer("Aller à des coordonnées", () => { Etiquette("X, Y et Z du jeu, en centimètres (Z au choix)"); if (vise) { ImGui.SetKeyboardFocusHere(); vise = false; } ImGui.SetNextItemWidth(-1); var entree = ImGui.InputTextWithHint("##c", "358000, -462000, -41000", ref v, 80, ImGuiInputTextFlags.EnterReturnsTrue); PetitTexte(FormattableString.Invariant($"Tu es en {_oeil.X * 100:0}, {_oeil.Z * 100:0}, {_oeil.Y * 100:0}.")); if (mal != "") PetitTexte(mal, Alerte); if (Fort("Y aller") || entree) { var n = Regex.Matches(v, @"-?\d+(\.\d+)?").Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToArray(); if (n.Length < 2) mal = "Il faut au moins X et Y."; else { Fermer(); AllerPoint(n); } } ImGui.SameLine(); if (Bout("Annuler")) Fermer(); }, 420); }

    // ---------------------------------------------------------------- un lieu seul, des niveaux caches

    private string _isole = "";
    private void Isoler(string lieu) { var c = _chargeur!; var l = _rep!.Niveaux.Keys.Where(n => Repertoire.Lieu(n) == lieu && !Repertoire.EstSpecial(n) && _rep.Placer(n).Carte == c.Carte).ToHashSet(StringComparer.OrdinalIgnoreCase); if (l.Count == 0) return; (c.Isoles, _isole) = (l, Propre(lieu)); (_moteur.LointainCoupe, _moteur.ARanger) = (true, true); }
    private void ToutAfficher() { (_chargeur!.Isoles, _isole) = (null, ""); (_moteur.LointainCoupe, _moteur.ARanger) = (false, true); }

    private bool _limites; private readonly HashSet<string> _ouverts = []; private List<(string Chemin, int N)> _charges = []; private double _chargesA;
    private static readonly Dictionary<string, string> Roles = new() { ["exterieur"] = "extérieur", ["interieur"] = "intérieur", ["mobilier"] = "mobilier", ["technique"] = "technique", ["lumieres"] = "lumières", ["effets"] = "effets", ["sons"] = "sons", ["collisions"] = "collisions", ["saisons"] = "saison", ["decor"] = "décor" };
    private void ListeNiveaux()
    {
        var c = _chargeur!; var t = ImGui.GetTime(); if (t - _chargesA > 1) { _chargesA = t; _charges = c.Charges(); } void Basculer(IEnumerable<string> l, bool voir) { var s = new HashSet<string>(c.Masques, StringComparer.OrdinalIgnoreCase); foreach (var n in l) if (voir) s.Remove(n); else s.Add(n); c.Masques = s; }
        Titre3("Niveaux chargés (IMAP)"); PetitTexte("Coche ce que tu veux voir. Clique sur un nom pour sélectionner tout l'ensemble."); var a = _atelier!; var groupes = _charges.GroupBy(x => Repertoire.Lieu(x.Chemin)).OrderBy(g => Propre(g.Key), StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var g in groupes)
        {
            ImGui.PushID(g.Key); var l = g.ToList(); var vus = l.Count(x => !c.Masques.Contains(x.Chemin)); var voir = vus == l.Count; if (vus > 0 && !voir) { ImGui.PushStyleColor(ImGuiCol.CheckMark, Doux); voir = true; if (Coche2("##v", ref voir)) Basculer(l.Select(x => x.Chemin), true); ImGui.PopStyleColor(); } else if (Coche2("##v", ref voir)) Basculer(l.Select(x => x.Chemin), voir);
            ImGui.SameLine(0, E(2)); if (l.Count > 1) { if (ImGui.ArrowButton("##o", _ouverts.Contains(g.Key) ? ImGuiDir.Down : ImGuiDir.Right) && !_ouverts.Remove(g.Key)) _ouverts.Add(g.Key); } else ImGui.Dummy(new(ImGui.GetFrameHeight())); ImGui.SameLine(0, E(2));
            if (Ligne("l", Propre(g.Key), Nombre(l.Sum(x => x.N)), aide: "Sélectionner cet ensemble", large: ImGui.GetContentRegionAvail().X - E(48))) Essayer(() => a.ChoisirNiveaux(l.Select(x => x.Chemin))); ImGui.SameLine(); if (ImGui.SmallButton("Seul")) Isoler(g.Key); Info("Ne montrer que cet ensemble");
            if (l.Count > 1 && _ouverts.Contains(g.Key)) foreach (var (chemin, n) in l.OrderBy(x => Repertoire.NomCourt(x.Chemin))) { ImGui.PushID(chemin); ImGui.Dummy(new(E(18), 1)); ImGui.SameLine(); var v = !c.Masques.Contains(chemin); if (Coche2("##v", ref v)) Basculer([chemin], v); ImGui.SameLine(0, E(2)); if (Ligne("l", $"{Roles.GetValueOrDefault(Repertoire.Role(chemin), "décor")} : {Propre(Repertoire.NomCourt(chemin))}", Nombre(n), aide: Repertoire.NomCourt(chemin) + " : sélectionner ce niveau")) Essayer(() => a.ChoisirNiveaux([chemin])); ImGui.PopID(); }
            ImGui.PopID();
        }
    }
    /// <summary>Boites des niveaux proches, avec leur nom.</summary>
    private void DessinerLimites()
    {
        if (!_limites) return; var d = ImGui.GetBackgroundDrawList(); var vue = Cadrage(); d.PushClipRect(new(_zone.X, _zone.Y), new(_zone.X + _zone.Z, _zone.Y + _zone.W)); var t = ImGui.GetTime(); if (t - _chargesA > 1) { _chargesA = t; _charges = _chargeur!.Charges(); }
        foreach (var (chemin, _) in _charges.Take(300))
        {
            if (_chargeur!.Limites(chemin) is not { } b) continue; var h = (uint) chemin.GetHashCode(); var c = new Vector4((h & 255) / 400f + .36f, (h >> 8 & 255) / 400f + .36f, (h >> 16 & 255) / 400f + .36f, .8f); Vector3 P(int i) => new((i & 1) != 0 ? b.Haut.X : b.Bas.X, (i & 2) != 0 ? b.Haut.Y : b.Bas.Y, (i & 4) != 0 ? b.Haut.Z : b.Bas.Z);
            for (var i = 0; i < 8; i++) foreach (var k in new[] { 1, 2, 4 }) if ((i & k) == 0) _moteur.Ligne(P(i), P(i | k), c, 1.5f); var m = (b.Bas + b.Haut) / 2; if ((m - _oeil).Length() < 300 && Projeter(vue, m with { Y = b.Haut.Y }) is { } s) { var nom = Repertoire.NomCourt(chemin); var w = ImGui.CalcTextSize(nom); d.AddRectFilled(s - new Vector2(w.X / 2 + 4, w.Y), s + new Vector2(w.X / 2 + 4, 0), 0xb0121517, 3); d.AddText(s - new Vector2(w.X / 2, w.Y), ImGui.ColorConvertFloat4ToU32(c with { W = 1 }), nom); }
        }
        d.PopClipRect();
    }

    // ---------------------------------------------------------------- affichage

    private void OngletAffichage()
    {
        ImGui.BeginChild("##aff"); var c = _chargeur!; var m = _moteur; var change = false; var moitie = (ImGui.GetContentRegionAvail().X - E(6)) / 2; bool Case(string nom, ref bool v) { var x = Coche2(nom, ref v); change |= x; return x; }
        if (Bout("Solides + textures", new(moitie, 0))) Prendre(true, true, false); ImGui.SameLine(0, E(6)); if (Bout("Solides seuls", new(moitie, 0))) Prendre(true, false, false); if (Bout("Hitbox seules", new(moitie, 0))) Prendre(false, true, true); ImGui.SameLine(0, E(6)); if (Bout("Solides + hitbox", new(moitie, 0))) Prendre(true, m.Textures, true);
        Etiquette("Rendu des solides"); var rendu = m.ParNiveau ? 2 : m.Textures ? 0 : 1; ImGui.SetNextItemWidth(-1); if (ImGui.Combo("##rendu", ref rendu, "Textures du jeu\0Couleurs simples, sans texture\0Une couleur par niveau (IMAP)\0")) (m.ParNiveau, m.Textures, m.Solides, m.ARanger) = (rendu == 2, rendu != 1, true, true);
        var coin = ImGui.GetCursorPos(); ImGui.BeginGroup(); Etiquette("Textures"); ImGui.SetNextItemWidth(moitie); int[] tailles = [256, 512, 1024, 2048]; var k = Math.Max(0, Array.IndexOf(tailles, _p.Textures)); if (ImGui.Combo("##textures", ref k, "256 px\0" + "512 px\0" + "1024 px\0" + "2048 px\0")) { _p.Textures = tailles[k]; c.Retexturer(tailles[k]); } ImGui.EndGroup(); ImGui.SetCursorPos(coin + new Vector2(moitie + E(6), 0));
        ImGui.BeginGroup(); Etiquette("Lissage des bords"); ImGui.SetNextItemWidth(moitie); int[] liss = [1, 2, 4, 8]; k = Math.Max(0, Array.IndexOf(liss, m.Echantillons)); if (ImGui.Combo("##lissage", ref k, "Aucun\0" + "2 x\0" + "4 x, conseillé\0" + "8 x, lourd\0")) m.Echantillons = liss[k]; ImGui.EndGroup(); Info("8 x coûte cher à la carte graphique pour une différence presque invisible");
        Etiquette("Rayon détaillé"); ImGui.SetNextItemWidth(-1); var rayon = _p.Rayon; if (ImGui.SliderFloat("##rayon", ref rayon, 50, 1000, "%.0f m")) _p.Rayon = MathF.Round(rayon / 10) * 10; Info("Plus grand : plus de décor en détail autour de toi, et plus de travail pour la carte graphique.");
        Etiquette("Finesse au loin"); ImGui.SetNextItemWidth(-1); ImGui.SliderFloat("##finesse", ref m.Finesse, .4f, 2, "%.1f"); Info("Plus haut : les objets éloignés gardent plus de détail.\nPlus bas : plus d'images par seconde.");
        Groupe("Solides"); Case("Montrer les solides (YDR)", ref m.Solides); ImGui.Indent(E(18)); foreach (var (n, i) in Familles2) Case(n, ref m.Familles[i]); Case("Taches et marques au sol", ref m.Marques); ImGui.Unindent(E(18));
        Groupe("Calques"); Case("Carte complète au loin", ref m.LointainVisible); Case("Hitbox : tout ce qui bloque (YBN)", ref m.Hitbox);
        if (m.Hitbox) { void Legende(uint v, string t) { var q = ImGui.GetCursorScreenPos(); ImGui.GetWindowDrawList().AddRectFilled(q + new Vector2(E(26), E(4)), q + new Vector2(E(36), E(14)), v, E(2)); ImGui.Indent(E(42)); PetitTexte(t); ImGui.Unindent(E(42)); } Legende(0xff2985e0, "volume simple"); Legende(0xff2b45c2, "forme exacte"); Legende(0xffcf4abf, "mur invisible"); }
        Case("Limites des niveaux (IMAP)", ref _limites); Case("Fil de fer", ref m.FilDeFer);
        PanneauRegard(); PanneauReperes(); Groupe("Fluidité"); Case("Ne pas dessiner ce qui est caché", ref m.Occlusion); Info("Ce qui est derrière un mur n'est pas dessiné."); var synchro = _p.Synchro; if (Coche2("Suivre l'écran (synchro verticale)", ref synchro)) { _p.Synchro = synchro; Glfw.glfwSwapInterval(synchro ? 1 : 0); } Info("Coupée, la vue va aussi vite que ta carte graphique le peut.");
        if (Bout("Mesurer la vitesse", new(-1, 0))) CommencerMesure(); if (_resultat != "") { PetitTexte(_resultat, new Vector4(.89f, .91f, .92f, 1)); if (Bout("Copier le résultat", new(-1, 0))) { ImGui.SetClipboardText(_resultat); Dire("Copié."); } }
        ImGui.Spacing(); ImGui.Separator(); ImGui.Spacing(); ListeNiveaux(); if (change) { if (!m.Solides && !m.Hitbox) m.Solides = true; m.ARanger = true; } ImGui.EndChild();
    }
}
