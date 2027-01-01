using CUE4Parse.Compression;
using CUE4Parse.Encryption.Aes;
using CUE4Parse.FileProvider;
using CUE4Parse.FileProvider.Objects;
using CUE4Parse.MappingsProvider.Usmap;
using CUE4Parse.UE4.Assets;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Objects.Core.Misc;
using CUE4Parse.UE4.Objects.UObject;
using CUE4Parse.UE4.Versions;
using CUE4Parse.Utils;

namespace HLExtracteur;

/// <summary>Ouvre les archives du jeu en lecture seule.</summary>
public sealed class Jeu : IDisposable
{
    /// <summary>Ce que l'outil a deja lu, garde sur disque : contenu des niveaux, modeles et materiaux convertis.</summary>
    public readonly Coffre CoffreNiveaux, CoffreModeles, CoffreMatieres;
    private readonly Coffre _coffreEmprises;
    public readonly DefaultFileProvider Fichiers;
    public readonly string DossierPaks;
    /// <summary>Les modeles importes par l'utilisateur, qui se lisent comme ceux du jeu.</summary>
    public readonly Perso Perso;
    public readonly string Signature, SignatureNiveaux; // la seconde change quand la lecture des niveaux change : les modeles deja convertis restent valables

    public Jeu(Reglages r)
    {
        var paks = DossierPaks = r.DossierPaks(); Perso = new Perso(r.Sortie);
        if (!Enum.TryParse<EGame>(r.Version, out var version)) throw new Probleme($"Version inconnue : {r.Version}");
        // Classes propres au jeu : ce sont des composants places comme les autres.
        foreach (var c in new[] { "AkComponent", "AkPortalComponent", "AkRoomComponent", "WorldFXAudioComponent", "WorldFXComponent", "WorldFXPresetComponent", "PathComponent", "StationComponent", "AvaInsideVolumeComponent" })
            CUE4Parse.UE4.Assets.ObjectTypeRegistry.RegisterClass(c, typeof(CUE4Parse.UE4.Assets.Exports.Component.USceneComponent));
        PropertyUtil.SearchPropertyInTemplate = true; // une propriete absente garde la valeur de son modele

        var outils = Path.Combine(AppContext.BaseDirectory, "outils");
        Directory.CreateDirectory(outils);
        if (Directory.EnumerateFiles(paks, "*.utoc").Any() || Directory.EnumerateFiles(paks, "*.pak").Any())
        {
            OodleHelper.Initialize(Path.Combine(outils, OodleHelper.OodleFileName));
            ZlibHelper.Initialize(Path.Combine(outils, ZlibHelper.DllName));
            if (OodleHelper.Instance is null)
                throw new Probleme("Le module de decompression Oodle n'a pas pu etre telecharge depuis GitHub. Verifie ta connexion, puis relance.");
        }

        Fichiers = new DefaultFileProvider(paks, SearchOption.TopDirectoryOnly, new VersionContainer(version), StringComparer.OrdinalIgnoreCase);
        if (r.Mappings != "")
        {
            if (!File.Exists(r.Mappings)) throw new Probleme($"Fichier de mappings introuvable : {r.Mappings}");
            Fichiers.MappingsContainer = new FileUsmapTypeMappingsProvider(r.Mappings);
        }
        Fichiers.ReadShaderMaps = true; // dit quels reglages un materiau emploie vraiment
        Fichiers.Initialize();
        if (r.CleAes != "") Fichiers.SubmitKey(new FGuid(), new FAesKey(r.CleAes));
        else Fichiers.Mount();
        Fichiers.PostMount();
        Fichiers.LoadVirtualPaths();
        if (Fichiers.Files.Count == 0)
            throw new Probleme(Fichiers.RequiredKeys.Count > 0
                ? "Les archives sont chiffrees : il faut leur cle AES. Lance : regler aes 0x..."
                : "Aucun fichier lisible dans les archives du jeu.");
        var tailles = Directory.EnumerateFiles(paks).Select(f => new FileInfo(f)).OrderBy(f => f.Name, StringComparer.Ordinal);
        Empreintes = Fichiers.Files.Values.AsParallel().Where(f => f.Extension.Equals("uasset", StringComparison.OrdinalIgnoreCase))
            .Select(f => CheminDuJeu(f.PathWithoutExtension) + "." + f.NameWithoutExtension).GroupBy(Empreinte).ToDictionary(g => g.Key, g => g.First());
        var jeu = $"{r.Version}|{tailles.Aggregate(17L, (h, f) => unchecked(h * 31 + f.Length)):x}";
        (Signature, SignatureNiveaux) = ($"v4|{jeu}", $"v7|{jeu}");
        Coffre Ranger(string nom) => new(Path.Combine(r.Sortie, "cache", nom + ".coffre"), nom switch { "niveaux" => SignatureNiveaux, "modeles" => "5|" + Signature, _ => Signature });
        (CoffreNiveaux, CoffreModeles, CoffreMatieres, _coffreEmprises) = (Ranger("niveaux"), Ranger("modeles"), Ranger("materiaux"), Ranger("emprises"));
    }

