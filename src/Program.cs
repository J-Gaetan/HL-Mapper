using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using HLExtracteur;
using Serilog;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
try { Console.OutputEncoding = Encoding.UTF8; } catch (IOException) { /* lance sans fenetre noire */ }
Log.Logger = new LoggerConfiguration().MinimumLevel.Warning()
    .WriteTo.File(Path.Combine(Reglages.Racine, "journal.txt"), fileSizeLimitBytes: 20_000_000, rollOnFileSizeLimit: false, shared: true).CreateLogger();

var appli = new Appli();
int code;
if (args.Length > 0) code = appli.Executer(args);
else code = appli.Executer(["editeur"]);
appli.Fermer();
Log.CloseAndFlush();
return code;

internal sealed class Appli
{
    private const string Aide = """
        Commandes :
          editeur                               ouvre l'editeur 3D dans sa fenetre (c'est aussi ce que fait le .bat)
          editeur --navigateur                  ouvre l'editeur 3D dans ton navigateur habituel
          application                           ouvre l'application : la carte complete, sans navigateur
          console                               mode texte
          index                                 lit tous les niveaux du jeu (long, une seule fois)
          niveaux <texte>                       cherche des niveaux par leur nom
          verifier <scan.json>                  compare un scan fait en jeu avec les fichiers
          importer <modele.glb>                 ajoute un modele fait dans Blender a tes modeles
          regler jeu|sortie|aes|mappings <valeur>
          quitter
        """;

    private Jeu? _jeu;
    private Reglages? _reglages;
    private Reglages R => _reglages ??= Reglages.Lire();
    private Jeu J
    {
        get
        {
            if (_jeu is not null) return _jeu;
            Console.WriteLine($"Ouverture du jeu : {R.DossierPaks()}");
            return _jeu = new Jeu(R);
        }
    }

    public void Fermer() => _jeu?.Dispose();

