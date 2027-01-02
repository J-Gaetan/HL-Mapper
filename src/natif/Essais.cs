using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using ImGuiNET;

namespace HLExtracteur.Natif;

/// <summary>Rejoue une suite de gestes ecrite dans un fichier, image par image : sert a verifier l'application sans personne devant.</summary>
public sealed unsafe partial class Application
{
    private Queue<string[]>? _script; private Vector2 _sourisScript; private bool _majScript; private int _patience, _calme, _essais; private string[]? _attendu;

    private void Jouer(int l, int h, double t)
    {
        if (_script is null || _atelier is null) return;
        if (_script.Count == 0) { Glfw.glfwSetWindowShouldClose(_f, 1); return; }
        if (_patience > 0) { _patience--; return; }
        var io = ImGui.GetIO(); var c = _script.Peek();
        float F(int i) => float.Parse(c[i], CultureInfo.InvariantCulture);
        switch (c[0])
        {
            case "attendre":
                _calme = _chargeur is { Attente: 0, CarresTotal: > 0 } d && d.CarresFaits == d.CarresTotal && d.LotsPoses == d.LotsVoulus && !_moteur.ARanger && _vol is null && _arrivee is null ? _calme + 1 : 0;
                if (_calme < 6 && t < 400) return;
                _calme = 0; break;
            case "clic": if (_attendu != c) { _attendu = c; _clic = string.Join(' ', c.Skip(1)); _essais = 0; return; } if (_clic is null) { _attendu = null; _patience = 2; break; } if (++_essais < 60) return; throw new Probleme($"Bouton introuvable : {_clic}");
            case "images": _patience = (int) F(1); break;
            case "souris": _sourisScript = new(F(1), F(2)); _patience = 1; break;
            case "poignee": if (_poignees.Ou((int) F(1), F(2)) is { } q) _sourisScript = q; _patience = 1; break;
            case "de": _sourisScript += new Vector2(F(1), F(2)); _patience = 1; break;
            case "bas": io.AddMouseButtonEvent(0, true); _patience = 1; break;
            case "haut": io.AddMouseButtonEvent(0, false); _patience = 1; break;
            case "maj": _majScript = c[1] == "1"; io.AddKeyEvent(ImGuiKey.ModShift, _majScript); _patience = 1; break;
            case "touche": Touche(c[1].Length == 1 ? c[1][0] : int.Parse(c[1]), c[1].Length == 1 ? c[1][0] : ' ', c.Contains("ctrl"), c.Contains("maj")); _patience = 1; break;
            case "molette": Molette(F(1)); break;
            case "texte": foreach (var x in string.Join(' ', c.Skip(1))) io.AddInputCharacter(x); _patience = 2; break;
            case "outil": _poignees.Outil = Enum.Parse<Outil>(c[1]); break;
            case "local": _poignees.Local = c[1] == "1"; break;
            case "aimant": _poignees.Aimant = c[1] == "1"; break;
            case "portee": _portee = Array.FindIndex(Portees, p => p.Cle == c[1]); break;
            case "onglet": Ouvrir(int.Parse(c[1]), c.Length > 2 ? int.Parse(c[2]) : -1); _viserRecherche = false; _patience = 2; break;
            case "chercher": _cherche = string.Join(' ', c.Skip(1)); _patience = 3; break;
            case "menu": _dialogue = null; Essayer(() => { switch (c[1]) { case "reglages": OuvrirReglages(); break; case "exporter": Exporter(null); break; case "projets": OuvrirProjets(); break; case "aide": Raccourcis(); break; case "fichiers": OuvrirFichiers(c.Length > 2 ? c[2] : null); break; case "declencheur": Declencheur(_atelier!, _atelier!.Courant!.Scene); break; } }); _patience = 3; break;
            case "note": File.AppendAllText(Path.Combine(Path.GetTempPath(), "notes.txt"), $"{string.Join(' ', c.Skip(1))} : fenetre « {_dialogue?.Titre} », message « {_message} », nom {_atelier!.Nom}, {_atelier.Modifs.Count} changements, {_atelier.Choix.Count} choisis, {_atelier.Scenes.Count} scenes, oeil {_oeil.X:0.0} {_oeil.Y:0.0} {_oeil.Z:0.0}, {_chargeur!.Carte} {_isole}\n"); break;
            case "faire": Essayer(() => { switch (c[1]) { case "envoyer": Envoyer(); break; case "importer": ImporterFichier(string.Join(' ', c.Skip(2))); break; case "lacher": Laches.Enqueue(string.Join(' ', c.Skip(2))); break; case "voyant": OuvrirServeur(); break; case "exemple": FaireExemple(); break; case "kit": EnregistrerKit(); break; case "remplacer": DebuterRemplacement(); break; case "par": RemplacerPar(c[2]); break; case "poserkit": PoserKit(c[2]); break; case "dessus": VueDeDessus(); break; case "pied": Marcher(!_aPied); break; case "isoler": Isoler(c[2]); break; case "tout": ToutAfficher(); break; case "carte": AllerSurCarte(c[2]); break;
                case "reprendre": ReprendreDeBlender(); break; case "nouvelle": Recommencer(); break; case "versions": VersionsPrecedentes(); break; case "ou": OuTrouver(c[2]); break; case "allera": AllerA(); break; case "sol": AuSol(_atelier!); break; case "tous": _atelier!.Choisir([.. _atelier.Modifs.Select(e => e.Id)]); break; case "dupliquer": _atelier!.Dupliquer(Vector3.UnitX); break; case "supprimer": Supprimer(_atelier!); break; case "annuler": _atelier!.Annuler(); break; case "refaire": _atelier!.Refaire(); break; case "ligne": _ligneVoulue = true; break;
                case "heure": (_heureVoulue, _heure) = (true, F(2)); break; case "vif": Faire(() => Catalogue.Listes[c[2]].SelectMany(g => g.L).First(r => r.Id == c[3] || r.Nom == string.Join(' ', c.Skip(3))), r => CreerVif(c[2], r)); break; default: throw new Probleme($"Geste inconnu : {c[1]}"); } }); _patience = 3; break;
            case "choisir": _atelier!.Choisir(string.Join(' ', c.Skip(1)).Split(',', StringSplitOptions.RemoveEmptyEntries)); _patience = 1; break;
            case "presenter": _atelier!.Presenter(c[1]); _patience = 1; break;
            case "ouvrir": _atelier!.Ouvrir(c[1]); break;
            case "garder": _atelier!.Garder(_oeil); break;
            case "vue": (_oeil, _lacet, _tangage, _vol) = (new(F(1), F(2), F(3)), F(4), F(5), null); _patience = 1; break;
            case "lieu": { var nom = string.Join(' ', c.Skip(1)); if (_endroits.FirstOrDefault(e => e.Nom.Equals(nom, StringComparison.OrdinalIgnoreCase)) is not { } e) return; (_oeil, _lacet, _tangage) = _chargeur!.Arriver(e.X, e.Y, e.Chemin, e.Dedans); _patience = 1; break; }
            case "photo": Enregistrer(c[1], l, h); break;
            case "etat":
                File.WriteAllText(c[1], new JsonObject
                {
                    ["choix"] = new JsonArray([.. _atelier!.Choix.Select(x => (JsonNode) x)]), ["modifs"] = new JsonArray([.. _atelier.Modifs.Select(e => (JsonNode) e.Ecrire())]), ["nom"] = _atelier.Nom,
                    ["fiches"] = new JsonArray([.. _atelier.Choix.Take(20).Select(_atelier.Fiche).Select(e => (JsonNode?) e?.Ecrire())]), ["pivot"] = Pivot(_atelier) is { } p ? Ecran(p.Ou) : null, ["lecture"] = _poignees.Lecture, ["message"] = _message,
                    ["vue"] = new JsonArray(_oeil.X, _oeil.Y, _oeil.Z, _lacet, _tangage), ["poses"] = _moteur.ObjetsPoses,
                }.ToJsonString());
                break;
            case "arcane": File.WriteAllText(c[1], _atelier!.PourArcane("essai").Demande.ToJsonString()); break;
            case "scene": { var s = _atelier!.Scenes.FirstOrDefault(x => x.Nom == string.Join(' ', c.Skip(2))); _atelier.MontrerScene(s, s?.Etats[int.Parse(c[1])], 0); break; }
            case "temps": _atelier!.AllerAu(F(1)); break;
            case "pret": { var l0 = c[1] == "entree" ? Apparitions.Entrees : c[1] == "sortie" ? Apparitions.Sorties : Apparitions.Animations; _atelier!.AppliquerPret(c[1], l0.First(x => x.Id == c[2]), F(3), c[4], c[5] == "1"); _atelier.ArretTotal(); break; }
            case "deplacer": _atelier!.Appliquer(Geste.De(default) with { Deplace = new(F(1), F(2), F(3)) }); break;
            case "scenes": Essayer(() => { switch (c[1]) { case "point": _atelier!.AjouterPoint(); break; case "retirer": _atelier!.RetirerDeLaLigne(_atelier.Mobiles()); break; case "supprimer": _atelier!.Supprimer(); break; case "annuler": _atelier!.Annuler(); break; case "refaire": _atelier!.Refaire(); break; case "jouer": _atelier!.JouerDepuisIci(); break; case "durer": _atelier!.Durer(F(2)); break; case "effet": _atelier!.AjouterEffet(c[2] == "son", c[3], c[4]); break; case "libre": _atelier!.Auto = c[2] == "1"; break; } }); break;
            case "mode": if (c[1] == "marche") _atelier!.AnimerTous(); break;
            case "fin": Glfw.glfwSetWindowShouldClose(_f, 1); break;
            default: throw new Probleme($"Essai inconnu : {c[0]}");
        }
        _script.Dequeue();
        JsonNode? Ecran(Vector3 v) => Projeter(Cadrage(), v) is { } s ? new JsonArray(s.X, s.Y) : null;
    }
}
