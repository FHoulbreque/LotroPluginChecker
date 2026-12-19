# Handoff — LOTRO Plugin Checker

Dernière mise à jour : 2026-12-19. Ce document résume l’état du projet pour reprendre le travail sur un autre PC après les vacances.

## 1. État courant

- Dépôt public : <https://github.com/FHoulbreque/LotroPluginChecker>
- Branche de travail : `main`
- Dernière version publiée : **v1.0.0-beta.3**, marquée **Latest** sur GitHub (plus « Pre-release »), avec 6 assets le 2026-12-18.
- Tag de release : `v1.0.0-beta.3` sur le commit `0aeb1f6` (`release: prepare 1.0.0-beta.3`).
- Les commits docs post-release (`dd726f3` et les commits de documentation suivants) sont sur `main` mais pas dans le tag beta 3 ; c’est normal.
- Page des releases : <https://github.com/FHoulbreque/LotroPluginChecker/releases/latest>
- URL « website » du dépôt : page `releases/latest`.
- README : badge de dernière release et lien de téléchargement visibles en haut.
- Workflows : **Build and test** et **Release** étaient verts au moment du handoff (123 tests).
- État Git attendu : `main` à jour avec `origin/main`, working tree propre. `artifacts/` et `tools/` sont ignorés par Git.

### Assets de la release beta 3

- `LotroPluginChecker-Setup-1.0.0-beta.3.exe`
- `LotroPluginChecker-Setup-1.0.0-beta.3.zip`
- `LotroPluginChecker-1.0.0-beta.3-portable-win-x64.zip` (autonome)
- `LotroPluginChecker-1.0.0-beta.3-portable-lite-win-x64.zip` (.NET Desktop Runtime 8 requis)
- `SHA256SUMS.txt`
- `RELEASE_NOTES.md`

Les paquets locaux se construisent avec `scripts/build-release.ps1`. Les anciens dossiers `artifacts/portable-beta3-*` étaient des aperçus de développement : ils ont été supprimés lors du nettoyage final.

## 2. Ce qui a été livré dans la beta 3

### Catalogue GitHub personnalisé

- Onglet dédié **GitHub catalogue** dans la barre latérale, avec l’icône GitHub et un compteur.
- Ajout de dépôts **publics** GitHub uniquement, via `owner/repo` ou URL GitHub.
- Nettoyage des URL : `.git`, `/releases`, `/release`, `/releases/tag/<tag>` et slash final sont retirés pour ne garder que `owner/repo`.
- Nom personnalisé facultatif ; sinon le nom du dépôt est utilisé.
- Motif d’archive ZIP facultatif (`*.zip`, `*win64*.zip`, etc.) ; sans motif, le premier ZIP HTTPS de la release est utilisé.
- Option **inclure les préreleases** et liste de sélection de version : dernière release correspondante par défaut, ou tag choisi dans la liste.
- Installation/mise à jour via le pipeline existant, à partir d’un ZIP même sans `.plugincompendium` ; l’app crée son propre manifeste pour les mises à jour et la désinstallation.
- Édition a posteriori du nom, du motif ZIP, des préreleases et de la version sélectionnée.
- Export/import JSON de la liste des sources (sans jetons, chemins, cache ni état d’installation).
- Fichiers dédiés :
  - `data/custom-catalog.json` : sources et préférences ;
  - `Cache/custom-catalog-cache.json` : dernière release connue et erreurs ;
  - IDs internes dérivés SHA-256 dans la plage `1_000_000_000..1_999_999_999`.
- Les sources sont dans `Core/CustomCatalogService.cs` ; le pont UI/backend est dans `MainForm.cs` et le front dans `wwwroot/app.js` / `index.html`.

### Collisions de noms avec LOTRO Interface

- Comparaison insensible à la casse, aux espaces, aux accents et à la ponctuation (`CustomCatalogService.NameKey`).
- Si un plugin GitHub installé a le même nom normalisé qu’une entrée LOTRO Interface, l’entrée officielle affiche un badge **GitHub conflict**.
- Dans l’onglet GitHub, un avertissement pointe vers la fiche officielle LOTRO Interface avec un lien.
- L’installation des deux est bloquée par défaut dans les deux sens (GitHub vers officiel et officiel vers GitHub).
- Un override explicite existe : dialogue de confirmation, puis envoi de `allowCollisionOverride=true` au backend. Ne pas retirer ce garde-fou sans y penser : il évite que deux plugins homonymes se partagent/écrasent les mêmes fichiers.

### « Mes plugins » mixte et mises à jour

