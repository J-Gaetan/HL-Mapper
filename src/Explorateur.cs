using System.Collections.Concurrent;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Engine;
using CUE4Parse.UE4.Assets.Exports.Material;
using CUE4Parse.UE4.Assets.Exports.StaticMesh;
using CUE4Parse.UE4.Assets.Exports.Texture;
using Newtonsoft.Json;

namespace HLExtracteur;

/// <summary>Parcourt les archives du jeu comme un dossier, et dit ou chaque modele est employe dans le monde.</summary>
public sealed class Explorateur(Jeu jeu, Repertoire rep)
{
    public sealed record Entree(string Nom, string Chemin, string Extension, long Taille);

    private readonly Lazy<Dictionary<string, (SortedSet<string> Dossiers, List<Entree> Fichiers)>> _arbre = new(() =>
    {
        var a = new Dictionary<string, (SortedSet<string> Dossiers, List<Entree> Fichiers)>(StringComparer.OrdinalIgnoreCase);
        (SortedSet<string> Dossiers, List<Entree> Fichiers) Ou(string d)
        {
            if (a.TryGetValue(d, out var x)) return x;
            a[d] = x = (new SortedSet<string>(StringComparer.OrdinalIgnoreCase), []);
            var barre = d.LastIndexOf('/');
            if (d != "") Ou(barre <= 0 ? "" : d[..barre]).Dossiers.Add(d[(barre + 1)..]);
            return x;
        }
        foreach (var f in jeu.Fichiers.Files.Values)
        {
            if (f.Extension.ToLowerInvariant() is "uexp" or "ubulk" or "uptnl") continue; // suites d'un autre fichier
            var c = Jeu.CheminDuJeu(f.PathWithoutExtension);
            var barre = c.LastIndexOf('/');
            Ou(c[..barre]).Fichiers.Add(new Entree(c[(barre + 1)..], c, f.Extension.ToLowerInvariant(), f.Size));
        }
        foreach (var x in a.Values) x.Fichiers.Sort((p, q) => string.Compare(p.Nom, q.Nom, StringComparison.OrdinalIgnoreCase));
        return a;
    });

    private static object Vue(Entree f) => new { nom = f.Nom, chemin = f.Chemin, ext = f.Extension, taille = f.Taille };

    public object Dossier(string chemin)
    {
        if (!_arbre.Value.TryGetValue(chemin.TrimEnd('/'), out var d)) throw new Probleme("Dossier introuvable dans les archives.");
        return new { chemin = chemin.TrimEnd('/'), dossiers = d.Dossiers, fichiers = d.Fichiers.Take(3000).Select(Vue), total = d.Fichiers.Count };
    }

    public object Chercher(string texte)
    {
        var mots = texte.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (mots.Length == 0) return new { total = 0, fichiers = Array.Empty<object>() };
        var l = _arbre.Value.Values.AsParallel().SelectMany(d => d.Fichiers).Where(f => mots.All(m => f.Nom.Contains(m, StringComparison.OrdinalIgnoreCase))).OrderBy(f => f.Nom, StringComparer.OrdinalIgnoreCase).ToList();
        return new { total = l.Count, fichiers = l.Take(500).Select(Vue) };
    }

