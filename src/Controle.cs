using System.Collections.Concurrent;
using System.Text.Json;
using CUE4Parse.UE4.Assets;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Component;
using CUE4Parse.UE4.Assets.Exports.Component.SkeletalMesh;
using CUE4Parse.UE4.Assets.Exports.Component.StaticMesh;
using CUE4Parse.UE4.Objects.Core.Math;
using CUE4Parse.UE4.Objects.Engine;
using CUE4Parse.UE4.Objects.UObject;

namespace HLExtracteur;

/// <summary>Releve tout ce que la lecture des niveaux ignore ou pourrait mal comprendre : classes inconnues, accroches, positions absolues, acteurs dans un acteur. Pour la mise au point.</summary>
public static class Controle
{
    private sealed class Compte { public int N; public string Exemple = ""; }
    private static readonly ConcurrentDictionary<string, ConcurrentDictionary<string, Compte>> Listes = new();
    private static void Noter(string liste, string quoi, string exemple) { var c = Listes.GetOrAdd(liste, _ => new()).GetOrAdd(quoi, _ => new()); if (Interlocked.Increment(ref c.N) == 1) c.Exemple = exemple; }

    public static void Lancer(Jeu jeu, string sortie, int part, int parts)
    {
        var l = jeu.Niveaux().Select(f => f.PathWithoutExtension).Where(c => !Repertoire.EstSpecial(c)).Where((_, i) => i % parts == part).ToList(); var faits = 0; var fin = DateTime.UtcNow;
        Parallel.ForEach(l, new ParallelOptions { MaxDegreeOfParallelism = 3 }, c =>
        {
            try { Lire(jeu, c); } catch (Exception e) { Noter("niveaux illisibles", $"{e.GetType().Name}: {e.Message}", c); }
            var n = Interlocked.Increment(ref faits); if (n % 200 == 0) Console.WriteLine($"{n}/{l.Count}");
        });
        File.WriteAllText(sortie, JsonSerializer.Serialize(Listes.ToDictionary(x => x.Key, x => x.Value.OrderByDescending(y => y.Value.N).Take(1500).ToDictionary(y => y.Key, y => new { n = y.Value.N, ex = y.Value.Exemple }))));
        Console.WriteLine($"Fini : {l.Count} niveaux");
    }

    private static string Mesh(UObject c, string k) => c.TryGetValue(out FPackageIndex m, k) && !m.IsNull ? Jeu.CheminAsset(m) : "";

    /// <summary>La place telle qu'elle etait calculee jusqu'a la 0.10, pour mesurer ce qui change.</summary>
    private static FTransform Avant(UObject composant)
    {
        static FTransform R(UObject c) => new(c.GetOrDefault("RelativeRotation", FRotator.ZeroRotator), c.GetOrDefault("RelativeLocation", FVector.ZeroVector), c.GetOrDefault("RelativeScale3D", FVector.OneVector));
        var total = R(composant); UObject? c = composant;
        for (var garde = 0; garde < 64; garde++) { c = c.TryGetValue(out FPackageIndex parent, "AttachParent") && !parent.IsNull ? parent.Load() : null; if (c is null) break; total = Niveau.Fois(total, R(c)); }
        return total;
    }

