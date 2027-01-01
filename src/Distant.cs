using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace HLExtracteur;

/// <summary>Serveur Arcane MP sur une autre machine, joint en SFTP. Le client SSH de Windows fait le travail : aucun mot de passe ne passe par ici.</summary>
public sealed class Distant
{
    public string Adresse { get; set; } = "";
    public int Port { get; set; } = 22;
    public string Utilisateur { get; set; } = "";
    /// <summary>Dossier resources du serveur.</summary>
    public string Dossier { get; set; } = "";

    [System.Text.Json.Serialization.JsonIgnore] public bool Actif => Adresse != "";
    private string Compte => $"{Utilisateur}@{Adresse}";

    public static string Cle => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "atelier_de_carte");

    public void Verifier()
    {
        if (!Regex.IsMatch(Adresse, @"^[A-Za-z0-9][A-Za-z0-9.\-]*$")) throw new Probleme("Adresse du serveur invalide : mets seulement son nom ou son IP, par exemple 51.75.10.20.");
        if (!Regex.IsMatch(Utilisateur, @"^[A-Za-z0-9_][A-Za-z0-9._\-]*$")) throw new Probleme("Nom d'utilisateur invalide : c'est celui avec lequel tu te connectes en SSH, par exemple root.");
        if (Port is < 1 or > 65535) throw new Probleme("Port invalide : c'est 22, sauf si ton hébergeur t'en a donné un autre.");
        Dossier = Dossier.Trim().Replace('\\', '/').TrimEnd('/');
        if (Dossier.StartsWith("~/")) Dossier = Dossier[2..]; // le SFTP part deja du dossier personnel
        if (Dossier is "" or "~" || Regex.IsMatch(Dossier, "[\"*?\\[\\]\\p{C}]")) throw new Probleme("Indique le dossier resources de ton serveur, par exemple /home/arcane/server/resources.");
    }

    private static string Outil(string nom)
    {
        if (!OperatingSystem.IsWindows()) return nom;
        var places = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "OpenSSH", nom + ".exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "usr", "bin", nom + ".exe"),
        };
        return places.FirstOrDefault(File.Exists) ?? throw new Probleme("Le client SSH de Windows manque. Ajoute-le : Paramètres > Système > Fonctionnalités facultatives > Client OpenSSH.");
    }

    private static (int Code, string Sortie, string Erreurs) Lancer(string outil, IEnumerable<string> arguments, string dossier, TimeSpan delai)
    {
        var info = new ProcessStartInfo(Outil(outil)) { WorkingDirectory = dossier, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        foreach (var a in arguments) info.ArgumentList.Add(a);
        Process p;
        try { p = Process.Start(info)!; }
        catch (System.ComponentModel.Win32Exception) { throw new Probleme("Le client SSH manque sur ce PC."); }
        using (p)
        {
            p.StandardInput.Close();
            var sortie = p.StandardOutput.ReadToEndAsync();
            var erreurs = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(delai)) { p.Kill(true); throw new Probleme("Le serveur ne répond plus : envoi abandonné."); }
            return (p.ExitCode, sortie.Result, erreurs.Result);
        }
    }

    /// <summary>Joue des commandes SFTP a la suite, depuis le dossier resources. Une commande precedee de - a le droit d'echouer.</summary>
    private string Jouer(string local, IEnumerable<string> commandes, int secondes = 60)
    {
        var lot = Path.GetTempFileName();
        try
        {
            File.WriteAllText(lot, string.Join("\n", commandes.Prepend("pwd").Prepend($"cd \"{Dossier}\"")) + "\n", new UTF8Encoding(false));
            var arguments = new List<string> { "-b", lot, "-oBatchMode=yes", "-oConnectTimeout=12", "-oStrictHostKeyChecking=accept-new", "-P", $"{Port}" };
            if (File.Exists(Cle)) arguments.AddRange(["-i", Cle]);
            arguments.Add(Compte);
            var (code, sortie, erreurs) = Lancer("sftp", arguments, local, TimeSpan.FromSeconds(secondes));
            if (code == 0) return sortie;
            Serilog.Log.Warning("SFTP {Compte}, code {Code} : {Erreurs}", Compte, code, erreurs.Trim());
            throw Expliquer(erreurs, sortie.Contains("Remote working directory")); // affiche seulement si le dossier existe
        }
        finally { File.Delete(lot); }
    }

    /// <summary>Le serveur refuse la cle : elle n'y est pas encore.</summary>
    public sealed class SansCle(string message) : Probleme(message);

    private Exception Expliquer(string e, bool entre)
    {
        bool A(string s) => e.Contains(s, StringComparison.OrdinalIgnoreCase);
        if (A("IDENTIFICATION HAS CHANGED") || A("Host key verification failed")) return new Probleme($"{Adresse} ne se présente plus avec la même identité qu'avant. Si tu viens de réinstaller ton serveur, tape dans PowerShell : ssh-keygen -R {(Port == 22 ? Adresse : $"\"[{Adresse}]:{Port}\"")}. Sinon, méfie-toi : ce n'est peut-être pas ton serveur.");
        if (A("Permission denied (") || A("Too many authentication failures") || A("No supported authentication")) return new SansCle("Le serveur demande une clé : installe-la, une seule fois.");
        if (A("Could not resolve")) return new Probleme($"Adresse introuvable : {Adresse}.");
        if (A("Connection refused")) return new Probleme($"{Adresse} refuse la connexion sur le port {Port}. Vérifie le port SSH.");
        if (A("timed out") || A("No route to host") || A("unreachable")) return new Probleme($"{Adresse} ne répond pas sur le port {Port}. Vérifie l'adresse, le port et le pare-feu.");
        if (!entre) return new Probleme($"Dossier introuvable sur le serveur : {Dossier}");
        if (A("Permission denied") || A("No such file")) return new Probleme($"{Utilisateur} n'a pas le droit d'écrire dans {Dossier} sur le serveur.");
        if (A("No space") || A("Failure")) return new Probleme("Le serveur n'a pas pu enregistrer la carte : son disque est peut-être plein.");
        return new Probleme($"Envoi impossible : {e.Trim().Split('\n').LastOrDefault() ?? "erreur inconnue"}");
    }

    /// <summary>Verifie la connexion et le dossier. Accepte aussi le dossier du serveur lui-meme.</summary>
    public string Tester()
    {
        Verifier();
        var l = Jouer(Path.GetTempPath(), ["ls -1"]).Split('\n').Select(x => x.Trim()).ToHashSet();
        if (l.Contains("server.json") && l.Contains("resources")) { Dossier += "/resources"; return "Connexion réussie. J'ai trouvé le dossier resources."; }
        if (!Dossier.EndsWith("resources", StringComparison.OrdinalIgnoreCase)) return "Connexion réussie. Attention : ce dossier ne s'appelle pas resources, vérifie que c'est le bon.";
        return "Connexion réussie.";
    }

    /// <summary>Ramene ce que le serveur a deja de cette ressource, pour ne jamais ecraser autre chose ni perdre la liste des admins.</summary>
    public void Reprendre(string nom, string local)
    {
        foreach (var d in new[] { "server", "client" }) Directory.CreateDirectory(Path.Combine(local, d));
        string[] fichiers = ["package.json", "config.json", "modeles.json", "server/main.js", "client/main.js"];
        foreach (var f in fichiers) File.Delete(Path.Combine(local, f));
        Jouer(local, fichiers.Select(f => $"-get \"{nom}/{f}\" \"{f}\""));
    }

    /// <summary>Depose la ressource. La carte part en dernier : c'est elle que le serveur surveille.</summary>
    public void Deposer(string nom, string local, bool programmes, List<string>? paquets = null)
    {
        var l = new List<string> { $"-mkdir \"{nom}\"", $"-mkdir \"{nom}/server\"", $"-mkdir \"{nom}/client\"" };
        if (programmes) l.AddRange(new[] { "package.json", "server/main.js", "client/main.js" }.Select(f => $"put \"{f}\" \"{nom}/{f}\""));
        long poids = 0;
        if (paquets is not null)
        {
            // Modeles importes : les nouveaux paquets d'abord, puis la note qui dit lesquels servent, puis le menage des anciens.
            l.Add($"-mkdir \"{nom}/paks\""); foreach (var p in paquets) { l.Add($"put \"paks/{p}\" \"{nom}/paks/{p}\""); poids += new FileInfo(Path.Combine(local, "paks", p)).Length; }
            l.Add($"put \"modeles.json\" \"{nom}/modeles.json\"");
            var anciens = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(local, "modeles.json")))?["anciens"]?.AsArray().Select(x => x!.GetValue<string>()) ?? [];
            foreach (var p in anciens.Where(p => Regex.IsMatch(p, @"^z_[A-Za-z0-9_.\-]+$") && !paquets.Contains(p))) l.Add($"-rm \"{nom}/paks/{p}\"");
        }
        l.Add($"put \"config.json\" \"{nom}/config.json\"");
        l.Add($"put \"map.json\" \"{nom}/map.json\"");
        Jouer(local, l, 600 + (int) (poids >> 17)); // une ligne lente envoie encore 128 Ko par seconde
    }

    public void CompteRendu(string nom, string local) { File.Delete(Path.Combine(local, "etat.json")); Jouer(local, [$"-get \"{nom}/etat.json\" \"etat.json\""], 30); }

    /// <summary>Cree la cle de l'Atelier si besoin, et rend sa partie publique.</summary>
    private static string Creer()
    {
        if (!File.Exists(Cle) || !File.Exists(Cle + ".pub"))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Cle)!);
            var (code, _, e) = Lancer("ssh-keygen", ["-q", "-t", "ed25519", "-N", "", "-C", "atelier-de-carte", "-f", Cle], Path.GetTempPath(), TimeSpan.FromSeconds(30));
            if (code != 0) throw new Probleme($"Impossible de créer la clé : {e.Trim()}");
        }
        return File.ReadAllText(Cle + ".pub").Trim();
    }

    public const string Commande = "umask 077; mkdir -p ~/.ssh && (echo; cat) >> ~/.ssh/authorized_keys";

    /// <summary>Ouvre une fenetre SSH ou l'utilisateur tape lui-meme son mot de passe, pour deposer la cle sur le serveur.</summary>
    public object InstallerCle()
    {
        Verifier();
        var publique = Creer();
        if (!OperatingSystem.IsWindows()) return new { publique, fenetre = false };
        var f = Path.Combine(Path.GetTempPath(), "atelier-installer-cle.cmd");
        File.WriteAllText(f, string.Join("\r\n",
            "@echo off", "title Atelier de carte : connexion au serveur", "echo Connexion a " + Compte, "echo.",
            "echo Tape le mot de passe de ton serveur, puis Entree. Rien ne s'affiche pendant que tu tapes, c'est normal.",
            "echo L'Atelier ne voit pas ce mot de passe et ne l'enregistre pas.", "echo.",
            $"type \"%USERPROFILE%\\.ssh\\atelier_de_carte.pub\" | \"{Outil("ssh")}\" -p {Port} -o StrictHostKeyChecking=accept-new {Compte} \"{Commande}\"",
            "if errorlevel 1 (echo. & echo Ca n'a pas marche. Verifie le mot de passe et recommence.) else (echo. & echo C'est fait. Ferme cette fenetre et reviens dans l'Atelier.)",
            "pause >nul", ""), new UTF8Encoding(false));
        Process.Start(new ProcessStartInfo(f) { UseShellExecute = true });
        return new { publique, fenetre = true };
    }
}