- Les plugins GitHub installés apparaissent dans **My plugins** avec un badge/icône GitHub, aux côtés des plugins officiels.
- L’action de mise à jour d’une ligne GitHub utilise `data-custom-install` ; la désinstallation utilise `data-custom-uninstall`.
- **Update all** traite les mises à jour officielles puis les mises à jour GitHub.
- La sélection multiple « gérée par l’app » exclut les entrées GitHub (pas de désinstallation groupée custom pour l’instant) ; la ligne GitHub a son propre bouton désinstaller.
- Le rafraîchissement du catalogue appelle aussi `RefreshStaleAsync(TimeSpan.FromMinutes(15), maxAutomaticRequests: 15)` :
  - seules les entrées dont le cache est vide ou vieux de plus de 15 minutes sont interrogées ;
  - si plus de 15 entrées sont dues, le rafraîchissement automatique est sauté pour éviter une rafale de requêtes ;
  - le bouton manuel **Refresh releases** reste disponible.
- GitHub est utilisé sans token (API publique, limite anonyme d’environ 60 requêtes/heure). Ne pas augmenter le garde-fou sans tenir compte de cette limite.

### Traductions

- 5 dictionnaires séparés : `wwwroot/i18n-fr.js`, `i18n-en.js`, `i18n-de.js`, `i18n-es.js`, `i18n-it.js`.
- L’ancien `wwwroot/i18n.js` a été supprimé (ne pas le recréer).
- `node scripts/check-localizations.mjs` vérifie la parité des 5 langues et les clés statiques utilisées par `app.js`/`index.html`. Toute nouvelle clé doit être ajoutée dans les 5 fichiers.
- Le fallback JS de `app.js` inclut les cinq langues.

### Divers beta 3

- `CHANGELOG.md` est en anglais et contient une section datée `## [1.0.0-beta.3] - 2026-12-18` ; le script de build exige cette section.
- Le post LOTRO Interface est maintenu en anglais/français/allemand dans `docs/community/lotrointerface-post-bbcode.txt`.
- Nouvelles captures forum 800 px dans `docs/screenshots/` : accueil English/French/German + onglets anglais (Catalogue, GitHub, My plugins, Backups, Settings), plus les originaux 1366×873.
- Le post Discord anglais prêt à coller est dans `docs/community/discord-post.md`.
- Readme : mention d’installation sous GitHub Releases et lien badgé.

## 3. Points d’architecture utiles

```
LotroPluginChecker/
  Core/                       logique métier (feed, install, backup, cache, update, custom catalog)
  MainForm.cs                 hôte WinForms/WebView2, commandes bridge et BuildStateAsync
  wwwroot/                    UI HTML/CSS/JS + i18n séparés
LotroPluginChecker.Tests/     tests xUnit (123 au handoff)
scripts/build-release.ps1     restore/build/test/publish/portable/installer/notes/sums
scripts/check-localizations.mjs
scripts/sign.ps1              signature optionnelle
installer/LotroPluginChecker.iss
.github/workflows/            Build and test (push main/PR) et Release (tag v*)
docs/community/               posts forum/Discord et README communauté
docs/screenshots/             captures forum 800 px et originales
Directory.Build.props         source de vérité de la version
CHANGELOG.md                  notes de release (anglais)
```

### Flux importants

- **Installation d’un plugin GitHub** : `MainForm.InstallCustomPluginAsync` construit un `FeedItem` synthétique et un `FeedSnapshot` à un seul élément, puis appelle `PluginInstallService.InstallAsync` avec `ArchivePlanner.Plan` (ZIP avec `.plugincompendium` ou `.plugin`). Le manifeste local est géré par `InstallTransaction`.
- **État front** : `MainForm.BuildStateAsync` construit `catalog` (officiel), `customCatalog` (GitHub), `installedOnly`, `backups`, etc. Les collisions sont calculées côté hôte à partir du flux officiel, des manifests et des sources custom.
- **Cache / données** : mode installé `%LOCALAPPDATA%\LotroPluginChecker` ; portable `data/` à côté de l’exe ; développement : variable `LOTROCHECKER_DATA_DIR`.
- **Rollback** : les sauvegardes de rollback d’installation/mise à jour sont dans `Backups/` mais ne sont pas l’historique public de sauvegardes d’opérations (fonctionnalité volontairement retirée en beta 2). Les sauvegardes de profil sont dans `Backups/Profiles`.

## 4. Publication / release — pièges à connaître

1. **Mettre à jour la version** dans `Directory.Build.props` (`Version` et `InformationalVersion`) et `installer/LotroPluginChecker.iss` (`MyAppVersion`). Ajouter une section datée dans `CHANGELOG.md`. Le script `build-release.ps1` refuse une version différente de `Directory.Build.props` ou une section de changelog absente.
2. **Fermer toute instance portable** située dans `artifacts/` avant `build-release.ps1` : le script commence par supprimer `artifacts/`, et un processus qui utilise son profil WebView2 verrouille des fichiers. En cas d’échec `Remove-Item`/`cannot access the file`, fermer l’exe et relancer.
3. **Build local** :
   ```powershell
   pwsh -NoProfile -ExecutionPolicy Bypass -File .\scripts\build-release.ps1 -Version 1.0.0-beta.3
   ```
   Il produit les portables, l’installateur EXE, `RELEASE_NOTES.md` et `SHA256SUMS.txt` (pour les portables et l’exe). Le **ZIP de l’installateur** et son hash sont ajoutés par le workflow GitHub (étape `Create installer ZIP`), pas par le script local ; si on veut le même ensemble en local, compresser l’exe du dossier `artifacts/installer` vers `artifacts/LotroPluginChecker-Setup-<version>.zip` et ajouter son SHA-256 au fichier de sommes.
