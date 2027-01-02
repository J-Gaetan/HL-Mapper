using System.Numerics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ImGuiNET;

namespace HLExtracteur.Natif;

/// <summary>Cartes, reglages, envoi au serveur, aller-retour avec Blender.</summary>
public sealed unsafe partial class Application
{
    private static string TitreDe(string nom) => nom == Atelier.Brouillon ? "Brouillon" : nom;
    private static string S(int n) => n > 1 ? "s" : "";

    // ---------------------------------------------------------------- cartes

    private void Enregistrer() { var a = _atelier!; if (a.Nom is null or Atelier.Brouillon) { OuvrirProjets(); return; } a.Garder(_oeil); Dire($"« {a.Nom} » enregistré."); }
    private void Recommencer() { var a = _atelier!; a.Nouvelle(); _p.Projet = ""; Dire("Nouvelle carte. La précédente reste dans Fichier, Ouvrir."); }
    private void OuvrirCarte(string nom) { var a = _atelier!; a.Ouvrir(nom); _p.Projet = nom; if (a.Carte is { } c && c != _chargeur!.Carte && _cartes.Contains(c)) _chargeur.Carte = c; if (a.Modifs.Count > 0) AllerAMaCarte(a); else if (a.Lieu is { } p) Aller(p.X, p.Z, null, false); }
    private void OuvrirProjets()
    {
        var a = _atelier!; if (a.AGarder) a.Garder(_oeil); var l = _projets.Liste(); var sansNom = a.Nom is null or Atelier.Brouillon; var nom = sansNom ? "" : a.Nom!; var mal = ""; var vise = true;
        Fenetrer("Projets", () =>
        {
            if (l.Count == 0) PetitTexte("Aucun projet pour le moment."); else { ImGui.BeginChild("##l", new(0, MathF.Min(E(300), l.Count * E(33) + E(4)))); foreach (var (n, date) in l) if (Ligne(n, TitreDe(n), n == a.Nom ? "ouvert" : date.ToString("yyyy-MM-dd HH:mm"), n == a.Nom) && n != a.Nom) { Fermer(); OuvrirCarte(n); } ImGui.EndChild(); }
            ImGui.Spacing(); Etiquette(sansNom ? "Donner un nom à cette carte" : "Enregistrer sous un autre nom"); if (sansNom && vise) { ImGui.SetKeyboardFocusHere(); vise = false; } ImGui.SetNextItemWidth(-1); var entree = ImGui.InputTextWithHint("##nom", "ma-map", ref nom, 40, ImGuiInputTextFlags.EnterReturnsTrue); if (mal != "") PetitTexte(mal, Alerte); else if (sansNom) PetitTexte("Sans nom, ta carte est gardée dans le brouillon. Donne-lui un nom pour en faire plusieurs."); ImGui.Spacing();
            if (Fort("Enregistrer") || entree) try { if (nom != a.Nom) { a.Renommer(nom); _p.Projet = nom; } a.Garder(_oeil); Fermer(); Dire($"« {nom} » enregistré."); } catch (Probleme e) { mal = e.Message; }
            ImGui.SameLine(); ImGui.BeginDisabled(a.Nom is null); if (Bout("Versions précédentes")) VersionsPrecedentes(); ImGui.EndDisabled(); ImGui.SameLine(); if (Bout("Nouvelle carte")) { Fermer(); Recommencer(); } ImGui.SameLine(); if (Bout("Fermer")) Fermer();
        });
    }
    private void VersionsPrecedentes()
    {
        var a = _atelier!; if (a.AGarder) a.Garder(_oeil); var nom = a.Nom!; var l = _service.Demander("versions", null, ("nom", nom))!.AsArray().Select(v => v!.AsObject()).ToList();
        Fenetrer($"Versions de {TitreDe(nom)}", () =>
        {
            PetitTexte(l.Count > 0 ? "Une version toutes les cinq minutes de travail. Clique pour y revenir : la carte actuelle est gardée aussi." : "Pas encore de version précédente : la première arrive après cinq minutes de travail."); ImGui.BeginChild("##v", new(0, MathF.Min(E(420), l.Count * E(33) + E(4))));
            foreach (var v in l) { var n = (int) v.D("n"); if (Ligne(v.S("version"), v.S("date"), n < 0 ? "illisible" : Pluriel(n, "changement")) && n >= 0) { Fermer(); _service.Demander("revenir", new JsonObject { ["nom"] = nom, ["version"] = v.S("version") }); a.Ouvrir(nom); Dire($"Version du {v.S("date")} rouverte. Celle d'avant est gardée dans la liste."); } } ImGui.EndChild(); if (Bout("Fermer")) Fermer();
        }, 440);
    }

