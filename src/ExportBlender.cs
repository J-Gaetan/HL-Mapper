using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using CUE4Parse.UE4.Assets.Exports.StaticMesh;

namespace HLExtracteur;

public sealed record Finition(int Textures, bool Relief, bool Collisions, int Detail);

/// <summary>Un element a ecrire. Extras : ce que l'addon Blender doit savoir pour rendre les changements au jeu.</summary>
public sealed record Element(string Modele, string Habits, string Nom, string Niveau, float[] T, JsonObject Extras, Forme? Propre = null);

/// <summary>Ecrit des GLB que Blender ouvre directement : modeles partages, materiaux et textures compris, une collection par niveau.</summary>
public sealed class ExportBlender(Jeu jeu, Matieres matieres, Textures textures, Action<string> suivi)
{
    private const long Limite = 3_900_000_000;
    private readonly ConcurrentBag<string> _rates = [];
    public IReadOnlyCollection<string> Rates => _rates;

    /// <summary>Tout dans une seule scene, chaque objet a sa place. origine : point du jeu mis au centre, en cm.</summary>
    public int Scene(string fichier, IReadOnlyList<Element> elements, float[] origine, Finition f, JsonObject infos)
    {
        var formes = Formes(elements, f.Detail);
        var g = new Glb();
        var images = Images(elements.Where(e => e.Propre is not null || formes.ContainsKey(e.Modele)), formes, f);
        var meshes = new Dictionary<string, int>();
        var collisions = new Dictionary<string, int>();
        foreach (var e in elements)
        {
            var forme = e.Propre ?? formes.GetValueOrDefault(e.Modele);
            if (forme is null) continue;
            int mesh;
            if (e.Propre is not null) mesh = g.Mesh(forme, e.Nom, Habiller(forme, ""), m => Materiau(g, m, images, f));
            else if (!meshes.TryGetValue(e.Modele + "|" + e.Habits, out mesh))
                meshes[e.Modele + "|" + e.Habits] = mesh = g.Mesh(forme, Court(e.Modele), Habiller(forme, e.Habits), m => Materiau(g, m, images, f));
            g.Noeud(mesh, e.Nom, e.Niveau, e.T, origine, e.Extras);
            if (!f.Collisions || e.Modele == "" || e.Extras["hl_libre"]?.GetValue<bool>() == true) continue;
            if (!collisions.TryGetValue(e.Modele, out var col)) collisions[e.Modele] = col = Collision(g, e.Modele);
            if (col >= 0) g.Noeud(col, "COL_" + e.Nom, "Collisions", e.T, origine, new JsonObject { ["hl_info"] = "collision" });
        }
        g.Ecrire(fichier, infos);
        return g.Noeuds;
    }

    /// <summary>Un fichier par modele, pose a l'origine.</summary>
    public int Separes(string dossier, IReadOnlyList<Element> elements, Finition f)
    {
        var liste = elements.Where(e => e.Modele != "").DistinctBy(e => e.Modele + "|" + e.Habits).ToList();
        var formes = Formes(liste, f.Detail);
        var images = Images(liste.Where(e => formes.ContainsKey(e.Modele)), formes, f);
        Directory.CreateDirectory(dossier);
        var noms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var n = 0;
        foreach (var e in liste)
        {
            if (!formes.TryGetValue(e.Modele, out var forme)) continue;
            var g = new Glb();
            var extras = new JsonObject { ["hl_mesh"] = e.Modele };
            if (e.Habits != "") extras["hl_habits"] = e.Habits;
            g.Noeud(g.Mesh(forme, Court(e.Modele), Habiller(forme, e.Habits), m => Materiau(g, m, images, f)), Court(e.Modele), "Modele", [0, 0, 0, 0, 0, 0, 1, 1, 1, 1], [0, 0, 0], extras);
            if (f.Collisions && Collision(g, e.Modele) is >= 0 and var c) g.Noeud(c, "COL_" + Court(e.Modele), "Collisions", [0, 0, 0, 0, 0, 0, 1, 1, 1, 1], [0, 0, 0], new JsonObject { ["hl_info"] = "collision" });
            var nom = Court(e.Modele);
            for (var k = 2; !noms.Add(nom); k++) nom = $"{Court(e.Modele)}_{k}";
            g.Ecrire(Path.Combine(dossier, nom + ".glb"), new JsonObject());
            n++;
        }
        return n;
    }

    public static string Court(string chemin) => chemin[(chemin.LastIndexOf('.') + 1)..];