4. **Workflow Release** : pousser un tag `vX.Y.Z` (annotation comme les précédents : `git tag -a v… -m "LOTRO Plugin Checker …"`). Il lance tests, build, signature optionnelle, installeur, upload des 6 assets et création/édition de la release. Depuis le 2026-12-19, `release.yml` publie **tous** les tags en `--latest` (y compris les bêta) pour qu’ils apparaissent sur la page d’accueil GitHub. La beta 3 a été repassée manuellement de Pre-release à Latest le 2026-12-19.
5. **Mise à jour intégrée** : `GitHubUpdateService` filtre toujours les bêta par la chaîne de version (`-beta` dans le nom) pour ne jamais proposer une bêta à un utilisateur stable. Le fait de retirer le flag GitHub « pre-release » ne change pas ce comportement.
6. **Signature** : sans certificat, une version contenant `-beta` peut être construite non signée ; une version stable sans `-` exige une signature (`release.yml` échoue sinon). SmartScreen peut afficher un avertissement sur les bêtas non signées : c’est normal et expliqué dans README/posts.
7. **Vérifier après release** :
   ```powershell
   gh release view v1.0.0-beta.3 --repo FHoulbreque/LotroPluginChecker --json url,isPrerelease,assets
   gh api repos/FHoulbreque/LotroPluginChecker/releases/latest --jq .tag_name
   ```
   La release doit être non-prerelease, avec 6 assets et `releases/latest` doit pointer dessus. Le workflow est consultable avec `gh run list` / `gh run watch`.
8. **Pages GitHub** : la section **Packages** est pour npm/Docker/etc. et reste vide ; les binaires sont les assets de la Release. Le README et le champ website du dépôt pointent déjà vers `releases/latest`.

## 5. Limites / points à reprendre plus tard

- Binaires bêta non signés (SmartScreen).
- GitHub custom : dépôts publics uniquement, archives ZIP uniquement, API anonyme sans token ; pas de gestion fine du rate-limit au-delà du cache/garde-fou.
- Les plugins GitHub déjà installés manuellement sans manifeste de l’app ne sont pas automatiquement associés à une source GitHub (il faut passer par l’installation depuis l’app pour créer le manifeste). Les plugins officiels existants peuvent, eux, être adoptés.
- La détection de collision compare les noms normalisés, pas les fichiers réellement contenus dans les archives.
- L’override de collision est volontairement possible après confirmation ; ne pas le supprimer sans demander.
- Les captures forum de la beta 3 ont été produites à partir de l’interface réelle avec un profil de démonstration isolé (flux et manifestes réels, dépôt d’exemple `EsyArda/ChatNotif`) ; ce ne sont pas les statistiques du PC de l’auteur. Les originaux 1366×873 et les versions 800 px sont dans `docs/screenshots/`. Recréer un profil isolé si l’interface change beaucoup. Scripts temporaires de capture supprimés (non versionnés).
- Le workflow GitHub émet un avertissement de dépréciation Node 20 pour certaines actions (`checkout@v4`, `setup-dotnet@v4`) forcées sur Node 24 ; sans impact sur le build, à mettre à jour plus tard.
- `dotnet publish` de la beta 3 était non signé ; l’artefact local final se reconstruit, il n’est pas commité (`artifacts/` ignoré).
- Les dépôts de tests/outils locaux `tools/` étaient des sondes temporaires ignorées ; rien de nécessaire au projet n’y réside.

## 6. Pour reprendre sur le portable

Suivre [`DEV-SETUP.md`](DEV-SETUP.md) (installation des outils, clone, commandes de validation et de build). Ensuite :

1. `git clone git@github.com:FHoulbreque/LotroPluginChecker.git` (ou HTTPS) puis `git switch main` et `git pull --ff-only`.
2. Restaurer/builder/tester (commandes dans DEV-SETUP) ; vérifier les 123 tests.
3. Lire ce handoff et `CHANGELOG.md` pour l’état fonctionnel.
4. Avant de coder : choisir une branche, mettre à jour la version/changelog, tester. Ne pas modifier `artifacts/` à la main (généré).
5. Le post Discord est prêt à être publié sur le forum Discord ; le post LOTRO Interface est aussi prêt. Les deux sont indépendants du code.
