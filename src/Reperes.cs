using System.Text.RegularExpressions;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Component;
using CUE4Parse.UE4.Assets.Exports.Component.Lights;
using CUE4Parse.UE4.Assets.Objects;
using CUE4Parse.UE4.Objects.Core.Math;
using CUE4Parse.UE4.Objects.UObject;

namespace HLExtracteur;

/// <summary>
/// Reperes : ce que le jeu place sans modele. Forme : [1, centre xyz, demi-cotes xyz] boite, [2, rayon] sphere, [3, rayon, demi-hauteur] capsule,
/// [4, sorte, portee, angle, r, v, b, force] lumiere, [5, x y z...] trajet dans le repere de l'objet.
/// </summary>
public static class Reperes
{
    private static readonly (string Genre, Regex Motif)[] Genres =
    [
        ("butin", new(@"Chest|Container_|_Container|Collectible|Investigatable|Coin|Loot|FlyingBook|InventoryObject|Butterfl(y|ies)_|DemiguiseStatue|Revelio", RegexOptions.IgnoreCase)),
        ("missions", new(@"Mission|WorldEvent|Encounter|Conversation|Quest|SceneRig", RegexOptions.IgnoreCase)),
        ("creatures", new(@"Creature|MothTarget|BP_Moth_|Den_|_Den|Beast|Balloon|Mooncalf|Phoenix_", RegexOptions.IgnoreCase)),
        ("ennemis", new(@"Camp|Goblin|DarkWizard|Ashwinder|Troll|Infiltrator|Dugbog|Spider|EnemySpawn|Ambush", RegexOptions.IgnoreCase)),
        ("personnages", new(@"^BP_(Custom)?Station|Station_C$|^SpawnLocation|Vendor|Population|NPC|Character", RegexOptions.IgnoreCase)),
        ("voyage", new(@"FastTravel|Floo|^PlayerStart|RespawnPoint|MapRegion", RegexOptions.IgnoreCase)),
        ("portes", new(@"BP_.*Door|Padlock|Portcullis|^BP_.*Gate", RegexOptions.IgnoreCase)),
        ("trajets", new(@"^AIPath|SplineFollower|BroomRace|RaceRing|Path_C$|TrainTrack", RegexOptions.IgnoreCase)),
        ("points", new(@"^(NamedPoint|TargetPoint|BeaconLocation|PerceptionPoint|LinkActor|Note)", RegexOptions.IgnoreCase)),
        ("zones", new(@"^Trigger|^BP_Trigger|^InsideVolume|ZoneVolume|WalkSpeedVolume|^BP_.*Volume|^CameraBlockingVolume|^BlockingVolume|^PhysicsVolume|^KillZ|^DynamicObjectVolume|TetherVolume", RegexOptions.IgnoreCase)),
    ];
    private static readonly Regex Papier = new("PaperPopulation|BooksPaper|_Chest_?[A-Z]?_?Drawers", RegexOptions.IgnoreCase); // decors, malgre leur nom

    public static string Genre(string classe) => Papier.IsMatch(classe) ? "" : Genres.FirstOrDefault(g => g.Motif.IsMatch(classe)).Genre ?? "";

    public static void Lire(UObject acteur, string cle, string classe, USceneComponent racine, FTransform pose, IEnumerable<USceneComponent> composants, Contenu sortie)
    {
        var genre = Genre(classe);
        var liste = composants as ICollection<USceneComponent> ?? composants.ToList();
        if (genre != "")
        {
            var trajet = genre == "trajets" ? liste.Select(c => (C: c, P: Trajet(c))).FirstOrDefault(x => x.P.Length > 0) : default;
            if (trajet.P is { Length: > 0 }) sortie.Reperes.Add(new Repere(cle, classe, genre, "", Niveau.EnMonde(trajet.C), trajet.P));
            else sortie.Reperes.Add(new Repere(cle, classe, genre, Info(acteur), pose, genre == "zones" || genre == "creatures" || genre == "ennemis" || genre == "missions" ? Volume(racine, classe) : []));
        }
        foreach (var c in liste)
        {
            var type = c.Class?.Name.Text ?? c.ExportType;
            if (c is ULightComponent l && l is not UDirectionalLightComponent && c.GetOrDefault("bVisible", true) && c.GetOrDefault("bAffectsWorld", true))
            {
                var k = l.LightColor;
                var chaud = l.bUseTemperature ? Chaleur(l.Temperature) : (R: 1f, V: 1f, B: 1f);
                var sorte = type.Contains("Spot") ? 1f : type.Contains("Rect") ? 2f : 0f;
                sortie.Reperes.Add(new Repere(cle, classe, "lumieres", type, Niveau.EnMonde(c), [4, sorte, c.GetOrDefault("AttenuationRadius", 1000f), sorte == 1 ? c.GetOrDefault("OuterConeAngle", 44f) : 0, k.R / 255f * chaud.R, k.G / 255f * chaud.V, k.B / 255f * chaud.B, l.Intensity]));
            }
            else if (type is "AkComponent" or "WorldFXAudioComponent")
            {
                var son = Lien(c, "AkAudioEvent", "AudioEvent");
                if (son != "" || classe.StartsWith("Ak") || type != "AkComponent") sortie.Reperes.Add(new Repere(cle, classe, "sons", son, Niveau.EnMonde(c), []));
            }
            else if (type is "NiagaraComponent" or "ParticleSystemComponent" or "WorldFXComponent" or "WorldFXPresetComponent")
            {
                var effet = Lien(c, "Asset", "Template", "WorldFX", "Preset", "FX");
                if (effet != "" || !classe.StartsWith("BP_")) sortie.Reperes.Add(new Repere(cle, classe, "effets", effet, Niveau.EnMonde(c), []));
            }
        }
    }

