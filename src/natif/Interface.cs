using System.Collections.Concurrent;
using System.Numerics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ImGuiNET;

namespace HLExtracteur.Natif;

/// <summary>La disposition de l'Atelier : menus, barre d'outils, panneaux a gauche et a droite, la vue au milieu. La meme que dans le navigateur.</summary>
public sealed unsafe partial class Application
{
    private const int FamilleVivants = 6;
    private Vector4 _zone = new(0, 0, 800, 600); // place de la vue dans la fenetre : x, y, largeur, hauteur
    private const uint Papier = 0xff1c1916, Fond2 = 0xff23201c, Leve = 0xff312c27, Trait = 0xff3d3731, VifU = 0xff459add, DouxU = 0xffa8a198, Encre = 0xffe9e7e4;
    private static readonly Vector4 Alerte = new(.886f, .416f, .341f, 1);

    /// <summary>Calcule la place de la vue pour cette image.</summary>
    private void Cadrer(float w, float h)
    {
        if (_chargeur is null || !_panneauxVisibles) { _zone = new(0, 0, w, MathF.Max(50, h)); return; }
        _zone = new(E(310), E(76), MathF.Max(E(120), w - E(620)), MathF.Max(E(80), h - E(104)));
    }

    // ---------------------------------------------------------------- travail sur un autre fil

    private readonly ConcurrentQueue<Action> _suites = new(); private volatile int _travaux;
    /// <summary>Fait un travail long sans figer la fenetre, puis s'en sert.</summary>
    private void Faire<T>(Func<T> travail, Action<T> suite, Action<string>? echec = null)
    {
        Interlocked.Increment(ref _travaux);
        Task.Run(() =>
        {
            try { var r = travail(); _suites.Enqueue(() => { Interlocked.Decrement(ref _travaux); Essayer(() => suite(r)); }); }
            catch (Exception e) { var c = e is AggregateException a ? a.Flatten().InnerExceptions[0] : e; if (c is not Probleme) Serilog.Log.Error(e, "Travail"); _suites.Enqueue(() => { Interlocked.Decrement(ref _travaux); if (echec is null) Mal(c.Message); else echec(c.Message); }); }
        });
    }
    private bool _mal; private void Mal(string t) { Dire(t); _mal = true; _messageFin = Glfw.glfwGetTime() + 7; }

    // ---------------------------------------------------------------- elements communs

    private static bool Survol() => ImGui.IsItemHovered(ImGuiHoveredFlags.DelayNormal | ImGuiHoveredFlags.NoSharedDelay | ImGuiHoveredFlags.AllowWhenDisabled);
    private void Info(string t) { if (t == "" || !Survol()) return; ImGui.BeginTooltip(); ImGui.PushTextWrapPos(E(340)); ImGui.TextUnformatted(t); ImGui.PopTextWrapPos(); ImGui.EndTooltip(); }
    private void PetitTexte(string t, Vector4? c = null) { ImGui.PushFont(_panneaux.Petit); ImGui.PushTextWrapPos(0); ImGui.PushStyleColor(ImGuiCol.Text, c ?? Doux); ImGui.TextUnformatted(t); ImGui.PopStyleColor(); ImGui.PopTextWrapPos(); ImGui.PopFont(); }
    private void Titre3(string t) { ImGui.PushFont(_panneaux.Gras); ImGui.PushTextWrapPos(0); ImGui.TextUnformatted(t); ImGui.PopTextWrapPos(); ImGui.PopFont(); }
    private static void Etiquette(string t) => ImGui.TextColored(Doux, t);

    /// <summary>Bouton fait d'une icone, avec ou sans mot.</summary>
    private bool BIcone(string icone, string aide, bool actif = false, bool possible = true, string mot = "", bool fort = false, float cote = 32)
    {
        ImGui.PushID(icone + aide); var (h, p) = (E(cote), ImGui.GetCursorScreenPos()); var large = mot == "" ? h : h + ImGui.CalcTextSize(mot).X + E(10);
        if (!possible) ImGui.BeginDisabled();
        var clic = ImGui.InvisibleButton("b", new(large, h)); var (dessus, tenu) = (ImGui.IsItemHovered(), ImGui.IsItemActive());
        if (!possible) ImGui.EndDisabled();
        var d = ImGui.GetWindowDrawList(); var q = p + new Vector2(large, h);
        if (fort) d.AddRectFilled(p, q, tenu ? 0xff3a86c4 : VifU, E(6)); else if (actif) { d.AddRectFilled(p, q, 0xff202f3a, E(6)); d.AddRect(p, q, VifU, E(6)); } else if (dessus && possible) d.AddRectFilled(p, q, 0xff423b34, E(6));
        var c = !possible ? 0xff5d5750 : fort ? 0xff04121cu : actif ? VifU : Encre; var t = E(18);
        Icones.Dessiner(d, icone, p + new Vector2((h - t) / 2), t, c); if (mot != "") d.AddText(p + new Vector2(h - E(2), (h - ImGui.GetTextLineHeight()) / 2), c, mot);
        Info(aide); ImGui.PopID(); ImGui.SameLine(0, E(3));
        return clic && possible || Voulu(aide);
    }
    private void TraitVertical() { var p = ImGui.GetCursorScreenPos(); ImGui.GetWindowDrawList().AddLine(p + new Vector2(E(4), E(5)), p + new Vector2(E(4), E(27)), Trait); ImGui.Dummy(new(E(9), E(32))); ImGui.SameLine(0, E(3)); }

