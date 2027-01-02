using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace HLExtracteur;

/// <summary>
/// Met les modeles importes au format du jeu. Seul Unreal Engine 4.27, le moteur du jeu, sait le faire : l'Atelier lui prepare le travail, le lance sans fenetre, et recupere les paquets.
/// Le resultat est garde par carte : tant que ses modeles ne changent pas, il ressert.
/// </summary>
public sealed class Conversion(Reglages r, Func<Jeu> jeu)
{
    private const long TropGros = 512L << 20, TropLourd = 2L << 30; // limites d'Arcane MP, par fichier et par ressource
    private readonly object _verrou = new();
    private volatile string _texte = "", _erreur = "", _carte = ""; private volatile bool _enCours; private Process? _processus; private DateTime _debut; private volatile bool _arret;

    public JsonObject Etat() => new() { ["enCours"] = _enCours, ["texte"] = _texte, ["erreur"] = _erreur, ["carte"] = _carte, ["secondes"] = _enCours ? (int) (DateTime.UtcNow - _debut).TotalSeconds : 0 };

    // ---------------------------------------------------------------- ou est Unreal

    private static string Editeur(string racine) => Path.Combine(racine, "Engine", "Binaries", "Win64", "UE4Editor-Cmd.exe");
    private static string Fabrique(string racine) => Path.Combine(racine, "Engine", "Build", "BatchFiles", "RunUAT.bat");
    private static bool Bon(string racine) => racine != "" && File.Exists(Editeur(racine)) && File.Exists(Fabrique(racine));

    /// <summary>Accepte le dossier d'Unreal, son sous-dossier Engine, ou le dossier qui contient UE_4.27.</summary>
    public static string Verifier(string dossier)
    {
        dossier = dossier.Trim().Trim('"').TrimEnd('\\', '/'); if (dossier == "") return "";
        foreach (var d in new[] { dossier, Path.GetDirectoryName(dossier) ?? "", Path.Combine(dossier, "UE_4.27") }) if (Bon(d)) return d;
        throw new Probleme(Directory.Exists(dossier) ? $"Ce n'est pas Unreal Engine 4.27 : il manque Engine\\Binaries\\Win64\\UE4Editor-Cmd.exe dans {dossier}" : $"Dossier introuvable : {dossier}");
    }

