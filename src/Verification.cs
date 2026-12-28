using System.Text;
using System.Text.Json;
using CUE4Parse.UE4.Objects.Core.Math;

namespace HLExtracteur;

/// <summary>Compare un scan fait en jeu avec les fichiers : identifiants et positions.</summary>
public static class Verification
{
    private sealed record Vu(string Cle, string Mesh, FVector Position);

    public static void Lancer(string fichier, Reglages r, Jeu jeu, Repertoire rep)
    {
        if (!File.Exists(fichier)) throw new Probleme($"Scan introuvable : {fichier}");
        List<Vu> scan;
        FVector centre;
        float rayon;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(fichier));
            var racine = doc.RootElement;
            if (racine.TryGetProperty("source", out _)) throw new Probleme("Ce fichier vient de l'extracteur. Il faut un scan fait en jeu avec /hlscan.");
            centre = V(racine.GetProperty("center"));
            rayon = racine.GetProperty("radius").GetSingle();
            scan = racine.GetProperty("objects").EnumerateArray().Select(o => new Vu(o.GetProperty("key").GetString()!,
                Nom(o.GetProperty("mesh").ValueKind == JsonValueKind.String ? o.GetProperty("mesh").GetString()! : ""), V(o.GetProperty("position")))).ToList();
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { throw new Probleme($"Scan illisible : {e.Message}"); }

        // Marge de 20 m : un objet deplace au bord ne doit pas compter comme absent.
        var lu = new Zone(jeu, rep).Lire(centre.X, centre.Y, centre.Z, rayon + 2000).Objets.Select(o => o.Quoi)
            .Select(o => new Vu(o.Cle, Nom(o.CheminMesh), o.Monde.Translation)).ToList();
        var parCle = lu.ToDictionary(o => o.Cle);
        var parNiveau = lu.GroupBy(o => Avant(o.Cle)).ToDictionary(g => g.Key, g => g.Count());

        var t = new StringBuilder();
        var memes = scan.Where(s => parCle.ContainsKey(s.Cle)).ToList();
        var places = memes.Where(s => (parCle[s.Cle].Position - s.Position).Size() < 5).ToList();
        t.AppendLine($"Scan : {scan.Count} objets. Fichiers : {lu.Count} objets dans la meme zone.");
        t.AppendLine($"Identifiants identiques : {memes.Count} ({Pourcent(memes.Count, scan.Count)}), dont {places.Count} a la meme position (moins de 5 cm).");
        t.AppendLine();
        t.AppendLine("Par niveau (scan / identifiants retrouves / objets dans les fichiers / decalage median en cm) :");
        foreach (var g in scan.GroupBy(s => Avant(s.Cle)).OrderByDescending(g => g.Count()))
        {
            var communs = g.Where(s => parCle.ContainsKey(s.Cle)).Select(s => s.Position - parCle[s.Cle].Position).ToList();
            var ecart = communs.Count == 0 ? "?" : $"{Mediane(communs, v => v.X):0.0} ; {Mediane(communs, v => v.Y):0.0} ; {Mediane(communs, v => v.Z):0.0}";
            t.AppendLine($"  {g.Key} : {g.Count()} / {communs.Count} / {parNiveau.GetValueOrDefault(g.Key)} / {ecart}");
        }

        var absents = scan.Where(s => !parCle.ContainsKey(s.Cle)).ToList();
        if (absents.Count > 0)
        {
            t.AppendLine();
            t.AppendLine($"Identifiants introuvables : {absents.Count}. Exemples, avec l'objet des fichiers le plus proche qui a le meme modele :");
            foreach (var s in absents.OrderBy(s => s.Mesh == "").ThenBy(s => s.Cle, StringComparer.Ordinal).Take(40))
            {
                var voisin = lu.Where(o => o.Mesh.Equals(s.Mesh, StringComparison.OrdinalIgnoreCase)).MinBy(o => (o.Position - s.Position).Size());
                t.AppendLine($"  jeu      {s.Cle}   {s.Mesh}");
                t.AppendLine(voisin is null ? "  fichiers aucun" : $"  fichiers {voisin.Cle}   a {(voisin.Position - s.Position).Size():0.0} cm");
            }
        }
        var sortie = Path.Combine(r.Sortie, "verification.txt");
        File.WriteAllText(sortie, t.ToString());
        Console.WriteLine(string.Join(Environment.NewLine, t.ToString().Split('\n').Take(16).Select(x => x.TrimEnd())));
        Console.WriteLine($"Rapport complet : {sortie}");
    }

    private static string Avant(string cle) => cle.IndexOf(':') is >= 0 and var i ? cle[..i] : cle;
    private static string Nom(string mesh) => mesh[(mesh.LastIndexOfAny(['.', '/']) + 1)..];
    private static string Pourcent(int a, int b) => b == 0 ? "0 %" : $"{100.0 * a / b:0.0} %";
    private static FVector V(JsonElement e) => new(e.GetProperty("x").GetSingle(), e.GetProperty("y").GetSingle(), e.GetProperty("z").GetSingle());
    private static float Mediane(List<FVector> l, Func<FVector, float> f) => l.Select(f).Order().ElementAt(l.Count / 2);
}
