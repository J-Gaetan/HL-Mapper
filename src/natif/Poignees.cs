using System.Numerics;
using ImGuiNET;

namespace HLExtracteur.Natif;

public enum Outil { Choisir, Deplacer, Tourner, Agrandir }

/// <summary>Fleches, anneaux et cubes poses sur l'objet choisi. Dessines par-dessus la vue ; X rouge, Y vert, Z bleu vers le haut, comme dans le jeu.</summary>
public sealed class Poignees
{
    public Outil Outil = Outil.Deplacer;
    public bool Local, Aimant;
    public int Pas = 2;
    public static readonly (float Metres, float Degres, string Nom)[] TousLesPas = [(.01f, 1, "1 cm, 1°"), (.05f, 5, "5 cm, 5°"), (.1f, 15, "10 cm, 15°"), (.25f, 15, "25 cm, 15°"), (.5f, 45, "50 cm, 45°"), (1, 90, "1 m, 90°")];

    // Axes de la scene : 0 = X du jeu, 1 = Z du jeu (la hauteur), 2 = Y du jeu. 3 a 5 : plans, 6 : tout.
    private static readonly Vector3[] Unites = [Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ];
    private static readonly uint[] Couleurs = [0xff4c57e5, 0xffee9352, 0xff5cb262];
    private static readonly string[] NomsJeu = ["X", "Z", "Y"];
    private const uint Vif = 0xff2e9aff;

    private int _vise = -1, _tenu = -1;
    private Vector3 _pivot, _depart; private Quaternion _axes; private float _angle, _angleAvant; private Vector2 _souris0; private float _taille;
    public bool Tenu => _tenu >= 0;
    public bool Vise => _vise >= 0;
    public Geste Courant { get; private set; }
    public string Lecture { get; private set; } = "";

    private Matrix4x4 _vue; private Vector3 _oeil; private Vector2 _ecran, _coin; private float _tan, _echelle; private Vector3 _droite, _haut, _devant;

    private Vector2? Ecran(Vector3 p)
    {
        var v = Vector4.Transform(new Vector4(p - _oeil, 1), _vue);
        return v.W < .02f ? null : _coin + new Vector2((v.X / v.W * .5f + .5f) * _ecran.X, (.5f - v.Y / v.W * .5f) * _ecran.Y);
    }
    private Vector3 Rayon(Vector2 s) { s -= _coin; return Vector3.Normalize(_devant + _droite * ((2 * s.X / _ecran.X - 1) * _tan * _ecran.X / _ecran.Y) + _haut * ((1 - 2 * s.Y / _ecran.Y) * _tan)); }
    private static float Distance(Vector2 p, Vector2 a, Vector2 b) { var d = b - a; var t = Math.Clamp(Vector2.Dot(p - a, d) / MathF.Max(1e-4f, d.LengthSquared()), 0, 1); return (p - a - d * t).Length(); }

    /// <summary>Ou la souris tombe sur la droite de cet axe, en metres depuis le pivot.</summary>
    private float? SurAxe(Vector2 s, Vector3 axe)
    {
        var r = Rayon(s); var w = _pivot - _oeil; var (b, d, e) = (Vector3.Dot(axe, r), Vector3.Dot(axe, w), Vector3.Dot(r, w)); var k = 1 - b * b;
        return k < 1e-4f ? null : (b * e - d) / k;
    }
    private Vector3? SurPlan(Vector2 s, Vector3 normale)
    {
        var r = Rayon(s); var k = Vector3.Dot(r, normale);
        if (MathF.Abs(k) < .02f) return null;
        var t = Vector3.Dot(_pivot - _oeil, normale) / k;
        return t <= 0 || t > 20000 ? null : _oeil + r * t;
    }
    private float Cran(float v, float pas) => Aimant ? MathF.Round(v / pas) * pas : v;

