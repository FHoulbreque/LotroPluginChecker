# Handoff — LOTRO Plugin Checker

Dernière mise à jour : 2026-12-29. Ce document résume l’état du projet pour reprendre le travail sur un autre PC après les vacances.

> **État au 2026-12-29 — version stable 1.1.1 publiée (.NET 10 LTS).**
> La 1.1.1 accélère le démarrage, charge les backups à la demande et clarifie les
> erreurs de téléchargement (validation 403, erreurs réseau/TLS). Elle reprend les
> apports de la 1.1.0 : versions officielles, bundles de journal et autosave config.
> Elle cible **.NET 10 LTS** (`net10.0-windows`). Validation locale sous SDK 10 :
> **147 tests**, build sans avertissement. Faute de certificat, les paquets 1.1.1 sont
> publiés **non signés** et les notes de release portent la mention « Unsigned build ».

> **Outillage du PC de reprise — 2026-12-25.** Le SDK **10.0.405** est installé dans
> `%USERPROFILE%\.dotnet`, avec le Desktop Runtime **10.0.16** ; le SDK 8.0.428 et ses
> composants locaux ont été supprimés (`.dotnet` occupe 793,8 Mo). Le runtime 8.0.34
> reste installé machine dans `C:\Program Files\dotnet`, sans SDK : mettre
> `%USERPROFILE%\.dotnet` en tête du PATH de la session ou appeler
> `%USERPROFILE%\.dotnet\dotnet.exe` pour compiler avec .NET 10. Le ZIP
> `portable-lite` .NET 10 exige le **.NET Desktop Runtime 10 x64** sur la machine cible.
> Voir `DEV-SETUP.md` §1 et §7.

## 1. État courant

- Dépôt public : <https://github.com/FHoulbreque/LotroPluginChecker>
- Branche de travail : `main`
- Dernière version publiée : **v1.1.1**, version stable marquée **Latest** sur GitHub, avec 6 assets le 2026-12-29.
- Tag de release : `v1.1.1` (`release: prepare 1.1.1`).
- Le tag 1.1.1 inclut le code, le changelog et les docs mis à jour.
- Page des releases : <https://github.com/FHoulbreque/LotroPluginChecker/releases/latest>
- URL « website » du dépôt : page `releases/latest`.
- README : badge de dernière release et lien de téléchargement visibles en haut.
- Workflows : **Build and test** et **Release** étaient verts au moment du handoff (147 tests).
- Signature : aucun certificat configuré ; `release.yml` construit et publie donc les exécutables non signés, avec un avertissement et la mention « Unsigned build » dans les notes. Un certificat public peut être obtenu via SignPath Foundation à terme.
- État Git attendu : `main` à jour avec `origin/main`, working tree propre. `artifacts/`, `tools/` et `local-releases/` sont ignorés par Git.
- Archives locales : chaque release publiée a ses assets dans `local-releases/<tag>/` (les 4 binaires + `RELEASE_NOTES.md` + `SHA256SUMS.txt`).

### Assets d’une release (exemple v1.1.1)

- `LotroPluginChecker-Setup-1.1.1.exe`
- `LotroPluginChecker-Setup-1.1.1.zip`
- `LotroPluginChecker-1.1.1-portable-win-x64.zip` (autonome)
- `LotroPluginChecker-1.1.1-portable-lite-win-x64.zip` (.NET Desktop Runtime 10 requis)
- `SHA256SUMS.txt`
- `RELEASE_NOTES.md`

`scripts/build-release.ps1` reconstruit les paquets de la version courante dans `artifacts/`. Le dossier `local-releases/` conserve les assets publiés de chaque release.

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
LotroPluginChecker.Tests/     tests xUnit (128 au 2026-12-20 ; 123 au handoff initial)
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
6. **Signature** : sans certificat, la version est construite non signée, y compris une version stable ; `release.yml` émet un avertissement et les notes contiennent la mention « Unsigned build ». SmartScreen peut afficher un avertissement : c’est normal et expliqué dans README/posts. `-RequireSignature` reste disponible pour imposer une signature.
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
2. Vérifier que le **.NET Desktop Runtime 10 x64** est installé (un SDK local dans
   `%USERPROFILE%\.dotnet` ne suffit pas à l’apphost Windows), puis restaurer/builder/tester
   (commandes dans DEV-SETUP) ; vérifier les tests.
