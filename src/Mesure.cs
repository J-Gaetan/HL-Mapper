using System.Diagnostics;
using CUE4Parse.UE4.Assets.Exports.StaticMesh;
using CUE4Parse_Conversion.Dto;
using CUE4Parse_Conversion.Options;

namespace HLExtracteur;

/// <summary>Chronometre la lecture d'une zone, etape par etape.</summary>
public static class Mesure
{
    public static void Lancer(Jeu jeu, Repertoire rep, float x, float y, float rayon)
    {
        var h = Stopwatch.StartNew();
        double Tour() { var t = h.Elapsed.TotalMilliseconds; h.Restart(); return t; }
        var l = new Zone(jeu, rep).Lire(x, y, null, rayon);
        Console.Error.WriteLine($"zone, 1re lecture : {Tour():0} ms");
        for (var i = 0; i < 3; i++) { new Zone(jeu, rep).Lire(x + i * 1000, y, null, rayon); Console.Error.WriteLine($"zone, relue 10 m plus loin : {Tour():0} ms"); }
        Console.Error.WriteLine($"zone lue : {Tour():0} ms, {l.Objets.Count + l.Morceaux.Count} objets, {l.Niveaux.Count} niveaux");
        var chemins = l.Objets.Concat(l.Morceaux).Select(o => o.Quoi.CheminMesh).Where(c => c != "").Distinct().ToList();
        double lecture = 0, octets = 0, perdu = 0, matieres = 0; long taille = 0, sommets = 0, tri = 0; int lus = 0, rates = 0;
        var parLod = new long[3];
        var portees = new HashSet<string>();
        foreach (var c in chemins)
        {
            Tour();
            try
            {
                var f = Modeles.Formes(jeu, c, 3);
                lecture += Tour();
                taille += f.Select((x, d) => (long) x.Octets(null, d).Length).Sum();
                octets += Tour();
                foreach (var s in f[0].Sections) if (s.Matiere != "") portees.Add(s.Matiere);
                sommets += f[0].Sommets; tri += f[0].Indices.Length / 3; lus++;
                for (var i = 0; i < 3; i++) parLod[i] += f[Math.Min(i, f.Count - 1)].Indices.Length / 3;
            }
            catch (Exception) { rates++; perdu += Tour(); }
        }
        Console.WriteLine($"{lus} modeles lus, {rates} absents ; {taille / 1e6:0} Mo envoyes, {sommets / 1e6:0.0} M sommets, {tri / 1e6:0.0} M triangles");
        Tour();
        var m = new Matieres(jeu);
        var textures = new Textures(m);
        var vues = new HashSet<string>(); double lireTextures = 0; long poids = 0;
        foreach (var p in portees) { var d = m.Lire(p); matieres += Tour(); if (d.Couleur != "" && vues.Add(d.Couleur)) { try { poids += textures.Brute(d.Couleur, 512)?.Length ?? 0; } catch (Exception) { /* absente */ } lireTextures += Tour(); } }
        Console.WriteLine($"lecture {lecture:0} ms, envoi {octets:0} ms, absents {perdu:0} ms, {portees.Count} materiaux {matieres:0} ms, {vues.Count} textures {lireTextures:0} ms ({poids / 1e6:0} Mo)");
        Console.WriteLine("triangles par niveau de detail : " + string.Join("  ", parLod.Select(v => $"{v / 1e6:0.00} M")));
    }
}