    /// <summary>Tout ce qui se trouve pres d'un point de l'ecran, avec ses matieres ; motif : sur le modele, la classe, la matiere ou le fond.</summary>
    public static void Pres(Jeu jeu, Repertoire rep, float[] ou, string motif)
    {
        var z = new Zone(jeu, rep).Lire(ou[0] * 100, ou[2] * 100, ou[1] * 100, ou[3] * 100, "Overland"); var mats = new Matieres(jeu); var modeles = new Modeles(jeu);
        foreach (var p in z.Objets.Concat(z.Morceaux).Select(x => x.Quoi).Where(p => p.CheminMesh != "" && Zone.Nature(p) != "aides"))
        {
            string l; try
            {
                var h = p.Habits.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split('=', 2)).ToDictionary(x => x[0], x => x[1]);
                l = string.Join(" + ", Natif.Chargeur.Lire(modeles.Lire(p.CheminMesh, 2)).Parties.Select(q => mats.Lire(h.GetValueOrDefault(q.Numero.ToString()) ?? q.Matiere)).Select(m => $"{m.Chemin[(m.Chemin.LastIndexOf('.') + 1)..]} [{m.Fond} {m.Couleur[(m.Couleur.LastIndexOf('.') + 1)..]} x{m.Echelle:0.##} {(m.Teinte is null ? "" : string.Join('/', m.Teinte.Select(v => v.ToString("0.##"))))}]{string.Concat((m.Couches ?? []).Select(c => " COUCHE " + (jeu.Objet(c.Couleur) is null ? "absente " : "") + c.Couleur[(c.Couleur.LastIndexOf('.') + 1)..]))}{(m.Monde > 0 ? " MONDE" : "")}"));
            }
            catch (Exception e) { l = e.Message; }
            var t = p.Monde.Translation; var s = FormattableString.Invariant($"{t.X / 100:0.0},{t.Z / 100:0.0},{t.Y / 100:0.0}\t{(p.Cle == "" ? p.Parent : p.Cle)}\t{p.Classe}\t{p.CheminMesh[(p.CheminMesh.LastIndexOf('.') + 1)..]}\t{l}"); if (s.Contains(motif, StringComparison.OrdinalIgnoreCase)) Console.WriteLine(s);
        }
    }

    /// <summary>Ou trouver ce modele ou cette classe, dans le repere de l'ecran.</summary>
    public static void Ou(Jeu jeu, Repertoire rep, string motif, int combien)
    {
        var n = 0;
        foreach (var f in rep.Niveaux.Values.Where(f => !Repertoire.EstSpecial(f.Chemin)))
        {
            Contenu? c; try { c = jeu.Contenu(f.Chemin); } catch { continue; } if (c is null) continue; var (pose, carte) = rep.Placer(f.Chemin);
            foreach (var p in c.Objets.Concat(c.Morceaux)) if (p.Visible && (p.CheminMesh.Contains(motif, StringComparison.OrdinalIgnoreCase) || p.Classe.Contains(motif, StringComparison.OrdinalIgnoreCase)))
            {
                var t = Niveau.Fois(p.Monde, pose).Translation; Console.WriteLine(FormattableString.Invariant($"{t.X / 100:0.0},{t.Z / 100:0.0},{t.Y / 100:0.0}\t{carte}\t{Repertoire.NomCourt(f.Chemin)}:{p.Acteur}\t{p.CheminMesh[(p.CheminMesh.LastIndexOf('.') + 1)..]}")); if (++n >= combien) return; break;
            }
        }
    }

    /// <summary>Tout ce que dit un niveau sur les objets de ce nom, tel quel.</summary>
    public static void Decrire(Jeu jeu, string niveau, string motif)
    {
        if (motif == "lire") { var q = jeu.Niveaux().Select(f => f.PathWithoutExtension).First(c => Repertoire.NomCourt(c).Equals(niveau, StringComparison.OrdinalIgnoreCase)); var z = jeu.Ouvrir(q); var k = Niveau.Lire(z, (ULevel) Niveau.Monde(z)!.PersistentLevel.Load()!, niveau, q); Console.WriteLine($"{k.Objets.Count} objets"); return; }
        if (niveau.StartsWith('/')) { Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(jeu.Objet(niveau), Newtonsoft.Json.Formatting.Indented)); return; }
        var f = jeu.Niveaux().Select(f => f.PathWithoutExtension).First(c => Repertoire.NomCourt(c).Equals(niveau, StringComparison.OrdinalIgnoreCase)); var p = jeu.Ouvrir(f);
        for (var i = 0; i < p.ExportMapLength; i++)
        {
            var o = new FPackageIndex(p, i + 1).ResolvedObject; if (o is null || !$"{o.Outer?.Name.Text}.{o.Name.Text}".Contains(motif, StringComparison.OrdinalIgnoreCase)) continue;
            var x = p.ExportsLazy[i].Value; Console.WriteLine($"== {o.Outer?.Name.Text}.{o.Name.Text} : {o.Class?.Name.Text} ({x?.GetType().Name}) gabarit {x?.Template?.GetPathName()}");
            for (var (g, n) = (x, 0); g is not null && n < 6; g = g.Template?.Object?.Value, n++) foreach (var q in g.Properties) { var t = Newtonsoft.Json.JsonConvert.SerializeObject(q.Tag?.GenericValue); Console.WriteLine($"   {new string('>', n)}{q.Name.Text} = {t[..Math.Min(300, t.Length)]}"); }
        }
    }

