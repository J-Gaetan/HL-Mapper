using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using ImGuiNET;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace HLExtracteur.Natif;

/// <summary>Preferences gardees d'une fois sur l'autre, dans sortie/application.json.</summary>
public sealed class Preferences
{
    public float[] Vue { get; set; } = [3150, -647, -5180, -2.508f, -.247f]; // Poudlard vu du lac
    public float Rayon { get; set; } = 250;
    public int Textures { get; set; } = 512;
    public int Lissage { get; set; } = 4;
    public bool Synchro { get; set; } = true;
    public float Vitesse { get; set; } = 25;
    public float Finesse { get; set; } = 1;
    public bool Occlusion { get; set; } = true;
    public bool Local { get; set; }
    public int Pas { get; set; } = 2;
    public string Projet { get; set; } = "";
    public List<string> Favoris { get; set; } = [];
    public bool SeulementPoses { get; set; }
}

/// <summary>L'Atelier en application Windows : sa propre fenetre, son propre moteur de dessin, sans navigateur.</summary>
public sealed unsafe partial class Application(Reglages r, Func<Jeu> ouvrir)
{
    private sealed record Endroit(string Nom, string Famille, string Chemin, float X, float Y, int N, bool Dedans, string Lieu, string Carte, bool Grotte, (int X, int Y)[] Cases);
    private string DossierSortie => r.Sortie;

    private nint _f;
    private Moteur _moteur = null!; private Panneaux _panneaux = null!; private Chargeur? _chargeur;
    private Preferences _p = new();
    private string FichierPreferences => Path.Combine(r.Sortie, "application.json");

    // Preparation, sur un autre fil
    private volatile string _etape = "Ouverture du jeu"; private volatile string? _erreur;
    private volatile int _faits, _total;
    private Jeu? _jeu; private volatile Repertoire? _rep;
    private volatile Endroit[] _endroits = [];

    // Camera
    private Vector3 _oeil; private float _lacet, _tangage, _vitesse;
    private bool _regarde; private double _sx, _sy;
    private (Vector3 De, Vector3 Vers, float Lacet, float Tangage, float Lacet2, float Tangage2, double Debut)? _vol;
    private (Vector3 P, float L, float T)? _arrivee; private readonly Lock _verrou = new();

    // Panneaux
    private bool _panneauxVisibles = true, _aide;
    private int _memoire;
    private bool _allerLa; private double _messageFin; private string _message = "";
    private readonly Queue<float> _images = new(); private double _msProcesseur, _msAvancer; private double _dernierCompte;
    private Mesure? _mesure; private string _resultat = "";
    private sealed class Mesure { public double Debut, Tour; public bool Attend = true, Incomplet; public double Calme; public readonly List<float> Images = []; public readonly List<double> Gpu = []; public Vector3 P; public float L, T; public bool Synchro; }

