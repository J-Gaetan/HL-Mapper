using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CUE4Parse.UE4.Objects.Core.Math;

namespace HLExtracteur;

/// <summary>
/// Les modeles que tu as faits toi-meme, importes en .glb et gardes dans sortie\mes-modeles. Ils se designent comme ceux du jeu, sous un dossier a eux : /Perso/SM_Maison.SM_Maison.
/// Leurs matieres et leurs images sont rangees dessous, avec la version du fichier : /Perso/SM_Maison/1a2b3c4d/M0.M0. Un fichier change donc de noms en changeant de contenu, et rien d'ancien ne reste affiche.
/// </summary>
public sealed partial class Perso(string sortie)
{
    public const string Racine = "/Perso/";
    public string Dossier { get; } = Path.Combine(sortie, "mes-modeles");
    public static bool Est(string chemin) => chemin.StartsWith(Racine, StringComparison.OrdinalIgnoreCase);

    public sealed class Fiche
    {
        public required string Nom, Fichier, Version, Empreinte;
        public required Glb Glb;
        public string Source = "", Titre = "";
        public DateTime Date;
        /// <summary>Ce qu'on retire aux positions pour que le modele se tienne par son pied. Nul si son auteur l'avait bien place.</summary>
        public float[]? Pied;
        /// <summary>Une image a toi, posee sur un panneau : elle sert surtout de matiere pour les autres objets.</summary>
        public bool Image; public int Largeur, Hauteur;
        /// <summary>Combien de fois l'image se repete, quand elle habille un objet. En jeu, chaque repetition est une matiere a part.</summary>
        public float Fois = 1;
        public Forme Forme = new();
        public string Chemin => $"{Racine}{Nom}.{Nom}";
        public string Sous(string quoi) => $"{Racine}{Nom}/{Version}/{quoi}.{quoi}";
        /// <summary>Ce qu'il faut demander pour retrouver cette fiche, sa repetition comprise.</summary>
        public string Demande => Fois == 1 ? Chemin : Habiller(Sous("M1"), Fois);
    }

