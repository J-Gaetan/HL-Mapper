# HL Map Bridge 0.3

Modifie la map de Hogwarts Legacy dans Blender et l'exporte en ressource Arcane MP.
Aucun fichier du jeu n'est inclus : l'outil lit ta propre installation.

## Installation

1. Blender 4.5 ou 5.1 : Edition > Preferences > Add-ons > Install from Disk, puis choisis le zip.
2. Dans les preferences de l'addon, indique le dossier `resources` de ton serveur.
3. Vue 3D, touche N, onglet **HL Map**.

## Avec l'Atelier de carte (le plus simple)

1. Dans l'Atelier : **Exporter**, puis « Blender : une scene modifiable ».
2. Dans Blender, nouveau fichier, touche N, onglet HL Map : **Ouvrir une scene de l'Atelier**.
3. Deplace, copie, supprime, puis **Renvoyer a l'Atelier**. Dans l'Atelier : **Reprendre de Blender**.
4. Un modele du jeu dont tu changes la forme devient un modele a toi : il ne revient pas dans l'Atelier, il part par
   **Exporter vers le serveur** (il faut Unreal Engine 4.27.2, voir plus bas).

## Premier test (sans Unreal)

1. Clique sur **Installer le scanner**. Console du serveur : `refresh`, puis `ensure hlmap-scanner`.
2. En jeu, tape `/hlscan 30 test`. Au premier essai l'acces est refuse : la console du serveur affiche ton
   accountId. Colle-le dans les preferences de l'addon, puis reclique sur **Installer le scanner**.
3. Retape `/hlscan 30 test`, puis clique sur **Importer un scan** dans Blender.
4. Deplace un seul objet et clique sur **Exporter vers le serveur**.
5. Console du serveur : `refresh`, puis `ensure ma-map`. En jeu, `/ma-map check` dit ce qui s'affiche vraiment.

Apres chaque nouvel export, `ensure ma-map` suffit.

## Regles

- Deplacer, tourner, redimensionner, dupliquer ou supprimer un objet scanne : tout est repris a l'export.
- Une collection Blender = une couche. Ce qui est masque dans Blender n'est pas exporte, sauf les objets scannes.
- `HL_Ignorer` : cree cette collection pour y ranger ce qui ne doit jamais partir. `HL_Reperes` : camps,
  rencontres, PNJ et interactions du jeu, en lecture seule.
- PNJ, points et trajets se posent au niveau du sol.
- Les objets du jeu s'affichent en boites. Pour voir les vrais modeles, exporte-les toi-meme en glTF avec FModel et
  indique le dossier dans les preferences.

## Tes propres modeles

Installe Unreal Engine 4.27.2 (Epic Games Launcher) et indique son dossier dans les preferences. Le cooking se lance
tout seul a l'export, seulement si un modele a change. Le dossier de travail ne doit avoir ni espace ni accent.
Textures : enregistre-les en fichiers et branche-les sur Base Color d'un Principled BSDF.
Si un modele est invisible ou noir en jeu, essaie un **Materiau du jeu** dans le panneau Exporter.

## Commandes en jeu (admins)

`/hlscan <metres> <nom>`, `/hlpos`, et pour chaque map :
`/ma-map infos | couches | couche <nom> on|off | points | tp <nom> | debug | check`

`debug` dessine les zones, les barrieres et les trajets, pour toi seul.

## Dans tes scripts serveur

Declare `"resourceDependencies": ["ma-map"]` dans le package.json de ta ressource, puis :

```js
const map = Exports.get("ma-map", "map");
map.point("Entree");          // { position, yaw, ... }
map.get("Garde");             // l'entite Arcane MP : NPC, WorldObject, Light, Zone...
map.setLayer("Marche", false);
Events.on("zoneEntered", (zone, entity) => {
  if (zone.key === map.zoneKey("Arene")) { /* ... */ }
});
```
