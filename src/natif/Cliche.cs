using System.Collections.Concurrent;
using System.Numerics;
using CUE4Parse.UE4.Assets.Exports.Component.Landscape;
using CUE4Parse.UE4.Assets.Exports.Component.SplineMesh;
using CUE4Parse_Conversion.Dto;
using CUE4Parse_Conversion.Options;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace HLExtracteur.Natif;

/// <summary>Une vue du decor dessinee par le processeur seul : lente, mais elle marche sans carte graphique. Pour la mise au point.</summary>
public sealed unsafe partial class Vignettes
{
    public void Cliche(Repertoire rep, string fichier, float[] vue, float rayon, int large, int haut, string carte, string points = "")
    {
        Finesse = 512; var (w, h) = (large * 2, haut * 2); var oeil = new Vector3(vue[0], vue[1], vue[2]); var (lacet, tangage) = (vue[3], vue[4]);
        var devant = new Vector3(-MathF.Sin(lacet) * MathF.Cos(tangage), MathF.Sin(tangage), -MathF.Cos(lacet) * MathF.Cos(tangage)); var droite = new Vector3(MathF.Cos(lacet), 0, -MathF.Sin(lacet)); var dessus = Vector3.Cross(droite, devant); var k = h / 2f / MathF.Tan(30 * MathF.PI / 180);
        var z = new Zone(_jeu, rep).Lire(oeil.X * 100, oeil.Z * 100, oeil.Y * 100, rayon * 100, carte);
        var maillages = new ConcurrentDictionary<(string, int), Lazy<Maillage?>>();
        Maillage? Prendre(string c, int d) => maillages.GetOrAdd((c, d), q => new(() => { try { return Chargeur.Lire(_modeles.Lire(q.Item1, q.Item2)); } catch { return null; } })).Value;
        var travaux = new List<Func<(Maillage?, Instance, Dictionary<string, string>?)>>(); var noms = new List<string>(); Dictionary<string, string>? H(string t) => t == "" ? null : t.Split('|').Select(x => x.Split('=', 2)).ToDictionary(x => x[0], x => x[1]);
        foreach (var p in z.Objets.Concat(z.Morceaux).Select(x => x.Quoi))
        {
            if (p.CheminMesh == "" || Zone.Nature(p) == "aides" || p.Cle.Split(':')[0] is { Length: > 0 } nn && nn.EndsWith("_Winter", StringComparison.OrdinalIgnoreCase)) continue;
            var i = Chargeur.Placer(p.Monde); var (centre, r) = (i.P, 1f); if (_jeu.Emprise(p.CheminMesh) is { } e) { var (m, d) = e.Dans(p.Monde); centre = new(m.X / 100, m.Z / 100, m.Y / 100); r = d.Size() / 100; }
            var loin = centre - oeil; if (Vector3.Dot(loin, devant) < -r) continue; var px = r / MathF.Max(.1f, loin.Length() - r) * k; if (px < 1.2f) continue;
            noms.Add($"{(p.Cle == "" ? p.Parent : p.Cle)} {p.Classe} {p.CheminMesh[(p.CheminMesh.LastIndexOf('.') + 1)..]}"); travaux.Add(() => (Prendre(p.CheminMesh, px > 260 ? 0 : px > 60 ? 1 : 2), i, H(p.Habits)));
        }
        foreach (var t in z.Terrains) { noms.Add("sol " + t.Quoi.Nom); travaux.Add(() => { try { return (Chargeur.Lire(_modeles.Unique("sol" + t.Quoi.Niveau + t.Quoi.Numero, () => Forme.DuSol(_jeu.Composant<ULandscapeComponent>(t.Quoi.Niveau, t.Quoi.Numero)))), Chargeur.Placer(t.Quoi.Monde), null); } catch { return (null, default, null); } }); }
        foreach (var t in z.Courbes) { noms.Add("courbe " + t.Quoi.Nom); travaux.Add(() => { try { return (Chargeur.Lire(_modeles.Unique("courbe" + t.Quoi.Niveau + t.Quoi.Numero, () => { using var dto = new StaticMeshDto(_jeu.Composant<USplineMeshComponent>(t.Quoi.Niveau, t.Quoi.Numero), EMeshQuality.Highest); return Forme.De(dto).Habiller(t.Quoi.Habits); })), Chargeur.Placer(t.Quoi.Monde), null); } catch { return (null, default, null); } }); }
        Console.WriteLine($"{travaux.Count} elements"); var fils = Math.Clamp(Environment.ProcessorCount, 1, 4); var rendus = new (float[] Z, byte[] O, int[] Q)[fils]; var prochain = -1; var soleil = Vector3.Normalize(new Vector3(.45f, .8f, .4f)); long triangles = 0;
        Parallel.For(0, fils, fil =>
        {
            var (zb, o, qui) = (new float[w * h], new byte[w * h * 4], new int[w * h]); rendus[fil] = (zb, o, qui); var numero = 0; long vus = 0;
            while (Interlocked.Increment(ref prochain) is var n && n < travaux.Count)
            {
                var (m, i, habits) = travaux[n](); if (m is null) continue;
                var c = new Vector3[m.Sommets.Length]; var nn = new Vector3[c.Length];
                for (var s = 0; s < c.Length; s++) { var v = m.Sommets[s]; var p = Vector3.Transform(new Vector3(v.X, v.Y, v.Z) * i.E, i.Q) + i.P - oeil; c[s] = new(Vector3.Dot(p, droite), Vector3.Dot(p, dessus), Vector3.Dot(p, devant)); nn[s] = Vector3.Normalize(Vector3.Transform(new Vector3((sbyte) v.Normale, (sbyte) (v.Normale >> 8), (sbyte) (v.Normale >> 16)) / i.E, i.Q)); }
                foreach (var partie in m.Parties)
                {
                    var peau = PeauDe(Teindre(Section.Choisir(partie.Matiere, habits?.GetValueOrDefault(partie.Numero.ToString())), habits?.GetValueOrDefault("*"), m)); if (peau.Cachee && !peau.Decal) continue; numero = n * 16 + Math.Min(15, Array.IndexOf(m.Parties, partie)) + 1;
                    for (var t = partie.Debut; t + 2 < partie.Debut + partie.Nombre; t += 3)
                    {
                        var (a, b, d) = (m.Indices[t], m.Indices[t + 1], m.Indices[t + 2]); const float Pres = .05f; if (c[a].Z < Pres && c[b].Z < Pres && c[d].Z < Pres) continue; vus++;
                        Span<(Vector3 P, Vector3 N, Vector2 U, Vector4 C)> tri = [(c[a], nn[a], new(m.Sommets[a].U, m.Sommets[a].V), Peinture(m.Sommets[a].Peinture)), (c[b], nn[b], new(m.Sommets[b].U, m.Sommets[b].V), Peinture(m.Sommets[b].Peinture)), (c[d], nn[d], new(m.Sommets[d].U, m.Sommets[d].V), Peinture(m.Sommets[d].Peinture))];
                        if (c[a].Z >= Pres && c[b].Z >= Pres && c[d].Z >= Pres) { Remplir(tri[0], tri[1], tri[2], peau); continue; }
                        Span<(Vector3, Vector3, Vector2, Vector4)> poly = new (Vector3, Vector3, Vector2, Vector4)[4]; var np = 0;
                        for (var q = 0; q < 3; q++)
                        {
                            var (x, y) = (tri[q], tri[(q + 1) % 3]); if (x.P.Z >= Pres) poly[np++] = x;
                            if (x.P.Z >= Pres != y.P.Z >= Pres) { var f = (Pres - x.P.Z) / (y.P.Z - x.P.Z); poly[np++] = (Vector3.Lerp(x.P, y.P, f), Vector3.Lerp(x.N, y.N, f), Vector2.Lerp(x.U, y.U, f), Vector4.Lerp(x.C, y.C, f)); }
                        }
                        for (var q = 2; q < np; q++) Remplir(poly[0], poly[q - 1], poly[q], peau);
                    }
                }
            }
            Interlocked.Add(ref triangles, vus);

            void Remplir((Vector3 P, Vector3 N, Vector2 U, Vector4 C) A, (Vector3 P, Vector3 N, Vector2 U, Vector4 C) B, (Vector3 P, Vector3 N, Vector2 U, Vector4 C) C, Peau peau)
            {
                Vector2 E(Vector3 p) => new(w / 2f + p.X / p.Z * k, h / 2f - p.Y / p.Z * k); var (a, b, c) = (E(A.P), E(B.P), E(C.P));
                var aire = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y); if (MathF.Abs(aire) < 1e-6f) return;
                var (x0, x1) = ((int) MathF.Max(0, MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X)))), (int) MathF.Min(w - 1, MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))))); var (y0, y1) = ((int) MathF.Max(0, MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y)))), (int) MathF.Min(h - 1, MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y)))));
                for (var y = y0; y <= y1; y++) for (var x = x0; x <= x1; x++)
                {
                    var (px, py) = (x + .5f, y + .5f); var wa = ((b.X - px) * (c.Y - py) - (c.X - px) * (b.Y - py)) / aire; var wb = ((c.X - px) * (a.Y - py) - (a.X - px) * (c.Y - py)) / aire; var wc = 1 - wa - wb; if (wa < 0 || wb < 0 || wc < 0) continue;
                    var (qa, qb, qc) = (wa / A.P.Z, wb / B.P.Z, wc / C.P.Z); var q = qa + qb + qc; var n0 = y * w + x; var qz = peau.Decal ? q * 1.004f : q; if (qz <= zb[n0]) continue;
                    (qa, qb, qc) = (qa / q, qb / q, qc / q); var uv = (A.U * qa + B.U * qb + C.U * qc) * peau.Echelle; var couleur = peau.Teinte; if (peau.Rond && Vector2.Distance(new(uv.X / peau.Echelle - MathF.Floor(uv.X / peau.Echelle), uv.Y / peau.Echelle - MathF.Floor(uv.Y / peau.Echelle)), new(.5f)) > .2f + .3f * (((x & 1) * 2 + (y & 1) * 3) % 4 + .5f) / 4) continue; if (peau.Cadre is { } ca) uv = new(ca[0] + (uv.X - MathF.Floor(uv.X)) * ca[2], ca[1] + (uv.Y - MathF.Floor(uv.Y)) * ca[3]); var trame = (((x & 1) * 2 + (y & 1) * 3) % 4 + .5f) / 4;
                    if (peau.Opacite is { } op) { var m = Lire(op, peau.Lo, peau.Ho, uv); var op1 = peau.Canal switch { 0 => m.R, 1 => m.G, 2 => m.B, _ => m.A }; if ((peau.Inverse ? 255 - op1 : op1) * (peau.Trame ? peau.Force : 1) < (peau.Trame ? trame : peau.Seuil) * 255) continue; } else if (peau.Voile < 1 && peau.Voile < trame || peau.Decal && trame > .5f) continue;
                    if (peau.Image is { } im) { var m = Lire(im, peau.L, peau.H, uv); if (peau.Decal && peau.Opacite is null && m.A * peau.Force < trame * 255) continue; var tx = new Vector3(m.R, m.G, m.B) / 255; couleur = peau.Motif is { } mo ? Vector3.Lerp(Vector3.Lerp(Vector3.Lerp(mo[0], mo[1], tx.X), mo[2], tx.Y), mo[3], tx.Z) : peau.Gris ? couleur * MathF.Min(1, tx.X * 2) : couleur * (peau.Delave == 0 ? tx : Vector3.Lerp(tx, new(.3f * tx.X + .59f * tx.Y + .11f * tx.Z), peau.Delave)); }
                    var nv = Vector3.Normalize(A.N * qa + B.N * qb + C.N * qc); var vers = devant + droite * ((px - w / 2f) / k) - dessus * ((py - h / 2f) / k); if (peau.Monde > 0 && peau.Image is { } ip) couleur = Vector3.Min(peau.Teinte * Projeter(ip, peau.L, peau.H, oeil + vers / q, nv, peau.Monde, peau.Serre), Vector3.One); if (peau.Couches.Length > 0) couleur = Melanger(couleur, peau, A.U * qa + B.U * qb + C.U * qc, A.C * qa + B.C * qb + C.C * qc, nv, oeil + vers / q, MathF.Abs(Vector3.Dot(nv, Vector3.Normalize(vers)))); if (Vector3.Dot(nv, vers) > 0) nv = -nv;
                    var lum = .6f + .2f * nv.Y + .55f * MathF.Max(0, Vector3.Dot(nv, soleil)); couleur = Vector3.Clamp(couleur * lum * 1.15f, Vector3.Zero, Vector3.One) * 255; zb[n0] = qz; qui[n0] = numero;
                    (o[n0 * 4], o[n0 * 4 + 1], o[n0 * 4 + 2], o[n0 * 4 + 3]) = ((byte) couleur.X, (byte) couleur.Y, (byte) couleur.Z, 255);
                }
            }
        });
        var fini = new byte[w * h * 4];
        Parallel.For(0, h, y => { for (var x = 0; x < w; x++) { var n = y * w + x; var (mieux, zm) = (-1, 0f); for (var f = 0; f < fils; f++) if (rendus[f].Z[n] > zm) (mieux, zm) = (f, rendus[f].Z[n]); if (mieux < 0) (fini[n * 4], fini[n * 4 + 1], fini[n * 4 + 2], fini[n * 4 + 3]) = (190, 205, 215, 255); else rendus[mieux].O.AsSpan(n * 4, 4).CopyTo(fini.AsSpan(n * 4)); } });
        foreach (var t in points.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var xy = t.Split(','); var n = Math.Clamp(int.Parse(xy[1]) * 2, 0, h - 1) * w + Math.Clamp(int.Parse(xy[0]) * 2, 0, w - 1); var f = Enumerable.Range(0, fils).MaxBy(i => rendus[i].Z[n]); var q = rendus[f].Q[n]; if (q == 0) { Console.WriteLine($"{t} : rien"); continue; }
            var (m, _, hab) = travaux[(q - 1) / 16](); var pa = m!.Parties[(q - 1) % 16]; var ch = Teindre(Section.Choisir(pa.Matiere, hab?.GetValueOrDefault(pa.Numero.ToString())), hab?.GetValueOrDefault("*"), m); var ma = _matieres.Lire(ch);
            Console.WriteLine($"{t} : {noms[(q - 1) / 16]} a {1 / rendus[f].Z[n]:0.0} m, {ch[(ch.LastIndexOf('.') + 1)..]} [{ma.Fond} {ma.Couleur[(ma.Couleur.LastIndexOf('.') + 1)..]} x{ma.Echelle:0.##} {(ma.Teinte is null ? "" : string.Join('/', ma.Teinte.Select(v => v.ToString("0.##"))))} opacite {ma.Opacite[(ma.Opacite.LastIndexOf('.') + 1)..]} {ma.Canal} force {ma.Force}]{string.Concat((ma.Couches ?? []).Select(c => $" + {c.Couleur[(c.Couleur.LastIndexOf('.') + 1)..]} x{c.Echelle:0.##} m{c.Monde:0.##} poids {string.Join('/', c.Poids.Select(v => v.ToString("0.##")))} fixe {c.Fixe:0.##} base {c.Base:0.##} masque {c.Masque:0.##} haut {c.Haut:0.##} {string.Join('/', c.Teinte.Select(v => v.ToString("0.##")))}"))}{(ma.Masque == "" ? "" : " dosee par " + ma.Masque[(ma.Masque.LastIndexOf('.') + 1)..] + "." + ma.CanalMasque)}{(ma.Monde > 0 ? $" projetee {ma.Monde:0.##} m" : "")}");
        }
        using var image = Image.LoadPixelData<Rgba32>(fini, w, h); image.Mutate(x => x.Resize(large, haut)); image.Save(fichier); Console.WriteLine($"{fichier} : {triangles} triangles, {z.Niveaux.Count} niveaux");
    }
}