    /// <summary>Le dossier d'Unreal 4.27 : celui des reglages, celui que note le lanceur d'Epic, ou l'endroit habituel. Vide s'il n'est pas la.</summary>
    public string Unreal()
    {
        if (Bon(r.Unreal)) return r.Unreal; var l = new List<string>();
        try
        {
            var f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "UnrealEngineLauncher", "LauncherInstalled.dat");
            if (File.Exists(f)) foreach (var x in JsonNode.Parse(File.ReadAllText(f))?["InstallationList"]?.AsArray() ?? []) if (x?["AppName"]?.GetValue<string>() == "UE_4.27" && x["InstallLocation"]?.GetValue<string>() is { } ou) l.Add(ou);
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException or UnauthorizedAccessException) { /* lanceur absent ou autre format */ }
        if (OperatingSystem.IsWindows()) foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed)) l.AddRange(new[] { @"Program Files\Epic Games\UE_4.27", @"Epic Games\UE_4.27", @"Epic\UE_4.27", "UE_4.27" }.Select(x => Path.Combine(d.Name, x)));
        return l.FirstOrDefault(Bon) ?? "";
    }

    // ---------------------------------------------------------------- noms dans le jeu

    private static string Court(string nom) => Regex.Replace(nom, "[^A-Za-z0-9_]+", "_").Trim('_');
    public static string Contenu(string carte) => $"/Game/Mods/HLMap_{Court(carte)}";
    /// <summary>Le nom en jeu change avec le contenu du fichier, et avec la facon de convertir : un joueur ne garde jamais l'ancienne version sous le meme nom.</summary>
    public static string NomEnJeu(Perso.Fiche f) => f.Nom + "_" + f.Version + (char) ('a' + Forme - 1) + (f.Fois == 1 ? "" : "x" + (int) MathF.Round(f.Fois * 100));
    public static string CheminEnJeu(string carte, Perso.Fiche f) => $"{Contenu(carte)}/{NomEnJeu(f)}.{NomEnJeu(f)}";
    private static string NomMatiere(Perso.Fiche f, int rang) => $"M_{Regex.Replace(NomEnJeu(f), "^SM_", "")}_{rang}";
    /// <summary>La matiere d'un modele importe, pour en habiller un autre objet.</summary>
    public static string MatiereEnJeu(string carte, Perso.Fiche f, string matiere) { var n = NomMatiere(f, Perso.Rang(f, matiere)); return $"{Contenu(carte)}/{n}.{n}"; }

    /// <summary>Unreal refuse les espaces et les accents dans ses chemins.</summary>
    private string Atelier
    {
        get
        {
            var d = Path.Combine(Path.GetFullPath(r.Sortie), "conversion"); if (d.All(c => c is > ' ' and < (char) 127) && d.Length < 110) return d;
            return Path.Combine(Path.GetPathRoot(Path.GetFullPath(r.Sortie)) ?? "C:\\", "HLMapBuild");
        }
    }
    /// <summary>Change quand la facon de convertir change : ce qui a ete fait avant est alors refait.</summary>
    public const int Forme = 2;
    private string Pret(string carte) => Path.Combine(r.Sortie, "modeles-convertis", carte);

    /// <summary>Les paquets deja faits pour cette carte, s'ils contiennent tous ces modeles. Nul sinon.</summary>
    public (string Dossier, List<string> Paquets)? Prete(string carte, IEnumerable<Perso.Fiche> modeles)
    {
        var d = Pret(carte); var f = Path.Combine(d, "modeles.json"); if (!File.Exists(f)) return null;
        try
        {
            var j = JsonNode.Parse(File.ReadAllText(f))!; var faits = j["modeles"]!.AsArray().Select(x => x!.GetValue<string>()).ToHashSet(StringComparer.OrdinalIgnoreCase); var paquets = j["paquets"]!.AsArray().Select(x => x!.GetValue<string>()).ToList();
            if (j["forme"]?.GetValue<int>() != Forme) return null; // fait par une version d'avant, que le jeu ne sait pas lire
            return modeles.All(m => faits.Contains(NomEnJeu(m))) && paquets.Count > 0 && paquets.All(p => File.Exists(Path.Combine(d, p))) ? (d, paquets) : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or NullReferenceException or IOException) { return null; }
    }

    // ---------------------------------------------------------------- lancer

    public void Arreter() { _arret = true; lock (_verrou) try { _processus?.Kill(true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { /* deja fini */ } }

    /// <summary>Part en arriere-plan. Une seule conversion a la fois.</summary>
    public void Lancer(string carte, List<Perso.Fiche> modeles)
    {
        var unreal = Unreal(); if (unreal == "") throw new Probleme("Unreal Engine 4.27 est introuvable : indique son dossier."); if (modeles.Count == 0) throw new Probleme("Aucun modèle à convertir.");
        lock (_verrou) { if (_enCours) throw new Probleme("Une conversion est déjà en cours."); (_enCours, _erreur, _carte, _texte, _debut, _arret) = (true, "", carte, "Préparation des modèles…", DateTime.UtcNow, false); }
        new Thread(() =>
        {
            try { Convertir(carte, modeles, unreal); _texte = "Modèles convertis."; }
            catch (Exception e) { if (e is not Probleme) Serilog.Log.Error(e, "Conversion"); _erreur = _arret ? "Conversion arrêtée." : e.Message; _texte = ""; }
            finally { _enCours = false; }
        }) { IsBackground = true, Name = "Conversion" }.Start();
    }

    private void Convertir(string carte, List<Perso.Fiche> modeles, string unreal)
    {
        var lieu = Path.Combine(Atelier, carte); var projet = Path.Combine(lieu, "Phoenix"); var sorti = Path.Combine(lieu, "Sorti"); var contenu = Contenu(carte); var journal = Path.Combine(lieu, "conversion.log");
        foreach (var d in new[] { Path.Combine(lieu, "modeles"), Path.Combine(projet, "Content"), sorti, Path.Combine(projet, "Saved", "Cooked"), Path.Combine(projet, "Saved", "StagedBuilds") }) if (Directory.Exists(d)) Directory.Delete(d, true);
        Directory.CreateDirectory(lieu);
        var code = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(string.Join('|', modeles.Select(NomEnJeu).Order(StringComparer.Ordinal)) + "|" + Forme))).ToLowerInvariant()[..6]; var numero = Numero(carte + code);
        var (travail, resultat) = Preparer(Path.Combine(lieu, "modeles"), contenu, numero, modeles); Projet(projet, contenu);

        _texte = "1 sur 3 : Unreal lit tes modèles…"; File.WriteAllText(journal, "");
        Executer(journal, "IMPORT", Editeur(unreal), [Path.Combine(projet, "PhoenixImport.uproject"), "-run=pythonscript", $"-script={Path.Combine(projet, "Content", "Python", "importer.py").Replace('\\', '/')}", "-unattended", "-nosplash", "-nullrhi", "-stdout"], lieu, travail);
        if (!File.Exists(resultat)) throw new Probleme($"Unreal n'a pas lu les modèles. Le détail est dans {journal}");
        var dit = JsonNode.Parse(File.ReadAllText(resultat))!; if (dit["erreur"]?.GetValue<string>() is { Length: > 0 } mal) { Serilog.Log.Error("Unreal : {Erreur}", mal); throw new Probleme($"Unreal refuse un modèle : {mal.Trim().Split('\n')[^1]}. Le détail est dans {journal}"); }

        _texte = "2 sur 3 : Unreal prépare les fichiers du jeu. C'est long la première fois…";
        var fin = Executer(journal, "COOK", Fabrique(unreal), ["BuildCookRun", $"-project={Path.Combine(projet, "Phoenix.uproject")}", "-noP4", "-utf8output", "-platform=Win64", "-clientconfig=Shipping", "-installed", "-nocompile", "-nocompileeditor", "-cook", "-stage", "-pak", "-iostore", "-manifests", $"-stagingdirectory={sorti}"], lieu, travail);
        if (fin != 0) throw new Probleme($"Unreal n'a pas pu préparer les fichiers (code {fin}). Le détail est dans {journal}");

        _texte = "3 sur 3 : mise au format du jeu…"; var trouve = Directory.Exists(sorti) ? Directory.EnumerateFiles(sorti, $"pakchunk{numero}-WindowsNoEditor.utoc", SearchOption.AllDirectories).FirstOrDefault() : null; var nu = trouve?[..^5] ?? "";
        var manque = trouve is null ? ["pak", "ucas", "utoc"] : new[] { "pak", "ucas" }.Where(e => !File.Exists($"{nu}.{e}")).ToList(); if (manque.Count > 0) throw new Probleme($"Unreal n'a pas rendu tous les fichiers (il manque : {string.Join(", ", manque)}). Le détail est dans {journal}");
        var prets = Pret(carte); if (Directory.Exists(prets)) Directory.Delete(prets, true); Directory.CreateDirectory(prets); var nom = $"z_{carte}_{code}_P"; var vers = Path.Combine(prets, nom);
        File.Copy(nu + ".pak", vers + ".pak", true); Paquet.Adapter(nu, JsonNode.Parse(File.ReadAllText(travail))!.AsObject(), vers); var noms = new[] { ".pak", ".ucas", ".utoc" }.Select(e => nom + e).ToList();
        if (noms.Any(n => new FileInfo(Path.Combine(prets, n)).Length > TropGros) || noms.Sum(n => new FileInfo(Path.Combine(prets, n)).Length) >= TropLourd) throw new Probleme("Tes modèles sont trop lourds pour Arcane MP : 512 Mo par fichier, 2 Go en tout. Répartis-les sur plusieurs cartes, ou réduis leurs images.");
        Projets.Ecrire(Path.Combine(prets, "modeles.json"), new JsonObject { ["forme"] = Forme, ["modeles"] = new JsonArray([.. modeles.Select(m => (JsonNode) NomEnJeu(m))]), ["paquets"] = new JsonArray([.. noms.Select(n => (JsonNode) n)]) });
    }

    /// <summary>Un numero de paquet propre a chaque version, pour que deux cartes ne se melangent pas.</summary>
    private static int Numero(string de) { uint h = 2166136261; foreach (var c in de) h = (h ^ c) * 16777619; return 1000 + (int) (h % 20000); }

    /// <summary>Ecrit les FBX, les images et la liste du travail. Rend le chemin de la liste et celui ou Unreal repondra.</summary>
    public (string Travail, string Resultat) Preparer(string dossier, string contenu, int numero, List<Perso.Fiche> modeles)
    {
        Directory.CreateDirectory(dossier); var textures_ = new Textures(new Matieres(jeu())); var l = new JsonArray(); string Ligne(string c) => c.Replace('\\', '/');
        foreach (var f in modeles)
        {
            var (textures, matieres, faites, secours) = (new JsonArray(), new JsonArray(), new Dictionary<string, string>(), new List<(string, float[], string)>()); var base_ = NomEnJeu(f); var racine = Regex.Replace(base_, "^SM_", "");
            string Poser(byte[] image, char genre, int k)
            {
                var cle = genre + Convert.ToHexString(SHA1.HashData(image)); if (faites.TryGetValue(cle, out var deja)) return deja; // la meme image sert souvent a plusieurs materiaux
                var nom = $"T_{racine}_{k}{genre}"; var fichier = Path.Combine(dossier, nom + ".png"); File.WriteAllBytes(fichier, image);
                textures.Add(new JsonObject { ["name"] = nom, ["file"] = Ligne(fichier), ["kind"] = genre switch { 'N' => "relief", 'S' => "surface", _ => "couleur" } }); return faites[cle] = nom;
            }
            foreach (var (s, k) in f.Forme.Sections.Select((s, k) => (s, k)))
            {
                var n = int.Parse(Regex.Match(s.Matiere, @"/M(\d+)\.").Groups[1].Value); var m = n > 0 ? f.Glb.Matieres[n - 1] : new MatiereGlb("", [.6f, .6f, .6f, 1], -1, -1, -1, -1, [0, 0, 0], 0, .8f, "opaque", .5f, false);
                _texte = $"Préparation de {f.Titre}…"; var images = textures_.PourJeu(f, m).ToDictionary(x => x.Key, x => Poser(x.Value, x.Key, k)); string De(char g) => images.GetValueOrDefault(g, ""); string En(char g, string sinon) => De(g) is { Length: > 0 } t ? $"{contenu}/{t}" : sinon;
                // Ce que le jeu lira : voir Paquet. Ce qu'Unreal fabrique ici n'est qu'un materiau d'attente, qui emploie les memes images.
                var (parent, surface) = Paquet.Parent(m.Fond, m.DeuxFaces); var (voulues, nombres) = (new JsonObject { ["Diffuse Map"] = En('C', ""), ["Normal Map"] = En('N', Paquet.Plat) }, new JsonObject()); if (surface != "") { voulues[surface] = En('S', ""); voulues["Emissive Map"] = En('E', Paquet.Noir); nombres["Emissive Brightness"] = De('E') == "" ? 0 : m.Eclat.Max(); nombres["UV scale"] = f.Fois; }
                matieres.Add(new JsonObject
                {
                    ["slot"] = $"M{k}", ["name"] = NomMatiere(f, k), ["base"] = De('C'), ["normal"] = De('N'), ["surface"] = De('S'), ["light"] = De('E'), ["game"] = new JsonObject { ["parent"] = parent, ["images"] = voulues, ["nombres"] = nombres },
                });
                secours.Add(($"M{k}", m.Teinte, Ligne(Path.Combine(dossier, De('C') + ".png"))));
            }
            var fbx = Path.Combine(dossier, base_ + ".fbx"); Fbx.Ecrire(fbx, base_, f.Forme, secours); var chocs = Path.Combine(dossier, base_ + ".chocs"); File.WriteAllBytes(chocs, Chocs.Ecrire(f.Forme));
            l.Add(new JsonObject { ["name"] = base_, ["fbx"] = Ligne(fbx), ["collision"] = Ligne(chocs), ["textures"] = textures, ["materials"] = matieres });
        }
        var (travail, resultat) = (Path.Combine(dossier, "travail.json"), Path.Combine(dossier, "resultat.json")); File.Delete(resultat);
        Projets.Ecrire(travail, new JsonObject { ["content_path"] = contenu, ["chunk"] = numero, ["result"] = Ligne(resultat), ["meshes"] = l });
        return (travail, resultat);
    }

    /// <summary>Le jeu s'appelle Phoenix en interne : le projet porte le meme nom. Le second sert a l'import, avec ses modules en plus ; dans le premier, ils obligeraient a compiler.</summary>
    private static void Projet(string projet, string contenu)
    {
        Directory.CreateDirectory(Path.Combine(projet, "Config")); Directory.CreateDirectory(Path.Combine(projet, "Content", "Python")); var sans = new UTF8Encoding(false);
        JsonObject P() => new() { ["FileVersion"] = 3, ["EngineAssociation"] = "4.27", ["Category"] = "", ["Description"] = "" };
        var avec = P(); avec["Plugins"] = new JsonArray(new[] { "PythonScriptPlugin", "EditorScriptingUtilities" }.Select(n => (JsonNode) new JsonObject { ["Name"] = n, ["Enabled"] = true }).ToArray());
        File.WriteAllText(Path.Combine(projet, "Phoenix.uproject"), P().ToJsonString(), sans); File.WriteAllText(Path.Combine(projet, "PhoenixImport.uproject"), avec.ToJsonString(), sans);
        File.WriteAllText(Path.Combine(projet, "Config", "DefaultEngine.ini"), "[/Script/EngineSettings.GameMapsSettings]\nGameDefaultMap=/Engine/Maps/Entry\nEditorStartupMap=/Engine/Maps/Entry\n", sans);
        File.WriteAllText(Path.Combine(projet, "Config", "DefaultGame.ini"), $"[/Script/UnrealEd.ProjectPackagingSettings]\nUsePakFile=True\nbUseIoStore=True\nbGenerateChunks=True\nbShareMaterialShaderCode=False\nbSharedMaterialNativeLibraries=False\nbCompressed=False\n+DirectoriesToAlwaysCook=(Path=\"{contenu}\")\n", sans);
        using var s = typeof(Conversion).Assembly.GetManifestResourceStream("unreal/importer.py")!; using var f = File.Create(Path.Combine(projet, "Content", "Python", "importer.py")); s.CopyTo(f);
    }

    private int Executer(string journal, string titre, string programme, string[] arguments, string dossier, string travail)
    {
        var info = new ProcessStartInfo { WorkingDirectory = dossier, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        if (OperatingSystem.IsWindows() && programme.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
        {
            // Un .bat range sous "Program Files" ne se lance proprement qu'entre deux paires de guillemets.
            info.FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe"); info.Arguments = $"/d /s /c \"\"{programme}\" {string.Join(' ', arguments)}\"";
        }
        else { info.FileName = programme; foreach (var a in arguments) info.ArgumentList.Add(a); }
        info.Environment["ATELIER_TRAVAIL"] = travail;
        if (_arret) throw new Probleme("Conversion arrêtée.");
        using var e = new StreamWriter(new FileStream(journal, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true }; e.WriteLine($"\n===== {titre}\n{programme} {string.Join(' ', arguments)}");
        Process p; try { p = Process.Start(info)!; } catch (System.ComponentModel.Win32Exception x) { throw new Probleme($"Unreal n'a pas pu démarrer : {x.Message}"); }
        using (p)
        {
            lock (_verrou) _processus = p; p.StandardInput.Close(); void Noter(object _, DataReceivedEventArgs d) { if (d.Data is null) return; lock (e) e.WriteLine(d.Data); }
            p.OutputDataReceived += Noter; p.ErrorDataReceived += Noter; p.BeginOutputReadLine(); p.BeginErrorReadLine(); p.WaitForExit(); lock (_verrou) _processus = null;
            if (_arret) throw new Probleme("Conversion arrêtée."); return p.ExitCode;
        }
    }
}