    // ---------------------------------------------------------------- reglages

    private JsonObject Etat() => _service.Demander("etat").O2();
    private void OuvrirReglages()
    {
        var e = Etat(); var d = e.O("distant"); var loin = d is not null; var (murs, a, b) = (!e.B("garderMurs"), e.S("ressources"), e.S("compte")); var (hote, port, qui, ou) = (d.S("adresse"), (int) d.D("port", 22), d.S("utilisateur"), d.S("dossier")); var dit = "La connexion passe par le client SSH de Windows, avec une clé. L'Atelier ne te demande jamais ton mot de passe."; var cle = false; var occupe = false; var mal = ""; var unreal = e.S("unreal");
        JsonObject Distant() => new() { ["adresse"] = hote, ["port"] = port, ["utilisateur"] = qui, ["dossier"] = ou };
        Fenetrer("Réglages", () =>
        {
            Etiquette("Mon serveur Arcane MP est"); if (Rond("sur ce PC", !loin)) loin = false; ImGui.SameLine(); if (Rond("sur une autre machine, en SFTP / SSH", loin)) loin = true; ImGui.Spacing();
            if (!loin) { Etiquette("Dossier de ton serveur (celui de server.json), ou son dossier resources"); ImGui.SetNextItemWidth(-1); ImGui.InputTextWithHint("##a", @"C:\ArcaneMP\resources", ref a, 260); }
            else
            {
                var l = ImGui.GetContentRegionAvail().X; Etiquette("Adresse ou IP"); ImGui.SameLine(ImGui.GetCursorPosX() + l * .68f + E(8)); Etiquette("Port SSH"); ImGui.SetNextItemWidth(l * .68f); ImGui.InputTextWithHint("##h", "51.75.10.20", ref hote, 120); ImGui.SameLine(0, E(8)); ImGui.SetNextItemWidth(l * .28f); ImGui.InputInt("##p", ref port, 0);
                Etiquette("Utilisateur"); ImGui.SetNextItemWidth(-1); ImGui.InputTextWithHint("##u", "root", ref qui, 60); Etiquette("Dossier resources sur le serveur"); ImGui.SetNextItemWidth(-1); ImGui.InputTextWithHint("##o", "/home/arcane/server/resources", ref ou, 200); ImGui.Spacing(); ImGui.BeginDisabled(occupe);
                if (Bout("Tester la connexion")) { occupe = true; dit = "Connexion…"; var q = Distant(); Faire(() => _service.Demander("distant", q).O2(), r => { occupe = false; cle = r.B("cle"); if (r.S("dossier") is { Length: > 0 } x) ou = x; dit = cle ? "Ton serveur ne connaît pas encore l'Atelier. Clique sur « Installer la clé » : une fenêtre s'ouvre, tu y tapes ton mot de passe une seule fois." : r.S("message"); }, m => (occupe, dit) = (false, m)); }
                if (cle) { ImGui.SameLine(); if (Bout("Installer la clé")) { var q = Distant(); q["installer"] = true; Faire(() => _service.Demander("distant", q).O2(), r => dit = r.B("fenetre") ? "Tape ton mot de passe dans la fenêtre qui vient de s’ouvrir, puis clique de nouveau sur « Tester la connexion »." : "Ajoute cette ligne à ~/.ssh/authorized_keys sur ton serveur : " + r.S("publique"), m => dit = m); } } ImGui.EndDisabled(); PetitTexte(dit);
            }
            Etiquette("Ton accountId (pour les commandes en jeu)"); ImGui.SetNextItemWidth(-1); ImGui.InputText("##b", ref b, 120); Coche2("Retirer aussi les murs invisibles sous ce que je déplace ou masque", ref murs); Info("Le jeu pose des murs invisibles autour de certains meubles. Sans ça, ils bloqueraient encore les joueurs."); Etiquette("Dossier d'Unreal Engine 4.27, pour tes modèles importés"); Info("Lui seul sait mettre un .glb au format du jeu. Inutile si tu ne poses que des objets du jeu."); ImGui.SetNextItemWidth(-1); ImGui.InputTextWithHint("##ue", "Pas trouvé sur ce PC. Facultatif.", ref unreal, 260); PetitTexte($"Jeu : {e.S("jeu")}"); if (mal != "") PetitTexte(mal, Alerte); ImGui.Spacing();
            if (Fort("Enregistrer")) try { _service.Demander("reglages", new JsonObject { ["ressources"] = a, ["compte"] = b, ["garderMurs"] = !murs, ["unreal"] = unreal, ["distant"] = loin ? Distant() : null }); Fermer(); Dire("Réglages enregistrés."); } catch (Probleme x) { mal = x.Message; } ImGui.SameLine(); if (Bout("Fermer")) Fermer();
        }, 580);
    }

