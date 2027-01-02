using System.Text;

namespace HLExtracteur;

/// <summary>Les modeles du jeu portent des noms anglais. Ici, on les cherche en francais : « tonneau » trouve barrel. Un point apres un mot anglais : lui seul, pas ceux qui commencent ainsi.</summary>
public static class Mots
{
    private const string Liste = """
        tonneau tonnelet barrique fut: barrel keg cask.
        caisse cageot: crate box
        boite coffret: box case.
        coffre: chest. trunk
        malle valise bagage: trunk suitcase luggage
        panier corbeille: basket
        sac sacoche besace: bag sack satchel
        seau: bucket pail.
        bouteille flacon fiole: bottle flask vial phial
        verre: glass
        vase urne: vase urn
        pot pots: pot jar planter
        bocal: jar
        chaudron marmite: cauldron
        casserole poele: pan pot
        assiette plat: plate dish platter
        bol saladier: bowl
        tasse gobelet chope: cup mug goblet tankard
        couteau: knife
        cuillere louche: spoon ladle
        fourchette fourche: fork pitchfork
        porte portail: door gate
        portique arche arcade: arch archway
        grille barreau: grate gate grille bar
        fenetre vitre vitrail: window glass stainedglass
        volet: shutter
        mur muret muraille rempart: wall
        sol plancher parquet: floor
        plafond: ceiling
        toit toiture tuile: roof tile
        cheminee foyer atre: chimney fireplace
        escalier marche: stair step
        echelle: ladder
        rampe balustrade rambarde garde-corps: railing balustrade banister
        colonne pilier poteau: column pillar post.
        poutre charpente: beam truss
        tour tourelle: tower turret
        maison chaumiere cabane hutte: house cottage hut shack. cabin.
        boutique magasin echoppe: shop store
        etal stand marche: stall market stand
        auvent: awning canopy
        tente: tent
        pont passerelle: bridge
        puits: well
        fontaine: fountain
        moulin: mill windmill
        grange: barn.
        quai ponton: dock. pier.
        cour: courtyard
        cloture barriere palissade: fence barrier palisade
        haie: hedge
        table: table
        bureau pupitre: desk
        chaise: chair
        fauteuil: armchair chair
        tabouret: stool
        banc: bench
        canape divan sofa: sofa couch settee
        lit: bed
        armoire placard buffet: wardrobe cabinet cupboard armoire
        commode tiroir: dresser drawer
        etagere bibliotheque rayonnage: shelf bookcase bookshelf library
        livre grimoire bouquin: book tome
        parchemin papier feuille: parchment scroll paper leaf
        plume: quill feather
        encre encrier: ink inkwell
        lettre enveloppe: letter envelope
        journal: newspaper
        carte: map card.
        tableau peinture portrait: painting picture portrait
        cadre: frame picture
        affiche: poster
        enseigne panneau ecriteau: sign signpost board
        ardoise: chalkboard slate
        miroir glace: mirror
        rideau tenture: curtain drape
        tapis moquette: rug carpet
        coussin oreiller: cushion pillow
        couverture: blanket
        nappe: tablecloth
        tapisserie: tapestry
        drapeau banniere fanion etendard: flag banner pennant
        tissu etoffe toile: cloth fabric canvas
        lampe lanterne: lamp lantern light.
        tonnerre orage: thunder storm
        lustre: chandelier
        bougie chandelle cierge: candle
        bougeoir chandelier candelabre: candlestick candelabra candleholder chandelier
        torche flambeau: torch sconce
        applique: sconce
        reverbere lampadaire: streetlamp lamppost lamp
        brasero: brazier
        feu flamme: fire flame
        fumee: smoke
        vapeur: steam
        brume brouillard: fog mist
        poussiere: dust
        etincelle: spark
        eclair foudre: lightning
        neige: snow
        glace: ice mirror
        pluie: rain
        explosion: explosion burst
        bulle: bubble
        eau: water
        horloge pendule montre: clock watch
        cloche: bell.
        roue: wheel
        charrette chariot charrue: cart wagon plough
        caleche carrosse: carriage coach.
        bateau barque navire: boat ship
        train locomotive: train
        balai: broom
        baguette: wand.
        chapeau: hat
        epee sabre: sword
        bouclier: shield
        armure: armor armour
        hache: axe
        marteau: hammer
        enclume: anvil
        outil: tool
        pelle: shovel spade
        rateau: rake
        corde cordage: rope
        chaine: chain
        cage: cage
        cadenas serrure verrou: lock padlock
        cle clef: key
        statue sculpture: statue sculpture
        buste: bust
        gargouille: gargoyle
        tombe stele: grave tombstone headstone
        cercueil: coffin
        crane squelette: skull skeleton
        ossement: bone
        rocher roche: rock boulder cliff
        pierre caillou galet: stone pebble rock
        falaise: cliff
        brique: brick
        pave: cobble paver
        bois: wood plank
        planche: plank board
        buche rondin: log
        metal: metal iron steel brass
        acier: steel
        fer: iron metal
        laiton bronze cuivre: brass bronze copper
        or dore doree: gold gilded
        argent: silver
        marbre: marble
        cuir: leather
        arbre: tree
        sapin epicea pin: pine fir spruce
        chene: oak
        bouleau: birch
        saule: willow
        souche: stump
        branche: branch
        racine: root
        buisson arbuste: bush shrub
        herbe gazon pelouse: grass
        fougere: fern
        fleur: flower
        rose rosier: rose
        lierre vigne: ivy vine
        mousse: moss
        champignon: mushroom fungus toadstool
        roseau jonc: reed bulrush
        plante: plant
        citrouille courge: pumpkin gourd
        pomme: apple
        fruit: fruit
        legume: vegetable
        carotte: carrot
        chou: cabbage
        pain miche: bread loaf
        fromage: cheese
        gateau tarte: cake pie tart
        viande jambon: meat ham
        poisson: fish
        bonbon sucrerie friandise: candy sweet
        nourriture repas: food
        biere: beer ale
        potion: potion
        ballon: ball balloon
        jouet: toy
        echiquier echec: chess
        telescope lunette: telescope
        globe mappemonde: globe
        balance: scale balance
        instrument: instrument
        piano: piano
        guitare violon harpe: guitar violin harp
        tambour: drum
        oiseau: bird
        hibou chouette: owl
        chat: cat
        chien: dog
        cheval: horse
        dragon: dragon
        hippogriffe: hippogriff
        licorne: unicorn
        araignee: spider
        loup: wolf
        rat souris: rat mouse
        crapaud grenouille: toad frog
        serpent: snake serpent
        foin paille botte: hay straw
        nid: nest
        toile: web canvas cobweb
        tas pile: pile stack heap
        debris gravats: debris rubble
        casse cassee brise brisee ruine: broken ruin damaged
        vieux vieille ancien ancienne: old ancient
        petit petite: small
        grand grande gros grosse: large big lg
        rond ronde: round circular
        rouge: red
        bleu bleue: blue
        vert verte: green
        jaune: yellow
        noir noire: black
        blanc blanche: white
        four fourneau poele: oven furnace stove
        comptoir bar: counter bar
        oeuf: egg
        gemme cristal joyau bijou: gem crystal jewel
        tuyau tuyauterie: pipe
        gouttiere: gutter
        canon: cannon
        cible: target
        mannequin: mannequin dummy
        robe cape: robe cloak
        chaussure botte: shoe boot
        epouvantail: scarecrow
        ruche: hive beehive
        auge abreuvoir: trough
        selle: saddle
        trophee coupe: trophy cup
        autel: altar
        trone: throne
        gobelin: goblin
        elfe: elf houseelf
        sorcier sorciere: wizard witch
        eleve etudiant: student
        fantome: ghost
        mandragore: mandrake
        niffleur: niffler
        sombral: thestral
        mooncalf boursouf: mooncalf puffskein
        vache: cow
        cochon porc: pig boar hog
        mouton: sheep
        poule coq: chicken hen rooster
        lapin: rabbit
        papillon: butterfly
        insecte: insect bug
        quidditch: quidditch
        poudlard: hogwarts hw
        pre-au-lard preaulard: hogsmeade hm
        gryffondor: gryffindor gryff
        serpentard: slytherin sly
        serdaigle: ravenclaw rav
        poufsouffle: hufflepuff huff
        """;