    private static void Lire(Jeu jeu, string chemin)
    {
        var p = jeu.Ouvrir(chemin); if (Niveau.Monde(p)?.PersistentLevel.Load() is not ULevel niveau) return; var nom = Repertoire.NomCourt(chemin);
        var acteurs = new HashSet<int>(); foreach (var a in niveau.Actors) if (a?.ResolvedObject is { ExportIndex: >= 0 } r) acteurs.Add(r.ExportIndex);
        var affiches = new Dictionary<int, string>(); // composants rattaches a un acteur
        for (var i = 0; i < p.ExportMapLength; i++)
        {
            var o = new FPackageIndex(p, i + 1).ResolvedObject; if (o?.Outer is not { ExportIndex: >= 0 } parent) continue; var classe = o.Class?.Name.Text ?? "?"; var type = o.GetObjectType(); var direct = acteurs.Contains(parent.ExportIndex);
            var ac = parent.Class?.Name.Text ?? "?";
            if (!direct) { if (type is not null && typeof(USceneComponent).IsAssignableFrom(type)) Noter("composants hors acteur de la liste", $"{classe} dans {ac}", $"{nom}:{parent.Name}"); continue; }
            var connu = type is not null && typeof(USceneComponent).IsAssignableFrom(type); UObject c;
            try { if (p.ExportsLazy[i].Value is not { } v) continue; c = v; } catch (Exception e) { Noter("composants illisibles", $"{classe}: {e.GetType().Name}", $"{nom}:{parent.Name}"); continue; }
            var (sm, sk) = (Mesh(c, "StaticMesh"), Mesh(c, "SkeletalMesh")); var ou = $"{nom}:{parent.Name}.{o.Name.Text}";
            if (!connu)
            {
                if (sm != "" || sk != "" || c.TryGetValue(out FVector _, "RelativeLocation") || c.TryGetValue(out FPackageIndex _, "AttachParent")) Noter("classes de composant inconnues", $"{classe}{(sm != "" ? " +StaticMesh" : "")}{(sk != "" ? " +SkeletalMesh" : "")}", ou); continue;
            }
            Noter("classes de composant", $"{classe} ({type!.Name})", ou);
            var modele = c is UStaticMeshComponent && sm != "" || c is USkinnedMeshComponent && sk != "";
            if (c is UStaticMeshComponent && sm == "") Noter("sans modele", ac + " / " + classe, ou); if (c is USkinnedMeshComponent && sk == "") Noter("sans modele anime", ac + " / " + classe, ou);
            if (c.TryGetValue(out FName prise, "AttachSocketName") && !prise.IsNone)
            {
                var pere = c.TryGetValue(out FPackageIndex ap, "AttachParent") && !ap.IsNull ? ap.Load() : null; var pm = pere is null ? "" : Mesh(pere, "SkeletalMesh") is { Length: > 0 } x ? x : Mesh(pere, "StaticMesh");
                Noter(modele ? "accroche avec modele" : "accroche sans modele", $"{ac} | {pere?.ExportType} {pm.Split('.')[^1]} @ {prise.Text}", ou + " " + pm);
            }
            foreach (var k in new[] { "bAbsoluteLocation", "bAbsoluteRotation", "bAbsoluteScale" }) if (c.GetOrDefault(k, false)) Noter("absolu" + (modele ? " avec modele" : ""), $"{k} {ac} / {classe}", ou);
            if (c is USceneComponent sc)
            {
                var (neuf, vieux) = (Niveau.EnMonde(sc), Avant(sc)); var ecart = (neuf.Translation - vieux.Translation).Size(); var (qa, qb) = (Niveau.Norme(neuf.Rotation), Niveau.Norme(vieux.Rotation)); var tour = MathF.Abs(qa.X * qb.X + qa.Y * qb.Y + qa.Z * qb.Z + qa.W * qb.W) < .9999f;
                if (ecart > 1 || tour) Noter(modele ? "place corrigee" : "place corrigee sans modele", $"{ac} / {classe} {(c.TryGetValue(out FName pr, "AttachSocketName") && !pr.IsNone ? "accroche" : "ordre")}", $"{ou} {ecart:0} cm{(tour ? " et tourne" : "")}");
            }
            if (!modele && classe.Contains("ChildActor") && c.TryGetValue(out FPackageIndex enfant, "ChildActor") && !enfant.IsNull && enfant.Load() is { } ea && ea.TryGetValue(out FPackageIndex er, "RootComponent") && er.Load() is { } ec)
            {
                var (la, ici2) = (Niveau.EnMonde(ec), Niveau.EnMonde(c)); var d = (la.Translation - ici2.Translation).Size();
                if (d > 1) Noter("acteur enfant ailleurs", $"{ac} > {ea.Class?.Name.Text} {(ec.TryGetValue(out FPackageIndex at, "AttachParent") && !at.IsNull ? "attache" : "sans attache")}", $"{ou} {d:0} cm");
            }
            if (c.TryGetValue(out FPackageIndex?[] vt, "RuntimeVirtualTextures") && vt.Any(x => x is { IsNull: false })) Noter("peint au sol", $"{ac} / {classe} / {c.GetOrDefault<FName>("VirtualTextureRenderPassType").Text} / {(c is CUE4Parse.UE4.Assets.Exports.Component.SplineMesh.USplineMeshComponent ? "courbe " : "")}{sm.Split('.')[^1]}", ou);
            if (c is CUE4Parse.UE4.Assets.Exports.Component.SplineMesh.USplineMeshComponent) Noter("courbes", $"{ac} / {sm.Split('.')[^1]} {(c.GetOrDefault("bHiddenInGame", false) ? "cache" : "")} {(!c.GetOrDefault("bVisible", true) ? "invisible" : "")}", ou);
            if (modele || classe is "SceneComponent")
            {
                // Une piece creee par le code du jeu n'a pas de position ecrite : on ne la connait que si le niveau la redit.
                UObject g = c; for (var n = 0; n < 20 && g.Template?.Object?.Value is { } h; n++) g = h;
                var chemin2 = g.Template?.GetPathName() ?? (ReferenceEquals(g, c) ? "aucun gabarit" : g.GetPathName());
                var (lieu, tour2) = (c.TryGetValue(out FVector _, "RelativeLocation"), c.TryGetValue(out FRotator _, "RelativeRotation"));
                if (!chemin2.Contains("_GEN_VARIABLE") && !(lieu && tour2) && c.TryGetValue(out FPackageIndex pa, "AttachParent") && !pa.IsNull) Noter("place d'usine inconnue", $"{chemin2.Split('/')[^1]}{(modele ? " modele" : "")}{(lieu ? " lieu dit" : "")}{(tour2 ? " tour dit" : "")}", ou);
            }
            if (!modele) { if (classe.Contains("ChildActor")) Noter("acteur dans un acteur", $"{ac} > {(c.TryGetValue(out FPackageIndex cc, "ChildActorClass") ? cc.Name : "?")} ; acteur {(c.TryGetValue(out FPackageIndex ca, "ChildActor") && !ca.IsNull ? acteurs.Contains(ca.ResolvedObject?.ExportIndex ?? -1) ? "dans la liste" : "ailleurs" : "aucun")}", ou); continue; }
            Noter("acteurs avec modele", ac, ou);
            if (!c.GetOrDefault("bRenderInMainPass", true)) Noter("pas dans l'image", $"{ac} / {(sm != "" ? sm : sk).Split('.')[^1]}", ou);
            if (c.GetOrDefault("MinDrawDistance", 0f) is > 0 and var mini) Noter("distance minimale", $"{ac} {mini}", ou);
            if (c.GetOrDefault("bHiddenInGame", false)) Noter("cache en jeu", ac + " / " + classe, ou); if (!c.GetOrDefault("bVisible", true)) Noter("invisible", ac + " / " + classe, ou);
            if (c.GetOrDefault("RelativeScale3D", FVector.OneVector) is var e3 && (e3.X == 0 || e3.Y == 0 || e3.Z == 0)) Noter("taille nulle", ac, ou);
        }
        foreach (var a in niveau.Actors)
        {
            if (a is null || a.IsNull) continue; var ac = a.ResolvedObject?.Class?.Name.Text ?? "?";
            try { if (a.Load() is not { } x) { Noter("acteurs non charges", ac, $"{nom}:{a.Name}"); continue; } if (!x.TryGetValue(out FPackageIndex r, "RootComponent")) Noter("acteurs sans racine", ac, $"{nom}:{a.Name}"); else if (r.Load() is not USceneComponent) Noter("racine de classe inconnue", $"{ac} / {r.ResolvedObject?.Class?.Name.Text}", $"{nom}:{a.Name}"); if (x.GetOrDefault("bHidden", false)) Noter("acteurs caches", ac, $"{nom}:{a.Name}"); }
            catch (Exception e) { Noter("acteurs illisibles", $"{ac}: {e.GetType().Name}", $"{nom}:{a.Name}"); }
        }
    }
}
