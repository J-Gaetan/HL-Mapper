using System.Numerics;

namespace HLExtracteur.Natif;

/// <summary>Apercu des effets magiques : de simples particules, a la bonne place et au bon moment. Les vrais effets du jeu ne se voient qu'en jeu.</summary>
public static class Etincelles
{
    private static readonly Dictionary<string, (int A, int B)> Teintes = new() { ["fumee"] = (0x2a2a33, 0x55525f), ["bleu"] = (0x7fd6ff, 0xe8fbff), ["tourbillon"] = (0xc58bff, 0xffd98a), ["poussiere"] = (0xb9a98c, 0x8f8069), ["etincelles"] = (0xffc65c, 0xfff3c4), ["eclair"] = (0xcfe6ff, 0xffffff), ["vert"] = (0x5fd47a, 0xc9f7c8), ["rouge"] = (0xe2574c, 0xffb199), ["feu"] = (0xff7a2b, 0xffd25a), ["confettis"] = (0xff5d8f, 0x4fc3f7) };
    private static double Hasard(double i) { var x = Math.Sin(i * 127.1 + 311.7) * 43758.5453; return x - Math.Floor(x); }
    private static Vector3 C(int n) => Chargeur.Lineaire(new((n >> 16 & 255) / 255f, (n >> 8 & 255) / 255f, (n & 255) / 255f));
    private static Vector3 Arc(double h) { static float F(double x) => (float) Math.Clamp(Math.Abs(((x % 1 + 1) % 1) * 6 - 3) - 1, 0, 1); return Vector3.Lerp(new(.6f), new(F(h), F(h + 2 / 3.0), F(h + 1 / 3.0)), .8f); }

    public static void Montrer(Moteur m, string genre, Vector3 p, double t, double duree, double echelle, int graine)
    {
        var (x, y) = Teintes.GetValueOrDefault(genre, Teintes["etincelles"]); var (a, b) = (C(x), C(y)); var brume = genre is "fumee" or "poussiere" or "vert" or "rouge"; var k = Math.Min(1, t / Math.Max(.1, Math.Min(duree, brume ? 2 : 3)));
        for (var i = 0; i < 70; i++)
        {
            double H(int j) => Hasard(i * 7 + j + graine * 97); var (ang, haut, r) = (H(1) * Math.PI * 2, H(2), H(3)); double px, py, pz, d = .05, o = 1 - k;
            if (brume) { var g = 1 - Math.Exp(-3 * t); px = Math.Cos(ang) * (.25 + r * .8) * g; pz = Math.Sin(ang) * (.25 + r * .8) * g; py = haut * (genre == "poussiere" ? .5 : 1.5) * g + t * .15; d = .16 + .24 * g * H(4); o = .5 * (1 - k) * (1 - k); }
            else if (genre is "tourbillon" or "feu") { var w = ang + t * 5; var q = (.25 + r * .7) * (genre == "feu" ? .5 : 1); px = Math.Cos(w) * q; pz = Math.Sin(w) * q; py = (haut + t * .6) % 1 * 1.8; o = Math.Min(1, Math.Min(4 * k, 3 * (1 - k))); d = .05 + .05 * H(4); }
            else if (genre == "eclair") { py = haut * 5; var f = Math.Floor(t * 14); px = Math.Sin(py * 3 + f) * .14; pz = Math.Cos(py * 4 + f) * .14; o = t < .45 ? 1 : 0; d = .1; }
            else { var v = 1.2 + r * 2.4; var g = genre == "bleu" ? .4 : 3; px = Math.Cos(ang) * v * (1 - haut * .8) * t; pz = Math.Sin(ang) * v * (1 - haut * .8) * t; py = .3 + haut * v * 1.6 * t - g * t * t; d = .05 + .04 * H(4); }
            if (o <= 0) continue;
            m.Lueur(p + new Vector3((float) px, (float) py, (float) pz) * (float) echelle, new(genre == "confettis" ? Arc(H(5)) : Vector3.Lerp(a, b, (float) H(5)), (float) o), (float) (d * echelle * .9));
        }
    }
}
