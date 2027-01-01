using System.Numerics;
using System.Text.RegularExpressions;
using ImGuiNET;

namespace HLExtracteur.Natif;

/// <summary>Ce qui sert a modifier la carte : choisir, deplacer, ajouter, et les panneaux qui vont avec.</summary>
public sealed unsafe partial class Application
{
    private Atelier? _atelier; private readonly Poignees _poignees = new();
    private Vector2? _cadre; private bool _bouge; private double _contourVu;
    private int _portee; private static readonly (string Cle, string Nom)[] Portees = [("objet", "un objet"), ("bloc", "ce qui se touche"), ("modele", "tous les mêmes ici"), ("niveau", "le niveau entier"), ("lieu", "le lieu entier")];
    private string _ongletVoulu = "";

    private void OuvrirAtelier()
    {
        var projets = new Projets(r.Sortie);
        _atelier = new Atelier(_jeu!, _rep!, _chargeur!, _moteur, projets); _projets = projets;
        _atelier.Dire += Dire;
        _poignees.Local = _p.Local; _poignees.Pas = Math.Clamp(_p.Pas, 0, Poignees.TousLesPas.Length - 1);
        if (_sansProjet) return;
        var nom = _p.Projet != "" && projets.Marque(_p.Projet) != "" ? _p.Projet : projets.Liste().FirstOrDefault().Nom;
        if (nom is not null) Essayer(() => _atelier.Ouvrir(nom));
    }
    private Projets _projets = null!; private bool _sansProjet;

    private void Essayer(Action f)
    {
        try { f(); }
        catch (Exception e) when (e is Probleme or IOException or System.Text.Json.JsonException or InvalidOperationException or InvalidDataException) { Serilog.Log.Warning(e, "Edition"); Dire(e.Message); }
    }

    // ---------------------------------------------------------------- souris et clavier

    private (int X, int Y) Pixel(Vector2 s)
    {
        var io = ImGui.GetIO();
        return ((int) (s.X * io.DisplayFramebufferScale.X), (int) ((io.DisplaySize.Y - 1 - s.Y) * io.DisplayFramebufferScale.Y));
    }

    private void Edition(float w, float h, double t)
    {
        if (_atelier is not { } a) return;
        var io = ImGui.GetIO(); var fond = ImGui.GetBackgroundDrawList(); var dehors = !io.WantCaptureMouse && !_regarde && _mesure is null;
        Essayer(() => a.Suivi(_oeil));
        if (a.Choix.Count is > 0 and < 400 && t - _contourVu > .5 && !a.EnGeste) { _contourVu = t; a.Souligner(); } // les modeles arrivent petit a petit

        if (a.Fantome is not null)
        {
            if (dehors)
            {
                var (x, y) = Pixel(io.MousePos); var (_, z) = _moteur.Reconnaitre(x, y, 1, 1, _oeil, _lacet, _tangage, true);
                var loin = z <= 0 || _moteur.Pres / z > 400;
                a.Viser(loin ? _oeil + Vector3.Normalize(_moteur.Point(x, y, .01f, _lacet, _tangage)) * 15 : _oeil + _moteur.Point(x, y, z, _lacet, _tangage));
                if (ImGui.IsMouseClicked(ImGuiMouseButton.Left)) a.Confirmer(io.KeyShift);
            }
            return;
        }

        var surPoignee = false;
        if (a.Choix.Count > 0 && Pivot(a) is { } pivot)
        {
            var etat = _poignees.Montrer(fond, pivot.Ou, pivot.Axes, _moteur.VueProjection(_lacet, _tangage, (int) w, (int) h), _oeil, _lacet, _tangage, _moteur.Fov, new(w, h), _panneaux.Echelle, dehors && _cadre is null);
            surPoignee = _poignees.Vise || _poignees.Tenu;
            if (etat == 1) a.CommencerGeste(io.KeyShift);
            else if (etat == 2) a.Gester(_poignees.Courant);
            else if (etat == 3) a.FinirGeste(true);
        }
        Vivants(a, fond, w, h);

        if (dehors && !surPoignee && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) { _cadre = io.MousePos; _bouge = false; }
        if (_cadre is { } de)
        {
            if ((io.MousePos - de).Length() > 5 * _panneaux.Echelle) _bouge = true;
            if (_bouge) { fond.AddRectFilled(de, io.MousePos, 0x202e9aff); fond.AddRect(de, io.MousePos, 0xff2e9aff); }
            if (!ImGui.IsMouseDown(ImGuiMouseButton.Left)) { _cadre = null; Essayer(() => { if (_bouge) PrendreCadre(a, de, io.MousePos, io.KeyShift); else Prendre(a, io.MousePos, io.KeyShift, Portees[_portee].Cle); }); }
        }
        if (dehors && !surPoignee && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) { _cadre = null; Essayer(() => { if (Sous(a, io.MousePos) is null) _allerLa = true; else Prendre(a, io.MousePos, false, "lieu"); }); }
    }