    private int Collision(Glb g, string modele)
    {
        try
        {
            if (jeu.Objet(modele) is not UStaticMesh mesh || Collisions.De(mesh).Forme is not { } forme) return -1;
            return g.Mesh(forme, "COL_" + Court(modele), forme.Sections.Select(_ => ""), _ => g.Materiau("Collision", () => new JsonObject
            {
                ["name"] = "Collision", ["alphaMode"] = "BLEND", ["doubleSided"] = true,
                ["pbrMetallicRoughness"] = new JsonObject { ["baseColorFactor"] = new JsonArray(.9, .25, .1, .35), ["metallicFactor"] = 0 },
            }));
        }
        catch (Exception e) { Serilog.Log.Warning(e, "Collision illisible : {Chemin}", modele); return -1; }
    }

    private ConcurrentDictionary<string, Forme> Formes(IEnumerable<Element> elements, int detail)
    {
        var sortie = new ConcurrentDictionary<string, Forme>();
        var liste = elements.Where(e => e.Modele != "").Select(e => e.Modele).Distinct().ToList();
        var faits = 0;
        Parallel.ForEach(liste, Coeurs, c =>
        {
            try { sortie[c] = Modele(jeu, c, detail); }
            catch (Exception e) { _rates.Add(Court(c)); Serilog.Log.Warning(e, "Modele illisible : {Chemin}", c); }
            suivi($"Modeles {Interlocked.Increment(ref faits)} / {liste.Count}");
        });
        return sortie;
    }

    public static Forme Modele(Jeu jeu, string chemin, int detail)
    {
        var details = Modeles.Formes(jeu, chemin, detail + 1);
        return details[Math.Min(detail, details.Count - 1)];
    }