    // ---------------------------------------------------------------- envoi au serveur

    private bool _envoiEnCours;
    /// <summary>Un seul bouton : exporte avec les derniers reglages, et le serveur recharge la carte tout seul.</summary>
    private void Envoyer()
    {
        var a = _atelier!; var e = Etat();
        if (e.S("ressources") == "" && e.O("distant") is null) { Fenetrer("Où est ton serveur ?", () => { ImGui.PushTextWrapPos(0); ImGui.TextUnformatted("Indique dans les Réglages où se trouve ton serveur Arcane MP : un dossier de ce PC, ou une autre machine en SFTP. Ensuite, ce bouton y enverra ta carte en un clic, et le serveur la rechargera tout seul."); ImGui.PopTextWrapPos(); ImGui.Spacing(); if (Fort("Ouvrir les Réglages")) OuvrirReglages(); ImGui.SameLine(); if (Bout("Plus tard")) Fermer(); }); return; }
        if (a.RienAEnvoyer && _serveur.S("cle") != "changements") throw new Probleme("Rien à envoyer : ta carte est vide."); // vidée après un envoi, elle part quand meme : le serveur enleve tout if (a.Nom is null or Atelier.Brouillon) { Exporter("projet"); return; } // il lui faut un nom
        VersArcane(a.Nom, true, null);
    }
    private void VersArcane(string nom, bool discret, Action<string>? echec, bool sansModeles = false)
    {
        var a = _atelier!; if (a.Nom != nom) { a.Renommer(nom); _p.Projet = nom; } a.Garder(_oeil); var e = Etat(); var distant = e.O("distant"); var (demande, scenes, portes) = a.PourArcane(nom); if (sansModeles) demande["sansModeles"] = true; _envoiEnCours = true; if (distant is not null) Dire($"Envoi vers {distant.S("adresse")}…"); else Dire("Envoi…"); _messageFin += 60;
        Faire(() => _service.Demander("exporter", demande).O2(), r =>
        {
            _envoiEnCours = false; _message = ""; if (r["aConvertir"] is JsonArray) { AConvertir(nom, r); return; } var paquets = r.B("paquets"); var invisibles = (int) r.D("invisibles"); var (places, vivants, masques, murs) = ((int) r.D("places"), (int) r.D("vivants"), (int) r.D("masques"), (int) r.D("murs")); var (sur, nouveau, programmes, loin) = (r.B("surServeur"), r.B("nouveau"), r.B("programmes"), r.B("distant")); var envoi = r["envoi"]?.ToJsonString() ?? "";
            if (e.B("relais")) { Dire("Carte déposée dans ton dossier. Ce dossier n’est pas celui d’un serveur : à toi de la faire suivre."); _messageFin += 5; if (discret) return; } else if (discret && sur && !programmes && !paquets && invisibles == 0) { Suivre(nom, envoi, murs, null); return; }
            var l = new List<string>(); if (places > 0) l.Add($"{Pluriel(places, "objet")} placé{S(places)}"); if (vivants > 0) l.Add($"{Pluriel(vivants, "élément")} vivant{S(vivants)}"); if (masques > 0) l.Add($"{Pluriel(masques, "objet")} du jeu masqué{S(masques)}{(murs > 0 ? $", dont {Pluriel(murs, "mur")} invisible{S(murs)}" : "")}"); if (scenes.Count > 0) l.Add(Pluriel(scenes.Count, "scène")); if (portes > 0) l.Add(Pluriel(portes, "porte")); var suivi = new string[1]; if (sur && !e.B("relais")) Suivre(nom, envoi, murs, suivi);
            Fenetrer(sur ? "Carte envoyée" : "Carte exportée", () =>
            {
                ImGui.PushTextWrapPos(0); ImGui.TextUnformatted(l.Count > 0 ? string.Join(", ", l) + "." : "Rien à placer."); if (scenes.Count > 0) PetitTexte("En jeu : " + string.Join(", ", scenes.Select(s => $"/{nom} scene {s}"))); PetitTexte(r.S("dossier"));
                ImGui.TextUnformatted(!sur ? "Copie ce dossier dans resources sur ton serveur, ou indique son emplacement dans Réglages pour que ce soit automatique." : nouveau ? $"Première fois : tape refresh puis ensure {nom} dans la console du serveur, ou relance-le. Ensuite, « Envoyer » suffira." : programmes ? $"L'Atelier a évolué : tape une fois ensure {nom} dans la console du serveur. Ensuite, « Envoyer » suffira." : paquets ? $"Tes modèles sont déposés. Deux étapes, dans cet ordre : tape ensure {nom} dans la console du serveur, puis ferme le jeu et reconnecte-toi. Ton jeu ne télécharge les modèles qu'à la connexion." : "Le serveur la recharge tout seul, sans déconnecter personne."); if (nouveau && paquets) ImGui.TextUnformatted("Tes modèles importés arrivent chez chaque joueur à sa connexion : ceux qui sont déjà là doivent se reconnecter."); ImGui.PopTextWrapPos(); var images = (int) r.D("images"); if (invisibles > images) PetitTexte($"{Pluriel(invisibles - images, "modèle")} importé{S(invisibles - images)} pas encore converti{S(invisibles - images)} : invisible{S(invisibles - images)} en jeu pour le moment.", Alerte); if (images > 0) PetitTexte($"{Pluriel(images, "image")} à toi pas encore convertie{S(images)} : en jeu, les objets gardent leur matière d'origine.", Alerte); if (suivi[0] is { } s2) PetitTexte(s2, Vif); ImGui.Spacing();
                if (!loin && Bout("Ouvrir le dossier")) MontrerDossier(r.S("dossier")); if (!loin) ImGui.SameLine(); if (Fort("Fermer")) Fermer();
            });
        }, m => { _envoiEnCours = false; _message = ""; if (echec is null) Mal(m); else echec(m); });
    }
    private void MontrerDossier(string dossier) => Faire(() => _service.Demander("montrer", new JsonObject { ["dossier"] = dossier }), _ => { });
    /// <summary>Attend que le serveur de jeu dise ce qu'il a fait de la carte.</summary>
    private void Suivre(string nom, string envoi, int murs, string[]? ligne)
    {
        void Dit(string t, bool mal = false) => _suites.Enqueue(() => { if (ligne is not null) ligne[0] = t; else if (mal) Mal(t); else { Dire(t); _messageFin += 4; } }); Dit(ligne is not null ? "En attente du serveur…" : "Carte envoyée, en attente du serveur…");
        Task.Run(() =>
        {
            for (var i = 0; i < (ligne is not null ? 400 : 12); i++)
            {
                Thread.Sleep(1000); if (ligne is not null && _dialogue is null) return; JsonObject r; try { r = _service.Demander("envoi", null, ("nom", nom)).O2(); } catch (Exception e) { Serilog.Log.Debug(e, "Suivi"); return; } if ((r["envoi"]?.ToJsonString() ?? "") != envoi) continue;
                var erreurs = r["erreurs"] as JsonArray ?? []; var (places, masques, scenes) = ((int) r.D("places"), (int) r.D("masques"), (int) r.D("scenes")); var t = $"Le serveur a chargé la carte : {Pluriel(places, "élément")} en place{(masques > 0 ? $", {Pluriel(masques, "objet")} du jeu masqué{S(masques)}{(murs > 0 ? $", dont {Pluriel(murs, "mur")} invisible{S(murs)}" : "")}" : "")}{(scenes > 0 ? $", {Pluriel(scenes, "scène")}" : "")}."; if (r.B("attente")) { Dit($"{t} Tes modèles ne sont pas encore distribués : tape ensure {nom} dans la console du serveur, puis ferme le jeu et reconnecte-toi, dans cet ordre.", true); return; }
                Dit(erreurs.Count > 0 ? $"{t} {Pluriel(erreurs.Count, "élément")} refusé{S(erreurs.Count)} : {string.Join(", ", erreurs.Take(5).Select(x => x?.ToString()))}" : t, erreurs.Count > 0); return;
            }
            if (ligne is null) Dit($"Carte envoyée, mais le serveur n'a pas répondu. S'il tourne, tape ensure {nom} dans sa console.", true);
        });
    }