    /// <summary>Dessine les poignees et suit la souris. Rend ce qui vient de se passer : 0 rien, 1 le geste commence, 2 il continue, 3 il finit.</summary>
    public int Montrer(ImDrawListPtr d, Vector3 pivot, Quaternion orientation, Matrix4x4 vue, Vector3 oeil, float lacet, float tangage, float fov, Vector2 ecran, Vector2 coin, float echelle, bool libre)
    {
        (_vue, _oeil, _ecran, _coin, _echelle, _tan) = (vue, oeil, ecran, coin, echelle, MathF.Tan(fov * MathF.PI / 360));
        var m = Matrix4x4.CreateRotationX(tangage) * Matrix4x4.CreateRotationY(lacet);
        (_droite, _haut, _devant) = (new(m.M11, m.M12, m.M13), new(m.M21, m.M22, m.M23), -new Vector3(m.M31, m.M32, m.M33));
        if (!Tenu) { _pivot = pivot; _axes = Local || Outil == Outil.Agrandir ? orientation : Quaternion.Identity; }
        if (Outil == Outil.Choisir) { _vise = -1; return 0; }
        var centre = Tenu ? _pivot + Courant.Deplace : _pivot;
        if (Ecran(centre) is not { } c) { if (!Tenu) _vise = -1; return Tenu ? Suivre() : 0; }
        _taille = Vector3.Dot(centre - _oeil, _devant) * _tan * 2 / _ecran.Y * 105 * echelle;
        var souris = ImGui.GetIO().MousePos;
        Vector3 Axe(int k) => Vector3.Transform(Unites[k], _axes);

        if (!Tenu) _vise = libre ? Chercher(souris, c, Axe) : -1;
        var etat = 0;
        if (!Tenu && _vise >= 0 && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) { Saisir(souris, Axe); etat = 1; }
        else if (Tenu) etat = Suivre();
        Dessiner(d, Tenu ? _pivot + Courant.Deplace : _pivot, Axe);
        return etat;
    }

    private (Vector3 A, Vector3 B) Plan(int k) => (Unites[(k + 1) % 3], Unites[(k + 2) % 3]);

    private int Chercher(Vector2 s, Vector2 c, Func<int, Vector3> axe)
    {
        var (mieux, qui) = (9f * _echelle, -1);
        if (Outil == Outil.Tourner)
        {
            for (var k = 0; k < 3; k++)
            {
                Vector2? avant = null;
                foreach (var (p, pres) in Anneau(axe, k)) { if (pres && p is { } b && avant is { } a && Distance(s, a, b) is var x && x < mieux) (mieux, qui) = (x, k); avant = pres ? p : null; }
            }
            return qui;
        }
        if ((s - c).Length() < 9 * _echelle) return 6;
        if (Outil == Outil.Deplacer)
            for (var k = 0; k < 3; k++)
            {
                if (Carre(k, axe) is not { } q) continue;
                var dedans = true; var sens = 0f;
                for (var i = 0; i < 4; i++) { var (a, b) = (q[i], q[(i + 1) % 4]); var z = (b.X - a.X) * (s.Y - a.Y) - (b.Y - a.Y) * (s.X - a.X); if (sens == 0) sens = z; else if (sens * z < 0) dedans = false; }
                if (dedans) return 3 + k;
            }
        for (var k = 0; k < 3; k++) if (Ecran(_pivot + axe(k) * _taille) is { } b && (b - c).Length() > 6 && Distance(s, c + (b - c) * .12f, b) is var x && x < mieux) (mieux, qui) = (x, k);
        return qui;
    }

    private Vector2[]? Carre(int k, Func<int, Vector3> axe)
    {
        var n = axe(k); if (MathF.Abs(Vector3.Dot(n, Vector3.Normalize(_pivot - _oeil))) < .12f) return null; // vu par la tranche
        var (a, b) = (axe((k + 1) % 3), axe((k + 2) % 3)); var o = Tenu ? _pivot + Courant.Deplace : _pivot; const float i = .26f, e = .44f;
        var l = new[] { a * i + b * i, a * e + b * i, a * e + b * e, a * i + b * e }.Select(v => Ecran(o + v * _taille)).ToArray();
        return l.Any(v => v is null) ? null : [.. l.Select(v => v!.Value)];
    }
    private IEnumerable<(Vector2? P, bool Pres)> Anneau(Func<int, Vector3> axe, int k)
    {
        var (a, b) = (axe((k + 1) % 3), axe((k + 2) % 3)); var vers = Vector3.Normalize(_oeil - _pivot); const int n = 64;
        for (var i = 0; i <= n; i++) { var t = i * MathF.Tau / n; var v = a * MathF.Cos(t) + b * MathF.Sin(t); yield return (Ecran(_pivot + v * _taille), Vector3.Dot(v, vers) > -.08f); }
    }

