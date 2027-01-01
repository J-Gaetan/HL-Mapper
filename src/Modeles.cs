using System.Text;
using System.Text.Json;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Engine;
using CUE4Parse.UE4.Assets.Exports.StaticMesh;
using CUE4Parse_Conversion.Dto;
using CUE4Parse_Conversion.Options;

namespace HLExtracteur;

/// <summary>Convertit les modeles pour l'affichage, une seule fois : ensuite ils viennent du cache.</summary>
public sealed class Modeles(Jeu jeu)
{
    public const int Details = 3;

    /// <summary>Le modele au niveau de detail voulu, ou au plus proche qui existe.</summary>
    public byte[] Lire(string chemin, int detail)
    {
        if (Perso.Est(chemin)) { var f = jeu.Perso.Lire(chemin).Forme; return f.Octets(); } // deja en memoire, et il peut changer
        var c = jeu.CoffreModeles;
        if (c.Lire(chemin) is { Length: 1 } n)
        {
            if (n[0] == 0) throw new Probleme("Ce modele n'a pas de geometrie.");
            if (c.Lire($"{chemin}|{Math.Min(detail, n[0] - 1)}") is { } garde) return garde;
        }
        List<Forme> formes;
        try { try { formes = Formes(jeu, chemin, Details); } catch (IOException) { formes = Formes(jeu, chemin, Details); } }
        catch (InvalidDataException) { c.Ecrire(chemin, [0]); throw; }
        var octets = formes.Select((f, d) => f.Octets(null, d, formes.Count, formes[0].Boite())).ToList(); // meme boite pour tous : un objet ne change pas de taille en s'approchant
        for (var d = 0; d < octets.Count; d++) c.Ecrire($"{chemin}|{d}", octets[d]);
        c.Ecrire(chemin, [(byte) octets.Count]);
        return octets[Math.Min(detail, octets.Count - 1)];
    }

    /// <summary>Les niveaux de detail d'un modele, du plus fin au plus leger.</summary>
    public static List<Forme> Formes(Jeu jeu, string chemin, int combien)
    {
        if (Perso.Est(chemin)) return [jeu.Perso.Lire(chemin).Forme];
        var objet = jeu.Objet(chemin);
        switch (objet)
        {
            case UStaticMesh mesh:
            {
                using var dto = new StaticMeshDto(mesh, combien > 1 ? EMeshQuality.All : EMeshQuality.Highest);
                return Tous(dto.LODs.Count, d => Forme.De(dto, d), combien);
            }
            case USkinnedAsset peau:
            {
                using var dto = new SkeletalMeshDto(peau, combien > 1 ? EMeshQuality.All : EMeshQuality.Highest, default, false);
                return Tous(dto.LODs.Count, d => Forme.De(dto, d), combien);
            }
            default: throw new Probleme(objet is null ? $"Modele introuvable : {chemin}" : "Ce fichier n'est pas un modele.");
        }
    }

    private static List<Forme> Tous(int n, Func<int, Forme> faire, int combien)
    {
        var l = new List<Forme> { faire(0) };
        for (var d = 1; d < Math.Min(n, combien); d++)
        {
            Forme f;
            try { f = faire(d); } catch (InvalidDataException) { break; }
            if (f.Indices.Length < l[^1].Indices.Length * .85f) l.Add(f); // un niveau presque identique n'apporte rien
        }
        return l;
    }

    public byte[] Collision(string chemin)
    {
        if (Perso.Est(chemin)) return jeu.Perso.Lire(chemin).Forme.Octets(new { genre = "precise" }); // en jeu, on marche sur le modele lui-meme
        if (jeu.CoffreModeles.Lire("x|" + chemin) is { } garde) return garde;
        var (forme, genre) = jeu.Objet(chemin) is UStaticMesh mesh ? Collisions.De(mesh) : (null, "aucune");
        var octets = (forme ?? new Forme()).Octets(new { genre });
        jeu.CoffreModeles.Ecrire("x|" + chemin, octets);
        return octets;
    }

    /// <summary>Sol ou courbe, propre a un endroit du monde.</summary>
    public byte[] Unique(string id, Func<Forme> creer)
    {
        if (jeu.CoffreModeles.Lire("u|" + id) is { } garde) return garde;
        var octets = creer().Octets();
        jeu.CoffreModeles.Ecrire("u|" + id, octets);
        return octets;
    }
}
