# Versions

## 0.14.0

L'interface te dit où tu en es, et range mieux ce qui était caché. Les couleurs et la disposition ne changent pas.

- Voyant du serveur, en haut à droite : « Serveur à jour », « Changements à envoyer », « Tape ensure », « Reconnecte-toi au jeu », « Serveur arrêté ». Un clic donne les étapes, avec la commande à copier. Il prévient aussi quand des joueurs déjà connectés n'ont pas encore tes modèles.
- Panneau de droite en trois onglets : Place, Matières et Jeu. Les matières étaient tout en bas, les réglages de jeu dans « Plus ».
- Dimensions en mètres de l'objet choisi, à lire ou à taper. L'Atelier prévient quand un objet est immense ou minuscule, et le remet à sa taille en un clic.
- Barre d'outils allégée : les outils de tous les jours restent, les autres sont dans les menus Fichier et Vue.
- Recherche en français : « tonneau », « porte », « fumée », « bois », « bibliothèque »… pour les modèles, les effets, les sons, les matières et les lieux. Les noms du jeu marchent toujours.
- Scènes : « Voir un exemple » pose devant toi une petite scène toute faite, à lire puis à modifier.
- Une carte que tu as vidée peut s'envoyer : le serveur enlève alors ce qu'il avait. Avant, l'Atelier refusait et les anciens objets restaient en jeu.
- Serveur : un joueur qui se déconnecte est maintenant bien oublié par les scènes.

Les programmes du serveur ont changé : après ton prochain envoi, tape une fois `ensure <carte>` dans sa console.

## 0.13.1

- L'application ne se ferme plus quand on réimporte un modèle pendant qu'elle l'affiche.
- Nouveaux modèles : l'Atelier et le serveur disent clairement quoi faire, dans l'ordre. D'abord `ensure` dans la console, ensuite fermer le jeu et se reconnecter.
- En jeu, `/<carte> check` dit si tes modèles ne sont pas encore arrivés chez toi.

## 0.13.0

Tes modèles ne font plus planter le jeu, et tu peux mettre ta propre image sur un objet.

- Modèles importés : le jeu plantait en les chargeant. Hogwarts Legacy tourne sur un Unreal 4.27 modifié, et l'Atelier met maintenant le paquet à son format. Renvoie ta carte : la conversion se refait une fois.
- Leurs matériaux s'appuient sur ceux du jeu, avec tes images : couleur, relief, métal et rugosité, lueur, découpe, transparence.
- Leurs collisions suivent le modèle triangle par triangle, avec le moteur physique du jeu.
- Ta propre image sur un objet : clique-le, puis Matières > Changer > « Mettre mon image ». Tu règles combien de fois elle se répète.
- « Enregistrer l'image actuelle » te donne l'image d'un objet du jeu, à retoucher puis à remettre.
- Une image importée se pose aussi toute seule, comme une affiche.
- Objets composés (coffres, miroirs, façades) : leurs matières se changent partie par partie.
- « Envoyer sans lui » retire du serveur un ancien paquet qui faisait planter le jeu.

## 0.12.0

Le sol et la végétation ressemblent enfin au jeu, et tu peux apporter tes propres modèles.

- Sol : herbe, terre, éboulis, pavés… les vraies textures du jeu, dosées mètre par mètre comme lui, au lieu d'une peinture floue.
- Le terrain est percé là où le jeu le perce. Il recouvrait des marches, des ruisseaux et des morceaux de maisons.
- Les chemins que le jeu imprime dans le sol (« virtual texture path ») sont posés à plat, avec leur forme. Ils flottaient au-dessus.
- Arbres et buissons : leurs feuilles sont découpées. Beaucoup s'affichaient en gros polygones pleins, jusque sur le sol.
- Rochers et terrain : des faces éclairées à l'envers faisaient de grandes taches sombres.
- Application : la copie lointaine du décor ne traverse plus les rues et les rochers.
- Application : les textures se règlent toutes seules sur la distance et sur la place libre de la carte graphique. Avec un grand rayon et des textures en 2048, elle débordait.
- Importer un modèle `.glb`, depuis Blender par exemple : bouton « Importer un modèle », ou glisse le fichier dans la fenêtre. Il rejoint l'onglet « À moi » et se place comme un objet du jeu.
- Pour qu'un modèle à toi apparaisse en jeu, l'envoi au serveur le fait convertir par Unreal Engine 4.27, une seule fois. Sans lui, l'Atelier propose d'envoyer la carte sans ces modèles.