    // ---------------------------------------------------------------- exporter

    private void Exporter(string? quoi)
    {
        var a = _atelier!; var n = a.Modifs.Count(e => e.Cle is not null || !e.Masque); var affiches = -1; Faire(() => _chargeur!.Affiches().Count, x => affiches = x, _ => affiches = 0); var q = quoi ?? (a.Choix.Count > 0 ? "selection" : n > 0 ? "projet" : "affiche"); var vers = q == "projet" && (quoi == "projet" || a.Choix.Count == 0) ? "arcane" : "scene"; var nom = a.Nom is null or Atelier.Brouillon ? "ma-map" : a.Nom; var (tex, detail, relief, collisions, terrain) = (2, 0, true, false, q == "affiche"); var etape = ""; var occupe = false; var mal = ""; var serveur = Etat() is var e0 && (e0.S("ressources") != "" || e0.O("distant") is not null);
        void R(string t, string v, ref string s, bool off = false) { ImGui.BeginDisabled(off); if (Rond(t, s == v)) s = v; ImGui.EndDisabled(); }
        Fenetrer("Exporter", () =>
        {
            ImGui.BeginDisabled(vers == "arcane"); ImGui.SeparatorText("Quoi"); R($"La sélection ({Pluriel(a.Choix.Count, "objet")})", "selection", ref q, a.Choix.Count == 0); R($"Tout ce qui est affiché ({(affiches < 0 ? "…" : Pluriel(affiches, "objet"))})", "affiche", ref q, affiches <= 0); R($"Mes changements ({Nombre(n)})", "projet", ref q, n == 0 && a.Scenes.Count == 0); ImGui.EndDisabled();
            ImGui.SeparatorText("Vers"); R("Blender : une scène modifiable, chaque objet à sa place (.glb)", "scene", ref vers); R("Blender : un fichier par modèle (.glb)", "separes", ref vers); R(serveur ? "Arcane MP : envoyer sur mon serveur" : "Arcane MP : ressource de serveur avec mes changements", "arcane", ref vers, a.RienAEnvoyer); if (vers == "arcane") q = "projet";
            else
            {
                ImGui.SeparatorText("Contenu pour Blender"); var l = (ImGui.GetContentRegionAvail().X - E(8)) / 2; Etiquette("Textures"); ImGui.SameLine(ImGui.GetCursorPosX() + l + E(8)); Etiquette("Détail"); ImGui.SetNextItemWidth(l); ImGui.Combo("##t", ref tex, "Aucune\0" + "512 px\0" + "1024 px\0" + "2048 px\0Taille d'origine\0"); ImGui.SameLine(0, E(8)); ImGui.SetNextItemWidth(l); ImGui.Combo("##d", ref detail, "Maximum\0Moyen\0Léger\0");
                Coche2("Relief, brillance et métal", ref relief); Coche2("Collisions, dans une collection à part", ref collisions); ImGui.BeginDisabled(vers != "scene"); Coche2("Terrain et chemins affichés, comme repère", ref terrain); ImGui.EndDisabled();
            }
            Etiquette("Nom"); ImGui.SetNextItemWidth(-1); ImGui.InputText("##nom", ref nom, 40); if (occupe) PetitTexte(_service.Avance is { Length: > 0 } x ? x : etape, Vif); if (mal != "") PetitTexte(mal, Alerte); ImGui.Spacing(); ImGui.BeginDisabled(occupe);
            if (Fort("Exporter"))
            {
                mal = ""; if (!Regex.IsMatch(nom, "^[a-z0-9][a-z0-9_-]{0,39}$")) { mal = "Nom : minuscules, chiffres, - et _ seulement."; ImGui.EndDisabled(); return; } occupe = true; etape = "Préparation…"; void Rate(string m) => (occupe, mal) = (false, m);
                try { if (vers == "arcane") VersArcane(nom, false, Rate); else VersBlender(nom, q, vers == "separes", new[] { 0, 512, 1024, 2048, 8192 }[tex], detail, relief, collisions, terrain && vers == "scene", Rate); } catch (Probleme x) { Rate(x.Message); }
            }
            ImGui.SameLine(); if (Bout("Annuler")) Fermer(); ImGui.EndDisabled();
        }, 540);
    }
    private void VersBlender(string nom, string quoi, bool separes, int textures, int detail, bool relief, bool collisions, bool terrain, Action<string> echec)
    {
        var a = _atelier!; var choix = a.Choix.ToList(); var modifs = a.Modifs.Select(e => e.Copie()).ToList(); var (oeil, rayon) = (_oeil, _p.Rayon); var c = _chargeur!;
        Faire(() =>
        {
            var ids = quoi == "selection" ? choix : quoi == "affiche" ? [.. c.Affiches().Select(x => { a.Connaitre(x.Cle, x.Niveau); return x.Cle; }), .. modifs.Where(e => e.Cle is null && !e.Masque).Select(e => e.Id)] : modifs.Select(e => e.Id).ToList();
            var (objets, masques, centre) = a.PourBlender(ids, modifs); var uniques = new JsonArray();
            if (terrain) { var z = _service.Demander("zone", new JsonObject { ["x"] = oeil.X * 100, ["y"] = oeil.Z * 100, ["rayon"] = Math.Min(40000, rayon * 100), ["carte"] = c.Carte }).O2(); var niveaux = z["niveaux"] as JsonArray; foreach (var u in z.L("uniques")) { var n = niveaux?[(int) u.D("n")]; uniques.Add((JsonNode) new JsonObject { ["id"] = u.S("id"), ["nom"] = u.S("nom"), ["niveau"] = (n as JsonObject)?.S("nom") is { Length: > 0 } x ? x : "Terrain", ["t"] = u["t"]?.DeepClone() }); } }
            if (separes) centre = [0, 0, 0]; return _service.Demander("blender", new JsonObject { ["nom"] = nom, ["carte"] = c.Carte, ["origine"] = Champs.A(centre), ["objets"] = objets, ["masques"] = masques, ["uniques"] = uniques, ["options"] = new JsonObject { ["textures"] = textures, ["detail"] = detail, ["relief"] = relief, ["collisions"] = collisions, ["separes"] = separes } }).O2();
        }, r => Fenetrer("Prêt pour Blender", () =>
        {
            ImGui.PushTextWrapPos(0); var n = (int) r.D("n"); ImGui.TextUnformatted(separes ? $"{Pluriel(n, "modèle")} dans un dossier." : $"{Pluriel(n, "objet")}, {r.D("mo").ToString(r.D("mo") < 10 ? "0.0" : "0")} Mo."); PetitTexte(r.S("chemin")); if (r.D("nrates") > 0) PetitTexte($"{Pluriel((int) r.D("nrates"), "élément")} illisible{S((int) r.D("nrates"))} : {string.Join(", ", (r["rates"] as JsonArray ?? []).Select(x => x?.ToString()))}");
            ImGui.TextUnformatted(separes ? "Dans Blender : Fichier > Importer > glTF 2.0." : "Dans Blender, panneau HL Map (touche N) : « Ouvrir une scène de l'Atelier ». Sans l'addon : Fichier > Importer > glTF 2.0."); ImGui.PopTextWrapPos(); ImGui.Spacing(); if (Fort("Ouvrir le dossier")) MontrerDossier(r.S("dossier")); ImGui.SameLine(); if (Bout("Fermer")) Fermer();
        }), echec);
    }

