using System.Numerics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ImGuiNET;

namespace HLExtracteur.Natif;

/// <summary>Onglets Objets et Vivants : tout ce qu'on peut ajouter a la carte, avec une image de chaque chose.</summary>
public sealed unsafe partial class Application
{
    private Vignettes? _vignettes;

    /// <summary>Grille d'images. Seules les lignes visibles se dessinent : une liste de dix mille modeles defile sans effort.</summary>
    private int Grille(string id, int n, Func<int, string> nom, Func<int, (nint Image, bool Vide)> image, Action<int> clic, Func<int, bool>? actif = null, Action<int>? deuxFois = null, Func<int, string>? aide = null, Action<int>? glisse = null)
    {
        var large = ImGui.GetContentRegionAvail().X; var col = Math.Max(1, (int) ((large + E(4)) / E(92))); var l = (large - E(4) * (col - 1)) / col; var h = l + E(32); var d = ImGui.GetWindowDrawList(); var survol = -1; int? choisi = null, double_ = null, tire = null;
        ImGui.PushID(id); ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(E(4), E(4)));
        Parcourir((n + col - 1) / col, h, r =>
        {
            for (var k = 0; k < col && r * col + k < n; k++)
            {
                var i = r * col + k; if (k > 0) ImGui.SameLine(); var p = ImGui.GetCursorScreenPos(); ImGui.PushID(i); if (ImGui.InvisibleButton("c", new(l, h))) choisi = i; var dessus = ImGui.IsItemHovered(); if (dessus) survol = i; if (dessus && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) double_ = i; if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, E(8))) tire = i; if (aide is not null) Info(aide(i)); ImGui.PopID();
                var ici = actif?.Invoke(i) == true; d.AddRectFilled(p, p + new Vector2(l, h), ici ? 0xff202f3au : dessus ? 0xff3a342eu : Leve, E(6)); if (ici) d.AddRect(p, p + new Vector2(l, h), VifU, E(6));
                var (t, vide) = image(i); if (t != 0) d.AddImage(t, p + new Vector2(E(2)), p + new Vector2(l - E(2), l - E(2))); else { var m = vide ? "—" : "…"; d.AddText(p + new Vector2((l - ImGui.CalcTextSize(m).X) / 2, l / 2 - E(8)), DouxU, m); }
                ImGui.PushFont(_panneaux.Petit); var y = p.Y + l; d.PushClipRect(p, p + new Vector2(l, h - E(2)), true); foreach (var ligne in Couper(nom(i), l - E(6))) { var w = ImGui.CalcTextSize(ligne).X; d.AddText(new(p.X + MathF.Max(E(3), (l - w) / 2), y), ici ? VifU : Encre, ligne); y += ImGui.GetTextLineHeight(); } d.PopClipRect(); ImGui.PopFont();
            }
        });
        ImGui.PopStyleVar(); ImGui.PopID();
        if (tire is { } a && glisse is not null) glisse(a); else if (double_ is { } b && deuxFois is not null) deuxFois(b); else if (choisi is { } c) clic(c);
        return survol;
    }
    private static IEnumerable<string> Couper(string t, float large)
    {
        if (ImGui.CalcTextSize(t).X <= large) { yield return t; yield break; }
        var k = t.Length; while (k > 1 && ImGui.CalcTextSize(t[..k]).X > large) k--; var e = t.LastIndexOf(' ', Math.Min(k, t.Length - 1)); if (e > k / 3) k = e; yield return t[..k]; t = t[k..].TrimStart(); k = t.Length; while (k > 1 && ImGui.CalcTextSize(t[..k]).X > large) k--; yield return t[..k];
    }

    // ---------------------------------------------------------------- objets

    private string _cherche = "", _chercheFaite = "?"; private double _chercheA; private List<string> _trouves = []; private int _totalModeles; private string _noteBiblio = ""; private string? _apercuChoisi; private static readonly string[] Sortes = ["Objets", "Animés", "Effets", "Kits", "Favoris", "À moi"];
    /// <summary>Cherche dans les fichiers du jeu, du plus court nom au plus long a pertinence egale. null : le releve n'est pas pret.</summary>
    private (List<string> L, int Total)? Trouver3(string texte, string prefixe, bool places)
    {
        var pose = places ? _service.Fichiers.Poses() : null; if (places && pose is null) return null; var mots = texte.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        List<string> tous; lock (_jeu!) tous = prefixe == "sons" ? _jeu.Sons() : _jeu.Fiches(prefixe); var l = tous.Where(c => mots.All(m => c.Contains(m, StringComparison.OrdinalIgnoreCase)) && (pose is null || pose(c))).OrderBy(Atelier.NomDe, StringComparer.OrdinalIgnoreCase).ToList(); if (prefixe == "MI_") l.InsertRange(0, _importes.Where(f => f.Image && mots.All(m => f.Titre.Contains(m, StringComparison.OrdinalIgnoreCase))).Select(f => f.Sous("M1"))); if (prefixe == "SM_" && mots.Length > 0 && !places) l.InsertRange(0, _importes.Select(f => f.Chemin).Where(c => mots.All(m => Atelier.NomDe(c).Contains(m, StringComparison.OrdinalIgnoreCase)))); return (l, l.Count);
    }
    private (List<string> L, int Total) Trouver(string texte, string prefixe, bool places) => Trouver3(texte, prefixe, places) ?? ([], 0);
    private string Joli(string c) => Perso.Est(c) ? Importe(c)?.Titre ?? Perso.Joli(Atelier.NomDe(c)) : Regex.Replace(Atelier.NomDe(c), "^(SM|SK|MI|VFX_NS)_", "", RegexOptions.IgnoreCase).Replace('_', ' ');

    private void OngletObjets()
    {
        if (_atelier is not { } a) return;
        if (_remplaces is { } r) { ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(.227f, .184f, .125f, 1)); ImGui.BeginChild("##r", new(0, 0), ImGuiChildFlags.AutoResizeY | ImGuiChildFlags.AlwaysUseWindowPadding); PetitTexte(r.Count > 1 ? $"Choisis ce qui remplace ces {Nombre(r.Count)} objets." : $"Choisis ce qui remplace « {a.Fiche(r[0])?.Nom ?? "cet objet"} »."); if (ImGui.SmallButton("Annuler")) _remplaces = null; ImGui.EndChild(); ImGui.PopStyleColor(); }
        if (_viserRecherche) { ImGui.SetKeyboardFocusHere(); _viserRecherche = false; }
        ImGui.SetNextItemWidth(-1); ImGui.InputTextWithHint("##cherche", _sorte switch { 0 => "Chercher un modèle, ex. barrel, door", 1 => "Chercher, ex. hippogriff", 2 => "Chercher un effet, ex. smoke", 3 => "Chercher un kit", Mes => "Chercher dans tes modèles", _ => "Chercher dans tes favoris" }, ref _cherche, 80);
        if (Segment("sortes", Sortes, ref _sorte, E(290))) _chercheFaite = "?"; if (_sorte == 0) { var q = _p.SeulementPoses; if (Coche2("Seulement ce que le jeu place", ref q)) { _p.SeulementPoses = q; _chercheFaite = "?"; } }
        var cle = $"{_sorte}|{_cherche}|{_p.SeulementPoses}"; var t = ImGui.GetTime();
        if (cle != _chercheFaite && t > _chercheA)
        {
            _chercheFaite = cle; _chercheA = t + .2; var (texte, sorte, poses) = (_cherche, _sorte, _p.SeulementPoses && _sorte == 0);
            if (sorte == 3) Faire(() => _service.Demander("kits")!.AsArray().Select(k => k!.GetValue<string>()).ToList(), l => { if (_chercheFaite == cle) (_trouves, _totalModeles, _noteBiblio) = ([.. l.Where(k => k.Contains(texte.Trim(), StringComparison.OrdinalIgnoreCase))], l.Count, ""); });
            else if (sorte == Mes) { var mots = texte.Split(' ', StringSplitOptions.RemoveEmptyEntries); _trouves = [.. _importes.Select(f => f.Chemin).Where(c => mots.All(m => c.Contains(m, StringComparison.OrdinalIgnoreCase)))]; (_totalModeles, _noteBiblio) = (_trouves.Count, ""); }
            else if (sorte == 4) { var mots = texte.Split(' ', StringSplitOptions.RemoveEmptyEntries); _trouves = [.. _p.Favoris.Where(c => mots.All(m => c.Contains(m, StringComparison.OrdinalIgnoreCase)))]; (_totalModeles, _noteBiblio) = (_trouves.Count, ""); }
            else Faire(() => Trouver3(texte, sorte switch { 1 => "SK_", 2 => "VFX_NS_", _ => "SM_" }, poses), x => { if (_chercheFaite != cle) return; if (x is { } y) (_trouves, _totalModeles, _noteBiblio) = (y.L, y.Total, ""); else { _noteBiblio = "Relevé de ce que le jeu place, quelques secondes la première fois…"; _chercheFaite = "?"; _chercheA = ImGui.GetTime() + .6; } });
        }
        if (_sorte == Mes) { if (Bout("Importer un modèle ou une image…", new(-1, 0))) Essayer(ImporterModele); if (_importes.Count == 0) PetitTexte("Un .glb fait dans Blender (Fichier > Exporter > glTF 2.0), ou une image PNG ou JPG. Choisis le fichier ici, ou glisse-le dans la vue."); else PetitTexte($"{string.Join(" et ", new[] { (N: _importes.Count(f => !f.Image), T: "modèle"), (N: _importes.Count(f => f.Image), T: "image") }.Where(x => x.N > 0).Select(x => Pluriel(x.N, x.T)))} à toi. Double-clic, ou glisse dans la vue."); }
        else PetitTexte(_noteBiblio != "" ? _noteBiblio : _sorte == 3 ? _trouves.Count > 0 ? $"{Pluriel(_trouves.Count, "kit")}. Clique pour en poser un devant toi." : "Aucun kit pour le moment. Sélectionne plusieurs objets, puis menu Édition, « Enregistrer comme kit »." : _sorte == 4 && _p.Favoris.Count == 0 ? "Aucun favori. L'étoile sous l'aperçu d'un modèle le range ici." : $"{Pluriel(_totalModeles, _sorte == 2 ? "effet" : "modèle")}. Double-clic, ou glisse dans la vue.");
        var notes = _sorte == Mes && _apercuChoisi is { } choisi && Importe(choisi) is { } mien ? Perso.Notes(mien) : []; var bas = _apercuChoisi is not null && _sorte != 3 && (_sorte != Mes || Importe(_apercuChoisi) is not null) ? _sorte == 2 ? E(92) : E(252) + notes.Sum(n => ImGui.CalcTextSize(n, false, E(284)).Y + E(8)) : 0; ImGui.BeginChild("##objets", new(0, MathF.Max(E(80), ImGui.GetContentRegionAvail().Y - bas))); var l2 = _trouves;
        if (_sorte == 2) { ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(E(4), E(1))); Parcourir(l2.Count, E(26), i => { var c = l2[i]; if (Ligne(c, Joli(c), c.Split('/')[^2], _apercuChoisi == c, aide: c)) _apercuChoisi = c; if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) PlacerChoisi(); }); ImGui.PopStyleVar(); }
        else if (_sorte == 3)
        {
            var oter = -1; var s = Grille("kits", l2.Count, i => l2[i], i => (_vignettes!.Image1("k|" + l2[i] + "|" + _kitsVersion, () => MontrerKit(l2[i]), out var v), v), i => PoserKit(l2[i]), aide: i => $"{l2[i]}\nClic droit : le retirer de la liste");
            if (s >= 0 && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) oter = s; if (oter >= 0) { var nom = l2[oter]; Confirmer("Retirer le kit", $"Retirer le kit « {nom} » de la liste ? Ce que tu as déjà posé reste sur tes cartes.", "Retirer", () => Faire(() => _service.Demander("kit-retirer", new JsonObject { ["nom"] = nom }), _ => _chercheFaite = "?")); }
        }
        else Grille("modeles", l2.Count, i => Joli(l2[i]), i => (_vignettes!.DeModele(l2[i], out var v), v), i => _apercuChoisi = l2[i], i => _apercuChoisi == l2[i], i => { _apercuChoisi = l2[i]; PlacerChoisi(); }, i => l2[i][..Math.Max(0, l2[i].LastIndexOf('.'))], i => { _apercuChoisi = l2[i]; if (_remplaces is null && a.Fantome?.Modele != l2[i]) Essayer(() => a.Presenter(l2[i])); });
        ImGui.EndChild(); if (bas > 0) Apercu(a, _apercuChoisi!);
    }

    /// <summary>Le modele choisi : on le voit tourner, avec sa taille, avant de le placer.</summary>
    private void Apercu(Atelier a, string c)
    {
        ImGui.Separator(); Titre3(Joli(c)); Info(c);
        if (_sorte != 2)
        {
            var (l, h) = (E(290), E(138)); var p = ImGui.GetCursorScreenPos(); ImGui.InvisibleButton("##tourne", new(l, h)); var glisse = ImGui.IsItemActive() ? ImGui.GetIO().MouseDelta : Vector2.Zero; var molette = ImGui.IsItemHovered() ? ImGui.GetIO().MouseWheel : 0; var t = _vignettes!.Tourner(c, "", (int) l, (int) h, glisse, molette); var d = ImGui.GetWindowDrawList(); d.AddRectFilled(p, p + new Vector2(l, h), 0xff35302a, E(6)); if (t != 0) d.AddImage(t, p, p + new Vector2(l, h)); ImGui.PushFont(_panneaux.Petit); d.AddText(p + new Vector2(E(8), h - E(20)), 0xffd0c8c0, _vignettes.Infos); ImGui.PopFont();
        }
        if (Fort(_remplaces is not null && _sorte != 2 ? "Remplacer par celui-ci" : "Placer")) PlacerChoisi(); ImGui.SameLine();
        var amoi = Perso.Est(c); if (_sorte != 2) { var on = _p.Favoris.Contains(c); if (BIcone("etoile", on ? "Retirer des favoris" : "Ajouter aux favoris", on, cote: 28)) { if (!_p.Favoris.Remove(c)) _p.Favoris.Insert(0, c); if (_sorte == 4) _chercheFaite = "?"; } if (!amoi && BIcone("globe", "Où le jeu le place", cote: 28)) OuTrouver(c); if (!amoi && BIcone("fichier", "Voir le fichier du jeu", cote: 28)) OuvrirFichiers(c); }
        if (amoi) { ActionsImporte(c); ImGui.NewLine(); foreach (var n in Importe(c) is { } f ? Perso.Notes(f) : []) PetitTexte(n); } else if (BIcone("copie", "Copier son chemin", cote: 28)) Copier(c);
    }
    private void PlacerChoisi() { if (_apercuChoisi is not { } c || _atelier is not { } a) return; if (_sorte == 2) CreerVif("effet", new Modele3(c, "")); else if (_remplaces is not null) RemplacerPar(c); else Essayer(() => a.Presenter(c)); }

    // ---------------------------------------------------------------- remplacer, kits, ou est-ce

    private List<string>? _remplaces;
    private void DebuterRemplacement() { _remplaces = [.. _atelier!.Choix]; Ouvrir(0, _sorte is 2 or 3 ? 0 : -1); }
    private void RemplacerPar(string c) { var ids = _remplaces!; _remplaces = null; Faire(() => _chargeur!.BoiteDe(c) ?? throw new Probleme("Ce modèle n'a rien à afficher."), b => { var n = _atelier!.RemplacerPar(ids, c, b); Dire($"{Pluriel(n, "objet")} remplacé{(n > 1 ? "s" : "")}. Ctrl+Z pour revenir."); }); }

    private int _kitsVersion;
    private List<Element> LireKit(string nom) => [.. _service.Demander("kit", null, ("nom", nom)).O2().L("objets").Select(o => { o["id"] = "k"; o["cle"] = null; o["n"] = ""; return Element.Lire(o); }).Where(e => e is not null).Select(e => e!)];
    private IReadOnlyList<Montre> MontrerKit(string nom) => [.. LireKit(nom).SelectMany(e => e.Morceaux()).Take(400).Select(m => new Montre(m.Modele, m.Habits, m.T))];
    private void PoserKit(string nom) { var ou = Devant(); Faire(() => LireKit(nom), l => { _atelier!.Ajouter([.. l.Select(e => { var x = e.Copie(); (Geste.De(Vector3.Zero) with { Deplace = ou }).Sur(x, e); return x; })]); Dire($"Kit « {nom} » posé."); }); }
    private void EnregistrerKit()
    {
        var a = _atelier!; var ids = a.Choix.ToList(); if (ids.Count > 5000) throw new Probleme("Un kit contient 5000 objets au plus."); var b = a.Boite(ids) ?? throw new Probleme("Rien à enregistrer."); var pied = new Vector3((b.Bas.X + b.Haut.X) / 2, b.Bas.Y, (b.Bas.Z + b.Haut.Z) / 2); var objets = a.PourKit(ids, pied); var sur = false;
        Nommer("Enregistrer comme kit", "", "Enregistrer", nom =>
        {
            nom = nom.Trim(); if (!Regex.IsMatch(nom, @"^[\p{L}\p{N}][\p{L}\p{N} _\-]{0,39}$")) throw new Probleme("Lettres, chiffres, espaces, - et _.");
            var deja = _service.Demander("kits")!.AsArray().Any(k => k!.GetValue<string>().Equals(nom, StringComparison.OrdinalIgnoreCase)); if (deja && !sur) { sur = true; throw new Probleme($"Le kit « {nom} » existe déjà. Valide encore pour le remplacer, ou change le nom."); }
            _service.Demander("kit", new JsonObject { ["format"] = 1, ["nom"] = nom, ["objets"] = objets.DeepClone(), ["remplacer"] = sur }); _kitsVersion++; _chercheFaite = "?"; Dire($"Kit « {nom} » enregistré.");
        }, $"{Pluriel(objets.Count, "élément")}. Tu le retrouveras dans l'onglet Objets, « Kits », pour toutes tes cartes.");
    }

    /// <summary>Liste les endroits du jeu ou un modele est pose.</summary>
    private void OuTrouver(string c)
    {
        if (Perso.Est(c)) throw new Probleme("C'est un modèle à toi : le jeu ne le place nulle part.");
        JsonObject? r = null; var encours = false; var quand = 0.0;
        Fenetrer($"Où est {Joli(c)} ?", () =>
        {
            if (r is null && !encours && ImGui.GetTime() > quand) { encours = true; Faire(() => _service.Demander("ou", null, ("c", c)).O2(), x => { encours = false; quand = ImGui.GetTime() + .5; if (x.B("pret")) r = x; }, m => { Fermer(); Mal(m); }); }
            if (r is null) { PetitTexte("Relevé de tous les niveaux, quelques secondes la première fois…"); if (Bout("Fermer")) Fermer(); return; }
            var l = r.L("lieux").ToList(); PetitTexte(r.D("total") > 0 ? $"{Nombre((long) r.D("total"))} exemplaires dans {Pluriel(l.Count, "niveau").Replace("niveaus", "niveaux")}. Clique pour y aller." : "Le jeu ne le pose dans aucun niveau : il sert peut-être ailleurs, ou n'est pas utilisé.");
            ImGui.BeginChild("##ou", new(0, MathF.Min(E(420), E(28) * l.Count + E(8)))); foreach (var x in l) if (Ligne(x.S("niveau") + x.S("cle"), Propre(x.S("lieu")) + (x.S("carte") == "Overland" ? "" : ", " + Propre(x.S("carte"))), $"{Nombre((long) x.D("n"))} fois", aide: x.S("niveau"))) { Fermer(); _chargeur!.Carte = x.S("carte", "Overland"); var p = new Vector3((float) x.D("x") / 100, (float) x.D("z") / 100, (float) x.D("y") / 100); Voler(p + new Vector3(-4, 3, -4), MathF.Atan2(-4, -4), -.48f); _atelier!.Viser(x.S("cle"), x.S("chemin")); } ImGui.EndChild(); if (Bout("Fermer")) Fermer();
        }, 480);
    }

    // ---------------------------------------------------------------- vivants

    private string _genreVif = "personnage", _chercheVif = "", _vifFaite = "?"; private double _vifA; private List<string> _vifs = []; private int _totalVifs; private Element? _changer;
    private void OuvrirVivants(string genre) { Ouvrir(2); if (_genreVif != genre) (_genreVif, _chercheVif, _changer, _vifFaite) = (genre, "", null, "?"); }
    private void DebuterChangement(Element e) { OuvrirVivants(e.Vif.S("genre")); (_chercheVif, _changer) = ("", e); }
    private void CreerVif(string genre, Modele3 r)
    {
        if (_changer is { } e) { _changer = null; var id = e.Id; Faire(() => _atelier!.Fiche(id) is { } f ? _atelier.Changer(f, r) : null, x => { if (x is not null) _atelier!.Remplacer(x); }); return; }
        var (ou, oeil) = (Devant(), _oeil); Faire(() => _atelier!.Creer(genre, r, ou, oeil), x => _atelier!.Ajouter([x]));
    }
    private void OngletVivants()
    {
        if (_atelier is not { } a) return;
        if (_changer is { } e) { PetitTexte($"Choisis ce que devient « {e.Nom} ».", Vif); if (ImGui.SmallButton("Annuler")) _changer = null; }
        if (Liste("genrevif", [.. Catalogue.Genres.Where(g => g.Value.Nom != "").Select(g => (g.Key, g.Value.Nom))], _genreVif, out var genre)) (_genreVif, _chercheVif, _changer, _vifFaite) = (genre, "", null, "?");
        if (_viserRecherche) { ImGui.SetKeyboardFocusHere(); _viserRecherche = false; } ImGui.SetNextItemWidth(-1); ImGui.InputTextWithHint("##qvif", "Chercher un nom", ref _chercheVif, 60); var mots = _chercheVif.Split(' ', StringSplitOptions.RemoveEmptyEntries); bool Va(Modele3 r) => mots.All(m => r.Nom.Contains(m, StringComparison.OrdinalIgnoreCase) || r.Id.Contains(m, StringComparison.OrdinalIgnoreCase));
        if (Bout(a.EnMarche ? "Arrêter la marche" : "Faire marcher tout le monde", new(-1, 0))) Essayer(a.AnimerTous);
        if (_genreVif is "son" or "effet")
        {
            var cle = _genreVif + "|" + _chercheVif; if (cle != _vifFaite && ImGui.GetTime() > _vifA) { _vifFaite = cle; _vifA = ImGui.GetTime() + .2; var (t, g) = (_chercheVif, _genreVif); Faire(() => Trouver(t, g == "son" ? "sons" : "VFX_NS_", false), x => { if (_vifFaite == cle) (_vifs, _totalVifs) = x; }); }
            PetitTexte($"{Pluriel(_totalVifs, _genreVif)}. {(_genreVif == "son" ? "Les noms sont ceux du jeu : on ne peut pas encore les écouter ici." : "Le jeu les anime ; ici, un repère montre où ils sont.")}");
            ImGui.BeginChild("##sons"); var l = _vifs; ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(E(4), E(1))); Parcourir(l.Count, E(26), i => { var c = l[i]; if (Ligne(c, Catalogue.Lisible(Atelier.NomDe(c)), c.Split('/') is { Length: > 1 } q ? q[^2] : "", aide: c)) CreerVif(_genreVif, new Modele3(c, "")); }); ImGui.PopStyleVar(); ImGui.EndChild(); return;
        }
        if (_genreVif is "lumiere" or "autre")
        {
            PetitTexte(_genreVif == "autre" ? "Clique pour en poser un devant toi." : "Clique pour en poser une devant toi. Elle éclaire tout de suite dans la vue."); ImGui.BeginChild("##lueurs");
            foreach (var r in Catalogue.Listes[_genreVif][0].L.Where(Va)) { var c = r.Couleur == "" ? 0xffa8a198 : ImGui.ColorConvertFloat4ToU32(new(Hexa(r.Couleur), 1)); if (Ligne(r.Id, r.Nom, r.Dit != "" ? "" : $"{r.Force} cd, {r.Portee / 100} m", point: c)) CreerVif(_genreVif, r); if (r.Dit != "") { ImGui.Indent(E(23)); PetitTexte(r.Dit); ImGui.Unindent(E(23)); } } ImGui.EndChild(); return;
        }
        var groupes = Catalogue.Listes[_genreVif].Select(g => (g.Titre, L: g.L.Where(Va).ToList())).Where(g => g.L.Count > 0).ToList(); PetitTexte($"{Nombre(groupes.Sum(g => g.L.Count))} au choix. Clique pour en placer un devant toi."); ImGui.BeginChild("##gens");
        foreach (var (titre, l) in groupes) { ImGui.PushFont(_panneaux.Gras); var ouvert = ImGui.CollapsingHeader($"{titre} ({l.Count})###{titre}", ImGuiTreeNodeFlags.DefaultOpen); ImGui.PopFont(); if (ouvert) Grille(titre, l.Count, i => l[i].Nom, i => ImageVif(l[i]), i => CreerVif(_genreVif, l[i]), aide: i => l[i].Id); }
        ImGui.EndChild();
    }
    private (nint, bool) ImageVif(Modele3 r)
    {
        var forme = Catalogue.Genres[_genreVif].Modele; var buste = _genreVif == "personnage" || Regex.IsMatch(r.Id, "^Boss|Rookwood");
        var t = _vignettes!.Image1("v|" + r.Id, () =>
        {
            if (r.Modele != "") return [new Montre(r.Modele)]; double[] T(float[]? p) => [p?[0] ?? 0, p?[1] ?? 0, p?[2] ?? 0, 0, 0, 0, 1, 1, 1, 1];
            if (r.Corps != "") { var f = _atelier!.Figurer!(r.Id, r.Corps, r.Tenue); if (f.Modeles.Count > 0) return [.. f.Modeles.Select((m, i) => new Montre(m, "", T(f.Tete is not null && i == f.Modeles.Count - 1 ? f.Tete : null)))]; }
            return [new Montre(forme, "", [0, 0, 0, .. Angles.Vers(0, 90, 0), 1, 1, 1])];
        }, out var vide, buste);
        if (!vide) return (t, false); return (_vignettes.Image1("s|" + forme, () => [new Montre(forme, "", [0, 0, 0, .. Angles.Vers(0, 90, 0), 1, 1, 1])], out var v), v);
    }
}
internal static class Json2 { public static JsonObject O2(this JsonNode? n) => n as JsonObject ?? []; }