3. Lire ce handoff et `CHANGELOG.md` pour l’état fonctionnel.
4. Avant de coder : choisir une branche, mettre à jour la version/changelog, tester. Ne pas modifier `artifacts/` à la main (généré).
5. Le post Discord est prêt à être publié sur le forum Discord ; le post LOTRO Interface est aussi prêt. Les deux sont indépendants du code.

## 7. RC1/RC2 — 2026-12-20

La preview beta 4 a été promue **1.0.0-rc.1** et publiée comme release candidate ; le tag `v1.0.0-rc.1` contient le code et les mises à jour de documentation/posts. Les sections suivantes décrivent ce périmètre.
La RC2 (`v1.0.0-rc.2`) ajoute la sauvegarde complète : le format d’archive passe en v2 avec
`Plugins/`, `lotro.keymap`, `UserPreferences.ini`, `app/Manifests/` et
`app/custom-catalog.json` en plus des sources existantes ; les archives v1 restent lisibles
et restaurables. La restauration gère les swaps de fichiers et de dossiers sur les données du
jeu et de l’application, avec sauvegarde de sécurité et rollback. Les 128 tests incluent
`FullProfileBackupTests`.

### ZIP local

- Onglet **GitHub catalogue** : nouvelle zone « Installer un ZIP local » avec glisser-déposer ou choix de fichier (`localZipDropzone`, `localZipInput`). Le front lit le fichier par morceaux de 1 Mio, l’envoie en base64 via `local.upload` vers un fichier temporaire dans `Cache/Staging/local-upload-<token>.zip`, puis appelle `local.analyze`.
- `Core/LocalPluginService.cs` vérifie que le ZIP est sûr avec `ArchivePlanner.Plan` et qu’il contient au moins un descripteur `.plugin` lisible (racine `<Plugin>` + `<Information>`). Il préremplit nom/version/auteur (compendium s’il existe, sinon descripteur), la description et un identifiant local déterministe dans la plage `2_000_000_000..2_146_999_999` (SHA-256 de l’identité du descripteur). Cette plage reste dans les limites d’un `int`.
- Le formulaire `localZipDialog` permet de modifier **nom affiché**, **version**, **auteur**. L’installation passe par `PluginInstallService.InstallAsync` avec les nouveaux paramètres optionnels `localArchives` et `stripCompendiumIds` : copie de l’archive locale au lieu du téléchargement, puis retrait des fichiers `.plugincompendium` du plan installé tout en conservant les dépendances lues. Cela évite que le scanner voie le même plugin deux fois (ID compendium + ID local).
- Un plugin local géré est visible dans **My plugins** grâce à `installedOnly` (désormais construit même sans flux chargé) : badge **Local ZIP**, désinstallation individuelle via `data-local-uninstall`/`uninstallLocalPlugin`. Il est exclu de la sélection multiple « gérée par l’app » comme les plugins GitHub.
- Les ZIP locaux ne sont pas mis en cache de téléchargement (pas de source distante) et ne sont pas mis à jour automatiquement.
- Commandes bridge : `local.upload`, `local.analyze`, `local.cancel`, `local.install`.

### Collections partageables `.lpcpack`

- `Core/PluginCollectionService.cs` définit un format ZIP avec `collection.json` (`format: lotro-plugin-checker-collection`, `schemaVersion: 1`, nom/auteur/description/date, liste d’entrées) et, pour les plugins locaux, des archives imbriquées `archives/<id>.zip`.
- Entrées :
  - `lotrointerface` : ID + nom + version installée (référence, résolue contre le flux actuel à l’import) ;
  - `github` : dépôt normalisé + nom affiché + préférences de motif/prérelease + tag si connu (ou dernière release correspondante) ;
  - `local` : ID local + nom/version/auteur + archive ZIP jointe.