    private void Saisir(Vector2 s, Func<int, Vector3> axe)
    {
        (_tenu, _souris0, _angle) = (_vise, s, 0); Courant = Geste.De(_pivot); Lecture = "";
        if (Outil == Outil.Tourner) { _angleAvant = Angle(s, axe(_tenu)) ?? 0; return; }
        if (_tenu < 3) _depart = axe(_tenu) * (SurAxe(s, axe(_tenu)) ?? 0);
        else _depart = (SurPlan(s, _tenu == 6 ? _devant : axe(_tenu - 3)) ?? _pivot) - _pivot;
    }

    private float? Angle(Vector2 s, Vector3 n)
    {
        // Anneau vu par la tranche : on suit la souris le long de l'ecran.
        if (MathF.Abs(Vector3.Dot(n, Vector3.Normalize(_pivot - _oeil))) < .2f || SurPlan(s, n) is not { } p)
        {
            var long_ = Vector3.Normalize(Vector3.Cross(n, _devant)); var e = new Vector2(Vector3.Dot(long_, _droite), -Vector3.Dot(long_, _haut));
            return Vector2.Dot(s, e) / (105 * _echelle);
        }
        var a = MathF.Abs(n.Y) < .9f ? Vector3.Normalize(Vector3.Cross(Vector3.UnitY, n)) : Vector3.Normalize(Vector3.Cross(Vector3.UnitX, n)); var b = Vector3.Cross(n, a);
        return MathF.Atan2(Vector3.Dot(p - _pivot, b), Vector3.Dot(p - _pivot, a));
    }

    private int Suivre()
    {
        var s = ImGui.GetIO().MousePos; var pas = TousLesPas[Pas];
        Vector3 Axe(int k) => Vector3.Transform(Unites[k], _axes);
        static string F(double v, int n) => v.ToString("F" + n, System.Globalization.CultureInfo.GetCultureInfo("")).Replace('.', ',');
        switch (Outil)
        {
            case Outil.Deplacer:
            {
                var v = Vector3.Zero;
                if (_tenu < 3) { if (SurAxe(s, Axe(_tenu)) is { } t) v = Axe(_tenu) * Cran(t - Vector3.Dot(_depart, Axe(_tenu)), pas.Metres); else return Fin(2); }
                else
                {
                    if (SurPlan(s, _tenu == 6 ? _devant : Axe(_tenu - 3)) is not { } p) return Fin(2);
                    var d = p - _pivot - _depart;
                    for (var k = 0; k < 3; k++) if (_tenu == 6 || k != _tenu - 3) v += Axe(k) * Cran(Vector3.Dot(d, Axe(k)), pas.Metres);
                }
                if (v.Length() > 5000) return Fin(2);
                Courant = Geste.De(_pivot) with { Deplace = v };
                Lecture = string.Join("   ", new[] { 0, 2, 1 }.Where(k => _tenu == 6 || (_tenu < 3 ? k == _tenu : k != _tenu - 3)).Select(k => $"{NomsJeu[k]} {F(Vector3.Dot(v, Axe(k)) * 100, 1)} cm"));
                break;
            }
            case Outil.Tourner:
            {
                if (Angle(s, Axe(_tenu)) is not { } a) return Fin(2);
                var d = a - _angleAvant; d -= MathF.Round(d / MathF.Tau) * MathF.Tau; (_angle, _angleAvant) = (_angle + d, a);
                var t = Cran(_angle, pas.Degres * MathF.PI / 180);
                Courant = Geste.De(_pivot) with { Tourne = Quaternion.CreateFromAxisAngle(Axe(_tenu), t) };
                Lecture = $"{NomsJeu[_tenu]} {F((_tenu == 1 ? -1 : 1) * t * 180 / MathF.PI, 1)}°";
                break;
            }
            case Outil.Agrandir:
            {
                var f = Vector3.One;
                if (_tenu == 6) { var k = MathF.Exp((s.X - _souris0.X - (s.Y - _souris0.Y)) / (160 * _echelle)); f = new(MathF.Max(.01f, Cran(k, .1f))); }
                else if (SurAxe(s, Axe(_tenu)) is { } t && Vector3.Dot(_depart, Axe(_tenu)) is var t0 && MathF.Abs(t0) > 1e-4f) { var k = MathF.Max(.01f, Cran(t / t0, .1f)); if (_tenu == 0) f.X = k; else if (_tenu == 1) f.Y = k; else f.Z = k; }
                else return Fin(2);
                Courant = Geste.De(_pivot) with { Agrandi = f, Axes = _axes };
                Lecture = _tenu == 6 ? $"× {F(f.X, 2)}" : $"{NomsJeu[_tenu]} × {F(_tenu == 0 ? f.X : _tenu == 1 ? f.Y : f.Z, 2)}";
                break;
            }
        }
        return Fin(2);
        int Fin(int e) { if (ImGui.IsMouseDown(ImGuiMouseButton.Left)) return e; _tenu = -1; return 3; }
    }
    public void Lacher() => _tenu = -1;

