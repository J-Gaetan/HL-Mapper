using System.Collections.Concurrent;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Animation;
using CUE4Parse.UE4.Assets.Exports.Component;
using CUE4Parse.UE4.Assets.Exports.SkeletalMesh;
using CUE4Parse.UE4.Assets.Exports.StaticMesh;
using CUE4Parse.UE4.Objects.Core.Math;
using CUE4Parse.UE4.Objects.UObject;

namespace HLExtracteur;

/// <summary>
/// Un modele porte des points d'accroche nommes : les bougies d'un chandelier, la flamme d'une torche, le balancier d'une horloge.
/// Ce qui s'y accroche est place par rapport a ce point, et non par rapport au pied du modele.
/// </summary>
public static class Accroches
{
    private static readonly ConcurrentDictionary<string, Dictionary<string, FTransform>> Connues = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Point d'accroche de ce nom, dans le repere du composant qui porte le modele. Null : il n'y en a pas, et le jeu prend alors le composant lui-meme.</summary>
    public static FTransform? Trouver(UObject porteur, string nom)
    {
        if ((!porteur.TryGetValue(out FPackageIndex modele, "SkeletalMesh", "SkinnedAsset") || modele.IsNull) && (!porteur.TryGetValue(out modele, "StaticMesh") || modele.IsNull)) return null;
        return Connues.GetOrAdd(Jeu.CheminAsset(modele), c => Lire(c, modele)).TryGetValue(nom, out var t) ? t : null;
    }

    private static Dictionary<string, FTransform> Lire(string chemin, FPackageIndex modele)
    {
        var d = new Dictionary<string, FTransform>(StringComparer.OrdinalIgnoreCase);
        try
        {
            switch (modele.Load())
            {
                case UStaticMesh m:
                    foreach (var p in m.Sockets)
                        if (p?.Load() is UStaticMeshSocket s) d.TryAdd(s.SocketName.Text, new FTransform(s.RelativeRotation, s.RelativeLocation, s.RelativeScale));
                    break;
                case USkeletalMesh m:
                    var os = new Dictionary<string, FTransform>(StringComparer.OrdinalIgnoreCase);
                    var (infos, poses) = (m.ReferenceSkeleton.FinalRefBoneInfo, m.ReferenceSkeleton.FinalRefBonePose);
                    var mondes = new FTransform[infos.Length];
                    for (var i = 0; i < infos.Length; i++)
                    {
                        mondes[i] = infos[i].ParentIndex is >= 0 and var q && q < i ? Niveau.Fois(poses[i], mondes[q]) : poses[i];
                        os.TryAdd(infos[i].Name.Text, mondes[i]);
                    }
                    // Le modele peut avoir ses propres accroches ; sinon ce sont celles de son squelette, puis les os eux-memes.
                    foreach (var p in m.Sockets.Concat(m.Skeleton.Load() is USkeleton k ? k.Sockets : []))
                        if (p?.Load() is USkeletalMeshSocket s && os.TryGetValue(s.BoneName.Text, out var o)) d.TryAdd(s.SocketName.Text, Niveau.Fois(new FTransform(s.RelativeRotation, s.RelativeLocation, s.RelativeScale), o));
                    foreach (var (n, t) in os) d.TryAdd(n, t);
                    break;
            }
        }
        catch (Exception e) { Serilog.Log.Warning(e, "Accroches illisibles : {Chemin}", chemin); }
        return d;
    }
}