    /// <summary>Plusieurs choix cote a cote. Rend vrai si on a change.</summary>
    private bool Segment(string id, string[] noms, ref int choix, float large, float haut = 28, string[]? aides = null)
    {
        ImGui.PushID(id); var p = ImGui.GetCursorScreenPos(); var d = ImGui.GetWindowDrawList(); var h = E(haut); var change = false; var total = noms.Sum(n => ImGui.CalcTextSize(n).X) + 1; var libre = large - total; var x = 0f;
        d.AddRect(p, p + new Vector2(large, h), Trait, E(6));
        for (var i = 0; i < noms.Length; i++)
        {
            var l = ImGui.CalcTextSize(noms[i]).X + libre / noms.Length; ImGui.SetCursorScreenPos(p + new Vector2(x, 0)); if (ImGui.InvisibleButton(noms[i], new(MathF.Max(1, l), h)) && choix != i) { choix = i; change = true; }
            if (i == choix) d.AddRectFilled(p + new Vector2(x + 1, 1), p + new Vector2(x + l - 1, h - 1), 0xff202f3a, E(5)); else if (ImGui.IsItemHovered()) d.AddRectFilled(p + new Vector2(x + 1, 1), p + new Vector2(x + l - 1, h - 1), 0xff423b34, E(5));
            if (aides is not null) Info(aides[i]);
            d.PushClipRect(p + new Vector2(x, 0), p + new Vector2(x + l, h), true); d.AddText(p + new Vector2(x + (l - ImGui.CalcTextSize(noms[i]).X) / 2, (h - ImGui.GetTextLineHeight()) / 2), i == choix ? VifU : DouxU, noms[i]); d.PopClipRect(); x += l;
        }
        ImGui.SetCursorScreenPos(p); ImGui.Dummy(new(large, h)); ImGui.PopID(); return change;
    }
    /// <summary>Une ligne de liste : un nom, et un petit mot a droite.</summary>
    private bool Ligne(string id, string nom, string droite = "", bool actif = false, uint point = 0, float retrait = 0, string aide = "", float large = 0)
    {
        ImGui.PushID(id); var p = ImGui.GetCursorScreenPos(); var (l, h) = (large > 0 ? large : ImGui.GetContentRegionAvail().X, E(26)); var clic = ImGui.InvisibleButton("l", new(MathF.Max(1, l), h)); var d = ImGui.GetWindowDrawList();
        if (actif) { d.AddRectFilled(p, p + new Vector2(l, h), 0xff202f3a, E(5)); d.AddRectFilled(p, p + new Vector2(E(3), h), VifU, E(2)); } else if (ImGui.IsItemHovered()) d.AddRectFilled(p, p + new Vector2(l, h), 0xff202f3a, E(5));
        var x = E(8 + retrait); var y = (h - ImGui.GetTextLineHeight()) / 2; if (point != 0) { d.AddCircleFilled(p + new Vector2(x + E(4), h / 2), E(4), point); x += E(15); }
        var td = 0f; if (droite != "") { ImGui.PushFont(_panneaux.Petit); td = ImGui.CalcTextSize(droite).X + E(10); d.AddText(p + new Vector2(l - td + E(4), (h - ImGui.GetTextLineHeight()) / 2), DouxU, droite); ImGui.PopFont(); }
        d.PushClipRect(p, p + new Vector2(l - td - E(4), h), true); d.AddText(p + new Vector2(x, y), Encre, nom); d.PopClipRect(); Info(aide); ImGui.PopID(); return clic || Voulu(nom);
    }
    // Passage oblige de tous les boutons : c'est ce qui permet aux essais de cliquer par le nom, sans souris.
    private static string? _clic; private static bool _enFenetre, _fenetreOuverte;
    private static bool Voulu(string t) { if (_clic is null || _fenetreOuverte && !_enFenetre || t.Split("##")[0] is not { Length: > 0 } n || !n.StartsWith(_clic, StringComparison.OrdinalIgnoreCase)) return false; _clic = null; return true; }
    private static bool Bout(string t, Vector2 taille = default) => ImGui.Button(t, taille) | Voulu(t);
    private static bool Rond(string t, bool v) => ImGui.RadioButton(t, v) | Voulu(t);
    private static bool Coche2(string t, ref bool v) { if (Voulu(t)) { v = !v; ImGui.Checkbox(t, ref v); return true; } return ImGui.Checkbox(t, ref v); }
    /// <summary>Le bouton suivant reste sur la meme ligne s'il y tient, sinon il passe dessous.</summary>
    private static void Suivre2(string t) { ImGui.SameLine(); if (ImGui.GetContentRegionAvail().X < ImGui.CalcTextSize(t).X + ImGui.GetStyle().FramePadding.X * 2) ImGui.NewLine(); }
    private bool Fort(string t, float large = 0) { ImGui.PushStyleColor(ImGuiCol.Button, Vif); ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(.92f, .66f, .34f, 1)); ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(.77f, .53f, .23f, 1)); ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(.11f, .07f, .016f, 1)); var c = Bout(t, new(large, 0)); ImGui.PopStyleColor(4); return c; }
    private static string Nombre(long n) => n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture).Replace(',', ' ');
    private bool Champ(string nom, ref string v, uint max = 60, string vide = "", float large = -1) { ImGui.SetNextItemWidth(large); ImGui.InputTextWithHint("##" + nom, vide, ref v, max); return ImGui.IsItemDeactivatedAfterEdit(); }
    private bool Liste(string id, (string Cle, string Nom)[] l, string ici, out string neuf, float large = -1) { neuf = ici; var change = false; ImGui.SetNextItemWidth(large); if (!ImGui.BeginCombo("##" + id, l.FirstOrDefault(x => x.Cle == ici).Nom ?? l[0].Nom)) return false; foreach (var (cle, nom) in l) if (ImGui.Selectable(nom, cle == ici)) { neuf = cle; change = cle != ici; } ImGui.EndCombo(); return change; }
    /// <summary>Nombre qu'on tape : rend la valeur quand on a fini.</summary>
    private double? Nombre2(string id, double v, double min, double max, float large = -1, string format = "%.4g") { ImGui.SetNextItemWidth(large); ImGui.InputDouble("##" + id, ref v, 0, 0, format); return ImGui.IsItemDeactivatedAfterEdit() && double.IsFinite(v) ? Math.Clamp(v, min, max) : null; }

    // ---------------------------------------------------------------- fenetres par-dessus

    private sealed class Dialogue { public string Titre = ""; public float Large = 520; public Action Corps = () => { }; public bool Neuf = true; }
    private Dialogue? _dialogue;
    private void Fenetrer(string titre, Action corps, float large = 520) => _dialogue = new Dialogue { Titre = titre, Corps = corps, Large = large };
    private void Fermer() => _dialogue = null;
    private void Dialogues(float w, float h)
    {
        _fenetreOuverte = _dialogue is not null; if (_dialogue is not { } f) return;
        if (f.Neuf) { ImGui.OpenPopup("###dialogue"); f.Neuf = false; }
        ImGui.SetNextWindowPos(new(w / 2, h / 2), ImGuiCond.Always, new(.5f, .5f)); ImGui.SetNextWindowSize(new(MathF.Min(E(f.Large), w * .94f), 0)); ImGui.SetNextWindowSizeConstraints(Vector2.Zero, new(w, h * .92f)); var ouvert = true;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(E(20), E(16)));
        if (ImGui.BeginPopupModal(f.Titre + "###dialogue", ref ouvert, ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.AlwaysAutoResize))
        {
            _enFenetre = true; Essayer(f.Corps); _enFenetre = false; if (!ouvert || ImGui.IsKeyPressed(ImGuiKey.Escape) && !ImGui.IsAnyItemActive()) _dialogue = null;
            if (_dialogue != f) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
        else if (_dialogue == f) _dialogue = null;
        ImGui.PopStyleVar();
    }
    private void Confirmer(string titre, string texte, string oui, Action f) => Fenetrer(titre, () => { ImGui.PushTextWrapPos(0); ImGui.TextUnformatted(texte); ImGui.PopTextWrapPos(); ImGui.Spacing(); if (Fort(oui)) { Fermer(); f(); } ImGui.SameLine(); if (Bout("Annuler")) Fermer(); }, 440);
    private void Nommer(string titre, string valeur, string oui, Action<string> f, string dit = "") { var v = valeur; var mal = ""; var premier = true; Fenetrer(titre, () => { if (dit != "") PetitTexte(dit); Etiquette("Nom"); if (premier) { ImGui.SetKeyboardFocusHere(); premier = false; } ImGui.SetNextItemWidth(-1); var entree = ImGui.InputText("##nom", ref v, 40, ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.AutoSelectAll); if (mal != "") PetitTexte(mal, Alerte); ImGui.Spacing(); if (Fort(oui) || entree) try { f(v); if (_dialogue?.Titre == titre) Fermer(); } catch (Probleme e) { mal = e.Message; } ImGui.SameLine(); if (Bout("Annuler")) Fermer(); }, 420); }

    // ---------------------------------------------------------------- l'ensemble

    private void Interface(double t)
    {
        while (_suites.TryDequeue(out var f)) f(); PrendreLaches(); VeillerImportes(); Essayer(SuivreConversion);
        var io = ImGui.GetIO(); var (w, h) = (io.DisplaySize.X, io.DisplaySize.Y);
        if (_chargeur is null) { Accueil(w, h); return; }
        Edition(t); _vignettes?.Commencer(); var a = _atelier!;
        if (_panneauxVisibles)
        {
            ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0);
            Menus(w); BarreOutils(w); Gauche(h); CoteDroit(w, h); Pied(w, h, t);
            ImGui.PopStyleVar(); SurLaVue(a);
        }
        LigneDeTemps(a);
        PanneauConversion(w, h); Dialogues(w, h); ExplorateurFichiers(w, h);
        if (_aide) { _aide = false; Raccourcis(); }
        if (_mesure is { } m) Bandeau(m.Attend ? $"Mesure : chargement du décor…  ({Math.Max(_chargeur.Attente, _chargeur.LotsVoulus - _chargeur.LotsPoses)})     Échap : abandonner" : "Mesure en cours : un tour complet, sans toucher à rien");
        else if (a.Fantome is not null) Bandeau("Clic : poser     Molette : tourner     Maj + clic : en poser plusieurs     Échap : abandonner");
        else if (a.Trace is not null) Bandeau("Clique au sol pour ajouter un point, glisse un point pour le déplacer.     Entrée : finir");
        else if (_message != "" && Glfw.glfwGetTime() < _messageFin) Bandeau(_message, _mal); else _mal = false;
    }

    private static ImGuiWindowFlags Fixe => ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoBringToFrontOnFocus;
    private bool Panneau(string nom, float x, float y, float l, float h, Vector2 marge, uint fond = Fond2, ImGuiWindowFlags plus = 0)
    {
        ImGui.SetNextWindowPos(new(x, y)); ImGui.SetNextWindowSize(new(l, h)); ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, marge); ImGui.PushStyleColor(ImGuiCol.WindowBg, fond); ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0);
        var r = ImGui.Begin(nom, Fixe | plus); ImGui.PopStyleVar(2); ImGui.PopStyleColor(); return r;
    }

    private void Bandeau(string texte, bool mal = false)
    {
        var bas = _zone.Y + _zone.W - E(16) - (_lignePresente ? _ligneHaut + E(8) : 0);
        ImGui.SetNextWindowPos(new(_zone.X + _zone.Z / 2, bas), ImGuiCond.Always, new(.5f, 1)); ImGui.SetNextWindowSizeConstraints(Vector2.Zero, new(MathF.Max(E(200), _zone.Z * .85f), E(400)));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, mal ? new Vector4(.45f, .16f, .12f, .97f) : new Vector4(.894f, .906f, .914f, 1)); ImGui.PushStyleColor(ImGuiCol.Text, mal ? Vector4.One : new Vector4(.086f, .098f, .11f, 1));
        ImGui.Begin("##bandeau", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoSavedSettings);
        ImGui.PushTextWrapPos(MathF.Max(E(190), _zone.Z * .8f)); ImGui.TextUnformatted(texte); ImGui.PopTextWrapPos(); ImGui.End(); ImGui.PopStyleColor(2);
    }

    // ---------------------------------------------------------------- menus

    private void Entree(string t, Action f, string touche = "", bool? coche = null, bool possible = true) { if (ImGui.MenuItem(t, touche, coche == true, possible)) Essayer(f); }
    private void Menus(float w)
    {
        if (_atelier is not { } a) return;
        Panneau("##menus", 0, 0, w, E(30), new(E(10), 0), Papier, ImGuiWindowFlags.MenuBar | ImGuiWindowFlags.NoScrollbar);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(E(8), E(6)));
        if (ImGui.BeginMenuBar())
        {
            ImGui.PopStyleVar(); ImGui.PushFont(_panneaux.Gras); ImGui.TextColored(Vif, "Atelier de carte"); ImGui.PopFont(); ImGui.Dummy(new(E(6), 1));
            var (rien, fixe) = (a.Choix.Count == 0, a.Choix.Count == 0 || a.Choix.Count < 3000 && a.Choix.Any(id => a.Fiche(id) is not { Mobile: true })); var m = _moteur; var change = false;
            void Calque(string nom, ref bool v, string touche = "") { if (ImGui.MenuItem(nom, touche, v)) { v = !v; change = true; } }
            if (ImGui.BeginMenu("Fichier"))
            {
                Entree("Nouvelle carte", Recommencer); Entree("Ouvrir…", OuvrirProjets, "Ctrl+O"); Entree("Enregistrer", Enregistrer, "Ctrl+S"); Entree("Versions précédentes…", VersionsPrecedentes, possible: a.Nom is not null); ImGui.Separator();
                Entree("Envoyer au serveur", Envoyer); Entree("Exporter…", () => Exporter(null)); ImGui.Separator(); Entree("Importer un modèle ou une image…", ImporterModele); Entree("Reprendre de Blender…", ReprendreDeBlender); ImGui.Separator(); Entree("Fichiers du jeu…", () => OuvrirFichiers(null)); Entree("Réglages…", OuvrirReglages); ImGui.Separator(); Entree("Quitter", () => Glfw.glfwSetWindowShouldClose(_f, 1), "Alt+F4"); ImGui.EndMenu();
            }
            if (ImGui.BeginMenu("Édition"))
            {
                Entree("Annuler", a.Annuler, "Ctrl+Z", possible: a.PeutAnnuler); Entree("Rétablir", a.Refaire, "Ctrl+Y", possible: a.PeutRefaire); ImGui.Separator();
                Entree("Couper", () => { if (a.Copier() > 0) Supprimer(a); }, "Ctrl+X", possible: !fixe); Entree("Copier", () => a.Copier(), "Ctrl+C", possible: !fixe); Entree("Coller", () => a.Coller(Devant()), "Ctrl+V", possible: a.PeutColler); Entree("Dupliquer", () => a.Dupliquer(Vector3.UnitX), "Ctrl+D", possible: !fixe); Entree("Masquer ou supprimer", () => Supprimer(a), "Suppr", possible: !rien); ImGui.Separator();
                Entree("Poser au sol", () => AuSol(a), "G", possible: !fixe); Entree("Remplacer par…", DebuterRemplacement, possible: !fixe && !a.Choix.Take(500).Any(id => a.Fiche(id)!.Vivant)); Entree("Enregistrer comme kit…", EnregistrerKit, possible: !fixe); ImGui.Separator();
                Entree("Poignées en global", () => { if (_poignees.Local) Basculer(); }, "L", !_poignees.Local); Entree("Poignées en local", () => { if (!_poignees.Local) Basculer(); }, "L", _poignees.Local); Entree("Aimant", () => _poignees.Aimant = !_poignees.Aimant, "M", _poignees.Aimant); ImGui.Separator(); Entree("Ne rien sélectionner", () => a.Choisir([]), "Échap", possible: !rien); ImGui.EndMenu();
            }
            if (ImGui.BeginMenu("Ajouter"))
            {
                Entree("Objet du jeu…", () => Ouvrir(0, 0)); Entree("Objet animé…", () => Ouvrir(0, 1)); Entree("Effet…", () => Ouvrir(0, 2)); Entree("Un de mes kits…", () => Ouvrir(0, 3)); Entree("Un modèle à moi (.glb)…", () => { Ouvrir(0, Mes); if (_importes.Count == 0) ImporterModele(); }); ImGui.Separator();
                Entree("Personnage…", () => OuvrirVivants("personnage")); Entree("Créature ou animal…", () => OuvrirVivants("creature")); Entree("Ennemi ou allié…", () => OuvrirVivants("ennemi")); ImGui.Separator(); Entree("Lumière…", () => OuvrirVivants("lumiere")); Entree("Son…", () => OuvrirVivants("son")); ImGui.Separator();
                foreach (var x in Catalogue.Listes["autre"][0].L) Entree(x.Nom, () => CreerVif("autre", x)); ImGui.EndMenu();
            }
            if (ImGui.BeginMenu("Vue"))
            {
                Entree("Solides + textures", () => Prendre(true, true, false)); Entree("Solides seuls", () => Prendre(true, false, false)); Entree("Hitbox seules", () => Prendre(false, true, true)); Entree("Solides + hitbox", () => Prendre(true, m.Textures, true)); ImGui.Separator();
                Entree("Vue de dessus", VueDeDessus, "O", _dessus is not null); Entree("À pied", () => Marcher(!_aPied), "P", _aPied); Calque("Fil de fer", ref m.FilDeFer); ImGui.Separator();
                if (ImGui.BeginMenu("Textures")) { foreach (var q in new[] { 256, 512, 1024, 2048 }) Entree($"{q} px", () => { _p.Textures = q; _chargeur!.Retexturer(q); }, coche: _p.Textures == q); ImGui.EndMenu(); }
                if (ImGui.BeginMenu("Lissage des bords")) { foreach (var (n, t) in new[] { (1, "Aucun"), (2, "2 x"), (4, "4 x, conseillé"), (8, "8 x, lourd") }) Entree(t, () => m.Echantillons = n, coche: m.Echantillons == n); ImGui.EndMenu(); }
                if (ImGui.BeginMenu("Rayon détaillé")) { foreach (var q in new[] { 80, 150, 250, 400, 700, 1000 }) Entree($"{q} m", () => _p.Rayon = q, coche: (int) _p.Rayon == q); ImGui.EndMenu(); }
                ImGui.Separator(); Entree("Cacher les panneaux", () => _panneauxVisibles = false, "F2"); Entree("Heure, coupe, lampes, repères…", () => Ouvrir(3)); ImGui.EndMenu();
            }
            if (ImGui.BeginMenu("Calques"))
            {
                Calque("Hitbox", ref m.Hitbox, "H"); Calque("Carte complète au loin", ref m.LointainVisible); Calque("Limites des niveaux", ref _limites); ImGui.Separator(); Calque("Tous les solides", ref m.Solides);
                foreach (var (n, i) in Familles2) Calque(n, ref m.Familles[i]); Calque("Taches et marques au sol", ref m.Marques); ImGui.Separator(); Entree("Niveaux chargés…", () => Ouvrir(3)); ImGui.EndMenu();
            }
            if (ImGui.BeginMenu("Aller"))
            {
                Entree("Sur la sélection", () => Centrer(a), "F", possible: !rien); Entree("À des coordonnées…", AllerA); Entree("Chercher un lieu…", () => Ouvrir(1)); Entree("À ma carte", () => AllerAMaCarte(a), possible: a.Modifs.Count > 0); ImGui.Separator();
                foreach (var (nom, motif) in RendezVous) if (_endroits.FirstOrDefault(e => Regex.IsMatch(Repertoire.NomCourt(e.Chemin), motif, RegexOptions.IgnoreCase)) is { } e) Entree(nom, () => Aller(e)); ImGui.Separator(); Entree("Tout afficher", ToutAfficher, possible: _chargeur!.Isoles is not null); ImGui.EndMenu();
            }
            if (ImGui.BeginMenu("Aide"))
            {
                Entree("Raccourcis", Raccourcis, "F1"); Entree("Faire une scène", () => { _ligneVoulue = true; Dire("Clique sur « Nouvelle scène » dans le bandeau du bas, puis choisis des objets."); }); Entree("Mesurer la vitesse", CommencerMesure); Entree("Voir la notice et les nouveautés", () => OuvrirLien("https://github.com/J-Gaetan/HL-Mapper")); ImGui.EndMenu();
            }
            if (change) { m.ARanger = true; if (!m.Solides && !m.Hitbox) m.Solides = true; }
            var etat = a.Nom is null ? "Nouvelle carte" : $"{(a.Nom == Atelier.Brouillon ? "Brouillon" : a.Nom)} : {(a.AGarder ? "à enregistrer" : a.Etat)}"; var large = ImGui.CalcTextSize(etat).X; ImGui.SameLine(w - large - E(16)); ImGui.TextColored(Doux, etat); ImGui.EndMenuBar();
        }
        else ImGui.PopStyleVar();
        ImGui.GetWindowDrawList().AddLine(new(0, E(30) - 1), new(w, E(30) - 1), Trait); ImGui.End();
    }
    private static readonly (string Nom, int I)[] Familles2 = [("Bâtiments et objets", 0), ("Végétation", 1), ("Rochers", 2), ("Terrain", 4), ("Chemins, clôtures, câbles", 5), ("Eau", 3), ("Tes personnages, lumières, sons…", FamilleVivants)];
    private static readonly (string Nom, string Motif)[] RendezVous = [("Grande Salle", "^SUB_GreatHall_INT$"), ("Grand Escalier", "^SUB_GrandStaircase_INT$"), ("Bibliothèque", "^SUB_Library_INT$"), ("Cour de la Tour de l’Horloge", "^SUB_ClockTowerCourtyard"), ("Rues de Pré-au-Lard", "SUB_HM_Streets"), ("Terrain de Quidditch", "Quidditch")];
    private void Prendre(bool solides, bool textures, bool hitbox) { (_moteur.Solides, _moteur.Hitbox, _moteur.ARanger) = (solides, hitbox, true); if (solides) _moteur.Textures = textures; _moteur.FilDeFer = false; }
    private static void OuvrirLien(string adresse) { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(adresse) { UseShellExecute = true }); } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { throw new Probleme("Windows n'a pas pu ouvrir la page : " + adresse); } }

    // ---------------------------------------------------------------- barre d'outils

    private void BarreOutils(float w)
    {
        if (_atelier is not { } a) return; var p = _poignees; var fixe = a.Choix.Count == 0;
        Panneau("##outils", 0, E(30), w, E(46), new(E(10), E(7)), Fond2, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        if (BIcone("neuf", "Nouvelle carte")) Essayer(Recommencer); if (BIcone("dossier", "Ouvrir, nommer ou enregistrer sous un autre nom (Ctrl+O)")) Essayer(OuvrirProjets); if (BIcone("disquette", "Enregistrer (Ctrl+S)")) Essayer(Enregistrer); TraitVertical();
        if (BIcone("annuler", "Annuler (Ctrl+Z)", possible: a.PeutAnnuler)) Essayer(a.Annuler); if (BIcone("refaire", "Rétablir (Ctrl+Y)", possible: a.PeutRefaire)) Essayer(a.Refaire); TraitVertical();
        foreach (var (i, icone, aide) in new[] { (0, "fleche", "Sélectionner, sans poignées (V)"), (1, "deplacer", "Déplacer (1)"), (2, "tourner", "Tourner (2)"), (3, "taille", "Taille (3)") }) if (BIcone(icone, aide, p.Outil == (Outil) i)) p.Outil = (Outil) i; TraitVertical();
        var axes = p.Local ? 1 : 0; ImGui.SetCursorPosY(E(9)); if (Segment("axes", ["Global", "Local"], ref axes, E(118), 28, ["Poignées suivant les axes du monde (L pour changer)", "Poignées suivant les axes de l'objet (L pour changer)"])) Basculer(); ImGui.SameLine(0, E(6)); ImGui.SetCursorPosY(E(7));
        if (BIcone("aimant", "Aimant : avancer par pas réguliers (M)", p.Aimant)) p.Aimant = !p.Aimant; ImGui.SetCursorPosY(E(9)); ImGui.SetNextItemWidth(E(116)); if (ImGui.Combo("##pas", ref p.Pas, string.Concat(Poignees.TousLesPas.Select(x => x.Nom + "\0")))) { p.Aimant = true; _p.Pas = p.Pas; } Info("Pas de l'aimant"); ImGui.SameLine(0, E(3)); ImGui.SetCursorPosY(E(7)); TraitVertical();
        if (BIcone("sol", "Poser au sol : descend la sélection jusqu'à ce qui est dessous (G)", possible: !fixe)) Essayer(() => AuSol(a)); if (BIcone("dessus", "Vue de dessus, plafonds coupés (O)", _dessus is not null)) VueDeDessus(); if (BIcone("pied", "Se promener à hauteur d'yeux (P)", _aPied)) Marcher(!_aPied);
        var droite = E(32) * 4 + ImGui.CalcTextSize("Exporter").X + ImGui.CalcTextSize("Envoyer au serveur").X + E(92); var place = w - droite; bool Tient(string mot) => ImGui.GetCursorPosX() + E(52) + ImGui.CalcTextSize(mot).X + E(40) < place;
        if (BIcone("hitbox", "Montrer tout ce qui bloque les joueurs, murs invisibles compris (H)", _moteur.Hitbox, mot: Tient("Hitbox Ajouter Scènes") ? "Hitbox" : "")) { _moteur.Hitbox = !_moteur.Hitbox; _moteur.ARanger = true; } TraitVertical();
        if (BIcone("plus", "Ajouter à la carte", mot: Tient("Ajouter Scènes") ? "Ajouter" : "")) ImGui.OpenPopup("ajouter"); if (BIcone("film", "Faire bouger, apparaître et disparaître des objets sur une ligne de temps", _ligneVoulue, mot: Tient("Scènes") ? "Scènes" : "")) BasculerScenes(a);
        if (ImGui.BeginPopup("ajouter")) { if (ImGui.MenuItem("Objet du jeu…")) Ouvrir(0, 0); if (ImGui.MenuItem("Importer un modèle ou une image…")) ImporterModele(); if (ImGui.MenuItem("Personnage…")) OuvrirVivants("personnage"); if (ImGui.MenuItem("Créature ou animal…")) OuvrirVivants("creature"); if (ImGui.MenuItem("Ennemi ou allié…")) OuvrirVivants("ennemi"); if (ImGui.MenuItem("Lumière…")) OuvrirVivants("lumiere"); if (ImGui.MenuItem("Son…")) OuvrirVivants("son"); if (ImGui.MenuItem("Effet…")) Ouvrir(0, 2); ImGui.Separator(); foreach (var x in Catalogue.Listes["autre"][0].L) if (ImGui.MenuItem(x.Nom)) CreerVif("autre", x); ImGui.EndPopup(); }
        bool Loge(string mot) => w - ImGui.GetCursorPosX() > E(50) + ImGui.CalcTextSize(mot).X; var serre = ImGui.GetCursorPosX() > w - droite + E(4); ImGui.SetCursorPos(new(MathF.Max(ImGui.GetCursorPosX(), w - droite + E(4)), E(7)));
        if (BIcone("archive", "Fichiers du jeu : modèles, textures, matières")) Essayer(() => OuvrirFichiers(null)); if (BIcone("retour", "Reprendre ce que tu as modifié dans Blender")) Essayer(ReprendreDeBlender); if (BIcone("reglages", "Réglages")) Essayer(OuvrirReglages); TraitVertical();
        if (BIcone("sortie", "Vers Blender, ou en ressource Arcane MP", mot: serre ? "" : "Exporter")) Essayer(() => Exporter(null)); if (BIcone("envoi", "Envoie ta carte à ton serveur Arcane MP, qui la recharge sans déconnecter personne", mot: Loge("Envoyer au serveur") ? "Envoyer au serveur" : Loge("Envoyer") ? "Envoyer" : "", fort: true, possible: !_envoiEnCours)) Essayer(Envoyer);
        ImGui.GetWindowDrawList().AddLine(new(0, E(76) - 1), new(w, E(76) - 1), Trait); ImGui.End();
    }

    // ---------------------------------------------------------------- panneaux

    private int _onglet = 0, _sorte; private bool _viserRecherche; private static readonly string[] Onglets = ["Objets", "Monde", "Vivants", "Affichage"];
    private void Ouvrir(int onglet, int sorte = -1) { _panneauxVisibles = true; _onglet = onglet; if (sorte >= 0 && sorte != _sorte) { _sorte = sorte; _chercheFaite = "?"; } _viserRecherche = onglet < 3; }
    private void Gauche(float h)
    {
        Panneau("##gauche", 0, E(76), E(310), h - E(104), new(E(10), 0)); var d = ImGui.GetWindowDrawList(); var p = ImGui.GetCursorScreenPos(); var large = E(290) / 4;
        for (var i = 0; i < 4; i++)
        {
            ImGui.SetCursorScreenPos(p + new Vector2(large * i, 0)); if (ImGui.InvisibleButton(Onglets[i], new(large, E(36)))) { _onglet = i; _viserRecherche = false; } var t = ImGui.CalcTextSize(Onglets[i]); var q = p + new Vector2(large * i, 0);
            d.AddText(q + new Vector2((large - t.X) / 2, (E(36) - t.Y) / 2), i == _onglet || ImGui.IsItemHovered() ? Encre : DouxU, Onglets[i]); if (i == _onglet) d.AddRectFilled(q + new Vector2(0, E(34)), q + new Vector2(large, E(36)), VifU);
        }
        d.AddLine(p + new Vector2(-E(10), E(36)), p + new Vector2(E(300), E(36)), Trait); ImGui.SetCursorScreenPos(p + new Vector2(0, E(44)));
        switch (_onglet) { case 0: OngletObjets(); break; case 1: OngletMonde(); break; case 2: OngletVivants(); break; default: OngletAffichage(); break; }
        d.AddLine(new(E(310) - 1, E(76)), new(E(310) - 1, h - E(28)), Trait); ImGui.End();
    }
    private void CoteDroit(float w, float h)
    {
        var haut = h - E(104); var liste = MathF.Round(haut * .40f);
        Panneau("##liste", w - E(310), E(76), E(310), liste, new(E(12), E(9))); MaCarte(); ImGui.End();
        Panneau("##fiche", w - E(310), E(76) + liste, E(310), haut - liste, new(E(12), E(10))); Essayer(Proprietes); ImGui.Dummy(new(1, E(8))); ImGui.End();
        var d = ImGui.GetForegroundDrawList(); if (_dialogue is null && !_fichiersOuverts) { d.AddLine(new(w - E(310), E(76)), new(w - E(310), h - E(28)), Trait); d.AddLine(new(w - E(310), E(76) + liste), new(w, E(76) + liste), Trait); }
    }

    /// <summary>Ce qui flotte sur la vue : ce qu'un clic prend, et le lieu qu'on regarde seul.</summary>
    private void SurLaVue(Atelier a)
    {
        ImGui.SetNextWindowPos(new(_zone.X + E(10), _zone.Y + E(10))); ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero); ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0);
        ImGui.Begin("##portee", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing); ImGui.PopStyleVar(2); ImGui.SetNextItemWidth(E(226)); ImGui.Combo("##p", ref _portee, string.Concat(Portees.Select(x => $"Clic : {x.Nom}\0"))); Info("Ce qu'un clic sélectionne"); ImGui.End();
        if (_chargeur!.Isoles is null || _isole == "") return;
        ImGui.SetNextWindowPos(new(_zone.X + _zone.Z / 2, _zone.Y + E(10)), ImGuiCond.Always, new(.5f, 0)); ImGui.PushStyleColor(ImGuiCol.Border, Vif); ImGui.Begin("##isole", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing); ImGui.PopStyleColor();
        ImGui.AlignTextToFramePadding(); ImGui.TextUnformatted($"{_isole} seul"); ImGui.SameLine(); if (Bout("Tout afficher")) ToutAfficher(); ImGui.End();
    }

    private void Pied(float w, float h, double t)
    {
        var c = _chargeur!; Panneau("##pied", 0, h - E(28), w, E(28), new(E(14), E(5)), Fond2, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse); ImGui.GetWindowDrawList().AddLine(new(0, h - E(28)), new(w, h - E(28)), Trait);
        if (t - _dernierCompte > 1) { _dernierCompte = t; _moteur.Compter(); }
        ImGui.TextColored(Doux, $"{Nombre(_moteur.ObjetsPoses)} objets"); ImGui.SameLine(E(140)); ImGui.TextColored(Doux, FormattableString.Invariant($"X {_oeil.X * 100:0}   Y {_oeil.Z * 100:0}   Z {_oeil.Y * 100:0}")); ImGui.SameLine(E(385)); ImGui.TextColored(Doux, $"{_vitesse:0} m/s"); Info("Vitesse de vol : clic droit maintenu, et molette"); ImGui.SameLine(E(465));
        if (c.CarresTotal == 0 || c.CarresFaits < c.CarresTotal) Avance(c.CarresTotal == 0 ? 0 : (float) c.CarresFaits / c.CarresTotal, "Carte complète"); else if (c.Attente > 0 || c.LotsPoses < c.LotsVoulus) Avance((float) c.LotsPoses / Math.Max(1, c.LotsVoulus), c.LotsPoses < c.LotsVoulus ? "Décor autour de toi" : $"Détails : encore {c.Attente}"); else ImGui.TextColored(Doux, "Tout est chargé");
        var ms = _images.Count > 0 ? _images.TakeLast(60).Average() : 16; var vitesse = $"{1000 / ms:0} images/s"; var carte = $"carte graphique {_moteur.MsGpu:0.0} ms"; var x = w - ImGui.CalcTextSize("0000 images/s").X - E(14); ImGui.SameLine(x); ImGui.TextUnformatted(vitesse);
        x -= ImGui.CalcTextSize(carte).X + E(20); if (x > E(900)) { ImGui.SameLine(x); ImGui.TextColored(Doux, carte); } x -= E(92); if (x < E(720)) { ImGui.End(); return; }
        ImGui.SameLine(x); ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(E(6), E(1))); ImGui.SetNextItemWidth(E(82)); var rayons = new[] { 80, 150, 250, 400, 700, 1000 }; if (ImGui.BeginCombo("##rayon", $"{_p.Rayon:0} m")) { foreach (var q in rayons) if (ImGui.Selectable($"{q} m", (int) _p.Rayon == q)) _p.Rayon = q; ImGui.EndCombo(); } ImGui.PopStyleVar(); Info("Rayon où le décor se charge en détail. Au-delà, c'est la carte complète allégée."); ImGui.SameLine(x - ImGui.CalcTextSize("Rayon").X - E(8)); ImGui.TextColored(Doux, "Rayon"); ImGui.End();
    }
    private void Avance(float part, string texte)
    {
        var (p, d, haut) = (ImGui.GetCursorScreenPos(), ImGui.GetWindowDrawList(), ImGui.GetTextLineHeight()); var (a, b) = (p + new Vector2(0, haut / 2 - E(3)), p + new Vector2(E(90), haut / 2 + E(3)));
        d.AddRectFilled(a, b, ImGui.GetColorU32(ImGuiCol.FrameBg), E(3)); if (part > .02f) d.AddRectFilled(a, b with { X = a.X + (b.X - a.X) * Math.Clamp(part, 0, 1) }, VifU, E(3)); ImGui.SetCursorScreenPos(p + new Vector2(E(100), 0)); ImGui.TextColored(Vif, texte); Info(_chargeur!.Detail);
    }

    private void Raccourcis() => Fenetrer("Raccourcis", () =>
    {
        void Bloc(string titre, params (string A, string B)[] l) { Titre3(titre); foreach (var (x, y) in l) { ImGui.TextColored(Vif, x); ImGui.SameLine(E(210)); ImGui.TextUnformatted(y); } ImGui.Spacing(); }
        Bloc("Se déplacer", ("Clic droit maintenu", "regarder autour"), ("Z Q S D ou flèches", "se déplacer"), ("A / E", "descendre / monter"), ("Maj", "aller plus vite"), ("Molette", "avancer ; avec le clic droit : vitesse"), ("Double-clic au loin", "aller à cet endroit"), ("F", "centrer sur la sélection"), ("O", "vue de dessus, sans plafond"), ("P", "se promener à pied"));
        Bloc("Choisir", ("Clic", "sélectionner selon le menu « Clic »"), ("Double-clic", "prendre le bâtiment ou lieu entier"), ("Clic gauche glissé", "sélectionner dans un cadre"), ("Maj + clic ou cadre", "ajouter à la sélection"), ("H", "montrer les hitbox"));
        Bloc("Modifier", ("V 1 2 3", "sélectionner, déplacer, tourner, taille"), ("L", "poignées en global ou en local"), ("M", "aimant"), ("G", "poser au sol"), ("Maj + glisser une flèche", "déplacer une copie"), ("Suppr", "masquer ou supprimer"), ("Ctrl+D", "dupliquer"), ("Ctrl+C / X / V", "copier, couper, coller"), ("Ctrl+Z / Y", "annuler, rétablir"), ("Ctrl+O / S", "ouvrir, enregistrer"));
        Bloc("Scènes, trajets, panneaux", ("Espace", "lire ou arrêter la scène"), ("Entrée", "finir un trajet"), ("F2", "cacher les panneaux"), ("F1", "cette aide")); if (Bout("Fermer")) Fermer();
    }, 560);
}
