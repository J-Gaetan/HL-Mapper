using System.Numerics;
using System.Text.Json.Nodes;
using ImGuiNET;

namespace HLExtracteur.Natif;

/// <summary>Une scene toute faite, posee devant soi : on la lit, puis on la retouche. Plus parlant qu'une notice. La page a la meme (front/exemple.js).</summary>
public sealed unsafe partial class Application
{
    private const string Auberge = "/Game/Environment/Hogsmeade/Common/Meshes/"; private const float TableHaute = .76f;
    private static readonly (string Nom, string Modele, float Cote, float Haut, float Tour)[] Meubles =
    [
        ("Table", Auberge + "Tables/SM_HM_3Broom_Table_A.SM_HM_3Broom_Table_A", 0, 0, 0), ("Chaise de gauche", Auberge + "Chairs/SM_HM_3Broom_Chair_C.SM_HM_3Broom_Chair_C", -1.05f, 0, 0),
        ("Chaise de droite", Auberge + "Chairs/SM_HM_3Broom_Chair_C.SM_HM_3Broom_Chair_C", 1.05f, 0, 180), ("Chaudron", Auberge + "Cauldrons/SM_HM_Cauldron_Cauldron_E.SM_HM_Cauldron_Cauldron_E", 0, TableHaute, 0),
    ];

    private void FaireExemple()
    {
        var a = _atelier!; a.ArretTotal(); a.Visee = null; if (a.Courant is not null) a.MontrerScene(null, null); _ligneVoulue = true;
        var nom = "Exemple"; for (var n = 2; a.Scenes.Any(s => s.Nom.Equals(nom, StringComparison.CurrentCultureIgnoreCase)); n++) nom = $"Exemple {n}";
        // Devant soi, sur le sol, face a la camera : aucun mur ne peut etre entre les deux.
        var (devant, droite) = (Vector3.Normalize(new Vector3(-MathF.Sin(_lacet), 0, -MathF.Cos(_lacet))), new Vector3(MathF.Cos(_lacet), 0, -MathF.Sin(_lacet))); if (_moteur.ARanger) _moteur.RangerMaintenant();
        float Sol(Vector3 p, float secours) => _moteur.Sonder(p) is { } d ? p.Y - d : secours; var milieu = _oeil + devant * 4.6f; milieu.Y = Sol(milieu, _oeil.Y - 1.7f);
        var tour = -_lacet * 180 / MathF.PI; var ids = a.Ajouter([.. Meubles.Select(m =>
        {
            var p = milieu + droite * m.Cote; if (m.Cote != 0) p.Y = Sol(p + new Vector3(0, 1, 0), milieu.Y) is var y && MathF.Abs(y - milieu.Y) < .6f ? y : milieu.Y; p.Y += m.Haut; var q = Angles.Vers(0, tour + m.Tour, 0);
            return new Element { Modele = m.Modele, Classe = "Ajout", Nom = m.Nom, T = [p.X * 100.0, p.Z * 100.0, p.Y * 100.0, q[0], q[1], q[2], q[3], 1, 1, 1], Collision = true, Couche = nom };
        })]).ToList();
        a.NouvelleScene(nom); a.Durer(12);
        void Geste3(double t, string sorte, string id, params int[] qui) { a.AllerAu(t); a.Choisir([.. qui.Select(i => ids[i])]); a.AppliquerPret(sorte, (sorte == "entree" ? Apparitions.Entrees : sorte == "sortie" ? Apparitions.Sorties : Apparitions.Animations).First(x => x.Id == id), qui.Length > 1 ? .7 : 0, "rang", true); a.ArretTotal(); }
        Geste3(.5, "entree", "ciel", 0); Geste3(2.5, "entree", "transplaner", 1, 2); Geste3(4.2, "entree", "grandir", 3); Geste3(5.6, "anim", "flotter", 3); Geste3(10.2, "sortie", "envoler", 3);
        a.ReglerScene(s => s.Declencheur = new JsonObject { ["type"] = "touche", ["retour"] = 0, ["x"] = Math.Round(milieu.X * 100), ["y"] = Math.Round(milieu.Z * 100), ["z"] = Math.Round(milieu.Y * 100), ["rayon"] = 300, ["texte"] = "Jouer la scène d'exemple" });
        a.Choisir([]); a.Visee = null; a.AllerAu(0); Voler(milieu - devant * 4.6f + new Vector3(0, 2.1f, 0), _lacet, -.47f); // au-dessus du bandeau
        Fenetrer("Ta scène d'exemple", () =>
        {
            void P(string t) { ImGui.PushTextWrapPos(0); ImGui.TextUnformatted(t); ImGui.PopTextWrapPos(); ImGui.Spacing(); }
            P("Elle est posée devant toi : une table tombe du ciel, deux chaises apparaissent, un chaudron pousse, flotte, puis s'envole. Pour la faire tienne :");
            P("1.  « Lire », ou la barre d'espace, la joue."); P("2.  Dans le bandeau du bas, chaque ligne est un objet et chaque losange un moment. Glisse un losange pour changer quand ça arrive.");
            P("3.  Pour un nouveau mouvement : mets le curseur à l'instant voulu, puis déplace l'objet dans la vue. Un losange s'ajoute."); P("4.  Pour un objet à toi : pose-le, garde-le sélectionné, puis « Faire apparaître »."); P("5.  Envoie ta carte. En jeu, approche-toi et appuie sur F. Encore F : tout repart à l'envers.");
            PetitTexte("« Supprimer la scène » enlève tout, meubles compris."); ImGui.Spacing(); if (Fort("Lire la scène")) { Fermer(); a.LireLigne(0, 12); } ImGui.SameLine(); if (Bout("Fermer")) Fermer();
        }, 500);
    }
}