    /// <summary>Ou poser les poignees : sur l'objet, ou au pied de l'ensemble.</summary>
    private (Vector3 Ou, Quaternion Axes)? Pivot(Atelier a)
    {
        if (a.EnGeste) return (Vector3.Zero, Quaternion.Identity); // les poignees gardent leur depart
        var fiches = a.Choix.Count > 500 ? [] : a.Choix.Select(a.Fiche).ToList();
        if (fiches.Any(f => f is not { Mobile: true, Masque: false })) return null;
        if (a.Choix.Count == 1) { var i = Chargeur.Instancier(fiches[0]!.T); return (i.P, i.Q); }
        if (_pivotDe != (a.Version, a.Choix.Count)) { _pivotDe = (a.Version, a.Choix.Count); var b = a.Boite(a.Choix); _pivot = b is { } x ? new((x.Bas.X + x.Haut.X) / 2, x.Bas.Y, (x.Bas.Z + x.Haut.Z) / 2) : Vector3.Zero; }
        return (_pivot, _poignees.Local && _poignees.Outil != Outil.Agrandir && a.Fiche(a.Choix[^1]) is { } d ? Chargeur.Instancier(d.T).Q : Quaternion.Identity);
    }
    private (int, int) _pivotDe; private Vector3 _pivot;

    private string? Sous(Atelier a, Vector2 s)
    {
        foreach (var (p, id) in _reperes) if ((p - s).Length() < 11 * _panneaux.Echelle) return id;
        var (x, y) = Pixel(s); var (l, _) = _moteur.Reconnaitre(x - 2, y - 2, 5, 5, _oeil, _lacet, _tangage, false);
        if (l.Length == 0) return null;
        // Le point exact d'abord ; sinon juste a cote, pour prendre les choses fines.
        foreach (var k in new[] { 12, 7, 11, 13, 17, 6, 8, 16, 18, 2, 10, 14, 22 }) if (l[k] != uint.MaxValue && a.Qui(l[k]) is { } id) return id; else if (k == 12 && l[k] != uint.MaxValue) return null;
        return null;
    }

    private void Prendre(Atelier a, Vector2 s, bool ajouter, string portee)
    {
        if (Sous(a, s) is not { } id) { if (!ajouter) a.Choisir([]); return; }
        var l = a.Etendre(id, portee);
        if (!ajouter) a.Choisir(l); else if (l.All(a.EstChoisi)) { var s2 = l.ToHashSet(); a.Choisir(a.Choix.Where(x => !s2.Contains(x)).ToList()); } else a.Choisir(a.Choix.Concat(l).ToList());
        if (a.Choix.Count > 0) _ongletVoulu = "Objet";
    }

    private void PrendreCadre(Atelier a, Vector2 de, Vector2 vers, bool ajouter)
    {
        var (h, b) = (Vector2.Min(de, vers), Vector2.Max(de, vers)); var (x0, y1) = Pixel(h); var (x1, y0) = Pixel(b);
        var (l, _) = _moteur.Reconnaitre(x0, y0, Math.Max(1, x1 - x0), Math.Max(1, y1 - y0), _oeil, _lacet, _tangage, false);
        var vus = new HashSet<uint>(); var avant = uint.MaxValue; foreach (var v in l) if (v != avant) { avant = v; if (v != uint.MaxValue) vus.Add(v); }
        var io = ImGui.GetIO(); var vue = _moteur.VueProjection(_lacet, _tangage, (int) io.DisplaySize.X, (int) io.DisplaySize.Y);
        // Visible dans le cadre, et son milieu dedans : un grand mur qui depasse ne suit pas.
        var pris = vus.Select(a.Qui).Where(id => id is not null).Distinct().Where(id => a.Boite([id!]) is { } q && Projeter(vue, (q.Bas + q.Haut) / 2, io.DisplaySize) is { } p && p.X >= h.X && p.X <= b.X && p.Y >= h.Y && p.Y <= b.Y).Select(id => id!).ToList();
        pris.AddRange(_reperes.Where(q => q.P.X >= h.X && q.P.X <= b.X && q.P.Y >= h.Y && q.P.Y <= b.Y).Select(q => q.Id));
        a.Choisir(ajouter ? a.Choix.Concat(pris).ToList() : pris);
        if (pris.Count > 0) { _ongletVoulu = "Objet"; Dire($"{Pluriel(a.Choix.Count, "objet")} choisi{(a.Choix.Count > 1 ? "s" : "")}"); }
    }
    private Vector2? Projeter(Matrix4x4 vue, Vector3 p, Vector2 ecran) { var v = Vector4.Transform(new Vector4(p - _oeil, 1), vue); return v.W < .05f ? null : new((v.X / v.W * .5f + .5f) * ecran.X, (.5f - v.Y / v.W * .5f) * ecran.Y); }

