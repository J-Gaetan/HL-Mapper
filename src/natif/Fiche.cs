using System.Numerics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ImGuiNET;

namespace HLExtracteur.Natif;

/// <summary>Panneau de droite : la liste de ce qui change sur la carte, et les proprietes de ce qui est choisi.</summary>
public sealed unsafe partial class Application
{
    // ---------------------------------------------------------------- ma carte

    private string _filtre = ""; private int _listeVue; private bool _listeVoulue; private (int Version, string Filtre, int Vue) _listeDe = (-1, "", 0); private List<Element> _listeFaite = []; private readonly int[] _comptes = new int[3];
    private static readonly uint[] PointsListe = [0xff8fb956, 0xff459add, 0xffc493b0];
    private void MaCarte()
    {
        if (_atelier is not { } a) return;
        Titre3("Ma carte"); if (_listeFaite.Count > 2000) { ImGui.SameLine(); PetitTexte("   les 2000 derniers"); }
        if (_listeDe != (a.Version, _filtre, _listeVue))
        {
            var par = new List<Element>[] { [], [], [] }; foreach (var e in a.Modifs) if (e.Cle is not null || !e.Masque) par[e.Masque ? 2 : e.Cle is not null ? 1 : 0].Add(e); // un ajout masque n'existe que dans un autre etat
            for (var i = 0; i < 3; i++) { par[i].Reverse(); _comptes[i] = par[i].Count; }
            if (par[_listeVue].Count == 0 && !_listeVoulue && Array.FindIndex(par, l => l.Count > 0) is >= 0 and var k) _listeVue = k;
            _listeFaite = _filtre == "" ? par[_listeVue] : [.. par[_listeVue].Where(e => e.Nom.Contains(_filtre, StringComparison.OrdinalIgnoreCase))]; _listeDe = (a.Version, _filtre, _listeVue);
        }
        if (Segment("liste", [$"Placés ({_comptes[0]})", $"Modifiés ({_comptes[1]})", $"Masqués ({_comptes[2]})"], ref _listeVue, E(286))) _listeVoulue = true;
        ImGui.SetNextItemWidth(-1); ImGui.InputTextWithHint("##filtre", "Filtrer par nom", ref _filtre, 60);
        ImGui.BeginChild("##modifs"); var l = _listeFaite;
        if (l.Count == 0) PetitTexte(_filtre != "" ? "Aucun nom ne correspond." : _listeVue switch { 0 => "Rien de placé. Choisis un modèle à gauche, puis « Placer ».", 1 => "Aucun objet du jeu n'a été déplacé ou retouché.", _ => "Aucun objet du jeu n'est masqué." });
        Element? clic = null; ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(E(4), E(1)));
        Parcourir(Math.Min(2000, l.Count), E(26), i => { var e = l[i]; if (Ligne(e.Id, e.Nom, e.Couche != "Base" ? e.Couche : "", a.EstChoisi(e.Id), PointsListe[_listeVue], aide: e.Masque ? "Cliquer pour le réafficher" : "Cliquer pour y aller, Maj + clic pour en prendre plusieurs")) clic = e; });
        ImGui.PopStyleVar(); ImGui.EndChild();
        if (clic is null) return; var x = clic; var io = ImGui.GetIO();
        if (x.Masque) { Essayer(() => a.Restaurer([x.Id])); Dire($"{x.Nom} est de nouveau visible"); } else if (io.KeyShift || io.KeyCtrl) a.Choisir(a.EstChoisi(x.Id) ? a.Choix.Where(id => id != x.Id).ToList() : [.. a.Choix, x.Id]); else { a.Choisir([x.Id]); Centrer(a); }
    }
    /// <summary>Ne dessine que les lignes visibles d'une longue liste.</summary>
    private static void Parcourir(int n, float haut, Action<int> f)
    {
        var c = new ImGuiListClipperPtr(ImGuiNative.ImGuiListClipper_ImGuiListClipper()); c.Begin(n, haut + ImGui.GetStyle().ItemSpacing.Y);
        while (c.Step()) for (var i = c.DisplayStart; i < c.DisplayEnd; i++) f(i); c.End(); ImGuiNative.ImGuiListClipper_destroy(c.NativePtr);
    }

    private void AllerAMaCarte(Atelier a)
    {
        var l = a.Modifs.Where(e => !e.Masque || e.Cle is not null).Select(e => Chargeur.Instancier(e.T).P).ToList(); if (l.Count == 0) return;
        // La ou il y en a le plus : une carte peut avoir des morceaux eloignes.
        var g = l.GroupBy(v => ((int) MathF.Floor(v.X / 60), (int) MathF.Floor(v.Z / 60))).MaxBy(x => x.Count())!; var p = g.Aggregate(Vector3.Zero, (s, v) => s + v) / g.Count(); Voler(p + new Vector3(-14, 10, -14), MathF.Atan2(-14, -14), -.46f);
    }

    // ---------------------------------------------------------------- proprietes

    private double? Axe(string nom, double v, uint couleur, string format, float large)
    {
        var p = ImGui.GetCursorScreenPos(); ImGui.GetWindowDrawList().AddRectFilled(p, p + new Vector2(E(4), ImGui.GetFrameHeight()), couleur, E(3), ImDrawFlags.RoundCornersLeft); ImGui.SetCursorPosX(ImGui.GetCursorPosX() + E(4));
        ImGui.SetNextItemWidth(large - E(4)); var x = Math.Abs(v) < 5e-4 ? 0 : v; ImGui.InputDouble("##" + nom, ref x, 0, 0, format); var fini = ImGui.IsItemDeactivatedAfterEdit(); Info(nom); ImGui.SameLine(0, E(6)); return fini && double.IsFinite(x) ? x : null;
    }
    private (int I, double V)? Trois(string titre, string[] noms, double[] v, uint[] c, string format) { Etiquette(titre); (int, double)? r = null; var large = (ImGui.GetContentRegionAvail().X - E(12)) / 3; ImGui.PushID(titre); for (var i = 0; i < 3; i++) if (Axe(noms[i], v[i], c[i], format, large) is { } x) r = (i, x); ImGui.NewLine(); ImGui.PopID(); return r; }
    private static readonly uint[] Xyz = [0xff4c57e5, 0xff5cb262, 0xffee9352], Pyr = [0xff5cb262, 0xffee9352, 0xff4c57e5];

    private string _nomFiche = "", _nomDe = ""; private List<string>? _aides; private int _aidesDe = -1;
    private void Proprietes()
    {
        if (_atelier is not { } a) return;
        if (_repereChoisi is not null) { FicheRepere(a); return; }
        if (a.Choix.Count == 0) { Titre3("Propriétés"); PetitTexte("Rien de sélectionné. Clique sur un objet, ou trace un cadre avec le clic gauche. Le menu en haut à gauche de la vue choisit ce qu'un clic prend : un objet, un bâtiment, un niveau entier."); return; }
        var seul = a.Choix.Count == 1 ? a.Fiche(a.Choix[0]) : null; if (a.Choix.Count == 1 && seul is null) return;
        var fiches = a.Choix.Count <= 1500 ? a.Choix.Select(a.Fiche).Where(f => f is not null).Select(f => f!).ToList() : []; var mobiles = a.Choix.Count > 1500 || fiches.All(f => f.Mobile); var vifs = fiches.Any(f => f.Vivant); var modifies = a.Modifs.Where(e => e.Cle is not null && a.EstChoisi(e.Id)).Select(e => e.Id).ToList();
        Titre3(seul is not null ? seul.Nom : $"{Nombre(a.Choix.Count)} objets sélectionnés"); ImGui.Spacing();
        if (BIcone("cible", "Centrer la vue dessus (F)", cote: 30)) Centrer(a);
        if (mobiles) { if (BIcone("double", "Dupliquer (Ctrl+D)", cote: 30)) { a.Dupliquer(Vector3.UnitX); return; } if (BIcone("sol", "Poser au sol (G)", cote: 30)) { AuSol(a); return; } }
        if (BIcone("corbeille", fiches.Count > 0 && fiches.All(f => f.Cle is null) ? "Supprimer (Suppr)" : "Masquer (Suppr)", cote: 30)) { Supprimer(a); return; }
        if (modifies.Count > 0 && BIcone("origine", "Remettre d'origine", cote: 30)) { a.Restaurer(modifies); return; }
        if (mobiles && !vifs && BIcone("echange", "Remplacer par un autre modèle, posé au même endroit", cote: 30)) DebuterRemplacement();
        ImGui.NewLine();
        if (a.Courant is { } c && !a.EnLecture)
        {
            var ici = a.Choix.Take(300).Where(id => a.Suivre(id)?.L is not null).ToList();
            if (ici.Count == 0) PetitTexte($"Ne bouge pas pendant « {c.Scene.Nom} »."); else { if (Bout("Retirer de la ligne de temps")) { a.RetirerDeLaLigne(ici); return; } Info("Enlève ses points : l'objet reste en place du début à la fin"); }
        }
        if (seul is null) { PrendreLarge(a, fiches, mobiles); return; }

        var e = seul; var genre = e.Vif.S("genre"); var vu = e.Vivant ? OngletsFiche("vif", ["Réglages", "Place"], ref _ongletVif, [false, false]) + 3 : OngletsFiche("objet", ["Place", "Matières", "Jeu"], ref _ongletFiche, [false, Rhabille(e), e.Plus is not null || e.Porte is not null || e.Verrou is not null]);
        if (vu == 1) { FicheMatieres(a, e); return; }
        if (vu == 2) { FicheJeu(a, e); return; }
        if (vu == 3) { if (e.Mobile) FicheVive(a, e); return; }
        if (e.Mobile)
        {
            var i = Chargeur.Instancier(e.T); var q = Angles.De(e.T);
            if (Trois("Position du jeu (cm)", ["X", "Y", "Z (hauteur)"], [e.T[0], e.T[1], e.T[2]], Xyz, "%.1f") is { } v) { var d = (float) ((v.V - e.T[v.I]) / 100); a.Appliquer(Geste.De(i.P) with { Deplace = v.I == 0 ? new(d, 0, 0) : v.I == 1 ? new(0, 0, d) : new(0, d, 0) }); return; }
            if (Trois("Rotation (degrés)", ["Pitch", "Yaw", "Roll"], [q.Pitch, q.Yaw, q.Roll], Pyr, "%.2f") is { } r)
            { var n = Angles.Vers(r.I == 0 ? r.V : q.Pitch, r.I == 1 ? r.V : q.Yaw, r.I == 2 ? r.V : q.Roll); var neuf = new Quaternion((float) n[0], (float) n[2], (float) n[1], (float) -n[3]); a.Appliquer(Geste.De(i.P) with { Tourne = Quaternion.Normalize(neuf * Quaternion.Conjugate(i.Q)) }); return; }
            if (genre is not ("lumiere" or "son" or "texte" or "point") && Trois(genre is "zone" or "mur" ? "Dimensions (m)" : "Taille", ["X", "Y", "Z"], [e.T[7], e.T[8], e.T[9]], Xyz, "%.3f") is { } k && Math.Abs(k.V) is >= .001 and <= 1000 && e.T[7 + k.I] != 0)
            { var f = (float) (k.V / e.T[7 + k.I]); a.Appliquer(Geste.De(i.P) with { Agrandi = k.I == 0 ? new(f, 1, 1) : k.I == 1 ? new(1, 1, f) : new(1, f, 1), Axes = i.Q }); return; }
            if (!e.Vivant) { if (Dimensions(a, e, i)) return; var bloque = e.Collision; if (Coche2("Solide (bloque les joueurs)", ref bloque)) a.Editer(e.Id, x => x.Collision = bloque); Info("Décoché, les joueurs passent au travers"); }
            if (a.Modifs.Any(x => x.Id == e.Id)) { Etiquette("Couche"); var couche = e.Couche; if (Champ("couche", ref couche, 40)) a.Editer(e.Id, x => x.Couche = couche.Trim() is { Length: > 0 } z ? z : "Base"); }
        }
        PrendreLarge(a, fiches, mobiles);
        var principal = e.Vivant ? "" : e.Modele != "" ? e.Modele : e.Pieces?.FirstOrDefault()?.Modele ?? "";
        if (principal != "") { if (Bout("Où ailleurs ?")) OuTrouver(principal); Info("Tous les endroits du monde où ce modèle est posé"); ImGui.SameLine(); if (Bout("Fichier")) OuvrirFichiers(principal); Info("Ouvrir dans l'explorateur"); ImGui.SameLine(); }
        if (Bout("Copier la position")) Copier(FormattableString.Invariant($"{e.T[0]:0.0}, {e.T[1]:0.0}, {e.T[2]:0.0}"));
        if (e.Vivant) return;
        void Fait(string t, string v) { if (v == "") return; Etiquette(t); PetitTexte(v, new Vector4(.78f, .81f, .83f, 1)); }
        Fait("Modèle", e.Modele != "" ? e.Modele : string.Join(", ", e.Pieces?.Select(p => Atelier.NomDe(p.Modele)).Take(12) ?? [])); Fait("Niveau (IMAP)", e.N == "" ? "" : Repertoire.NomCourt(e.N)); Fait("Type", e.Classe); Fait("Identifiant", e.Cle ?? "");
    }

    private int _ongletFiche, _ongletVif;
    /// <summary>Les onglets d'un objet, dessines comme ceux de gauche. Un point dit ou tu as deja regle quelque chose.</summary>
    private int OngletsFiche(string id, string[] noms, ref int ici, bool[] regles)
    {
        ImGui.PushID(id); ImGui.Spacing(); var d = ImGui.GetWindowDrawList(); var p = ImGui.GetCursorScreenPos(); var total = ImGui.GetContentRegionAvail().X; var large = total / noms.Length; var h = E(30);
        for (var i = 0; i < noms.Length; i++)
        {
            var q = p + new Vector2(large * i, 0); ImGui.SetCursorScreenPos(q); if (ImGui.InvisibleButton(noms[i], new(large, h)) || Voulu(noms[i])) ici = i; var t = ImGui.CalcTextSize(noms[i]); var x = q + new Vector2((large - t.X) / 2, (h - t.Y) / 2);
            d.AddText(x, i == ici || ImGui.IsItemHovered() ? Encre : DouxU, noms[i]); if (regles[i]) d.AddCircleFilled(x + new Vector2(t.X + E(8), t.Y / 2 + 1), E(2.5f), VifU); if (i == ici) d.AddRectFilled(q + new Vector2(0, h - E(2)), q + new Vector2(large, h), VifU);
        }
        d.AddLine(p + new Vector2(-E(12), h), p + new Vector2(total + E(12), h), Trait); ImGui.SetCursorScreenPos(p + new Vector2(0, h + E(8))); ImGui.PopID(); return ici;
    }
    private static bool Rhabille(Element e) => e.Modele != "" ? e.Habits != (e.Habits0 ?? (e.Cle is null ? "" : e.Habits)) : e.Pieces?.Any(p => p.Habits0 is { } o && o != p.Habits) == true;

    private void FicheJeu(Atelier a, Element e)
    {
        if (!e.Mobile) { PetitTexte("Ce morceau de décor ne se règle pas : il reste comme dans le jeu."); return; }
        var porte = Atelier.RessembleAUnePorte(e); if (porte) FichePorte(a, e);
        if (Atelier.ASaPlace(e)) { if (porte) ImGui.Spacing(); PetitTexte("Cet objet est à sa place d'origine : il se comporte comme dans le jeu. Déplace-le, tourne-le ou duplique-le, et tu pourras lui donner une invite, un effet, un son, ou en faire une porte."); return; }
        EnPlus(a, e);
    }

    // ---------------------------------------------------------------- dimensions

    private string _mesureDe = ""; private Vector3? _mesure3;
    private static string M(double v) => v >= 100 ? $"{v:0} m" : v >= 1 ? FormattableString.Invariant($"{v:0.00} m").Replace('.', ',') : $"{v * 100:0.#} cm".Replace('.', ',');
    /// <summary>Largeur, profondeur et hauteur en metres. Elles se tapent aussi : plus simple que de chercher la bonne echelle. Rend vrai si l'objet vient de changer.</summary>
    private bool Dimensions(Atelier a, Element e, Instance i)
    {
        if (e.Modele == "")
        {
            if (a.Boite([e.Id], true) is not { } b) return false; var t = b.Haut - b.Bas; Etiquette("Dimensions"); PetitTexte($"{M(t.X)} x {M(t.Z)} au sol, {M(t.Y)} de haut", new Vector4(.78f, .81f, .83f, 1)); return false;
        }
        if (_mesureDe != e.Modele) { _mesureDe = e.Modele; _mesure3 = null; var m = e.Modele; Faire(() => _chargeur!.BoiteDe(m), b => { if (_mesureDe == m) _mesure3 = b is { } x ? x.Haut - x.Bas : null; }, _ => { }); }
        if (_mesure3 is not { } o) return false; double[] brut = [o.X, o.Z, o.Y], v = [.. brut.Select((x, k) => x * Math.Abs(e.T[7 + k]))]; // jeu : X, Y, hauteur ; scene : X, hauteur, Y
        if (Trois("Dimensions (m)", ["Largeur (X)", "Profondeur (Y)", "Hauteur (Z)"], v, Xyz, "%.2f") is { } k2 && k2.V is >= .001 and <= 20000 && v[k2.I] > 1e-6 && Math.Abs(k2.V / v[k2.I] * e.T[7 + k2.I]) is >= .001 and <= 1000)
        { var f = (float) (k2.V / v[k2.I]); a.Appliquer(Geste.De(i.P) with { Agrandi = k2.I == 0 ? new(f, 1, 1) : k2.I == 1 ? new(1, 1, f) : new(1, f, 1), Axes = i.Q }); return true; }
        var (grand, echelle, petite, aMoi) = (v.Max(), e.T.Skip(7).Take(3).Max(Math.Abs), e.T.Skip(7).Take(3).Min(Math.Abs), Perso.Est(e.Modele) && !_importes.Any(f => f.Image && f.Chemin.Equals(e.Modele, StringComparison.OrdinalIgnoreCase))); var dit = "";
        if (grand > 150 && (echelle > 3 || aMoi)) dit = $"Immense : {M(grand)}. Un joueur mesure environ 1,80 m."; else if (grand < .03 && (petite < .3 || aMoi)) dit = $"Minuscule : {M(grand)}. On ne le verra presque pas en jeu.";
        if (aMoi && (echelle >= 20 || petite <= .05)) dit += $"{(dit == "" ? "" : " ")}Son modèle sort de Blender à la mauvaise taille ({M(brut.Max())}). Dans Blender : Ctrl+A > Échelle, règle sa vraie taille, puis réimporte-le.";
        if (dit == "") return false; PetitTexte(dit, Vif);
        if (Bout($"Remettre à {M(brut.Max())}")) { a.Appliquer(Geste.De(i.P) with { Agrandi = new((float) (1 / Math.Abs(e.T[7])), (float) (1 / Math.Abs(e.T[9])), (float) (1 / Math.Abs(e.T[8]))), Axes = i.Q }); return true; } Info("La taille du modèle, à l'échelle 1"); return false;
    }
    /// <summary>Le groupe suivant se met a droite du precedent, a la meme hauteur : sans ca, son titre tombe un peu plus bas.</summary>
    private void ACote() { var y = ImGui.GetItemRectMin().Y; ImGui.SameLine(0, E(8)); ImGui.SetCursorScreenPos(new(ImGui.GetCursorScreenPos().X, y - ImGui.GetStyle().FramePadding.Y)); }
    private void Copier(string t) { ImGui.SetClipboardText(t); Dire("Copié : " + t); }

    private void PrendreLarge(Atelier a, List<Element> fiches, bool mobiles)
    {
        var dans = fiches.Select(f => f.N).Where(n => n != "").Distinct().ToList(); var n = dans.Count == 1 ? dans[0] : "";
        if (n != "" && ImGui.TreeNodeEx("Prendre plus large", ImGuiTreeNodeFlags.NoTreePushOnOpen | ImGuiTreeNodeFlags.DefaultOpen))
        {
            void L(string t, string portee) { if (Ligne(portee, t)) { var id = a.Choix[0]; a.Choisir(a.Etendre(id, portee)); } }
            if (a.Choix.Count == 1) { L("Ce qui se touche", "bloc"); L("Tous les mêmes modèles", "modele"); } L($"Niveau {Propre(Repertoire.NomCourt(n))}", "niveau"); L($"Lieu entier : {Propre(Repertoire.Lieu(n))}", "lieu");
        }
        if (mobiles) { if (Bout("Enregistrer comme kit")) EnregistrerKit(); Info("Pour reposer ce groupe ailleurs, dans toutes tes cartes"); Suivre2("Exporter la sélection"); }
        if (Bout("Exporter la sélection")) Exporter("selection"); if (n != "") { Suivre2("Seul"); if (Bout("Seul")) Isoler(Repertoire.Lieu(n)); Info("Cache tout sauf ce lieu"); }
        if (fiches.Any(f => f.Pieces is not null && !f.Vivant)) PetitTexte("Contient des objets composés : tous leurs modèles suivent, mais pas leurs lumières, sons ou animations.");
        if (a.Choix.Count < 2 || a.Choix.Count > 20000) return;
        if (_aidesDe != a.Version) { _aidesDe = a.Version; _aides = null; var ids = a.Choix.ToList(); var v = a.Version; if (!a.EnGeste) _aides = a.AidesAutour(ids); }
        if (_aides is { Count: > 0 } l) { PetitTexte($"{Pluriel(l.Count, "aide")} invisible{(l.Count > 1 ? "s" : "")} du jeu (murs de collision cachés) au même endroit : elles ne suivent pas."); if (Bout("Les masquer aussi")) a.Masquer(l); }
    }

    // ---------------------------------------------------------------- portes

    private static readonly (string, string)[] Ouverts = [("deux", "En s'écartant du joueur"), ("un", "Toujours d'un côté"), ("autre", "Toujours de l'autre côté")], EtatsPorte = [("", "Comme dans le jeu"), ("libre", "Déverrouillée"), ("ouverte", "Ouverte"), ("fermee", "Fermée, mais on peut la pousser"), ("verrou", "Fermée à clé")], Cadenas = [("0", "Le niveau du jeu"), ("1", "Alohomora 1"), ("2", "Alohomora 2"), ("3", "Alohomora 3")], Gonds = [("auto", "Ceux du modèle"), ("gauche", "D’un bord"), ("droite", "De l’autre bord")];
    private void Groupe(string titre) { ImGui.Spacing(); ImGui.SeparatorText(titre); }
    private void FichePorte(Atelier a, Element e)
    {
        if (Atelier.ASaPlace(e))
        {
            if (!Atelier.PorteDuJeu(e) || !e.Classe.Contains("door", StringComparison.OrdinalIgnoreCase) || e.Classe.Contains("arithmancy", StringComparison.OrdinalIgnoreCase)) return; // herses et portes a enigme : Arcane MP ne les compte pas parmi les portes
            Groupe("Porte"); var (etat, niveau) = (e.Verrou.S("etat"), (int) e.Verrou.D("niveau"));
            void Ecrire(string s, int n) => a.Editer(e.Id, x => x.Verrou = s == "" && n == 0 ? null : new JsonObject { ["etat"] = s, ["niveau"] = n });
            Etiquette("En jeu, pour tout le monde"); if (Liste("etat", EtatsPorte, etat, out var s2)) Ecrire(s2, niveau); Etiquette("Cadenas à ouvrir avec"); if (Liste("cadenas", Cadenas, niveau.ToString(), out var n2)) Ecrire(etat, int.Parse(n2));
            PetitTexte("Seule une porte qui a une serrure dans le jeu peut être fermée à clé. Si tu la déplaces, elle s'ouvre avec F à la place."); return;
        }
        Groupe("Porte"); var r = Atelier.Ouverture(e); var p = r ?? Atelier.LirePorte(e.Porte); var ouvre = r is not null;
        void Porte(Atelier.ReglagePorte v) => a.Editer(e.Id, x => x.Porte = new JsonObject { ["active"] = v.Active, ["cote"] = v.Cote, ["angle"] = v.Angle, ["retour"] = v.Retour, ["gond"] = v.Gond, ["son"] = v.Son });
        if (Coche2("S'ouvre en jeu avec la touche F", ref ouvre)) Porte(p with { Active = ouvre }); if (r is null) return;
        Etiquette("Elle s'ouvre"); if (Liste("cote", Ouverts, r.Cote, out var cote)) Porte(r with { Cote = cote });
        var l = (ImGui.GetContentRegionAvail().X - E(8)) / 2; Etiquette("Angle (degrés)"); ImGui.SameLine(l + E(20)); Etiquette("Se referme après (s)");
        if (Nombre2("angle", r.Angle, 10, 170, l) is { } angle) Porte(r with { Angle = angle }); ImGui.SameLine(0, E(8)); if (Nombre2("retour", r.Retour, 0, 3600, l) is { } retour) Porte(r with { Retour = retour });
        Etiquette("Gonds"); if (Liste("gonds", Gonds, r.Gond, out var gond)) Porte(r with { Gond = gond }); var son = r.Son; if (Coche2("Avec un bruit de porte", ref son)) Porte(r with { Son = son }); if (Bout("Essayer ici")) a.EssayerPorte(e.Id);
    }

    // ---------------------------------------------------------------- reglages de jeu

    private void EnPlus(Atelier a, Element e)
    {
        if (Atelier.RessembleAUnePorte(e)) Groupe("En jeu"); var p = e.Plus; ImGui.PushID(e.Id);
        void Ecrire(string k, JsonNode? v) => a.Editer(e.Id, x => { var n = (JsonObject?) x.Plus?.DeepClone() ?? []; if (v is null) n.Remove(k); else n[k] = v; x.Plus = n.Count > 0 ? n : null; });
        void Texte(string t, string k, string motif, string dit, string aide = "", string vide = "aucun", uint max = 200) { Etiquette(t); Info(aide); var v = p.S(k); if (!Champ(k, ref v, max, vide)) return; v = v.Trim(); if (v != "" && motif != "" && !Regex.IsMatch(v, $"^(?:{motif})$")) { Mal(dit); return; } Ecrire(k, v == "" ? null : v); }
        void Nb(string t, string k, double min, double max, string vide, float l) { ImGui.BeginGroup(); Etiquette(t); var v = p?[k] is null ? "" : p.D(k).ToString(System.Globalization.CultureInfo.InvariantCulture); if (Champ(k, ref v, 12, vide, l)) Ecrire(k, double.TryParse(v.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture, out var x) ? Math.Clamp(x, min, max) : null); ImGui.EndGroup(); }
        if (e.Modele != "") { var libre = p.B("physique"); if (Coche2("Libre : tombe et se pousse", ref libre)) Ecrire("physique", libre ? true : null); Info("Il tombe, roule, et les joueurs peuvent le pousser ou le lancer"); }
        const string chemin = "/[A-Za-z0-9_]+(/[^/.\\s]+)+\\.[^/.\\s]+", dit = "Il faut le chemin complet, /Game/…/Nom.Nom : le bouton « Copier son chemin » de la bibliothèque le donne.";
        Texte("Invite affichée de près", "invite", "", "", "Une ligne au-dessus de l'objet, visible à moins de 2,50 m. Ce qui se passe ensuite est à écrire dans tes scripts.", "aucune", 80);
        var m = (ImGui.GetContentRegionAvail().X - E(8)) / 2; Nb("Visible jusqu’à (m)", "vu", 1, 2000, "toujours", m); ACote(); Nb("Chargé jusqu’à (m)", "charge", 5, 2000, "500", m);
        Texte("Effet attaché", "effet", chemin, dit); Texte("Son en continu", "son", "[A-Za-z0-9_]{1,128}", "Le nom d'un son du jeu, comme dans l'onglet Vivants."); if (Atelier.NomDe(e.Modele).StartsWith("SK_")) Texte("Animation", "animation", chemin, dit); Nb("Monde virtuel", "monde", 0, 65535, "0, celui de tous", -1); ImGui.PopID();
        if (!Atelier.RessembleAUnePorte(e)) FichePorte(a, e);
    }

    // ---------------------------------------------------------------- matieres

    private string _matieresDe = ""; private List<(int I, string M)> _matieres = []; private (string Id, int M) _partie = ("", -1);
    private static SortedDictionary<int, string> LireHabits(string h) { var d = new SortedDictionary<int, string>(); foreach (var x in h.Split('|', StringSplitOptions.RemoveEmptyEntries)) { var k = x.IndexOf('='); if (k > 0 && int.TryParse(x.AsSpan(0, k), out var n)) d[n] = x[(k + 1)..]; } return d; }
    /// <summary>Matieres de l'objet choisi, emplacement par emplacement, avec de quoi en changer. Un objet compose se regle partie par partie ; celles qui se ressemblent vont ensemble.</summary>
    private void FicheMatieres(Atelier a, Element e)
    {
        var parties = new List<(string Modele, string Habits, string Habits0, List<int> L)>(); void Ajouter(string m, string h, string h0, int n) { var k = parties.FindIndex(p => p.Modele == m && p.Habits == h); if (k < 0) parties.Add((m, h, h0, [n])); else parties[k].L.Add(n); }
        if (e.Modele != "") Ajouter(e.Modele, e.Habits, e.Habits0 ?? "", -1); for (var n = 0; n < (e.Pieces?.Count ?? 0); n++) if (e.Pieces![n] is { G: not "aides" } p) Ajouter(p.Modele, p.Habits, p.Habits0 ?? p.Habits, n); if (parties.Count == 0) { PetitTexte("Aucune matière à changer sur cet objet."); return; }
        var ici0 = Math.Max(0, _partie.Id == e.Id ? parties.FindIndex(p => p.L.Contains(_partie.M)) : 0); var (modele, habits, habits0, l) = parties[ici0];
        if (_matieresDe != modele) { _matieresDe = modele; _matieres = []; Faire(() => _chargeur!.MatieresDe(modele), r => { if (_matieresDe == modele) _matieres = r; }, _ => { }); }
        if (_matieres.Count == 0 && parties.Count == 1) { PetitTexte("Aucune matière à changer sur cet objet."); return; } var h = LireHabits(habits); var d = LireHabits(habits0);
        if (parties.Count > 1)
        {
            string Dit(int k) => Joli(parties[k].Modele) + (parties[k].L.Count > 1 ? $" ({parties[k].L.Count})" : ""); ImGui.SetNextItemWidth(-1);
            if (ImGui.BeginCombo("##partie", Dit(ici0))) { for (var k = 0; k < parties.Count; k++) if (ImGui.Selectable($"{Dit(k)}##{k}", k == ici0)) _partie = (e.Id, parties[k].L[0]); ImGui.EndCombo(); } Info("Cet objet est fait de plusieurs parties. Choisis celle à changer.");
        }
        foreach (var (i, origine) in _matieres)
        {
            ImGui.PushID(i); var m = h.GetValueOrDefault(i, origine); var p = ImGui.GetCursorScreenPos(); var cote = E(40); var t = m == "" || _vignettes is null ? 0 : _vignettes.DeMatiere(m, out _); ImGui.GetWindowDrawList().AddRectFilled(p, p + new Vector2(cote), 0xff35302a, E(5)); if (t != 0) ImGui.GetWindowDrawList().AddImage(t, p, p + new Vector2(cote)); ImGui.Dummy(new(cote)); ImGui.SameLine();
            void Mettre(string? x) { _partie = (e.Id, l[0]); Rhabiller(a, e.Id, l, i, x); }
            ImGui.BeginGroup(); PetitTexte(NomMatiere(m), new Vector4(.89f, .91f, .92f, 1)); if (ImGui.SmallButton("Changer") | Voulu("Changer")) ChoisirMatiere(m, origine, Mettre); if (h.TryGetValue(i, out var ici) && ici != d.GetValueOrDefault(i, origine)) { ImGui.SameLine(); if (ImGui.SmallButton("Origine")) Mettre(null); }
            // Une image a toi se regle sur l'objet qui la porte.
            if (MonImage(m) is { Image: true }) { var fois = _fois is { } y && y.Id == e.Id && y.I == i ? y.V : _chargeur!.FoisDe(m); ImGui.SetNextItemWidth(E(90)); if (ImGui.DragFloat("##fois", ref fois, .02f, .05f, 100, "%.2f x")) _fois = (e.Id, i, fois); Info("Combien de fois l'image se répète sur l'objet. Glisse, ou double-clique pour écrire un nombre."); if (ImGui.IsItemDeactivatedAfterEdit()) { Mettre(Perso.Habiller(m, fois)); _fois = null; } ImGui.SameLine(); PetitTexte("répétée"); }
            ImGui.EndGroup(); ImGui.PopID();
        }
    }
    /// <summary>morceaux : -1 pour l'objet lui-meme, sinon le rang de ses parties.</summary>
    private static void Rhabiller(Atelier a, string id, List<int> morceaux, int i, string? chemin) => a.Editer(id, e =>
    {
        foreach (var n in morceaux)
        {
            var p = n < 0 ? null : e.Pieces![n]; if (p is not null && e.Cle is not null) p.Habits0 ??= p.Habits; var (de, origine) = p is null ? (e.Habits, e.Habits0) : (p.Habits, p.Habits0);
            var h = LireHabits(de); var d = LireHabits(origine ?? ""); if (chemin is not null) h[i] = chemin; else if (d.TryGetValue(i, out var o)) h[i] = o; else h.Remove(i);
            var mis = string.Join('|', h.Select(x => $"{x.Key}={x.Value}").Concat(de.Split('|').Where(x => x.StartsWith("*=", StringComparison.Ordinal)))); if (p is null) e.Habits = mis; else p.Habits = mis;
        }
    });
    private (string Id, int I, float V)? _fois;
    private void ChoisirMatiere(string actuelle, string origine, Action<string> poser)
    {
        void Mettre(string m) => poser(Perso.Est(m) ? Perso.Habiller(m, _chargeur!.FoisDe(Perso.Est(actuelle) ? actuelle : origine)) : m); // ton image se repete comme celle qu'elle remplace
        var q = ""; var faite = "?"; var l = new List<string>(); var total = 0; var quand = 0.0;
        Fenetrer("Changer la matière", () =>
        {
            if (Fort("Mettre mon image…")) ChoisirFichier("Choisir une image", "Images\0*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.tga\0\0", "Chemin de l'image.", f => { Fermer(); ImporterFichier(f, "", Mettre); });
            ImGui.SameLine(); ImGui.BeginDisabled(actuelle == ""); if (Bout("Enregistrer l'image actuelle")) EnregistrerImage(actuelle); ImGui.EndDisabled();
            PetitTexte("Pour repeindre cet objet : enregistre son image, retouche-la, puis remets-la ici."); ImGui.Spacing();
            ImGui.SetNextItemWidth(-1); ImGui.InputTextWithHint("##q", "Ou une matière du jeu, ex. bois, pierre, or", ref q, 60);
            if (q != faite && ImGui.GetTime() > quand) { faite = q; quand = ImGui.GetTime() + .25; var t = q; Faire(() => Trouver(t, "MI_", false), r => { if (faite == t) (l, total) = r; }); }
            PetitTexte(Pluriel(total, "matière")); ImGui.BeginChild("##grille", new(0, E(420))); Grille("matieres", l.Count, k => NomMatiere(l[k]), k => (_vignettes!.DeMatiere(l[k], out var v), v), k => { Fermer(); Mettre(l[k]); }, aide: k => Perso.Est(l[k]) ? "Une image à toi" : l[k]); ImGui.EndChild(); if (Bout("Annuler")) Fermer();
        }, 620);
    }

    /// <summary>L'image d'une matiere, teinte comprise, rangee dans sortie\textures.</summary>
    private void EnregistrerImage(string matiere)
    {
        var nom = Regex.Replace(NomMatiere(matiere), @"[^\w -]+", "_").Trim();
        Faire(() => { var f = Path.Combine(Directory.CreateDirectory(Path.Combine(DossierSortie, "textures")).FullName, nom + ".png"); File.WriteAllBytes(f, _service.ImageDeMatiere(matiere)); return f; }, f => { Dire($"Enregistrée : {f}"); _messageFin += 4; MontrerDossier(Path.GetDirectoryName(f)!); });
    }

    // ---------------------------------------------------------------- elements vivants

    private void FicheVive(Atelier a, Element e)
    {
        var v = e.Vif!; var genre = v.S("genre"); var g = Catalogue.Genres[genre]; Groupe(g.Un); ImGui.PushID(e.Id);
        void Ecrire(string k, JsonNode? x) => a.Regler(e.Id, o => o[k] = x);
        void Texte(string t, string k, string vide = "") { Etiquette(t); var x = v.S(k); if (Champ(k, ref x, 60, vide)) Ecrire(k, x.Trim()); }
        void Nb(string t, string k, double min, double max, double f = 1, float l = -1) { ImGui.BeginGroup(); Etiquette(t); if (Nombre2(k, Math.Round(v.D(k) / f, 3), min, max, l) is { } n) Ecrire(k, n * f); ImGui.EndGroup(); }
        void Choix(string t, string k, (string, string)[] l, float large = -1) { ImGui.BeginGroup(); Etiquette(t); if (Liste(k, l, v.S(k), out var n, large)) Ecrire(k, n); ImGui.EndGroup(); }
        void Coche(string t, string k) { var x = v.B(k); if (Coche2(t, ref x)) Ecrire(k, x); }
        var m = (ImGui.GetContentRegionAvail().X - E(8)) / 2; void Cote() => ACote();
        Etiquette("Nom dans ta carte"); if (_nomDe != e.Id || !ImGui.IsAnyItemActive()) (_nomDe, _nomFiche) = (e.Id, e.Nom); if (Champ("nomvif", ref _nomFiche)) a.Editer(e.Id, x => x.Nom = _nomFiche.Trim() is { Length: > 0 } n ? n : g.Un);
        if (v["ref"] is not null && Bout($"Changer de {g.Un.ToLowerInvariant()}…")) DebuterChangement(e);
        switch (genre)
        {
            case "personnage": if (e.Brut.B("approche")) PetitTexte("Aperçu approché : en jeu, Arcane MP lui donne sa vraie tenue et sa vraie coiffure."); Texte("Nom affiché au-dessus de sa tête", "nom", "aucun"); break;
            case "creature": Texte("Nom affiché au-dessus de sa tête", "nom", "aucun"); Choix("Caractère", "attitude", [("friendly", "Apprivoisée"), ("hostile", "Sauvage")], m); Cote(); Choix("Sans trajet", "repos", [("wander", "Se promène"), ("native", "Se repose"), ("stand", "Reste sur place")], m); Coche("Totalement immobile", "immobile"); Coche("Les joueurs peuvent la capturer", "capturable"); break;
            case "ennemi": Choix("Camp", "attitude", [("hostile", "Ennemi"), ("friendly", "Allié")], m); Cote(); Choix("Sans trajet", "repos", [("native", "Comme dans le jeu"), ("wander", "Se promène"), ("stand", "Monte la garde")], m); Nb("Vie (0 = du jeu)", "vie", 0, 1e7, 1, m); Cote(); Nb("Revient après (s)", "retour", 0, 86400, 1, m); Info("0 : il ne revient pas"); Coche("Immobile et ne combat pas", "immobile"); break;
            case "lumiere":
                Etiquette("Couleur"); var c = Hexa(_couleurDe == e.Id ? _couleur : v.S("couleur", "#ffffff")); ImGui.SetNextItemWidth(-1); if (ImGui.ColorEdit3("##couleur", ref c, ImGuiColorEditFlags.DisplayHex)) (_couleurDe, _couleur) = (e.Id, Hexa(c)); if (_couleurDe == e.Id && ImGui.IsItemDeactivatedAfterEdit()) { var n = _couleur; _couleurDe = ""; Ecrire("couleur", n); } // un seul pas a annuler
                Nb("Force", "force", 0, 100000, 1, m); Info("1 : une bougie, 60 : un réverbère"); Cote(); Nb("Portée (m)", "portee", .5, 1000, 100, m); if (v.S("sorte") == "spot") Nb("Ouverture (degrés)", "angle", 2, 160); Coche("Projette des ombres (plus lourd)", "ombres"); break;
            case "son": Nb("On l’entend jusqu’à (m)", "portee", 1, 1000, 100); PetitTexte($"Événement du jeu : {v.S("ref")}. S'il tourne en boucle dans le jeu, il tourne en boucle ici ; sinon il se joue quand un joueur arrive."); break;
            case "effet": Nb("Visible jusqu’à (m)", "portee", 5, 1500, 100); PetitTexte(v.S("ref")); break;
            case "texte": Etiquette("Texte"); if (_texteDe != e.Id) (_texteDe, _texte) = (e.Id, v.S("texte")); ImGui.InputTextMultiline("##texte", ref _texte, 240, new(-1, E(64))); if (ImGui.IsItemDeactivatedAfterEdit()) Ecrire("texte", _texte.Trim() is { Length: > 0 } x ? x : "Mon texte"); else if (!ImGui.IsItemActive()) _texte = v.S("texte"); Nb("Taille", "taille", 8, 120, 1, m); Cote(); Nb("Lisible jusqu’à (m)", "portee", 1, 300, 100, m); break;
            case "zone": Nb("Dégâts par seconde (0 = sans danger)", "degats", 0, 10000); PetitTexte("Règle sa taille avec l’outil Taille ou les cases au-dessus, en mètres. Tes scripts reçoivent zoneEntered et zoneExited avec son nom."); break;
            case "mur": Coche("Bloque les joueurs et personnages", "joueurs"); Coche("Bloque les sorts", "sorts"); PetitTexte("Règle sa taille avec l’outil Taille, en mètres. Invisible en jeu."); break;
        }
        if (g.Marche && !v.B("immobile")) FicheTrajet(a, e);
        ImGui.PopID();
    }
    private string _couleur = "", _couleurDe = "", _texte = "", _texteDe = "";
    private static Vector3 Hexa(string c) { try { var n = Convert.ToInt32(c.TrimStart('#'), 16); return new((n >> 16 & 255) / 255f, (n >> 8 & 255) / 255f, (n & 255) / 255f); } catch (Exception e) when (e is FormatException or ArgumentException or OverflowException) { return Vector3.One; } }
    private static string Hexa(Vector3 c) => $"#{(int) MathF.Round(Math.Clamp(c.X, 0, 1) * 255):x2}{(int) MathF.Round(Math.Clamp(c.Y, 0, 1) * 255):x2}{(int) MathF.Round(Math.Clamp(c.Z, 0, 1) * 255):x2}";

    private void FicheTrajet(Atelier a, Element e)
    {
        Groupe("Trajet"); var t = e.Vif.O("trajet"); var n = Atelier.PointsDuTrajet(e).Count; var ici = a.Trace == e.Id; var tour = Atelier.Tour(e); void Ecrire(string k, JsonNode x) => a.Regler(e.Id, v => v.O("trajet")![k] = x);
        PetitTexte(ici ? "Clique au sol pour ajouter un point, glisse un point pour le déplacer. Entrée pour finir." : n > 0 ? $"{Pluriel(n, "point")}, {tour.Where(s => s.A is not null).Sum(s => Mouvement.Hypot(s.B[0] - s.A![0], s.B[1] - s.A[1], s.B[2] - s.A[2])) / 100:0} m, environ {tour.Sum(s => s.D):0} s le tour." : "Il reste sur place. Trace un trajet pour le faire marcher.");
        if (ici) { if (Fort("Terminer")) a.Tracer(null); } else if (Bout(n > 0 ? "Modifier à la souris" : "Tracer à la souris")) a.Tracer(e.Id);
        if (n == 0) return; ImGui.SameLine(); if (Bout("Voir marcher")) { a.Animer([e.Id]); return; } if (Bout("Retirer le dernier")) { a.RetirerPointTrajet(e.Id); return; } ImGui.SameLine(); if (Bout("Effacer")) { a.Tracer(null); a.Regler(e.Id, v => v["trajet"] = null); return; }
        var m = (ImGui.GetContentRegionAvail().X - E(8)) / 2; ImGui.BeginGroup(); Etiquette("Parcours"); if (Liste("boucle", Catalogue.Boucles, t.S("boucle"), out var b, m)) Ecrire("boucle", b); ImGui.EndGroup(); ImGui.SameLine(0, E(8)); ImGui.BeginGroup(); Etiquette("Allure"); if (Liste("allure", [.. Catalogue.Allures.Select(x => (x.Cle, x.Nom))], t.S("allure"), out var al, m)) Ecrire("allure", al); ImGui.EndGroup();
        Etiquette("Pause à chaque point (s)"); if (Nombre2("pause", t.D("pause"), 0, 3600) is { } p) Ecrire("pause", p);
    }
}