## 0.11.0

L'application fait maintenant tout ce que fait l'éditeur. Les deux restent livrés, sur les mêmes cartes.

- Application : mêmes menus, mêmes outils et mêmes panneaux que l'éditeur. Objets, objets animés, effets, kits et favoris, avec aperçu qui tourne ; monde et plan ; vivants ; affichage ; repères.
- Application : personnages, créatures, ennemis, lumières, sons, effets, textes, zones, murs invisibles, trajets à la souris, et « Voir marcher ».
- Application : scènes et ligne de temps, apparitions toutes prêtes, effets et sons, déclencheurs.
- Application : portes, réglages de jeu, matières, remplacer, poser au sol, promenade à pied, vue de dessus, heure du jour, fichiers du jeu.
- Application : envoi au serveur, sur ce PC ou en SFTP, export et retour de Blender, versions précédentes.
- « Mesurer la vitesse » attend la fin du chargement avant de compter.

Les objets ont tous été contrôlés, sur les 3 742 niveaux du jeu et les 20 552 modèles qu'ils emploient. Corrigé dans les deux versions :

- Environ 1 950 pièces n'étaient pas à leur place : bougies au pied de leur lustre, balanciers d'horloge, cristaux, morceaux d'objets étirés. Même chose pour 4 500 flammes, lumières et sons.
- 17 000 rubans et environ 540 pièces, que le jeu garde cachés, s'affichaient quand même.
- Les tableaux étaient vides : ils ont leur peinture.
- Mousse, salissures, seconde brique, seconde écorce : le jeu mélange jusqu'à trois images sur une même surface, selon la peinture du modèle. L'Atelier n'en montrait qu'une. Il suit maintenant les mêmes règles, relevées dans les programmes du jeu.
- Les images que le jeu projette selon la place dans le monde (roches, mines, sanctuaires) ont la bonne taille.
- Les matières prennent leur vraie teinte, leur luminosité et leur nombre de répétitions.
- Les objets vus de loin au château et à Pré-au-Lard étaient des plaques grises : lierre, rambardes, fenêtres.
- Toits enneigés et feuillages d'hiver au milieu d'un décor d'automne : tout est à la même saison.
- Une zone ronde se dessine ronde, et un projecteur en projecteur, dès qu'on les pose.

Au premier lancement, la liste des niveaux se refait une fois, une à deux minutes, et les modèles se convertissent de nouveau au fur et à mesure.

## 0.10.0

- L'application Windows modifie la carte. Clic pour choisir un objet, cadre pour en prendre plusieurs, et le menu « Un clic prend » : l'objet seul, ce qui le touche, tous les mêmes, le niveau ou le lieu entier. Contour orange, visible à travers les murs.
- Poignées pour déplacer, tourner et agrandir, en global ou en local, avec l'aimant et la mesure pendant le geste. Maj et glisser : on déplace une copie. Position, rotation et taille se tapent aussi au clavier.
- Masquer, dupliquer, copier, coller, poser au sol, remettre d'origine, annuler et rétablir, avec les mêmes touches que l'éditeur.
- « Objets à placer » : tous les modèles du jeu, avec recherche. L'objet suit la souris sur le décor, la molette le tourne, un clic le pose.
- « Ma carte » : la liste de ce qui est placé, modifié ou masqué.
- L'éditeur et l'application travaillent sur les mêmes cartes. Ce qui change dans l'un arrive dans l'autre en quelques secondes, et rien ne s'écrase si les deux changent en même temps. Scènes, personnages, lumières et réglages de portes sont gardés tels quels.
- Hitbox avec la touche H dans l'application, comme dans l'éditeur ; F2 cache les panneaux.

