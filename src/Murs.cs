using System.Text.RegularExpressions;
using CUE4Parse.UE4.Objects.Core.Math;

namespace HLExtracteur;

/// <summary>
/// Murs invisibles que le jeu pose autour de ses meubles, a part d'eux : quand on deplace ou masque une table de la Grande Salle,
/// le sien resterait en place et bloquerait les joueurs. On retrouve ici ceux que recouvraient les objets retires.
/// </summary>
public sealed class Murs(Jeu jeu, Repertoire rep)
{
    private const float Part = .3f;            // part du mur, vue de dessus, que les objets retires doivent couvrir
    private const float Vaste = 4_000_000;     // au dela de 400 m2, le volume est celui d'une salle, pas d'un meuble
    private const float Marge = 15;

    private static readonly Regex Nomme = new(@"^(Collision_(Box|Capsule|Sphere|Cylinder)|InvisibleWall|BlockingVolume)", RegexOptions.IgnoreCase);

    /// <summary>Un volume dans le monde : repere, milieu et demi-tailles dans ce repere, et hauteurs du bas et du haut.</summary>
    private sealed record Volume(FTransform Monde, FVector Centre, FVector Demi, FVector Milieu, FVector Droit)
    {
        public float Bas => Milieu.Z - Droit.Z;
        public float Haut => Milieu.Z + Droit.Z;
        public static Volume De(FTransform t, Emprise e) { var (m, d) = e.Dans(t); return new Volume(t, e.Centre, e.Demi, m, d); }

        /// <summary>Le point est-il au-dessus ou au-dessous du volume, vu de dessus ?</summary>
        public bool Couvre(float x, float y)
        {
            if (MathF.Abs(x - Milieu.X) > Droit.X + Marge || MathF.Abs(y - Milieu.Y) > Droit.Y + Marge) return false;
            if (MathF.Abs(Monde.Rotation.RotateVector(new FVector(0, 0, 1)).Z) < .95f) return true; // penche : le volume droit suffit
            var p = Monde.Rotation.UnrotateVector(new FVector(x, y, Monde.Translation.Z) - Monde.Translation);
            var (ex, ey) = (MathF.Max(1e-4f, MathF.Abs(Monde.Scale3D.X)), MathF.Max(1e-4f, MathF.Abs(Monde.Scale3D.Y)));
            return MathF.Abs(p.X / Monde.Scale3D.X - Centre.X) <= Demi.X + Marge / ex && MathF.Abs(p.Y / Monde.Scale3D.Y - Centre.Y) <= Demi.Y + Marge / ey;
        }
    }

    private static Emprise? Forme(float[] f) => f switch
    {
        [1, var x, var y, var z, var a, var b, var c] => new Emprise(new FVector(x, y, z), new FVector(a, b, c)),
        [2, var r] => new Emprise(new FVector(0, 0, 0), new FVector(r, r, r)),
        [3, var r, var h] => new Emprise(new FVector(0, 0, 0), new FVector(r, r, h)),
        _ => null,
    };

    private static bool EstMur(Piece p) => p.Bloque && (p.Classe.StartsWith("BP_GlassWaller", StringComparison.Ordinal) || !p.Visible && p.Classe == "StaticMeshActor" && p.CheminMesh.StartsWith("/Engine/BasicShapes/", StringComparison.Ordinal));

