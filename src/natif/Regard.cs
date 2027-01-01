using System.Numerics;
using System.Text.Json.Nodes;
using ImGuiNET;

namespace HLExtracteur.Natif;

/// <summary>Facons de regarder : coupe des plafonds, vue de dessus, promenade a pied, heure du jour, lampes et reperes du jeu.</summary>
public sealed unsafe partial class Application
{
    private const float Tete = 1.7f;
    private float _solCoupe; private (Vector3 P, float L, float T, float? Coupe)? _dessus; private bool _aPied, _auSolPied, _sautPied; private float _chutePied;
    private bool _heureVoulue, _lampesDuJeu; private float _heure = 14;

    private float SolSous() => _moteur.Sonder(_oeil) is { } d and < 200 ? _oeil.Y - d : _oeil.Y - Tete;
    private void VueDeDessus()
    {
        if (_aPied) Marcher(false);
        if (_dessus is { } v) { (_oeil, _lacet, _tangage, _moteur.Coupe, _vol, _dessus) = (v.P, v.L, v.T, v.Coupe, null, null); return; }
        var avant = (_oeil, _lacet, _tangage, _moteur.Coupe); _solCoupe = SolSous(); var plafond = _moteur.Distance(_oeil, 0, MathF.PI / 2 - 1e-3f) is { } h and < 40 ? h : (float?) null;
        if (plafond is { } p) _moteur.Coupe = MathF.Min(_solCoupe + 2.6f, _oeil.Y + p - .05f); _vol = null; (_oeil.Y, _tangage, _dessus) = (_solCoupe + (plafond is null ? 45 : 16), -1.5499f, avant);
    }
    private void Marcher(bool oui) { if (oui && _dessus is not null) VueDeDessus(); _aPied = oui; if (!oui) return; (_vol, _chutePied, _oeil.Y) = (null, 0, SolSous() + Tete); Dire("À pied : Z Q S D pour marcher, Maj pour courir, Espace pour sauter, P pour revenir au vol."); }
    /// <summary>Un pas de marche. dir : ce que demandent les touches, a plat.</summary>
    private void Pas(Vector3 dir, bool vite, bool saut, float dt)
    {
        bool Libre(Vector3 d, float l) { var lacet = MathF.Atan2(-d.X, -d.Z); foreach (var h in new[] { .45f, 1.3f }) if (_moteur.Distance(_oeil with { Y = _oeil.Y - Tete + h }, lacet, 0) is { } x && x < l + .35f) return false; return true; }
        if (dir.LengthSquared() > 1e-6f) { dir = Vector3.Normalize(dir); var l = (vite ? 8 : 4) * dt; if (Libre(dir, l)) _oeil += dir * l; else if (MathF.Abs(dir.X) > .05f && Libre(new(MathF.Sign(dir.X), 0, 0), l)) _oeil.X += dir.X * l; else if (MathF.Abs(dir.Z) > .05f && Libre(new(0, 0, MathF.Sign(dir.Z)), l)) _oeil.Z += dir.Z * l; }
        var t = _moteur.Sonder(_oeil with { Y = _oeil.Y - Tete + .75f }); var vide = t is { } v and < 60 ? v - .75f : 99; // hauteur sous les pieds, negative sur une marche
        if (_chutePied <= 0 && vide < .35f) { _oeil.Y -= vide * MathF.Min(1, dt * 14); (_chutePied, _auSolPied) = (0, true); } else { _chutePied -= 9.8f * dt; _auSolPied = false; _oeil.Y += vide < 99 ? MathF.Max(_chutePied * dt, -vide) : 0; }
        if (saut && !_sautPied && _auSolPied) { (_chutePied, _auSolPied) = (4.2f, false); _oeil.Y += .05f; } _sautPied = saut;
    }