    private readonly List<(Vector2 P, string Id)> _reperes = [];
    /// <summary>Personnages, lumieres, sons et autres elements vivants : un point et leur nom, en attendant de les dessiner.</summary>
    private void Vivants(Atelier a, ImDrawListPtr d, float w, float h)
    {
        _reperes.Clear();
        var vue = _moteur.VueProjection(_lacet, _tangage, (int) w, (int) h);
        foreach (var e in a.Modifs)
        {
            if (!e.Vivant || e.Masque) continue;
            var p = Chargeur.Instancier(e.T).P; var loin = (p - _oeil).Length(); if (loin > 250 || Projeter(vue, p, new(w, h)) is not { } s) continue;
            _reperes.Add((s, e.Id)); var c = a.EstChoisi(e.Id) ? 0xff2e9affu : 0xffc493b0u;
            d.AddCircleFilled(s, 6 * _panneaux.Echelle, c); d.AddCircle(s, 6 * _panneaux.Echelle, 0xff101010);
            if (loin < 80) d.AddText(s + new Vector2(11, -9) * _panneaux.Echelle, 0xffe9e7e4, e.Nom);
        }
    }

    private bool Raccourci(int k, char c, bool ctrl, bool maj)
    {
        if (_atelier is not { } a || _mesure is not null) return false;
        var fait = true;
        Essayer(() =>
        {
            if (ctrl)
                switch (c)
                {
                    case 'Z': if (maj) a.Refaire(); else a.Annuler(); break;
                    case 'Y': a.Refaire(); break;
                    case 'D': a.Dupliquer(Vector3.UnitX); break;
                    case 'C': Copie(a.Copier()); break;
                    case 'X': if (a.Copier() is > 0 and var n) { Copie(n); a.Supprimer(); } break;
                    case 'V': if (a.PeutColler) a.Coller(Devant()); break;
                    case 'S': a.Garder(_oeil); Dire("Enregistré."); break;
                    default: fait = false; break;
                }
            else if (k == 256 && (a.Fantome is not null || a.EnGeste || a.Choix.Count > 0))
            {
                if (a.Fantome is not null) a.Presenter(null); else if (a.EnGeste) { _poignees.Lacher(); a.FinirGeste(false); } else a.Choisir([]);
            }
            else if (k is 261 or 259) Supprimer(a);
            else if (c == 'V') _poignees.Outil = Outil.Choisir;
            else if (c is '1' or '2' or '3') _poignees.Outil = Outil.Choisir + (c - '0');
            else if (c == 'L') Basculer();
            else if (c == 'M') _poignees.Aimant = !_poignees.Aimant;
            else if (c == 'G') AuSol(a);
            else if (c == 'F' && a.Choix.Count > 0) Centrer(a);
            else fait = false;
        });
        return fait;
        void Copie(int n) { if (n > 0) Dire($"{Pluriel(n, "objet")} copié{(n > 1 ? "s" : "")}"); }
    }
    private void Basculer() { _poignees.Local = !_poignees.Local; _p.Local = _poignees.Local; Dire(_poignees.Local ? "Poignées en local : elles suivent les axes de l'objet." : "Poignées en global : elles suivent les axes du monde."); }
    private void Supprimer(Atelier a) { var n = a.Supprimer(); if (n > 1) Dire($"{Pluriel(n, "objet")} masqués ou supprimés. Ctrl+Z pour revenir."); }
    private static string Pluriel(int n, string mot) => $"{n:N0}".Replace(',', ' ') + $" {mot}{(n > 1 ? "s" : "")}";

    private Vector3 Devant()
    {
        int w, h; Glfw.glfwGetFramebufferSize(_f, &w, &h); var (_, z) = _moteur.Reconnaitre(w / 2, h / 2, 1, 1, _oeil, _lacet, _tangage, false);
        return z <= 0 || _moteur.Pres / z > 60 ? _oeil + Avant * 8 : _oeil + _moteur.Point(w / 2, h / 2, z, _lacet, _tangage);
    }

