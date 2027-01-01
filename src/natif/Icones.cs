using System.Globalization;
using System.Numerics;
using ImGuiNET;

namespace HLExtracteur.Natif;

/// <summary>Icones de la barre d'outils : les memes traits que dans la page, sur une grille de 24.</summary>
public static class Icones
{
    private static readonly Dictionary<string, string> Traces = new()
    {
        ["neuf"] = "M6 3h8l4 4v14H6zM14 3v4h4M12 11v6M9 14h6",
        ["dossier"] = "M3 7V5h6l2 2h8v3M3 7v12h16l2.500-9H6L3 19",
        ["disquette"] = "M4 4h13l3 3v13H4zM8 4v5h7V4M7 20v-7h10v7",
        ["annuler"] = "M8 5L4 9l4 4M4 9h10a6 6 0 0 1 0 12h-3",
        ["refaire"] = "M16 5l4 4-4 4M20 9H10a6 6 0 0 0 0 12h3",
        ["fleche"] = "M6 3l12 9-5.500 1.200L16 20l-2.600 1.200-3.300-6.700L6 18z",
        ["deplacer"] = "M12 3v18M3 12h18M12 3L9.500 5.500M12 3l2.500 2.500M12 21l-2.500-2.500M12 21l2.500-2.500M3 12l2.500-2.500M3 12l2.500 2.500M21 12l-2.500-2.500M21 12l-2.500 2.500",
        ["tourner"] = "M20 12a8 8 0 1 1-2.600-5.900M20 3v4.500h-4.500",
        ["taille"] = "M4 14v6h6M20 10V4h-6M4 20L20 4M9 4H4v5",
        ["aimant"] = "M5 4v8a7 7 0 0 0 14 0V4h-4.500v8a2.500 2.500 0 0 1-5 0V4zM5 8h4.500M14.500 8H19",
        ["sol"] = "M12 3v11M8.500 10.500L12 14l3.500-3.500M4 19h16",
        ["dessus"] = "M4 9l8-5 8 5-8 5zM4 14l8 5 8-5",
        ["pied"] = "M12 4.200a1.300 1.300 0 1 0 .01 0M12 8v6l-3 6M12 14l3 6M8 12l4-4 4 3",
        ["hitbox"] = "M12 3l8 4.500v9L12 21l-8-4.500v-9zM4 7.500l8 4.500 8-4.500M12 12v9",
        ["plus"] = "M12 5v14M5 12h14",
        ["film"] = "M4 5h16v14H4zM8 5v14M16 5v14M4 9.700h4M4 14.300h4M16 9.700h4M16 14.300h4",
        ["archive"] = "M3 5h18v4H3zM5 9v10h14V9M10 13h4",
        ["retour"] = "M12 15V4M8 8l4-4 4 4M4 15v5h16v-5",
        ["sortie"] = "M12 4v11M8 11l4 4 4-4M4 16v4h16v-4",
        ["envoi"] = "M4 12l16-8-5 17-4-7zM11 14l9-10",
        ["reglages"] = "M12 9a3 3 0 1 0 .01 0M19 12l2-1.200-2-3.400-2.200.9-1.600-1L15 5h-4l-.4 2.300-1.600 1-2.200-.9-2 3.400L6.700 12l-1.900 1.200 2 3.400 2.200-.9 1.600 1L11 19h4l.4-2.300 1.600-1 2.200.9 2-3.400z",
        ["etoile"] = "M12 4l2.500 5.200 5.700.7-4.200 3.900 1.100 5.700L12 16.700l-5.100 2.800L8 13.800 3.800 9.900l5.700-.7z",
        ["globe"] = "M12 3a9 9 0 1 0 .01 0M3 12h18M12 3c3 2.500 4 6 4 9s-1 6.500-4 9c-3-2.500-4-6-4-9s1-6.500 4-9z",
        ["copie"] = "M8 8h11v12H8zM5 16V4h11",
        ["oeil"] = "M2.500 12S6 5.500 12 5.500 21.500 12 21.500 12 18 18.500 12 18.500 2.500 12 2.500 12zM12 9a3 3 0 1 0 .01 0",
        ["corbeille"] = "M4 7h16M9 7V4h6v3M6 7l1 13h10l1-13M10 11v5M14 11v5",
        ["cible"] = "M12 5a7 7 0 1 0 .01 0M12 2v6M12 16v6M2 12h6M16 12h6",
        ["double"] = "M4 4h11v11H4zM9 15v5h11V9h-5",
        ["echange"] = "M4 8h14l-3.500-3.500M20 16H6l3.500 3.500",
        ["origine"] = "M5 5v5h5M5.500 10a7.500 7.500 0 1 1-1 4",
        ["fichier"] = "M6 3h8l4 4v14H6zM14 3v4h4",
        ["porte"] = "M6 21V3h12v18M3 21h18M14.500 12h.01",
        ["lire"] = "M7 4l12 8-12 8z",
        ["pause"] = "M8 5v14M16 5v14",
        ["debut"] = "M6 5v14M19 5L9 12l10 7z",
        ["envers"] = "M17 4L5 12l12 8z",
        ["chaine"] = "M5 5l7 7-7 7zM13 5l7 7-7 7z",
        ["croix"] = "M6 6l12 12M18 6L6 18",
        ["chevron"] = "M9 6l6 6-6 6",
        ["losange"] = "M12 4l8 8-8 8-8-8z",
    };
    private static readonly Dictionary<string, List<Vector2[]>> Faites = [];

