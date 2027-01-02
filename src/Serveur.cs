using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CUE4Parse.UE4.Assets.Exports.Component.Landscape;
using CUE4Parse.UE4.Assets.Exports.Component.SplineMesh;
using CUE4Parse.UE4.Objects.Core.Math;
using CUE4Parse_Conversion.Dto;
using CUE4Parse_Conversion.Options;

namespace HLExtracteur;

/// <summary>Sert l'editeur 3D au navigateur, uniquement sur cet ordinateur.</summary>
public sealed class Serveur(Reglages r, Func<Jeu> ouvrir)
{
    private const int Habituel = 47613;
    private readonly string _cle = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    private const string Binaire = "application/octet-stream";
    private readonly ConcurrentDictionary<string, Func<Forme>> _uniques = new();
    private readonly object _export = new();
    private volatile string _avance = "";
    private Matieres? _matieres;
    private Textures? _textures;
    private Modeles? _modeles;
    private Explorateur? _explorateur;
    private readonly object _verrou = new();
    private Jeu? _jeu;
    private Repertoire? _rep;
    private string _etape = "Ouverture du jeu";
    private string? _erreur;
    private int _faits, _total, _port;
    private bool _indexation;

    public void Lancer(bool ouvrir, bool dansNavigateur, int port)
    {
        var ecoute = Demarrer(port);
        var adresse = $"http://localhost:{_port}/?cle={_cle}";
        Task.Run(Preparer);
        var fenetre = ouvrir && !dansNavigateur ? Fenetre(adresse) : null;
        if (ouvrir && fenetre is null) Process.Start(new ProcessStartInfo(adresse) { UseShellExecute = true });
        Console.WriteLine($"{Environment.NewLine}{(fenetre is null ? "Editeur ouvert dans ton navigateur" : "Editeur ouvert dans sa fenetre")} : {adresse}");
        Console.WriteLine("Laisse cette fenetre noire ouverte pendant que tu travailles. Ctrl+C ou la croix pour quitter.");
        while (ecoute.IsListening)
        {
            var c = ecoute.GetContext();
            Task.Run(() => Repondre(c));
        }
    }

    /// <summary>
    /// Ouvre l'Atelier dans une fenetre a lui, sans onglets ni extensions, sur la carte graphique la plus puissante : sur un portable, le navigateur
    /// prend souvent la petite. C'est Edge, present sur tout Windows, ou Chrome. Fermer la fenetre ferme l'Atelier.
    /// </summary>
    private Process? Fenetre(string adresse)
    {
        string D(Environment.SpecialFolder d, string suite) => Environment.GetFolderPath(d) is { Length: > 0 } b ? Path.Combine(b, suite) : "";
        const string edge = @"Microsoft\Edge\Application\msedge.exe", chrome = @"Google\Chrome\Application\chrome.exe";
        string[] connus = [Environment.GetEnvironmentVariable("ATELIER_FENETRE") ?? "", D(Environment.SpecialFolder.ProgramFilesX86, edge), D(Environment.SpecialFolder.ProgramFiles, edge), D(Environment.SpecialFolder.ProgramFiles, chrome), D(Environment.SpecialFolder.ProgramFilesX86, chrome), D(Environment.SpecialFolder.LocalApplicationData, chrome)];
        if (connus.FirstOrDefault(File.Exists) is not { } programme) return null;
        try
        {
            var p = new ProcessStartInfo(programme) { UseShellExecute = false };
            foreach (var a in new[] { $"--app={adresse}", $"--user-data-dir={Path.Combine(r.Sortie, "fenetre")}", "--force_high_performance_gpu", "--disable-extensions", "--disable-background-mode", "--no-first-run", "--no-default-browser-check", "--start-maximized" }) p.ArgumentList.Add(a);
            var ouverte = Process.Start(p);
            if (ouverte is null) return null;
            var debut = DateTime.UtcNow;
            Task.Run(async () =>
            {
                await ouverte.WaitForExitAsync();
                if (DateTime.UtcNow - debut < TimeSpan.FromSeconds(5)) return; // la fenetre etait deja ouverte : elle a pris le relais
                await Task.Delay(1500); // le dernier enregistrement finit d'arriver
                Serilog.Log.CloseAndFlush();
                Environment.Exit(0);
            });
            return ouverte;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            Serilog.Log.Warning(e, "Fenetre impossible, on passe par le navigateur");
            return null;
        }
    }

    private HttpListener Demarrer(int voulu)
    {
        for (var essai = 0; ; essai++)
        {
            // Toujours le meme port : le navigateur retrouve ainsi les preferences et le dernier endroit visite.
            _port = voulu > 0 ? voulu : essai == 0 ? Habituel : Libre();
            var l = new HttpListener();
            l.Prefixes.Add($"http://localhost:{_port}/");
            try { l.Start(); return l; }
            catch (HttpListenerException) when (voulu == 0 && essai < 5) { /* port pris entre-temps */ }
        }
    }

    private static int Libre()
    {
        var t = new TcpListener(IPAddress.Loopback, 0);
        t.Start();
        var p = ((IPEndPoint) t.LocalEndpoint).Port;
        t.Stop();
        return p;
    }

    private void Preparer()
    {
        try
        {
            _jeu = ouvrir();
            _matieres = new Matieres(_jeu);
            _textures = new Textures(_matieres);
            _modeles = new Modeles(_jeu);
            _etape = "Lecture du repertoire";
            try { if (Repertoire.Existe(r)) _rep = Repertoire.Lire(r, _jeu); }
            catch (Probleme) { /* le jeu ou l'outil a change : on relit */ }
            if (_rep is null) Indexer();
            _explorateur = new Explorateur(_jeu, _rep!);
            _etape = "Pret";
            _explorateur.Relever();
        }
        catch (Exception e) { Echec(e); }
    }

    private void Indexer()
    {
        _indexation = true;
        _etape = "Lecture des niveaux du jeu";
        try { _rep = Repertoire.Construire(r, _jeu!, (f, t) => (_faits, _total) = (f, t)); }
        finally { _indexation = false; }
    }

    private void Echec(Exception e)
    {
        var cause = e is AggregateException a ? a.Flatten().InnerExceptions[0] : e;
        _erreur = cause.Message;
        if (cause is not Probleme) Serilog.Log.Error(e, "Preparation");
        Console.WriteLine($"ERREUR : {cause.Message}");
    }

    private (Jeu, Repertoire) Pret() => _jeu is { } j && _rep is { } p ? (j, p) : throw new Probleme("Le jeu est encore en cours de lecture.");