## 0.9.0

- Nouveau : `Atelier de carte.exe`, une vraie application Windows, sans navigateur. C'est sa première étape : elle montre la carte complète et permet de s'y déplacer, avec les hitbox et la recherche de lieux. Pour modifier la carte, garde `Atelier-de-carte.bat` : les deux s'ouvrent côte à côte.
- L'application dessine avec la carte graphique toute seule : elle choisit ce qui se voit et à quel niveau de détail, et le processeur ne donne plus que quelques dizaines d'ordres par image au lieu de milliers. Le chargement se fait sur tous les cœurs, le plus proche d'abord, sans bloquer l'image.
- Bouton « Mesurer la vitesse » dans l'application : un tour complet en dix secondes, avec la moyenne et les pires moments.
- Carte au loin, dans les deux versions : à moins de 700 m, le château était posé à plusieurs kilomètres de sa place, et les falaises perdaient leurs rochers et leurs rivières.
- Arbres lointains, dans les deux versions : certains s'affichaient en carrés sombres, leur découpe était lue à l'envers.
- L'éditeur et l'application partagent ce qui est déjà converti, même ouverts en même temps.

## 0.8.0

- Nouvelle interface, sombre : menus en haut (Fichier, Édition, Ajouter, Vue, Calques, Aller, Aide), barre d'outils, bibliothèque à gauche, « Ma carte » et les propriétés à droite. La sélection se voit à son contour orange.
- L'Atelier s'ouvre dans sa propre fenêtre, sans onglets ni extensions, et demande la carte graphique la plus puissante du PC. La fermer ferme tout. Pour revenir au navigateur : `Atelier-de-carte.bat editeur --navigateur`.
- Carte complète : tout le monde ouvert s'affiche d'un coup, du château aux montagnes, avec les copies lointaines du jeu. Le détail se charge autour de toi. Double-clic au loin : on y va.
- Le sol a son image, peinte par le jeu, au lieu d'un vert uni.
- Portes : elles étaient affichées tournées d'un quart de tour, en travers de leur mur. Près de 700 portes et portails sont remis droits, battants et cadres.
- Portes qui s'ouvrent : une porte déplacée, dupliquée ou ajoutée s'ouvre en jeu avec F, autour de ses gonds, en s'écartant du joueur, avec son bruit. Les deux battants d'une porte double vont ensemble. « Essayer ici » la fait bouger dans l'Atelier.
- Portes du jeu laissées à leur place : ouverte, fermée, fermée à clé ou déverrouillée pour tout le monde, et niveau d'Alohomora.
- Hitbox (touche H) : tout ce qui bloque les joueurs, murs invisibles du jeu compris. Un clic sur un mur invisible permet de le masquer.
- Poignées en Global ou en Local (touche L), aussi pour plusieurs objets. La distance, l'angle ou la taille s'affiche pendant le geste. Pas de l'aimant au choix, de 1 cm à 1 m.
- Bibliothèque : aperçu qui tourne, avec la taille et le nombre de triangles, avant de placer. Glisser un modèle dans la vue, favoris, effets du jeu, et « Seulement ce que le jeu place lui-même ».
- Plus de réglages par objet : invite, physique (il tombe et se pousse), distance d'affichage et de chargement, effet et son attachés, animation, monde virtuel.

## 0.7.1

- Murs invisibles : le jeu en pose sous certains meubles, à part d'eux (tables de la Grande Salle…). Ils restaient en place et bloquaient les joueurs quand on déplaçait ou masquait le meuble. Ils partent maintenant avec lui à l'envoi. Une case des Réglages permet de les garder.
- Commande `scene` : les accents ne comptent plus, `depart` vaut `Départ`.
- Un objet ajouté se voit même quand un lieu est « Affiché seul ».

