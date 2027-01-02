using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HLExtracteur;

/// <summary>Dit ou en est la carte sur le serveur, et ce qu'il reste a faire : envoyer, taper ensure, se reconnecter. Les deux editeurs montrent le meme voyant.</summary>
public sealed class Voyant(Reglages r, Projets projets, Func<string> racine)
{
    /// <summary>etat : ajour (vert), agir (ambre), repos (gris). Chaque etape a faire est une phrase, avec la commande a copier s'il y en a une.</summary>
    public sealed record Etape(string texte, string commande = "");
    public sealed record Vu(string etat, string cle, string texte, List<Etape> etapes, List<string> infos);

    private readonly object _verrou = new();
    private readonly Dictionary<string, (string Marque, string Empreinte, bool Vide)> _empreintes = [];
    private readonly Dictionary<string, (DateTime Quand, JsonObject Etat, string? Erreur)> _loin = [];
    private readonly Dictionary<string, (double Vu, DateTime Depuis)> _battements = [];
    private string Fichier => Path.Combine(r.Sortie, "envois.json");

    /// <summary>Resume du contenu d'une carte, le meme que l'application ou la page l'ait enregistree : ni l'ordre des champs, ni les derniers chiffres, ni la camera ne comptent.</summary>
    private (string Empreinte, bool Vide) Empreinte(string nom)
    {
        var marque = projets.Marque(nom); if (marque == "") return ("", true); if (_empreintes.TryGetValue(nom, out var e) && e.Marque == marque) return (e.Empreinte, e.Vide);
        JsonObject p; try { p = projets.Lire(nom); } catch (Exception x) when (x is Probleme or IOException or JsonException) { return ("", true); }
        var s = new StringBuilder(); Ecrire(s, p["carte"]); Ecrire(s, p["modifs"]); Ecrire(s, p["scenes"]); var vide = (p["modifs"] as JsonArray)?.Count is null or 0 && (p["scenes"] as JsonArray)?.Count is null or 0;
        var h = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s.ToString())))[..16]; _empreintes[nom] = (marque, h, vide); return (h, vide);
    }

    private static void Ecrire(StringBuilder s, JsonNode? n)
    {
        switch (n)
        {
            case JsonObject o: s.Append('{'); foreach (var (k, v) in o.OrderBy(x => x.Key, StringComparer.Ordinal)) if (!Rien(v)) { s.Append(k).Append(':'); Ecrire(s, v); s.Append(','); } s.Append('}'); break;
            case JsonArray a: s.Append('['); foreach (var v in a) { Ecrire(s, v); s.Append(','); } s.Append(']'); break;
            case JsonValue v when v.GetValueKind() == JsonValueKind.Number: var d = Math.Round(v.GetValue<double>(), 4); s.Append((d == 0 ? 0 : d).ToString("R", System.Globalization.CultureInfo.InvariantCulture)); break;
            case null: break;
            default: s.Append(n.ToJsonString()); break;
        }
    }
    private static bool Rien(JsonNode? v) => v is null || v.GetValueKind() == JsonValueKind.False || v is JsonArray { Count: 0 } or JsonObject { Count: 0 } || v.GetValueKind() == JsonValueKind.String && v.GetValue<string>() == "";

    private JsonObject Envois() { try { return File.Exists(Fichier) ? JsonNode.Parse(File.ReadAllText(Fichier))!.AsObject() : []; } catch (Exception e) when (e is IOException or JsonException or InvalidOperationException) { return []; } }
    /// <summary>La carte vient d'arriver sur le serveur.</summary>
    public void Noter(string nom, string envoi, bool nouveau, int invisibles)
    {
        lock (_verrou)
        {
            var l = Envois(); l[nom] = new JsonObject { ["envoi"] = envoi, ["empreinte"] = Empreinte(nom).Empreinte, ["quand"] = DateTime.UtcNow.ToString("O"), ["nouveau"] = nouveau || (l[nom] as JsonObject)?["nouveau"]?.GetValue<bool>() == true && Lire(nom).Count == 0, ["invisibles"] = invisibles };
            try { Projets.Ecrire(Fichier, l); } catch (IOException e) { Serilog.Log.Warning(e, "Note d'envoi"); } _loin.Remove(nom);
        }
    }

    private JsonObject Lire(string nom) { try { var f = Path.Combine(racine(), nom, "etat.json"); return File.Exists(f) ? JsonNode.Parse(File.ReadAllText(f))!.AsObject() : []; } catch (Exception e) when (e is IOException or JsonException or InvalidOperationException or UnauthorizedAccessException) { return []; } }
    /// <summary>Le compte rendu du serveur. Loin, on ne le redemande qu'une fois par minute, plus souvent juste apres un envoi.</summary>
    public JsonObject CompteRendu(string nom, TimeSpan age)
    {
        if (!r.Distant.Actif) return Lire(nom);
        lock (_loin)
        {
            if (_loin.TryGetValue(nom, out var x) && DateTime.UtcNow - x.Quand < age) return x.Erreur is null ? x.Etat : throw new Probleme(x.Erreur);
            try { var d = Path.Combine(racine(), nom); Directory.CreateDirectory(d); r.Distant.CompteRendu(nom, d); var e = Lire(nom); _loin[nom] = (DateTime.UtcNow, e, null); return e; }
            catch (Probleme e) { _loin[nom] = (DateTime.UtcNow, [], e.Message); throw; }
        }
    }

    /// <summary>Le script ecrit l'heure toutes les quinze secondes : sans nouvelles, le serveur est arrete.</summary>
    private bool Muet(string nom, JsonObject e)
    {
        if (e["arret"]?.GetValue<bool>() == true) return true; if (e["vu"]?.GetValue<double>() is not { } vu) return false; // script d'avant : il ne dit rien
        if (!r.Distant.Actif) return DateTime.UtcNow - File.GetLastWriteTimeUtc(Path.Combine(racine(), nom, "etat.json")) > TimeSpan.FromSeconds(50);
        if (!_battements.TryGetValue(nom, out var b) || b.Vu != vu) { _battements[nom] = (vu, DateTime.UtcNow); return Math.Abs((DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeMilliseconds((long) vu)).TotalMinutes) > 20; } // les deux horloges peuvent differer
        return DateTime.UtcNow - b.Depuis > TimeSpan.FromSeconds(50);
    }

    public static string Version(string code) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(code)))[..10].ToLowerInvariant();
    private static string SurDisque(string cible) { try { var f = Path.Combine(cible, "server", "main.js"); return File.Exists(f) && Regex.Match(File.ReadAllText(f), "const VERSION = \"(\\w+)\"") is { Success: true } m ? m.Groups[1].Value : ""; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; } }
    private static string PaquetsDe(string cible) { try { var f = Path.Combine(cible, "modeles.json"); return File.Exists(f) ? string.Join("|", JsonNode.Parse(File.ReadAllText(f))!["paquets"]!.AsArray().Select(x => x!.GetValue<string>())) : ""; } catch (Exception e) when (e is IOException or JsonException or InvalidOperationException or NullReferenceException) { return ""; } }
    private static string N(double n, string mot) => $"{n:0} {mot}{(n > 1 ? "s" : "")}";

    /// <param name="attendue">Marque des programmes que cet Atelier enverrait.</param>
    public Vu Dire(string? nom, string attendue, bool frais)
    {
        Vu V(string etat, string cle, string texte, params Etape[] etapes) => new(etat, cle, texte, [.. etapes], []);
        if (!r.Distant.Actif && r.Ressources == "") return V("repos", "aucun", "Pas de serveur", new Etape("Indique dans les Réglages où se trouve ton serveur Arcane MP."));
        if (!r.Distant.Actif && !File.Exists(Path.Combine(r.Ressources, "..", "server.json"))) return V("repos", "relais", "Dossier local", new Etape("Le dossier des Réglages n'est pas celui d'un serveur : « Envoyer » y dépose la carte, à toi de la faire suivre."));
        if (nom is null or "") return V("repos", "vide", "Rien à envoyer");
        nom = Projets.Nom(nom);
        var cible = Path.Combine(racine(), nom); var note = Envois()[nom] as JsonObject; var deja = note is not null || File.Exists(Path.Combine(cible, "map.json"));
        string empreinte; bool vide; lock (_verrou) (empreinte, vide) = Empreinte(nom);
        if (vide && !deja) return V("repos", "vide", "Rien à envoyer");
        if (!deja) return V("agir", "jamais", "Jamais envoyée", new Etape(nom == "brouillon" ? "Clique sur « Envoyer », puis donne un nom à ta carte." : "Clique sur « Envoyer » : la carte part sur ton serveur."));
        JsonObject e; /* hors du verrou : un serveur loin peut mettre du temps a repondre */ var quand = note?["quand"]?.GetValue<string>() is { } q && DateTime.TryParse(q, null, System.Globalization.DateTimeStyles.RoundtripKind, out var d) ? d : DateTime.MinValue; var depuis = DateTime.UtcNow - quand;
        try { e = CompteRendu(nom, TimeSpan.FromSeconds(frais || depuis < TimeSpan.FromMinutes(3) ? 6 : 60)); } catch (Probleme x) { return V("repos", "injoignable", "Serveur injoignable", new Etape(x.Message)); }
        lock (_verrou)
        {
            var etapes = new List<Etape>(); var (cle, texte) = ("", ""); void Ajouter(string c, string t, params Etape[] l) { if (cle == "") (cle, texte) = (c, t); etapes.AddRange(l); }
            var disque = SurDisque(cible); var muet = Muet(nom, e); var paquets = PaquetsDe(cible); var modeles = paquets != "" && paquets != (e["servis"]?.GetValue<string>() ?? "");
            if (note is null || disque != attendue) Ajouter("changements", "À renvoyer", new Etape(vide ? "Ta carte est vide maintenant, mais ce que tu avais envoyé est encore en jeu. Clique sur « Envoyer » pour l'enlever." : "L'Atelier a évolué depuis ton dernier envoi : clique sur « Envoyer »."));
            else if (empreinte != (note["empreinte"]?.GetValue<string>() ?? "")) Ajouter("changements", "Changements à envoyer", new Etape(vide ? "Ta carte est vide maintenant, mais ce que tu avais envoyé est encore en jeu. Clique sur « Envoyer » pour l'enlever." : "Clique sur « Envoyer » : ta carte a changé depuis le dernier envoi."));
            if (cle == "")
            {
                var change = disque != (e["version"]?.GetValue<string>() ?? "") || modeles; var recu = e["envoi"]?.GetValue<string>() == note!["envoi"]?.GetValue<string>();
                if (muet || change || !recu && depuis > TimeSpan.FromSeconds(r.Distant.Actif ? 25 : 10))
                {
                    List<Etape> l = [new(muet ? "Démarre ton serveur. S'il tourne déjà, tape dans sa console :" : "Tape dans la console de ton serveur :", $"ensure {nom}")];
                    if (note["nouveau"]?.GetValue<bool>() == true && e.Count == 0) l = [new("Première fois. Tape dans la console de ton serveur, ou relance-le :", "refresh"), new("Puis :", $"ensure {nom}")];
                    if (modeles) l.Add(new("Ensuite seulement, ferme ton jeu et reconnecte-toi : il ne télécharge tes modèles qu'à la connexion."));
                    Ajouter(muet ? "arret" : "ensure", muet ? "Serveur arrêté" : $"Tape ensure {nom}", [.. l]);
                }
                else if (!recu) return V("repos", "attente", "Envoi en cours…");
                else if ((e["avant"] as JsonArray)?.Count is > 0 and var n) Ajouter("reconnecter", "Reconnecte-toi au jeu", new Etape($"Ferme ton jeu et reconnecte-toi : il ne télécharge tes modèles qu'à la connexion.{(n > 1 ? $" {n} joueurs sont dans ce cas." : "")}"));
            }
            var infos = new List<string>();
            if (e["total"] is not null) infos.Add($"Sur le serveur : {N(Nombre(e, "places"), "élément")} en place{(Nombre(e, "masques") > 0 ? $", {N(Nombre(e, "masques"), "objet")} du jeu masqué{(Nombre(e, "masques") > 1 ? "s" : "")}" : "")}{(Nombre(e, "scenes") > 0 ? $", {N(Nombre(e, "scenes"), "scène")}" : "")}.");
            if (e["erreurs"] is JsonArray { Count: > 0 } mal) infos.Add($"Refusé par le serveur : {string.Join(", ", mal.Take(5).Select(x => x?.ToString()))}.");
            if (note is not null && Nombre(note, "invisibles") is > 0 and var inv) infos.Add($"{N(inv, "modèle")} importé{(inv > 1 ? "s" : "")} pas encore converti{(inv > 1 ? "s" : "")} : invisible{(inv > 1 ? "s" : "")} en jeu.");
            if (quand != DateTime.MinValue) infos.Add($"Dernier envoi : {quand.ToLocalTime():dd/MM à HH:mm}.");
            return cle == "" ? new("ajour", "ajour", "Serveur à jour", [], infos) : new(cle == "arret" ? "repos" : "agir", cle, texte, etapes, infos);
        }
    }
    private static double Nombre(JsonObject o, string k) => o[k] is JsonValue v && v.GetValueKind() == JsonValueKind.Number ? v.GetValue<double>() : 0;
}
