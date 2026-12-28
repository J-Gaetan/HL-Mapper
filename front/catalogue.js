// Ce qu'Arcane MP sait faire vivre : personnages, creatures, ennemis. Les identifiants sont ceux du jeu.

const C = '/Game/RiggedObjects/Characters/', K = C + 'Creatures/';
const sk = (c) => `${c}.${c.split('/').pop()}`;

// Identifiant, age et sexe (Y jeune, A adulte, O age ; F, M), tenue de l'apercu, nom affiche si l'identifiant ne se lit pas.
const lire = (texte) => texte.trim().split(/\s*\n\s*/).map((l) => { const [id, corps, tenue, ...nom] = l.split(' '); return { id, corps, tenue: tenue || 'H', nom: nom.join(' ') || id.replace(/_/g, ' ').replace(/([a-z])([A-Z])/g, '$1 $2').replace(/^Mac (?=[A-Z])/, 'Mac') }; });
export const PERSONNES = {
  Professeurs: lire(`AbrahamRonen OM P
    AesopSharp AM P
    BaiHowin AF P
    ChiyoKogawa AF P
    CuthbertBinns OM P
    DinahHecat OF P
    EleazarFig OM P
    MatildaWeasley AF P
    MirabelGarlick AF P
    MudiwaOnai AF P
    PhineasBlack AM P Phineas Nigellus Black
    SatyavatiShah YF P
    AgnesScriven OF P Agnes Scribner (bibliothèque)
    GladwinMoon AM P Gladwin Moon (concierge)
    NoreenBlainey AF P Noreen Blainey (infirmière)
    AesopSharp_Young AM O Aesop Sharp, jeune`),
  Élèves: lire(`AdelaideOakes YF E
    AmitKakkar YM E Amit Thakkar
    AndrewLarson YM E
    AnneSallow YF E
    ArthurSiggs YM E
    AstoriaCrickett YF E
    BennyStokes YM E
    CharlotteMorrison YF E
    ConstanceDagworth YF E
    CressidaBlume YF E
    DuncanHobhouse YM E
    EricNorthcott YM E
    EvangelineBardsley YF E
    EverettClopton YM E
    FrancisDoyle YM E
    GarrethWeasley YM E
    GertrudeWigley YF E
    GraceWaldegrave YF E Grace Pinch-Smedley
    HectorWeasley YM E
    HerbertFleming YM E
    HildaLoddington YF E
    ImeldaReyes YF E
    LawrenceDavies YM E
    LeanderPrewett YM E
    LenoraAbbott YF E Lenora Everleigh
    LucanBrattleby YM E
    MahendraKapoor YM E
    NatsaiOnai YF E
    NellieOggspire YF E
    NeridaRoberts YF E
    OminisGaunt YM E
    OwenWynn YM E
    PoppySweeting YF E
    PriscillaWakefield YF E
    SacharissaTugwood YF E
    SamanthaDale YF E
    SebastianSallow YM E
    SophroniaFranklin YF E
    VioletMcDowell YF E
    ZenobiaNoke YF E
    GenericGryffindorPrefectBoy YM E Préfet de Gryffondor
    GenericGryffindorPrefectGirl YF E Préfète de Gryffondor
    GenericHufflepuffPrefectBoy YM E Préfet de Poufsouffle
    GenericHufflepuffPrefectGirl YF E Préfète de Poufsouffle
    GenericRavenclawPrefectBoy YM E Préfet de Serdaigle
    GenericRavenclawPrefectGirl YF E Préfète de Serdaigle
    GenericSlytherinPrefectBoy YM E Préfet de Serpentard
    GenericSlytherinPrefectGirl YF E Préfète de Serpentard
    AesopSharpTeen YM E Aesop Sharp, élève
    Bully1 YM E Élève chahuteur 1
    Bully2 YM E Élève chahuteur 2`),
  Vendeurs: lire(`GerboldOllivander OM V
    Sirona AF V Sirona Ryan (Trois Balais)
    AlbieWeekes AM V Albie Weekes (balais)
    AugustusHill AM V Augustus Hill (Gaichiffon)
    CalliopeSnelling AF V
    CrispinDunn AM V
    FatimahLawang AF V
    JasperTrout AM V
    JalalSehmi AM V
    LeonaPeck AF V
    LeopoldBabcocke OM V
    PadraicHaggarty OM V
    PercivalPippin OM V Percival Pippin (potions)
    ThomasBrown AM V Thomas Brown (parchemins)
    TimothyTeasdale AM V Timothy Teasdale (Tomes et rouleaux)
    PriyaTreadwell AF V
    RohanPrakash AM V
    IndiraWolff AF V
    VENDORCauldronShop AM V Vendeur de chaudrons
    VENDORJokeShop AM V Vendeur de farces (Zonko)
    VENDORMusicShop AF V Vendeuse de musique
    VENDORQuillShop OF V Vendeuse de plumes
    VENDORSecondHandShop1 AM V Vendeur d'occasions
    VENDORTeaShop OF V Vendeuse du salon de thé`),
  Habitants: lire(`AgabusPhilbert OM H
    AgnesCoffey AF H
    AlexandraRicketts AF H
    AlfredLawley AM H
    AlmaHall AF H
    AltheaTwiddle OF H
    AnabelCalhoun AF H
    AnneThisbe AF H
    ArchieBickle YM H
    BernardNdiaye AM H
    BettyBowditch AF H
    CassandraMason OF H
    CassiusWillardsey AM H
    CillianHawksworth AM H
    ClaireBeaumont AF H
    ClementineWillardsey AF H
    CliffordCromwell AM H
    DaisyAbril AF H
    DorothyDencourt AF H
    EddieThistlewood OM H
    EdgarAdley AM H
    ErnieLark AM H
    EwartMacquod AM H
    FlorenceGreen OF H
    HansHoode AM H
    HelenThistlewood OF H
    HermenegildaNavarro AF H
    HubertGray AM H
    HyacinthOlivier AF H
    IskoAbril YM H
    JemimaCollins AF H
    JohannaBickle AF H
    LottieFeatherbottom AF H
    MarianneMoffett AF H
    NoraTreadwell AF H
    OttoDibble YM H
    PadraicHanks AM H
    PatrickRedding AM H
    PerditaStrix AF H
    PiersPemberton AM H
    RowlandOakes OM H
    RunoCalhoun AM H
    SolomonSallow AM H
    ThaddeusTravers AM H
    WigotSpitchwick AM H
    T3TownspersonFemale1 AF H Passante
    T3TownspersonMale1 AM H Passant`),
  'Officiels et autres': lire(`RuthSinger AF O Ruth Singer (Ministère)
    T2AuthorityFemale1 AF O Agente du Ministère 1
    T2AuthorityFemale2 AF O Agente du Ministère 2
    T2AuthorityMale1 AM O Agent du Ministère 1
    T2AuthorityMale2 AM O Agent du Ministère 2
    GeorgeOsric AM O George Osric (Ministère)
    HectorFawley AM O
    CarriageDriver AM O Cocher
    IgnatiaFlooTravel AF H Ignatia Wildsmith
    IsidoraBrother YM H Frère d'Isidora
    IsidoraMorganachFather AM H Père d'Isidora
    NiamhFitzgerald AF H
    PensieveStudent YM E Élève de la Pensine
    StudentVictim YM E Élève victime`),
  'Fantômes, elfes, objets': [
    { id: 'NearlyHeadlessNick', nom: 'Nick Quasi-Sans-Tête', corps: 'AM', tenue: 'H' },
    { id: 'T3HouseElfMale1', nom: 'Elfe de maison', modele: sk(K + 'Elves/OneOff/HouseElf_M_T3/SK_HouseElf_M_T3_Master') },
    { id: 'SortingHat', nom: 'Choixpeau magique', modele: sk('/Game/RiggedObjects/Props/SortingHat/SK_SortingHat'), fixe: true },
    { id: 'Howler', nom: 'Beuglante', modele: sk(K + 'Howler/SK_Howler'), fixe: true },
  ],
};

