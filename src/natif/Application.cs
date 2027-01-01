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
}

/// <summary>L'Atelier en application Windows : sa propre fenetre, son propre moteur de dessin, sans navigateur.</summary>
public sealed unsafe partial class Application(Reglages r, Func<Jeu> ouvrir)
{
    private sealed record Endroit(string Nom, string Famille, string Chemin, float X, float Y, int N, bool Dedans);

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
    private string _recherche = ""; private int _memoire;
    private bool _allerLa; private double _messageFin; private string _message = "";
    private readonly Queue<float> _images = new(); private double _msProcesseur, _msAvancer; private double _dernierCompte;
    private Mesure? _mesure; private string _resultat = "";
    private sealed class Mesure { public double Debut, Tour; public bool Attend = true; public readonly List<float> Images = []; public readonly List<double> Gpu = []; public Vector3 P; public float L, T; public bool Synchro; }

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
        _panneaux = new Panneaux(_f);
        Panneaux.SurMolette += Molette; Panneaux.SurTouche += Touche;
        new Thread(Preparer) { IsBackground = true, Name = "Preparation" }.Start();
        if (photo is not null) _panneauxVisibles = options.ContainsKey("panneaux");
        if (options.TryGetValue("chercher", out v)) _recherche = v;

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
            Bouger(dt, t);
            if (_chargeur is { } c)
            {
                (c.Oeil, c.Rayon, c.Hitbox, c.Echelle) = (_oeil, _p.Rayon, _moteur.Hitbox, h / 2f / MathF.Tan(_moteur.Fov * MathF.PI / 360) * _moteur.Finesse);
                var t0 = montre.Elapsed.TotalMilliseconds;
                c.Avancer(photo is not null || _script is not null ? 50 : !devant ? 40 : _regarde || _vol is not null || _mesure is { Attend: false } ? 3 : 8);
                _msAvancer = Math.Max(_msAvancer, montre.Elapsed.TotalMilliseconds - t0);
            }
            if (_chargeur is not null) _moteur.Dessiner(l, h, _oeil, _lacet, _tangage);
            else { Gl.BindFramebuffer(0x8D40, 0); Gl.Viewport(0, 0, l, h); Gl.ClearColor(.066f, .075f, .082f, 1); Gl.Clear(0x4000); }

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
                    File.WriteAllText(photo + ".rates", _chargeur?.Bilan() ?? "");
                    File.WriteAllText(photo + ".txt", FormattableString.Invariant($"{photo} : {t - debutPhoto:0.0} s, images {1000 / Math.Max(.01, _images.TakeLast(20).Average()):0.0}/s, processeur {_msProcesseur:0.0} ms, carte {_moteur.MsGpu:0.0} ms, objets {_moteur.ObjetsPoses}, groupes {_moteur.Groupes.Count}, commandes {_moteur.CommandesVues}, appels {_moteur.Appels}, triangles {_moteur.Triangles}, geometrie {_moteur.OctetsGeometrie >> 20} Mo, textures {_moteur.OctetsTextures >> 20} Mo, lots {_chargeur?.LotsPoses}/{_chargeur?.LotsVoulus}, attente {_chargeur?.Attente}, rates {_chargeur?.Rates}, lointain {_chargeur?.CarresFaits}/{_chargeur?.CarresTotal}, rangement {_moteur.MsRangement:0.0} ms au pire, pose {_msAvancer:0.0} ms au pire, {_moteur.CommandesTotal} commandes en tout, rangement seul {essai:0.0} ms"));
                    break;
                }
            }
            Glfw.glfwSwapBuffers(_f);
        }
        if (_atelier is { AGarder: true } a) { if (a.EnGeste) a.FinirGeste(true); Essayer(() => a.Garder(_oeil)); }
        if (photo is null) { if (_atelier is not null && !_sansProjet) _p.Projet = _atelier.Nom ?? ""; Retenir(); }
        _chargeur?.Dispose();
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
            _endroits = [.. rep.Niveaux.Values.AsParallel().Where(f => f.Cases.Count > 0 && !Repertoire.EstSpecial(f.Chemin) && rep.Placer(f.Chemin).Carte == "Overland" && !rep.EstGrotte(f.Chemin)).GroupBy(f => Repertoire.Lieu(f.Chemin)).SelectMany(g =>
            {
                var tous = g.ToList(); var plus = tous.MaxBy(f => f.Objets + f.Morceaux)!;
                Endroit E(Fiche f, string nom, int n, bool dedans)
                {
                    var cases = rep.CasesDansLeMonde(f).Distinct().ToList();
                    var (mx, my) = (cases.Select(c => c.X).Order().ElementAt(cases.Count / 2), cases.Select(c => c.Y).Order().ElementAt(cases.Count / 2));
                    var c = cases.MinBy(c => (c.X - mx) * (c.X - mx) + (c.Y - my) * (c.Y - my));
                    var famille = f.Chemin.Contains("/Hogsmeade/") ? "Pré-au-Lard" : f.Chemin.Contains("/Environment/Hogwarts/") ? "Poudlard" : f.Chemin.Contains("/Levels/Overland/") ? "Environs" : "Autres";
                    return new Endroit(nom, famille, f.Chemin, (c.X + .5f) * 50, (c.Y + .5f) * 50, n, dedans);
                }
                var l = new List<Endroit> { E(plus, Propre(g.Key), tous.Sum(f => f.Objets + f.Morceaux), false) };
                l.AddRange(tous.Where(f => Repertoire.Role(f.Chemin) == "interieur").Select(f => E(f, "Entrer : " + Regex.Replace(Propre(Repertoire.NomCourt(f.Chemin)), " INT$", "", RegexOptions.IgnoreCase), f.Objets + f.Morceaux, true)));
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
            case 290: _aide = !_aide; break; // F1
            case 79 when lettre == 'O': Voler(_oeil with { Y = _oeil.Y + 250 }, 0, -1.55f); break; // O : vue de dessus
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
        if (droit && !_regarde && !io.WantCaptureMouse)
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
        var d = Avant * Math.Clamp(K(87) + K(265) - K(83) - K(264), -1, 1) + Droite * Math.Clamp(K(68) + K(262) - K(65) - K(263), -1, 1) + Vector3.UnitY * Math.Clamp(K(69) + K(266) + K(32) - K(81) - K(267), -1, 1);
        if (d.LengthSquared() > 0) { _vol = null; _oeil += Vector3.Normalize(d) * _vitesse * (K(340) + K(344) > 0 ? 4 : 1) * dt; }
        _oeil = Vector3.Clamp(_oeil, new(-25000, -3000, -25000), new(25000, 12000, 25000));

        if (_allerLa)
        {
            _allerLa = false;
            int l, h, fl, fh; Glfw.glfwGetWindowSize(_f, &l, &h); Glfw.glfwGetFramebufferSize(_f, &fl, &fh);
            if (_chargeur is not null && _moteur.Viser((int) (x * fl / l), fh - 1 - (int) (y * fh / h), _lacet, _tangage) is { } p) { var e = p.Length(); if (e > 3) Voler(_oeil + p * (1 - MathF.Min(25, e * .5f) / e), _lacet, _tangage); }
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
            // On attend que tout soit charge, trente secondes au plus.
            if (_chargeur is { Attente: 0 } c && c.LotsPoses == c.LotsVoulus && t - m.Debut > 1 || t - m.Debut > 30) { m.Attend = false; m.Tour = t; }
            return;
        }
        m.Images.Add(_images.Last()); m.Gpu.Add(_moteur.MsGpu);
        if (t - m.Tour < 10) return;
        var l = m.Images.Skip(3).Order().ToList();
        var lents = l.TakeLast(Math.Max(1, l.Count / 100)).Average();
        _moteur.Compter();
        int w, h; Glfw.glfwGetFramebufferSize(_f, &w, &h);
        _resultat = $"{1000 / l.Average():0} images/s en moyenne, {1000 / lents:0} dans les pires moments\n"
            + $"Carte graphique {m.Gpu.Average():0.0} ms, processeur {_msProcesseur:0.0} ms\n{w} x {h}, rayon {_p.Rayon:0} m, {_moteur.ObjetsPoses:N0} objets\n{Gl.Texte(0x1F01)}".Replace(",", " ").Replace("  ", ", ");
        _mesure = Arreter(m);
    }

    // ---------------------------------------------------------------- panneaux

    private float E(float v) => v * _panneaux.Echelle;
    private static readonly Vector4 Vif = new(.867f, .604f, .271f, 1), Doux = new(.596f, .631f, .659f, 1);

    private void Interface(double t)
    {
        var io = ImGui.GetIO(); var (w, h) = (io.DisplaySize.X, io.DisplaySize.Y);
        if (_chargeur is null) { Accueil(w, h); return; }
        Edition(w, h, t);
        if (_panneauxVisibles) { Gauche(h); PanneauDroit(w, h); Outils(w); }
        Barre(w, h, t);
        if (_aide) Aide(w, h);
        if (_mesure is { } m) Bandeau(w, m.Attend ? $"Mesure : chargement du décor…  ({_chargeur.Attente})" : "Mesure en cours : un tour complet, sans toucher à rien");
        else if (_atelier?.Fantome is not null) Bandeau(w, "Clic : poser     Molette : tourner     Maj + clic : en poser plusieurs     Échap : abandonner");
        else if (_message != "" && Glfw.glfwGetTime() < _messageFin) Bandeau(w, _message);
    }

    private void Bandeau(float w, string texte)
    {
        ImGui.SetNextWindowPos(new(w / 2, ImGui.GetIO().DisplaySize.Y - E(50)), ImGuiCond.Always, new(.5f, 1));
        ImGui.Begin("##bandeau", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoFocusOnAppearing);
        ImGui.TextUnformatted(texte);
        ImGui.End();
    }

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
            if (ImGui.Button("Fermer")) Glfw.glfwSetWindowShouldClose(_f, 1);
        }
        else
        {
            ImGui.TextColored(Doux, _etape + (_total > 0 ? $" : {_faits} sur {_total}" : "…"));
            ImGui.ProgressBar(_total > 0 ? (float) _faits / _total : -(float) ImGui.GetTime() * .5f, new(-1, E(6)), "");
        }
        ImGui.End();
    }

    private void Lieux()
    {
        ImGui.SetNextItemWidth(-1);
        var entree = ImGui.InputTextWithHint("##recherche", "Chercher un lieu, ou X Y", ref _recherche, 100, ImGuiInputTextFlags.EnterReturnsTrue);
        var nombres = Regex.Matches(_recherche, @"-?\d+(\.\d+)?");
        if (nombres.Count >= 2 && !Regex.IsMatch(_recherche, "[a-zA-Z]{3}"))
        {
            if (ImGui.Button("Aller à ces coordonnées", new(-1, 0)) || entree)
            {
                var n = nombres.Select(m => float.Parse(m.Value, CultureInfo.InvariantCulture) / 100).ToArray();
                if (n.Length >= 3) Voler(new(n[0], n[2] + 2, n[1]), _lacet, _tangage); else Aller(n[0], n[1], null, false);
            }
        }
        var mots = _recherche.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (nombres.Count >= 2) mots = [];
        ImGui.BeginChild("##liste", new(0, 0));
        foreach (var famille in Familles)
        {
            var l = _endroits.Where(e => e.Famille == famille && (mots.Length > 0 || !e.Dedans) && mots.All(m => e.Nom.Contains(m, StringComparison.OrdinalIgnoreCase) || Repertoire.NomCourt(e.Chemin).Contains(m, StringComparison.OrdinalIgnoreCase))).ToList();
            if (l.Count == 0) continue;
            ImGui.PushFont(_panneaux.Gras);
            var ouvert = ImGui.CollapsingHeader($"{famille} ({l.Count})###{famille}", mots.Length > 0 || famille is "Poudlard" ? ImGuiTreeNodeFlags.DefaultOpen : 0);
            ImGui.PopFont();
            if (!ouvert) continue;
            foreach (var e in l.Take(400))
            {
                if (ImGui.Selectable($"{(e.Dedans ? "   " : "")}{e.Nom}##{e.Chemin}{e.Dedans}")) Aller(e.X, e.Y, e.Chemin, e.Dedans);
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.DelayNormal)) ImGui.SetTooltip($"{Repertoire.NomCourt(e.Chemin)}\n{e.N} objets");
            }
        }
        ImGui.EndChild();
    }

    private void Affichage()
    {
        var c = _chargeur!; var m = _moteur;
        void Titre(string t) { ImGui.Spacing(); ImGui.TextColored(Doux, t); }
        bool Case(string nom, ref bool v) => ImGui.Checkbox(nom, ref v);

        Titre("Détail autour de la caméra");
        ImGui.SetNextItemWidth(-1);
        var rayon = _p.Rayon; if (ImGui.SliderFloat("##rayon", ref rayon, 50, 1000, "%.0f m")) _p.Rayon = MathF.Round(rayon / 10) * 10;
        ImGui.AlignTextToFramePadding(); ImGui.TextUnformatted("Textures"); ImGui.SameLine(E(110)); ImGui.SetNextItemWidth(-1);
        int[] tailles = [256, 512, 1024, 2048]; var k = Math.Max(0, Array.IndexOf(tailles, _p.Textures));
        if (ImGui.Combo("##textures", ref k, "Légères (256)\0Normales (512)\0Fines (1024)\0Très fines (2048)\0")) { _p.Textures = tailles[k]; c.Retexturer(tailles[k]); }
        ImGui.AlignTextToFramePadding(); ImGui.TextUnformatted("Finesse"); ImGui.SameLine(E(110)); ImGui.SetNextItemWidth(-1);
        ImGui.SliderFloat("##finesse", ref m.Finesse, .4f, 2, "%.1f");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Plus haut : les objets éloignés gardent plus de détail.\nPlus bas : plus d'images par seconde.");

        Titre("Montrer");
        var change = false;
        for (var i = 0; i < Chargeur.NomsFamilles.Length; i++) change |= Case(Chargeur.NomsFamilles[i], ref m.Familles[i]);
        change |= Case("Carte complète au loin", ref m.LointainVisible);
        Titre("Hitbox");
        change |= Case("Tout ce qui bloque", ref m.Hitbox);
        if (m.Hitbox)
        {
            change |= Case("Garder les objets visibles", ref m.Solides);
            void Legende(Vector4 v, string t) { var q = ImGui.GetCursorScreenPos(); ImGui.GetWindowDrawList().AddRectFilled(q + new Vector2(E(8), E(4)), q + new Vector2(E(18), E(14)), ImGui.GetColorU32(v), E(2)); ImGui.PushFont(_panneaux.Petit); ImGui.SetCursorPosX(ImGui.GetCursorPosX() + E(26)); ImGui.TextColored(Doux, t); ImGui.PopFont(); }
            Legende(new(.88f, .52f, .16f, 1), "volume simple"); Legende(new(.76f, .27f, .17f, 1), "forme exacte"); Legende(new(.75f, .29f, .81f, 1), "mur invisible");
        }
        else if (!m.Solides) (m.Solides, change) = (true, true);
        Titre("Rendu");
        Case("Textures", ref m.Textures); ImGui.SameLine(E(140)); Case("Fil de fer", ref m.FilDeFer);
        ImGui.AlignTextToFramePadding(); ImGui.TextUnformatted("Lissage"); ImGui.SameLine(E(110)); ImGui.SetNextItemWidth(-1);
        int[] liss = [1, 2, 4, 8]; k = Math.Max(0, Array.IndexOf(liss, m.Echantillons)); if (ImGui.Combo("##lissage", ref k, "Aucun\0" + "2 x\0" + "4 x\0" + "8 x\0")) m.Echantillons = Math.Min(liss[k], Gl.Entier(0x8D57));
        var synchro = _p.Synchro; if (Case("Suivre l'écran (vsync)", ref synchro)) { _p.Synchro = synchro; Glfw.glfwSwapInterval(synchro ? 1 : 0); }
        Case("Ignorer ce qui est caché", ref m.Occlusion);
        if (change) m.ARanger = true;

        Titre("Vitesse");
        if (ImGui.Button("Mesurer la vitesse", new(-1, 0)) && _mesure is null) { _resultat = ""; _mesure = new Mesure { Debut = Glfw.glfwGetTime(), P = _oeil, L = _lacet, T = _tangage, Synchro = _p.Synchro }; _mesure.Debut = ImGui.GetTime(); _vol = null; Glfw.glfwSwapInterval(0); }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.DelayNormal)) ImGui.SetTooltip("Un tour complet sur place, en dix secondes, sans limite d'images par seconde.");
        if (_resultat != "")
        {
            ImGui.PushTextWrapPos(0); ImGui.TextUnformatted(_resultat); ImGui.PopTextWrapPos();
            if (ImGui.SmallButton("Copier")) ImGui.SetClipboardText("Atelier de carte, application : " + _resultat);
        }
    }

    private void Barre(float w, float h, double t)
    {
        var c = _chargeur!;
        ImGui.SetNextWindowPos(new(0, h), ImGuiCond.Always, new(0, 1)); ImGui.SetNextWindowSize(new(w, E(34)), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0); ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(E(12), E(7)));
        ImGui.Begin("##barre", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoBringToFrontOnFocus);
        ImGui.PopStyleVar(2);
        ImGui.TextUnformatted(FormattableString.Invariant($"X {_oeil.X * 100:0}  Y {_oeil.Z * 100:0}  Z {_oeil.Y * 100:0}"));
        ImGui.SameLine(E(280)); ImGui.TextColored(Doux, $"{_vitesse:0} m/s");
        ImGui.SameLine(E(360));
        if (c.CarresTotal == 0 || c.CarresFaits < c.CarresTotal) Avance(c.CarresTotal == 0 ? 0 : (float) c.CarresFaits / c.CarresTotal, "Carte complète");
        else if (c.Attente > 0 || c.LotsPoses < c.LotsVoulus) Avance((float) c.LotsPoses / Math.Max(1, c.LotsVoulus), c.LotsPoses < c.LotsVoulus ? "Décor autour de toi" : $"Détails : encore {c.Attente}");
        else ImGui.TextColored(Doux, "Tout est chargé");
        if (t - _dernierCompte > 1) { _dernierCompte = t; _moteur.Compter(); }
        var ms = _images.Count > 0 ? _images.TakeLast(60).Average() : 16;
        var droite = $"{_moteur.Triangles / 1e6:0.0} M triangles   {_moteur.Appels} appels   {(_moteur.OctetsGeometrie + _moteur.OctetsTextures) / 1048576.0 / 1024:0.0} Go   carte {_moteur.MsGpu:0.0} ms   {1000 / ms:0} images/s";
        var aide = ImGui.CalcTextSize("F1 : touches").X;
        if (w > ImGui.CalcTextSize(droite).X + aide + E(620)) { ImGui.SameLine(w - ImGui.CalcTextSize(droite).X - aide - E(36)); ImGui.TextColored(Doux, "F1 : touches"); }
        if (w < ImGui.CalcTextSize(droite).X + E(580)) droite = $"{1000 / ms:0} images/s";
        ImGui.SameLine(w - ImGui.CalcTextSize(droite).X - E(12)); ImGui.TextUnformatted(droite);
        ImGui.End();
    }

    private void Avance(float part, string texte)
    {
        // Une barre fine, a la hauteur du texte : celle de la bibliotheque decale la ligne.
        var (p, d, haut) = (ImGui.GetCursorScreenPos(), ImGui.GetWindowDrawList(), ImGui.GetTextLineHeight());
        var (a, b) = (p + new Vector2(0, haut / 2 - E(3)), p + new Vector2(E(110), haut / 2 + E(3)));
        d.AddRectFilled(a, b, ImGui.GetColorU32(ImGuiCol.FrameBg), E(3));
        if (part > .02f) d.AddRectFilled(a, b with { X = a.X + (b.X - a.X) * Math.Clamp(part, 0, 1) }, ImGui.GetColorU32(ImGuiCol.PlotHistogram), E(3));
        ImGui.SetCursorScreenPos(p + new Vector2(E(120), 0));
        ImGui.TextColored(Vif, texte);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(_chargeur!.Detail);
    }

    private void Aide(float w, float h)
    {
        ImGui.SetNextWindowPos(new(w / 2, h / 2), ImGuiCond.Appearing, new(.5f, .5f));
        ImGui.Begin("Touches", ref _aide, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse);
        foreach (var (a, b) in new[] { ("Clic droit maintenu", "regarder autour"), ("Z Q S D ou flèches", "se déplacer"), ("A / E", "descendre / monter"), ("Maj", "quatre fois plus vite"), ("Molette", "avancer ; avec le clic droit : vitesse"), ("Double-clic au loin", "aller à cet endroit"), ("O", "vue de dessus"), ("", ""),
            ("Clic", "choisir un objet"), ("Maj + clic", "ajouter à la sélection, ou enlever"), ("Clic gauche glissé", "choisir dans un cadre"), ("Double-clic", "prendre le lieu entier"), ("V, 1, 2, 3", "choisir, déplacer, tourner, agrandir"), ("L", "poignées en global ou en local"), ("M", "aimant"), ("Maj + glisser une flèche", "déplacer une copie"),
            ("G", "poser au sol"), ("F", "centrer la vue sur la sélection"), ("Suppr", "masquer ou supprimer"), ("Ctrl + D", "dupliquer"), ("Ctrl + C, X, V", "copier, couper, coller"), ("Ctrl + Z, Y", "annuler, rétablir"), ("Échap", "ne rien choisir, ou abandonner"), ("", ""), ("H", "hitbox"), ("F2", "cacher les panneaux"), ("F1", "cette aide") })
        { ImGui.TextColored(Vif, a); ImGui.SameLine(E(190)); ImGui.TextUnformatted(b); }
        ImGui.End();
    }
}