    private static readonly ParallelOptions Coeurs = new() { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) };

    private ConcurrentDictionary<string, (byte[] Octets, string Type)> Images(IEnumerable<Element> elements, IReadOnlyDictionary<string, Forme> formes, Finition f)
    {
        var sortie = new ConcurrentDictionary<string, (byte[], string)>();
        if (f.Textures <= 0) return sortie;
        var chemins = elements.SelectMany(e => Habiller(e.Propre ?? formes[e.Modele], e.Habits)).Where(m => m != "").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var travaux = new Dictionary<string, Func<(byte[], string)>>();
        foreach (var m in chemins.Select(c => Melanges.Aplatir(matieres.Lire(c))))
        {
            if (m.Couleur != "") travaux[m.CleImage] = () => textures.Couleur(m, f.Textures);
            if (!f.Relief) continue;
            if (m.Normale != "") travaux["n|" + m.Normale] = () => textures.Normale(m.Normale, f.Textures);
            if (m.Mro != "") travaux["s|" + m.Mro] = () => textures.Surface(m.Mro, m.OrdreMro, f.Textures);
        }
        var faits = 0;
        Parallel.ForEach(travaux, Coeurs, t =>
        {
            try { sortie[t.Key] = t.Value(); }
            catch (Exception e) { _rates.Add(Court(t.Key.Split('|')[1])); Serilog.Log.Warning(e, "Texture illisible : {Cle}", t.Key); }
            suivi($"Textures {Interlocked.Increment(ref faits)} / {travaux.Count}");
        });
        return sortie;
    }

    /// <summary>La matiere de chaque morceau. Blender n'a qu'une image par matiere : un melange prend celle que la peinture du modele fait voir le plus.</summary>
    private IEnumerable<string> Habiller(Forme f, string habits)
    {
        var h = habits.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split('=', 2)).ToDictionary(x => x[0], x => x[1]); var code = h.GetValueOrDefault("*") ?? "#" + f.Peinture();
        return f.Sections.Select(s => Section.Choisir(s.Matiere, h.GetValueOrDefault(s.Nom)) is var m && m != "" && matieres.Lire(m).Couches is not null ? m + code : m).ToList();
    }

    private int Materiau(Glb g, string chemin, IReadOnlyDictionary<string, (byte[] Octets, string Type)> images, Finition f) => g.Materiau(chemin, () =>
    {
        if (chemin == "") return new JsonObject { ["name"] = "Sans materiau", ["pbrMetallicRoughness"] = new JsonObject { ["baseColorFactor"] = new JsonArray(.55, .52, .42, 1), ["metallicFactor"] = 0 } };
        var m = Melanges.Aplatir(matieres.Lire(chemin)); var nu = chemin.Split('#', '@')[0];
        JsonObject? T(string cle) => images.TryGetValue(cle, out var i) ? new JsonObject { ["index"] = g.Texture(cle, i.Octets, i.Type, Court(cle.Split('|')[1])) } : null;
        var teinte = m.Peinte ? [1, 1, 1] : m.Teinte ?? [1, 1, 1];
        var couleur = T(m.CleImage);
        if (couleur is not null && m.Echelle != 1) { couleur["extensions"] = new JsonObject { ["KHR_texture_transform"] = new JsonObject { ["scale"] = new JsonArray(m.Echelle, m.Echelle) } }; g.Repete = true; }
        if (couleur is null && m.Teinte is null) teinte = [.6f, .58f, .54f];
        var pbr = new JsonObject { ["baseColorFactor"] = new JsonArray(teinte[0], teinte[1], teinte[2], Math.Min(1, m.Force)), ["metallicFactor"] = 0, ["roughnessFactor"] = 1 };
        if (couleur is not null) pbr["baseColorTexture"] = couleur;
        var o = new JsonObject { ["name"] = Court(nu), ["pbrMetallicRoughness"] = pbr, ["doubleSided"] = m.DeuxFaces, ["extras"] = new JsonObject { ["hl_materiau"] = nu } };
        if (T("s|" + m.Mro) is { } surface)
        {
            pbr["metallicRoughnessTexture"] = surface; pbr["metallicFactor"] = 1;
            o["occlusionTexture"] = surface.DeepClone();
        }
        if (T("n|" + m.Normale) is { } normale) o["normalTexture"] = normale;
        if (couleur is not null && m.Fond == "masque") { o["alphaMode"] = "MASK"; o["alphaCutoff"] = m.Seuil; }
        else if (couleur is not null && m.Fond is "transparent" or "decal") o["alphaMode"] = "BLEND";
        return o;
    });

    /// <summary>Fichier glTF binaire en cours d'ecriture.</summary>
    private sealed class Glb
    {
        private readonly JsonArray _vues = [], _acces = [], _images = [], _textures = [], _materiaux = [], _meshes = [], _noeuds = [];
        private readonly Dictionary<string, int> _parTexture = [], _parMateriau = [];
        private readonly Dictionary<string, List<int>> _scenes = [];
        private readonly List<byte[]> _donnees = [];
        private long _taille;

        public int Noeuds => _noeuds.Count;
        public bool Repete; // au moins une image se repete plus que son depliage

        private int Vue(ReadOnlySpan<byte> octets, int cible = 0)
        {
            var o = new JsonObject { ["buffer"] = 0, ["byteOffset"] = _taille, ["byteLength"] = octets.Length };
            if (cible != 0) o["target"] = cible;
            _vues.Add(o);
            _donnees.Add(octets.ToArray());
            _taille += octets.Length + (4 - octets.Length % 4) % 4;
            if (_taille > Limite) throw new Probleme("L'export depasse 3,9 Go. Choisis moins d'objets ou des textures plus petites.");
            return _vues.Count - 1;
        }

        private int Acces(int vue, int decalage, int type, int nombre, string forme)
        {
            _acces.Add(new JsonObject { ["bufferView"] = vue, ["byteOffset"] = decalage, ["componentType"] = type, ["count"] = nombre, ["type"] = forme });
            return _acces.Count - 1;
        }

        public int Mesh(Forme f, string nom, IEnumerable<string> matieres, Func<string, int> materiau)
        {
            var attributs = new JsonObject();
            var positions = Acces(Vue(MemoryMarshal.AsBytes(f.Positions.AsSpan()), 34962), 0, 5126, f.Sommets, "VEC3");
            float[] bas = [float.MaxValue, float.MaxValue, float.MaxValue], haut = [float.MinValue, float.MinValue, float.MinValue];
            for (var i = 0; i < f.Positions.Length; i++) { bas[i % 3] = Math.Min(bas[i % 3], f.Positions[i]); haut[i % 3] = Math.Max(haut[i % 3], f.Positions[i]); }
            _acces[positions]!["min"] = new JsonArray(bas[0], bas[1], bas[2]);
            _acces[positions]!["max"] = new JsonArray(haut[0], haut[1], haut[2]);
            attributs["POSITION"] = positions;
            attributs["NORMAL"] = Acces(Vue(MemoryMarshal.AsBytes(f.Normales.AsSpan()), 34962), 0, 5126, f.Sommets, "VEC3");
            for (var c = 0; c < f.Uv.Count; c++) attributs[$"TEXCOORD_{c}"] = Acces(Vue(MemoryMarshal.AsBytes(f.Uv[c].AsSpan()), 34962), 0, 5126, f.Sommets, "VEC2");
            var indices = Vue(MemoryMarshal.AsBytes(f.Indices.AsSpan()), 34963);
            var morceaux = new JsonArray();
            foreach (var (s, m) in f.Sections.Zip(matieres))
                morceaux.Add(new JsonObject { ["attributes"] = attributs.DeepClone(), ["indices"] = Acces(indices, s.Debut * 4, 5125, s.Nombre, "SCALAR"), ["material"] = materiau(m) });
            _meshes.Add(new JsonObject { ["name"] = nom, ["primitives"] = morceaux });
            return _meshes.Count - 1;
        }

        public int Materiau(string cle, Func<JsonObject> creer)
        {
            if (_parMateriau.TryGetValue(cle, out var n)) return n;
            _materiaux.Add(creer());
            return _parMateriau[cle] = _materiaux.Count - 1;
        }

        public int Texture(string cle, byte[] octets, string type, string nom)
        {
            if (_parTexture.TryGetValue(cle, out var n)) return n;
            _images.Add(new JsonObject { ["bufferView"] = Vue(octets), ["mimeType"] = type, ["name"] = nom });
            _textures.Add(new JsonObject { ["source"] = _images.Count - 1 });
            return _parTexture[cle] = _textures.Count - 1;
        }

        public void Noeud(int mesh, string nom, string scene, float[] t, float[] origine, JsonObject extras)
        {
            if (!_scenes.TryGetValue(scene, out var liste)) _scenes[scene] = liste = [];
            liste.Add(_noeuds.Count);
            var o = new JsonObject
            {
                ["name"] = nom, ["mesh"] = mesh,
                // Jeu (X, Y, Z) en cm -> glTF (X, Z, Y) en m ; l'echange d'axes inverse le sens des rotations.
                ["translation"] = new JsonArray((t[0] - origine[0]) / 100, (t[2] - origine[2]) / 100, (t[1] - origine[1]) / 100),
                ["rotation"] = new JsonArray(t[3], t[5], t[4], -t[6]),
                ["scale"] = new JsonArray(t[7], t[9], t[8]),
            };
            if (extras.Count > 0) o["extras"] = extras;
            _noeuds.Add(o);
        }

        public void Ecrire(string fichier, JsonObject infos)
        {
            if (_noeuds.Count == 0) throw new Probleme("Rien a exporter : aucun de ces modeles n'a pu etre lu.");
            var racine = new JsonObject
            {
                ["asset"] = new JsonObject { ["version"] = "2.0", ["generator"] = "Atelier de carte" },
                // Une scene par niveau, sans scene principale : Blender en fait autant de collections.
                ["scenes"] = new JsonArray(_scenes.OrderBy(s => s.Key, StringComparer.OrdinalIgnoreCase).Select(s => (JsonNode) new JsonObject { ["name"] = s.Key, ["nodes"] = new JsonArray(s.Value.Select(i => (JsonNode) i).ToArray()) }).ToArray()),
                ["nodes"] = _noeuds, ["meshes"] = _meshes, ["materials"] = _materiaux, ["accessors"] = _acces, ["bufferViews"] = _vues,
                ["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = _taille }),
            };
            if (infos.Count > 0) racine["extras"] = infos;
            if (Repete) racine["extensionsUsed"] = new JsonArray("KHR_texture_transform");
            if (_images.Count > 0) { racine["images"] = _images; racine["textures"] = _textures; }
            var json = System.Text.Encoding.UTF8.GetBytes(racine.ToJsonString());
            var vide = (4 - json.Length % 4) % 4;
            using (var f = new BinaryWriter(File.Create(fichier + ".tmp")))
            {
                f.Write(0x46546C67u); f.Write(2u); f.Write(checked((uint) (28 + json.Length + vide + _taille)));
                f.Write((uint) (json.Length + vide)); f.Write(0x4E4F534Au); f.Write(json);
                for (var i = 0; i < vide; i++) f.Write((byte) ' ');
                f.Write((uint) _taille); f.Write(0x004E4942u);
                foreach (var b in _donnees)
                {
                    f.Write(b);
                    for (var i = (4 - b.Length % 4) % 4; i > 0; i--) f.Write((byte) 0);
                }
            }
            File.Move(fichier + ".tmp", fichier, true);
        }
    }
}