const bete = (id, nom, chemin, petit) => [{ id, nom, modele: sk(K + chemin) }, ...(petit ? [{ id: id + 'Offspring', nom: `${nom}, petit`, modele: sk(K + chemin.replace(/([^/]+)$/, 'Offspring/$1_Offspring')) }] : [])];
export const BETES = {
  'Créatures magiques': [
    ...bete('Niffler', 'Niffleur', 'Niffler/SK_Niffler', 1), ...bete('Kneazle', 'Fléreur', 'Cats/Kneazle/SK_Kneazle', 1), ...bete('Puffskein', 'Boursouf', 'Puffskein/SK_Puffskein', 1), ...bete('Mooncalf', 'Veaudelune', 'Mooncalf/SK_Mooncalf', 1),
    ...bete('Hippogriff', 'Hippogriffe', 'Hippogriff/SK_Hippogriff', 1), ...bete('Thestral', 'Sombral', 'Horses/Thestral/SK_Thestral', 1), ...bete('Unicorn', 'Licorne', 'Horses/Unicorn/SK_Unicorn', 1), ...bete('Graphorn', 'Graphorne', 'Graphorn/SK_Graphorn', 1),
    ...bete('Diricawl', 'Dirico', 'Birds/Diricawl/SK_Diricawl', 1), ...bete('Fwooper', 'Focifère', 'Birds/Fwooper/SK_Fwooper', 1), ...bete('Jobberknoll', 'Jobarbille', 'Birds/Jobberknoll/SK_Jobberknoll', 1), ...bete('GiantPurpleToad', 'Crapaud violet géant', 'Toads/GiantPurpleToad/SK_GiantPurpleToad', 1), ...bete('Phoenix', 'Phénix', 'Birds/Phoenix/SK_Phoenix'),
  ],
  Animaux: [
    ...bete('GreyCat', 'Chat gris', 'Cats/GreyCat/SK_GreyCat'), ...bete('Owl', 'Chouette', 'Birds/Owls/BarnOwl/SK_BarnOwl'), ...bete('Chicken', 'Poule', 'Birds/Chicken/SK_Chicken'), ...bete('Grouse', 'Grouse', 'Birds/Grouse/SK_Grouse'), ...bete('Cow', 'Vache', 'Cows/ScottishCow/SK_ScottishCow'),
    ...bete('Sheep', 'Mouton', 'HighlandSheep/SK_HighlandSheep'), ...bete('Deer', 'Cerf', 'Stag/SK_DeerStag'), ...bete('Hare', 'Lièvre', 'Rabbit/SK_Rabbit'), ...bete('Squirrel', 'Écureuil', 'Squirrel/SK_Squirrel'),
  ],
};

