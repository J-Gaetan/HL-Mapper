using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ImGuiNET;

namespace HLExtracteur.Natif;

/// <summary>Modeles faits dans Blender : choisir un .glb, le ranger, le poser comme un objet du jeu, et le faire convertir quand la carte part sur le serveur.</summary>
public sealed unsafe partial class Application
{
    private const int Mes = 5; // rang de « À moi » dans la bibliotheque

    // ---------------------------------------------------------------- choisir un fichier

    [StructLayout(LayoutKind.Sequential)] private struct Ouverture
    {
        public int Taille; public nint Parent, Module; public char* Filtre; public nint FiltreA; public int FiltreN, FiltreI; public char* Fichier; public int FichierN; public nint Titre0; public int TitreN; public nint Depart; public char* Titre;
        public int Drapeaux; public short Ou, Ext; public nint ExtA, Donnee, Crochet, Modele, Reserve; public int Zero, Plus;
    }
    [DllImport("comdlg32", CharSet = CharSet.Unicode)] private static extern int GetOpenFileNameW(Ouverture* o);
    private volatile bool _choixFichier;
    private static readonly string[] Images = [".png", ".jpg", ".jpeg", ".webp", ".bmp", ".tga"];
    private static bool EstImage(string f) => Images.Contains(Path.GetExtension(f).ToLowerInvariant());

    private void ImporterModele() => ChoisirFichier("Importer un modèle ou une image", "Modèles de Blender et images\0*.glb;*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.tga\0\0", "Chemin du fichier .glb, ou de l'image.", f => ImporterFichier(f));
    private void ChoisirFichier(string titre, string filtre, string dit, Action<string> suite)
    {
        if (_atelier is null || _choixFichier) return;
        if (!OperatingSystem.IsWindows()) { Nommer(titre, "", "Importer", f => suite(f.Trim().Trim('"')), dit); return; }
        _choixFichier = true; var parent = Glfw.glfwGetWin32Window(_f);
        // Dans son propre fil : la vue continue de vivre derriere la fenetre de Windows.
        var t = new Thread(() =>
        {
            try
            {
                var nom = new char[4096];
                fixed (char* n = nom, f = filtre, q = titre)
                {
                    var o = new Ouverture { Taille = sizeof(Ouverture), Parent = parent, Filtre = f, FiltreI = 1, Fichier = n, FichierN = nom.Length, Titre = q, Drapeaux = 0x1000 | 0x800 | 0x80000 | 0x8 | 0x4 }; // le fichier doit exister, et le dossier courant ne change pas
                    if (GetOpenFileNameW(&o) != 0) { var choisi = new string(n); _suites.Enqueue(() => Essayer(() => suite(choisi))); }
                }
            }
            catch (Exception e) { Serilog.Log.Error(e, "Choix du fichier"); _suites.Enqueue(() => Mal("La fenêtre de Windows n'a pas pu s'ouvrir. Glisse plutôt ton fichier dans la vue.")); }
            finally { _choixFichier = false; }
        }) { IsBackground = true, Name = "Fichier" };
        t.SetApartmentState(ApartmentState.STA); t.Start();
    }

