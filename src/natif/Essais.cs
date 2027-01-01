using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using ImGuiNET;

namespace HLExtracteur.Natif;

/// <summary>Rejoue une suite de gestes ecrite dans un fichier, image par image : sert a verifier l'application sans personne devant.</summary>
public sealed unsafe partial class Application
{
    private Queue<string[]>? _script; private Vector2 _sourisScript; private bool _majScript; private int _patience, _calme;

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
            case "onglet": _ongletVoulu = string.Join(' ', c.Skip(1)); _patience = 2; break;
            case "choisir": _atelier!.Choisir([string.Join(' ', c.Skip(1))]); _patience = 1; break;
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
            case "fin": Glfw.glfwSetWindowShouldClose(_f, 1); break;
            default: throw new Probleme($"Essai inconnu : {c[0]}");
        }
        _script.Dequeue();
        JsonNode? Ecran(Vector3 v) => Projeter(_moteur.VueProjection(_lacet, _tangage, (int) io.DisplaySize.X, (int) io.DisplaySize.Y), v, io.DisplaySize) is { } s ? new JsonArray(s.X, s.Y) : null;
    }
}