    /// <summary>Applique ce que l'addon Blender a renvoye.</summary>
    private void ReprendreDeBlender()
    {
        var l = _service.Demander("retours")!.AsArray().Select(x => x!.AsObject()).ToList();
        Fenetrer("Reprendre de Blender", () =>
        {
            if (l.Count == 0) { ImGui.PushTextWrapPos(0); ImGui.TextUnformatted("Aucun retour pour le moment. Dans Blender, panneau HL Map (touche N) : « Renvoyer à l'Atelier »."); ImGui.PopTextWrapPos(); }
            foreach (var r in l) if (Ligne(r.S("nom"), r.S("nom"), r.S("date"))) { Fermer(); var nom = r.S("nom"); Faire(() => _service.Demander("retour", null, ("nom", nom)).O2(), x => { var (d, n, s, propres) = _atelier!.ReprendreBlender(x); Dire($"Retour de Blender : {Pluriel(d, "objet")} déplacé{S(d)}, {Pluriel(n, "ajout")}, {Pluriel(s, "suppression")}.{(propres > 0 ? $" {Pluriel(propres, "modèle")} à toi ou retouché{S(propres)} s'exporte{(propres > 1 ? "nt" : "")} depuis Blender." : "")}"); }); }
            ImGui.Spacing(); if (Bout("Fermer")) Fermer();
        }, 440);
    }
}