    /// <summary>Cles des murs invisibles a retirer avec ces objets du jeu.</summary>
    public List<string> Sous(IReadOnlyCollection<string> cles)
    {
        var parNiveau = cles.Where(c => c.Contains(':')).GroupBy(c => c[..c.IndexOf(':')], StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToHashSet(StringComparer.Ordinal), StringComparer.OrdinalIgnoreCase);
        var siens = rep.Niveaux.Values.Where(f => parNiveau.ContainsKey(Repertoire.NomCourt(f.Chemin))).ToList();
        var retires = new List<Volume>();
        var cartes = new HashSet<string>();
        foreach (var f in siens)
        {
            if (Lire(f) is not { } c) continue;
            var (pose, carte) = rep.Placer(f.Chemin);
            var pris = parNiveau[Repertoire.NomCourt(f.Chemin)];
            var avant = retires.Count;
            foreach (var p in c.Objets.Where(p => pris.Contains(p.Cle)).Concat(c.Morceaux.Where(p => pris.Contains(p.Parent))))
            {
                if (EstMur(p) || jeu.Emprise(p.CheminMesh) is not { } e) continue;
                var v = Volume.De(Niveau.Fois(p.Monde, pose), e);
                if (v.Droit.X * v.Droit.Y * 4 <= Vaste) retires.Add(v);
            }
            if (retires.Count > avant) cartes.Add(carte);
        }
        if (retires.Count == 0) return [];

        const float cote = Repertoire.Case;
        var cases = retires.ToLookup(v => (X: (int) MathF.Floor(v.Milieu.X / cote), Y: (int) MathF.Floor(v.Milieu.Y / cote)));
        var voisins = new Dictionary<string, Fiche>(StringComparer.OrdinalIgnoreCase);
        foreach (var carte in cartes)
            foreach (var k in cases.Take(500))
                foreach (var f in rep.Autour((k.Key.X + .5f) * cote, (k.Key.Y + .5f) * cote, cote, carte)) voisins.TryAdd(f.Chemin, f);

        var sortie = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in voisins.Values)
        {
            if (rep.EstGrotte(f.Chemin) && !siens.Contains(f) || Lire(f) is not { } c) continue;
            var pose = rep.Placer(f.Chemin).Pose;
            foreach (var r in c.Reperes)
                if (r.Genre == "zones" && (r.Classe == "BlockingVolume" || Nomme.IsMatch(r.Cle[(r.Cle.IndexOf(':') + 1)..])) && Forme(r.Forme) is { } e && Recouvert(Volume.De(Niveau.Fois(r.Monde, pose), e))) sortie.Add(r.Cle);
            foreach (var p in c.Objets)
                if (EstMur(p) && jeu.Emprise(p.CheminMesh) is { } e && Recouvert(Volume.De(Niveau.Fois(p.Monde, pose), e))) sortie.Add(p.Cle);
        }
        sortie.ExceptWith(cles);
        return [.. sortie.Order(StringComparer.Ordinal)];

        bool Recouvert(Volume mur)
        {
            if (MathF.Max(mur.Droit.X, mur.Droit.Y) > Emprise.Limite) return false;
            var haut = MathF.Min(60, .3f * (mur.Haut - mur.Bas));
            var (cx, cy) = ((int) MathF.Floor(mur.Milieu.X / cote), (int) MathF.Floor(mur.Milieu.Y / cote));
            var pres = new List<Volume>();
            for (var i = -1; i <= 1; i++)
                for (var j = -1; j <= 1; j++)
                    foreach (var v in cases[(cx + i, cy + j)])
                        if (MathF.Abs(v.Milieu.X - mur.Milieu.X) <= v.Droit.X + mur.Droit.X && MathF.Abs(v.Milieu.Y - mur.Milieu.Y) <= v.Droit.Y + mur.Droit.Y
                            && MathF.Min(v.Haut, mur.Haut) - MathF.Max(v.Bas, mur.Bas) >= haut) pres.Add(v);
            if (pres.Count == 0) return false;
            const int n = 11;
            var dedans = 0;
            for (var i = 0; i < n; i++)
                for (var j = 0; j < n; j++)
                {
                    var p = mur.Monde.TransformPosition(mur.Centre + new FVector(mur.Demi.X * ((i + .5f) / n * 2 - 1), mur.Demi.Y * ((j + .5f) / n * 2 - 1), 0));
                    if (pres.Any(v => v.Couvre(p.X, p.Y))) dedans++;
                }
            return dedans >= Part * n * n;
        }
    }

    private Contenu? Lire(Fiche f)
    {
        try { return jeu.Contenu(f.Chemin); }
        catch (Exception e) { Serilog.Log.Warning(e, "Niveau illisible : {Chemin}", f.Chemin); return null; }
    }
}
