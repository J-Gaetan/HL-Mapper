using System.Numerics;
using System.Text.Json.Nodes;
using ImGuiNET;

namespace HLExtracteur.Natif;

/// <summary>Explorateur des fichiers du jeu : dossiers, recherche, apercu, proprietes, export.</summary>
public sealed unsafe partial class Application
{
    private sealed record FichierVu(string Nom, string Chemin, string Ext, long Taille);
    private bool _fichiersOuverts, _fichiersNeufs; private string _dossier = "/Game", _dossierLu = "?", _qFichier = "", _qLu = ""; private double _qA; private List<string> _sousDossiers = []; private List<FichierVu> _fichiers = []; private int _totalFichiers; private FichierVu? _fichier; private JsonObject? _contenu; private string _fichierMal = ""; private uint _texFichier; private (int L, int H) _tailleTex; private string _json = "";
    private static string Poids(long n) => n <= 0 ? "" : n < 1024 ? $"{n} o" : n < 1 << 20 ? $"{n / 1024.0:0} Ko" : $"{n / 1048576.0:0.0} Mo";

    private void OuvrirFichiers(string? modele)
    {
        if (modele is not null && Perso.Est(modele)) throw new Probleme("C'est un modèle à toi : il n'est pas dans les fichiers du jeu, mais dans sortie\\mes-modeles."); (_fichiersOuverts, _fichiersNeufs) = (true, true); if (modele is null) return;
        var c = modele.Split('.')[0]; (_dossier, _dossierLu, _qFichier, _qLu) = (c[..c.LastIndexOf('/')], "?", "", ""); LireFichier(new FichierVu(Atelier.NomDe(modele), c, "uasset", 0));
    }
    private void LireDossier(JsonObject r) { _sousDossiers = [.. (r["dossiers"] as JsonArray ?? []).Select(x => x!.GetValue<string>())]; _fichiers = [.. r.L("fichiers").Select(f => new FichierVu(f.S("nom"), f.S("chemin"), f.S("ext"), (long) f.D("taille")))]; _totalFichiers = (int) r.D("total"); }
    private void LireFichier(FichierVu f)
    {
        (_fichier, _contenu, _fichierMal, _json) = (f, null, "", ""); if (_texFichier != 0) { Gl.JeterTexture(_texFichier); _texFichier = 0; }
        Faire(() => _service.Demander("fichier", null, ("c", f.Chemin), ("ext", f.Ext)).O2(), r =>
        {
            if (_fichier != f) return; _contenu = r; _json = r.S("json").Replace("\r", ""); if (r.S("type") != "texture") return;
            Faire(() => { using var i = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(_service.Textures.Webp($"{f.Chemin}.{f.Nom}", 1024)); var o = new byte[i.Width * i.Height * 4]; i.CopyPixelDataTo(o); return (o, i.Width, i.Height); }, x => { if (_fichier != f) return; var t = Gl.Texture(0x0DE1); Gl.TextureStorage2D(t, 1, 0x8058, x.Width, x.Height); Gl.TextureParameteri(t, 0x2801, 0x2601); Gl.TextureParameteri(t, 0x2800, 0x2601); fixed (byte* p = x.o) Gl.TextureSubImage2D(t, 0, 0, 0, x.Width, x.Height, 0x1908, 0x1401, p); (_texFichier, _tailleTex) = (t, (x.Width, x.Height)); }, _ => { });
        }, m => { if (_fichier == f) _fichierMal = m; });
    }

