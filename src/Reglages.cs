using System.Text.Json;
using System.Text.RegularExpressions;

namespace HLExtracteur;

public class Probleme(string message) : Exception(message);

/// <summary>Reglages gardes dans reglages.json, a cote du programme.</summary>
public class Reglages
{
    public string Jeu { get; set; } = "";
    public string Sortie { get; set; } = "";
    public string CleAes { get; set; } = "";
    public string Mappings { get; set; } = "";
    public string Ressources { get; set; } = "";
    public string Compte { get; set; } = "";
    /// <summary>Laisser en place les murs invisibles du jeu, meme sous un objet deplace ou masque.</summary>
    public bool GarderMurs { get; set; }
    /// <summary>Serveur sur une autre machine : prend le pas sur Ressources.</summary>
    public Distant Distant { get; set; } = new();
    /// <summary>Dossier d'Unreal Engine 4.27, s'il n'est pas a sa place habituelle. Il convertit les modeles importes.</summary>
    public string Unreal { get; set; } = "";
    public string Version { get; set; } = "GAME_HogwartsLegacy";

    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true };
    /// <summary>Le programme est range dans un sous-dossier ; tout le reste va a cote du .bat.</summary>
    public static string Racine
    {
        get
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
            return d.Name == "programme" && d.Parent is { } parent ? parent.FullName : d.FullName;
        }
    }

    private static string Fichier => Path.Combine(Racine, "reglages.json");

    public static Reglages Lire()
    {
        Reglages r;
        try { r = JsonSerializer.Deserialize<Reglages>(File.ReadAllText(Fichier)) ?? new(); }
        catch (FileNotFoundException) { r = new(); }
        catch (JsonException e) { throw new Probleme($"reglages.json est abime : {e.Message}"); }
        if (r.Sortie == "") r.Sortie = Path.Combine(Racine, "sortie");
        if (r.Jeu == "") r.Jeu = Chercher() ?? "";
        return r;
    }

    public void Ecrire() => File.WriteAllText(Fichier, JsonSerializer.Serialize(this, Format));

    /// <summary>Accepte le dossier du jeu ou directement celui des archives.</summary>
    public string DossierPaks()
    {
        if (Jeu == "") throw new Probleme("Le jeu n'a pas ete trouve. Lance : regler jeu \"C:\\...\\Hogwarts Legacy\"");
        foreach (var d in new[] { Path.Combine(Jeu, "Phoenix", "Content", "Paks"), Path.Combine(Jeu, "Content", "Paks"), Jeu })
            if (Directory.Exists(d) && (Directory.EnumerateFiles(d, "*.utoc").Any() || Directory.EnumerateFiles(d, "*.pak").Any()))
                return d;
        if (Directory.Exists(Jeu) && Directory.EnumerateFiles(Jeu, "*.uproject").Any()) return Jeu;
        throw new Probleme($"Aucune archive .pak ou .utoc dans : {Jeu}");
    }

    private static string? Chercher()
    {
        const string nom = "Hogwarts Legacy";
        var steam = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        var bibliotheques = new List<string> { steam };
        var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf))
            bibliotheques.AddRange(Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\"").Select(m => m.Groups[1].Value.Replace(@"\\", @"\")));
        foreach (var b in bibliotheques)
        {
            var d = Path.Combine(b, "steamapps", "common", nom);
            if (Directory.Exists(d)) return d;
        }
        var epic = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
        if (!Directory.Exists(epic)) return null;
        foreach (var f in Directory.EnumerateFiles(epic, "*.item"))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(f));
                var titre = doc.RootElement.GetProperty("DisplayName").GetString();
                var lieu = doc.RootElement.GetProperty("InstallLocation").GetString();
                if (titre == nom && Directory.Exists(lieu)) return lieu;
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or IOException) { /* autre jeu ou manifeste incomplet */ }
        }
        return null;
    }
}