    private static readonly (float H, int C)[] Ciels = [(0, 0x0b1220), (5, 0x18223a), (6.5f, 0xd9a184), (8, 0xc3d3dc), (12, 0xc9d6da), (17, 0xcdd2cf), (19, 0xd98a5f), (20.5f, 0x2b2f4a), (22, 0x0b1220), (24, 0x0b1220)];
    private static Vector3 Rvb(int n) => Chargeur.Lineaire(new((n >> 16 & 255) / 255f, (n >> 8 & 255) / 255f, (n & 255) / 255f));
    private void Eclairer()
    {
        var m = _moteur; if (!_heureVoulue) { (m.SoleilVers, m.SoleilCouleur, m.CielCouleur, m.FondBas, m.FondHaut) = (new(60, 100, 35), new Vector3(1, .88f, .70f) * 2.4f, new(1.9f), Moteur.BrumeCouleur, new(.18f, .34f, .52f)); return; }
        var i = Math.Max(1, Array.FindIndex(Ciels, c => c.H >= _heure)); var ((h0, c0), (h1, c1)) = (Ciels[i - 1], Ciels[i]); var fond = Vector3.Lerp(Rvb(c0), Rvb(c1), (_heure - h0) / (h1 - h0)); var a = (_heure - 5.5f) / 14.5f * MathF.PI; var jour = MathF.Max(0, MathF.Sin(a)); var force = MathF.Min(1, jour * 3);
        (m.FondBas, m.FondHaut) = (fond, Vector3.Lerp(fond * .35f, new(.18f, .34f, .52f), force)); m.SoleilVers = new(MathF.Cos(a) * 100, MathF.Max(12, jour * 100), 35); m.SoleilCouleur = Vector3.Lerp(Rvb(0xff9a5a), new(1, .88f, .70f), force) * (.05f + 2.35f * force); m.CielCouleur = Vector3.Lerp(Rvb(0x5f78b0), Rvb(0xe8f1f5), force) * (.6f + 1.3f * force);
    }
    private void PanneauRegard()
    {
        Groupe("Vue"); var coupe = _moteur.Coupe is not null; if (Coche2("Couper au-dessus du sol", ref coupe)) { if (coupe) { _solCoupe = SolSous(); _moteur.Coupe = _solCoupe + 2.6f; } else _moteur.Coupe = null; } Info("Enlève ce qui est au-dessus : pour voir dans une pièce sans son plafond.");
        if (_moteur.Coupe is { } h) { var v = h - _solCoupe; ImGui.SetNextItemWidth(-1); if (ImGui.SliderFloat("##coupe", ref v, .5f, 15, "%.1f m")) _moteur.Coupe = _solCoupe + v; }
        Coche2("Heure du jour", ref _heureVoulue); if (_heureVoulue) { ImGui.SetNextItemWidth(-1); ImGui.SliderFloat("##heure", ref _heure, 0, 24, $"{(int) _heure % 24} h {(int) (_heure % 1 * 60):00}"); }
        Coche2("Lampes du jeu (les 12 plus proches)", ref _lampesDuJeu);
    }

    // ---------------------------------------------------------------- ce que le jeu place sans modele

    private sealed record RepereVu(string Genre, string Classe, string Info, string Cle, string Niveau, double[] T, float[] Forme) { public Vector3 P => Chargeur.Instancier(T).P; }
    private volatile List<RepereVu> _reperesJeu = []; private volatile bool _reperesEnCours; private Vector3 _reperesEn = new(1e9f); private HashSet<string>? _reperesPour; private string _reperesCarte = ""; private double _reperesA; private RepereVu? _repereChoisi; private readonly HashSet<string> _genresVus = [];
    private static readonly (string Cle, string Nom, uint Couleur)[] GenresReperes = [("lumieres", "Lumières", 0xff26a5e0), ("sons", "Sons", 0xffb57f3f), ("effets", "Effets", 0xffb05f9a), ("personnages", "Places de personnages", 0xff6b8f2f), ("creatures", "Créatures", 0xff346a8a), ("ennemis", "Camps et ennemis", 0xff2f40b0), ("butin", "Coffres et collections", 0xff2a79b5), ("missions", "Missions et événements", 0xff865ac2), ("voyage", "Départs et voyages", 0xff9aa34f), ("portes", "Portes", 0xff3a5a7a), ("trajets", "Trajets", 0xffd16f3d), ("zones", "Zones et déclencheurs", 0xff2f7a6b), ("points", "Points nommés", 0xff7f7366)];