## 0.7.0

- Scènes : une ligne de temps, comme dans un logiciel de montage. Une piste par objet, une pour les effets, une pour les sons. Avance le curseur, bouge un objet, et un point se pose : le mouvement est fluide entre les points.
- Apparitions, disparitions et animations toutes prêtes (grandir, tomber du ciel, sortir du sol, tourbillonner, transplaner, flotter…), avec effet et son. Elles posent des points que l'on retouche ensuite.
- Effets et sons du jeu placés à l'instant voulu, sur un objet ou à un endroit fixe, avec un aperçu simple dans l'Atelier.
- Lecture à l'endroit, à l'envers, ou depuis le curseur (Espace). Tout s'annule avec Ctrl+Z, point par point.
- Les scènes des versions précédentes s'ouvrent telles quelles, converties en points.
- Envoi direct vers un serveur dédié, en SFTP : Réglages, « sur une autre machine ». La connexion passe par le client SSH de Windows, avec une clé.
- En ouvrant une scène, la vue se place devant.

## 0.6.3

- Murs, sols et toits manquants : les grandes pièces du château ont leur point d'ancrage à plus de 100 m d'elles, et l'Atelier les croyait hors de la zone. Il se fie maintenant à la place qu'elles occupent vraiment (Longue Galerie, façades de la DCFM, des tours d'Astronomie, de l'Horloge et des Professeurs, cour du Quad…).
- Les caches à lumière et à ombre posés derrière les murs sont rangés avec les aides, donc invisibles par défaut.
- Un ancien brouillon des développeurs, superposé à la tour de DCFM, n'est plus affiché.
- Tapis : ils ont leurs motifs et leurs couleurs, dans l'éditeur comme dans l'export Blender.
- Au premier lancement, la liste des niveaux se refait une fois, une à deux minutes.

## 0.6.2

- Rochers : la grotte de la salle des cartes (« Sanctum »), plus haute que le sol, traversait le château. Elle ne se charge plus que si on la demande, comme dans le jeu : onglet Lieux, « Sanctum (grotte) ».
- Objets composés (tanières et leurs pierres, caisses, étagères, cages, chaudrons) : près de 3 000 morceaux étaient rangés au centre du château ou à l'origine de la carte. Ils sont maintenant à leur place.
- Au premier lancement, la liste des niveaux se refait une fois, quelques minutes. Les modèles déjà préparés sont conservés.

## 0.6.1

- Terrain : chaque dalle était décalée deux fois, jusqu'à 250 m. Il est maintenant à sa place, dans l'éditeur comme dans l'export Blender.

## 0.6.0

- Brouillon automatique et versions précédentes de chaque projet.
- Onglet Vivants : personnages, créatures, ennemis, lumières, sons, effets, textes, zones, murs invisibles et points.
- Trajets tracés à la souris, avec aperçu de la marche.
- Kits réutilisables d'une carte à l'autre.
- Scènes : son au passage, lumières en douceur, enchaînement automatique, déclenchement selon l'heure du jeu.
- Bouton Envoyer : le serveur Arcane MP recharge la carte sans déconnecter personne.
- L'Atelier retrouve les préférences et le dernier lieu d'un lancement à l'autre.

## 0.5.0

- Chargement bien plus rapide : envoi groupé, cache sur disque, détail selon la distance.
- Repères du jeu : lumières, sons, effets, missions, volumes. Heure du jour, vue de dessus, coupe, visite à pied.
- Changer un matériau, remplacer un modèle partout, trouver où un modèle est utilisé.

## 0.4.0

- Mode Scènes : plusieurs états d'une pièce et leurs transitions, avec déclencheurs.

## 0.3.0

- Filtres d'affichage, sélection par ensemble, choix de l'export et aller-retour avec Blender.