    private void Repondre(HttpListenerContext c)
    {
        var (q, s) = (c.Request, c.Response);
        try
        {
            // Une page web ouverte ailleurs ne doit pas pouvoir piloter l'editeur.
            if (q.UserHostName != $"localhost:{_port}") { Fin(s, 403, "text/plain", "refuse"u8.ToArray()); return; }
            var chemin = q.Url!.AbsolutePath;
            s.Headers["X-Content-Type-Options"] = "nosniff";
            s.Headers["Cache-Control"] = "no-store";
            if (chemin is "/" or "/app.js" or "/ouvrier.js")
            {
                s.Headers["Content-Security-Policy"] = "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' blob: data:; connect-src 'self' blob: data:";
                s.Headers["Referrer-Policy"] = "no-referrer";
                Fin(s, 200, chemin == "/" ? "text/html; charset=utf-8" : "text/javascript; charset=utf-8", Interne(chemin == "/" ? "web/index.html" : "web" + chemin));
                return;
            }
            if (!chemin.StartsWith("/api/", StringComparison.Ordinal)) { Fin(s, 404, "text/plain", []); return; }
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(q.Headers["X-Cle"] ?? ""), Encoding.UTF8.GetBytes(_cle)))
            {
                Fin(s, 403, "application/json", Json(new { erreur = "Rouvre l'editeur avec Atelier-de-carte.bat." }));
                return;
            }
            var ecriture = q.HttpMethod == "POST";
            if (chemin == "/api/flux" && ecriture) { Flux(Corps(q), s); return; }
            if (chemin == "/api/importer" && ecriture)
            {
                if (q.ContentLength64 is <= 0 or > 600_000_000) throw new Probleme("Ce fichier est trop gros : 600 Mo au plus."); using var m = new MemoryStream((int) q.ContentLength64); q.InputStream.CopyTo(m);
                Fin(s, 200, "application/json", Json(Importer(m.ToArray(), q.QueryString["nom"] ?? "", "", q.QueryString["mode"] ?? ""))); return;
            }
            if (Traiter(chemin[5..], q.QueryString, ecriture, () => Corps(q)) is not { } r) Fin(s, 404, "application/json", Json(new { erreur = "Adresse inconnue." }));
            else Fin(s, 200, r.Type, r.Corps);
        }
        catch (Exception e)
        {
            var cause = e is AggregateException a ? a.Flatten().InnerExceptions[0] : e;
            if (cause is HttpListenerException or ObjectDisposedException) return; // page fermee pendant l'envoi
            if (cause is not Probleme) Serilog.Log.Error(e, "Requete {Chemin}", q.Url?.AbsolutePath);
            try { Fin(s, cause is Probleme ? 400 : 500, "application/json", Json(new { erreur = cause.Message })); }
            catch (Exception x) when (x is HttpListenerException or ObjectDisposedException or InvalidOperationException) { /* deja envoye */ }
        }
    }

    /// <summary>Repond a une demande de la page, ou de l'application qui passe directement par ici. null : demande inconnue.</summary>
    private (string Type, byte[] Corps)? Traiter(string quoi, System.Collections.Specialized.NameValueCollection q, bool ecriture, Func<JsonObject> corps)
    {
        switch (quoi)
        {
            case "blender" when ecriture: return ("application/json", Json(VersBlender(corps())));
            case "avancement": return ("application/json", Json(new { texte = _avance }));
            case "retours": return ("application/json", Json(Retours()));
            case "retour": return ("application/json", Retour(q["nom"] ?? ""));
            case "montrer" when ecriture: return ("application/json", Json(Montrer(corps())));
            case "etat": return ("application/json", Json(Etat()));
            case "lieux": return ("application/json", Json(Lieux()));
            case "recherche": return ("application/json", Json(Recherche(q["q"] ?? "", q["genre"] ?? "", q["poses"] == "1")));
            case "ou": return ("application/json", (Json(Explorer().Ou(Chemin(q["c"])))));
            case "dossier": return ("application/json", Json(q["q"] is { Length: > 0 } cherche ? Explorer().Chercher(cherche) : Explorer().Dossier(q["c"] ?? "")));
            case "fichier": return ("application/json", Json(Explorer().Fichier(Fiche(q["c"]), q["ext"] ?? "")));
            case "image": return ("image/png", Image(Chemin(q["c"])));
            case "matiere-image": return ("image/png", ImageDeMatiere(Chemin(q["c"])));
            case "sol": return ("application/json", Json(new { images = Sol.Images.Length, aspects = Sol.Aspects.Select(a => new { image = Sol.ImageDe(a.Image), tuile = a.Tuile, loin = Sol.ImageDe(a.Loin == "" ? a.Image : a.Loin), tuileLoin = a.TuileLoin, raide = a.Raide }) }));
            case "zone": return ("application/json", Json(Lire(corps())));
            case "monde": return ("application/json", Monde());
            case "projets": return ("application/json", Json(_projets.Liste().Select(p => new { nom = p.Nom, date = p.Date.ToString("yyyy-MM-dd HH:mm") })));
            case "marque": return ("application/json", Json(new { marque = _projets.Marque(q["nom"]) }));
            case "projet" when ecriture: return ("application/json", Json(_projets.Garder(corps())));
            case "projet": return ("application/json", Json(_projets.Lire(q["nom"])));
            case "versions": return ("application/json", Json(_projets.Versions(q["nom"])));
            case "revenir" when ecriture: return ("application/json", Json(_projets.Revenir(corps())));
            case "figure": return ("application/json", Json(Figure(q["id"], q["corps"], q["tenue"])));
            case "kits": return ("application/json", Json(Kits()));
            case "kit" when ecriture: return ("application/json", Json(GarderKit(corps())));
            case "kit": return ("application/json", File.ReadAllBytes(FichierKit(q["nom"], true)));
            case "kit-retirer" when ecriture: return ("application/json", Json(RetirerKit(corps())));
            case "mots": return ("application/json", Json(Mots.PourLaPage()));
            case "serveur": return ("application/json", Json(EtatServeur(q["nom"], q["frais"] == "1")));
            case "envoi": return ("application/json", Json(Envoi(q["nom"])));
            case "reglages" when ecriture: return ("application/json", Json(Regler(corps())));
            case "distant" when ecriture: return ("application/json", Json(EssayerDistant(corps())));
            case "exporter" when ecriture: return ("application/json", Json(Exporter(corps())));
            case "perso": return ("application/json", Json(Pret().Item1.Perso.Liste().Select(Decrire)));
            case "perso-retirer" when ecriture: Pret().Item1.Perso.Retirer(Chemin(corps()["chemin"]?.GetValue<string>())); return ("application/json", Json(new { ok = true }));
            case "conversion": return ("application/json", Json(_conversion.Etat()));
            case "convertir" when ecriture: return ("application/json", Json(Convertir(corps())));
            case "conversion-arreter" when ecriture: _conversion.Arreter(); return ("application/json", Json(_conversion.Etat()));
            default: return null;
        }
    }

    /// <summary>L'application a deja ouvert le jeu : on travaille sur les memes lectures.</summary>
    public static Serveur PourApplication(Reglages r, Jeu jeu, Repertoire rep)
    {
        var s = new Serveur(r, () => jeu) { _jeu = jeu, _rep = rep, _matieres = new Matieres(jeu), _modeles = new Modeles(jeu), _explorateur = new Explorateur(jeu, rep), _etape = "Pret" };
        s._textures = new Textures(s._matieres);
        Task.Run(() => { try { s._explorateur.Relever(); } catch (Exception e) { Serilog.Log.Warning(e, "Releve"); } });
        return s;
    }
    /// <summary>Demande faite par l'application, sans passer par le reseau.</summary>
    public JsonNode? Demander(string quoi, JsonObject? corps = null, params (string Cle, string Valeur)[] q)
    {
        var c = new System.Collections.Specialized.NameValueCollection(); foreach (var (k, v) in q) c[k] = v;
        // Relu depuis son texte, comme s'il venait de la page : un nombre garde en memoire sous un autre type serait refuse.
        try { return Traiter(quoi, c, corps is not null, () => JsonNode.Parse(corps!.ToJsonString())!.AsObject()) is { } r ? JsonNode.Parse(r.Corps) : throw new Probleme("Demande inconnue."); }
        catch (AggregateException e) when (e.Flatten().InnerExceptions[0] is Probleme p) { throw p; }
    }
    public string Avance => _avance;
    public Explorateur Fichiers => Explorer();
    public Textures Textures => _textures!;

    private static void Fin(HttpListenerResponse s, int code, string type, byte[] corps)
    {
        s.StatusCode = code;
        s.ContentType = type;
        s.ContentLength64 = corps.Length;
        s.OutputStream.Write(corps);
        s.Close();
    }

    private static byte[] Json(object o) => JsonSerializer.SerializeToUtf8Bytes(o);

    private static byte[] Interne(string nom)
    {
        using var f = typeof(Serveur).Assembly.GetManifestResourceStream(nom)!;
        using var m = new MemoryStream();
        f.CopyTo(m);
        return m.ToArray();
    }

    private static JsonObject Corps(HttpListenerRequest q)
    {
        if (q.ContentLength64 is < 0 or > 200_000_000) throw new Probleme("Requete trop grosse.");
        return JsonNode.Parse(q.InputStream) as JsonObject ?? throw new Probleme("Requete vide.");
    }

    // ---------------------------------------------------------------- lecture

    private object Etat() => new
    {
        etape = _etape, erreur = _erreur, pret = _rep is not null && !_indexation, faits = _faits, total = _total,
        niveaux = _rep?.Niveaux.Count ?? 0, jeu = r.Jeu, ressources = r.Ressources, compte = r.Compte, garderMurs = r.GarderMurs, unreal = _conversion.Unreal(),
        distant = r.Distant.Actif ? new { adresse = r.Distant.Adresse, port = r.Distant.Port, utilisateur = r.Distant.Utilisateur, dossier = r.Distant.Dossier } : null,
        relais = !r.Distant.Actif && r.Ressources != "" && !File.Exists(Path.Combine(r.Ressources, "..", "server.json")),
    };

    private object Lieux()
    {
        var (_, rep) = Pret();
        return new
        {
            cote = Repertoire.Case,
            lieux = rep.Niveaux.Values.Where(f => f.Cases.Count > 0 && !Repertoire.EstSpecial(f.Chemin)).Select(f =>
            {
                var cases = rep.CasesDansLeMonde(f).Distinct().ToList();
                var (mx, my) = (cases.Select(c => c.X).Order().ElementAt(cases.Count / 2), cases.Select(c => c.Y).Order().ElementAt(cases.Count / 2));
                var c = cases.MinBy(c => (c.X - mx) * (c.X - mx) + (c.Y - my) * (c.Y - my));
                return new { nom = Repertoire.NomCourt(f.Chemin), chemin = f.Chemin, lieu = Repertoire.Lieu(f.Chemin), role = Repertoire.Role(f.Chemin), grotte = rep.EstGrotte(f.Chemin), carte = rep.Placer(f.Chemin).Carte, n = f.Objets + f.Morceaux,
                    x = (c.X + .5f) * Repertoire.Case, y = (c.Y + .5f) * Repertoire.Case, cases = cases.Select(p => new[] { p.X, p.Y }) };
            }),
        };
    }

    private Explorateur Explorer() { Pret(); return _explorateur ?? throw new Probleme("Le jeu est encore en cours de lecture."); }

    private static string Fiche(string? c) => c is not null && Regex.IsMatch(c, @"^/[^\\:*?""<>|.]+$") ? c : throw new Probleme("Chemin inattendu.");

    private byte[] Image(string chemin) { Pret(); return _textures!.Png(chemin); }
    /// <summary>L'image que montre une matiere, avec sa teinte : de quoi la repeindre puis la remettre.</summary>
    public byte[] ImageDeMatiere(string chemin)
    {
        Pret(); var m = _matieres!.Lire(chemin); return m.Couleur == "" ? throw new Probleme("Cette matière n'a pas d'image : elle est d'une seule couleur, ou calculée par le jeu.") : _textures!.PngVu(m);
    }

    // ---------------------------------------------------------------- modeles importes

    private Conversion? _conversion0; private Conversion _conversion => _conversion0 ??= new Conversion(r, () => Pret().Item1);

    private static object Decrire(Perso.Fiche f)
    {
        var b = f.Forme.Boite()!; return new { chemin = f.Chemin, nom = f.Titre, version = f.Version, date = f.Date.ToString("yyyy-MM-dd HH:mm"), source = f.Source, triangles = f.Forme.Indices.Length / 3, matieres = f.Forme.Sections.Count, taille = new[] { b[1][0] - b[0][0], b[1][2] - b[0][2], b[1][1] - b[0][1] }, notes = Perso.Notes(f), image = f.Image, matiere = f.Sous("M1") };
    }

    /// <summary>Ajoute un .glb aux modeles de l'utilisateur. existe : il y en a deja un de ce nom, a lui de choisir.</summary>
    public JsonObject Importer(byte[] octets, string nom, string source, string mode)
    {
        var (f, existe, remplace) = Pret().Item1.Perso.Importer(octets, nom, source, mode);
        return existe ? new JsonObject { ["existe"] = true, ["nom"] = Perso.Joli(Perso.Nommer(nom)) } : new JsonObject { ["modele"] = JsonNode.Parse(Json(Decrire(f!))), ["remplace"] = remplace };
    }

    private static IEnumerable<KeyValuePair<int, string>> Habits(string? h) => (h ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split('=', 2)).Where(x => x.Length == 2 && int.TryParse(x[0], out _)).Select(x => KeyValuePair.Create(int.Parse(x[0]), x[1]));
    /// <summary>Ce que la carte emploie a toi : modeles poses, et images qui habillent des objets.</summary>
    private static List<string> Importes(JsonObject d) => d["objets"]!.AsArray().SelectMany(o => Habits(o!["habits"]?.GetValue<string>()).Select(h => h.Value).Prepend(o["modele"]?.GetValue<string>() ?? "")).Where(Perso.Est).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private object Convertir(JsonObject d)
    {
        var nom = Nom(d["nom"]?.GetValue<string>()); if (d["unreal"]?.GetValue<string>() is { Length: > 0 } ou) { r.Unreal = Conversion.Verifier(ou); r.Ecrire(); }
        _conversion.Lancer(nom, [.. d["modeles"]!.AsArray().Select(m => Pret().Item1.Perso.Voulue(Chemin(m!.GetValue<string>()))).DistinctBy(Conversion.NomEnJeu)]); return _conversion.Etat();
    }

    private Figures? _figures;
    private object Figure(string? id, string? corps, string? tenue)
    {
        var (jeu, _) = Pret();
        lock (_verrou) _figures ??= new Figures(jeu.Fiches("SK_"), jeu);
        if (!Regex.IsMatch(id ?? "", "^[A-Za-z0-9_]{3,64}$") || !Regex.IsMatch(corps ?? "", "^[YAO][FM]$")) throw new Probleme("Personnage inconnu.");
        var (modeles, tete, exact) = _figures.Composer(id!, corps!, tenue ?? "H");
        return new { modeles, tete, exact };
    }

    private object Recherche(string texte, string genre, bool poses)
    {
        var (jeu, _) = Pret();
        var pose = poses ? Explorer().Poses() : null;
        if (poses && pose is null) return new { pret = false };
        var mots = texte.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        List<string> tous;
        // Tes images se proposent avant les matieres du jeu.
        var images = genre == "matieres" && !poses ? jeu.Perso.Liste().Where(f => f.Image && mots.All(m => f.Titre.Contains(m, StringComparison.OrdinalIgnoreCase) || f.Nom.Contains(m, StringComparison.OrdinalIgnoreCase))).Select(f => f.Sous("M1")).ToList() : [];
        if (genre == "perso") tous = [.. jeu.Perso.Liste().Select(f => f.Chemin)]; else
        lock (_verrou) tous = genre == "sons" ? jeu.Sons() : jeu.Fiches(genre switch { "vivants" => "SK_", "matieres" => "MI_", "effets" => "VFX_NS_", _ => "SM_" });
        var cherches = Mots.Couper(texte); var trouves = tous.Where(c => cherches.All(m => m.Va(c)) && (pose is null || pose(c))).ToList();
        return new { total = images.Count + trouves.Count, modeles = images.Concat(trouves).Take(240) };
    }

    private object Lire(JsonObject d)
    {
        var (jeu, rep) = Pret();
        float N(string nom) => d[nom] is { } v && float.IsFinite(v.GetValue<float>()) ? v.GetValue<float>() : throw new Probleme($"Valeur manquante : {nom}");
        var zone = new Zone(jeu, rep);
        var l = d["niveaux"] is JsonArray { Count: > 0 } choisis ? zone.Lire(choisis.Select(c => c!.GetValue<string>()))
            : zone.Lire(N("x"), N("y"), d["z"] is null ? null : N("z"), Math.Clamp(N("rayon"), 500, 40000), d["carte"]?.GetValue<string>());
        var (modeles, habits) = (new Liste(), new Liste());
        static float[] M(FTransform t) => [t.Translation.X, t.Translation.Y, t.Translation.Z, t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W, t.Scale3D.X, t.Scale3D.Y, t.Scale3D.Z];
        string Id(string nature, string nom, FTransform t, Func<Forme> creer)
        {
            // Meme objet, meme identifiant : la page sait qu'elle l'a deja.
            var id = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{nature}|{nom}|{t}")))[..16];
            if (_uniques.Count > 20000) _uniques.Clear();
            _uniques[id] = creer;
            return id;
        }
        object Objet(Ici<Piece> i, bool morceau) => new
        {
            c = morceau ? i.Quoi.Parent : i.Quoi.Cle, k = i.Quoi.Classe, m = modeles.Numero(i.Quoi.CheminMesh), h = habits.Numero(i.Quoi.Habits), g = Sol.EstChemin(i.Quoi.CheminMesh) ? "courbes" : HLExtracteur.Zone.Nature(i.Quoi), b = i.Quoi.Bloque, n = i.Niveau, t = M(i.Quoi.Monde), f = Sol.EstChemin(i.Quoi.CheminMesh) && i.Quoi.Visible ? Id("chemin", i.Quoi.CheminMesh, i.Quoi.Monde, () => Sol.Chemin(jeu, l.Niveaux[i.Niveau], i.Quoi.CheminMesh, rep.DansLeNiveau(l.Niveaux[i.Niveau], i.Quoi.Monde))) : null, // un chemin n'existe pas au-dessus du sol : le jeu l'y imprime
        };
        return new
        {
            carte = l.Carte, modeles = modeles.Valeurs, habits = habits.Valeurs,
            niveaux = l.Niveaux.Select(c => new { chemin = c, nom = Repertoire.NomCourt(c), lieu = Repertoire.Lieu(c), role = Repertoire.Role(c) }),
            objets = l.Objets.Select(o => Objet(o, false)).ToList(),
            decor = l.Morceaux.Where(o => o.Quoi.CheminMesh != "").Select(o => Objet(o, true)).ToList(),
            uniques = l.Terrains.Select(t => new { id = Id("sol2", t.Quoi.Nom, t.Quoi.Monde, () => Sol.Dalle(jeu.Composant<ULandscapeComponent>(t.Quoi.Niveau, t.Quoi.Numero), t.Quoi.Monde)), nom = "Terrain", g = "terrain", n = t.Niveau, t = M(t.Quoi.Monde) })
                .Concat(l.Courbes.Select(c => new { id = Id("courbe2", c.Quoi.Nom, c.Quoi.Monde, () => Sol.Courbe(jeu, c.Quoi, rep.DansLeNiveau(c.Quoi.Niveau, c.Quoi.Monde))), nom = c.Quoi.Acteur, g = "courbes", n = c.Niveau, t = M(c.Quoi.Monde) })).ToList(),
            reperes = l.Reperes.Select(x => new { c = x.Quoi.Cle, k = x.Quoi.Classe, g = x.Quoi.Genre, i = x.Quoi.Info, n = x.Niveau, t = M(x.Quoi.Monde), f = x.Quoi.Forme }).ToList(),
        };
    }

    private byte[]? _lointain;

    /// <summary>Tout le monde ouvert vu de loin, avec les copies allegees que le jeu a preparees : terrain, forets, villages, chateau.</summary>
    private byte[] Monde()
    {
        var (jeu, rep) = Pret();
        lock (_verrou) if (_lointain is not null) return _lointain;
        rep.Placer(rep.Niveaux.Keys.First()); // relie les niveaux au monde ouvert
        var (modeles, habits) = (new Liste(), new Liste());
        var (niveaux, objets) = (new List<object>(), new List<object>());
        foreach (var (f, finesse, pose) in rep.Lointains().OrderBy(x => x.Fiche.Chemin, StringComparer.OrdinalIgnoreCase))
        {
            Contenu? c;
            try { c = jeu.Contenu(f.Chemin); } catch (Exception e) { Serilog.Log.Warning(e, "Niveau illisible : {Chemin}", f.Chemin); continue; }
            if (c is null) continue;
            var avant = objets.Count;
            foreach (var p in c.Objets.Concat(c.Morceaux))
            {
                if (p.CheminMesh == "" || !p.Visible) continue;
                var t = Niveau.Fois(p.Monde, pose);
                objets.Add(new object[] { niveaux.Count, modeles.Numero(p.CheminMesh), habits.Numero(p.Habits), new[] { t.Translation.X, t.Translation.Y, t.Translation.Z, t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W, t.Scale3D.X, t.Scale3D.Y, t.Scale3D.Z } });
            }
            if (objets.Count == avant) continue;
            // Emprise du niveau : beaucoup de ces copies ont leur point d'ancrage a l'origine du monde.
            var (x0, y0, x1, y1) = (float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
            foreach (var p in c.Objets.Concat(c.Morceaux).Where(p => p.CheminMesh != "" && p.Visible).AsParallel().Select(p => jeu.Emprise(p.CheminMesh)?.Dans(Niveau.Fois(p.Monde, pose))).Where(e => e is not null).Select(e => e!.Value).ToList())
                (x0, y0, x1, y1) = (MathF.Min(x0, p.Milieu.X - p.Demi.X), MathF.Min(y0, p.Milieu.Y - p.Demi.Y), MathF.Max(x1, p.Milieu.X + p.Demi.X), MathF.Max(y1, p.Milieu.Y + p.Demi.Y));
            if (x1 < x0) { objets.RemoveRange(avant, objets.Count - avant); continue; }
            niveaux.Add(new { nom = Repertoire.NomCourt(f.Chemin), d = finesse, b = new[] { x0, y0, x1, y1 } });
        }
        var octets = Json(new { modeles = modeles.Valeurs, habits = habits.Valeurs, niveaux, objets });
        lock (_verrou) _lointain = octets;
        return octets;
    }

    // La nature entre dans la cle du cache : "sol" remplace "terrain", dont les dalles gardees sur disque etaient decalees.
    /// <summary>Numerote des textes repetes pour ne les envoyer qu'une fois.</summary>
    private sealed class Liste
    {
        public readonly List<string> Valeurs = [];
        private readonly Dictionary<string, int> _numeros = [];
        public int Numero(string v)
        {
            if (v == "") return -1;
            if (!_numeros.TryGetValue(v, out var n)) { _numeros[v] = n = Valeurs.Count; Valeurs.Add(v); }
            return n;
        }
    }

    private static string Chemin(string? c) => c is not null && Regex.IsMatch(c, @"^/[^\\:*?""<>|]+\.[^/\\.]+$") && !c.Contains("..") ? c : throw new Probleme("Chemin inattendu.");

    private object Decrire(Matiere m) => new { c = m.Chemin, couleur = m.Couleur, opacite = m.Opacite, canal = m.Canal, inverse = m.Inverse, teinte = m.Teinte, fond = m.Fond, seuil = m.Seuil, deux = m.DeuxFaces, gris = m.Gris, iris = m.Iris, motif = m.Motif, echelle = m.Echelle == 1 ? null : (float?) m.Echelle, delave = m.Delave == 0 ? null : (float?) m.Delave, force = m.Force == 1 ? null : (float?) m.Force, cadre = m.Cadre, rond = m.Rond ? true : (bool?) null,
        couches = m.Couches?.Select(c => new { couleur = c.Couleur, teinte = c.Teinte, delave = c.Delave, echelle = c.Echelle, monde = c.Monde, poids = c.Poids, fixe = c.Fixe, @base = c.Base, masque = c.Masque, haut = c.Haut, pente = c.Pente, decalage = c.Decalage, somme = c.Somme, coeur = c.Coeur, bord = c.Bord }), allee = m.Allee ? true : (bool?) null,
        masque = m.Masque == "" ? null : m.Masque, canalMasque = m.Masque == "" ? null : m.CanalMasque, echelleMasque = m.EchelleMasque == 1 ? null : (float?) m.EchelleMasque, monde = m.Monde == 0 ? null : (float?) m.Monde, serre = m.Monde == 0 && m.Couches?.Any(c => c.Monde > 0) != true ? null : (float?) m.Serre };

    /// <summary>
    /// Envoie en une seule reponse tout ce que la page demande, des que c'est pret. Demandes : "m0|modele" (detail 0 a 2), "u|sol ou courbe", "x|collisions", "t512|texture", "w512|texture en image".
    /// Chaque trame : numero de la demande, taille, octets. Taille -1 : echec. Numero -1 : description de materiaux, toujours envoyee avant le modele qui les porte.
    /// </summary>
    private void Flux(JsonObject d, HttpListenerResponse s)
    {
        Pret();
        var demandes = d["cles"]!.AsArray().Select(c => c!.GetValue<string>()).ToList();
        var habits = d["matieres"]?.AsArray().Select(c => c!.GetValue<string>()).ToList() ?? [];
        s.ContentType = Binaire;
        s.SendChunked = true;
        using var trames = new BlockingCollection<(int Numero, byte[]? Octets)>(256);
        using var arret = new CancellationTokenSource();
        // Celui qui a besoin d'un materiau deja en cours de lecture attend qu'il soit parti : la page le recoit toujours avant.
        var decrits = new ConcurrentDictionary<string, Lazy<bool>>();
        void Habiller(IEnumerable<string> chemins)
        {
            foreach (var c in chemins.Where(c => c != ""))
                _ = decrits.GetOrAdd(c, m => new Lazy<bool>(() => { trames.Add((-1, Json(new[] { Decrire(_matieres!.Lire(m)) })), arret.Token); return true; })).Value;
        }
        var travail = Task.Run(() =>
        {
            try
            {
                var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1), CancellationToken = arret.Token };
                Parallel.ForEach(habits, options, h => Habiller([h]));
                // Sans reserve d'avance : les demandes partent dans l'ordre voulu par la page, le plus proche d'abord.
                Parallel.ForEach(Partitioner.Create(Enumerable.Range(0, demandes.Count), EnumerablePartitionerOptions.NoBuffering), options, i =>
                {
                    byte[]? octets = null;
                    try
                    {
                        octets = Servir(demandes[i]);
                        if (demandes[i][0] is 'm' or 'u') Habiller(Portes(octets));
                    }
                    catch (Exception e) when (e is not OperationCanceledException) { if (e is not Probleme) Serilog.Log.Warning(e, "Illisible : {Demande}", demandes[i]); }
                    trames.Add((i, octets), arret.Token);
                });
            }
            catch (OperationCanceledException) { /* page partie ailleurs */ }
            finally { trames.CompleteAdding(); }
        });
        try
        {
            using var sortie = new BufferedStream(s.OutputStream, 1 << 18);
            Span<byte> tete = stackalloc byte[8];
            while (true)
            {
                if (!trames.TryTake(out var t))
                {
                    sortie.Flush(); // rien de pret : on envoie ce qu'on a
                    if (!trames.TryTake(out t, Timeout.Infinite)) break;
                }
                BitConverter.TryWriteBytes(tete, t.Numero);
                BitConverter.TryWriteBytes(tete[4..], t.Octets?.Length ?? -1);
                sortie.Write(tete);
                if (t.Octets is not null) sortie.Write(t.Octets);
            }
            sortie.Flush();
            s.Close();
        }
        finally { arret.Cancel(); travail.Wait(); }
    }

    /// <summary>Materiaux cites dans l'entete d'un modele.</summary>
    private static IEnumerable<string> Portes(byte[] octets)
    {
        using var j = JsonDocument.Parse(octets.AsMemory(4, BitConverter.ToInt32(octets)));
        return j.RootElement.TryGetProperty("sections", out var l) ? l.EnumerateArray().Select(x => x.GetProperty("m").GetString() ?? "").Where(m => !m.StartsWith('~')).ToList() : [];
    }

    /// <summary>Une image du sol, dans la meme enveloppe que les textures, avec sa couleur moyenne.</summary>
    private byte[] ImageDuSol(int k)
    {
        var (i, moyenne) = _textures!.PourSol(Sol.Chemin(Sol.Images[k])); var json = JsonSerializer.SerializeToUtf8Bytes(new { format = "dxt1", moyenne, niveaux = i.Niveaux.Select(n => new[] { n.L, n.H, n.D.Length }) });
        var vide = (4 - json.Length % 4) % 4; using var s = new MemoryStream(); s.Write(BitConverter.GetBytes(json.Length + vide)); s.Write(json); for (var n = 0; n < vide; n++) s.WriteByte((byte) ' '); foreach (var n in i.Niveaux) s.Write(n.D); return s.ToArray();
    }

    private byte[] Servir(string demande)
    {
        var barre = demande.IndexOf('|');
        if (barre < 1) throw new Probleme("Demande inattendue.");
        var quoi = demande[(barre + 1)..];
        var n = int.TryParse(demande.AsSpan(1, barre - 1), out var v) ? v : 0;
        return demande[0] switch
        {
            'm' => _modeles!.Lire(Chemin(quoi), Math.Clamp(n, 0, Modeles.Details - 1)),
            'x' => _modeles!.Collision(Chemin(quoi)),
            'u' => _uniques.TryGetValue(quoi, out var creer) ? _modeles!.Unique(quoi, creer) : throw new Probleme("Element expire : recharge la zone."),
            't' => _textures!.Brute(Chemin(quoi), Math.Clamp(n, 32, 4096)) ?? throw new Probleme("Format inconnu de la page."),
            's' => n < Sol.Images.Length ? ImageDuSol(n) : throw new Probleme("Demande inattendue."),
            'w' => _textures!.Webp(Chemin(quoi), Math.Clamp(n, 32, 4096)),
            _ => throw new Probleme("Demande inattendue."),
        };
    }

    // ---------------------------------------------------------------- Blender

    private string DossierBlender => Path.Combine(r.Sortie, "blender");

    private object VersBlender(JsonObject d)
    {
        var (jeu, _) = Pret();
        if (!Monitor.TryEnter(_export)) throw new Probleme("Un export est deja en cours.");
        try
        {
            var nom = Nom(d["nom"]?.GetValue<string>());
            var o = d["options"]!.AsObject();
            bool Oui(string c) => o[c]?.GetValue<bool>() == true;
            var finition = new Finition(Math.Clamp(o["textures"]?.GetValue<int>() ?? 1024, 0, 8192), Oui("relief"), Oui("collisions"), Math.Clamp(o["detail"]?.GetValue<int>() ?? 0, 0, 2));
            var elements = new List<Element>();
            foreach (var n in d["objets"]!.AsArray().Select(x => x!.AsObject()))
            {
                var t = Dix(n["t"], n["nom"]!.GetValue<string>());
                var extras = new JsonObject { ["hl_mesh"] = n["modele"]!.GetValue<string>(), ["hl_niveau"] = n["niveau"]?.GetValue<string>() ?? "" };
                if (n["habits"]?.GetValue<string>() is { Length: > 0 } h) extras["hl_habits"] = h;
                if (n["cle"]?.GetValue<string>() is { Length: > 0 } cle)
                {
                    extras["hl_key"] = cle; extras["hl_class"] = n["classe"]?.GetValue<string>() ?? "";
                    extras["hl_t0"] = new JsonArray(Dix(n["t0"], cle).Select(v => (JsonNode) v).ToArray());
                    if (n["morceau"] is { } p) extras["hl_morceau"] = p.GetValue<int>();
                }
                else if (n["id"]?.GetValue<string>() is { Length: > 0 } id) extras["hl_id"] = id;
                if (n["libre"]?.GetValue<bool>() == true) extras["hl_libre"] = true;
                elements.Add(new Element(Chemin(n["modele"]!.GetValue<string>()), n["habits"]?.GetValue<string>() ?? "", n["nom"]!.GetValue<string>(), n["niveau"]?.GetValue<string>() ?? "Ajouts", t, extras));
            }
            _avance = "Lecture des modeles";
            foreach (var u in d["uniques"]?.AsArray() ?? [])
            {
                if (!_uniques.TryGetValue(u!["id"]!.GetValue<string>(), out var creer)) continue;
                try { elements.Add(new Element("", "", u["nom"]!.GetValue<string>(), u["niveau"]!.GetValue<string>(), Dix(u["t"], "terrain"), new JsonObject { ["hl_info"] = u["nom"]!.GetValue<string>() }, creer())); }
                catch (Exception e) when (e is not Probleme) { Serilog.Log.Warning(e, "Element illisible : {Nom}", u["nom"]); }
            }
            if (elements.Count == 0) throw new Probleme("Rien à exporter.");
            var origine = d["origine"]!.AsArray().Select(v => v!.GetValue<float>()).ToArray();
            Directory.CreateDirectory(DossierBlender);
            var export = new ExportBlender(jeu, _matieres!, _textures!, t => _avance = t);
            int ecrits;
            string cible;
            if (Oui("separes"))
            {
                cible = Path.Combine(DossierBlender, nom + "-modeles");
                ecrits = export.Separes(cible, elements, finition);
            }
            else
            {
                cible = Path.Combine(DossierBlender, nom + ".glb");
                ecrits = export.Scene(cible, elements, origine, finition, new JsonObject
                {
                    ["hlAtelier"] = new JsonObject { ["format"] = 1, ["nom"] = nom, ["carte"] = d["carte"]?.GetValue<string>() ?? "Overland", ["origine"] = new JsonArray(origine[0], origine[1], origine[2]), ["masques"] = d["masques"]?.DeepClone() ?? new JsonArray() },
                });
            }
            return new { chemin = cible, dossier = Oui("separes") ? cible : DossierBlender, n = ecrits, mo = Oui("separes") ? 0 : new FileInfo(cible).Length / 1e6, rates = export.Rates.Distinct().Take(12), nrates = export.Rates.Distinct().Count() };
        }
        finally { _avance = ""; Monitor.Exit(_export); }
    }

    private static float[] Dix(JsonNode? n, string nom)
    {
        var t = n?.AsArray().Select(x => x!.GetValue<float>()).ToArray() ?? [];
        return t.Length == 10 && t.All(float.IsFinite) ? t : throw new Probleme($"Position invalide : {nom}");
    }

    /// <summary>Changements renvoyes par l'addon Blender.</summary>
    private object Retours() => !Directory.Exists(DossierBlender) ? Array.Empty<object>() : new DirectoryInfo(DossierBlender).GetFiles("*.retour.json").OrderByDescending(f => f.LastWriteTime)
        .Select(f => new { nom = f.Name[..^".retour.json".Length], date = f.LastWriteTime.ToString("yyyy-MM-dd HH:mm") });

    private byte[] Retour(string nom)
    {
        var f = Path.Combine(DossierBlender, Nom(nom) + ".retour.json");
        return File.Exists(f) ? File.ReadAllBytes(f) : throw new Probleme("Ce retour de Blender n'existe plus.");
    }

    private object Montrer(JsonObject d)
    {
        var cible = Path.GetFullPath(d["dossier"]!.GetValue<string>());
        var permis = new[] { r.Sortie, r.Ressources }.Where(p => p != "").Select(Path.GetFullPath);
        if (!permis.Any(p => cible.StartsWith(p, StringComparison.OrdinalIgnoreCase)) || !Directory.Exists(cible)) throw new Probleme("Dossier introuvable.");
        Process.Start(new ProcessStartInfo(cible) { UseShellExecute = true });
        return new { ok = true };
    }

    // ---------------------------------------------------------------- projets

    private readonly Projets _projets = new(r.Sortie);
    private static string Nom(string? nom) => HLExtracteur.Projets.Nom(nom);
    private static void Ecrire(string fichier, JsonNode contenu) => HLExtracteur.Projets.Ecrire(fichier, contenu);

    // ---------------------------------------------------------------- kits

    private string DossierKits => Path.Combine(r.Sortie, "kits");

    private string FichierKit(string? nom, bool existe = false)
    {
        nom = nom?.Trim() ?? "";
        if (!Regex.IsMatch(nom, @"^[\p{L}\p{N}][\p{L}\p{N} _\-]{0,39}$")) throw new Probleme("Nom de kit : lettres, chiffres, espaces, - et _, 40 au plus.");
        var f = Path.Combine(DossierKits, $"kit-{nom}.json");
        if (existe && !File.Exists(f)) throw new Probleme($"Kit introuvable : {nom}");
        return f;
    }

    private object Kits()
    {
        var d = new DirectoryInfo(DossierKits);
        return !d.Exists ? Array.Empty<string>() : d.GetFiles("kit-*.json").OrderByDescending(f => f.LastWriteTime).Select(f => Path.GetFileNameWithoutExtension(f.Name)[4..]).ToArray();
    }

    private object GarderKit(JsonObject d)
    {
        var f = FichierKit(d["nom"]?.GetValue<string>());
        if (d["objets"] is not JsonArray { Count: > 0 and <= 5000 }) throw new Probleme("Un kit contient de 1 à 5000 objets.");
        lock (_verrou)
        {
            if (File.Exists(f) && d["remplacer"]?.GetValue<bool>() != true) throw new Probleme("Ce kit existe déjà.");
            Directory.CreateDirectory(DossierKits);
            d.Remove("remplacer");
            Ecrire(f, d);
        }
        return new { ok = true };
    }

    private object RetirerKit(JsonObject d)
    {
        var f = FichierKit(d["nom"]?.GetValue<string>(), true);
        var corbeille = Directory.CreateDirectory(Path.Combine(DossierKits, "retires")).FullName;
        File.Move(f, Path.Combine(corbeille, $"{Path.GetFileNameWithoutExtension(f)} {DateTime.Now:yyyyMMdd-HHmmss}.json"), true);
        return new { ok = true };
    }

    private object Regler(JsonObject d)
    {
        var dossier = d["ressources"]?.GetValue<string>().Trim().Trim('"') ?? "";
        if (dossier != "" && !Directory.Exists(dossier)) throw new Probleme($"Dossier introuvable : {dossier}");
        // On accepte aussi le dossier du serveur lui-meme.
        if (dossier != "" && !Path.GetFileName(dossier.TrimEnd('\\', '/')).Equals("resources", StringComparison.OrdinalIgnoreCase))
        {
            if (Directory.Exists(Path.Combine(dossier, "resources"))) dossier = Path.Combine(dossier, "resources");
            else if (File.Exists(Path.Combine(dossier, "server.json"))) throw new Probleme("Ce serveur n'a pas encore de dossier resources : crée-le à côté de server.json.");
        }
        r.Ressources = dossier;
        r.Compte = d["compte"]?.GetValue<string>().Trim() ?? "";
        r.GarderMurs = d["garderMurs"]?.GetValue<bool>() ?? false;
        if (d["unreal"]?.GetValue<string>() is { } unreal) r.Unreal = Conversion.Verifier(unreal);
        r.Distant = d["distant"] is JsonObject o ? LireDistant(o) : new Distant();
        r.Ecrire();
        return Etat();
    }

    private static Distant LireDistant(JsonObject o)
    {
        string T(string c) => o[c]?.ToString().Trim() ?? "";
        var x = new Distant { Adresse = T("adresse"), Port = int.TryParse(T("port"), out var p) ? p : 22, Utilisateur = T("utilisateur"), Dossier = T("dossier") };
        x.Verifier();
        return x;
    }

    /// <summary>Teste la connexion au serveur distant, ou ouvre la fenetre qui y installe la cle.</summary>
    private static object EssayerDistant(JsonObject d)
    {
        var x = LireDistant(d);
        if (d["installer"]?.GetValue<bool>() == true) return x.InstallerCle();
        try { return new { ok = true, message = x.Tester(), dossier = x.Dossier }; }
        catch (Distant.SansCle e) { return new { ok = false, cle = true, message = e.Message }; }
    }

    // ---------------------------------------------------------------- export Arcane MP

    /// <summary>Dossier ou s'ecrivent les ressources : celui du serveur, ou une copie locale quand il est loin.</summary>
    private string Racine => !r.Distant.Actif && r.Ressources != "" ? r.Ressources : Path.Combine(r.Sortie, "ressources");

    /// <summary>Les deux programmes de la ressource, et leur marque : le script la rend dans etat.json, on sait ainsi lesquels tournent.</summary>
    private static (Dictionary<string, string> Codes, string Marque) Programmes(string nom)
    {
        string Code(string cote, params string[] morceaux) => string.Join("\n", morceaux.Select(m => Encoding.UTF8.GetString(Interne($"ressource/{cote}/{m}.js")))).Replace("__NAME__", nom);
        var l = new Dictionary<string, string> { ["server"] = Code("server", "mouvement", "main", "scenes", "portes"), ["client"] = Code("client", "main", "scenes") };
        var marque = HLExtracteur.Voyant.Version(l["server"] + l["client"]); l["server"] = l["server"].Replace("__VERSION__", marque); return (l, marque);
    }
    private Voyant Voyant => _voyant ??= new(r, _projets, () => Racine);
    private Voyant? _voyant;
    private object EtatServeur(string? nom, bool frais) => Voyant.Dire(nom, nom is null or "" ? "" : _marques.GetOrAdd(Nom(nom), n => Programmes(n).Marque), frais);
    private readonly ConcurrentDictionary<string, string> _marques = new();

    private object Exporter(JsonObject d)
    {
        var nom = Nom(d["nom"]?.GetValue<string>());
        if (nom == "hlmap-scanner") throw new Probleme("Ce nom est réservé.");
        // Modeles importes : sans leur conversion, personne ne les verrait en jeu. On le dit avant de toucher au serveur.
        var importes = Importes(d).Select(c => { try { return Pret().Item1.Perso.Voulue(c); } catch (Probleme) { return null; } }).Where(f => f is not null).Select(f => f!).DistinctBy(Conversion.NomEnJeu).ToList();
        var prets = importes.Count > 0 ? _conversion.Prete(nom, importes) : null;
        if (importes.Count > 0 && prets is null && d["sansModeles"]?.GetValue<bool>() != true) return new { aConvertir = importes.Select(f => f.Demande), noms = importes.Select(f => f.Titre).Distinct(), images = importes.Where(f => f.Image).Select(f => f.Titre).Distinct().Count(), unreal = _conversion.Unreal(), nom };
        var loin = r.Distant.Actif;
        var racine = Racine;
        if (!loin && r.Ressources != "" && !Directory.Exists(racine)) throw new Probleme($"Dossier introuvable : {racine}");
        var cible = Path.Combine(racine, nom);
        if (loin) r.Distant.Reprendre(nom, cible);
        var manifeste = Path.Combine(cible, "package.json");
        if (Directory.Exists(cible) && Directory.EnumerateFileSystemEntries(cible).Any())
        {
            var notre = false;
            try { notre = JsonNode.Parse(File.ReadAllText(manifeste))?["hlMapBridge"]?.GetValue<bool>() == true; }
            catch (Exception e) when (e is IOException or JsonException or InvalidOperationException) { /* pas une ressource de l'outil */ }
            if (!notre && !loin) throw new Probleme($"{cible} existe déjà et ne vient pas de cet outil : choisis un autre nom.");
            if (!notre && (File.Exists(manifeste) || File.Exists(Path.Combine(cible, "server", "main.js")))) throw new Probleme($"Ton serveur a déjà une ressource {nom} qui ne vient pas de l'Atelier : choisis un autre nom.");
        }

        var cacher = d["cacher"]!.AsArray().Select(x => x!.GetValue<string>()).Distinct().ToList();
        var murs = r.GarderMurs || cacher.Count == 0 || _jeu is not { } jeu || _rep is not { } rep ? [] : new Murs(jeu, rep).Sous(cacher);
        cacher.AddRange(murs);
        var objets = new JsonArray();
        var ids = new HashSet<string>();
        string Identifiant(string libelle)
        {
            var bases = Regex.Replace(libelle, "[^A-Za-z0-9_]+", "_").Trim('_');
            if (bases == "") bases = "objet";
            if (bases.Length > 40) bases = bases[..40];
            var id = bases;
            for (var n = 2; !ids.Add(id); n++) id = $"{bases}_{n}";
            return id;
        }
        var renvois = new Dictionary<string, string>(); // objets des scenes : nom provisoire -> identifiant
        foreach (var o in d["objets"]!.AsArray())
        {
            var t = o!["t"]!.AsArray().Select(x => x!.GetValue<float>()).ToArray();
            var modele = o["modele"]!.GetValue<string>();
            var nomObjet = o["nom"]!.GetValue<string>();
            if (Perso.Est(modele)) modele = Pret().Item1.Perso.Lire(modele) is var importe ? Conversion.CheminEnJeu(nom, importe) : modele;
            if (t.Length != 10 || t.Any(v => !float.IsFinite(v))) throw new Probleme($"Position invalide : {nomObjet}");
            if (!Regex.IsMatch(modele, @"^/[A-Za-z0-9_]+(/[^/.\s]+)+\.[^/.\s]+$")) throw new Probleme($"Chemin de modèle refusé par Arcane MP : {modele}");
            if (t[7..].Any(v => MathF.Abs(v) is < .001f or > 1000)) throw new Probleme($"Échelle hors limites (0,001 à 1000) : {nomObjet}");
            var q = Niveau.Norme(new FQuat(t[3], t[4], t[5], t[6])).Rotator();
            var id = Identifiant(nomObjet);
            if (o["ref"]?.GetValue<string>() is { } renvoi) renvois[renvoi] = id;
            var element = new JsonObject
            {
                ["id"] = id, ["name"] = nomObjet, ["layer"] = o["couche"]?.GetValue<string>() ?? "Base", ["model"] = modele,
                ["position"] = new JsonObject { ["x"] = t[0], ["y"] = t[1], ["z"] = t[2] },
                ["rotation"] = new JsonObject { ["pitch"] = q.Pitch, ["yaw"] = q.Yaw, ["roll"] = q.Roll },
                ["scale"] = new JsonObject { ["x"] = t[7], ["y"] = t[8], ["z"] = t[9] },
                ["collision"] = o["collision"]?.GetValue<bool>() ?? true, ["streamRange"] = 50000,
            };
            // Arcane MP remplace au plus 16 materiaux par objet, emplacements 0 a 63.
            // Une image a toi pas encore convertie, ou retiree depuis : l'objet garde sa matiere d'origine plutot qu'un damier.
            string? EnJeu(string m) { if (!Perso.Est(m)) return m; if (prets is null) return null; try { return Conversion.MatiereEnJeu(nom, Pret().Item1.Perso.Voulue(m), m); } catch (Probleme) { return null; } }
            var habits = Habits(o["habits"]?.GetValue<string>()).Where(h => h.Key is >= 0 and < 64).Select(h => (h.Key, M: EnJeu(h.Value))).Where(h => h.M is not null).Take(16);
            var remplaces = new JsonObject(habits.Select(h => KeyValuePair.Create(h.Key.ToString(), (JsonNode?) h.M)));
            if (remplaces.Count > 0) element["materials"] = remplaces;
            if (o["plus"] is JsonObject plus) Plus(element, plus, nomObjet);
            objets.Add(element);
        }
        var scenes = d["scenes"]?.DeepClone().AsArray() ?? [];
        foreach (var m in scenes.SelectMany(x => x!["groupes"]!.AsArray()).SelectMany(g => g!["membres"]!.AsArray()))
        {
            m!["id"] = renvois[m["ref"]!.GetValue<string>()];
            m.AsObject().Remove("ref");
        }
        var portes = d["portes"]?.DeepClone().AsArray() ?? [];
        foreach (var m in portes.SelectMany(x => x!["battants"]!.AsArray()).SelectMany(b => b!["membres"]!.AsArray()))
        {
            m!["id"] = renvois[m["ref"]!.GetValue<string>()];
            m.AsObject().Remove("ref");
        }
        var verrous = new JsonArray();
        foreach (var v in d["verrous"]?.AsArray() ?? [])
        {
            // « /Game/…/SUB_X.SUB_X:PersistentLevel.Acteur » : le chemin d'une porte posee dans un niveau.
            var (niveau, acteur) = (v!["niveau"]!.GetValue<string>(), v["acteur"]!.GetValue<string>());
            var court = Repertoire.NomCourt(niveau);
            var paquet = Regex.Replace(niveau, "^[^/]+/Content/", "/Game/");
            verrous.Add(new JsonObject { ["nom"] = v["nom"]?.DeepClone(), ["acteur"] = acteur, ["court"] = court, ["selecteur"] = $"{paquet}.{court}:PersistentLevel.{acteur}", ["x"] = v["x"]!.DeepClone(), ["y"] = v["y"]!.DeepClone(), ["z"] = v["z"]!.DeepClone(), ["etat"] = v["etat"]!.DeepClone() });
        }
        // Ligne de temps : ce qui ferait echouer le serveur de jeu.
        foreach (var (scene, etape) in scenes.SelectMany(x => x!["etats"]!.AsArray().Select(e => (x["nom"]!.GetValue<string>(), e!))))
        {
            if (etape["ligne"] is not JsonObject ligne) continue;
            if (ligne["duree"] is not { } duree || duree.GetValue<double>() is not (> 0 and <= 600)) throw new Probleme($"« {scene} » : la durée doit rester entre 0,5 et 600 secondes.");
            foreach (var e in ligne["effets"]!.AsArray())
            {
                if (new[] { "t", "x", "y", "z" }.Any(k => e![k] is not { } v || !double.IsFinite(v.GetValue<double>()))) throw new Probleme($"« {scene} » : un effet n'a pas de place.");
                if (e!["son"] is { } son ? !Regex.IsMatch(son.GetValue<string>(), "^[A-Za-z0-9_]{1,128}$") : !Regex.IsMatch(e["modele"]?.GetValue<string>() ?? "", @"^/[A-Za-z0-9_]+(/[^/.\s]+)+\.[^/.\s]+$")) throw new Probleme($"« {scene} » : choisis un effet ou un son du jeu.");
            }
        }
        foreach (var p in scenes.SelectMany(x => x!["groupes"]!.AsArray()).SelectMany(g => g!["pistes"]?.AsArray() ?? []).Where(p => p is not null).SelectMany(p => p!["points"]!.AsArray()))
            if (p!["p"]!.AsArray() is not { Count: 10 } pose || pose.Any(v => !double.IsFinite(v!.GetValue<double>()))) throw new Probleme("Un point de la ligne de temps est abîmé.");
        // Elements vivants : la page les prepare au format de la ressource, on verifie ce qui ferait echouer le serveur de jeu.
        var genres = Vivants.ToDictionary(g => g, _ => new JsonArray());
        JsonObject Vivant(string genre, JsonObject item, string id)
        {
            var libelle = item["name"]?.GetValue<string>() ?? genre;
            if (!Vivants.Contains(genre)) throw new Probleme($"Genre inconnu : {genre}");
            foreach (var axe in new[] { "x", "y", "z" }) if (item["position"]?[axe] is not { } v || !double.IsFinite(v.GetValue<double>())) throw new Probleme($"Position invalide : {libelle}");
            if (genre is "npcs" or "beasts" or "characters" && !Regex.IsMatch(item["gameId"]?.GetValue<string>() ?? "", "^[A-Za-z0-9_]{1,64}$")) throw new Probleme($"« {libelle} » : choisis qui il est.");
            if (genre == "sounds" && !Regex.IsMatch(item["sound"]?.GetValue<string>() ?? "", "^[A-Za-z0-9_]{1,128}$")) throw new Probleme($"« {libelle} » : choisis un son.");
            if (genre == "effects" && !Regex.IsMatch(item["model"]?.GetValue<string>() ?? "", @"^/[A-Za-z0-9_]+(/[^/.\s]+)+\.[^/.\s]+$")) throw new Probleme($"« {libelle} » : choisis un effet.");
            if (item["path"]?["points"] is JsonArray { Count: > 64 }) throw new Probleme($"« {libelle} » : un trajet a 64 points au plus.");
            var copie = item.DeepClone().AsObject();
            copie["id"] = id;
            return copie;
        }
        foreach (var v in d["vivants"]?.AsArray() ?? [])
        {
            var genre = v!["kind"]!.GetValue<string>();
            var item = v["item"]!.AsObject();
            genres.GetValueOrDefault(genre)?.Add(Vivant(genre, item, Identifiant(item["name"]?.GetValue<string>() ?? genre)));
        }
        var actifs = 0;
        foreach (var v in scenes.SelectMany(x => x!["vivants"]?.AsArray() ?? []))
        {
            var genre = v!["kind"]!.GetValue<string>();
            var etats = v["etats"]!.AsArray();
            var id = Identifiant(etats.Select(e => e?["name"]?.GetValue<string>()).FirstOrDefault(e => e is not null) ?? genre);
            for (var i = 0; i < etats.Count; i++) if (etats[i] is JsonObject item) etats[i] = Vivant(genre, item, id);
            actifs++;
        }
        actifs += genres.Values.Sum(g => g.Count);
        foreach (var (genre, max, quoi) in new[] { ("labels", 512, "textes"), ("zones", 4096, "zones"), ("barriers", 1024, "murs invisibles") })
            if (genres[genre].Count > max) throw new Probleme($"Trop de {quoi} : {max} au plus.");
        if (cacher.Count + objets.Count + actifs + verrous.Count == 0 && !File.Exists(Path.Combine(cible, "map.json"))) throw new Probleme("Rien à exporter : tu n'as encore rien changé.");
        if (cacher.Count > 50000) throw new Probleme("Arcane MP masque au plus 50 000 objets.");

        // Les programmes de la ressource sont les memes pour toutes les cartes : tant qu'ils ne changent pas, map.json suffit et le serveur le relit tout seul.
        var nouveau = !File.Exists(manifeste);
        var programmes = nouveau;
        var (codes, _) = Programmes(nom);
        foreach (var cote in new[] { "server", "client" })
        {
            Directory.CreateDirectory(Path.Combine(cible, cote));
            var f = Path.Combine(cible, cote, "main.js");
            var code = codes[cote];
            if (File.Exists(f) && File.ReadAllText(f) == code) continue;
            File.WriteAllText(f, code);
            programmes = true;
        }
        if (programmes) Ecrire(manifeste, new JsonObject
        {
            ["name"] = nom, ["version"] = "1.0.0", ["description"] = "Map generee par HL Extracteur", ["hlMapBridge"] = true,
            ["mafiahub"] = new JsonObject { ["clientScripts"] = new JsonArray("client/main.js"), ["serverScripts"] = new JsonArray("server/main.js"),
                ["files"] = new JsonArray("client/main.js"), ["exports"] = new JsonArray("map") },
        });
        var admins = new JsonArray();
        var config = Path.Combine(cible, "config.json");
        try { if (File.Exists(config)) admins = JsonNode.Parse(File.ReadAllText(config))?["admins"]?.DeepClone().AsArray() ?? admins; }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { throw new Probleme($"Fichier illisible : {config}"); }
        if (r.Compte != "" && admins.All(a => a?.GetValue<string>() != r.Compte)) admins.Add(r.Compte);
        Ecrire(config, new JsonObject { ["admins"] = admins });
        var envoi = Guid.NewGuid().ToString("N")[..12];
        var carte = new JsonObject
        {
            ["format"] = 2, ["envoi"] = envoi, ["area"] = d["carte"]?.GetValue<string>() ?? "Overland",
            ["hide"] = new JsonArray(cacher.Select(c => (JsonNode) c).ToArray()), ["objects"] = objets, ["scenes"] = scenes,
        };
        foreach (var (genre, l) in genres) if (l.Count > 0) carte[genre] = l;
        if (portes.Count > 0) carte["portes"] = portes;
        if (verrous.Count > 0) carte["verrous"] = verrous;
        var paquets = Paquets(cible, nom, importes.Count > 0, prets);
        Ecrire(Path.Combine(cible, "map.json"), carte); // en dernier : c'est lui que le serveur surveille
        if (loin) r.Distant.Deposer(nom, cible, programmes, paquets);
        Voyant.Noter(nom, envoi, nouveau, prets is null ? importes.Count : 0);
        return new { dossier = loin ? $"{r.Distant.Adresse} : {r.Distant.Dossier}/{nom}" : cible, distant = loin, places = objets.Count, vivants = actifs, masques = cacher.Count, murs = murs.Count, surServeur = loin || r.Ressources != "", nouveau, programmes, envoi, modeles = importes.Count, paquets = paquets is not null, invisibles = prets is null ? importes.Count : 0, images = prets is null ? importes.Count(f => f.Image) : 0 };
    }

    /// <summary>Depose les modeles convertis dans la ressource. Rend la liste des fichiers s'ils ont change depuis le dernier envoi, nul sinon.</summary>
    private static List<string>? Paquets(string cible, string nom, bool enFaut, (string Dossier, List<string> Paquets)? prets)
    {
        var (dossier, note) = (Path.Combine(cible, "paks"), Path.Combine(cible, "modeles.json")); List<string> avant = []; var bons = false;
        try { if (File.Exists(note)) { var j = JsonNode.Parse(File.ReadAllText(note))!; avant = [.. j["paquets"]!.AsArray().Select(x => x!.GetValue<string>())]; bons = j["forme"]?.GetValue<int>() == Conversion.Forme; } } catch (Exception e) when (e is JsonException or InvalidOperationException or NullReferenceException) { /* on redepose */ }
        if (enFaut && prets is null && (bons || avant.Count == 0)) return null; // envoye sans eux : ce que le serveur a deja reste, sauf s'il vient d'une version qui faisait planter le jeu
        var voulus = prets?.Paquets ?? []; if (voulus.Order().SequenceEqual(avant.Order())) return null;
        Directory.CreateDirectory(dossier);
        foreach (var p in voulus) File.Copy(Path.Combine(prets!.Value.Dossier, p), Path.Combine(dossier, p), true);
        foreach (var p in avant.Except(voulus).Where(p => p.StartsWith($"z_{nom}_", StringComparison.Ordinal))) try { File.Delete(Path.Combine(dossier, p)); } catch (IOException e) { Serilog.Log.Warning(e, "Ancien paquet"); } // le serveur le lit peut-etre encore
        Ecrire(note, new JsonObject { ["forme"] = Conversion.Forme, ["paquets"] = new JsonArray([.. voulus.Select(v => (JsonNode) v)]), ["anciens"] = new JsonArray([.. avant.Except(voulus).Select(v => (JsonNode) v)]) }); return voulus;
    }

    /// <summary>Reglages de jeu d'un objet : invite, portees, effet, son, animation, physique, monde virtuel.</summary>
    private static void Plus(JsonObject element, JsonObject plus, string nom)
    {
        string? T(string k) => plus[k]?.GetValue<string>() is { Length: > 0 } v ? v : null;
        double? N(string k) => plus[k] is { } v && double.IsFinite(v.GetValue<double>()) ? v.GetValue<double>() : null;
        string Asset(string v) => Regex.IsMatch(v, @"^/[A-Za-z0-9_]+(/[^/.\s]+)+\.[^/.\s]+$") ? v : throw new Probleme($"« {nom} » : ce chemin n'est pas complet : {v}");
        var options = new JsonObject();
        if (T("invite") is { } invite) options["promptText"] = invite;
        if (N("vu") is { } vu) options["drawDistance"] = Math.Round(vu * 100);
        if (N("charge") is { } charge) element["streamRange"] = Math.Clamp(Math.Round(charge * 100), 100, 200000);
        if (T("effet") is { } effet) options["fx"] = Asset(effet);
        if (T("animation") is { } animation) options["animation"] = Asset(animation);
        if (T("son") is { } son) options["sound"] = Regex.IsMatch(son, "^[A-Za-z0-9_]{1,128}$") ? son : throw new Probleme($"« {nom} » : ce n'est pas un nom de son : {son}");
        if (plus["physique"]?.GetValue<bool>() == true) options["physics"] = true;
        if (options.Count > 0) element["options"] = options;
        if (N("monde") is > 0 and var monde) element["world"] = (int) monde;
    }

    private static readonly string[] Vivants = ["lights", "labels", "zones", "barriers", "npcs", "beasts", "characters", "sounds", "effects", "points"];

    /// <summary>Ce que le serveur de jeu dit de la derniere carte qu'il a appliquee.</summary>
    private object Envoi(string? nom)
    {
        return Voyant.CompteRendu(Nom(nom), TimeSpan.FromMilliseconds(900));
    }
}