const duel = (id, nom, modele) => ({ id, nom, modele: modele && sk(modele) });
const GOB = C + 'SK_Biped_Goblin', H = C + 'Human/Clothing/';
export const ENNEMIS = {
  Gobelins: [duel('Goblin_Grunt', 'Gobelin', GOB), duel('Goblin_Assassin', 'Gobelin assassin', GOB), duel('Goblin_Sniper', 'Gobelin arbalétrier', GOB), duel('Goblin_Mage', 'Gobelin mage', GOB), duel('Goblin_Chieftain', 'Chef gobelin', GOB)],
  'Braconniers et bandits': [duel('Poacher_Grunt', 'Braconnier'), duel('Poacher_Captain', 'Capitaine braconnier'), duel('Poacher_Mage', 'Braconnier mage'), duel('Poacher_Sniper', 'Braconnier tireur'), duel('Poacher_Soldier', 'Braconnier soldat'), duel('Poacher_Tank', 'Braconnier bourreau'), duel('Extortionist_Grunt', 'Homme de Rookwood'), duel('Extortionist_Mage', 'Mage de Rookwood'), duel('Extortionist_Soldier', 'Soldat de Rookwood'), duel('Thief_Grunt', 'Voleur'), duel('Thief_Soldier', 'Voleur soldat')],
  'Bêtes et monstres': [duel('Wolf', 'Loup', K + 'Wolves/TimberWolf/SK_TimberWolf'), duel('Troll_Forest', 'Troll des forêts', C + 'SK_Troll_Cave'), duel('Spider_Venomous', 'Araignée venimeuse', K + 'Insects/Spiders/Acromatula/SK_Spider_Acromantula'), duel('Dugbog_Marsh', 'Dugbog des marais', K + 'Dugbog/SK_Dugbog'), duel('Inferius', 'Inferius', K + 'Inferi/Body/Body01/SK_Inferi_Body01_Master'), duel('Mannequin', "Mannequin d'entraînement", '/Game/RiggedObjects/Props/Mannequin/SK_Mannequin_Male'), duel('TombProtector_Grunt', 'Protecteur de tombe', K + 'TombProtector/Grunt/SK_GOL_TombProtectorGrunt'), duel('Dragon_GreenWelsh', 'Dragon vert gallois', K + 'Dragons/GreenWelsh/SK_Greenwelsh')],
  Plantes: [duel('ChompingCabbage', 'Chou mordeur de Chine', K + 'Plants/ChompingCabbage/SK_ChompingCabbage_LOD0'), duel('VenomousTentacula', 'Tentacule vénéneuse', K + 'Plants/VenomousTentacula/SK_VenomousTentacula_Stage4'), duel('LeapingToadstool', 'Champignon sauteur', '/Game/RiggedObjects/Environments/Forageables/LeapingToadstools/SK_Foragable_Leaping_Toadstools'), duel('Mandrake', 'Mandragore (décor)', K + 'Plants/Mandrake/SK_MandrakePlant')],
  Boss: [duel('Ranrak', 'Ranrok', GOB), duel('Boss_Rookwood', 'Victor Rookwood', C + 'Human/OneOff/DarkWizardCharacter_VictorRookWood/SK_AM_DarkWizardCharacter_VictorRookwood_Master'), duel('Boss_Harlow', 'Theophilus Harlow'), duel('Boss_Cassandra', 'Cassandra Mason'), duel('Boss_Solomon', 'Solomon Sallow', C + 'Human/OneOff/Townsperson_SolomonSallow/SK_Townsperson_SolomonSallow_Master'), duel('Death', 'La Mort')],
};