    private void ExplorateurFichiers(float w, float h)
    {
        if (!_fichiersOuverts) return; if (_fichiersNeufs) { ImGui.OpenPopup("Fichiers du jeu###fichiers"); _fichiersNeufs = false; }
        ImGui.SetNextWindowPos(new(w / 2, h / 2), ImGuiCond.Always, new(.5f, .5f)); ImGui.SetNextWindowSize(new(MathF.Min(E(1180), w * .96f), MathF.Min(E(820), h * .92f))); var ouvert = true;
        if (!ImGui.BeginPopupModal("Fichiers du jeu###fichiers", ref ouvert, ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize)) { _fichiersOuverts = false; return; }
        Essayer(CorpsFichiers); if (!ouvert || !_fichiersOuverts || ImGui.IsKeyPressed(ImGuiKey.Escape) && !ImGui.IsAnyItemActive()) { _fichiersOuverts = false; ImGui.CloseCurrentPopup(); } ImGui.EndPopup();
    }
    private void CorpsFichiers()
    {
        var cherche = _qFichier.Trim(); if (cherche == "" && _dossierLu != _dossier) { _dossierLu = _dossier; var c = _dossier; Faire(() => _service.Demander("dossier", null, ("c", c)).O2(), r => { if (_dossier == c && _qFichier.Trim() == "") LireDossier(r); }); }
        if (cherche != "" && cherche != _qLu && ImGui.GetTime() > _qA) { _qLu = cherche; _qA = ImGui.GetTime() + .25; Faire(() => _service.Demander("dossier", null, ("q", cherche)).O2(), r => { if (_qLu == cherche) LireDossier(r); }); }
        var large = ImGui.GetContentRegionAvail().X; ImGui.BeginChild("##liste", new(MathF.Max(E(280), large * .38f), 0)); ImGui.SetNextItemWidth(-1); if (ImGui.InputTextWithHint("##q", "Chercher un fichier, par son nom", ref _qFichier, 80) && _qFichier.Trim() == "") (_dossierLu, _qLu) = ("?", "");
        if (cherche == "")
        {
            if (ImGui.SmallButton("Archives")) _dossier = ""; var parts = _dossier.Split('/', StringSplitOptions.RemoveEmptyEntries); for (var i = 0; i < parts.Length; i++) { ImGui.SameLine(0, E(3)); if (ImGui.GetCursorPosX() + ImGui.CalcTextSize(parts[i]).X + E(20) > ImGui.GetWindowWidth() - E(8)) ImGui.NewLine(); ImGui.TextColored(Doux, "/"); ImGui.SameLine(0, E(3)); ImGui.PushID(i); if (ImGui.SmallButton(parts[i])) _dossier = "/" + string.Join('/', parts.Take(i + 1)); ImGui.PopID(); }
        }
        else PetitTexte($"{Pluriel(_totalFichiers, "fichier")} trouvé{S(_totalFichiers)}");
        ImGui.BeginChild("##f"); ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(E(4), E(1))); var (d, l) = (cherche == "" ? _sousDossiers : [], _fichiers); string? vers = null; FichierVu? lire = null;
        Parcourir(d.Count + l.Count, E(26), i => { if (i < d.Count) { if (Ligne("d" + d[i], d[i] + "/", point: 0xff459add)) vers = $"{_dossier}/{d[i]}"; } else { var f = l[i - d.Count]; if (Ligne(f.Chemin + f.Ext, f.Nom, $"{(f.Ext == "umap" ? "niveau  " : "")}{Poids(f.Taille)}", _fichier?.Chemin == f.Chemin, aide: f.Chemin)) lire = f; } });
        if (_totalFichiers > l.Count) PetitTexte($"{Nombre(_totalFichiers - l.Count)} autres : précise ta recherche."); if (d.Count + l.Count == 0) PetitTexte("Rien ici."); ImGui.PopStyleVar(); ImGui.EndChild(); ImGui.EndChild(); if (vers is not null) _dossier = vers; if (lire is not null) LireFichier(lire);
        ImGui.SameLine(); ImGui.BeginChild("##apercu"); if (_fichier is not { } v) { PetitTexte("Choisis un fichier à gauche : tu le verras ici, et tu pourras le poser, l'exporter ou lire ses propriétés."); ImGui.EndChild(); return; }
        Titre3(v.Nom); var actif = $"{v.Chemin}.{v.Nom}"; if (_fichierMal != "") { PetitTexte("Lecture impossible : " + _fichierMal, Alerte); ImGui.EndChild(); return; } if (_contenu is not { } r) { PetitTexte("Lecture…"); ImGui.EndChild(); return; }
        var type = r.S("type"); var infos = r.O("infos"); PetitTexte(type == "texture" ? $"{infos.D("largeur")} × {infos.D("hauteur")}, {infos.S("format").Replace("PF_", "")}, {Poids(v.Taille)}" : $"{r.S("classe")}{(v.Taille > 0 ? ", " + Poids(v.Taille) : "")}"); var place = ImGui.GetContentRegionAvail().X;
        if (type == "modele") { if (Fort("Poser dans la vue")) { _fichiersOuverts = false; _atelier!.Presenter(actif); } ImGui.SameLine(); if (Bout("Où est-il dans le monde ?")) { _fichiersOuverts = false; OuTrouver(actif); } ImGui.SameLine(); if (Bout("Exporter en .glb")) ExporterModele(actif); Suivre2("Copier le chemin"); }
        else if (type == "texture") { if (Fort("Enregistrer en PNG")) { Faire(() => { var f = Path.Combine(Directory.CreateDirectory(Path.Combine(DossierSortie, "textures")).FullName, v.Nom + ".png"); File.WriteAllBytes(f, _service.Textures.Png(actif)); return f; }, f => Dire("Enregistré : " + f)); } ImGui.SameLine(); }
        if (Bout("Copier le chemin")) Copier(actif); Suivre2("Copier les propriétés"); if (Bout("Copier les propriétés")) { ImGui.SetClipboardText(_json); Dire("Propriétés copiées."); } ImGui.Spacing();
        if (type == "modele") { var (pl, ph) = ((int) place, (int) MathF.Min(E(420), ImGui.GetContentRegionAvail().Y * .6f)); var p = ImGui.GetCursorScreenPos(); ImGui.InvisibleButton("##tourne", new(pl, ph)); var glisse = ImGui.IsItemActive() ? ImGui.GetIO().MouseDelta : Vector2.Zero; var t = _vignettes!.Tourner(actif, "", pl, ph, glisse, ImGui.IsItemHovered() ? ImGui.GetIO().MouseWheel : 0); var dl = ImGui.GetWindowDrawList(); dl.AddRectFilled(p, p + new Vector2(pl, ph), 0xff35302a, E(8)); if (t != 0) dl.AddImage(t, p, p + new Vector2(pl, ph)); PetitTexte(_vignettes.Infos); }
        else if (type == "matiere") { var t = _vignettes!.DeMatiere(actif, out _); if (t != 0) ImGui.Image(t, new(E(128))); }
        else if (type == "texture" && _texFichier != 0) { var k = MathF.Min(place / _tailleTex.L, MathF.Min(E(460), ImGui.GetContentRegionAvail().Y * .65f) / _tailleTex.H); var p = ImGui.GetCursorScreenPos(); var q = new Vector2(_tailleTex.L, _tailleTex.H) * k; var dl = ImGui.GetWindowDrawList(); for (var y = 0f; y < q.Y; y += E(12)) for (var x = 0f; x < q.X; x += E(12)) dl.AddRectFilled(p + new Vector2(x, y), Vector2.Min(p + q, p + new Vector2(x + E(12), y + E(12))), ((int) (x / E(12)) + (int) (y / E(12))) % 2 == 0 ? 0xff3a342eu : 0xff4a423au); ImGui.Image((nint) _texFichier, q); }
        Etiquette("Propriétés"); ImGui.InputTextMultiline("##json", ref _json, (uint) _json.Length + 1, new(-1, MathF.Max(E(120), ImGui.GetContentRegionAvail().Y - E(4))), ImGuiInputTextFlags.ReadOnly); ImGui.EndChild();
    }
    private void ExporterModele(string c)
    {
        Dire("Export en cours…"); var nom = System.Text.RegularExpressions.Regex.Replace(Atelier.NomDe(c).ToLowerInvariant(), "[^a-z0-9_-]+", "-"); if (nom.Length > 40) nom = nom[..40]; var carte = _chargeur!.Carte;
        Faire(() => _service.Demander("blender", new JsonObject { ["nom"] = nom, ["carte"] = carte, ["origine"] = new JsonArray(0, 0, 0), ["objets"] = new JsonArray(new JsonObject { ["modele"] = c, ["habits"] = "", ["nom"] = Atelier.NomDe(c), ["niveau"] = "Modele", ["t"] = Champs.A([0, 0, 0, 0, 0, 0, 1, 1, 1, 1]) }), ["masques"] = new JsonArray(), ["uniques"] = new JsonArray(), ["options"] = new JsonObject { ["textures"] = 2048, ["detail"] = 0, ["relief"] = true, ["collisions"] = false, ["separes"] = true } }).O2(), r => { MontrerDossier(r.S("dossier")); Dire("Modèle enregistré, son dossier est ouvert."); });
    }
}