- **My plugins** : boutons Export/Import dans `collectionShareBar`. L’export ouvre `collectionExportDialog` (nom de collection prérempli, auteur, description, cases à cocher pour chaque plugin installé officiel/GitHub/local). Les plugins locaux sélectionnés sont joints automatiquement à l’archive ; les officiels/GitHub restent des références.
- L’import (`collection.pick`) ouvre un `.lpcpack`, le copie en staging sous un token, et affiche `collectionImportDialog` : métadonnées, entrées, versions déjà installées, entrée officielle absente du flux signalée, cases à cocher. Rien n’est installé avant soumission.
- `collection.install` traite : les entrées officielles en lot via `PluginInstallService.InstallAsync` (session WebView2/Cloudflare comme un install normal), les GitHub en ajoutant/mettant à jour la source puis en installant la release choisie, les locales en extrayant l’archive jointe dans un fichier temporaire puis en appelant le pipeline local. Chaque résultat est rapporté (`installed`/`updated`/`upToDate`/`skipped`/`failed`). `collection.cancel` supprime le fichier de staging.
- `collection.export` et `collection.install` sont les commandes d’écriture ; `collection.pick` ouvre le sélecteur natif.
- Correction associée : `MainForm.JsonOptions` sérialise désormais les enums en texte (`JsonStringEnumConverter`) pour que le front compare correctement `outcome`.

### Validation et paquets locaux

- Tests ajoutés dans `LotroPluginChecker.Tests/LocalShareTests.cs` : métadonnées/refus d’un faux ZIP, installation locale via le pipeline avec retrait du compendium, reconnaissance d’un ZIP officiel (ID + nom normalisé, comparaison de versions), aller-retour collection avec ZIP local. **127 tests réussis** le 2026-12-20.
- Un ZIP local qui contient un `.plugincompendium` avec le même ID et le même nom normalisé qu’une entrée du flux officiel est géré comme ce plugin LOTRO Interface (identité officielle, compendium conservé) ; sa version embarquée est comparée à celle du flux (identique / ZIP plus récent / ZIP plus ancien → mise à jour proposée). Sinon il reste un plugin local.
- Les doublons inter-sources sont détectés par nom normalisé lors des imports de collection et ignorés (`collection.duplicate_other_source`) ; les installations directes bloquent aussi une collision avec un plugin déjà installé d’une autre source.
- Rendu UI headless testé avec un état de démonstration (officiel + GitHub + local) : badges présents et dialogue d’export ouvert avec 3 lignes. Vérifier encore manuellement le glisser-déposer réel et l’import d’un `.lpcpack` sur une machine/profil vierge.
- `artifacts/` contient les paquets locaux **1.0.0-rc.2** (`portable-rc2/LotroPluginChecker.exe`, portables standard/lite, installateur EXE et ZIP, `SHA256SUMS.txt`). `artifacts/` est ignoré par Git.
- Publication : la RC2 est poussée sur `main` et taguée `v1.0.0-rc.2` ; le workflow la publie en `--latest` avec 6 assets. Les posts forum/Discord ont été mis à jour pour les sauvegardes complètes tout en gardant les captures existantes. Une nouvelle capture ne sera nécessaire que pour un gros changement d’interface.

### Limites connues de la RC1/RC2

- Le ZIP local doit contenir un `.plugin` lisible ; un simple `.plugincompendium` ou un dossier de fichiers Lua est refusé. Les dépendances déclarées dans un compendium sont lues avant le retrait du fichier, mais le paquet local est suivi par une seule identité (celle du premier descripteur) ; les bundles de plusieurs plugins sont donc déconseillés.
- Un plugin local dont le nom correspond à un plugin officiel déjà installé déclenche la confirmation « Installer quand même » comme un plugin GitHub.
- Les collections n’exportent que les plugins locaux **gérés** par l’application (manifeste présent, par ex. installés depuis le ZIP local ou adoptés). Un dossier sauvage non adopté n’est pas archivé automatiquement.
- L’import de collection n’a pas de case d’override de collision : une entrée GitHub/locale en collision est signalée en échec ; il faut l’installer manuellement avec confirmation.
- Un import partiel (une entrée en échec) laisse les autres entrées installées et supprime le fichier de staging ; le résultat détaille chaque entrée.

## 8. RC3 — 2026-12-22

### Téléchargements, progression et démarrage