    /// <summary>Relit les reperes autour de la camera quand on a bouge. Les fichiers se lisent sur un autre fil.</summary>
    private void SuivreReperes(double t)
    {
        if (!_lampesDuJeu && _genresVus.Count == 0 || _reperesEnCours || t - _reperesA < .7) return; var c = _chargeur!; if ((_reperesEn - _oeil).Length() < 15 && _reperesPour == c.Isoles && _reperesCarte == c.Carte) return; (_reperesA, _reperesEnCours, _reperesEn, _reperesPour, _reperesCarte) = (t, true, _oeil, c.Isoles, c.Carte); var ou = _oeil; var rayon = MathF.Min(150, _p.Rayon);
        Task.Run(() =>
        {
            try
            {
                var l = new List<RepereVu>(); foreach (var n in c.Proches(ou, rayon)) { if (_jeu!.Contenu(n) is not { } k) continue; var pose = _rep!.Placer(n).Pose; foreach (var r in k.Reperes) { if (r.Genre == "") continue; var m = Niveau.Fois(r.Monde, pose); var p = new Vector3(m.Translation.X, m.Translation.Z, m.Translation.Y) / 100; if ((p - ou).Length() > rayon) continue; l.Add(new(r.Genre, r.Classe, r.Info, r.Cle, n, [m.Translation.X, m.Translation.Y, m.Translation.Z, m.Rotation.X, m.Rotation.Y, m.Rotation.Z, m.Rotation.W, m.Scale3D.X, m.Scale3D.Y, m.Scale3D.Z], r.Forme)); } }
                _reperesJeu = l;
            }
            catch (Exception e) { Serilog.Log.Warning(e, "Reperes"); } finally { _reperesEnCours = false; }
        });
    }
    /// <summary>Les lumieres qui eclairent la vue : les tiennes d'abord, puis celles du jeu les plus proches.</summary>
    private List<Moteur.LampeVue> LampesDeLaVue(Atelier a)
    {
        var miennes = a.Lampes().OrderBy(l => (l.P - _oeil).LengthSquared()).ToList(); var r = miennes.Take(14).Select(l => { var bord = MathF.Min(1.5f, l.Angle * MathF.PI / 360); return new Moteur.LampeVue(l.P, l.Portee, l.Couleur * l.Force, l.Vers ?? Vector3.Zero, l.Vers is null ? -1 : MathF.Cos(bord * .65f), l.Vers is null ? -2 : MathF.Cos(bord)); }).ToList(); if (!_lampesDuJeu) return r;
        var vus = new HashSet<(int, int, int)>(); foreach (var l in _reperesJeu.Where(x => x.Genre == "lumieres" && x.Forme is [4, ..] && x.Forme.Length >= 7).OrderBy(x => (x.P - _oeil).LengthSquared())) { if (r.Count >= 14) break; var p = l.P; if (!vus.Add(((int) (p.X * 10), (int) (p.Y * 10), (int) (p.Z * 10)))) continue; var portee = MathF.Max(2, l.Forme[2] / 100); r.Add(new(p, portee, Chargeur.Lineaire(new(l.Forme[4], l.Forme[5], l.Forme[6])) * (5 + portee * 1.5f), Vector3.Zero, -1, -2)); }
        return r;
    }
    private void PanneauReperes()
    {
        Groupe("Repères du jeu"); PetitTexte("Ce que le jeu place sans modèle. Clique sur un repère dans la vue pour savoir ce que c'est."); var comptes = _reperesJeu.GroupBy(r => r.Genre).ToDictionary(g => g.Key, g => g.Count());
        foreach (var (cle, nom, couleur) in GenresReperes) { var on = _genresVus.Contains(cle); var p = ImGui.GetCursorScreenPos(); ImGui.GetWindowDrawList().AddCircleFilled(p + new Vector2(E(6), ImGui.GetFrameHeight() / 2), E(5), couleur); ImGui.SetCursorPosX(ImGui.GetCursorPosX() + E(18)); if (Coche2(nom, ref on)) { if (on) _genresVus.Add(cle); else _genresVus.Remove(cle); _reperesEn = new(1e9f); } if (on) { ImGui.SameLine(); PetitTexte(Nombre(comptes.GetValueOrDefault(cle))); } }
    }
    private readonly List<(Vector2 S, RepereVu R)> _reperesEcran = [];
    private void DessinerReperes()
    {
        _reperesEcran.Clear(); if (_genresVus.Count == 0) return; var d = ImGui.GetBackgroundDrawList(); var vue = Cadrage(); d.PushClipRect(new(_zone.X, _zone.Y), new(_zone.X + _zone.Z, _zone.Y + _zone.W));
        foreach (var r in _reperesJeu.Where(r => _genresVus.Contains(r.Genre)).OrderBy(r => (r.P - _oeil).LengthSquared()).Take(500).Reverse())
        {
            var p = r.P; var loin = (p - _oeil).Length(); if (Projeter(vue, p) is not { } s || s.X < _zone.X || s.X > _zone.X + _zone.Z) continue; var ici = _repereChoisi?.Cle == r.Cle && _repereChoisi.T.SequenceEqual(r.T); var t = E(Math.Clamp(11 - loin * .04f, 5, 11)); d.AddCircleFilled(s, t, GenresReperes.First(g => g.Cle == r.Genre).Couleur); d.AddCircle(s, t, ici ? VifU : 0xfff6fafb, 0, E(ici ? 3 : 1.5f)); _reperesEcran.Add((s, r));
            if (ici && r.Forme is [1, ..] && r.Forme.Length >= 7) { var i = Chargeur.Instancier(r.T); var (c, k) = (new Vector3(r.Forme[1], r.Forme[3], r.Forme[2]) / 100, new Vector3(r.Forme[4], r.Forme[6], r.Forme[5]) / 100); Vector3 P(int n) => Vector3.Transform((c + k * new Vector3((n & 1) != 0 ? 1 : -1, (n & 2) != 0 ? 1 : -1, (n & 4) != 0 ? 1 : -1)) * i.E, i.Q) + i.P; for (var n = 0; n < 8; n++) foreach (var b in new[] { 1, 2, 4 }) if ((n & b) == 0) _moteur.Ligne(P(n), P(n | b), new(1, .6f, .18f, 1)); }
        }
        d.PopClipRect();
    }
    private void FicheRepere(Atelier a)
    {
        var r = _repereChoisi!; var f = r.Forme; var g = GenresReperes.FirstOrDefault(x => x.Cle == r.Genre).Nom; Titre3((r.Info != "" && r.Genre != "lumieres" ? Atelier.NomDe(r.Info) : r.Genre is "points" or "trajets" or "missions" or "creatures" or "ennemis" ? r.Cle.Split(':')[^1] : System.Text.RegularExpressions.Regex.Replace(r.Classe, "^BP_|_C$", "")).Replace('_', ' '));
        if (Bout("Y aller")) Voler(r.P - Avant * 4, _lacet, _tangage); ImGui.SameLine(); if (Bout("Copier la position")) Copier(FormattableString.Invariant($"{r.T[0]:0.0}, {r.T[1]:0.0}, {r.T[2]:0.0}"));
        if (Bout("Masquer en jeu")) { a.Connaitre(r.Cle, r.Niveau); if (a.Fiche(r.Cle) is null) Mal("Ce repère n'appartient pas à un objet qu'on peut masquer."); else { a.Masquer([r.Cle]); _repereChoisi = null; Dire("Masqué. Ctrl+Z pour revenir."); return; } } Info("Cache tout l'objet qui porte ce repère"); ImGui.SameLine(); if (Bout("Fermer")) { _repereChoisi = null; return; }
        void Fait(string t, string v) { Etiquette(t); PetitTexte(v, new Vector4(.78f, .81f, .83f, 1)); } Fait("Genre", g); Fait("Classe", r.Classe); if (r.Info != "") Fait(r.Genre == "sons" ? "Événement sonore" : r.Genre == "effets" ? "Effet" : r.Genre == "lumieres" ? "Composant" : "Nom", r.Info);
        if (f is [4, ..] && f.Length >= 8) Fait("Lumière", $"{((int) f[1]) switch { 0 => "ponctuelle", 1 => "projecteur", _ => "panneau" }}, portée {f[2] / 100:0.0} m{(f[1] == 1 ? $", angle {f[3]:0}°" : "")}, force {f[7]:0.##}"); if (f is [1, ..] && f.Length >= 7) Fait("Dimensions", $"{f[4] * 2 * Math.Abs(r.T[7]) / 100:0.0} × {f[5] * 2 * Math.Abs(r.T[8]) / 100:0.0} × {f[6] * 2 * Math.Abs(r.T[9]) / 100:0.0} m"); if (f is [2 or 3, ..]) Fait("Rayon", $"{f[1] * Math.Abs(r.T[7]) / 100:0.0} m"); if (f is [5, ..]) Fait("Trajet", $"{(f.Length - 1) / 3} points"); Fait("Position du jeu (cm)", $"{r.T[0]:0}, {r.T[1]:0}, {r.T[2]:0}"); Fait("Niveau (IMAP)", Repertoire.NomCourt(r.Niveau)); Fait("Identifiant", r.Cle);
    }
}
