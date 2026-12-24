# LOTRO Plugin Checker

[English](#english) · [Français](#français) · [Deutsch](#deutsch) · [Español](#español) · [Italiano](#italiano)

[![Latest release](https://img.shields.io/github/v/release/FHoulbreque/LotroPluginChecker?display_name=tag&sort=date)](https://github.com/FHoulbreque/LotroPluginChecker/releases/latest)

**[⬇ Download the latest Windows release](https://github.com/FHoulbreque/LotroPluginChecker/releases/latest)** — installer (EXE and ZIP) and portable ZIP packages are attached to the release.

**EN** · Check, install, update and back up your *The Lord of the Rings Online* plugins from the LOTRO Interface XML feed.
**FR** · Vérifie, installe, met à jour et sauvegarde vos plugins pour *The Lord of the Rings Online*, à partir du flux XML de LOTRO Interface.
**DE** · Prüft, installiert, aktualisiert und sichert Ihre Plugins für *Der Herr der Ringe Online* anhand des XML-Feeds von LOTRO Interface.
**ES** · Comprueba, instala, actualiza y guarda copias de tus plugins de *The Lord of the Rings Online* desde el feed XML de LOTRO Interface.
**IT** · Verifica, installa, aggiorna ed esegue il backup dei tuoi plugin di *The Lord of the Rings Online* dal feed XML di LOTRO Interface.

---

## English

**LOTRO Plugin Checker** is a small Windows desktop application (.NET 10, WinForms + WebView2) that manages LOTRO plugins without a separate browser or manual ZIP handling. The interface is available in **French, English, German, Spanish and Italian**. The system language is detected at startup; if it is not supported, English is used. An explicit choice is kept.

**AI-assisted development:** this project was developed with the help of artificial intelligence (AI), including code generation, debugging, documentation and visual design. All changes are reviewed and tested before release; the author remains responsible for the project.

**Cloudflare / human verification:** the tool is designed to handle the Cloudflare checks that protect LOTRO Interface. For the feed and before downloading a plugin, it uses an embedded WebView2 session that opens the relevant page inside the application. If Cloudflare asks for confirmation, click the verification box or challenge manually; once validated, the current operation continues automatically.

![Overview](docs/screenshots/forum-overview-en.png)

### Features

- **Plugin list**: refreshed automatically on every application start, then at a configurable interval while the app stays open (15 min, 30 min by default, 1, 2 or 4 hours; optional, enabled by default), or manually with **Verify**. LOTRO Interface may ask for a human check: if an “I am human” box appears, tick it in the embedded window.
- **Downloads**: the session obtained from LOTRO Interface is reused to install archives, so you do not have to sign in again.
- **Diagnosis** walks the `Plugins` folder, reads `.plugincompendium` files and local manifests, and reports *Not installed*, *Up to date*, *Update available*, *Local version newer* or *Versions differ*.
- **Catalogue**: search ignoring accents, categories, status filters, sorting, pagination, detail dialogs and multi-selection.
- **Other sources — GitHub and local ZIPs**: add public GitHub repositories (custom name, ZIP pattern, pre-releases and release selection) and install plugins from ZIP archives that do not come from the official feed. Drop a local ZIP on the **Other sources** page; its `.plugin` descriptor is checked and its name/version/author can be edited for a custom plugin. A ZIP carrying a matching official `.plugincompendium` is recognised as its LOTRO Interface plugin and its embedded version is compared with the feed.
- **Shareable collections**: export selected installed plugins as `.lpcpack` files and import them with a preview. Official and GitHub entries are references (ID/version or repository/tag); local or off-repository plugins are embedded as ZIP archives. Entries already installed from another source are skipped instead of creating duplicates.
- **GitHub and local badges**: GitHub plugins carry a GitHub badge, local ZIPs a Local ZIP badge, and the same-name collision protection covers official, GitHub and local installations.
- **Install / update**: ZIP archives only, path and size validation, MD5 verification when advertised, dependencies from the downloaded `.plugincompendium` queued automatically when present in the feed.
- **Required Turbine Utilities**: if Turbine Utilities (id 1064) is missing at startup, it is installed automatically; it is protected against uninstallation from the interface. Turbine Examples remains optional in the catalogue.
- **Reversible by design**: replaced files are copied to `%LOCALAPPDATA%\LotroPluginChecker\Backups` before writing. On failure or cancellation, previous files are restored automatically. Old files are removed only when tracked by the app manifest.
- **Uninstall**: offered for plugins installed (or reinstalled) by the app. Only tracked files are removed after confirmation; a temporary copy is kept only for rollback during the operation and deleted on success. `PluginData` and neighbouring plugins are left alone.
- **Backups** page: creates a full profile ZIP with installed Plugins, `lotro.keymap` (keybindings), `UserPreferences.ini` (client preferences), `PluginData`, `ui\layouts`, `ui\skins`, the app plugin manifests and custom GitHub sources; lists archives and restores or deletes them (with confirmation). **A safety backup of the current state is always taken first** and can itself be restored. Close and restart LOTRO after restoring keybindings or plugins. A **download cache** lists the last successfully downloaded archive of each plugin; that archive is reused for installation when its version and MD5 match the feed. The cache is not included in backups, can be purged on demand, and archives are deleted automatically after 31 days.
- **App updates**: reads GitHub releases (24-hour cache), shows an alert with a **Download update** button (and **Later**) when a newer version is available, and never installs automatically. The current public stable release is `1.0.0`; beta/RC users may receive a newer pre-release or the final stable release, while stable users are never offered pre-releases.
- **Interface**: light, dark or system theme, five languages (French, English, German, Spanish, Italian), system-language detection with English fallback, remembered choice, no telemetry.
- **Game launcher**: the **Launch game** button opens the official LOTRO launcher, OneLauncher, your custom Steam entry or any executable configured in **Settings**. Installed launchers and OneLauncher’s non-Steam shortcut are detected automatically; the Steam entry is opened with its full shortcut ID so the Steam overlay is preserved.

### Interface skins

LOTRO Interface also hosts genuine **UI skins** (113 entries in OneLauncher’s local cache: “Graphical Modifications (Skins)”, “LotRO Complete Sets”, “LotRO Compilations”…). They belong in `Documents\The Lord of the Rings Online\ui\skins\<Name>\` and are selected in the game’s interface options, not loaded from `Plugins`. The `fav/plugincompendium.xml` feed is a plugin feed: the only entry categorised “Graphical Modifications Skins” is *ControllerMod*, whose own instructions say to extract it into `Plugins`. Real skins are therefore not offered for installation here, but they **are archived and restored** as part of `ui\skins` on the Backups page. Saved UI layouts use `/ui layout save <name>` and `/ui layout load <name>` and live in `ui\layouts`.

### Install and use

1. Download the Inno Setup installer or portable ZIP from [GitHub releases](https://github.com/FHoulbreque/LotroPluginChecker/releases). Windows 10/11 x64 and WebView2 Runtime are required. The installer lets you choose the install and Start Menu folders, creates a launch shortcut and a Desktop shortcut (checked by default), and includes an uninstaller. The default mode is per-user; elevation is only requested if you choose an all-users install. An installed copy keeps its data in `%LOCALAPPDATA%\LotroPluginChecker` regardless of the install mode. Settings, caches and backups are preserved by default on update or uninstall. At uninstall time, a checkbox lets you also delete that data; it is unchecked by default. During an in-place upgrade, a separate upgrade option lets you optionally erase the existing data. The same AppId and data folder are retained. The portable ZIP is fully self-contained: its settings, cache, backups and WebView2 profile live only in the `data` folder next to the executable.
2. On first start, check the auto-detected `Plugins` folder, then click **Verify** to load the feed.
3. Install or update from the **Catalogue** (single or multiple selection). Close LOTRO before changing plugins when files may be locked.
4. **Backups** archives `PluginData`, saved `.layout` files and `ui\skins`; restoring requires LOTRO to be closed.
5. Current builds are unsigned until a certificate is configured, so SmartScreen may show “More info → Run anyway” on first launch.

### Development, tests and releases

```powershell
dotnet restore LotroPluginChecker.sln
dotnet build LotroPluginChecker.sln -c Release
dotnet test LotroPluginChecker.Tests/LotroPluginChecker.Tests.csproj -c Release --no-build
  pwsh -File scripts/build-release.ps1 -Version 1.0.0
```

- **Versioning**: SemVer `MAJOR.MINOR.PATCH`; single source of truth in `Directory.Build.props`; see [VERSIONING.md](VERSIONING.md) and [CHANGELOG.md](CHANGELOG.md). Pushing a `vX.Y.Z` tag runs [.github/workflows/release.yml](.github/workflows/release.yml): tests, build, Inno Setup installer, GitHub release with notes and `SHA256SUMS.txt`.
- **Signing**: `scripts/sign.ps1` invokes **signtool** (SHA-256, RFC 3161 timestamp) on `LotroPluginChecker.exe`, then on the installer. Set GitHub secrets `CODE_SIGN_PFX_BASE64` and `CODE_SIGN_PFX_PASSWORD` (or locally `CODE_SIGN_PFX_PATH` / `CODE_SIGN_PFX_PASSWORD`, or `CODE_SIGN_CERT_THUMBPRINT`). Without a certificate, the release is built unsigned, including stable releases; CI emits a warning and adds an unsigned-build notice to the release notes. `main` CI works without one. A public certificate can be supplied later or obtained through the free [SignPath Foundation](https://signpath.org/) programme for eligible open-source projects.
- **Built-in update check** calls `https://api.github.com/repos/FHoulbreque/LotroPluginChecker/releases?per_page=30`; no personal data is sent and no installer runs automatically.

### License

**MIT** — a short, permissive and widely recognised open-source licence suitable for this small tool and for code reuse. See [LICENSE](LICENSE). Apache-2.0 is a good alternative if you want an explicit patent grant; GPL-3.0 is preferable if derivatives must remain open source.

---

## Français

**LOTRO Plugin Checker** est une petite application de bureau Windows (.NET 10, WinForms + WebView2) pour gérer les plugins LOTRO sans ouvrir de navigateur ni manipuler les archives ZIP à la main. Son interface est disponible en **français, anglais, allemand, espagnol et italien**. La langue du système est détectée au démarrage ; si elle n’est pas prise en charge, l’anglais est utilisé. Un choix explicite reste prioritaire.

**Développement assisté par IA :** ce projet a été développé avec l’aide de l’intelligence artificielle (IA), notamment pour la génération de code, le débogage, la documentation et le design visuel. Toutes les modifications sont relues et testées avant publication ; l’auteur reste responsable du projet.

**Cloudflare / vérification humaine :** l’outil est conçu pour gérer les contrôles Cloudflare qui protègent LOTRO Interface. Pour le flux et avant de télécharger un plugin, il utilise une session WebView2 intégrée qui ouvre la page concernée dans l’application. Si Cloudflare demande une confirmation, cochez la case ou validez le défi manuellement ; une fois la validation faite, l’opération en cours reprend automatiquement.

### Fonctionnalités

- **Liste des plugins** : rechargée automatiquement à chaque ouverture de l’application, puis à une fréquence configurable tant qu’elle reste ouverte (15 min, 30 min par défaut, 1, 2 ou 4 heures ; option désactivable, activée par défaut), ou manuellement avec **Vérifier**. LOTRO Interface peut demander une vérification humaine : si une case « Je suis un humain » apparaît, cochez-la dans la fenêtre intégrée.
- **Téléchargements** : la session obtenue auprès de LOTRO Interface est réutilisée pour installer les archives, sans que vous ayez à vous reconnecter.
- **Diagnostic** : parcourt récursivement le dossier `Plugins`, lit les `.plugincompendium` et les manifestes locaux, puis affiche les statuts *Non installé*, *À jour*, *Mise à jour*, *Version locale plus récente* ou *Versions différentes*.
- **Catalogue** : 341 entrées dans le flux public actuel, recherche insensible aux accents, catégories, filtres, tri, pagination, fiches détaillées et sélection multiple.
- **Autres sources — GitHub et ZIP locaux** : ajoutez des dépôts GitHub publics (nom personnalisé, motif ZIP, préreleases et sélection de release) et installez des plugins depuis des archives ZIP qui ne viennent pas du flux officiel. Déposez un ZIP local dans la page **Autres sources** ; son descripteur `.plugin` est vérifié et son nom/version/auteur peut être modifié pour un plugin personnalisé. Un ZIP contenant un `.plugincompendium` officiel correspondant est reconnu comme son plugin LOTRO Interface et sa version embarquée est comparée au flux.
- **Collections partageables** : exportez une sélection de plugins installés en `.lpcpack` et importez-les avec un aperçu. Les entrées officielles et GitHub sont des références (ID/version ou dépôt/tag) ; les plugins locaux ou hors dépôt sont joints en archives ZIP. Les entrées déjà installées depuis une autre source sont ignorées pour éviter les doublons.
- **Badges GitHub et local** : les plugins GitHub portent un badge GitHub, les ZIP locaux un badge Local ZIP, et la protection contre les homonymes couvre les installations officielles, GitHub et locales.
- **Installation et mise à jour** : archives ZIP uniquement, contrôle des chemins et des tailles, empreinte MD5 si le flux la fournit, dépendances du `.plugincompendium` téléchargé ajoutées automatiquement si elles sont dans le flux.
- **Turbine Utilities requis** : si Turbine Utilities (id 1064) est absent au démarrage, il est installé automatiquement ; il est protégé contre la désinstallation depuis l’interface. Turbine Examples reste facultatif dans le catalogue.
- **Réversibilité** : chaque fichier remplacé est copié dans `%LOCALAPPDATA%\LotroPluginChecker\Backups` avant écriture. En cas d’échec ou d’annulation pendant l’écriture, les fichiers précédents sont restaurés automatiquement. Les anciens fichiers ne sont effacés que s’ils sont suivis par le manifeste de l’application.
- **Désinstallation** : proposée pour les plugins installés ou réinstallés par l’application. Seuls leurs fichiers suivis sont supprimés après confirmation ; une copie temporaire ne sert qu’au rollback pendant l’opération puis est supprimée en cas de succès. Les réglages `PluginData` et les plugins voisins sont conservés.
- **Sauvegardes** : une page dédiée crée un ZIP complet avec les plugins installés (`Plugins`), `lotro.keymap` (bindings clavier), `UserPreferences.ini` (préférences client), `PluginData`, `ui\layouts`, `ui\skins`, les manifests de l’application et les sources GitHub personnalisées ; elle liste les archives et permet de les restaurer ou de les supprimer (avec confirmation). **Une sauvegarde automatique de l’état courant est toujours créée avant une restauration** ; elle peut elle-même être restaurée. Fermez puis redémarrez LOTRO après avoir restauré les bindings ou les plugins. Un **cache des téléchargements** liste la dernière archive téléchargée avec succès pour chaque plugin ; elle est réutilisée pour l’installation si sa version et son MD5 correspondent au flux. Le cache n’entre pas dans les sauvegardes, peut être purgé à la demande et ses archives sont supprimées automatiquement après 31 jours.
- **Mises à jour de l’outil** : consulte les releases GitHub (cache de 24 h), affiche une alerte avec un bouton **Télécharger la mise à jour** (et **Plus tard**) si une version plus récente existe et n’installe jamais rien automatiquement. La version publique stable actuelle est `1.0.0` ; un utilisateur de bêta/RC peut recevoir une pré-version plus récente ou la stable finale, un utilisateur stable ne reçoit jamais de pré-version.
- **Interface** : thème clair, sombre ou système, cinq langues (français, anglais, allemand, espagnol, italien), détection de la langue système avec repli anglais, choix mémorisé, aucune télémétrie.
- **Lancement du jeu** : le bouton **Lancer le jeu** ouvre le lanceur officiel LOTRO, OneLauncher, votre entrée Steam personnalisée ou un exécutable choisi dans **Paramètres**. Les lanceurs installés et le raccourci Steam non-Steam de OneLauncher sont détectés automatiquement ; l’entrée Steam est ouverte par son identifiant complet afin de conserver l’overlay Steam.

### Skins d’interface : ce qu’il faut savoir

LOTRO Interface héberge aussi de vrais **skins d’interface** (113 entrées dans le catalogue local de OneLauncher : « Graphical Modifications (Skins) », « LotRO Complete Sets », « LotRO Compilations »…). Ils ne s’installent pas dans `Plugins` mais dans `Documents\The Lord of the Rings Online\ui\skins\<Nom>\` et se sélectionnent dans les options d’interface du jeu. Le flux `fav/plugincompendium.xml` est un flux de plugins : vérification faite, son unique entrée classée « Graphical Modifications Skins » est *ControllerMod*, dont la notice demande elle-même de l’extraire dans `Plugins`. Les vrais skins ne sont donc pas proposés à l’installation par cet outil, mais ils sont **archivés et restaurés** avec `ui\skins` dans la page Sauvegardes. Le wiki confirme les commandes `/ui layout save <nom>` et `/ui layout load <nom>` pour les dispositions, stockées dans `ui\layouts`.

### Prérequis et installation

- Windows 10 ou 11 x64, avec **Microsoft Edge WebView2 Runtime** (généralement déjà présent).
- Téléchargez `LotroPluginChecker-Setup-<version>.exe` depuis les [releases GitHub](https://github.com/FHoulbreque/LotroPluginChecker/releases) ou utilisez l’archive portable `LotroPluginChecker-<version>-portable-win-x64.zip`.
- L’installateur Inno Setup est proposé en français/anglais/allemand, permet de choisir le dossier d’installation et le dossier du menu Démarrer, crée un raccourci de lancement et un raccourci Bureau (coché par défaut), et inclut un désinstalleur. Le mode par défaut est par utilisateur ; l’élévation n’est demandée que si vous choisissez une installation pour tous les utilisateurs. Les réglages et sauvegardes dans `%LOCALAPPDATA%\LotroPluginChecker` sont conservés par défaut lors d’une mise à jour ou d’une désinstallation. Au moment de la désinstallation, une case à cocher permet de supprimer aussi ces données ; elle est décochée par défaut. Lors d’une mise à jour en place, une option distincte permet d’effacer les données existantes si vous le souhaitez. Le même identifiant d’installation et le même dossier de données sont conservés.
- Les builds actuels ne sont pas signés tant qu’aucun certificat n’est configuré : SmartScreen peut afficher « Informations complémentaires → Exécuter quand même » au premier lancement.

### Utilisation

1. Au premier démarrage, vérifiez le dossier `Plugins` proposé (détection dans Documents, OneDrive et dossiers localisés) et cliquez sur **Vérifier** pour charger le flux.
2. Parcourez le **Catalogue**, installez ou mettez à jour depuis une fiche ou en lot. Fermez LOTRO avant de modifier des plugins si le client verrouille un fichier.
3. Utilisez **Sauvegardes** pour archiver `PluginData` (réglages des plugins), `ui\layouts` (dispositions enregistrées) et `ui\skins`. La restauration exige que LOTRO soit fermé.
4. Les réglages (dossier, URL du flux, langue, thème) sont dans **Paramètres**. La version installée stocke ses données dans `%LOCALAPPDATA%\LotroPluginChecker` et le désinstalleur propose de les supprimer. La version portable (EXE autonome et quelques DLL natives graphiques/WebView2 dans le ZIP) les stocke uniquement dans `data\` à côté de l’exécutable (réglages, cache, sauvegardes, manifestes et profil WebView2 compris).
   Le ZIP `portable-lite` est beaucoup plus léger mais nécessite le **.NET Desktop Runtime 10 x64** (le SDK n’est pas nécessaire). L’installateur et le ZIP portable standard embarquent déjà le runtime.

### Développement, tests et publication

```powershell
dotnet restore LotroPluginChecker.sln
dotnet build LotroPluginChecker.sln -c Release
dotnet test LotroPluginChecker.Tests/LotroPluginChecker.Tests.csproj -c Release --no-build

# Release locale complète (tests + publication self-contained + Inno Setup + sommes SHA-256)
pwsh -File scripts/build-release.ps1 -Version 1.0.0
```

- **Versionnement** : SemVer `MAJEUR.MINEUR.CORRECTIF`, source unique `Directory.Build.props`, détail dans [VERSIONING.md](VERSIONING.md), historique dans [CHANGELOG.md](CHANGELOG.md). Un tag `vX.Y.Z` déclenche [.github/workflows/release.yml](.github/workflows/release.yml), qui construit, teste, fabrique l’installateur Inno Setup et publie la release GitHub avec notes et `SHA256SUMS.txt`.
- **Signature** : `scripts/sign.ps1` utilise **signtool** (SHA-256 + horodatage RFC 3161) sur l’exécutable puis sur l’installateur. Configurez les secrets GitHub `CODE_SIGN_PFX_BASE64` et `CODE_SIGN_PFX_PASSWORD` (ou localement `CODE_SIGN_PFX_PATH` / `CODE_SIGN_PFX_PASSWORD`, ou `CODE_SIGN_CERT_THUMBPRINT`). Sans certificat, la release est compilée non signée, y compris pour une version stable ; la CI émet un avertissement et ajoute une mention aux notes de release. La CI de `main` reste utilisable. Un certificat public pourra être fourni plus tard ou obtenu via [SignPath Foundation](https://signpath.org/) pour l’open source.
- **Mise à jour intégrée** : `GET https://api.github.com/repos/FHoulbreque/LotroPluginChecker/releases?per_page=30`. Aucune donnée utilisateur n’est envoyée ; aucun installateur n’est lancé automatiquement.

### Licence

**MIT** — licence open source permissive, courte et largement reconnue, adaptée à ce petit outil et à la réutilisation de son code. Voir [LICENSE](LICENSE). Si vous préférez une clause de brevets explicite, Apache-2.0 est une alternative ; GPL-3.0 convient mieux si vous voulez imposer que les versions dérivées restent open source.

---

## Deutsch

**LOTRO Plugin Checker** ist eine kleine Windows-Desktopanwendung (.NET 10, WinForms + WebView2) zur Verwaltung von LOTRO-Plugins – ohne separaten Browser und ohne manuelles Entpacken. Die Oberfläche ist auf **Französisch, Englisch, Deutsch, Spanisch und Italienisch** verfügbar. Die Systemsprache wird beim Start erkannt; wird sie nicht unterstützt, wird Englisch verwendet. Eine ausdrückliche Auswahl bleibt erhalten.

**KI-unterstützte Entwicklung:** Dieses Projekt wurde mit Unterstützung künstlicher Intelligenz (KI) entwickelt, unter anderem für Codeerstellung, Fehlersuche, Dokumentation und visuelles Design. Alle Änderungen werden vor der Veröffentlichung geprüft und getestet; der Autor bleibt für das Projekt verantwortlich.

**Cloudflare / menschliche Verifizierung:** Das Programm ist für die Cloudflare-Prüfungen ausgelegt, die LOTRO Interface schützen. Für den Feed und vor dem Herunterladen eines Plugins verwendet es eine integrierte WebView2-Sitzung, die die betreffende Seite in der Anwendung öffnet. Wenn Cloudflare eine Bestätigung verlangt, kreuzen Sie das Kästchen an oder bestätigen Sie die Herausforderung manuell; danach wird der laufende Vorgang automatisch fortgesetzt.

### Funktionen

- **Plugin-Liste**: wird bei jedem Start der Anwendung und danach in einem konfigurierbaren Intervall neu geladen, solange sie geöffnet bleibt (15 Min., 30 Min. als Standard, 1, 2 oder 4 Stunden; abschaltbar, standardmäßig aktiviert), oder manuell über **Prüfen**. LOTRO Interface kann eine menschliche Prüfung verlangen: Erscheint ein Kästchen „Ich bin ein Mensch“, kreuzen Sie es im integrierten Fenster an.
- **Downloads**: Die bei LOTRO Interface erhaltene Sitzung wird zum Installieren der Archive wiederverwendet; Sie müssen sich nicht erneut anmelden.
- **Diagnose** durchsucht den Ordner `Plugins`, liest `.plugincompendium`-Dateien und lokale Manifeste und zeigt *Nicht installiert*, *Aktuell*, *Aktualisierung verfügbar*, *Lokale Version neuer* oder *Versionen unterschiedlich*.
- **Katalog**: akzentunabhängige Suche, Kategorien, Statusfilter, Sortierung, Seiten, Detailansichten und Mehrfachauswahl.
- **Weitere Quellen — GitHub und lokale ZIPs**: Fügen Sie öffentliche GitHub-Repositories hinzu (eigener Name, ZIP-Muster, Vorabversionen und Release-Auswahl) und installieren Sie Plugins aus ZIP-Archiven, die nicht aus dem offiziellen Feed stammen. Legen Sie ein lokales ZIP auf der Seite **Weitere Quellen** ab; die `.plugin`-Beschreibung wird geprüft und Name/Version/Autor können für ein eigenes Plugin angepasst werden. Ein ZIP mit passender offizieller `.plugincompendium` wird als LOTRO-Interface-Plugin erkannt und seine eingebettete Version mit dem Feed verglichen.
- **Teilbare Sammlungen**: Exportieren Sie ausgewählte installierte Plugins als `.lpcpack` und importieren Sie sie mit Vorschau. Offizielle und GitHub-Einträge sind Referenzen (ID/Version bzw. Repository/Tag); lokale oder nicht im Repository enthaltene Plugins werden als ZIP-Archive eingebettet. Bereits aus einer anderen Quelle installierte Einträge werden übersprungen, um keine Duplikate zu erzeugen.
- **GitHub- und Lokal-Badges**: GitHub-Plugins tragen ein GitHub-Badge, lokale ZIPs ein Local-ZIP-Badge, und der Schutz vor gleichnamigen Plugins gilt für offizielle, GitHub- und lokale Installationen.
- **Installieren / Aktualisieren**: nur ZIP-Archive, Prüfung von Pfaden und Größen, MD5-Prüfung falls angegeben, Abhängigkeiten aus dem heruntergeladenen `.plugincompendium` werden automatisch vorgemerkt, wenn sie im Feed vorhanden sind.
- **Turbine Utilities erforderlich**: Fehlt Turbine Utilities (ID 1064) beim Start, wird es automatisch installiert; es ist gegen die Deinstallation über die Oberfläche geschützt. Turbine Examples bleibt im Katalog optional.
- **Umkehrbar**: Zu ersetzende Dateien werden vor dem Schreiben nach `%LOCALAPPDATA%\LotroPluginChecker\Backups` kopiert. Bei Fehler oder Abbruch werden die vorherigen Dateien automatisch wiederhergestellt. Alte Dateien werden nur entfernt, wenn sie im App-Manifest erfasst sind.
- **Deinstallation**: für Plugins, die von der App installiert oder neu installiert wurden. Nur erfasste Dateien werden nach Bestätigung entfernt; eine temporäre Kopie dient während des Vorgangs nur dem Rollback und wird nach Erfolg gelöscht. `PluginData` und benachbarte Plugins bleiben erhalten.
- **Sicherungen**: Eine eigene Seite erstellt ein komplettes Profil-ZIP mit installierten Plugins, `lotro.keymap` (Tastenbelegung), `UserPreferences.ini` (Client-Einstellungen), `PluginData`, `ui\layouts`, `ui\skins`, den Plugin-Manifesten der Anwendung und benutzerdefinierten GitHub-Quellen; sie listet Archive und stellt sie wieder her oder löscht sie (mit Bestätigung). **Vor jeder Wiederherstellung wird automatisch eine Sicherung des aktuellen Zustands erstellt**, die selbst wiederhergestellt werden kann. Schließen und starten Sie LOTRO nach dem Wiederherstellen von Tastenbelegung oder Plugins neu. Ein **Download-Cache** listet das letzte erfolgreich heruntergeladene Archiv jedes Plugins; es wird zur Installation wiederverwendet, wenn Version und MD5 mit dem Feed übereinstimmen. Der Cache ist nicht Teil der Sicherungen, kann jederzeit geleert werden und Archivdateien werden nach 31 Tagen automatisch gelöscht.
- **App-Aktualisierungen**: prüft die GitHub-Releases (24-Stunden-Cache), zeigt bei neuer Version eine Meldung mit **Update herunterladen** (und **Später**) und installiert nie automatisch. Die aktuelle öffentliche stabile Version ist `1.0.0`; Beta-/RC-Nutzer können eine neuere Vorabversion oder die finale stabile Version erhalten, stabile Nutzer erhalten nie eine Vorabversion.
- **Oberfläche**: helles, dunkles oder Systemdesign, fünf Sprachen (Französisch, Englisch, Deutsch, Spanisch, Italienisch), Erkennung der Systemsprache mit englischem Fallback, gemerkte Auswahl, keine Telemetrie.
- **Spielstart**: Die Schaltfläche **Spiel starten** öffnet den offiziellen LOTRO-Launcher, OneLauncher, Ihren eigenen Steam-Eintrag oder ein in den **Einstellungen** gewähltes Programm. Installierte Launcher und die Nicht-Steam-Verknüpfung von OneLauncher werden automatisch erkannt; der Steam-Eintrag wird über seine vollständige Kurzbefehls-ID geöffnet, damit das Steam-Overlay erhalten bleibt.

### Oberflächen-Skins

LOTRO Interface beherbergt auch echte **UI-Skins** (113 Einträge im lokalen OneLauncher-Katalog: „Graphical Modifications (Skins)“, „LotRO Complete Sets“, „LotRO Compilations“…). Sie gehören nach `Documents\The Lord of the Rings Online\ui\skins\<Name>\` und werden in den Oberflächenoptionen des Spiels gewählt, nicht aus `Plugins` geladen. Der Feed `fav/plugincompendium.xml` ist ein Plugin-Feed: Der einzige Eintrag in der Kategorie „Graphical Modifications Skins“ ist *ControllerMod*, dessen Anleitung selbst das Entpacken nach `Plugins` verlangt. Echte Skins werden hier daher nicht zur Installation angeboten, aber auf der Seite **Sicherungen** als Teil von `ui\skins` **archiviert und wiederhergestellt**. Gespeicherte Layouts nutzen `/ui layout save <Name>` bzw. `/ui layout load <Name>` und liegen in `ui\layouts`.

### Installation und Bedienung

1. Inno-Setup-Installationsprogramm oder portables ZIP von den [GitHub-Releases](https://github.com/FHoulbreque/LotroPluginChecker/releases) laden. Erforderlich sind Windows 10/11 x64 und WebView2 Runtime. Das Installationsprogramm lässt Sie Installations- und Startmenüordner wählen, legt eine Startverknüpfung und eine Desktop-Verknüpfung an (standardmäßig aktiviert) und enthält eine Deinstallation. Standardmäßig wird pro Benutzer installiert; eine erhöhte Berechtigung wird nur bei einer Installation für alle Benutzer angefordert. Einstellungen und Sicherungen unter `%LOCALAPPDATA%\LotroPluginChecker` bleiben standardmäßig bei Update und Deinstallation erhalten. Bei der Deinstallation ermöglicht ein standardmäßig nicht angehaktes Kästchen, auch diese Daten zu löschen. Bei einem In-Place-Upgrade gibt es eine separate Option, vorhandene Daten auf Wunsch zu löschen. Dieselbe AppId und derselbe Datenordner werden beibehalten.
2. Beim ersten Start den erkannten `Plugins`-Ordner prüfen und auf **Prüfen** klicken, um den Feed zu laden.
3. Im **Katalog** einzeln oder mehrfach installieren/aktualisieren. LOTRO vorher schließen, falls Dateien gesperrt sein können.
4. **Sicherungen** archiviert `PluginData`, gespeicherte `.layout`-Dateien und `ui\skins`; für die Wiederherstellung muss LOTRO geschlossen sein.
5. Aktuelle Builds sind unsigniert, solange kein Zertifikat konfiguriert ist; SmartScreen kann beim ersten Start „Weitere Informationen → Trotzdem ausführen“ anzeigen.

### Entwicklung, Tests und Veröffentlichung

```powershell
dotnet restore LotroPluginChecker.sln
dotnet build LotroPluginChecker.sln -c Release
dotnet test LotroPluginChecker.Tests/LotroPluginChecker.Tests.csproj -c Release --no-build
pwsh -File scripts/build-release.ps1 -Version 1.0.0
```

- **Versionierung**: SemVer `MAJOR.MINOR.PATCH`, zentrale Quelle `Directory.Build.props`, Einzelheiten in [VERSIONING.md](VERSIONING.md) und [CHANGELOG.md](CHANGELOG.md). Ein Tag `vX.Y.Z` startet [.github/workflows/release.yml](.github/workflows/release.yml): Tests, Build, Inno-Setup-Installationsprogramm, GitHub-Release mit Hinweisen und `SHA256SUMS.txt`.
- **Signierung**: `scripts/sign.ps1` ruft **signtool** (SHA-256, RFC-3161-Zeitstempel) für `LotroPluginChecker.exe` und anschließend für das Installationsprogramm auf. GitHub-Secrets `CODE_SIGN_PFX_BASE64` und `CODE_SIGN_PFX_PASSWORD` setzen (lokal `CODE_SIGN_PFX_PATH` / `CODE_SIGN_PFX_PASSWORD` oder `CODE_SIGN_CERT_THUMBPRINT`). Ohne Zertifikat wird die Release unsigniert gebaut, auch bei stabilen Versionen; die CI gibt eine Warnung aus und ergänzt die Release Notes um einen Hinweis auf den unsignierten Build. Die `main`-CI läuft auch ohne. Ein öffentliches Zertifikat kann später bereitgestellt oder für geeignete Open-Source-Projekte kostenlos über die [SignPath Foundation](https://signpath.org/) beantragt werden.
- **Eingebaute Aktualisierungsprüfung**: `https://api.github.com/repos/FHoulbreque/LotroPluginChecker/releases?per_page=30`; es werden keine personenbezogenen Daten gesendet und keine Installationsprogramme automatisch gestartet.

### Lizenz

**MIT** — kurze, permissive und weit verbreitete Open-Source-Lizenz, passend für dieses kleine Werkzeug und die Wiederverwendung des Codes. Siehe [LICENSE](LICENSE). Apache-2.0 bietet sich bei Bedarf wegen der ausdrücklichen Patentklausel an; GPL-3.0 ist sinnvoll, wenn abgeleitete Werke freie Software bleiben müssen.

---

## Español

**LOTRO Plugin Checker** es una pequeña aplicación de escritorio para Windows (.NET 10, WinForms + WebView2) que permite gestionar los plugins de LOTRO sin abrir un navegador aparte ni manipular archivos ZIP a mano. La interfaz está disponible en **inglés, francés, alemán, español e italiano**. Al iniciarse se detecta el idioma del sistema; si no es compatible, se usa el inglés. La elección explícita del usuario siempre prevalece.

**Desarrollo asistido por IA:** este proyecto se ha desarrollado con ayuda de inteligencia artificial (IA), entre otros para la generación de código, la depuración, la documentación y el diseño visual. Todos los cambios se revisan y prueban antes de publicarse; el autor sigue siendo responsable del proyecto.

**Cloudflare / verificación humana:** la herramienta está diseñada para gestionar los controles de Cloudflare que protegen LOTRO Interface. Para el feed y antes de descargar un plugin, utiliza una sesión WebView2 integrada que abre la página correspondiente dentro de la aplicación. Si Cloudflare pide una confirmación, marque la casilla o valide el desafío manualmente; una vez validado, la operación en curso continúa automáticamente.

### Funcionalidades

- **Lista de plugins**: se recarga automáticamente cada vez que se abre la aplicación y después con una frecuencia configurable mientras permanece abierta (15 min, 30 min por defecto, 1, 2 o 4 horas; opción desactivable, activada por defecto), o manualmente con **Verificar**. LOTRO Interface puede pedir una verificación humana: si aparece una casilla «Soy humano», márquela en la ventana integrada.
- **Descargas**: la sesión obtenida en LOTRO Interface se reutiliza para instalar los archivos, sin necesidad de volver a iniciar sesión.
- **Diagnóstico**: recorre recursivamente la carpeta `Plugins`, lee los `.plugincompendium` y los manifiestos locales, y muestra los estados *No instalado*, *Al día*, *Actualización disponible*, *Versión local más reciente* o *Versiones diferentes*.
- **Catálogo**: 341 entradas en el feed público actual; búsqueda sin distinguir acentos, categorías, filtros de estado, orden, paginación, fichas detalladas y selección múltiple.
- **Otras fuentes — GitHub y ZIP locales**: añada repositorios públicos de GitHub (nombre personalizado, patrón ZIP, pre-releases y selección de release) e instale plugins desde archivos ZIP que no procedan del flujo oficial. Arrastre un ZIP local a la página **Otras fuentes**; se comprueba su descriptor `.plugin` y se pueden editar nombre/versión/autor para un plugin personalizado. Un ZIP con un `.plugincompendium` oficial correspondiente se reconoce como su plugin de LOTRO Interface y su versión incluida se compara con el flujo.
- **Colecciones compartibles**: exporte una selección de plugins instalados como `.lpcpack` e impórtelos con vista previa. Las entradas oficiales y de GitHub son referencias (ID/versión o repositorio/tag); los plugins locales o fuera de repositorio se incluyen como archivos ZIP. Las entradas ya instaladas desde otra fuente se omiten para no crear duplicados.
- **Insignias GitHub y local**: los plugins de GitHub llevan una insignia GitHub, los ZIP locales una Local ZIP, y la protección contra homónimos cubre instalaciones oficiales, GitHub y locales.
- **Instalación y actualización**: solo archivos ZIP; comprueba rutas y tamaños, verifica el MD5 cuando se indica y añade automáticamente las dependencias del `.plugincompendium` descargado cuando están en el feed.
- **Turbine Utilities requerido**: si falta Turbine Utilities (id 1064) al iniciar, se instala automáticamente; está protegido contra la desinstalación desde la interfaz. Turbine Examples sigue siendo opcional en el catálogo.
- **Reversible**: los archivos que se van a reemplazar se copian en `%LOCALAPPDATA%\LotroPluginChecker\Backups` antes de escribir. Si falla o se cancela la escritura, se restauran automáticamente los archivos anteriores. Los archivos antiguos solo se eliminan si están incluidos en el manifiesto de la aplicación.
- **Desinstalación**: disponible para los plugins instalados o reinstalados por la aplicación. Solo se eliminan sus archivos registrados tras confirmación; una copia temporal se usa únicamente para la reversión durante la operación y se borra si tiene éxito. Se conservan `PluginData` y los plugins vecinos.
- **Copias de seguridad**: una página dedicada crea un ZIP completo con los plugins instalados (`Plugins`), `lotro.keymap` (atajos de teclado), `UserPreferences.ini` (preferencias del cliente), `PluginData`, `ui\layouts`, `ui\skins`, los manifiestos de la aplicación y las fuentes personalizadas de GitHub; lista las copias y permite restaurarlas o eliminarlas (con confirmación). **Antes de cada restauración se crea siempre automáticamente una copia del estado actual**, que a su vez se puede restaurar. Cierre y reinicie LOTRO tras restaurar los atajos o los plugins. Una **caché de descargas** lista el último archivo descargado correctamente para cada plugin; se reutiliza para instalar cuando su versión y su MD5 coinciden con el feed. La caché no forma parte de las copias, puede purgarse a demanda y sus archivos se eliminan automáticamente a los 31 días.
- **Actualizaciones de la aplicación**: consulta las releases de GitHub (caché de 24 h), muestra una alerta con un botón **Descargar actualización** (y **Más tarde**) si existe una versión más reciente y nunca instala nada automáticamente. La versión pública estable actual es `1.0.0`; los usuarios de beta/RC pueden recibir una pre-release más reciente o la estable final, mientras que los usuarios estables nunca reciben pre-releases.
- **Interfaz**: tema claro, oscuro o del sistema; cinco idiomas (inglés, francés, alemán, español e italiano); detección del idioma del sistema con inglés como alternativa; elección recordada; ninguna telemetría.
- **Inicio del juego**: el botón **Iniciar juego** abre el lanzador oficial de LOTRO, OneLauncher, su entrada personalizada de Steam o un ejecutable elegido en **Ajustes**. Los lanzadores instalados y el acceso directo no Steam de OneLauncher se detectan automáticamente; la entrada de Steam se abre con su identificador completo para conservar la superposición de Steam.

### Skins de interfaz

LOTRO Interface también aloja **skins de interfaz** auténticos (113 entradas en la caché local de OneLauncher: «Graphical Modifications (Skins)», «LotRO Complete Sets», «LotRO Compilations»…). No se instalan en `Plugins`, sino en `Documents\The Lord of the Rings Online\ui\skins\<Nombre>\` y se seleccionan en las opciones de interfaz del juego. El feed `fav/plugincompendium.xml` es un feed de plugins: su única entrada de la categoría «Graphical Modifications Skins» es *ControllerMod*, cuyas instrucciones piden extraerlo en `Plugins`. Por tanto, las skins reales no se ofrecen para instalar aquí, pero sí se **archivan y restauran** dentro de `ui\skins` en la página Copias de seguridad. Los diseños de interfaz guardados usan `/ui layout save <nombre>` y `/ui layout load <nombre>` y se almacenan en `ui\layouts`.

### Instalación y uso

- Windows 10 u 11 x64, con **Microsoft Edge WebView2 Runtime** (normalmente ya instalado).
- Descargue `LotroPluginChecker-Setup-<version>.exe` o el ZIP portátil desde [GitHub releases](https://github.com/FHoulbreque/LotroPluginChecker/releases) o desde la página de LOTRO Interface. El ZIP portable estándar es autónomo; el ZIP `portable-lite` es más ligero, pero necesita el **.NET Desktop Runtime 10 x64**.
- El instalador Inno Setup permite elegir la carpeta de instalación y la del menú Inicio, crea un acceso directo de inicio y otro en el escritorio (marcado por defecto), e incluye un desinstalador. El modo predeterminado es por usuario; la elevación solo se solicita si elige una instalación para todos los usuarios. Los ajustes y las copias de seguridad de `%LOCALAPPDATA%\LotroPluginChecker` se conservan por defecto al actualizar o desinstalar. Al desinstalar, una casilla desmarcada por defecto permite borrar también esos datos. Durante una actualización in situ, una opción independiente permite borrar los datos existentes si se desea. Se conservan el mismo AppId y la misma carpeta de datos.
- Los builds actuales no están firmados mientras no haya un certificado configurado: SmartScreen puede mostrar «Más información → Ejecutar de todos modos» en el primer inicio.

1. Al iniciar, compruebe la carpeta `Plugins` propuesta (detección en Documentos, OneDrive y carpetas localizadas) y pulse **Verificar** para cargar el feed.
2. Recorra el **Catálogo**, instale o actualice desde una ficha o en lote. Cierre LOTRO antes de modificar plugins si el cliente bloquea un archivo.
3. Use **Copias de seguridad** para archivar `PluginData`, `ui\layouts` y `ui\skins`. La restauración requiere que LOTRO esté cerrado.
4. Los ajustes (carpeta, URL del feed, idioma, tema) están en **Ajustes**. La versión instalada guarda sus datos en `%LOCALAPPDATA%\LotroPluginChecker`; la versión portátil guarda todo en `data\` junto al ejecutable (ajustes, caché, copias, manifiestos y perfil de WebView2 incluidos).

### Desarrollo, pruebas y publicación

```powershell
dotnet restore LotroPluginChecker.sln
dotnet build LotroPluginChecker.sln -c Release
dotnet test LotroPluginChecker.Tests/LotroPluginChecker.Tests.csproj -c Release --no-build

# Versión local completa (tests + publicación self-contained + Inno Setup + sumas SHA-256)
pwsh -File scripts/build-release.ps1 -Version 1.0.0
```

- **Versionado**: SemVer `MAYOR.MENOR.PARCHES`, fuente única `Directory.Build.props`, detalles en [VERSIONING.md](VERSIONING.md), historial en [CHANGELOG.md](CHANGELOG.md). Una etiqueta `vX.Y.Z` inicia [.github/workflows/release.yml](.github/workflows/release.yml): pruebas, compilación, instalador Inno Setup y publicación de la release de GitHub con notas y `SHA256SUMS.txt`.
- **Firma**: `scripts/sign.ps1` usa **signtool** (SHA-256 + sello de tiempo RFC 3161) en el ejecutable y después en el instalador. Configure los secretos de GitHub `CODE_SIGN_PFX_BASE64` y `CODE_SIGN_PFX_PASSWORD` (o localmente `CODE_SIGN_PFX_PATH` / `CODE_SIGN_PFX_PASSWORD`, o `CODE_SIGN_CERT_THUMBPRINT`). Sin certificado, la release se compila sin firmar, incluso para una versión estable; la CI emite una advertencia y añade una nota de build sin firmar a las notas de la release. La CI de `main` sigue funcionando sin certificado. Más adelante puede aportarse un certificado público u obtenerse mediante [SignPath Foundation](https://signpath.org/) para código abierto.
- **Comprobación integrada de actualizaciones**: `GET https://api.github.com/repos/FHoulbreque/LotroPluginChecker/releases?per_page=30`. No se envían datos del usuario y ningún instalador se ejecuta automáticamente.

### Licencia

**MIT** — licencia de código abierto permisiva, breve y ampliamente reconocida, adecuada para esta pequeña herramienta y para reutilizar su código. Véase [LICENSE](LICENSE). Si prefiere una cláusula explícita sobre patentes, Apache-2.0 es una alternativa; GPL-3.0 conviene más si desea que las versiones derivadas sigan siendo código abierto.

---

## Italiano

**LOTRO Plugin Checker** è una piccola applicazione desktop per Windows (.NET 10, WinForms + WebView2) che gestisce i plugin di LOTRO senza aprire un browser separato né gestire a mano archivi ZIP. L’interfaccia è disponibile in **inglese, francese, tedesco, spagnolo e italiano**. All’avvio viene rilevata la lingua di sistema; se non è supportata, si usa l’inglese. La scelta esplicita dell’utente ha sempre la precedenza.

**Sviluppo assistito dall’IA:** questo progetto è stato sviluppato con l’aiuto dell’intelligenza artificiale (IA), tra cui generazione di codice, debug, documentazione e design visivo. Tutte le modifiche vengono riviste e testate prima della pubblicazione; l’autore rimane responsabile del progetto.

**Cloudflare / verifica umana:** lo strumento è progettato per gestire i controlli Cloudflare che proteggono LOTRO Interface. Per il feed e prima di scaricare un plugin, usa una sessione WebView2 integrata che apre la pagina pertinente all’interno dell’applicazione. Se Cloudflare chiede una conferma, spunta la casella o completa manualmente la verifica; una volta convalidata, l’operazione in corso riprende automaticamente.

### Funzionalità

- **Elenco dei plugin**: si ricarica automaticamente a ogni avvio dell’applicazione e poi con una frequenza configurabile finché resta aperta (15 min, 30 min per impostazione predefinita, 1, 2 o 4 ore; opzione disattivabile, attivata per impostazione predefinita), oppure manualmente con **Verifica**. LOTRO Interface può chiedere una verifica umana: se compare una casella «Sono umano», spuntala nella finestra integrata.
- **Download**: la sessione ottenuta su LOTRO Interface viene riutilizzata per installare gli archivi, senza dover accedere di nuovo.
- **Diagnosi**: percorre ricorsivamente la cartella `Plugins`, legge i `.plugincompendium` e i manifest locali, e mostra gli stati *Non installato*, *Aggiornato*, *Aggiornamento disponibile*, *Versione locale più recente* o *Versioni diverse*.
- **Catalogo**: 341 voci nel feed pubblico attuale; ricerca senza distinzione degli accenti, categorie, filtri di stato, ordinamento, paginazione, schede dettagliate e selezione multipla.
- **Altre fonti — GitHub e ZIP locali**: aggiungi repository GitHub pubblici (nome personalizzato, motivo ZIP, pre-release e scelta della release) e installa plugin da archivi ZIP non provenienti dal flusso ufficiale. Trascina uno ZIP locale nella pagina **Altre fonti**; il descrittore `.plugin` viene verificato e nome/versione/autore sono modificabili per un plugin personalizzato. Uno ZIP con un `.plugincompendium` ufficiale corrispondente viene riconosciuto come il suo plugin LOTRO Interface e la versione inclusa viene confrontata con il flusso.
- **Collezioni condivisibili**: esporta una selezione di plugin installati come `.lpcpack` e importali con anteprima. Le voci ufficiali e GitHub sono riferimenti (ID/versione o repository/tag); i plugin locali o fuori repository vengono inclusi come archivi ZIP. Le voci già installate da un’altra fonte vengono ignorate per evitare duplicati.
- **Badge GitHub e locale**: i plugin GitHub hanno un badge GitHub, gli ZIP locali un badge Local ZIP, e la protezione dalle collisioni per omonimia copre installazioni ufficiali, GitHub e locali.
- **Installazione e aggiornamento**: solo archivi ZIP; controlla percorsi e dimensioni, verifica l’MD5 quando fornito e aggiunge automaticamente le dipendenze del `.plugincompendium` scaricato quando sono presenti nel feed.
- **Turbine Utilities richiesto**: se Turbine Utilities (id 1064) manca all’avvio, viene installato automaticamente; è protetto dalla disinstallazione nell’interfaccia. Turbine Examples resta facoltativo nel catalogo.
- **Reversibile**: i file che verranno sostituiti vengono copiati in `%LOCALAPPDATA%\LotroPluginChecker\Backups` prima della scrittura. In caso di errore o annullamento, i file precedenti vengono ripristinati automaticamente. I file vecchi vengono rimossi solo se sono presenti nel manifest dell’applicazione.
- **Disinstallazione**: disponibile per i plugin installati o reinstallati dall’applicazione. Vengono rimossi solo i file registrati dopo conferma; una copia temporanea serve solo al rollback durante l’operazione e viene eliminata in caso di successo. `PluginData` e i plugin vicini vengono conservati.
- **Backup**: una pagina dedicata crea un ZIP completo del profilo con i plugin installati (`Plugins`), `lotro.keymap` (scorciatoie da tastiera), `UserPreferences.ini` (preferenze client), `PluginData`, `ui\layouts`, `ui\skins`, i manifest dell’applicazione e le fonti GitHub personalizzate; elenca gli archivi e permette di ripristinarli o eliminarli (con conferma). **Prima di ogni ripristino viene sempre creata automaticamente una copia di sicurezza dello stato corrente**, che può a sua volta essere ripristinata. Chiudi e riavvia LOTRO dopo il ripristino di scorciatoie o plugin. Una **cache dei download** elenca l’ultimo archivio scaricato correttamente per ogni plugin; viene riutilizzato per l’installazione se versione e MD5 corrispondono al feed. La cache non fa parte dei backup, può essere svuotata su richiesta e i suoi archivi vengono eliminati automaticamente dopo 31 giorni.
- **Aggiornamenti dell’app**: consulta le release GitHub (cache di 24 h), mostra un avviso con un pulsante **Scarica aggiornamento** (e **Più tardi**) se è disponibile una versione più recente e non installa mai nulla automaticamente. La versione pubblica stabile attuale è `1.0.0`; gli utenti beta/RC possono ricevere una pre-release più recente o la stabile finale, mentre gli utenti stabili non ricevono mai pre-release.
- **Interfaccia**: tema chiaro, scuro o di sistema; cinque lingue (inglese, francese, tedesco, spagnolo e italiano); rilevamento della lingua di sistema con ripiego sull’inglese; scelta memorizzata; nessuna telemetria.
- **Avvio del gioco**: il pulsante **Avvia il gioco** apre il launcher ufficiale di LOTRO, OneLauncher, la tua voce Steam personalizzata o un eseguibile scelto in **Impostazioni**. I launcher installati e il collegamento non-Steam di OneLauncher vengono rilevati automaticamente; la voce Steam viene aperta con il suo ID completo per mantenere l’overlay di Steam.

### Skin dell’interfaccia

LOTRO Interface ospita anche **skin dell’interfaccia** autentici (113 voci nella cache locale di OneLauncher: «Graphical Modifications (Skins)», «LotRO Complete Sets», «LotRO Compilations»…). Non vanno installati in `Plugins`, ma in `Documents\The Lord of the Rings Online\ui\skins\<Nome>\` e si scelgono nelle opzioni dell’interfaccia del gioco. Il feed `fav/plugincompendium.xml` è un feed di plugin: la sua unica voce nella categoria «Graphical Modifications Skins» è *ControllerMod*, le cui istruzioni dicono di estrarlo in `Plugins`. Le skin vere e proprie non vengono quindi offerte per l’installazione qui, ma vengono **archiviate e ripristinate** con `ui\skins` nella pagina Backup. I layout salvati usano `/ui layout save <nome>` e `/ui layout load <nome>` e si trovano in `ui\layouts`.

### Installazione e uso

- Windows 10 o 11 x64, con **Microsoft Edge WebView2 Runtime** (di solito già installato).
- Scarica `LotroPluginChecker-Setup-<version>.exe` o lo ZIP portatile da [GitHub releases](https://github.com/FHoulbreque/LotroPluginChecker/releases) o dalla pagina di LOTRO Interface. Lo ZIP portatile standard è autonomo; lo ZIP `portable-lite` è più leggero ma richiede il **.NET Desktop Runtime 10 x64**.
- Il programma di installazione Inno Setup permette di scegliere le cartelle di installazione e del menu Start, crea un collegamento di avvio e uno sul desktop (selezionato per impostazione predefinita), e include un disinstallatore. La modalità predefinita è per utente; l’elevazione viene richiesta solo se si sceglie un’installazione per tutti gli utenti. Le impostazioni e i backup in `%LOCALAPPDATA%\LotroPluginChecker` vengono conservati per impostazione predefinita durante aggiornamento o disinstallazione. Al momento della disinstallazione, una casella deselezionata per impostazione predefinita consente di eliminare anche questi dati. Durante un aggiornamento in-place, un’opzione separata consente di eliminare i dati esistenti, se lo si desidera. Vengono conservati lo stesso AppId e la stessa cartella dei dati.
- Le build attuali non sono firmate finché non viene configurato un certificato: SmartScreen può mostrare «Ulteriori informazioni → Esegui comunque» al primo avvio.

1. Al primo avvio, controlla la cartella `Plugins` proposta (rilevata in Documenti, OneDrive e cartelle localizzate) e fai clic su **Verifica** per caricare il feed.
2. Sfoglia il **Catalogo**, installa o aggiorna da una scheda oppure in blocco. Chiudi LOTRO prima di modificare i plugin se il client blocca un file.
3. Usa **Backup** per archiviare `PluginData`, `ui\layouts` e `ui\skins`. Il ripristino richiede che LOTRO sia chiuso.
4. Le impostazioni (cartella, URL del feed, lingua, tema) sono in **Impostazioni**. La versione installata salva i dati in `%LOCALAPPDATA%\LotroPluginChecker`; la versione portatile salva tutto in `data\` accanto all’eseguibile (impostazioni, cache, backup, manifest e profilo WebView2 inclusi).

### Sviluppo, test e pubblicazione

```powershell
dotnet restore LotroPluginChecker.sln
dotnet build LotroPluginChecker.sln -c Release
dotnet test LotroPluginChecker.Tests/LotroPluginChecker.Tests.csproj -c Release --no-build

# Release locale completa (test + pubblicazione self-contained + Inno Setup + checksum SHA-256)
pwsh -File scripts/build-release.ps1 -Version 1.0.0
```

- **Versionamento**: SemVer `MAJOR.MINOR.PATCH`, unica fonte `Directory.Build.props`, dettagli in [VERSIONING.md](VERSIONING.md), cronologia in [CHANGELOG.md](CHANGELOG.md). Un tag `vX.Y.Z` avvia [.github/workflows/release.yml](.github/workflows/release.yml): test, build, programma di installazione Inno Setup e release GitHub con note e `SHA256SUMS.txt`.
- **Firma**: `scripts/sign.ps1` usa **signtool** (SHA-256 + timestamp RFC 3161) sull’eseguibile e poi sul programma di installazione. Configura i segreti GitHub `CODE_SIGN_PFX_BASE64` e `CODE_SIGN_PFX_PASSWORD` (oppure localmente `CODE_SIGN_PFX_PATH` / `CODE_SIGN_PFX_PASSWORD`, o `CODE_SIGN_CERT_THUMBPRINT`). Senza certificato, la release viene compilata non firmata, anche per una versione stabile; la CI emette un avviso e aggiunge una nota di build non firmata alle note di rilascio. La CI di `main` funziona anche senza. Un certificato pubblico potrà essere fornito in seguito o ottenuto tramite [SignPath Foundation](https://signpath.org/) per l’open source.
- **Controllo aggiornamenti integrato**: `GET https://api.github.com/repos/FHoulbreque/LotroPluginChecker/releases?per_page=30`. Nessun dato dell’utente viene inviato e nessun programma di installazione viene avviato automaticamente.

### Licenza

**MIT** — licenza open source permissiva, breve e ampiamente riconosciuta, adatta a questo piccolo strumento e al riutilizzo del suo codice. Vedi [LICENSE](LICENSE). Se preferisci una clausola esplicita sui brevetti, Apache-2.0 è un’alternativa; GPL-3.0 è più adatta se vuoi che le versioni derivate restino open source.