    private static readonly Regex Nom = new(@"(Name|ID|Tag|Species|CreatureType|EnemyType|Mission|Region|Conversation|LockLevel)$");

    /// <summary>Premiere propriete qui nomme l'objet, s'il y en a une.</summary>
    private static string Info(UObject a)
    {
        foreach (var p in a.Properties.Where(p => Nom.IsMatch(p.Name.Text)))
        {
            var v = p.Tag?.GenericValue switch { FName n => n.Text, string t => t, FStructFallback s when s.TryGetValue(out FName l, "RowName", "Name", "SpawnID", "MissionID") => l.Text, _ => null };
            if (!string.IsNullOrWhiteSpace(v) && v != "None") return v;
        }
        return "";
    }

    /// <summary>Couleur d'une temperature en kelvins : une bougie est a 1900, le jour a 6500.</summary>
    private static (float R, float V, float B) Chaleur(float k)
    {
        var t = Math.Clamp(k, 1000, 15000) / 100;
        var r = t <= 66 ? 255 : 329.7f * MathF.Pow(t - 60, -.1332f);
        var v = t <= 66 ? 99.47f * MathF.Log(t) - 161.12f : 288.12f * MathF.Pow(t - 60, -.0755f);
        var b = t >= 66 ? 255 : t <= 19 ? 0 : 138.52f * MathF.Log(t - 10) - 305.04f;
        return (Math.Clamp(r, 0, 255) / 255, Math.Clamp(v, 0, 255) / 255, Math.Clamp(b, 0, 255) / 255);
    }

    private static float[] Volume(USceneComponent c, string classe)
    {
        var declencheur = classe.StartsWith("Trigger") ? 40f : 32f; // tailles par defaut du moteur
        switch (c.Class?.Name.Text ?? c.ExportType)
        {
            case "BoxComponent": var e = c.GetOrDefault("BoxExtent", new FVector(declencheur, declencheur, declencheur)); return [1, 0, 0, 0, e.X, e.Y, e.Z];
            case "SphereComponent": return [2, c.GetOrDefault("SphereRadius", declencheur)];
            case "CapsuleComponent": return [3, c.GetOrDefault("CapsuleRadius", declencheur), c.GetOrDefault("CapsuleHalfHeight", declencheur * 2)];
        }
        if (c is not UBrushComponent b || b.GetBodySetup() is not { AggGeom: { } g }) return [];
        var points = g.ConvexElems.SelectMany(x => x.VertexData).ToList();
        if (points.Count == 0) return [];
        var (mi, ma) = (points[0], points[0]);
        foreach (var p in points) { mi = new FVector(MathF.Min(mi.X, p.X), MathF.Min(mi.Y, p.Y), MathF.Min(mi.Z, p.Z)); ma = new FVector(MathF.Max(ma.X, p.X), MathF.Max(ma.Y, p.Y), MathF.Max(ma.Z, p.Z)); }
        return [1, (mi.X + ma.X) / 2, (mi.Y + ma.Y) / 2, (mi.Z + ma.Z) / 2, (ma.X - mi.X) / 2, (ma.Y - mi.Y) / 2, (ma.Z - mi.Z) / 2];
    }

    private static float[] Trajet(USceneComponent c)
    {
        if (!(c.Class?.Name.Text ?? c.ExportType).Contains("Spline") && c.Class?.Name.Text != "PathComponent") return [];
        var sortie = new List<float> { 5 };
        if (c.TryGetValue(out FStructFallback courbes, "SplineCurves") && courbes.TryGetValue(out FStructFallback position, "Position"))
            foreach (var p in Points(position)) { sortie.Add(p.X); sortie.Add(p.Y); sortie.Add(p.Z); }
        return sortie.Count >= 7 ? [.. sortie] : [];
    }

    /// <summary>Chemin de la ressource citee par une propriete, directement ou au sein d'une structure (prereglage d'effet).</summary>
    private static string Lien(IPropertyHolder porteur, params string[] noms)
    {
        foreach (var nom in noms)
            foreach (var p in porteur.Properties)
            {
                if (p.Name.Text != nom) continue;
                if (p.Tag?.GenericValue is FPackageIndex i) { if (i.IsNull) continue; return Jeu.CheminAsset(i); }
                if (p.Tag?.GenericValue is not FScriptStruct { StructType: FStructFallback s }) continue;
                foreach (var q in s.Properties) if (q.Tag?.GenericValue is FPackageIndex j && !j.IsNull) return Jeu.CheminAsset(j);
            }
        return "";
    }

    private static IEnumerable<FVector> Points(FStructFallback position)
    {
        if (position.Properties.FirstOrDefault(p => p.Name.Text == "Points")?.Tag?.GetValue(typeof(object)) is not UScriptArray points) yield break;
        foreach (var p in points.Properties)
            switch ((p.GenericValue as FScriptStruct)?.StructType)
            {
                case FStructFallback f when f.TryGetValue(out FVector v, "OutVal"): yield return v; break;
                case { } autre when autre.GetType().GetField("OutVal")?.GetValue(autre) is FVector v: yield return v; break;
            }
    }
}