    /// <summary>Point de l'ecran sur une poignee, pour les essais : axe 0 a 2, et part de sa longueur.</summary>
    public Vector2? Ou(int k, float part) => Ecran(_pivot + Vector3.Transform(Outil == Outil.Tourner ? Unites[(k + 1) % 3] * MathF.Cos(part) + Unites[(k + 2) % 3] * MathF.Sin(part) : Unites[k], _axes) * _taille * (Outil == Outil.Tourner ? 1 : part));

    private void Dessiner(ImDrawListPtr d, Vector3 o, Func<int, Vector3> axe)
    {
        if (Ecran(o) is not { } c) return;
        var actif = Tenu ? _tenu : _vise;
        uint C(int k, uint c0) => actif == k ? Vif : Tenu ? (c0 & 0xffffff) | 0x50000000 : c0;
        if (Outil == Outil.Tourner)
        {
            for (var k = 0; k < 3; k++)
            {
                Vector2? avant = null; var avantPres = false;
                foreach (var (p, pres) in Anneau(axe, k))
                {
                    if (p is { } b && avant is { } a) d.AddLine(a, b, pres && avantPres ? C(k, Couleurs[k]) : (Couleurs[k] & 0xffffff) | 0x38000000, (actif == k ? 4 : pres && avantPres ? 3 : 1.5f) * _echelle);
                    (avant, avantPres) = (p, pres);
                }
            }
            d.AddCircleFilled(c, 3 * _echelle, 0xffffffff);
        }
        else
        {
            if (Outil == Outil.Deplacer)
                for (var k = 0; k < 3; k++) if (Carre(k, axe) is { } q) { var t = C(3 + k, Couleurs[k]); d.AddQuadFilled(q[0], q[1], q[2], q[3], (t & 0xffffff) | (actif == 3 + k ? 0xb0000000 : 0x60000000)); d.AddQuad(q[0], q[1], q[2], q[3], t, 1.5f * _echelle); }
            foreach (var k in Enumerable.Range(0, 3).OrderByDescending(k => Vector3.Dot(axe(k), _devant))) // la plus proche par-dessus
            {
                var f = Tenu && Outil == Outil.Agrandir ? k == 0 ? Courant.Agrandi.X : k == 1 ? Courant.Agrandi.Y : Courant.Agrandi.Z : 1;
                if (Ecran(o + axe(k) * _taille * Math.Clamp(f, .1f, 4)) is not { } b) continue;
                var v = b - c; if (v.Length() < 6) continue;
                var (t, e) = (C(k, Couleurs[k]), _echelle * (actif == k ? 1.25f : 1)); var u = Vector2.Normalize(v); var n = new Vector2(-u.Y, u.X);
                d.AddLine(c + u * 9 * _echelle, b - u * 8 * e, t, 3 * e);
                if (Outil == Outil.Deplacer) d.AddTriangleFilled(b + u * 6 * e, b - u * 10 * e + n * 6.5f * e, b - u * 10 * e - n * 6.5f * e, t);
                else d.AddQuadFilled(b + (u + n) * 6 * e, b + (u - n) * 6 * e, b - (u + n) * 6 * e, b - (u - n) * 6 * e, t);
            }
            d.AddCircleFilled(c, 6 * _echelle, C(6, 0xffe9e7e4)); d.AddCircle(c, 6 * _echelle, 0xff202020, 0, 1.2f * _echelle);
        }
        if (Tenu && Lecture != "")
        {
            var p = c + new Vector2(22, -46) * _echelle; var t = ImGui.CalcTextSize(Lecture); var marge = new Vector2(9, 5) * _echelle;
            d.AddRectFilled(p - marge, p + t + marge, 0xf01c1916, 5 * _echelle); d.AddRect(p - marge, p + t + marge, 0xff3d3731, 5 * _echelle); d.AddText(p, 0xffe9e7e4, Lecture);
        }
    }
}
