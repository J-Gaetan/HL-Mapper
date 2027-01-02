using System.Numerics;
using System.Text.Json.Nodes;
using ImGuiNET;

namespace HLExtracteur.Natif;

/// <summary>Le voyant du serveur, en haut a droite : ou en est la carte en jeu, et ce qu'il reste a faire.</summary>
public sealed unsafe partial class Application
{
    private JsonObject? _serveur; private double _serveurA; private bool _serveurEnCours; private string _serveurDe = "?"; private const string TitreServeur = "Ta carte en jeu";
    private void VeillerServeur()
    {
        if (_atelier is not { } a || _serveurEnCours) return; var nom = a.Nom ?? ""; var ouverte = _dialogue?.Titre == TitreServeur; if (ImGui.GetTime() < _serveurA && nom == _serveurDe) return;
        _serveurEnCours = true; _serveurDe = nom;
        Faire(() => _service.Demander("serveur", null, ("nom", nom), ("frais", ouverte ? "1" : "0")).O2(), r => { _serveurEnCours = false; _serveur = r; _serveurA = ImGui.GetTime() + (ouverte ? 2 : 4); }, m => { _serveurEnCours = false; Serilog.Log.Debug("Voyant : {Message}", m); _serveurA = ImGui.GetTime() + 15; });
    }
    private uint TeinteServeur => _serveur.S("etat") switch { "ajour" => 0xff6cc07a, "agir" => VifU, _ => 0xff8f8880 };
    /// <summary>Rend la place qu'il prend, depuis le bord droit.</summary>
    private float DessinerVoyant(float w)
    {
        VeillerServeur(); if (_serveur is not { } s) return E(16); var mot = s.S("texte"); var (l, h) = (ImGui.CalcTextSize(mot).X + E(34), E(22)); var x = w - l - E(8);
        ImGui.SetCursorPos(new(x, E(4))); var p = ImGui.GetCursorScreenPos(); var clic = ImGui.InvisibleButton("voyant", new(l, h)); var d = ImGui.GetWindowDrawList(); var agir = s.S("etat") == "agir";
        if (agir || ImGui.IsItemHovered()) d.AddRectFilled(p, p + new Vector2(l, h), ImGui.IsItemHovered() ? 0xff423b34 : 0xff2b3640, E(11)); d.AddRect(p, p + new Vector2(l, h), agir ? VifU : Trait, E(11));
        d.AddCircleFilled(p + new Vector2(E(13), h / 2), E(4.5f), TeinteServeur); d.AddText(p + new Vector2(E(24), (h - ImGui.GetTextLineHeight()) / 2), agir ? VifU : Encre, mot); Info("Où en est ta carte sur ton serveur. Clique pour voir quoi faire."); if (clic || Voulu("Voyant")) OuvrirServeur(); return l + E(22);
    }
    private void OuvrirServeur()
    {
        _serveurA = 0;
        Fenetrer(TitreServeur, () =>
        {
            if (_serveur is not { } s) { PetitTexte("Un instant…"); return; } var cle = s.S("cle");
            var p = ImGui.GetCursorScreenPos(); ImGui.GetWindowDrawList().AddCircleFilled(p + new Vector2(E(7), ImGui.GetTextLineHeight() / 2 + 1), E(5.5f), TeinteServeur); ImGui.SetCursorPosX(ImGui.GetCursorPosX() + E(20)); Titre3(s.S("texte")); ImGui.Spacing();
            var etapes = s.L("etapes").ToList(); if (etapes.Count == 0) PetitTexte(cle switch { "ajour" => "Rien à faire : ce que tu as envoyé est en jeu.", "attente" => "Le serveur recharge la carte, c'est l'affaire de quelques secondes.", "vide" => "Ta carte est vide pour le moment.", _ => "" });
            for (var i = 0; i < etapes.Count; i++)
            {
                var (texte, commande) = (etapes[i].S("texte"), etapes[i].S("commande")); ImGui.PushID(i); ImGui.PushTextWrapPos(0); ImGui.TextUnformatted((etapes.Count > 1 ? $"{i + 1}.  " : "") + texte); ImGui.PopTextWrapPos();
                if (commande != "") { ImGui.PushStyleColor(ImGuiCol.FrameBg, new Vector4(.07f, .08f, .09f, 1)); var c = commande; var mot = "Copier"; ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(mot).X - E(34)); ImGui.InputText("##c", ref c, 80, ImGuiInputTextFlags.ReadOnly); ImGui.PopStyleColor(); ImGui.SameLine(); if (Bout(mot)) Copier(commande); }
                ImGui.Spacing(); ImGui.PopID();
            }
            foreach (var t in s["infos"] as JsonArray ?? []) PetitTexte(t?.ToString() ?? ""); ImGui.Spacing();
            if (cle is "changements" or "jamais") { if (Fort("Envoyer")) { Fermer(); Essayer(Envoyer); } ImGui.SameLine(); } else if (cle is "aucun" or "relais" or "injoignable") { if (Fort("Ouvrir les Réglages")) OuvrirReglages(); ImGui.SameLine(); }
            if (Bout("Fermer")) Fermer();
        }, 460);
    }
}
