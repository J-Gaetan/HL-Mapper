using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HLExtracteur;

/// <summary>Les cartes de l'utilisateur, dans sortie/projets. L'editeur et l'application ouvrent les memes.</summary>
public sealed class Projets(string sortie)
{
    private readonly object _verrou = new();
    private string Dossier => Path.Combine(sortie, "projets");

    public sealed record Garde(bool ok, bool conflit, string marque);

    public static string Nom(string? nom) => nom is not null && Regex.IsMatch(nom, "^(?!(con|prn|aux|nul|com[0-9]|lpt[0-9])$)[a-z0-9][a-z0-9_-]{0,39}$") ? nom
        : throw new Probleme("Nom de carte : minuscules, chiffres, - et _ seulement.");

    private string Fichier(string nom) => Path.Combine(Dossier, Nom(nom) + ".json");

    public List<(string Nom, DateTime Date)> Liste()
    {
        Directory.CreateDirectory(Dossier);
        return [.. new DirectoryInfo(Dossier).GetFiles("*.json").OrderByDescending(f => f.LastWriteTime).Select(f => (Path.GetFileNameWithoutExtension(f.Name), f.LastWriteTime))];
    }

    /// <summary>Marque l'etat d'un projet sur le disque : elle change des que quelqu'un l'enregistre. Vide s'il n'existe pas.</summary>
    public string Marque(string? nom) { var f = new FileInfo(Fichier(nom ?? "")); return f.Exists ? $"{f.LastWriteTimeUtc.Ticks:x}-{f.Length:x}" : ""; }

    public JsonObject Lire(string? nom)
    {
        var f = Fichier(nom ?? "");
        if (!File.Exists(f)) throw new Probleme($"Projet introuvable : {nom}");
        lock (_verrou)
        {
            var marque = Marque(nom);
            var p = JsonNode.Parse(File.ReadAllText(f))!.AsObject();
            p["marque"] = marque;
            return p;
        }
    }

    /// <summary>Enregistre. Si l'autre fenetre a change la carte entre-temps, rien n'est ecrase : ce qu'on voulait ecrire part dans l'historique et on le dit.</summary>
    public Garde Garder(JsonObject projet)
    {
        var nom = Nom(projet["nom"]?.GetValue<string>());
        lock (_verrou)
        {
            var f = Fichier(nom);
            var connue = projet["marque"]?.GetValue<string>();
            projet.Remove("marque");
            if (connue is { Length: > 0 } && Marque(nom) is { Length: > 0 } ici && ici != connue)
            {
                foreach (var k in new[] { "depuis", "archiver" }) projet.Remove(k);
                Directory.CreateDirectory(Copies(nom));
                Ecrire(Path.Combine(Copies(nom), $"{DateTime.Now:yyyyMMdd-HHmmss}.json"), projet);
                return new Garde(false, true, ici);
            }
            Archiver(nom, projet["archiver"]?.GetValue<bool>() == true);
            // Le brouillon devient un vrai projet : il part dans l'historique, la prochaine carte recommence a vide.
            if (projet["depuis"]?.GetValue<string>() is { } depuis && Nom(depuis) != nom && File.Exists(Fichier(depuis)))
            {
                Archiver(depuis, true);
                File.Delete(Fichier(depuis));
            }
            projet.Remove("depuis"); projet.Remove("archiver");
            Directory.CreateDirectory(Dossier);
            Ecrire(f, projet);
            return new Garde(true, false, Marque(nom));
        }
    }

    private string Copies(string nom) => Path.Combine(Dossier, "sauvegardes", nom);
    private static DateTime? Instant(string version) => DateTime.TryParseExact(version, "yyyyMMdd-HHmmss", null, System.Globalization.DateTimeStyles.None, out var d) ? d : null;

    /// <summary>Range une copie de l'etat enregistre : une toutes les cinq minutes au plus, sauf demande expresse.</summary>
    private void Archiver(string nom, bool force)
    {
        var f = Fichier(nom);
        if (!File.Exists(f)) return;
        var copies = Copies(nom);
        Directory.CreateDirectory(copies);
        var l = new DirectoryInfo(copies).GetFiles("*.json").Select(x => (x, d: Instant(Path.GetFileNameWithoutExtension(x.Name)))).Where(x => x.d is not null).OrderByDescending(x => x.d).ToList();
        var ici = DateTime.Now;
        if (!force && l.Count > 0 && ici - l[0].d!.Value < TimeSpan.FromMinutes(5)) return;
        File.Copy(f, Path.Combine(copies, $"{ici:yyyyMMdd-HHmmss}.json"), true);
        // Tout sur deux heures, puis une version par heure sur deux jours, puis une par jour.
        var vus = new HashSet<string>();
        foreach (var (x, d) in l)
        {
            var age = ici - d!.Value;
            if (age < TimeSpan.FromHours(2)) continue;
            var cle = age < TimeSpan.FromDays(2) ? $"{d:yyyyMMddHH}" : $"{d:yyyyMMdd}";
            if (!vus.Add(cle) || age > TimeSpan.FromDays(90)) x.Delete();
        }
    }

    public object Versions(string? nom)
    {
        nom = Nom(nom);
        var d = new DirectoryInfo(Copies(nom));
        if (!d.Exists) return Array.Empty<object>();
        return d.GetFiles("*.json").Select(f => (f, d: Instant(Path.GetFileNameWithoutExtension(f.Name)))).Where(x => x.d is not null).OrderByDescending(x => x.d).Take(80).Select(x =>
        {
            var n = -1;
            try { using var j = JsonDocument.Parse(File.ReadAllBytes(x.f.FullName)); n = j.RootElement.GetProperty("modifs").GetArrayLength(); }
            catch (Exception e) when (e is JsonException or IOException or KeyNotFoundException or InvalidOperationException) { /* version illisible : on le dit dans la liste */ }
            return new { version = Path.GetFileNameWithoutExtension(x.f.Name), date = x.d!.Value.ToString("yyyy-MM-dd HH:mm"), n };
        }).ToList();
    }

    public object Revenir(JsonObject d)
    {
        var nom = Nom(d["nom"]?.GetValue<string>());
        var version = d["version"]?.GetValue<string>() ?? "";
        var f = Path.Combine(Copies(nom), version + ".json");
        if (Instant(version) is null || !File.Exists(f)) throw new Probleme("Version introuvable.");
        lock (_verrou)
        {
            var contenu = JsonNode.Parse(File.ReadAllText(f))!.AsObject();
            Archiver(nom, true); // l'etat actuel reste dans la liste : on peut toujours y revenir
            contenu["nom"] = nom;
            Ecrire(Fichier(nom), contenu);
        }
        return new { ok = true };
    }

    public static void Ecrire(string fichier, JsonNode contenu)
    {
        File.WriteAllText(fichier + ".tmp", contenu.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        File.Move(fichier + ".tmp", fichier, true);
    }
}