    // Les archives designent un objet d'un autre fichier par l'empreinte de son chemin : la connaitre evite d'ouvrir ce fichier.
    private static Dictionary<ulong, string> Empreintes = [];
    private const ulong Masque = (1UL << 62) - 1;

    private static ulong Empreinte(string chemin) => CityHash.CityHash64(System.Text.Encoding.Unicode.GetBytes(chemin.Replace('.', '/').Replace(':', '/').ToLowerInvariant())) & Masque;

    /// <summary>Charge un objet par son chemin complet, /Game/Dossier/X.X.</summary>
    public UObject? Objet(string chemin)
    {
        var point = chemin.LastIndexOf('.');
        return point < 0 ? null : Fichiers.LoadPackage(Fichiers.FixPath(chemin[..point] + ".uasset")).GetExportOrNull(chemin[(point + 1)..], StringComparison.OrdinalIgnoreCase);
    }

    public IEnumerable<GameFile> Niveaux() => Fichiers.Files.Values
        .Where(f => f.Extension.Equals("umap", StringComparison.OrdinalIgnoreCase))
        .DistinctBy(f => f.PathWithoutExtension, StringComparer.OrdinalIgnoreCase)
        .OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase);

    public IPackage Ouvrir(string chemin) => Fichiers.LoadPackage(chemin + ".umap");

    // Sols et courbes : leur geometrie est dans le fichier du niveau, qu'on garde ouvert le temps d'en sortir tous les morceaux.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<IPackage>> _ouverts = new(StringComparer.OrdinalIgnoreCase);

    public T Composant<T>(string niveau, int numero) where T : UObject
    {
        if (_ouverts.Count > 12) _ouverts.Clear();
        return _ouverts.GetOrAdd(niveau, c => new Lazy<IPackage>(() => Ouvrir(c))).Value.ExportsLazy[numero].Value as T ?? throw new InvalidDataException("composant illisible");
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Emprise?> _emprises = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Volume d'un modele, en cm, autour de son point d'ancrage ; null pour ce qui n'est pas un modele fixe lisible.</summary>
    public Emprise? Emprise(string chemin) => chemin == "" ? null : HLExtracteur.Perso.Est(chemin) ? EmprisePerso(chemin) : _emprises.GetOrAdd(chemin, c =>
    {
        if (_coffreEmprises.Lire(c) is { } garde)
            return garde.Length < 24 ? null : new Emprise(Lu(garde, 0), Lu(garde, 12));
        Emprise? e = null;
        try
        {
            if (Objet(c) is CUE4Parse.UE4.Assets.Exports.StaticMesh.UStaticMesh mesh && Niveau.Boite(mesh) is { } b)
                e = new Emprise((b.Min + b.Max) / 2, (b.Max - b.Min) / 2);
        }
        catch (Exception x) { Serilog.Log.Debug(x, "Emprise illisible : {Chemin}", c); }
        var octets = new byte[e is null ? 0 : 24];
        if (e is not null) Buffer.BlockCopy(new[] { e.Centre.X, e.Centre.Y, e.Centre.Z, e.Demi.X, e.Demi.Y, e.Demi.Z }, 0, octets, 0, 24);
        _coffreEmprises.Ecrire(c, octets);
        return e;
    });

    private Emprise? EmprisePerso(string chemin) { try { return Perso.Emprise(chemin); } catch (Probleme) { return null; } }

    private static CUE4Parse.UE4.Objects.Core.Math.FVector Lu(byte[] o, int i) => new(BitConverter.ToSingle(o, i), BitConverter.ToSingle(o, i + 4), BitConverter.ToSingle(o, i + 8));

    // Les derniers niveaux lus restent en memoire : se deplacer dans une zone ne relit pas tout.
    private readonly Dictionary<string, (Contenu C, long Vu)> _lus = new(StringComparer.OrdinalIgnoreCase);
    private long _tour, _poids;

    public Contenu? Contenu(string chemin)
    {
        lock (_lus)
            if (_lus.TryGetValue(chemin, out var e)) { _lus[chemin] = (e.C, ++_tour); return e.C; }
        Contenu contenu;
        if (CoffreNiveaux.Lire(chemin) is { } garde) contenu = Contenus.Lire(garde, chemin);
        else
        {
            var paquet = Ouvrir(chemin);
            if (Niveau.Monde(paquet)?.PersistentLevel.Load() is not CUE4Parse.UE4.Objects.Engine.ULevel niveau) return null;
            contenu = Niveau.Lire(paquet, niveau, Repertoire.NomCourt(chemin), chemin);
            CoffreNiveaux.Ecrire(chemin, Contenus.Ecrire(contenu));
        }
        Portes.Redresser(contenu); // apres le cache, qui garde ce que disent les fichiers
        lock (_lus)
        {
            if (_lus.TryAdd(chemin, (contenu, ++_tour))) _poids += contenu.Poids;
            // Au plus un million d'objets en memoire : les niveaux les plus anciens s'en vont, ils se relisent en un instant.
            if (_poids > 1_000_000)
                foreach (var (vieux, v) in _lus.OrderBy(l => l.Value.Vu).ToList()) { if (_poids < 700_000) break; _lus.Remove(vieux); _poids -= v.C.Poids; }
        }
        return contenu;
    }

    private readonly Dictionary<string, List<string>> _fiches = [];

    /// <summary>Tous les fichiers d'une nature, d'apres la convention de nom du jeu : SM_ modeles, SK_ modeles animes, MI_ materiaux.</summary>
    /// <summary>Evenements sonores du jeu : Arcane MP les joue par leur nom.</summary>
    public List<string> Sons() => _fiches.TryGetValue("/sons", out var l) ? l : _fiches["/sons"] = Fichiers.Files.Values
        .Where(f => f.Extension.Equals("uasset", StringComparison.OrdinalIgnoreCase) && f.Path.Contains("/WWise/Events/", StringComparison.OrdinalIgnoreCase))
        .Select(f => CheminDuJeu(f.PathWithoutExtension) + "." + f.NameWithoutExtension).Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(c => c[(c.LastIndexOf('.') + 1)..], StringComparer.OrdinalIgnoreCase).ToList();

    public List<string> Fiches(string prefixe)
    {
        if (_fiches.TryGetValue(prefixe, out var l)) return l;
        return _fiches[prefixe] = Fichiers.Files.Values
            .Where(f => f.Extension.Equals("uasset", StringComparison.OrdinalIgnoreCase) && f.NameWithoutExtension.StartsWith(prefixe, StringComparison.OrdinalIgnoreCase)
                && !System.Text.RegularExpressions.Regex.IsMatch(f.NameWithoutExtension, @"_(Skeleton|PhysicsAsset|Physics|PHYS|Anim\w*|anm)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            .Select(f => CheminDuJeu(f.PathWithoutExtension) + "." + f.NameWithoutExtension).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => c[(c.LastIndexOf('.') + 1)..], StringComparer.OrdinalIgnoreCase).ToList();
    }

    public void Dispose()
    {
        CoffreNiveaux.Dispose(); CoffreModeles.Dispose(); CoffreMatieres.Dispose(); _coffreEmprises.Dispose();
        Fichiers.Dispose();
    }

    /// <summary>Phoenix/Content/Dossier/X -> /Game/Dossier/X, la forme employee par le jeu et Arcane MP.</summary>
    public static string CheminDuJeu(string chemin)
    {
        var p = chemin.Trim('/');
        var i = p.IndexOf("/Content/", StringComparison.OrdinalIgnoreCase);
        if (i < 0) return "/" + p;
        var racine = p[..i];
        var reste = p[(i + "/Content/".Length)..];
        if (racine.Equals("Engine", StringComparison.OrdinalIgnoreCase)) return "/Engine/" + reste;
        return racine.Contains("/Plugins/", StringComparison.OrdinalIgnoreCase)
            ? $"/{racine[(racine.LastIndexOf('/') + 1)..]}/{reste}" : "/Game/" + reste;
    }

    /// <summary>Chemin complet d'un asset, /Game/Dossier/SM_X.SM_X.</summary>
    public static string CheminAsset(FPackageIndex index)
    {
        if (index is { IsImport: true, Owner: IoPackage io } && io.ImportMap[-index.Index - 1] is { IsPackageImport: true } i && Empreintes.TryGetValue(i.TypeAndId & Masque, out var connu)) return connu;
        var objet = index.ResolvedObject;
        if (objet is null) return "";
        var paquet = objet.Outer;
        while (paquet?.Outer is { } plusHaut) paquet = plusHaut;
        var nomPaquet = paquet?.Name.Text ?? objet.Package.Name;
        if (!nomPaquet.Contains('/')) nomPaquet = objet.Package.Name;
        return $"{CheminDuJeu(nomPaquet)}.{objet.Name.Text}";
    }
}
