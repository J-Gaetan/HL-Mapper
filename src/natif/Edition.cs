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
    

    private void OuvrirAtelier()
    {
        var projets = new Projets(r.Sortie);
        _atelier = new Atelier(_jeu!, _rep!, _chargeur!, _moteur, projets); _projets = projets; _vignettes = new Vignettes(_jeu!, new Modeles(_jeu!), new Matieres(_jeu!), new Textures(new Matieres(_jeu!)), r.Sortie);
        _atelier.Dire += Dire; _atelier.Devant = Devant;
        _service = Serveur.PourApplication(r, _jeu!, _rep!);
        _atelier.Figurer = (id, corps, tenue) => { var f = _service.Demander("figure", null, ("id", id), ("corps", corps), ("tenue", tenue))!.AsObject(); return ([.. f["modeles"]!.AsArray().Select(m => m!.GetValue<string>())], f.T("tete")?.Select(v => (float) v).ToArray(), f.B("exact")); };
        _poignees.Local = _p.Local; _poignees.Pas = Math.Clamp(_p.Pas, 0, Poignees.TousLesPas.Length - 1);
        if (_sansProjet) return;
        var nom = _p.Projet != "" && projets.Marque(_p.Projet) != "" ? _p.Projet : projets.Liste().FirstOrDefault().Nom;
        if (nom is not null) Essayer(() => _atelier.Ouvrir(nom));
    }
    private Serveur _service = null!; private Projets _projets = null!; private bool _sansProjet;

    private void Essayer(Action f)
    {
        try { f(); }
        catch (Exception e) when (e is Probleme or IOException or System.Text.Json.JsonException or InvalidOperationException or InvalidDataException) { Serilog.Log.Warning(e, "Edition"); Dire(e.Message); }
    }

    // ---------------------------------------------------------------- souris et clavier

    private (int X, int Y) Pixel(Vector2 s)
    {
        var io = ImGui.GetIO();
        return ((int) ((s.X - _zone.X) * io.DisplayFramebufferScale.X), (int) ((_zone.Y + _zone.W - 1 - s.Y) * io.DisplayFramebufferScale.Y));
    }

    private void Edition(double t)
    {
        if (_atelier is not { } a) return;
        var (w, h) = (_zone.Z, _zone.W); var io = ImGui.GetIO(); var fond = ImGui.GetBackgroundDrawList(); var dehors = !io.WantCaptureMouse && !_regarde && _mesure is null && DansLaVue(io.MousePos);
        fond.PushClipRect(new(_zone.X, _zone.Y), new(_zone.X + w, _zone.Y + h)); Editer(a, fond, io, w, h, dehors, t); fond.PopClipRect();
    }
    private bool DansLaVue(Vector2 s) => s.X >= _zone.X && s.Y >= _zone.Y && s.X < _zone.X + _zone.Z && s.Y < _zone.Y + _zone.W;
    private void Editer(Atelier a, ImDrawListPtr fond, ImGuiIOPtr io, float w, float h, bool dehors, double t)
    {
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
        if (a.Trace is not null) { TracerTrajet(a, fond, io, dehors); return; }
        if (a.Choix.Count > 0 && !a.EnLecture && Pivot(a) is { } pivot)
        {
            var etat = _poignees.Montrer(fond, pivot.Ou, pivot.Axes, _moteur.VueProjection(_lacet, _tangage, (int) w, (int) h), _oeil, _lacet, _tangage, _moteur.Fov, new(w, h), new(_zone.X, _zone.Y), _panneaux.Echelle, dehors && _cadre is null);
            surPoignee = _poignees.Vise || _poignees.Tenu;
            if (etat == 1) a.CommencerGeste(io.KeyShift);
            else if (etat == 2) a.Gester(_poignees.Courant);
            else if (etat == 3) a.FinirGeste(true);
        }
        Etiqueter(a, fond); DessinerLimites(); DessinerReperes();
        if (dehors && !surPoignee && _reperesEcran.Count > 0 && ImGui.IsMouseClicked(ImGuiMouseButton.Left) && _reperesEcran.LastOrDefault(q => (q.S - io.MousePos).Length() < E(11)) is { R: not null } rep) { a.Choisir([]); _repereChoisi = rep.R; return; }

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
    }

    private void PrendreCadre(Atelier a, Vector2 de, Vector2 vers, bool ajouter)
    {
        var (h, b) = (Vector2.Min(de, vers), Vector2.Max(de, vers)); var (x0, y1) = Pixel(h); var (x1, y0) = Pixel(b);
        var (l, _) = _moteur.Reconnaitre(x0, y0, Math.Max(1, x1 - x0), Math.Max(1, y1 - y0), _oeil, _lacet, _tangage, false);
        var vus = new HashSet<uint>(); var avant = uint.MaxValue; foreach (var v in l) if (v != avant) { avant = v; if (v != uint.MaxValue) vus.Add(v); }
        var io = ImGui.GetIO(); var vue = Cadrage();
        // Visible dans le cadre, et son milieu dedans : un grand mur qui depasse ne suit pas.
        var pris = vus.Select(a.Qui).Where(id => id is not null).Distinct().Where(id => a.Boite([id!]) is { } q && Projeter(vue, (q.Bas + q.Haut) / 2) is { } p && p.X >= h.X && p.X <= b.X && p.Y >= h.Y && p.Y <= b.Y).Select(id => id!).ToList();
        pris.AddRange(_reperes.Where(q => q.P.X >= h.X && q.P.X <= b.X && q.P.Y >= h.Y && q.P.Y <= b.Y).Select(q => q.Id));
        a.Choisir(ajouter ? a.Choix.Concat(pris).ToList() : pris);
        if (pris.Count > 0) { Dire($"{Pluriel(a.Choix.Count, "objet")} choisi{(a.Choix.Count > 1 ? "s" : "")}"); }
    }
    private Matrix4x4 Cadrage() => _moteur.VueProjection(_lacet, _tangage, (int) _zone.Z, (int) _zone.W);
    private Vector2? Projeter(Matrix4x4 vue, Vector3 p) { var v = Vector4.Transform(new Vector4(p - _oeil, 1), vue); return v.W < .05f ? null : new(_zone.X + (v.X / v.W * .5f + .5f) * _zone.Z, _zone.Y + (.5f - v.Y / v.W * .5f) * _zone.W); }

    private readonly List<(Vector2 P, string Id)> _reperes = [];
    /// <summary>Le nom des elements vivants proches : leur silhouette ne dit pas tout.</summary>
    private void Etiqueter(Atelier a, ImDrawListPtr d)
    {
        _reperes.Clear(); if (!_moteur.Familles[FamilleVivants]) return;
        var vue = Cadrage();
        foreach (var e in a.Modifs)
        {
            if (!e.Vivant || e.Masque) continue;
            var genre = e.Vif.S("genre"); var haut = genre is "personnage" or "ennemi" ? 2f : genre is "zone" or "mur" ? (float) Math.Abs(e.T[9]) + .15f : genre == "creature" ? 1.2f : .35f;
            var p = Chargeur.Instancier(e.T).P + new Vector3(0, haut, 0); var loin = (p - _oeil).Length(); if (loin > 90 || Projeter(vue, p) is not { } s) continue;
            var nom = e.Nom; var t = ImGui.CalcTextSize(nom); var ici = a.EstChoisi(e.Id); var q = new Vector2(s.X - t.X / 2, s.Y - t.Y);
            d.AddRectFilled(q - new Vector2(E(5), E(1)), q + t + new Vector2(E(5), E(1)), 0xb0121517, E(4)); d.AddText(q, ici ? 0xff459addu : 0xffe4e7e9u, nom);
            _reperes.Add((q + t / 2, e.Id));
        }
    }

    // ---------------------------------------------------------------- trajet a la souris

    /// <summary>Clic au sol : un point de plus. Glisser un point : il bouge.</summary>
    private void TracerTrajet(Atelier a, ImDrawListPtr d, ImGuiIOPtr io, bool dehors)
    {
        Etiqueter(a, d);
        if (a.Modifs.FirstOrDefault(e => e.Id == a.Trace) is not { } e) { a.Tracer(null); return; }
        var vue = Cadrage(); var l = Atelier.Absolus(e); var pris = -1;
        for (var i = 1; i < l.Count; i++)
            if (Projeter(vue, EnScene(l[i]) + new Vector3(0, .12f, 0)) is { } s) { var vise = (io.MousePos - s).Length() < 12 * _panneaux.Echelle; if (vise && dehors) pris = i - 1; d.AddCircle(s, E(vise ? 12 : 9), 0xff20b0ff, 0, E(2)); }
        Vector3? Sol() { var (x, y) = Pixel(io.MousePos); var (_, z) = _moteur.Reconnaitre(x, y, 1, 1, _oeil, _lacet, _tangage, false); return z <= 0 ? null : _oeil + _moteur.Point(x, y, z, _lacet, _tangage); }
        if (a.PointSaisi) { if (ImGui.IsMouseDown(ImGuiMouseButton.Left)) { if (Sol() is { } p) a.GlisserPoint(p); } else Essayer(a.LacherPoint); return; }
        if (!dehors || !ImGui.IsMouseClicked(ImGuiMouseButton.Left)) return;
        if (pris >= 0) a.SaisirPoint(pris); else if (Sol() is { } q) Essayer(() => a.AjouterPointTrajet(q)); else Dire("Clique sur le sol, ou sur un objet.");
    }
    private static Vector3 EnScene(double[] p) => new((float) (p[0] / 100), (float) (p[2] / 100), (float) (p[1] / 100));

    /// <summary>Trajets de tous, portee de ce qui est choisi, etincelles de la scene : ce qui s'ajoute au decor pour cette image.</summary>
    private void AjouterTraits()
    {
        var m = _moteur; m.Traits.Clear(); if (_atelier is not { } a) return;
        if (m.Familles[FamilleVivants])
            foreach (var e in a.Modifs)
            {
                if (!e.Vivant || e.Masque) continue;
                var ici = a.EstChoisi(e.Id) || a.Trace == e.Id;
                if (Atelier.PointsDuTrajet(e).Count > 0)
                {
                    var l = Atelier.Absolus(e).Select(p => EnScene(p) + new Vector3(0, .12f, 0)).ToList(); if ((l[0] - _oeil).Length() > 400) continue; var c = ici ? new Vector4(.06f, .75f, .62f, 1) : new(.24f, .44f, .82f, .75f);
                    for (var i = 1; i < l.Count; i++) m.Ligne(l[i - 1], l[i], c, ici ? 3 : 2, ici); if (e.Vif.O("trajet").S("boucle") == "loop") m.Ligne(l[^1], l[0], c, ici ? 3 : 2, ici);
                    if (ici) foreach (var p in l.Skip(1)) m.Pastille(p, a.Trace == e.Id ? new(1, .69f, .13f, 1) : new(.06f, .75f, .62f, 1), a.Trace == e.Id ? 8 : 5);
                }
                if (a.EstChoisi(e.Id) && e.Vif.S("genre") is "lumiere" or "son")
                {
                    var p = Chargeur.Instancier(e.T).P; var r = (float) e.Vif.D("portee") / 100; var c = e.Vif.S("genre") == "son" ? new Vector4(.25f, .5f, .71f, .6f) : new(.88f, .65f, .15f, .6f);
                    for (var axe = 0; axe < 3; axe++) for (var i = 0; i < 48; i++) { Vector3 P(int k) { var (u, w) = (MathF.Cos(k * MathF.PI / 24) * r, MathF.Sin(k * MathF.PI / 24) * r); return p + (axe == 0 ? new(u, w, 0) : axe == 1 ? new(0, u, w) : new Vector3(u, 0, w)); } m.Ligne(P(i), P(i + 1), c, 1.5f); }
                }
            }
        foreach (var (genre, p, age, duree, echelle, graine) in a.EffetsVus()) Etincelles.Montrer(m, genre, p, age, duree, echelle, graine);
        m.Lampes = [.. LampesDeLaVue(a)];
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
                    case 'S': Enregistrer(); break;
                    case 'O': OuvrirProjets(); break;
                    default: fait = false; break;
                }
            else if (a.Trace is not null && k is 256 or 257 or 335) a.Tracer(null);
            else if (k == 256 && _dessus is not null && a.Fantome is null && !a.EnGeste && a.Choix.Count == 0) VueDeDessus();
            else if (k == 256 && (a.Fantome is not null || a.EnGeste || a.Choix.Count > 0))
            {
                if (a.Fantome is not null) a.Presenter(null); else if (a.EnGeste) { _poignees.Lacher(); a.FinirGeste(false); } else a.Choisir([]);
            }
            else if (k is 261 or 259) { if (a.Trace is { } id) a.RetirerPointTrajet(id); else if (!a.EffacerVisee()) Supprimer(a); }
            else if (k == 32 && a.Courant is not null) a.JouerDepuisIci();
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
        var k0 = ImGui.GetIO().DisplayFramebufferScale; var (w, h) = ((int) (_zone.Z * k0.X), (int) (_zone.W * k0.Y)); var (_, z) = _moteur.Reconnaitre(w / 2, h / 2, 1, 1, _oeil, _lacet, _tangage, false);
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
}