    public void Boucle()
    {
        Console.WriteLine("HL Extracteur : lit ton installation de Hogwarts Legacy, sans la modifier ni lancer le jeu.");
        try { Console.WriteLine(R.Jeu == "" ? "Jeu non trouve." : $"Jeu : {R.Jeu}"); }
        catch (Probleme e) { Console.WriteLine(e.Message); }
        Console.WriteLine(Aide);
        while (true)
        {
            Console.Write("> ");
            if (Console.ReadLine() is not { } ligne) return;
            var mots = Regex.Matches(ligne, "\"([^\"]*)\"|(\\S+)").Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).ToArray();
            if (mots.Length == 0) continue;
            if (mots[0].ToLowerInvariant() is "quitter" or "exit") return;
            Executer(mots);
        }
    }

    public int Executer(string[] mots)
    {
        try
        {
            var (libres, options) = Decouper(mots.Skip(1));
            switch (mots[0].ToLowerInvariant())
            {
                case "editeur": new Serveur(R, () => J).Lancer(!options.ContainsKey("sans-ouvrir"), options.ContainsKey("navigateur"), (int) (Nombre(options, "port") ?? 0)); break;
                case "application": Native(options); break;
                case "console": Boucle(); break;
                case "index": Index(); break;
                case "niveaux": Niveaux(string.Join(' ', libres)); break;
                case "verifier": Verification.Lancer(string.Join(' ', libres), R, J, Repertoire.Lire(R, J)); break;
                case "mesurer": Mesure.Lancer(J, Repertoire.Lire(R, J), float.Parse(libres[0]), float.Parse(libres[1]), float.Parse(libres[2])); break;
                case "regler": Regler(libres); break;
                case "controler": Controle.Lancer(J, libres[0], libres.Count > 1 ? int.Parse(libres[1]) : 0, libres.Count > 2 ? int.Parse(libres[2]) : 1); break; // mise au point
                case "ou": Controle.Ou(J, Repertoire.Lire(R, J), libres[0], libres.Count > 1 ? int.Parse(libres[1]) : 20); break; // mise au point
                case "cliche": // mise au point : une vue dessinee par le processeur, la ou il n'y a pas de carte graphique
                    { var rep = Repertoire.Lire(R, J); var m = new Matieres(J); using var v = new HLExtracteur.Natif.Vignettes(J, new Modeles(J), m, new Textures(m), R.Sortie); var t = (options.GetValueOrDefault("taille") ?? "1200x800").Split('x'); v.Cliche(rep, libres[0], [.. libres[1].Split(',').Select(x => float.Parse(x, CultureInfo.InvariantCulture))], (float) (Nombre(options, "rayon") ?? 60), int.Parse(t[0]), int.Parse(t[1]), options.GetValueOrDefault("lieu") ?? "Overland", options.GetValueOrDefault("chercher") ?? ""); break; }
                case "pres": Controle.Pres(J, Repertoire.Lire(R, J), [.. libres[0].Split(',').Select(x => float.Parse(x, CultureInfo.InvariantCulture))], libres.Count > 1 ? libres[1] : ""); break; // mise au point
                case "image": File.WriteAllBytes(libres[1], new Textures(new Matieres(J)).Png(libres[0])); break; // mise au point
                case "modeles": ControleModeles.Lancer(J, libres[0], libres.Count > 1 ? int.Parse(libres[1]) : 150); break; // mise au point
                case "decrire": Controle.Decrire(J, libres[0], libres[1]); break; // mise au point
                case "importer": { var f = string.Join(' ', libres); var (x, existe, _) = J.Perso.Importer(File.ReadAllBytes(f), Path.GetFileNameWithoutExtension(f), Path.GetFullPath(f), options.ContainsKey("remplacer") ? "remplacer" : ""); Console.WriteLine(existe ? "Il y a deja un modele de ce nom : ajoute --remplacer." : $"{x!.Chemin}, {x.Forme.Sommets} sommets, {x.Forme.Indices.Length / 3} triangles, {x.Forme.Sections.Count} matieres, {x.Glb.Images.Count} images"); foreach (var n in existe ? [] : Perso.Notes(x!)) Console.WriteLine("  " + n); break; }
                case "paquet": Console.WriteLine(Paquet.Adapter(libres[0], System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(libres[1]))!.AsObject(), libres[2]) + " modele(s)"); break; // mise au point : met au format du jeu ce qu'Unreal a rendu
                case "aide": Console.WriteLine(Aide); break;
                default: throw new Probleme($"Commande inconnue : {mots[0]}. Tape : aide");
            }
            return 0;
        }
        catch (Exception e)
        {
            // Une erreur dans une tache parallele arrive emballee dans une AggregateException.
            var cause = e is AggregateException a ? a.Flatten().InnerExceptions[0] : e;
            if (cause is Probleme) Console.WriteLine($"ERREUR : {cause.Message}");
            else
            {
                Log.Error(e, "Commande : {Commande}", string.Join(' ', mots));
                Console.WriteLine($"ERREUR : {cause.Message}{Environment.NewLine}Le detail est dans journal.txt.");
            }
            return 1;
        }
    }

    /// <summary>L'application n'a pas de fenetre noire : une erreur s'affiche dans un message.</summary>
    private void Native(Dictionary<string, string> options)
    {
        try { new HLExtracteur.Natif.Application(R, () => J).Lancer(options); }
        catch (Exception e) when (OperatingSystem.IsWindows() && !options.ContainsKey("photo"))
        {
            if (e is not Probleme) Log.Error(e, "Application");
            HLExtracteur.Natif.Application.Avertir(e is Probleme ? e.Message : $"L'application s'est arretee : {e.Message}\n\nLe detail est dans journal.txt, a cote du programme.");
        }
    }

    private static (List<string> Libres, Dictionary<string, string> Options) Decouper(IEnumerable<string> mots)
    {
        var drapeaux = new HashSet<string> { "sans-ouvrir", "navigateur", "hitbox", "sans-occlusion", "sans-lointain", "solides-caches", "panneaux" };
        var valeurs = new HashSet<string> { "port", "photo", "vue", "taille", "rayon", "textures", "attendre", "chercher", "lieu", "lissage", "projet", "script", "finesse", "onglet" };
        var libres = new List<string>();
        var options = new Dictionary<string, string>();
        using var e = mots.GetEnumerator();
        while (e.MoveNext())
        {
            if (!e.Current.StartsWith("--")) { libres.Add(e.Current); continue; }
            var nom = e.Current[2..].ToLowerInvariant();
            if (drapeaux.Contains(nom)) options[nom] = "";
            else if (valeurs.Contains(nom) && e.MoveNext()) options[nom] = e.Current;
            else throw new Probleme($"Option inconnue ou sans valeur : --{nom}");
        }
        return (libres, options);
    }

    private static float? Nombre(Dictionary<string, string> options, string nom)
    {
        if (!options.TryGetValue(nom, out var texte)) return null;
        if (float.TryParse(texte.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && float.IsFinite(v)) return v;
        throw new Probleme($"--{nom} attend un nombre, pas : {texte}");
    }

    private void Index()
    {
        var rep = Repertoire.Construire(R, J);
        var ok = rep.Niveaux.Values.Where(f => f.Erreur is null).ToList();
        Console.WriteLine($"Index pret : {rep.Niveaux.Count} niveaux, {ok.Sum(f => f.Objets)} objets, {ok.Sum(f => f.Morceaux)} morceaux, {ok.Sum(f => f.Terrains)} terrains.");
        var rates = rep.Niveaux.Values.Where(f => f.Erreur is not null).ToList();
        if (rates.Count == 0) return;
        Console.WriteLine($"{rates.Count} niveaux illisibles. Causes principales :");
        foreach (var g in rates.GroupBy(f => f.Erreur).OrderByDescending(g => g.Count()).Take(3)) Console.WriteLine($"  {g.Count()} x {g.Key}");
    }

    private void Niveaux(string texte)
    {
        var rep = Repertoire.Lire(R, J);
        var trouves = rep.Chercher(texte);
        foreach (var f in trouves.Take(40))
        {
            var cases = rep.CasesDansLeMonde(f).ToList();
            var lieu = cases.Count == 0 ? "vide" : $"x {(cases.Average(c => c.X) + .5) * Repertoire.Case:0}, y {(cases.Average(c => c.Y) + .5) * Repertoire.Case:0}";
            Console.WriteLine($"  {Repertoire.NomCourt(f.Chemin)}   {f.Objets} objets, {f.Morceaux} morceaux   {lieu}   [{rep.Placer(f.Chemin).Carte}]");
        }
        Console.WriteLine(trouves.Count > 40 ? $"{trouves.Count} niveaux, les 40 premiers sont affiches." : $"{trouves.Count} niveaux.");
    }

    private void Regler(List<string> libres)
    {
        if (libres.Count < 1) throw new Probleme("Exemple : regler jeu \"D:\\Jeux\\Hogwarts Legacy\"");
        var valeur = string.Join(' ', libres.Skip(1));
        switch (libres[0].ToLowerInvariant())
        {
            case "jeu": R.Jeu = valeur; if (valeur != "") R.DossierPaks(); break;
            case "sortie": R.Sortie = Path.GetFullPath(valeur); break;
            case "aes": R.CleAes = valeur; break;
            case "mappings": R.Mappings = valeur; break;
            case "version": R.Version = valeur; break;
            default: throw new Probleme("Reglages possibles : jeu, sortie, aes, mappings.");
        }
        R.Ecrire();
        _jeu?.Dispose();
        _jeu = null;
        Console.WriteLine("Regle.");
    }
}