    /// <summary>Les lieux ont leurs propres noms : « cachots », « volière », « serres ».</summary>
    private const string Lieux = """
        bibliotheque: library
        cachot cachots donjon: dungeon
        serre serres: greenhouse
        voliere: owlery owl
        infirmerie: hospital
        cuisine cuisines: kitchen
        hall entree: entrance
        viaduc: viaduct
        cimetiere: cemetery graveyard
        foret: forest
        grotte caverne: cave cavern
        lac: lake
        gare: station
        classe: class
        bureau: office
        horloge: clock
        cloches cloche: bell.
        astronomie: astronomy
        quai port: harbor harbour dock.
        banque gringotts: gringotts bank vault
        trois-balais balais: 3broom broomstick
        tete-de-sanglier sanglier: hogshead
        honeydukes: honeyduke
        plumes: quill
        baguettes ollivander: ollivander wand.
        """;

    private static readonly Dictionary<string, string[]> Tous = Lire(Liste), DeLieu = Lire(Lieux);
    private static Dictionary<string, string[]> Lire(string t)
    {
        var d = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var l in t.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)) { var x = l.Split(':'); var vers = x[1].Split(' ', StringSplitOptions.RemoveEmptyEntries); foreach (var m in x[0].Split(' ', StringSplitOptions.RemoveEmptyEntries)) d[m] = d.TryGetValue(m, out var deja) ? [.. deja.Union(vers)] : vers; }
        return d;
    }

    /// <summary>Sans accent ni majuscule : « Épée » devient epee.</summary>
    public static string Nu(string m)
    {
        const string de = "àâäáãçéèêëîïíìñôöóòõùûüúÿ’", vers = "aaaaaceeeeiiiinooooouuuuy'"; var s = new StringBuilder(); // sans compter sur Windows : le resultat ne depend pas de ses reglages
        foreach (var c in m.Trim().ToLowerInvariant().Replace("œ", "oe")) { var i = de.IndexOf(c); s.Append(i < 0 ? c : vers[i]); } return s.ToString();
    }

    /// <summary>Les mots anglais d'un mot francais. Un mot en cours de frappe (« tonn ») prend ceux de tous les mots qui commencent ainsi, et on le cherche aussi tel quel.</summary>
    private static (string[] Vers, bool Entier) Vers(string mot, bool lieu)
    {
        var n = Nu(mot); foreach (var m in new[] { n, n.TrimEnd('s', 'x'), n.EndsWith("aux") ? n[..^3] + "al" : n }) { if (lieu && DeLieu.TryGetValue(m, out var v)) return (v, true); if (Tous.TryGetValue(m, out v)) return (v, true); }
        return n.Length < 4 ? ([], false) : ([.. (lieu ? DeLieu : Tous).Where(x => x.Key.StartsWith(n, StringComparison.Ordinal)).SelectMany(x => x.Value).Distinct()], false);
    }

    /// <summary>Un mot cherche : tel quel n'importe ou, ou l'un de ses mots anglais au debut d'un morceau du nom (« lit » trouve Bed_Large, pas Embedded).</summary>
    public readonly struct Mot(string texte, bool lieu = false)
    {
        private readonly string _texte = texte; private readonly (string[] Mots, bool Entier) _vers = Vers(texte, lieu);
        public bool Va(string chemin)
        {
            if (!_vers.Entier && chemin.Contains(_texte, StringComparison.OrdinalIgnoreCase)) return true;
            var nom = chemin.AsSpan(chemin.LastIndexOfAny(['.', '/']) + 1);
            foreach (var v0 in _vers.Mots)
                for (var (de, v, court) = (0, v0.TrimEnd('.'), v0.Length < 4 || v0[^1] == '.'); ;)
                {
                    var i = nom[de..].IndexOf(v, StringComparison.OrdinalIgnoreCase); if (i < 0) break; i += de;
                    var apres = i + v.Length; while (court && apres < nom.Length && apres < i + v.Length + 2 && (nom[apres] is 's' or 'e')) apres++; // « chat » ne trouve pas Cathedral, ni « cabane » Shackle
                    if ((!court || apres >= nom.Length || !char.IsLower(nom[apres])) && (i == 0 || !char.IsLetterOrDigit(nom[i - 1]) || char.IsLower(nom[i - 1]) && char.IsUpper(nom[i]) || char.IsUpper(nom[i - 1]) && char.IsUpper(nom[i]) && i + 1 < nom.Length && char.IsLower(nom[i + 1]))) return true;
                    de = i + 1;
                }
            return false;
        }
    }

    public static Mot[] Couper(string texte, bool lieu = false) => [.. texte.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(m => new Mot(m, lieu))];

    /// <summary>Le dictionnaire, pour la page : elle cherche elle-meme parmi les lieux.</summary>
    public static object PourLaPage() => new { mots = Tous, lieux = DeLieu };
}