    public void Lancer(IReadOnlyDictionary<string, string> options)
    {
        var premiere = !File.Exists(FichierPreferences) && !options.ContainsKey("photo");
        try { _p = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FichierPreferences)) ?? _p; } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { /* premiere fois */ }
        if (_p.Vue.Length != 5 || _p.Vue.Any(v => !float.IsFinite(v))) _p.Vue = new Preferences().Vue;
        var photo = options.GetValueOrDefault("photo");
        if (options.TryGetValue("vue", out var v)) _p.Vue = [.. v.Split(',').Select(x => float.Parse(x, CultureInfo.InvariantCulture))];
        if (options.TryGetValue("rayon", out v)) _p.Rayon = float.Parse(v, CultureInfo.InvariantCulture);
        if (options.TryGetValue("textures", out v)) _p.Textures = int.Parse(v);
        if (options.ContainsKey("sans-occlusion")) _p.Occlusion = false;
        if (options.TryGetValue("lissage", out v)) _p.Lissage = int.Parse(v);
        if (options.TryGetValue("finesse", out v)) _p.Finesse = float.Parse(v, CultureInfo.InvariantCulture);
        var lieu = options.GetValueOrDefault("lieu");
        _sansProjet = photo is not null;
        if (options.TryGetValue("projet", out v)) (_p.Projet, _sansProjet) = (v, false);
        if (options.TryGetValue("script", out v)) _script = new(File.ReadAllLines(v).Select(x => x.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(x => x.Length > 0 && x[0][0] != '#'));
        (_oeil, _lacet, _tangage, _vitesse) = (new(_p.Vue[0], _p.Vue[1], _p.Vue[2]), _p.Vue[3], _p.Vue[4], _p.Vitesse);

        int[] taille = [1600, 900];
        if (options.TryGetValue("taille", out v)) taille = [.. v.Split('x').Select(int.Parse)];
        OuvrirFenetre(taille[0], taille[1], photo is null);
        _moteur = new Moteur { Echantillons = _p.Lissage, Finesse = _p.Finesse, Occlusion = _p.Occlusion, Hitbox = options.ContainsKey("hitbox") };
        if (options.ContainsKey("solides-caches")) _moteur.Solides = false;
        if (options.ContainsKey("sans-lointain")) _moteur.LointainVisible = false;
        _memoire = MemoireCarte();
        if (premiere && _memoire >= 10000) (_p.Rayon, _p.Textures) = (400, 1024); // de la marge : plus de detail d'office
        _panneaux = new Panneaux(_f); _panneaux.Commencer(0); ImGui.EndFrame();
        Panneaux.SurMolette += Molette; Panneaux.SurTouche += Touche;
        new Thread(Preparer) { IsBackground = true, Name = "Preparation" }.Start();
        if (photo is not null) _panneauxVisibles = options.ContainsKey("panneaux");
        if (options.TryGetValue("chercher", out v)) _recherche = v;
        if (options.TryGetValue("onglet", out v)) _onglet = int.Parse(v);

        System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency; // pas de longue pause pendant qu'on vole
        var montre = Stopwatch.StartNew(); double avant = 0; var calmes = 0; var debutPhoto = -1.0;
        var limite = options.TryGetValue("attendre", out v) ? double.Parse(v, CultureInfo.InvariantCulture) : 300;
        while (Glfw.glfwWindowShouldClose(_f) == 0)
        {
            // Derriere une autre fenetre (le jeu, par exemple), on laisse la carte graphique tranquille.
            var devant = photo is not null || _script is not null || _mesure is not null || Glfw.glfwGetWindowAttrib(_f, 0x20001) != 0;
            if (devant) Glfw.glfwPollEvents(); else Glfw.glfwWaitEventsTimeout(.1);
            var t = montre.Elapsed.TotalSeconds; var dt = (float) Math.Min(.1, t - avant);
            if (_images.Count > 120) _images.Dequeue();
            _images.Enqueue((float) (t - avant) * 1000);
            avant = t;
            int l, h; Glfw.glfwGetFramebufferSize(_f, &l, &h);
            if (l <= 0 || h <= 0) { Glfw.glfwWaitEventsTimeout(.2); continue; }
            var debut = montre.Elapsed.TotalMilliseconds;

            if (_rep is { } rep && _chargeur is null && _jeu is { } jeu) _chargeur = new Chargeur(jeu, rep, _moteur) { Rayon = _p.Rayon, TailleTextures = _p.Textures, Hitbox = _moteur.Hitbox, Oeil = _oeil, BudgetGeometrie = Math.Max(1500L, _memoire * 25L / 100) << 20, BudgetTextures = Math.Max(1500L, _memoire * 45L / 100) << 20 };
            if (_chargeur is not null && _atelier is null) OuvrirAtelier();
            if (lieu is not null && _chargeur is not null && _endroits.FirstOrDefault(e => e.Nom.Equals(lieu, StringComparison.OrdinalIgnoreCase)) is { } but) { lieu = null; (_oeil, _lacet, _tangage) = _chargeur.Arriver(but.X, but.Y, but.Chemin, but.Dedans); }
            Bouger(dt, t); _atelier?.Battre(); _atelier?.BattrePorte();
            if (_chargeur is { } c)
            {
                (c.Oeil, c.Rayon, c.Hitbox, c.Echelle) = (_oeil, _p.Rayon, _moteur.Hitbox, _zone.W * h / Math.Max(1, ImGui.GetIO().DisplaySize.Y) / 2f / MathF.Tan(_moteur.Fov * MathF.PI / 360) * _moteur.Finesse);
                var t0 = montre.Elapsed.TotalMilliseconds;
                c.Avancer(photo is not null || _script is not null ? 50 : !devant ? 40 : _regarde || _vol is not null || _mesure is { Attend: false } ? 3 : 8);
                _msAvancer = Math.Max(_msAvancer, montre.Elapsed.TotalMilliseconds - t0);
            }
            int fl, fh; Glfw.glfwGetWindowSize(_f, &fl, &fh); Cadrer(fl, fh); var (kx, ky) = ((float) l / Math.Max(1, fl), (float) h / Math.Max(1, fh));
            Gl.BindFramebuffer(0x8D40, 0); Gl.Viewport(0, 0, l, h); Gl.ClearColor(.066f, .075f, .082f, 1); Gl.Clear(0x4000);
            if (_chargeur is not null)
            {
                var (zl, zh) = ((int) (_zone.Z * kx), (int) (_zone.W * ky)); (_moteur.ZoneX, _moteur.ZoneY) = ((int) (_zone.X * kx), h - (int) ((_zone.Y + _zone.W) * ky)); SuivreReperes(t); Eclairer(); AjouterTraits();
                _moteur.Dessiner(zl, zh, _oeil, _lacet, _tangage);
            }

            _panneaux.Commencer(t, _script is null ? null : _sourisScript);
            Interface(t);
            _panneaux.Dessiner();
            Jouer(l, h, t);
            _msProcesseur = _msProcesseur * .9 + (montre.Elapsed.TotalMilliseconds - debut) * .1;
            SuivreMesure(t);

            if (photo is not null)
            {
                if (_erreur is not null) throw new Probleme(_erreur);
                if (debutPhoto < 0) debutPhoto = t;
                calmes = lieu is null && _chargeur is { Attente: 0, CarresTotal: > 0 } d && d.CarresFaits == d.CarresTotal && d.LotsPoses == d.LotsVoulus && !_moteur.ARanger ? calmes + 1 : 0;
                if (calmes > 12 && t - debutPhoto > 3 || t - debutPhoto > limite)
                {
                    _moteur.Compter(true);
                    Enregistrer(photo, l, h);
                    var essai = _moteur.Chronometrer();
                    File.WriteAllText(photo + ".couts", _moteur.Couts());
                    File.WriteAllText(photo + ".rates", _chargeur?.Bilan() ?? "");
                    File.WriteAllText(photo + ".txt", FormattableString.Invariant($"{photo} : {t - debutPhoto:0.0} s, images {1000 / Math.Max(.01, _images.TakeLast(20).Average()):0.0}/s, processeur {_msProcesseur:0.0} ms, carte {_moteur.MsGpu:0.0} ms, objets {_moteur.ObjetsPoses}, groupes {_moteur.Groupes.Count}, commandes {_moteur.CommandesVues}, appels {_moteur.Appels}, triangles {_moteur.Triangles}, geometrie {_moteur.OctetsGeometrie >> 20} Mo, textures {_moteur.OctetsTextures >> 20} Mo sur {_moteur.OctetsImages >> 20} prises, serre {_chargeur?.Serre}, lots {_chargeur?.LotsPoses}/{_chargeur?.LotsVoulus}, attente {_chargeur?.Attente}, rates {_chargeur?.Rates}, lointain {_chargeur?.CarresFaits}/{_chargeur?.CarresTotal}, rangement {_moteur.MsRangement:0.0} ms au pire, pose {_msAvancer:0.0} ms au pire, {_moteur.CommandesTotal} commandes en tout, rangement seul {essai:0.0} ms"));
                    break;
                }
            }
            Glfw.glfwSwapBuffers(_f);
        }
        if (_atelier is { AGarder: true } a) { if (a.EnGeste) a.FinirGeste(true); Essayer(() => a.Garder(_oeil)); }
        if (photo is null) { if (_atelier is not null && !_sansProjet) _p.Projet = _atelier.Nom ?? ""; Retenir(); }
        _chargeur?.Dispose(); _vignettes?.Dispose();
        Glfw.glfwDestroyWindow(_f);
        Glfw.glfwTerminate();
    }

    [DllImport("dwmapi")] private static extern int DwmSetWindowAttribute(nint f, int quoi, int* valeur, int taille);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int MessageBoxW(nint parent, string texte, string titre, uint genre);
    public static void Avertir(string texte) { if (OperatingSystem.IsWindows()) _ = MessageBoxW(0, texte, "Atelier de carte", 0x10); else Console.WriteLine(texte); }

    private static void Enregistrer(string fichier, int l, int h)
    {
        using var i = Image.LoadPixelData<Rgba32>(Moteur.Photographier(l, h), l, h);
        i.ProcessPixelRows(a => { for (var y = 0; y < a.Height; y++) foreach (ref var p in a.GetRowSpan(y)) p.A = 255; });
        i.SaveAsPng(fichier);
    }

    private void Retenir()
    {
        (_p.Vue, _p.Vitesse, _p.Lissage, _p.Finesse, _p.Occlusion) = ([_oeil.X, _oeil.Y, _oeil.Z, _lacet, _tangage], _vitesse, _moteur.Echantillons, _moteur.Finesse, _moteur.Occlusion);
        try { Directory.CreateDirectory(r.Sortie); File.WriteAllText(FichierPreferences, JsonSerializer.Serialize(_p, new JsonSerializerOptions { WriteIndented = true })); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Serilog.Log.Warning(e, "Preferences"); }
    }

    /// <summary>Memoire de la carte graphique, en Mo. 0 si le pilote ne le dit pas.</summary>
    private static int MemoireCarte()
    {
        var ext = Gl.Extensions();
        if (ext.Contains("GL_NVX_gpu_memory_info")) return Gl.Entier(0x9048) / 1024;
        if (!ext.Contains("GL_ATI_meminfo")) return 0;
        var v = stackalloc int[4]; Gl.GetIntegerv(0x87FC, v); return v[0] / 1024;
    }

    /// <summary>Ce qui reste libre sur la carte graphique, en Mo, le jeu et les autres programmes compris. -1 si le pilote ne le dit pas.</summary>
    internal static int MemoireLibre() => (_nvx ??= Gl.Extensions().Contains("GL_NVX_gpu_memory_info") && Gl.Texte(0x1F00).Contains("NVIDIA")) ? Gl.Entier(0x9049) / 1024 : -1;
    private static bool? _nvx;

    private void OuvrirFenetre(int l, int h, bool agrandie)
    {
        if (!OperatingSystem.IsWindows())
            NativeLibrary.SetDllImportResolver(typeof(Glfw).Assembly, (nom, a, c) => nom == "glfw3" && Environment.GetEnvironmentVariable("ATELIER_GLFW") is { } x ? NativeLibrary.Load(x) : 0);
        if (Glfw.glfwInit() == 0) throw new Probleme("Windows refuse d'ouvrir la fenetre de l'application (GLFW).");
        Glfw.glfwWindowHint(0x22002, 4); Glfw.glfwWindowHint(0x22003, 5); Glfw.glfwWindowHint(0x22008, 0x32001); // OpenGL 4.5 et plus
        Glfw.glfwWindowHint(0x2200C, 1); // s'adapte a l'echelle de l'ecran
        Glfw.glfwWindowHint(0x21005, 0); Glfw.glfwWindowHint(0x21006, 0); Glfw.glfwWindowHint(0x2100D, 0); // profondeur et lissage : dans nos propres images
        Glfw.glfwWindowHint(0x20008, agrandie ? 1 : 0);
        _f = Glfw.glfwCreateWindow(l, h, "Atelier de carte", 0, 0);
        if (_f == 0) { byte* m; Glfw.glfwGetError(&m); throw new Probleme($"Ta carte graphique ou son pilote ne propose pas OpenGL 4.6. Mets le pilote a jour, ou garde Atelier-de-carte.bat. ({Marshal.PtrToStringUTF8((nint) m)})"); }
        Glfw.glfwSetDropCallback(_f, &Lacher);
        if (OperatingSystem.IsWindows()) { var oui = 1; _ = DwmSetWindowAttribute(Glfw.glfwGetWin32Window(_f), 20, &oui, 4); } // barre de titre sombre, comme le reste
        Glfw.glfwMakeContextCurrent(_f);
        Gl.Charger(Glfw.glfwGetProcAddress);
        Glfw.glfwSwapInterval(agrandie && _p.Synchro ? 1 : 0);
    }

    // ---------------------------------------------------------------- preparation

    private void Preparer()
    {
        try
        {
            var jeu = _jeu = ouvrir();
            _etape = "Lecture du répertoire";
            Repertoire? rep = null;
            try { if (Repertoire.Existe(r)) rep = Repertoire.Lire(r, jeu); } catch (Probleme) { /* le jeu ou l'outil a change : on relit */ }
            if (rep is null) { _etape = "Lecture des niveaux du jeu, une seule fois"; rep = Repertoire.Construire(r, jeu, (f, t) => (_faits, _total) = (f, t)); }
            rep.Placer(rep.Niveaux.Keys.First());
            _rep = rep;
            _endroits = [.. rep.Niveaux.Values.AsParallel().Where(f => f.Cases.Count > 0 && !Repertoire.EstSpecial(f.Chemin)).GroupBy(f => (Lieu: Repertoire.Lieu(f.Chemin), rep.Placer(f.Chemin).Carte)).SelectMany(g =>
            {
                var tous = g.ToList(); var grotte = tous.Any(f => rep.EstGrotte(f.Chemin)); var plus = grotte ? tous.Find(f => Repertoire.Role(f.Chemin) == "interieur") ?? tous.MaxBy(f => f.Objets + f.Morceaux)! : tous.MaxBy(f => f.Objets + f.Morceaux)!;
                Endroit E(Fiche f, string nom, int n, bool dedans)
                {
                    var cases = rep.CasesDansLeMonde(f).Distinct().ToList();
                    var (mx, my) = (cases.Select(c => c.X).Order().ElementAt(cases.Count / 2), cases.Select(c => c.Y).Order().ElementAt(cases.Count / 2));
                    var c = cases.MinBy(c => (c.X - mx) * (c.X - mx) + (c.Y - my) * (c.Y - my));
                    var famille = f.Chemin.Contains("/Hogsmeade/") ? "Pré-au-Lard" : f.Chemin.Contains("/Environment/Hogwarts/") ? "Poudlard" : f.Chemin.Contains("/Levels/Overland/") ? "Environs" : "Autres";
                    return new Endroit(nom, famille, f.Chemin, (c.X + .5f) * 50, (c.Y + .5f) * 50, n, dedans, g.Key.Lieu, g.Key.Carte, grotte, dedans ? [] : [.. tous.SelectMany(x => rep.CasesDansLeMonde(x)).Distinct()]);
                }
                var l = new List<Endroit> { E(plus, Propre(g.Key.Lieu), tous.Sum(f => f.Objets + f.Morceaux), grotte) };
                if (!grotte) l.AddRange(tous.Where(f => Repertoire.Role(f.Chemin) == "interieur").Select(f => E(f, "Entrer : " + Regex.Replace(Propre(Repertoire.NomCourt(f.Chemin)), " INT$", "", RegexOptions.IgnoreCase), f.Objets + f.Morceaux, true)));
                return l;
            }).OrderBy(e => Array.IndexOf(Familles, e.Famille)).ThenBy(e => e.Nom.Replace("Entrer : ", ""), StringComparer.OrdinalIgnoreCase).ThenBy(e => e.Dedans)];
        }
        catch (Exception e)
        {
            var cause = e is AggregateException a ? a.Flatten().InnerExceptions[0] : e;
            if (cause is not Probleme) Serilog.Log.Error(e, "Preparation");
            _erreur = cause.Message;
        }
    }
    private static readonly string[] Familles = ["Poudlard", "Pré-au-Lard", "Environs", "Autres"];
    private static string Propre(string n) => Regex.Replace(Regex.Replace(n, "^TECH_LOC_(.*)", "$1 technique", RegexOptions.IgnoreCase), "^(SUB|LOC)_", "", RegexOptions.IgnoreCase).Replace('_', ' ') is var s ? Regex.Replace(s, "(?<=[a-z])(?=[A-Z])", " ") : n;

    // ---------------------------------------------------------------- camera

    private Vector3 Avant => new(-MathF.Sin(_lacet) * MathF.Cos(_tangage), MathF.Sin(_tangage), -MathF.Cos(_lacet) * MathF.Cos(_tangage));
    private Vector3 Droite => new(MathF.Cos(_lacet), 0, -MathF.Sin(_lacet));

    private void Molette(double y)
    {
        if (_atelier?.Fantome is not null && !_regarde) { _atelier.Tourner((float) y * (_poignees.Aimant ? Poignees.TousLesPas[_poignees.Pas].Degres : 15)); return; }
        if (_aPied) return;
        if (_regarde) { _vitesse = Math.Clamp(_vitesse * MathF.Exp((float) y * .15f), 1, 1500); return; }
        _vol = null;
        _oeil += Avant * (float) y * Math.Max(1, _vitesse * .12f);
    }

    private void Touche(int k, char lettre, bool ctrl, bool maj)
    {
        if (_regarde) return; // Z Q S D servent a voler
        if (Raccourci(k, lettre, ctrl, maj) || ctrl) return;
        switch (k)
        {
            case 291: _panneauxVisibles = !_panneauxVisibles; break; // F2
            case 290: _aide = true; break; // F1
            case >= 39 and <= 96 when lettre == 'O': VueDeDessus(); break;
            case >= 39 and <= 96 when lettre == 'P': Marcher(!_aPied); break;
            case 256: _vol = null; _mesure = Arreter(_mesure); break;
            case 72: _moteur.Hitbox = !_moteur.Hitbox; _moteur.ARanger = true; break; // H, comme dans l'editeur
        }
    }

    private void Voler(Vector3 vers, float lacet, float tangage)
    {
        var tour = MathF.Round((_lacet - lacet) / MathF.Tau) * MathF.Tau;
        _vol = (_oeil, vers, _lacet, _tangage, lacet + tour, tangage, Glfw.glfwGetTime());
    }

    private void Bouger(float dt, double t)
    {
        var io = ImGui.GetIO();
        double x, y; Glfw.glfwGetCursorPos(_f, &x, &y);
        var droit = Glfw.glfwGetMouseButton(_f, 1) != 0;
        if (droit && !_regarde && !io.WantCaptureMouse && DansLaVue(new((float) x, (float) y)))
        {
            (_regarde, _panneaux.SourisPrise, _vol, _sx, _sy) = (true, true, null, x, y);
            Glfw.glfwSetInputMode(_f, 0x33001, 0x34003);
            if (Glfw.glfwRawMouseMotionSupported() != 0) Glfw.glfwSetInputMode(_f, 0x33005, 1);
            Glfw.glfwGetCursorPos(_f, &x, &y); (_sx, _sy) = (x, y);
        }
        else if (!droit && _regarde) { (_regarde, _panneaux.SourisPrise) = (false, false); Glfw.glfwSetInputMode(_f, 0x33001, 0x34001); }
        if (_regarde)
        {
            _lacet -= (float) (x - _sx) * .0024f; _tangage = Math.Clamp(_tangage - (float) (y - _sy) * .0024f, -1.55f, 1.55f);
            (_sx, _sy) = (x, y);
        }
        if (_mesure is { Attend: false } m)
        {
            // Un tour sur soi-meme, en dix secondes.
            (_oeil, _lacet, _tangage) = (m.P, m.L + (float) ((t - m.Tour) / 10) * MathF.Tau, m.T);
            return;
        }
        if (_mesure is not null) return;
        lock (_verrou) if (_arrivee is { } a) { _arrivee = null; (_oeil, _lacet, _tangage, _vol) = (a.P, a.L, a.T, null); }
        if (_vol is { } v)
        {
            var k = (float) Math.Clamp((Glfw.glfwGetTime() - v.Debut) / .8, 0, 1); k = k * k * (3 - 2 * k);
            (_oeil, _lacet, _tangage) = (Vector3.Lerp(v.De, v.Vers, k), float.Lerp(v.Lacet, v.Lacet2, k), float.Lerp(v.Tangage, v.Tangage2, k));
            if (k >= 1) _vol = null;
        }
        if (io.WantTextInput && !_regarde) return;
        float K(int a) => Glfw.glfwGetKey(_f, a) != 0 ? 1 : 0;
        // Les touches sont reperees par leur place : WASD sur un clavier americain, ZQSD sur un clavier francais.
        if (_aPied) { var plat = Vector3.Normalize(new Vector3(-MathF.Sin(_lacet), 0, -MathF.Cos(_lacet))); Pas(plat * Math.Clamp(K(87) + K(265) - K(83) - K(264), -1, 1) + Droite * Math.Clamp(K(68) + K(262) - K(65) - K(263), -1, 1), K(340) + K(344) > 0, K(32) > 0, dt); return; }
        var d = Avant * Math.Clamp(K(87) + K(265) - K(83) - K(264), -1, 1) + Droite * Math.Clamp(K(68) + K(262) - K(65) - K(263), -1, 1) + Vector3.UnitY * Math.Clamp(K(69) + K(266) + (_atelier?.Courant is null || _regarde ? K(32) : 0) - K(81) - K(267), -1, 1);
        if (d.LengthSquared() > 0) { _vol = null; _oeil += Vector3.Normalize(d) * _vitesse * (K(340) + K(344) > 0 ? 4 : 1) * dt; }
        _oeil = Vector3.Clamp(_oeil, new(-25000, -3000, -25000), new(25000, 12000, 25000));

        if (_allerLa)
        {
            _allerLa = false;
            var (px, py) = Pixel(new((float) x, (float) y));
            if (_chargeur is not null && _moteur.Viser(px, py, _lacet, _tangage) is { } p) { var e = p.Length(); if (e > 3) Voler(_oeil + p * (1 - MathF.Min(25, e * .5f) / e), _lacet, _tangage); }
        }
    }

    /// <summary>Va a un endroit. La hauteur du sol et du decor se lit dans les fichiers du jeu, sur un autre fil.</summary>
    private void Aller(float x, float y, string? chemin, bool dedans)
    {
        if (_chargeur is not { } c) return;
        Dire("En route…");
        var (px, py) = (x, y);
        Task.Run(() =>
        {
            try
            {
                var (p, lacet, tangage) = c.Arriver(px, py, chemin, dedans);
                lock (_verrou) _arrivee = (p, lacet, tangage);
                _message = "";
            }
            catch (Exception e) { Serilog.Log.Warning(e, "Aller"); Dire("Cet endroit ne se lit pas."); }
        });
    }
    private void Dire(string t) => (_message, _messageFin) = (t, Glfw.glfwGetTime() + 4);

    // ---------------------------------------------------------------- mesure de vitesse

    private Mesure? Arreter(Mesure? m) { if (m is null) return null; (_oeil, _lacet, _tangage) = (m.P, m.L, m.T); Glfw.glfwSwapInterval(m.Synchro ? 1 : 0); return null; }

    private void SuivreMesure(double t)
    {
        if (_mesure is not { } m) return;
        if (m.Attend)
        {
            // Mesurer pendant que le decor arrive ne dirait rien de la vitesse : on attend la fin, puis un instant de calme.
            var pret = _chargeur is { Attente: 0, CarresTotal: > 0 } c && c.LotsPoses == c.LotsVoulus && c.CarresFaits >= c.CarresTotal && !_moteur.ARanger; if (!pret) m.Calme = t;
            if (pret && t - m.Calme > 1.5 || t - m.Debut > 300) { (m.Attend, m.Tour, m.Incomplet) = (false, t, !pret); }
            return;
        }
        m.Images.Add(_images.Last()); m.Gpu.Add(_moteur.MsGpu);
        if (t - m.Tour < 10) return;
        var l = m.Images.Skip(3).Order().ToList();
        var lents = l.TakeLast(Math.Max(1, l.Count / 100)).Average();
        _moteur.Compter();
        var k2 = ImGui.GetIO().DisplayFramebufferScale; var (w, h) = ((int) (_zone.Z * k2.X), (int) (_zone.W * k2.Y));
        _resultat = (m.Incomplet ? "Attention : tout n'était pas encore chargé.\n" : "") + $"{1000 / l.Average():0} images/s en moyenne, {1000 / lents:0} dans les pires moments\n"
            + $"Carte graphique {m.Gpu.Average():0.0} ms, processeur {_msProcesseur:0.0} ms\n{w} x {h}, rayon {_p.Rayon:0} m, lissage {(_moteur.Echantillons > 1 ? _moteur.Echantillons + " x" : "aucun")}, textures {_p.Textures}\n{Nombre(_moteur.ObjetsPoses)} objets, {_moteur.Triangles / 1e6:0.0} M triangles\n{Gl.Texte(0x1F01)}";
        _mesure = Arreter(m);
    }

    private void CommencerMesure()
    {
        if (_mesure is not null) return; _atelier?.ArretTotal(); _atelier?.Animer(null); if (_aPied) Marcher(false); Glfw.glfwSwapInterval(0);
        _mesure = new Mesure { Debut = Glfw.glfwGetTime(), Calme = Glfw.glfwGetTime(), P = _oeil, L = _lacet, T = _tangage, Synchro = _p.Synchro };
    }

    // ---------------------------------------------------------------- panneaux

    private float E(float v) => v * _panneaux.Echelle;
    private static readonly Vector4 Vif = new(.867f, .604f, .271f, 1), Doux = new(.596f, .631f, .659f, 1);

    private void Accueil(float w, float h)
    {
        ImGui.SetNextWindowPos(new(w / 2, h / 2), ImGuiCond.Always, new(.5f, .5f));
        ImGui.SetNextWindowSize(new(E(460), 0));
        ImGui.Begin("##accueil", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove);
        ImGui.PushFont(_panneaux.Gras); ImGui.TextUnformatted("Atelier de carte"); ImGui.PopFont();
        ImGui.Spacing();
        if (_erreur is { } e)
        {
            ImGui.PushTextWrapPos(0); ImGui.TextUnformatted(e); ImGui.PopTextWrapPos(); ImGui.Spacing();
            if (Bout("Fermer")) Glfw.glfwSetWindowShouldClose(_f, 1);
        }
        else
        {
            ImGui.TextColored(Doux, _etape + (_total > 0 ? $" : {_faits} sur {_total}" : "…"));
            ImGui.ProgressBar(_total > 0 ? (float) _faits / _total : -(float) ImGui.GetTime() * .5f, new(-1, E(6)), "");
        }
        ImGui.End();
    }
}