    private void AuSol(Atelier a)
    {
        if (a.Choix.Count == 0 || a.Boite(a.Choix) is not { } b) return;
        var depuis = new Vector3((b.Bas.X + b.Haut.X) / 2, MathF.Min(b.Haut.Y, b.Bas.Y + 1), (b.Bas.Z + b.Haut.Z) / 2);
        a.CommencerGeste(false); // l'objet quitte le decor : on ne se pose pas sur soi-meme
        if (_moteur.ARanger) _moteur.RangerMaintenant();
        if (_moteur.Sonder(depuis) is not { } d) { a.FinirGeste(false); Dire("Rien sous cet objet."); return; }
        a.Gester(Geste.De(depuis) with { Deplace = new(0, depuis.Y - d - b.Bas.Y, 0) }); a.FinirGeste(true);
    }

    private void Centrer(Atelier a)
    {
        if (a.Boite(a.Choix) is not { } b) return;
        Voler((b.Bas + b.Haut) / 2 - Avant * MathF.Max(1, (b.Haut - b.Bas).Length() / 2) * 2.2f, _lacet, _tangage);
    }

    // ---------------------------------------------------------------- panneaux

    private bool Onglet(string nom)
    {
        var drapeaux = _ongletVoulu == nom ? ImGuiTabItemFlags.SetSelected : 0; if (drapeaux != 0) _ongletVoulu = "";
        fixed (byte* p = System.Text.Encoding.UTF8.GetBytes(nom + "\0")) return ImGuiNative.igBeginTabItem(p, null, drapeaux) != 0;
    }

    private void Gauche(float h)
    {
        ImGui.SetNextWindowPos(new(E(10), E(10)), ImGuiCond.Always); ImGui.SetNextWindowSize(new(E(300), h - E(60)), ImGuiCond.Always);
        ImGui.Begin("##gauche", ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoTitleBar);
        if (ImGui.BeginTabBar("##g"))
        {
            if (Onglet("Lieux")) { Lieux(); ImGui.EndTabItem(); }
            if (Onglet("Objets à placer")) { Bibliotheque(); ImGui.EndTabItem(); }
            ImGui.EndTabBar();
        }
        ImGui.End();
    }

    private void PanneauDroit(float w, float h)
    {
        ImGui.SetNextWindowPos(new(w - E(310), E(10)), ImGuiCond.Always); ImGui.SetNextWindowSize(new(E(300), h - E(60)), ImGuiCond.Always);
        ImGui.Begin("##droite", ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoTitleBar);
        if (ImGui.BeginTabBar("##d"))
        {
            if (Onglet("Objet")) { ImGui.BeginChild("##o"); Proprietes(); ImGui.EndChild(); ImGui.EndTabItem(); }
            if (Onglet("Ma carte")) { MaCarte(); ImGui.EndTabItem(); }
            if (Onglet("Affichage")) { ImGui.BeginChild("##a"); Affichage(); ImGui.EndChild(); ImGui.EndTabItem(); }
            ImGui.EndTabBar();
        }
        ImGui.End();
    }

