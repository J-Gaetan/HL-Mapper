using System.Collections.Concurrent;
using System.Text.Json;
using CUE4Parse.UE4.Assets.Exports.Material;
using CUE4Parse.UE4.Assets.Exports.SkeletalMesh;
using CUE4Parse.UE4.Assets.Exports.StaticMesh;
using CUE4Parse.UE4.Objects.UObject;

namespace HLExtracteur;

/// <summary>Passe en revue chaque modele employe dans le jeu et chacune de ses matieres, du plus vu au moins vu. Pour la mise au point.</summary>
public static class ControleModeles
{
    /// <summary>Couleur moyenne des images, et matieres que le jeu emploie de pres et de loin pour un meme modele : les secondes sont peintes d'avance, elles disent la vraie couleur.</summary>
    private static void Moyennes(Jeu jeu, string sortie, DateTime fin)
    {
        var mats = new Matieres(jeu); var tex = new Textures(mats); var moy = new ConcurrentDictionary<string, string>(); var l = new ConcurrentQueue<string>(); var reste = 0;
        string Moy(string m) { var c = mats.Lire(m); return c.Couleur == "" ? "-" : moy.GetOrAdd(c.Couleur, k => { try { return string.Join(',', tex.Moyenne(k).Select(x => x.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture))); } catch { return "-"; } }); }
        var modeles = File.ReadLines(sortie.Replace(".moy", "") + ".modeles").Select(t => t.Split('\t')).ToList();
        Parallel.ForEach(modeles, new ParallelOptions { MaxDegreeOfParallelism = 3 }, t =>
        {
            if (DateTime.UtcNow > fin) { Interlocked.Increment(ref reste); return; }
            try
            {
                if (jeu.Objet(t[0]) is not UStaticMesh { RenderData.LODs: { Length: > 1 } lods } m) return;
                string Gros(FStaticMeshLODResources x) { var s = x.Sections.Where(s => s.NumTriangles > 0).MaxBy(s => s.NumTriangles); return s is null || s.MaterialIndex >= m.StaticMaterials.Length || m.StaticMaterials[s.MaterialIndex].MaterialInterface is not { IsNull: false } i ? "" : Jeu.CheminAsset(i); }
                var (a, b) = (Gros(lods[0]), Gros(lods[^1])); if (a == "" || b == "" || a == b) return;
                l.Enqueue($"{t[1]}\t{t[0]}\t{a}\t{Moy(a)}\t{b}\t{Moy(b)}\t{lods.Length}");
            }
            catch { }
        });
        File.WriteAllLines(sortie, l); Parallel.ForEach(File.ReadLines(sortie.Replace(".moy", "")).Select(t => t.Split('\t')[1]), new ParallelOptions { MaxDegreeOfParallelism = 3 }, m => { if (DateTime.UtcNow < fin) Moy(m); });
        File.WriteAllLines(sortie + ".textures", moy.Select(m => m.Key + "\t" + m.Value)); Console.WriteLine($"Fini : {l.Count} modeles, {moy.Count} images, {reste} en attente");
    }

    public static void Lancer(Jeu jeu, string sortie, int secondes)
    {
        var fin = DateTime.UtcNow.AddSeconds(secondes); var usages = new ConcurrentDictionary<(string Modele, string Habits), int>(); var exemple = new ConcurrentDictionary<string, string>();
        var liste = sortie.Replace(".moy", "") + ".usages";
        if (!File.Exists(liste))
        {
            // D'abord compter, niveau par niveau ; ce qui est lu reste dans la reserve de l'outil.
            var l = jeu.Niveaux().Select(f => f.PathWithoutExtension).Where(c => !Repertoire.EstSpecial(c)).ToList(); var faits = 0; var tous = true;
            Parallel.ForEach(l, new ParallelOptions { MaxDegreeOfParallelism = 3 }, c =>
            {
                if (DateTime.UtcNow > fin) { tous = false; return; }
                try { if (jeu.Contenu(c) is { } k) foreach (var p in k.Objets.Concat(k.Morceaux)) if (p.Visible && p.CheminMesh != "") { usages.AddOrUpdate((p.CheminMesh, p.Habits), 1, (_, n) => n + 1); exemple.TryAdd(p.CheminMesh, Repertoire.NomCourt(c) + ":" + p.Acteur); } } catch (Exception e) { Console.WriteLine($"{c} {e.Message}"); }
                Interlocked.Increment(ref faits);
            });
            Console.WriteLine($"{faits}/{l.Count} niveaux"); if (!tous) return;
            File.WriteAllLines(liste, usages.OrderByDescending(u => u.Value).Select(u => $"{u.Value}\t{u.Key.Modele}\t{u.Key.Habits}\t{exemple[u.Key.Modele]}"));
        }
        // Puis les modeles, avec leurs matieres d'origine.
        if (sortie.EndsWith(".moy")) { Moyennes(jeu, sortie, fin); return; }
        var vus = File.ReadLines(liste).Select(t => t.Split('\t')).GroupBy(t => t[1]).ToDictionary(g => g.Key, g => (N: g.Sum(t => int.Parse(t[0])), Ex: g.First()[3], Habits: g.Select(t => (N: int.Parse(t[0]), H: t[2])).ToList()));
        var fait = sortie + ".modeles"; var deja = File.Exists(fait) ? File.ReadLines(fait).Select(t => t.Split('\t')[0]).ToHashSet() : []; var lignes = new ConcurrentQueue<string>();
        Parallel.ForEach(vus.OrderByDescending(v => v.Value.N).Where(v => !deja.Contains(v.Key)), new ParallelOptions { MaxDegreeOfParallelism = 3 }, v =>
        {
            if (DateTime.UtcNow > fin) return; var etat = "ok"; var tri = 0; var mats = new List<string>(); var rang = new List<int>();
            try
            {
                switch (jeu.Objet(v.Key))
                {
                    case UStaticMesh m:
                        var lod = m.RenderData?.LODs?.FirstOrDefault(x => x.SkipLod == false && x.Sections.Length > 0) ?? m.RenderData?.LODs?.FirstOrDefault();
                        if (lod is null) { etat = "sans geometrie"; break; }
                        foreach (var s in lod.Sections) { tri += s.NumTriangles; rang.Add(s.MaterialIndex); } foreach (var s in m.RenderData!.LODs.Take(5).SelectMany(x => x.Sections)) if (!rang.Contains(s.MaterialIndex)) rang.Add(s.MaterialIndex);
                        mats = m.StaticMaterials.Select(x => x.MaterialInterface is { IsNull: false } i ? Jeu.CheminAsset(i) : "").ToList(); break;
                    case USkeletalMesh k:
                        var l2 = k.LODModels?.FirstOrDefault(); if (l2 is null) { etat = "sans geometrie"; break; }
                        foreach (var s in l2.Sections) { tri += s.NumTriangles; rang.Add(s.MaterialIndex); } mats = k.SkeletalMaterials.Select(x => x.MaterialInterface is { IsNull: false } i ? Jeu.CheminAsset(i) : "").ToList(); break;
                    case null: etat = "introuvable"; break;
                    case var x: etat = "classe " + x.GetType().Name; break;
                }
            }
            catch (Exception e) { etat = $"{e.GetType().Name} {e.Message.Split('\n')[0]}"; }
            lignes.Enqueue($"{v.Key}\t{v.Value.N}\t{etat}\t{tri}\t{string.Join(',', rang)}\t{string.Join('|', mats)}\t{v.Value.Ex}");
        });
        File.AppendAllLines(fait, lignes); Console.WriteLine($"{deja.Count + lignes.Count}/{vus.Count} modeles"); if (deja.Count + lignes.Count < vus.Count) return;
        // Enfin les matieres, ponderees par ce qui les porte.
        var poids = new Dictionary<string, (int N, string Ex)>(StringComparer.OrdinalIgnoreCase);
        void Peser(string m, int n, string ex) { var (a, e) = poids.GetValueOrDefault(m, (0, ex)); poids[m] = (a + n, e); }
        foreach (var t in File.ReadLines(fait).Select(t => t.Split('\t')))
        {
            var mats = t[5].Split('|'); var rangs = t[4].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).Distinct().ToList();
            foreach (var (n, h) in vus[t[0]].Habits)
            {
                var par = h.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split('=', 2)).Where(x => x[0] != "*").ToDictionary(x => int.Parse(x[0]), x => x[1]);
                foreach (var r in rangs) Peser(par.TryGetValue(r, out var autre) ? autre : r < mats.Length ? mats[r] : "(rang absent)", n, t[0][(t[0].LastIndexOf('.') + 1)..] + " " + t[6]);
            }
        }
        var res = new ConcurrentQueue<(int N, string T)>(); var matieres = new Matieres(jeu); var vides = 0;
        Parallel.ForEach(poids.OrderByDescending(p => p.Value.N), new ParallelOptions { MaxDegreeOfParallelism = 3 }, p =>
        {
            if (DateTime.UtcNow > fin) { Interlocked.Increment(ref vides); return; }
            try { var m = matieres.Lire(p.Key); res.Enqueue((p.Value.N, $"{p.Value.N}\t{p.Key}\t{m.Fond}\t{m.Couleur}\t{(m.Teinte is null ? "" : string.Join(',', m.Teinte.Select(x => x.ToString("0.00"))))}\t{m.Normale}\t{m.Mro}\t{m.Opacite} {m.Canal}\t{(m.Motif is null ? "" : "motif")}{(m.Gris ? "gris" : "")} x{m.Echelle:0.##} delave {m.Delave:0.##}\t{matieres.Lignee(p.Key)}\t{p.Value.Ex}")); }
            catch (Exception e) { res.Enqueue((p.Value.N, $"{p.Value.N}\t{p.Key}\tERREUR {e.Message.Split('\n')[0]}")); }
        });
        File.WriteAllLines(sortie, res.OrderByDescending(r => r.N).Select(r => r.T)); Console.WriteLine($"Fini : {res.Count} matieres, {vides} en attente");
    }
}