    /// <summary>Contenu d'un fichier : sa nature, et ses proprietes en texte.</summary>
    public object Fichier(string chemin, string extension)
    {
        var paquet = jeu.Fichiers.LoadPackage(jeu.Fichiers.FixPath($"{chemin}.{(extension == "umap" ? "umap" : "uasset")}"));
        var nom = chemin[(chemin.LastIndexOf('/') + 1)..];
        var objet = extension == "umap" ? null : paquet.GetExportOrNull(nom, StringComparison.OrdinalIgnoreCase);
        var type = extension == "umap" ? "niveau" : objet switch { UStaticMesh or USkinnedAsset => "modele", UTexture2D => "texture", UMaterialInterface => "matiere", _ => "donnees" };
        object? infos = objet switch
        {
            UTexture2D t => new { largeur = t.PlatformData.SizeX, hauteur = t.PlatformData.SizeY, format = t.Format.ToString() },
            _ => null,
        };
        string json;
        const int limite = 300_000;
        try
        {
            using var texte = new StringWriter();
            var s = JsonSerializer.Create(new JsonSerializerSettings { Formatting = Formatting.Indented, ReferenceLoopHandling = ReferenceLoopHandling.Ignore });
            var n = 0;
            foreach (var e in objet is null ? paquet.ExportsLazy : [new Lazy<UObject>(objet)])
            {
                try { s.Serialize(texte, e.Value); texte.WriteLine(); }
                catch (Exception x) when (objet is null) { texte.WriteLine($"// element illisible : {x.Message}"); }
                if (texte.GetStringBuilder().Length > limite || ++n > 400) break;
            }
            json = texte.ToString();
            if (json.Length > limite) json = json[..limite] + "\n... (suite non affichee)";
        }
        catch (Exception e) { json = $"Proprietes illisibles : {e.Message}"; }
        return new { chemin, nom, type, classe = objet?.ExportType ?? (extension == "umap" ? "World" : "Donnees"), infos, json };
    }

    // ---------------------------------------------------------------- ou chaque modele sert

    private Task<ConcurrentDictionary<string, ConcurrentBag<(string Niveau, int Nombre)>>>? _presence;
    private readonly object _verrou = new();

    /// <summary>Releve une fois tous les niveaux deja lus : quelques secondes, en tache de fond.</summary>
    public Task Relever()
    {
        lock (_verrou)
            return _presence ??= Task.Run(() =>
            {
                var p = new ConcurrentDictionary<string, ConcurrentBag<(string, int)>>(StringComparer.OrdinalIgnoreCase);
                Parallel.ForEach(jeu.CoffreNiveaux.Cles.ToList(), new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, chemin =>
                {
                    if (Repertoire.EstSpecial(chemin) || jeu.CoffreNiveaux.Lire(chemin) is not { } octets) return;
                    var c = Contenus.Lire(octets, chemin);
                    foreach (var g in c.Objets.Concat(c.Morceaux).Where(o => o.CheminMesh != "").GroupBy(o => o.CheminMesh)) p.GetOrAdd(g.Key, _ => []).Add((chemin, g.Count()));
                });
                return p;
            });
    }

    /// <summary>Le modele est-il pose quelque part dans le monde ? Rien tant que le releve n'est pas fini.</summary>
    public Func<string, bool>? Poses()
    {
        Relever();
        return _presence!.IsCompleted ? _presence.Result.ContainsKey : null;
    }

    public object Ou(string modele)
    {
        Relever();
        if (!_presence!.IsCompleted) return new { pret = false, total = 0, lieux = Array.Empty<object>() };
        if (!_presence.Result.TryGetValue(modele, out var l)) return new { pret = true, total = 0, lieux = Array.Empty<object>() };
        return new
        {
            pret = true, total = l.Sum(x => x.Nombre),
            lieux = l.Where(x => rep.Niveaux.ContainsKey(x.Niveau)).OrderByDescending(x => x.Nombre).Take(300).Select(x =>
            {
                var c = jeu.Contenu(x.Niveau)!;
                var (pose, carte) = rep.Placer(x.Niveau);
                var o = c.Objets.Concat(c.Morceaux).First(o => o.CheminMesh.Equals(modele, StringComparison.OrdinalIgnoreCase));
                var t = Niveau.Fois(o.Monde, pose).Translation;
                return new { niveau = x.Niveau, lieu = Repertoire.Lieu(x.Niveau), carte, n = x.Nombre, x = t.X, y = t.Y, z = t.Z, cle = o.Cle != "" ? o.Cle : o.Parent };
            }).ToList(),
        };
    }
}