/** Reglages de lumiere courants. Force en candelas : 1 pour une bougie, 60 pour un reverbere. */
export const LUEURS = [
  { id: 'bougie', nom: 'Bougie', sorte: 'point', couleur: '#ffb46b', force: 2, portee: 400 },
  { id: 'torche', nom: 'Torche ou cheminée', sorte: 'point', couleur: '#ff9a4d', force: 12, portee: 900 },
  { id: 'lustre', nom: 'Lustre', sorte: 'point', couleur: '#ffd9a3', force: 30, portee: 1500 },
  { id: 'reverbere', nom: 'Réverbère', sorte: 'point', couleur: '#ffc98a', force: 60, portee: 2000 },
  { id: 'magie-bleue', nom: 'Lueur magique bleue', sorte: 'point', couleur: '#6fb7ff', force: 15, portee: 900 },
  { id: 'magie-verte', nom: 'Lueur magique verte', sorte: 'point', couleur: '#5dff9b', force: 15, portee: 900 },
  { id: 'lune', nom: 'Clair de lune', sorte: 'point', couleur: '#b9cdf5', force: 10, portee: 2500 },
  { id: 'projecteur', nom: 'Projecteur (faisceau)', sorte: 'spot', couleur: '#fff1da', force: 120, portee: 2000, angle: 30 },
];
export const trouver = (l, id) => Object.values(l).flat().find((x) => x.id === id);
