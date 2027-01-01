// Fabrique le paquet a telecharger, sur Windows, Linux ou macOS : npm ci, puis npm run construire.
// Resultat : livraison/HL-Extracteur-<version>.zip et livraison/NOTES.md (ce qui change, tire du CHANGELOG).
import { execFileSync } from 'node:child_process';
import { cpSync, existsSync, mkdirSync, readFileSync, readdirSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { build } from 'esbuild';
import { zipSync } from 'fflate';

const ICI = dirname(fileURLToPath(import.meta.url)), ici = (...p) => join(ICI, ...p);
const { version } = JSON.parse(readFileSync(ici('package.json'), 'utf8'));
const lire = (...p) => readFileSync(ici(...p), 'utf8').replace(/\r\n/g, '\n');
const pourWindows = (texte) => texte.replace(/\n/g, '\r\n');

/** Fichiers d'un dossier, prets a compresser : { "chemin/dans/le/zip": octets }. */
function ramasser(dossier, prefixe) {
  const l = {};
  for (const nom of readdirSync(dossier)) {
    if (nom === '__pycache__') continue;
    const f = join(dossier, nom);
    if (statSync(f).isDirectory()) Object.assign(l, ramasser(f, `${prefixe}${nom}/`)); else l[prefixe + nom] = readFileSync(f);
  }
  return l;
}

// 1. La page de l'editeur, et la liste des personnages, creatures et lumieres, commune avec l'application.
const { PERSONNES, BETES, ENNEMIS, LUEURS } = await import(pathToFileURL(ici('front/catalogue.js')));
writeFileSync(ici('src/web/catalogue.json'), JSON.stringify({ PERSONNES, BETES, ENNEMIS, LUEURS }));
await build({ entryPoints: [ici('front/app.js')], outfile: ici('src/web/app.js'), bundle: true, minify: true, format: 'iife', target: ['chrome110', 'firefox115'], legalComments: 'eof', logLevel: 'warning' });
for (const f of ['index.html', 'ouvrier.js']) cpSync(ici('front', f), ici('src/web', f));

// 2. Le programme.
const BRUT = ici('livraison/brut'), PAQUET = ici('livraison/HL-Extracteur');
rmSync(ici('livraison'), { recursive: true, force: true });
execFileSync('dotnet', ['build', ici('src/Extracteur.csproj'), '-c', 'Release', '-o', BRUT, '--nologo', '-v', 'quiet', `-p:Version=${version}`, '-p:DebugType=none'], { stdio: 'inherit' });

// 3. Le dossier livre.
for (const d of ['programme', 'licences', 'addon-blender']) mkdirSync(join(PAQUET, d), { recursive: true });
cpSync(ici('libs'), join(PAQUET, 'programme'), { recursive: true });
for (const f of ['dll', 'deps.json', 'runtimeconfig.json']) cpSync(join(BRUT, `AtelierDeCarte.${f}`), join(PAQUET, 'programme', `AtelierDeCarte.${f}`));
cpSync(ici('paquet/licences'), join(PAQUET, 'licences'), { recursive: true });
writeFileSync(join(PAQUET, 'LICENSE.txt'), pourWindows(lire('LICENSE')));
writeFileSync(join(PAQUET, 'Atelier-de-carte.bat'), pourWindows(lire('paquet/Atelier-de-carte.bat')));
cpSync(ici('lanceur/Atelier de carte.exe'), join(PAQUET, 'Atelier de carte.exe'));
writeFileSync(join(PAQUET, 'LISEZMOI.txt'), pourWindows(lire('paquet/LISEZMOI.txt').replace('{VERSION}', version)));
writeFileSync(join(PAQUET, 'addon-blender/hl_map_bridge.zip'), zipSync({
  ...ramasser(ici('addon-blender/hl_map_bridge'), 'hl_map_bridge/'),
  'hl_map_bridge/ressources/map/server/main.js': readFileSync(ici('src/web/ressource/server/main.js')),
  'hl_map_bridge/ressources/map/client/main.js': readFileSync(ici('src/web/ressource/client/main.js')),
}));

// 4. L'archive et ses notes.
const zip = `HL-Extracteur-${version}.zip`;
writeFileSync(ici('livraison', zip), zipSync(ramasser(PAQUET, 'HL-Extracteur/'), { level: 9 }));
const journal = lire('CHANGELOG.md').split(/^## /m).find((s) => s.split(/\s/)[0] === version);
if (!journal) throw new Error(`Le CHANGELOG n'a pas de section « ## ${version} » : ajoute-la avant de publier.`);
writeFileSync(ici('livraison/NOTES.md'), journal.slice(journal.indexOf('\n') + 1).trim() + '\n');
rmSync(BRUT, { recursive: true, force: true });
console.log(`livraison/${zip} : ${(statSync(ici('livraison', zip)).size / 1e6).toFixed(1)} Mo`);
if (!existsSync(join(PAQUET, 'programme/CUE4Parse.dll'))) throw new Error('Il manque des bibliothèques dans libs/.');
