using System.Text.RegularExpressions;
using CUE4Parse.UE4.Assets.Exports.SkeletalMesh;
using CUE4Parse.UE4.Objects.Core.Math;

namespace HLExtracteur;

/// <summary>
/// Compose l'apparence d'un personnage pour l'editeur. Le jeu a un corps entier pour les plus connus ;
/// pour les autres on assemble leur tete, une tenue et une coiffure de leur genre, tous poses sur le meme squelette.
/// </summary>
public class Figures(List<string> squelettes, Jeu jeu)
{
    private static readonly Regex Variante = new("Dynamics|Sitting|Injured|_Cape_|Jacket_Master|clothjoint|Headless_Master|_Boggart", RegexOptions.IgnoreCase);
    private static readonly string[] CheveuxF = ["StuHair13_Loose_LowBun_Master", "StuHair02_ShortBun_Master", "StuHair08_Curly_Master", "STUHair28_MidWavy_Master", "StuHair11_UpBun_Master", "StuHair05_PulledBackBangs_LowBun_Master"];
    private static readonly string[] CheveuxM = ["StuHair01_Flippy_Master", "StuHair02_Georgie_Master", "StuHair04_Curly_Master", "StuHair07_ColinFarrell_Master", "StuHair08_ShortSlick_Master", "STUHair30_MopTop_Master"];
    private readonly List<string> _humains = squelettes.Where(c => c.Contains("/Characters/Human/", StringComparison.OrdinalIgnoreCase)).ToList();

    private static string Fichier(string c) => c[(c.LastIndexOf('.') + 1)..];
    private string? Le(IEnumerable<string> ou, string fin) => ou.FirstOrDefault(c => Fichier(c).EndsWith(fin, StringComparison.OrdinalIgnoreCase));

    /// <param name="corps">Age (Y, A, O) puis sexe (F, M).</param>
    /// <param name="tenue">E eleve, H habitant, V vendeur, O officiel.</param>
    public (List<string> Modeles, float[]? Tete, bool Exact) Composer(string id, string corps, string tenue)
    {
        var nom = Regex.Replace(id, "_(Young|NoGloves_Look)$", "");
        string? Mieux(string dossier) => _humains.Where(c => c.Contains(dossier, StringComparison.OrdinalIgnoreCase) && c.Contains(nom, StringComparison.OrdinalIgnoreCase))
            .OrderBy(c => Variante.IsMatch(Fichier(c)) ? 1 : 0).ThenBy(c => Fichier(c).Length).FirstOrDefault();

        if (Mieux("/OneOff/") is { } entier) return ([entier], null, true);
        var f = corps.EndsWith('F');
        var age = corps[0] switch { 'Y' => "Young", 'O' => "Old", _ => "Adult" };
        var tete = Mieux("/Heads/") ?? Le(_humains, $"SK_{age}_{(f ? "F" : "M")}_Head_Master") ?? Le(_humains, f ? "SK_NPC_F_Head_Master" : "SK_NPC_Adult_M_Head_Master") ?? Le(_humains, f ? "SK_Young_F_Head_Master" : "SK_Young_M_Head_Master");
        var habit = (f, tenue, corps[0]) switch
        {
            (true, "E", _) => "F_CMBH_StuUni03_Master", (false, "E", _) => "M_CMBH_StuUni03_Robed_Master",
            (true, "V", _) => "F_CMBH_VendorGigot_Master", (false, "V", _) => "M_CMBH_Merchant_Master",
            (true, "O", _) => "F_CMBH_ConstableUniform_SK_HUM_F_Body", (false, "O", _) => "M_CMBH_ConstableUniform_master",
            (true, _, 'O') => "F_CMBH_OldBodice_Master", (false, _, 'O') => "M_CMBH_OldNoble_Master",
            (true, _, _) => "F_CMBH_SocialWitch_Master", _ => "M_CMBH_TownWarlock_Master",
        };
        var choix = f ? CheveuxF : CheveuxM;
        var tirage = 0; foreach (var c in nom) tirage = (tirage * 31 + c) & 0xffff; // toujours la meme coiffure pour la meme personne
        var os = tete is null ? null : OsTete(tete);
        var cheveux = os is null ? null : Le(_humains, choix[tirage % choix.Length]); // les coiffures sont centrees sur l'os de la tete
        return (new[] { Le(_humains, habit), tete, cheveux }.OfType<string>().ToList(), cheveux is null ? null : os, false);
    }

    /// <summary>Place de l'os de la tete, dans le repere du modele.</summary>
    private float[]? OsTete(string modele)
    {
        try
        {
            if (jeu.Objet(modele) is not USkeletalMesh sk) return null;
            var (os, poses) = (sk.ReferenceSkeleton.FinalRefBoneInfo, sk.ReferenceSkeleton.FinalRefBonePose);
            var i = Array.FindIndex(os, o => o.Name.Text.Equals("head", StringComparison.OrdinalIgnoreCase));
            if (i < 0) return null;
            var p = FVector.ZeroVector;
            for (; i >= 0; i = os[i].ParentIndex) p = poses[i].TransformPosition(p);
            return [p.X, p.Y, p.Z];
        }
        catch (Exception e) { Serilog.Log.Warning(e, "Squelette illisible : {Chemin}", modele); return null; }
    }
}