- **Faux défi Cloudflare** : `PrepareDownloadSessionAsync` attendait `document.readyState === 'complete'` puis affichait l’overlay après 7 s sans vérifier la présence d’un vrai défi. Le journal montrait une fiche de plugin normale prête en 10,96 s. `Services/CloudflarePagePolicy.cs` détecte maintenant le défi par le titre ou le DOM ; l’overlay n’est affiché que dans ce cas. Une page normale est prête dès que le DOM est `interactive` avec le bon hôte, le bon chemin et un titre valide. Le flux utilise le même filtre ; un délai sans défi donne `download.page_timeout` (traduit dans les 5 langues) et non `download.cloudflare`. Le bouton Annuler de l’overlay annule aussi une installation ou un import de collection.
- **Progression d’extraction** : `ArchivePlanner.ZipInstaller.ExtractToStagingAsync` signale chaque fichier (`FilesCompleted`, `FilesTotal`, `CurrentFile`, octets extraits) ; `PluginInstallService` émet le stade `extracting`, affiché dans le dialogue d’installation avec le compteur de fichiers et le fichier courant.
- **Progression de téléchargement** : le dialogue affiche la taille reçue sur la taille totale et une vitesse lissée (échantillons ≥ 300 ms), avec unités localisées (`o/ko/Mo/Go` en français).
- **Splash** : fond sombre maintenu jusqu’au rendu ; le splash n’est retiré qu’après une capture `CoreWebView2.CapturePreviewAsync` non triviale confirmant que l’interface est peinte. Les arcs dorés sont derrière leurs particules dans le sens de rotation.
- **WebView2 caché** : le second WebView2 n’est plus initialisé avant l’interface principale ; il est créé à la première utilisation (rafraîchissement, installation, import de collection). Un échec d’initialisation est mémorisé et remonte `feed.browser_unavailable`.
- **Prérequis** : `.NET Desktop Runtime 8 x64` documenté dans `DEV-SETUP.md` et ce handoff ; le SDK local reste dans `%USERPROFILE%\.dotnet` et le runtime 8.0.34 a réajouté `C:\Program Files\dotnet\` au PATH machine.

### Validation et publication

- **140 tests réussis**, build sans avertissement, localisations `fr, en, de, es, it` OK (672 clés par langue).
- Tests RC3 ajoutés : `CloudflarePagePolicyTests.cs`, `ExtractionProgressTests.cs`, un test de fond de démarrage dans `WebAssetTests.cs`.
- Publication : tag annoté `v1.0.0-rc.3`, workflow **Release** en `--latest`, 6 assets. Les archives locales des releases `v1.0.0-beta.1` à `v1.0.0-rc.3` sont dans `local-releases/<tag>/`.
- Limite mesurée sur ce PC : le démarrage à froid avec profil WebView2 vierge reste d’environ 9–10 s ; différer le WebView2 caché n’a pas donné de gain net mesurable, le WebView2 principal et son premier rendu restant dominants.

## 9. RC4 — 2026-12-22

### Animation d’accueil allégée

- Le canvas de `heroParticles` ne tourne plus qu’à environ **15 images/s** (`setTimeout`, 66 ms), avec 18 particules au lieu de 34, une traîne de comète de 9 points au lieu de 18 et un DPR plafonné à 1,25. Le dégradé radial plein cadre recréé à chaque image a été retiré.
- Le canvas s’arrête quand l’accueil n’est pas la page visible, quand la fenêtre est masquée ou perd le focus ; il reprend au retour. `prefers-reduced-motion` reste respecté.
- Animations CSS continues supprimées : dérive du fond et de la grille de points du héros, pulsations/balayages de la navigation active, dérive des anneaux de la barre latérale. La rotation et le flottement du sigil sont **conservés visuellement**, mais pilotés par le même timer JavaScript à 15 Hz via des variables CSS et `transform` (au lieu d’animations CSS à 60 Hz). Les spinners fonctionnels et transitions courtes restent.
- Mesures locales (compteurs Windows `GPU Engine`, processus GPU WebView2, Overview au repos) : RC3 d’origine ≈ 12,7 % 3D + 6,6 % Copy sur le GPU dédié ; canvas allégé seul ≈ 1,0 % 3D + 1,9 % Copy ; sigil en animation CSS 60 Hz restaurée ≈ 2,6–3,0 % 3D + 8,7 % Copy (c’était donc bien un gros contributeur) ; sigil rotation + flottement pilotés à 15 Hz ≈ 1,4 % 3D + 1,9 % Copy. Aucune animation SMIL n’est utilisée : tout était CSS + canvas.

### Fermer après « Lancer le jeu »

- Nouvelle option dans les réglages du lanceur : **Fermer l’application après avoir lancé le jeu**, désactivée par défaut (`AppSettings.CloseAfterLaunch`).
- Une fois le lanceur démarré avec succès, `MainForm.LaunchAsync` planifie la fermeture de l’application après 350 ms ; un échec de lancement laisse l’application ouverte. Le réglage est enregistré par le même canal que les autres champs du lanceur.
- Libellé traduit dans les 5 langues (`launcher.closeAfterLaunch`). Test ajouté dans `SettingsTests.cs` pour la validation, la copie et la persistance du réglage : **141 tests réussis**.

### Validation et publication

- Build sans avertissement, **141 tests réussis**, **673 clés** de traduction valides par langue.
- Publication : tag annoté `v1.0.0-rc.4`, workflow Release en `--latest`, 6 assets ; l’archive locale est ajoutée dans `local-releases/v1.0.0-rc.4/`.
- Les releases `v1.0.0-beta.1` à `v1.0.0-rc.4` sont conservées localement dans `local-releases/<tag>/`.

## 10. RC5 — 2026-12-23

### Archives de plugins volumineuses

- `ArchivePlanner.MaxFileCount` passe de **5 000 à 50 000 fichiers**. Le plafond reste borné et la limite de **512 Mio décompressés** est conservée.
- Cas réels vérifiés après téléchargement : **RaidCue 1.3.2** (8 370 fichiers, 98,5 Mio) et **ParseGraph 2.1** (6 743 fichiers, 18,1 Mio). Le plan et l’extraction complète en staging réussissent pour les deux, avec la progression fichier par fichier.
- Deux tests ajoutés dans `PluginEngineTests.cs` : acceptation d’une archive de 8 400 fichiers et rejet au-dessus de la nouvelle limite. **143 tests réussis**, build sans avertissement.
- Publication : tag annoté `v1.0.0-rc.5`, workflow Release en `--latest`, 6 assets ; archive locale dans `local-releases/v1.0.0-rc.5/`.

## 11. RC6 — 2026-12-23

### Déploiement des gros plugins

- Le goulot était le commit de `InstallTransaction` : un `FileStream` asynchrone par fichier pour 8 370 fichiers, plus la recopie intégrale des anciens fichiers dans le backup.
- Le commit s’exécute maintenant sur un thread de travail (`Task.Run`) et utilise des opérations synchrones. Sur le même volume, les fichiers du staging sont déplacés par renommage vers le plugin et les anciens fichiers sont déplacés vers le backup ; sur un autre volume, un fallback de copie synchrone est utilisé. Le rollback et la restauration des fichiers obsolètes restent couverts par les tests existants.
- La progression `installing` est émise fichier par fichier (`CommitProgress`) et affichée dans les 5 langues : `Installation de RaidCue : 1234/8370 fichiers — Arebel/RaidCue/...`.
- Benchmarks locaux hors téléchargement/UI, avec callback de progression : RaidCue passe d’environ **101 s à 9,1 s** au déploiement initial (mise à jour : **93 s → 15,7 s**) ; ParseGraph de **55,6 s à 6,6 s** (mise à jour : **53 s → 12,8 s**).
- Les manifestes ne sont pas le goulot : `1344.json` = 499 637 octets (8 370 fichiers), `1288.json` = 390 874 octets (6 743 fichiers) ; lecture+parse ≈ 60 ms et sérialisation+écriture atomique ≈ 10 ms pour RaidCue. `backup.json` correspondant ≈ 500 Ko ; les 98,5 Mo/12,7 Mo du dossier `Backups` sont les anciens fichiers eux-mêmes, volontairement conservés.
- Compression JSON étudiée puis abandonnée : gzip économiserait ≈ 3 Mo sur ≈ 278 Mo de données (les sauvegardes complètes dominent). Pas de changement de format.
- Validation : **143 tests réussis**, build sans avertissement, **674 clés** de traduction valides par langue. Publication : tag `v1.0.0-rc.6`, workflow Release en `--latest`, 6 assets ; archive locale `local-releases/v1.0.0-rc.6/`.

## 12. Migration .NET 10 — 2026-12-25

- .NET 8 est hors support depuis le 10 novembre 2026. Le SDK **10.0.405** (LTS) a été installé localement dans `%USERPROFILE%\.dotnet` avec le Desktop Runtime 10.0.16 (archive ZIP officielle : 303 609 984 octets). Le SDK 8.0.428 et ses composants locaux (packs, shared, templates, manifests) ont ensuite été supprimés : 694,7 Mo libérés, `.dotnet` final 793,8 Mo avec le SDK 10 seul. Le runtime 8.0.34 machine dans `C:\Program Files\dotnet` reste présent (sans SDK).
- `LotroPluginChecker.csproj` et `LotroPluginChecker.Tests.csproj` ciblent `net10.0-windows`. Les workflows `build.yml` et `release.yml` utilisent `dotnet-version: "10.0.x"`.
- Prérequis, commandes `winget` et dépannage passés à .NET 10 dans `DEV-SETUP.md` ; les cinq README annoncent `.NET 10, WinForms + WebView2`.
- Validation locale avec le SDK 10.0.405 : build Release **0 avertissement, 0 erreur**, **143 tests réussis** sur `net10.0-windows`. La compilation de l’ancienne cible net8 avec le SDK 10 passait aussi avant migration.
- Version publiée : **1.0.0 stable** (pas de RC7), tag annoté `v1.0.0`, 6 assets, archive locale `local-releases/v1.0.0/`. Les paquets sont non signés faute de certificat ; le workflow émet un avertissement et les notes contiennent « Unsigned build ». `scripts/sign.ps1` et les secrets restent prêts pour une signature ultérieure via SignPath Foundation.

## 13. Évaluation 7-Zip et optimisation de l’extraction — 2026-12-25

### 7-Zip : licence compatible mais performance insuffisante

- Licence officielle 7-Zip : GNU LGPL 2.1 ou ultérieure pour la plupart du code, BSD 2/3 clauses pour certains composants et restriction unRAR pour le code RAR de `7z.dll` ; la redistribution binaire est possible en reproduisant les informations de licence. `7za.exe` x64 de l’édition Extra 26.06 pèse 1 328 640 octets (+ `License.txt` 5 188 octets).
- `7zr.exe` 26.06 (600 064 octets) ne sait pas lire un ZIP : testé sur RaidCue, code de sortie 2 « Cannot open the file as archive ». `7za.exe` 26.06 x64, qui lit bien les ZIP, a extrait RaidCue en 10,51 s/10,19 s et ParseGraph en 8,90 s/7,48 s dans `%TEMP%`, contre environ 5–6 s pour l’extraction C# actuelle sur la même machine. Aucun gain, donc **7-Zip n’est pas embarqué ni retenu**.
- Les variantes C# parallèles à 2 ou 4 travailleurs ont aussi été benchmarkées sans gain stable sur RaidCue ; elles n’ont pas été retenues pour éviter d’ouvrir plusieurs handles ZIP et de complexifier la progression.

### Implémentation retenue dans le code C#

- `ZipInstaller.ExtractToStagingAsync` exécute maintenant son cœur sur un thread de travail (`Task.Run`) avec des flux synchrones, sans `await` par fichier. Le buffer de 80 Kio est loué une seule fois via `ArrayPool<byte>.Shared`, puis rendu en `finally`.
- Chaque dossier cible unique n’est créé qu’une fois (`HashSet`), au lieu d’appeler `Directory.CreateDirectory` à chaque fichier. La progression fichier par fichier et le contrôle de la limite de 512 Mio sont conservés.
- Résultat sur RaidCue 1.3.2 : médiane **5,21 s** (extraction dans `%TEMP%`, avec callback de progression) contre une médiane d’environ **5,37 s** avant ; ParseGraph 2.1 : médiane **4,25 s** contre environ **5,24 s**. Les temps varient selon le cache et Defender ; la boucle n’effectue plus de lectures/écritures asynchrones fichier par fichier et reste sur un thread de travail, hors du thread UI.
- Validation : build Release **0 avertissement, 0 erreur**, **144 tests réussis** sous `net10.0-windows` (nouveau test d’un fichier plus grand que le buffer), **674 clés** de traduction par langue. Publication : version stable **1.0.1**, tag annoté `v1.0.1`, run Release en `--latest`, 6 assets, archive locale `local-releases/v1.0.1/`. Release non signée, mention « Unsigned build » dans les notes.

## 14. Gestion des versions et sauvegardes de configuration — 2026-12-25

- Les backups de plugins d’une mise à jour réussie ne sont plus conservés indéfiniment : `InstallTransaction.CleanupCompletedBackups` les supprime au démarrage suivant (les archives `Profiles` sont exclues). Le cache des téléchargements garde le dernier ZIP installé ; pour les plugins GitHub et ajoutés manuellement, `DownloadCacheService` conserve aussi les deux ZIP de versions antérieures. Les installations ZIP locales sont désormais mises en cache comme les autres.
- Avant toute mise à jour d’un plugin existant, `ProfileBackupService` crée un ZIP de configuration uniquement (`PluginData`, layouts, préférences, keymap) dans `Backups\Profiles`, avec rotation automatique à **3** archives (`IsAutomaticUpdateBackup`). Ces archives restent restaurables depuis la page Backups avec le mécanisme existant.
- `PluginUpdateJournal` ajoute un historique JSONL local (`update-journal.jsonl`) et la page Backups affiche les dernières mises à jour, avec un bouton de revert pour les plugins officiels. Le revert retélécharge la version précédente depuis LOTRO Interface puis restaure la sauvegarde de configuration liée.
- Les détails d’un plugin officiel permettent de charger la liste des versions antérieures et d’installer une version choisie sans changer le bouton principal, qui reste sur la dernière version.
- Vérification de la sélection catalogue multi-pages dans `app.js` : les boutons de pagination modifient seulement `app.catalog.page`, ne vident jamais `app.catalog.selected`, `pruneSelection` conserve les entrées encore sélectionnables et la barre de sélection compte tout le catalogue, pas seulement la page courante.
- Diagnostic OneDrive du 2026-12-25 : sur une réinstallation de RaidCue, l’extraction prend ~13 s, la sauvegarde de configuration ~1,6 s, puis les 8 370 déplacements fichier par fichier vers le backup prennent ~21 s sans événement de progression, et les 8 370 nouveaux placements ~16 s. Le filtre OneDrive ralentit donc chaque renommage unitaire, contrairement au benchmark `%TEMP%`. `InstallTransaction.FindBulkPrefix` choisit désormais un dossier dédié couvrant ≥50 % des fichiers (`Arebel/RaidCue`), y compris pour les petits plugins : ancien dossier renommé en un coup dans le backup, dossier extrait renommé en un coup à sa place, seuls les rares fichiers frères restent traités fichier par fichier. Un dossier contenant des fichiers non suivis, partagé avec un autre manifeste ou sur un autre volume retombe sur la transaction fichier par fichier. Mesure après swap : commit ~1,2 s au lieu de ~37 s. La petite pause restante est l’autosave de configuration (~1,6 s), désormais annoncée dans la progression.
- Validation locale : build sans avertissement, **146 tests réussis**, **698 clés** de traduction par langue. Modifications non publiées.

## 15. Démarrage, sauvegardes paresseuses et téléchargement en validation — 2026-12-29

- Le `bootstrap` ne calcule plus l’état de la page Backups : `GetBackupsViewAsync` est chargé à la demande via `backups.state` quand la page est ouverte. On évite ainsi l’inspection des ZIP et le comptage récursif du dossier Plugins au démarrage. Les manifestes sont lus en parallèle (`Task.WhenAll`).
- Mesures sur le profil local : premier essai avant optimisation ~21 s jusqu’au rendu ; après optimisation ~4,6 s à chaud, avec `bootstrap` ~2,8 s (manifestes ~50 ms, scan ~2,4 s, enrichissement ~0,27 s). L’initialisation WebView2 reste ~0,7 s. Un petit indicateur en bas à droite apparaît pendant le chargement paresseux des backups ou un rafraîchissement du flux.
- `AddonDownloader` retente une fois les erreurs réseau/TLS transitoires puis renvoie `download.network_error` (traduit) au lieu de `install.unexpected`. Un HTTP 403 d’un hôte `*.lotrointerface.com` est traité comme `download.pending_validation` : « Probablement en cours de validation par LOTRO Interface. Réessayez plus tard… ».
- Validation : build sans avertissement, **147 tests réussis**, **700 clés** de traduction par langue. Publication : version stable **1.1.1**, tag annoté `v1.1.1`, run Release en `--latest`, 6 assets, archive locale `local-releases/v1.1.1/`.