    private bool Bouton(string nom, bool actif, string aide, bool possible = true)
    {
        if (actif) { ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(.227f, .184f, .125f, 1)); ImGui.PushStyleColor(ImGuiCol.Text, Vif); }
        if (!possible) ImGui.BeginDisabled();
        var clic = ImGui.Button(nom);
        if (!possible) ImGui.EndDisabled();
        if (actif) ImGui.PopStyleColor(2);
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.DelayNormal | ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(aide);
        ImGui.SameLine(0, E(3));
        return clic;
    }
    private void Filet() { ImGui.SameLine(0, E(8)); var p = ImGui.GetCursorScreenPos(); ImGui.GetWindowDrawList().AddLine(p + new Vector2(0, E(3)), p + new Vector2(0, ImGui.GetFrameHeight() - E(3)), ImGui.GetColorU32(ImGuiCol.Border)); ImGui.SetCursorPosX(ImGui.GetCursorPosX() + E(8)); }

    private string _nomNouveau = ""; private List<(string Nom, DateTime Date)> _liste = [];
    private void Outils(float w)
    {
        if (_atelier is not { } a) return;
        var large = MathF.Max(E(260), w - E(640)); var (p, marge) = (_poignees, ImGui.GetStyle().FramePadding.X * 2 + E(3));
        ImGui.SetNextWindowPos(new(E(320), E(10)), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(E(8), E(6)));
        ImGui.Begin("##outils", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoScrollbar);
        ImGui.PopStyleVar();
        float L(params string[] l) => l.Sum(x => ImGui.CalcTextSize(x).X + marge);
        // Chaque groupe passe a la ligne s'il ne tient plus : rien n'est cache sur un petit ecran.
        void Groupe(float place) { if (ImGui.GetCursorPosX() + E(16) + place > large - E(8)) ImGui.NewLine(); else Filet(); }
        string[] noms = ["Choisir", "Déplacer", "Tourner", "Agrandir"]; string[] aides = ["Choisir sans poignées (V)", "Déplacer (1)", "Tourner (2)", "Agrandir (3)"];
        for (var i = 0; i < 4; i++) if (Bouton(noms[i], p.Outil == (Outil) i, aides[i])) p.Outil = (Outil) i;
        Groupe(L("Global", "Local"));
        if (Bouton("Global", !p.Local, "Les flèches suivent le monde (L)") && p.Local) Basculer();
        if (Bouton("Local", p.Local, "Les flèches suivent l'objet (L)") && !p.Local) Basculer();
        Groupe(L("Aimant") + E(125));
        if (Bouton("Aimant", p.Aimant, "Avancer par pas (M)")) p.Aimant = !p.Aimant;
        ImGui.SetNextItemWidth(E(122)); if (ImGui.Combo("##pas", ref p.Pas, string.Concat(Poignees.TousLesPas.Select(x => x.Nom + "\0")))) { p.Aimant = true; _p.Pas = p.Pas; }
        ImGui.SameLine(0, E(3)); Groupe(E(250));
        ImGui.AlignTextToFramePadding(); ImGui.TextColored(Doux, "Un clic prend"); ImGui.SameLine(0, E(6)); ImGui.SetNextItemWidth(E(150)); ImGui.Combo("##portee", ref _portee, string.Concat(Portees.Select(x => x.Nom + "\0")));
        ImGui.SameLine(0, E(3)); Groupe(L("Annuler", "Rétablir"));
        if (Bouton("Annuler", false, "Ctrl+Z", a.PeutAnnuler)) Essayer(a.Annuler);
        if (Bouton("Rétablir", false, "Ctrl+Y", a.PeutRefaire)) Essayer(a.Refaire);
        var titre = a.Nom is null ? "Nouvelle carte" : a.Nom == Atelier.Brouillon ? "Brouillon" : a.Nom;
        Groupe(L($"Carte : {titre} •"));
        if (ImGui.Button($"Carte : {titre}{(a.AGarder ? " •" : "")}###projet")) { _liste = _projets.Liste(); _nomNouveau = a.Nom is null or Atelier.Brouillon ? "" : a.Nom; ImGui.OpenPopup("projet"); }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.DelayNormal)) ImGui.SetTooltip("Ta carte : en ouvrir une autre, lui donner un nom, en commencer une.\nTout s'enregistre tout seul.");
        if (ImGui.BeginPopup("projet"))
        {
            ImGui.TextColored(Doux, "Mes cartes");
            foreach (var (nom, date) in _liste.Take(30)) if (ImGui.Selectable($"{(nom == Atelier.Brouillon ? "Brouillon" : nom)}   {date:dd/MM HH:mm}##{nom}", nom == a.Nom) && nom != a.Nom) { Essayer(() => { a.Ouvrir(nom); _p.Projet = nom; if (a.Modifs.Count > 0) AllerAMaCarte(a); }); }
            ImGui.Separator();
            ImGui.SetNextItemWidth(E(200)); ImGui.InputTextWithHint("##nom", "nom-de-ma-carte", ref _nomNouveau, 40);
            if (ImGui.Button(a.Nom is null or Atelier.Brouillon ? "Lui donner ce nom" : "Enregistrer sous ce nom")) Essayer(() => { a.Renommer(_nomNouveau); _p.Projet = _nomNouveau; ImGui.CloseCurrentPopup(); });
            if (ImGui.Selectable("Nouvelle carte")) Essayer(() => { a.Nouvelle(); _p.Projet = ""; });
            ImGui.Separator(); ImGui.PushFont(_panneaux.Petit); ImGui.TextColored(Doux, "Envoi au serveur, scènes et personnages :\ndans l'éditeur (Atelier-de-carte.bat), sur la même carte."); ImGui.PopFont();
            ImGui.EndPopup();
        }
        ImGui.End();
    }

    private void AllerAMaCarte(Atelier a)
    {
        var l = a.Modifs.Where(e => !e.Masque || e.Cle is not null).Select(e => Chargeur.Instancier(e.T).P).ToList(); if (l.Count == 0) return;
        // La ou il y en a le plus : une carte peut avoir des morceaux eloignes.
        var p = l.GroupBy(v => ((int) MathF.Floor(v.X / 60), (int) MathF.Floor(v.Z / 60))).MaxBy(g => g.Count())!.Aggregate(Vector3.Zero, (s, v) => s + v) / l.GroupBy(v => ((int) MathF.Floor(v.X / 60), (int) MathF.Floor(v.Z / 60))).Max(g => g.Count());
        Voler(p + new Vector3(-14, 10, -14), MathF.Atan2(-14, -14), -.46f);
    }

    private double? Champ(string nom, double v, uint couleur, string format, float large)
    {
        var p = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddRectFilled(p, p + new Vector2(E(3), ImGui.GetFrameHeight()), couleur, E(2)); ImGui.SetCursorPosX(ImGui.GetCursorPosX() + E(4));
        ImGui.SetNextItemWidth(large - E(4)); var x = Math.Abs(v) < 5e-4 ? 0 : v; ImGui.InputDouble(nom, ref x, 0, 0, format);
        var fini = ImGui.IsItemDeactivatedAfterEdit(); if (ImGui.IsItemHovered(ImGuiHoveredFlags.DelayNormal)) ImGui.SetTooltip(nom[2..]);
        ImGui.SameLine(0, E(6));
        return fini && double.IsFinite(x) ? x : null;
    }
    private (int, double?) Trois(string[] noms, double[] v, uint[] c, string format) { var r = (-1, (double?) null); var large = (ImGui.GetContentRegionAvail().X - E(12)) / 3; for (var i = 0; i < 3; i++) if (Champ("##" + noms[i], v[i], c[i], format, large) is { } x) r = (i, x); ImGui.NewLine(); return r; }

    private void Proprietes()
    {
        if (_atelier is not { } a) return;
        void Titre(string t) { ImGui.Spacing(); ImGui.TextColored(Doux, t); }
        if (a.Choix.Count == 0)
        {
            ImGui.PushTextWrapPos(0); ImGui.Spacing(); ImGui.TextColored(Doux, "Rien de choisi."); ImGui.Spacing();
            ImGui.TextUnformatted("Clique sur un objet, ou trace un cadre avec le clic gauche. Le menu « Un clic prend », en haut, dit ce qui suit : l'objet seul, ce qui le touche, ou le lieu entier."); ImGui.PopTextWrapPos(); return;
        }
        var seul = a.Choix.Count == 1 ? a.Fiche(a.Choix[0]) : null;
        ImGui.PushFont(_panneaux.Gras); ImGui.PushTextWrapPos(0); ImGui.TextUnformatted(seul is not null ? seul.Nom : Pluriel(a.Choix.Count, "objet") + " choisis"); ImGui.PopTextWrapPos(); ImGui.PopFont();
        if (seul is not null) { ImGui.PushFont(_panneaux.Petit); ImGui.TextColored(Doux, seul.Cle is null ? "Ajouté par toi" : Repertoire.NomCourt(seul.N)); ImGui.PopFont(); }
        ImGui.Spacing();
        var moitie = (ImGui.GetContentRegionAvail().X - E(6)) / 2;
        bool B(string nom, string aide, bool suite) { var c = ImGui.Button(nom, new(moitie, 0)); if (ImGui.IsItemHovered(ImGuiHoveredFlags.DelayNormal)) ImGui.SetTooltip(aide); if (suite) ImGui.SameLine(0, E(6)); return c; }
        var ajouts = a.Choix.All(id => a.Fiche(id)?.Cle is null);
        if (B(ajouts ? "Supprimer" : "Masquer en jeu", "Suppr", true)) { Essayer(() => Supprimer(a)); return; }
        if (B("Dupliquer", "Ctrl+D", false)) { Essayer(() => a.Dupliquer(Vector3.UnitX)); return; }
        if (B("Poser au sol", "G", true)) { Essayer(() => AuSol(a)); return; }
        if (B("Centrer la vue", "F", false)) Centrer(a);
        var modifies = a.Modifs.Where(e => e.Cle is not null && a.EstChoisi(e.Id)).Select(e => e.Id).ToList();
        if (modifies.Count > 0 && ImGui.Button("Remettre d'origine", new(-1, 0))) { Essayer(() => a.Restaurer(modifies)); return; }

        if (seul is { Mobile: true })
        {
            uint[] xyz = [0xff4c57e5, 0xff5cb262, 0xffee9352], pyr = [0xff5cb262, 0xffee9352, 0xff4c57e5];
            var i = Chargeur.Instancier(seul.T); var q = Angles.De(seul.T);
            Titre("Position (cm)");
            if (Trois(["X", "Y", "Z (hauteur)"], [seul.T[0], seul.T[1], seul.T[2]], xyz, "%.1f") is (>= 0 and var k, { } v)) { var d = (float) ((v - seul.T[k]) / 100); a.Appliquer(Geste.De(i.P) with { Deplace = k == 0 ? new(d, 0, 0) : k == 1 ? new(0, 0, d) : new(0, d, 0) }); }
            Titre("Rotation (degrés) : Pitch, Yaw, Roll");
            if (Trois(["Pitch", "Yaw", "Roll"], [q.Pitch, q.Yaw, q.Roll], pyr, "%.2f") is (>= 0 and var k2, { } v2))
            {
                var n = Angles.Vers(k2 == 0 ? v2 : q.Pitch, k2 == 1 ? v2 : q.Yaw, k2 == 2 ? v2 : q.Roll); var neuf = new Quaternion((float) n[0], (float) n[2], (float) n[1], (float) -n[3]);
                a.Appliquer(Geste.De(i.P) with { Tourne = Quaternion.Normalize(neuf * Quaternion.Conjugate(i.Q)) });
            }
            Titre("Taille");
            if (Trois(["Taille X", "Taille Y", "Taille Z"], [seul.T[7], seul.T[8], seul.T[9]], xyz, "%.3f") is (>= 0 and var k3, { } v3) && Math.Abs(v3) is >= .001 and <= 1000 && seul.T[7 + k3] != 0)
            { var f = (float) (v3 / seul.T[7 + k3]); a.Appliquer(Geste.De(i.P) with { Agrandi = k3 == 0 ? new(f, 1, 1) : k3 == 1 ? new(1, 1, f) : new(1, f, 1), Axes = i.Q }); }
            ImGui.Spacing();
            if (!seul.Vivant) { var bloque = seul.Collision; if (ImGui.Checkbox("Bloque les joueurs", ref bloque)) a.Editer(seul.Id, e => e.Collision = bloque); }
            if (a.Modifs.Any(e => e.Id == seul.Id)) { ImGui.AlignTextToFramePadding(); ImGui.TextColored(Doux, "Couche"); ImGui.SameLine(E(80)); ImGui.SetNextItemWidth(-1); var couche = seul.Couche; ImGui.InputText("##couche", ref couche, 40); if (ImGui.IsItemDeactivatedAfterEdit()) a.Editer(seul.Id, e => e.Couche = couche.Trim() is { Length: > 0 } c ? c : "Base"); }
        }
        if (seul is not null && seul.N != "")
        {
            Titre("Prendre plus large");
            foreach (var (cle, nom) in Portees.Skip(1)) if (ImGui.Selectable(char.ToUpper(nom[0]) + nom[1..])) { var id = seul.Id; Essayer(() => a.Choisir(a.Etendre(id, cle))); }
        }
        if (seul is not null)
        {
            Titre("Modèle"); ImGui.PushFont(_panneaux.Petit); ImGui.PushTextWrapPos(0);
            foreach (var m in seul.Morceaux().Select(x => x.Modele).Distinct().Take(12)) ImGui.TextUnformatted(Atelier.NomDe(m));
            if (seul.Vivant || seul.Brut?["porte"] is not null || seul.Brut?["verrou"] is not null || seul.Brut?["plus"] is not null) ImGui.TextColored(Vif, "Ses réglages de jeu (porte, personnage, lumière…) se font dans l'éditeur. Ils sont gardés.");
            ImGui.PopTextWrapPos(); ImGui.PopFont();
            if (seul.Modele != "" && ImGui.Button("Placer un autre pareil", new(-1, 0))) a.Presenter(seul.Modele);
        }
    }

    private string _filtre = "";
    private void MaCarte()
    {
        if (_atelier is not { } a) return;
        ImGui.SetNextItemWidth(-1); ImGui.InputTextWithHint("##filtre", "Filtrer par nom", ref _filtre, 60);
        if (a.Modifs.Count > 0 && ImGui.Button("Aller à ma carte", new(-1, 0))) AllerAMaCarte(a);
        ImGui.BeginChild("##modifs");
        if (a.Scenes > 0) { ImGui.PushTextWrapPos(0); ImGui.TextColored(Vif, $"{Pluriel(a.Scenes, "scène")} dans cette carte : ce qu'{(a.Scenes > 1 ? "elles contiennent" : "elle contient")} se voit et se règle dans l'éditeur pour l'instant. Tout est gardé."); ImGui.PopTextWrapPos(); ImGui.Spacing(); }
        if (a.Modifs.Count == 0) { ImGui.PushTextWrapPos(0); ImGui.TextColored(Doux, "Rien de changé pour le moment. Choisis un objet du jeu et déplace-le, ou pose-en un depuis « Objets à placer »."); ImGui.PopTextWrapPos(); }
        foreach (var (titre, l) in new[] { ("Placés", a.Modifs.Where(e => e.Cle is null && !e.Masque)), ("Modifiés", a.Modifs.Where(e => e.Cle is not null && !e.Masque)), ("Masqués", a.Modifs.Where(e => e.Cle is not null && e.Masque)) })
        {
            var tous = l.Where(e => _filtre == "" || e.Nom.Contains(_filtre, StringComparison.OrdinalIgnoreCase)).Reverse().ToList(); if (tous.Count == 0) continue;
            ImGui.PushFont(_panneaux.Gras); var ouvert = ImGui.CollapsingHeader($"{titre} ({tous.Count})###{titre}", ImGuiTreeNodeFlags.DefaultOpen); ImGui.PopFont();
            if (!ouvert) continue;
            foreach (var e in tous.Take(300))
            {
                ImGui.PushID(e.Id);
                if (e.Masque) { if (ImGui.SmallButton("Montrer")) { Essayer(() => a.Restaurer([e.Id])); ImGui.PopID(); break; } ImGui.SameLine(); }
                if (ImGui.Selectable(e.Nom, a.EstChoisi(e.Id)))
                {
                    if (e.Masque) { var p = Chargeur.Instancier(e.T).P; Voler(p + new Vector3(-5, 4, -5), MathF.Atan2(-5, -5), -.5f); }
                    else { a.Choisir([e.Id]); Centrer(a); }
                }
                ImGui.PopID();
            }
            if (tous.Count > 300) ImGui.TextColored(Doux, $"{tous.Count - 300} de plus : filtre par nom.");
        }
        ImGui.EndChild();
    }

    // ---------------------------------------------------------------- bibliotheque

    private string _cherche = "", _chercheFaite = "?"; private int _genre; private bool _dansLeJeu = true; private volatile List<string> _trouves = []; private volatile int _totalModeles; private volatile string _noteBiblio = ""; private Explorateur? _explorateur; private double _chercheA;
    private void Bibliotheque()
    {
        if (_atelier is not { } a) return;
        ImGui.SetNextItemWidth(-1); ImGui.InputTextWithHint("##cherche", "table, lanterne, wall…", ref _cherche, 80);
        ImGui.SetNextItemWidth(-1); ImGui.Combo("##genre", ref _genre, "Décor\0Objets animés\0");
        ImGui.Checkbox("Seulement ce que le jeu place", ref _dansLeJeu); if (ImGui.IsItemHovered(ImGuiHoveredFlags.DelayNormal)) ImGui.SetTooltip("Écarte les modèles qui ne servent nulle part dans le jeu.");
        var cle = $"{_cherche}|{_genre}|{_dansLeJeu}|{_noteBiblio}"; var t = ImGui.GetTime();
        if (cle != _chercheFaite && t > _chercheA) { _chercheFaite = cle; _chercheA = t + .25; Chercher(_cherche, _genre, _dansLeJeu); }
        ImGui.TextColored(Doux, _noteBiblio != "" ? _noteBiblio : _totalModeles > _trouves.Count ? $"{_totalModeles:N0} modèles, les {_trouves.Count} premiers".Replace(',', ' ') : Pluriel(_totalModeles, "modèle"));
        ImGui.BeginChild("##modeles");
        var l = _trouves; var c = new ImGuiListClipperPtr(ImGuiNative.ImGuiListClipper_ImGuiListClipper()); c.Begin(l.Count);
        while (c.Step())
            for (var i = c.DisplayStart; i < c.DisplayEnd; i++)
            {
                if (ImGui.Selectable($"{Regex.Replace(Atelier.NomDe(l[i]), "^(SM|SK)_", "").Replace('_', ' ')}##{l[i]}", a.Fantome?.Modele == l[i])) { var m = l[i]; Essayer(() => a.Presenter(m)); }
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.DelayShort)) { var e = _jeu!.Emprise(l[i]); ImGui.SetTooltip($"{l[i][..l[i].LastIndexOf('.')]}{(e is { } b ? $"\n{b.Demi.X / 50:0.0} x {b.Demi.Y / 50:0.0} m, {b.Demi.Z / 50:0.0} m de haut" : "")}\nClique, puis pose-le dans la vue."); }
            }
        c.End(); ImGuiNative.ImGuiListClipper_destroy(c.NativePtr);
        ImGui.EndChild();
    }

    private void Chercher(string texte, int genre, bool places) => Task.Run(() =>
    {
        try
        {
            lock (_jeu!)
            {
                _explorateur ??= new Explorateur(_jeu, _rep!);
                var pose = places ? _explorateur.Poses() : null;
                _noteBiblio = places && pose is null ? "Relevé des modèles du jeu…" : "";
                var mots = texte.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var l = _jeu.Fiches(genre == 1 ? "SK_" : "SM_").Where(c => mots.All(m => c.Contains(m, StringComparison.OrdinalIgnoreCase)) && (pose is null || pose(c))).OrderBy(Atelier.NomDe, StringComparer.OrdinalIgnoreCase).ToList();
                (_totalModeles, _trouves) = (l.Count, l.Count > 3000 ? l[..3000] : l);
            }
            if (_noteBiblio != "") { Thread.Sleep(500); _chercheFaite = "?"; }
        }
        catch (Exception e) { Serilog.Log.Warning(e, "Bibliotheque"); _noteBiblio = ""; }
    });
}