    private readonly ConcurrentDictionary<string, (long Date, long Taille, long Notes, Fiche F)> _lus = new(StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"^/Perso/([A-Za-z0-9_]+)(?:/([0-9a-f]{8})/(?:([MTNS])(\d+)(?:x(\d+))?|\w+))?\.", RegexOptions.IgnoreCase)] private static partial Regex Forme_();
    private static (string Nom, char Genre, int Numero) Decouper(string chemin) => Forme_().Match(chemin) is { Success: true } m ? (m.Groups[1].Value, m.Groups[3].Success ? char.ToUpperInvariant(m.Groups[3].Value[0]) : ' ', m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : 0) : throw new Probleme($"Modèle importé introuvable : {chemin}");

    public Fiche Lire(string chemin) => Ouvrir(Decouper(chemin).Nom);

    // ---------------------------------------------------------------- tes images, comme matieres

    private static float FoisDe(string chemin) => Forme_().Match(chemin) is { Success: true } m && m.Groups[5].Success && int.TryParse(m.Groups[5].Value, out var n) ? Math.Clamp(n, 1, 100_000) / 100f : 1;
    /// <summary>La meme matiere, son image repetee : M1x250 la montre deux fois et demie.</summary>
    public static string Habiller(string matiere, float fois)
    {
        var n = (int) MathF.Round(Math.Clamp(fois, .01f, 1000) * 100); var quoi = "M" + Math.Max(1, Decouper(matiere).Numero) + (n == 100 ? "" : "x" + n);
        return matiere[..(matiere.LastIndexOf('/') + 1)] + quoi + "." + quoi;
    }
    /// <summary>Les memes habits, avec la version actuelle de tes images : une carte enregistree avant qu'une image change montre la nouvelle.</summary>
    public string Actualiser(string habits) => !habits.Contains(Racine, StringComparison.OrdinalIgnoreCase) ? habits : Versions().Replace(habits, m => { try { return $"{Racine}{m.Groups[1].Value}/{Ouvrir(m.Groups[1].Value).Version}/"; } catch (Probleme) { return m.Value; } });
    [GeneratedRegex("/Perso/([A-Za-z0-9_]+)/[0-9a-f]{8}/", RegexOptions.IgnoreCase)] private static partial Regex Versions();
    /// <summary>Le modele, ou la matiere avec sa repetition, tel qu'il faut le convertir pour le jeu.</summary>
    public Fiche Voulue(string chemin)
    {
        var (nom, genre, _) = Decouper(chemin); var f = Ouvrir(nom); var fois = genre == 'M' ? FoisDe(chemin) : 1;
        return fois == 1 ? f : new Fiche { Nom = f.Nom, Fichier = f.Fichier, Version = f.Version, Empreinte = f.Empreinte, Glb = f.Glb, Source = f.Source, Titre = f.Titre, Date = f.Date, Pied = f.Pied, Forme = f.Forme, Image = f.Image, Largeur = f.Largeur, Hauteur = f.Hauteur, Fois = fois };
    }
    /// <summary>Rang, dans le modele, du premier morceau qui porte cette matiere : il donne son nom en jeu.</summary>
    public static int Rang(Fiche f, string chemin) { var n = Decouper(chemin).Numero; return Math.Max(0, f.Forme.Sections.FindIndex(s => Decouper(s.Matiere).Numero == n)); }

    private Fiche Ouvrir(string nom)
    {
        var (f, notes) = (new FileInfo(Path.Combine(Dossier, nom + ".glb")), new FileInfo(Path.Combine(Dossier, nom + ".json")));
        if (!f.Exists) throw new Probleme($"« {Joli(nom)} » n'est plus dans tes modèles importés. Importe-le de nouveau, sous le même nom.");
        var (date, taille, autre) = (f.LastWriteTimeUtc.Ticks, f.Length, notes.Exists ? notes.LastWriteTimeUtc.Ticks : 0);
        if (_lus.TryGetValue(nom, out var x) && x.Date == date && x.Taille == taille && x.Notes == autre) return x.F;
        lock (_lus)
        {
            if (_lus.TryGetValue(nom, out x) && x.Date == date && x.Taille == taille && x.Notes == autre) return x.F;
            byte[] octets; try { octets = Octets(f.FullName); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return x.F ?? throw new Probleme($"« {Joli(nom)} » est occupé par un autre programme. Réessaie dans un instant."); } // on garde l'ancien en attendant
            JsonObject n; try { n = notes.Exists ? JsonNode.Parse(File.ReadAllText(notes.FullName))!.AsObject() : []; } catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException) { n = []; }
            var fiche = Preparer(Path.GetFileNameWithoutExtension(f.Name), f.FullName, octets, new Glb(octets), n["pied"] is JsonArray { Count: 3 } p ? [.. p.Select(v => v!.GetValue<float>())] : null);
            fiche.Source = n["source"]?.GetValue<string>() ?? ""; fiche.Titre = n["titre"]?.GetValue<string>() is { Length: > 0 } titre ? titre : Joli(fiche.Nom); fiche.Date = f.LastWriteTime; if (n["image"] is JsonArray { Count: 2 } t) (fiche.Image, fiche.Largeur, fiche.Hauteur) = (true, t[0]!.GetValue<int>(), t[1]!.GetValue<int>());
            _lus[nom] = (date, taille, autre, fiche);
            return fiche;
        }
    }

    /// <summary>Un fichier qu'on vient de remplacer reste parfois tenu un instant, par un antivirus ou par l'editeur web.</summary>
    private static byte[] Octets(string f)
    {
        for (var essai = 0; ; essai++) try { using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); var o = new byte[s.Length]; s.ReadExactly(o); return o; } catch (IOException) when (essai < 8) { Thread.Sleep(40); }
    }

    private static Fiche Preparer(string nom, string fichier, byte[] octets, Glb g, float[]? pied)
    {
        // Le meme modele, tenu autrement, n'est plus le meme pour le jeu.
        var empreinte = Convert.ToHexString(SHA1.HashData([.. SHA1.HashData(octets), .. Encoding.UTF8.GetBytes(pied is null ? "2" : "2|" + string.Join('|', pied.Select(v => v.ToString("0.###", CultureInfo.InvariantCulture))))])).ToLowerInvariant();
        var f = new Fiche { Nom = nom, Fichier = fichier, Glb = g, Version = empreinte[..8], Empreinte = empreinte, Pied = pied };
        var s = g.Forme; var pos = s.Positions; if (pied is not null) { pos = [.. pos]; for (var i = 0; i < pos.Length; i++) pos[i] -= pied[i % 3]; }
        f.Forme = new Forme { Positions = pos, Normales = s.Normales, Tangentes = s.Tangentes, Uv = s.Uv, Indices = s.Indices, Sections = [.. s.Sections.Select(x => x with { Matiere = f.Sous("M" + Math.Max(0, int.Parse(x.Matiere, CultureInfo.InvariantCulture) + 1)) })] };
        return f;
    }

    /// <summary>La meme adresse, avec la version du fichier : pour les listes de ce qui est deja charge.</summary>
    public string Verser(string chemin) { try { var f = Lire(chemin); return f.Sous(f.Nom); } catch (Probleme) { return chemin; } }

    public List<Fiche> Liste()
    {
        var d = new DirectoryInfo(Dossier); if (!d.Exists) return []; var l = new List<Fiche>();
        foreach (var f in d.GetFiles("*.glb").OrderByDescending(f => f.LastWriteTime)) if (Regex.IsMatch(f.Name, @"^[A-Za-z0-9_]+\.glb$")) try { l.Add(Ouvrir(f.Name[..^4])); } catch (Exception e) when (e is Probleme or IOException) { Serilog.Log.Warning("Modele importe illisible, {Nom} : {Cause}", f.Name, e.Message); }
        return l;
    }

    /// <summary>Son nom d'origine, avec ses accents.</summary>
    public string Titre(string chemin) { try { return Lire(chemin).Titre; } catch (Probleme) { return Joli(Decouper(chemin).Nom); } }

    // ---------------------------------------------------------------- ce que l'Atelier affiche

    public Emprise? Emprise(string chemin)
    {
        if (Lire(chemin).Forme.Boite() is not { } b) return null;
        return new Emprise(new FVector((b[0][0] + b[1][0]) * 50, (b[0][2] + b[1][2]) * 50, (b[0][1] + b[1][1]) * 50), new FVector((b[1][0] - b[0][0]) * 50, (b[1][2] - b[0][2]) * 50, (b[1][1] - b[0][1]) * 50));
    }

    public Matiere Matiere(string chemin)
    {
        var (nom, genre, n) = Decouper(chemin); var f = Ouvrir(nom); var g = f.Glb;
        if (genre != 'M' || n < 1 || n > g.Matieres.Count) return new Matiere(chemin, "", "", "", "MRO", "", "", [.6f, .6f, .6f], "opaque", .333f, false);
        var m = g.Matieres[n - 1]; var couleur = m.Couleur >= 0 ? f.Sous("T" + m.Couleur) : ""; var blanche = m.Teinte[0] == 1 && m.Teinte[1] == 1 && m.Teinte[2] == 1;
        // Une lueur sans couleur, comme une vitre eclairee, se montre de sa propre couleur.
        var (teinte, image) = (m.Teinte[..3], couleur); if (m.Lueur >= 0 && image == "" && teinte.Max() < .1f) (image, teinte, blanche) = (f.Sous("T" + m.Lueur), [1, 1, 1], true); else if (image == "" && m.Eclat.Max() > teinte.Max()) teinte = [.. m.Eclat.Select(v => MathF.Min(1, v))];
        return new Matiere(chemin, image, m.Normale >= 0 ? f.Sous("N" + m.Normale) : "", m.Surface >= 0 ? f.Sous("S" + m.Surface) : "", "MRO", m.Fond == "opaque" ? "" : image, "a", blanche && image != "" ? null : teinte, m.Fond, m.Seuil, m.DeuxFaces, Echelle: FoisDe(chemin), Force: m.Fond == "transparent" ? m.Teinte[3] : 1);
    }

    /// <summary>L'image d'un modele importe. N : un relief, range comme ceux du jeu, le vert a l'envers. S : metal, rugosite, ombre, dans l'ordre du jeu.</summary>
    public (byte[] Octets, char Genre) Image(string chemin)
    {
        var (nom, genre, n) = Decouper(chemin); var g = Ouvrir(nom).Glb;
        return genre is 'T' or 'N' or 'S' && n < g.Images.Count ? (g.Images[n], genre) : throw new Probleme($"Texture introuvable : {chemin}");
    }

    // ---------------------------------------------------------------- importer, retirer

    public static string Joli(string nom) => Regex.Replace(nom, "^SM_(Img_)?", "").Replace('_', ' ');

    private const string Accents = "àâäáãåçéèêëîïíìñôöóòõûüùúÿ", Lettres = "aaaaaaceeeeiiiinooooouuuuy";
    /// <summary>Un nom que le jeu accepte : lettres sans accent, chiffres et _.</summary>
    public static string Nommer(string libre)
    {
        var s = new StringBuilder(); foreach (var c in libre.Trim().Replace("œ", "oe").Replace("æ", "ae")) { var i = Accents.IndexOf(char.ToLowerInvariant(c)); s.Append(i >= 0 ? char.IsUpper(c) ? char.ToUpperInvariant(Lettres[i]) : Lettres[i] : char.IsAsciiLetterOrDigit(c) ? c : '_'); }
        var n = Regex.Replace(Regex.Replace(s.ToString(), "^(SM|sm)_", ""), "_+", "_").Trim('_'); if (n.Length > 40) n = n[..40].TrimEnd('_'); if (n == "") n = "Modele"; return "SM_" + char.ToUpperInvariant(n[0]) + n[1..];
    }

    public static string NommerImage(string libre) => Nommer("Img " + Regex.Replace(libre, "^SM_Img_", "", RegexOptions.IgnoreCase));

    /// <summary>Ajoute un fichier aux modeles importes, .glb ou image. mode : "" demande s'il y en a deja un du meme nom, "remplacer" ou "garder" les deux.</summary>
    public (Fiche? F, bool Existe, bool Remplace) Importer(byte[] octets, string nomVoulu, string source, string mode)
    {
        int[]? image = null; if (!octets.AsSpan().StartsWith("glTF"u8)) { (octets, var l, var h) = Panneau.Faire(octets); image = [l, h]; }
        string Nommer(string n) => image is null ? Perso.Nommer(n) : NommerImage(n);
        var g = new Glb(octets); var nom = Nommer(nomVoulu); var deja = File.Exists(Path.Combine(Dossier, nom + ".glb"));
        if (deja && mode is not ("remplacer" or "garder"))
        {
            if (new FileInfo(Path.Combine(Dossier, nom + ".glb")).Length == octets.Length && File.ReadAllBytes(Path.Combine(Dossier, nom + ".glb")).AsSpan().SequenceEqual(octets)) return (Ouvrir(nom), false, false); // le meme fichier
            return (null, true, false);
        }
        if (deja && mode == "garder") { var k = 2; while (File.Exists(Path.Combine(Dossier, $"{nom}_{k}.glb"))) k++; nom = $"{nom}_{k}"; nomVoulu = $"{nomVoulu.Trim()} {k}"; deja = false; }
        // Un modele exporte loin du centre de Blender serait impossible a poser : on le tient alors par son pied.
        float[]? pied = null; var b = g.Forme.Boite()!; var d = new[] { b[1][0] - b[0][0], b[1][1] - b[0][1], b[1][2] - b[0][2] }; var large = MathF.Max(.5f, MathF.Max(d[0], MathF.Max(d[1], d[2])) * .5f);
        if (Enumerable.Range(0, 3).Any(i => b[0][i] > large || b[1][i] < -large)) pied = [(b[0][0] + b[1][0]) / 2, b[0][1], (b[0][2] + b[1][2]) / 2];
        var titre = Regex.Replace(nomVoulu.Trim(), "^SM_", "", RegexOptions.IgnoreCase).Replace('_', ' ').Trim(); if (titre.Length > 60) titre = titre[..60]; if (Nommer(titre) != nom) titre = Joli(nom); // « Maison hantée » se lit mieux que son nom en jeu
        Directory.CreateDirectory(Dossier); var f = Path.Combine(Dossier, nom + ".glb"); File.WriteAllBytes(f + ".tmp", octets); Projets.Ecrire(Path.ChangeExtension(f, ".json"), new JsonObject { ["titre"] = titre, ["source"] = source, ["image"] = image is null ? null : new JsonArray(image[0], image[1]), ["pied"] = pied is null ? null : new JsonArray([.. pied.Select(v => (JsonNode) v)]) }); File.Move(f + ".tmp", f, true);
        return (Ouvrir(nom), false, deja);
    }

    /// <summary>Le met de cote, sans le detruire : une carte peut encore s'en servir.</summary>
    public void Retirer(string chemin)
    {
        var f = Lire(chemin); var d = Directory.CreateDirectory(Path.Combine(Dossier, "retires")).FullName; var quand = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        foreach (var e in new[] { ".glb", ".json" }) { var x = Path.ChangeExtension(f.Fichier, e); if (File.Exists(x)) File.Move(x, Path.Combine(d, $"{f.Nom} {quand}{e}"), true); } _lus.TryRemove(f.Nom, out _);
    }

    /// <summary>Notes pour l'utilisateur : ce que le lecteur a remarque, et la taille si elle est etrange.</summary>
    public static List<string> Notes(Fiche f)
    {
        if (f.Image) return [$"Image de {f.Largeur} × {f.Hauteur}. Elle se pose comme une affiche. Pour en habiller un objet : clique-le, puis Matières > Changer."];
        var l = f.Glb.Notes.ToList(); if (f.Pied is not null) l.Add("Il était loin du centre de Blender : l'Atelier le tient par son pied, au milieu.");
        if (f.Forme.Boite() is { } b) { var m = Enumerable.Range(0, 3).Max(i => b[1][i] - b[0][i]); if (m < .03f) l.Add($"Il ne mesure que {m * 100:0.#} cm. Vérifie son échelle dans Blender : Ctrl+A, Échelle."); else if (m > 800) l.Add($"Il mesure {m:0} m. Vérifie son échelle dans Blender : Ctrl+A, Échelle."); }
        if (f.Forme.Indices.Length / 3 > 300_000) l.Add($"Il est lourd : {f.Forme.Indices.Length / 3:N0} triangles. Un modèle du jeu en a rarement plus de 50 000.".Replace(',', ' '));
        return l;
    }
}
