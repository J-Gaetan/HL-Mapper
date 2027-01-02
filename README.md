# Atelier de carte

Éditeur de carte **hors jeu** pour Hogwarts Legacy, pensé pour les serveurs **Arcane MP**. Il ouvre les fichiers du jeu installé sur ton PC, affiche les lieux en 3D, et exporte tes changements en ressource de serveur ou vers Blender. Le Creator Kit n'est pas nécessaire.

Projet non officiel, sans lien avec les éditeurs du jeu ni avec Arcane MP. Aucun fichier du jeu n'est fourni, et le dossier du jeu n'est jamais modifié.

## Deux façons de l'ouvrir

- `Atelier de carte.exe` : l'application Windows, avec son propre moteur de dessin. C'est la plus rapide, et elle fait tout.
- `Atelier-de-carte.bat` : l'éditeur d'avant, dans une fenêtre de navigateur. Utile si la carte graphique n'a pas OpenGL 4.6. Les deux partagent les mêmes cartes et peuvent rester ouverts ensemble.

## Ce qu'il fait

- Voir tout le monde ouvert d'un coup, s'y promener, et filtrer ce qu'on voit : solides, décors, terrain, hitbox, repères.
- Déplacer, tourner, masquer, dupliquer, remplacer un objet, un bâtiment ou un niveau entier.
- Ouvrir et fermer des portes : celles du jeu pour tout le serveur, celles qu'on ajoute avec la touche F.
- Placer personnages, créatures, ennemis, lumières, sons, effets, textes, zones et murs invisibles, avec des trajets tracés à la souris.
- Créer des scènes sur une ligne de temps : objets qui apparaissent, bougent et disparaissent, avec des effets et des sons du jeu.
- Chercher en français parmi les 29 000 modèles du jeu, et lire ou taper les dimensions d'un objet en mètres.
- Enregistrer des kits réutilisables ; tout est gardé dans un brouillon avec historique.
- Envoyer la carte au serveur, sur le même PC ou sur une autre machine en SFTP. Il la recharge sans déconnecter les joueurs, et un voyant dit en permanence ce qu'il reste à faire.
- Faire l'aller-retour avec Blender grâce à l'extension fournie.
- Importer ses propres modèles `.glb` et ses images, les placer ou en habiller les objets du jeu. Pour qu'ils apparaissent en jeu, Unreal Engine 4.27 les convertit au moment de l'envoi, puis l'Atelier les met au format exact du jeu.

## Installer

1. Installe le [.NET 10 Runtime, version Windows x64](https://dotnet.microsoft.com/download/dotnet/10.0).
2. Télécharge le fichier `HL-Extracteur-….zip` de la [dernière version](https://github.com/J-Gaetan/HL-Mapper/releases/latest).
3. Décompresse-le où tu veux, puis lance `Atelier de carte.exe`.

Le mode d'emploi complet est dans `LISEZMOI.txt`.

## Mettre à jour

Ferme l'Atelier, puis décompresse la nouvelle version **par-dessus l'ancienne**. Garde le dossier `sortie` (projets, kits, cache) et `reglages.json` : ils ne sont pas dans l'archive, donc rien ne les écrase.

## Publier une nouvelle version

1. Change `version` dans `package.json`.
2. Ajoute une section `## <version>` en haut du `CHANGELOG.md` : elle devient le texte de la release.
3. Envoie sur `main`. GitHub fabrique le paquet et publie la release tout seul.

Sans changement de numéro, GitHub vérifie seulement que tout se construit.

## Construire soi-même

Il faut Node 22 ou plus récent et le SDK .NET 10.

```sh
npm ci
npm run construire
```

Le résultat est dans `livraison/`.

| Dossier | Contenu |
| --- | --- |
| `src/` | Le programme (C#) : lecture des fichiers du jeu, serveur local, exports |
| `src/web/ressource/` | Les scripts de la ressource Arcane MP |
| `src/natif/` | L'application Windows : fenêtre, moteur de dessin OpenGL, chargement, panneaux |
| `lanceur/` | `Atelier de carte.exe`, qui ouvre l'application (C) |
| `front/` | La page de l'éditeur (JavaScript, three.js) |
| `addon-blender/` | L'extension Blender (Python) |
| `libs/` | Bibliothèques utilisées, voir `paquet/licences/` |
| `paquet/` | Ce qui accompagne le programme : lanceur, mode d'emploi, licences |

## Licence

Le code de l'Atelier est sous licence [MIT](LICENSE). Les bibliothèques de `libs/` gardent chacune la leur : la liste et les textes sont dans `paquet/licences/`.