    private static readonly ConcurrentQueue<string> Laches = new();
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])] private static void Lacher(nint f, int n, byte** l) { for (var i = 0; i < n; i++) if (Marshal.PtrToStringUTF8((nint) l[i]) is { } x) Laches.Enqueue(x); }
    /// <summary>Fichiers glisses sur la fenetre : on les prend l'un apres l'autre, une question a la fois.</summary>
    private void PrendreLaches()
    {
        if (_atelier is null || _dialogue is not null || _importEnCours || !Laches.TryDequeue(out var f)) return;
        if (f.EndsWith(".glb", StringComparison.OrdinalIgnoreCase) || EstImage(f)) Essayer(() => ImporterFichier(f));
        else Mal(f.EndsWith(".blend", StringComparison.OrdinalIgnoreCase) ? "C'est un fichier Blender. Dans Blender : Fichier > Exporter > glTF 2.0 (.glb), puis glisse le .glb ici." : $"{Path.GetFileName(f)} : l'Atelier importe les modèles .glb et les images PNG ou JPG. Dans Blender : Fichier > Exporter > glTF 2.0.");
    }

    // ---------------------------------------------------------------- importer

    private bool _importEnCours;
    /// <summary>apres : ce qu'on fait d'une image, une fois rangee. Sans lui, elle se montre dans « À moi ».</summary>
    private void ImporterFichier(string f, string mode = "", Action<string>? apres = null)
    {
        var image = EstImage(f); if (apres is not null && !image) throw new Probleme("Choisis une image PNG ou JPG."); if (!image && !f.EndsWith(".glb", StringComparison.OrdinalIgnoreCase)) throw new Probleme("L'Atelier importe les fichiers .glb. Dans Blender : Fichier > Exporter > glTF 2.0, format « glTF binaire (.glb) ».");
        if (!File.Exists(f)) throw new Probleme($"Fichier introuvable : {f}"); if (new FileInfo(f).Length > 600_000_000) throw new Probleme("Ce fichier est trop gros : 600 Mo au plus.");
        _importEnCours = true; Dire($"Lecture de {Path.GetFileName(f)}…"); _messageFin += 60;
        Faire(() => _service.Importer(File.ReadAllBytes(f), Path.GetFileNameWithoutExtension(f), f, mode), r =>
        {
            _importEnCours = false; _message = ""; if (r.B("existe")) { Deja(f, r.S("nom"), apres); return; }
            var m = r.O("modele")!; var c = m.S("chemin"); RelireImportes(); if (apres is not null) { apres(m.S("matiere")); Dire($"« {m.S("nom")} » est posée sur l'objet."); return; } Ouvrir(0, Mes); _viserRecherche = false; (_cherche, _apercuChoisi) = ("", c);
            if (r.B("remplace")) { var n = Emplois(c); Dire($"« {m.S("nom")} » est à jour{(n > 0 ? $", {Pluriel(n, image ? "objet" : "exemplaire")} sur cette carte" : "")}."); }
            else if (image) Dire($"« {m.S("nom")} » est dans tes images. Pour en habiller un objet : clique-le, puis Matières > Changer."); else { _atelier!.Presenter(c); Dire($"« {m.S("nom")} » est importé. Clique dans la vue pour le poser, Échap pour plus tard."); _messageFin += 4; }
        }, m => { _importEnCours = false; _message = ""; Mal(m); });
    }
    private void Deja(string f, string nom, Action<string>? apres) => Fenetrer(EstImage(f) ? "Une image porte déjà ce nom" : "Un modèle porte déjà ce nom", () =>
    {
        ImGui.PushTextWrapPos(0); ImGui.TextUnformatted($"Tu as déjà importé « {nom} »."); ImGui.PopTextWrapPos(); PetitTexte(EstImage(f) ? "La remplacer change tous les objets qui la portent, sur toutes tes cartes." : "Le remplacer change tous les exemplaires déjà posés, sur toutes tes cartes."); ImGui.Spacing();
        if (Fort(EstImage(f) ? "La remplacer" : "Le remplacer")) { Fermer(); ImporterFichier(f, "remplacer", apres); } ImGui.SameLine(); if (Bout("Garder les deux")) { Fermer(); ImporterFichier(f, "garder", apres); } ImGui.SameLine(); if (Bout("Annuler")) Fermer();
    });

    // ---------------------------------------------------------------- liste, mise a jour, retrait

    private volatile List<Perso.Fiche> _importes = []; private string _marqueImportes = ""; private double _veilleImportes;
    /// <summary>L'editeur web range ses imports au meme endroit : ce qui change la-bas arrive ici.</summary>
    private void VeillerImportes()
    {
        if (_jeu is null || _atelier is null || Glfw.glfwGetTime() < _veilleImportes) return; _veilleImportes = Glfw.glfwGetTime() + 2; var p = _jeu.Perso;
        Task.Run(() => { try { var m = Marquer(); _suites.Enqueue(() => { if (m == _marqueImportes) return; _marqueImportes = m; RelireImportes(); }); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* on reessaie dans deux secondes */ } });
        string Marquer() { var d = new DirectoryInfo(p.Dossier); return d.Exists ? string.Join('|', d.GetFiles("*.glb").OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => $"{f.Name}{f.LastWriteTimeUtc.Ticks}{f.Length}")) : ""; }
    }
    private void RelireImportes() => Faire(() => _jeu!.Perso.Liste(), l =>
    {
        var avant = _importes.ToDictionary(f => f.Chemin, f => f.Version, StringComparer.OrdinalIgnoreCase); _importes = l; var changes = l.Where(f => avant.TryGetValue(f.Chemin, out var v) && v != f.Version).Select(f => f.Chemin).Concat(avant.Keys.Where(c => l.All(f => !f.Chemin.Equals(c, StringComparison.OrdinalIgnoreCase)))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Un modele retire puis importe de nouveau n'etait pas dans la liste d'avant : ses exemplaires doivent quand meme reapparaitre.
        foreach (var f in l) if (!avant.ContainsKey(f.Chemin)) changes.Add(f.Chemin); if (_sorte == Mes) _chercheFaite = "?"; if (changes.Count == 0) return; _chargeur!.OublierImportes(); _atelier!.Redessiner(changes);
    });
    private Perso.Fiche? Importe(string c) => _importes.FirstOrDefault(f => f.Chemin.Equals(c, StringComparison.OrdinalIgnoreCase));
    /// <summary>Le modele ou l'image a toi d'ou vient une matiere, ou null si elle vient du jeu.</summary>
    private Perso.Fiche? MonImage(string matiere) => Perso.Est(matiere) ? _importes.FirstOrDefault(f => matiere.StartsWith($"{Perso.Racine}{f.Nom}/", StringComparison.OrdinalIgnoreCase)) : null;
    private string NomMatiere(string m) => m == "" ? "aucune" : Perso.Est(m) ? MonImage(m)?.Titre ?? "image retirée" : Regex.Replace(Atelier.NomDe(m), "^MI?_", "").Replace('_', ' ');
    private int Emplois(string c) => _atelier!.Modifs.Count(e => e.Morceaux().Any(x => x.Modele.Equals(c, StringComparison.OrdinalIgnoreCase) || x.Habits.Contains($"{c[..c.LastIndexOf('.')]}/", StringComparison.OrdinalIgnoreCase)));

    /// <summary>Sous l'apercu d'un modele importe : ce qu'on a remarque en le lisant, et de quoi le mettre a jour.</summary>
    private void ActionsImporte(string c)
    {
        if (Importe(c) is not { } f) return; var source = f.Source != "" && File.Exists(f.Source); var neuve = source && File.GetLastWriteTime(f.Source) > f.Date.AddSeconds(2);
        ImGui.BeginDisabled(!source); if (BIcone("retour", neuve ? "Le fichier a changé depuis : reprendre la nouvelle version" : source ? $"Reprendre {f.Source}" : "Le fichier d'origine n'est plus à sa place : importe-le de nouveau", neuve, cote: 28)) Essayer(() => ImporterDe(f)); ImGui.EndDisabled();
        if (BIcone("corbeille", "Retirer de mes modèles", cote: 28))
        {
            var n = Emplois(c);
            Confirmer(f.Image ? "Retirer l'image" : "Retirer le modèle", $"Retirer « {f.Titre} » {(f.Image ? "de tes images" : "de tes modèles")} ?{(n == 0 ? "" : f.Image ? $" {Pluriel(n, "objet")} de cette carte ne la montrer{(n > 1 ? "ont" : "a")} plus." : $" {Pluriel(n, "exemplaire")} de cette carte ne s'afficher{(n > 1 ? "ont" : "a")} plus.")} Le fichier est mis de côté dans sortie\\mes-modeles\\retires.", "Retirer", () => Faire(() => _service.Demander("perso-retirer", new JsonObject { ["chemin"] = c }), _ => { if (_apercuChoisi == c) _apercuChoisi = null; RelireImportes(); }));
        }
    }
    /// <summary>Le fichier a pu etre renomme ici a l'import : on le remet sous le nom du modele, pas sous le sien.</summary>
    private void ImporterDe(Perso.Fiche f)
    {
        _importEnCours = true; Dire($"Lecture de {Path.GetFileName(f.Source)}…"); _messageFin += 60;
        Faire(() => _service.Importer(File.ReadAllBytes(f.Source), (f.Image ? Perso.NommerImage(f.Titre) : Perso.Nommer(f.Titre)) == f.Nom ? f.Titre : f.Nom, f.Source, "remplacer"), _ => { _importEnCours = false; RelireImportes(); Dire($"« {f.Titre} » est à jour."); }, m => { _importEnCours = false; _message = ""; Mal(m); });
    }

    // ---------------------------------------------------------------- conversion par Unreal, avant l'envoi

    private bool _conversionSuivie; private double _conversionA; private JsonObject _conversionEtat = []; private (string Nom, bool Envoyer) _conversionPour;

    private void AConvertir(string nom, JsonObject r)
    {
        var noms = (r["noms"] as JsonArray ?? []).Select(x => x!.GetValue<string>()).ToList(); var modeles = (r["aConvertir"] as JsonArray)!.DeepClone(); var unreal = r.S("unreal"); var la = unreal != ""; var mal = ""; var vise = true; var images = (int) r.D("images"); var plus = noms.Count > 1; var eux = plus ? images == noms.Count ? "Envoyer sans elles" : "Envoyer sans eux" : images > 0 ? "Envoyer sans elle" : "Envoyer sans lui";
        Fenetrer(images == noms.Count ? plus ? "Tes images doivent être converties" : "Ton image doit être convertie" : images > 0 ? "Tes modèles et images doivent être convertis" : plus ? "Tes modèles doivent être convertis" : "Ton modèle doit être converti", () =>
        {
            ImGui.PushTextWrapPos(0); ImGui.TextUnformatted($"Cette carte emploie {(images == noms.Count ? plus ? $"{noms.Count} images à toi" : "une image à toi" : images > 0 ? $"{noms.Count} modèles et images à toi" : plus ? $"{noms.Count} modèles importés" : "un modèle importé")} : {string.Join(", ", noms.Take(6))}{(noms.Count > 6 ? "…" : "")}."); ImGui.TextUnformatted("Le jeu ne lit pas ces fichiers. Unreal Engine 4.27, son moteur, doit les convertir : une seule fois, puis seulement quand l'un d'eux change."); ImGui.PopTextWrapPos(); ImGui.Spacing();
            if (la) PetitTexte($"Unreal trouvé : {unreal}. La première conversion est longue. Tu peux continuer à travailler pendant ce temps.");
            else { PetitTexte("Je ne trouve pas Unreal Engine 4.27 sur ce PC. Il est gratuit : Epic Games Launcher > Unreal Engine > Bibliothèque > +, version 4.27.2. S'il est déjà installé, indique son dossier."); if (vise) { ImGui.SetKeyboardFocusHere(); vise = false; } ImGui.SetNextItemWidth(-1); ImGui.InputTextWithHint("##ue", @"C:\Program Files\Epic Games\UE_4.27", ref unreal, 260); }
            if (mal != "") PetitTexte(mal, Alerte); ImGui.Spacing(); ImGui.BeginDisabled(unreal.Trim() == "");
            if (Fort("Convertir et envoyer")) try { _service.Demander("convertir", new JsonObject { ["nom"] = nom, ["modeles"] = modeles.DeepClone(), ["unreal"] = la ? null : unreal }); (_conversionSuivie, _conversionA, _conversionPour) = (true, 0, (nom, true)); Fermer(); } catch (Probleme e) { mal = e.Message; }
            ImGui.EndDisabled(); ImGui.SameLine(); if (Bout(eux)) { Fermer(); VersArcane(nom, true, null, true); } Info("La carte part tout de suite. " + (images < noms.Count ? "Tes modèles seront invisibles en jeu tant qu'ils ne sont pas convertis. " : "") + (images > 0 ? "Les objets garderont leur matière d'origine tant que tes images ne sont pas converties." : "")); ImGui.SameLine(); if (Bout("Annuler")) Fermer();
        }, 560);
    }

    /// <summary>Suit la conversion en arriere-plan, puis envoie la carte.</summary>
    private void SuivreConversion()
    {
        if (!_conversionSuivie || Glfw.glfwGetTime() < _conversionA) return; _conversionA = Glfw.glfwGetTime() + .5; _conversionEtat = _service.Demander("conversion").O2(); if (_conversionEtat.B("enCours")) return;
        _conversionSuivie = false; var mal = _conversionEtat.S("erreur"); var (nom, _) = _conversionPour;
        if (mal != "") { Fenetrer("Conversion interrompue", () => { ImGui.PushTextWrapPos(0); ImGui.TextUnformatted(mal); ImGui.PopTextWrapPos(); ImGui.Spacing(); if (Fort("Fermer")) Fermer(); ImGui.SameLine(); if (_atelier?.Nom == nom && Bout("Envoyer sans eux")) { Fermer(); VersArcane(nom, true, null, true); } }); return; }
        if (_atelier?.Nom == nom) VersArcane(nom, true, null); else { Dire($"Modèles de « {nom} » convertis. Rouvre cette carte pour l'envoyer."); _messageFin += 6; }
    }
    /// <summary>Petit panneau en bas de la vue pendant qu'Unreal travaille.</summary>
    private void PanneauConversion(float w, float h)
    {
        if (!_conversionSuivie) return; var s = (int) _conversionEtat.D("secondes"); var t = _conversionEtat.S("texte");
        ImGui.SetNextWindowPos(new(w / 2, h - E(44)), ImGuiCond.Always, new(.5f, 1)); ImGui.SetNextWindowSize(new(E(470), 0)); ImGui.Begin("##conversion", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing);
        ImGui.PushTextWrapPos(ImGui.GetContentRegionAvail().X - E(80)); ImGui.TextUnformatted(t == "" ? "Conversion…" : t); ImGui.PopTextWrapPos(); ImGui.SameLine(ImGui.GetContentRegionAvail().X - E(62)); if (Bout("Arrêter")) Faire(() => _service.Demander("conversion-arreter", []), _ => { });
        PetitTexte($"{s / 60} min {s % 60:00} s. La carte partira toute seule ensuite."); ImGui.End();
    }
}