    private static List<Vector2[]> Lire(string t)
    {
        var l = new List<Vector2[]>(); var ici = new List<Vector2>(); var (p, debut, poignee) = (Vector2.Zero, Vector2.Zero, Vector2.Zero); var i = 0; var c = ' ';
        void Fin() { if (ici.Count > 1) l.Add([.. ici]); ici.Clear(); }
        float N()
        {
            while (i < t.Length && (t[i] is ' ' or ',')) i++;
            var d = i; if (i < t.Length && t[i] is '-' or '+') i++; var point = false;
            while (i < t.Length && (char.IsDigit(t[i]) || t[i] == '.' && !point)) { if (t[i] == '.') point = true; i++; }
            return float.Parse(t.AsSpan(d, i - d), NumberStyles.Float, CultureInfo.InvariantCulture);
        }
        float Drapeau() { while (t[i] is ' ' or ',') i++; return t[i++] - '0'; } // les drapeaux des arcs se suivent parfois sans espace
        bool Encore() { var k = i; while (k < t.Length && t[k] is ' ' or ',') { k++; if (k >= t.Length) return false; } return k < t.Length && (char.IsDigit(t[k]) || t[k] is '-' or '.'); }
        while (i < t.Length)
        {
            if (t[i] is ' ' or ',') { i++; continue; }
            if (char.IsLetter(t[i])) c = t[i++]; else if (!Encore()) break;
            var r = char.IsLower(c) ? p : Vector2.Zero;
            switch (char.ToUpperInvariant(c))
            {
                case 'M': Fin(); p = debut = r + new Vector2(N(), N()); ici.Add(p); c = c == 'm' ? 'l' : 'L'; break;
                case 'L': p = r + new Vector2(N(), N()); ici.Add(p); break;
                case 'H': p = p with { X = r.X + N() }; ici.Add(p); break;
                case 'V': p = p with { Y = r.Y + N() }; ici.Add(p); break;
                case 'Z': ici.Add(debut); p = debut; Fin(); ici.Add(p); break;
                case 'C' or 'S':
                {
                    var a = char.ToUpperInvariant(c) == 'C' ? r + new Vector2(N(), N()) : p * 2 - poignee; var b = r + new Vector2(N(), N()); var e = r + new Vector2(N(), N());
                    for (var k = 1; k <= 10; k++) { var u = k / 10f; var v = 1 - u; ici.Add(v * v * v * p + 3 * v * v * u * a + 3 * v * u * u * b + u * u * u * e); }
                    (poignee, p) = (b, e); continue;
                }
                case 'A':
                {
                    var (rx, ry) = (N(), N()); _ = N(); var (grand, sens) = (Drapeau(), Drapeau()); var e = r + new Vector2(N(), N());
                    var m = (p - e) / 2; var q = MathF.Max(0, rx * rx * ry * ry - rx * rx * m.Y * m.Y - ry * ry * m.X * m.X) / MathF.Max(1e-6f, rx * rx * m.Y * m.Y + ry * ry * m.X * m.X); var f = MathF.Sqrt(q) * (grand == sens ? -1 : 1);
                    if (q == 0) rx = ry = MathF.Max(rx, m.Length());
                    var centre = new Vector2(f * rx * m.Y / ry, -f * ry * m.X / rx) + (p + e) / 2; var (a0, a1) = (MathF.Atan2((p.Y - centre.Y) / ry, (p.X - centre.X) / rx), MathF.Atan2((e.Y - centre.Y) / ry, (e.X - centre.X) / rx));
                    if (sens != 0 && a1 <= a0) a1 += MathF.Tau; if (sens == 0 && a1 >= a0) a1 -= MathF.Tau;
                    for (var k = 1; k <= 20; k++) { var a = a0 + (a1 - a0) * k / 20; ici.Add(centre + new Vector2(MathF.Cos(a) * rx, MathF.Sin(a) * ry)); }
                    p = e; break;
                }
                default: i++; break;
            }
            poignee = p;
        }
        Fin(); return l;
    }

    /// <summary>Dessine une icone dans un carre de ce cote, depuis son coin en haut a gauche.</summary>
    public static void Dessiner(ImDrawListPtr d, string nom, Vector2 coin, float cote, uint couleur, bool pleine = false)
    {
        if (!Faites.TryGetValue(nom, out var l)) Faites[nom] = l = Lire(Traces[nom]);
        var k = cote / 24;
        foreach (var t in l)
        {
            Span<Vector2> q = stackalloc Vector2[t.Length]; for (var i = 0; i < q.Length; i++) q[i] = coin + t[i] * k;
            if (pleine) d.AddConcavePolyFilled(ref q[0], q.Length, couleur); else d.AddPolyline(ref q[0], q.Length, couleur, 0, MathF.Max(1.2f, 1.7f * k));
        }
    }
}
