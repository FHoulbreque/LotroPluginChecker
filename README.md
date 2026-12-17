# LOTRO Plugin Checker

[Français](#français) · [English](#english) · [Deutsch](#deutsch) · [Español](#español) · [Italiano](#italiano)

**FR** · Vérifie, installe, met à jour et sauvegarde vos plugins pour *The Lord of the Rings Online*, à partir du flux XML de LOTRO Interface.
**EN** · Check, install, update and back up your *The Lord of the Rings Online* plugins from the LOTRO Interface XML feed.
**DE** · Prüft, installiert, aktualisiert und sichert Ihre Plugins für *Der Herr der Ringe Online* anhand des XML-Feeds von LOTRO Interface.
**ES** · Comprueba, instala, actualiza y guarda copias de tus plugins de *The Lord of the Rings Online* desde el feed XML de LOTRO Interface.
**IT** · Verifica, installa, aggiorna ed esegue il backup dei tuoi plugin di *The Lord of the Rings Online* dal feed XML di LOTRO Interface.

---

## Français

**LOTRO Plugin Checker** est une petite application de bureau Windows (.NET 8, WinForms + WebView2) pour gérer les plugins LOTRO sans ouvrir de navigateur ni manipuler les archives ZIP à la main. Son interface est disponible en **français, anglais, allemand, espagnol et italien**. La langue du système est détectée au démarrage ; si elle n’est pas prise en charge, l’anglais est utilisé. Un choix explicite reste prioritaire.

![Vue d’ensemble](docs/screenshots/overview-dark.png)

### Fonctionnalités

- **Liste des plugins** : récupérée automatiquement au démarrage si elle date de plus de 6 heures (option désactivable), ou manuellement avec **Vérifier**. LOTRO Interface peut demander une vérification humaine : si une case « Je suis un humain » apparaît, cochez-la dans la fenêtre intégrée.
- **Téléchargements** : la session obtenue auprès de LOTRO Interface est réutilisée pour installer les archives, sans que vous ayez à vous reconnecter.
- **Diagnostic** : parcourt récursivement le dossier `Plugins`, lit les `.plugincompendium` et les manifestes locaux, puis affiche les statuts *Non installé*, *À jour*, *Mise à jour*, *Version locale plus récente* ou *Versions différentes*.
- **Catalogue** : 341 entrées dans le flux public actuel, recherche insensible aux accents, catégories, filtres, tri, pagination, fiches détaillées et sélection multiple.
- **Installation et mise à jour** : archives ZIP uniquement, contrôle des chemins et des tailles, empreinte MD5 si le flux la fournit, dépendances du `.plugincompendium` téléchargé ajoutées automatiquement si elles sont dans le flux.
- **Turbine Utilities requis** : si Turbine Utilities (id 1064) est absent au démarrage, il est installé automatiquement ; il est protégé contre la désinstallation depuis l’interface. Turbine Examples reste facultatif dans le catalogue.
- **Réversibilité** : chaque fichier remplacé est copié dans `%LOCALAPPDATA%\LotroPluginChecker\Backups` avant écriture. En cas d’échec ou d’annulation pendant l’écriture, les fichiers précédents sont restaurés automatiquement. Les anciens fichiers ne sont effacés que s’ils sont suivis par le manifeste de l’application.
- **Désinstallation** : proposée pour les plugins installés ou réinstallés par l’application. Seuls leurs fichiers suivis sont supprimés, après copie de secours et confirmation ; les réglages `PluginData` et les plugins voisins sont conservés.
- **Sauvegardes** : une page dédiée archive dans un ZIP `PluginData`, `ui\layouts` et `ui\skins`, liste les archives et permet de les restaurer ou de les supprimer (avec confirmation). **Une sauvegarde automatique de l’état courant est toujours créée avant une restauration** ; elle peut elle-même être restaurée.
- **Mises à jour de l’outil** : consulte les releases GitHub (cache de 24 h), affiche un bouton de téléchargement si une version plus récente existe et n’installe jamais rien automatiquement. La première version publique est la bêta `1.0.0-beta.1` ; un utilisateur de bêta peut recevoir une bêta plus récente ou la stable finale, un utilisateur stable ne reçoit jamais de bêta.
- **Interface** : thème clair, sombre ou système, cinq langues (français, anglais, allemand, espagnol, italien), détection de la langue système avec repli anglais, choix mémorisé, aucune télémétrie.
- **Lancement du jeu** : le bouton **Lancer le jeu** ouvre le lanceur officiel LOTRO, OneLauncher, votre entrée Steam personnalisée ou un exécutable choisi dans **Paramètres**. Les lanceurs installés et le raccourci Steam non-Steam de OneLauncher sont détectés automatiquement ; l’entrée Steam est ouverte par son identifiant complet afin de conserver l’overlay Steam.

### Skins d’interface : ce qu’il faut savoir

LOTRO Interface héberge aussi de vrais **skins d’interface** (113 entrées dans le catalogue local de OneLauncher : « Graphical Modifications (Skins) », « LotRO Complete Sets », « LotRO Compilations »…). Ils ne s’installent pas dans `Plugins` mais dans `Documents\The Lord of the Rings Online\ui\skins\<Nom>\` et se sélectionnent dans les options d’interface du jeu. Le flux `fav/plugincompendium.xml` est un flux de plugins : vérification faite, son unique entrée classée « Graphical Modifications Skins » est *ControllerMod*, dont la notice demande elle-même de l’extraire dans `Plugins`. Les vrais skins ne sont donc pas proposés à l’installation par cet outil, mais ils sont **archivés et restaurés** avec `ui\skins` dans la page Sauvegardes. Le wiki confirme les commandes `/ui layout save <nom>` et `/ui layout load <nom>` pour les dispositions, stockées dans `ui\layouts`.

### Prérequis et installation

- Windows 10 ou 11 x64, avec **Microsoft Edge WebView2 Runtime** (généralement déjà présent).
- Téléchargez `LotroPluginChecker-Setup-<version>.exe` depuis les [releases GitHub](https://github.com/FHoulbreque/LotroPluginChecker/releases) ou utilisez l’archive portable `LotroPluginChecker-<version>-portable-win-x64.zip`.
- L’installateur Inno Setup est proposé en français/anglais/allemand, permet de choisir le dossier d’installation et le dossier du menu Démarrer, crée un raccourci de lancement et un raccourci Bureau (coché par défaut), et inclut un désinstalleur. Le mode par défaut est par utilisateur ; l’élévation n’est demandée que si vous choisissez une installation pour tous les utilisateurs. Les réglages et sauvegardes dans `%LOCALAPPDATA%\LotroPluginChecker` sont conservés par défaut lors d’une mise à jour ou d’une désinstallation ; l’option décochée par défaut « Supprimer aussi les réglages… » permet de les effacer à la désinstallation. Le même identifiant d’installation et le même dossier de données sont conservés pour les mises à jour en place.
- Les builds actuels ne sont pas signés tant qu’aucun certificat n’est configuré : SmartScreen peut afficher « Informations complémentaires → Exécuter quand même » au premier lancement.

### Utilisation

1. Au premier démarrage, vérifiez le dossier `Plugins` proposé (détection dans Documents, OneDrive et dossiers localisés) et cliquez sur **Vérifier** pour charger le flux.
2. Parcourez le **Catalogue**, installez ou mettez à jour depuis une fiche ou en lot. Fermez LOTRO avant de modifier des plugins si le client verrouille un fichier.
3. Utilisez **Sauvegardes** pour archiver `PluginData` (réglages des plugins), `ui\layouts` (dispositions enregistrées) et `ui\skins`. La restauration exige que LOTRO soit fermé.
4. Les réglages (dossier, URL du flux, langue, thème) sont dans **Paramètres**. La version installée stocke ses données dans `%LOCALAPPDATA%\LotroPluginChecker` et le désinstalleur propose de les supprimer. La version portable (EXE autonome et quelques DLL natives graphiques/WebView2 dans le ZIP) les stocke uniquement dans `data\` à côté de l’exécutable (réglages, cache, sauvegardes, manifestes et profil WebView2 compris).
   Le ZIP `portable-lite` est beaucoup plus léger mais nécessite le **.NET Desktop Runtime 8 x64** (le SDK n’est pas nécessaire). L’installateur et le ZIP portable standard embarquent déjà le runtime.

### Développement, tests et publication

```powershell
dotnet restore LotroPluginChecker.sln
dotnet build LotroPluginChecker.sln -c Release
dotnet test LotroPluginChecker.Tests/LotroPluginChecker.Tests.csproj -c Release --no-build

# Release locale complète (tests + publication self-contained + Inno Setup + sommes SHA-256)
pwsh -File scripts/build-release.ps1 -Version 1.0.0-beta.1
```

- **Versionnement** : SemVer `MAJEUR.MINEUR.CORRECTIF`, source unique `Directory.Build.props`, détail dans [VERSIONING.md](VERSIONING.md), historique dans [CHANGELOG.md](CHANGELOG.md). Un tag `vX.Y.Z` déclenche [.github/workflows/release.yml](.github/workflows/release.yml), qui construit, teste, signe, fabrique l’installateur Inno Setup et publie la release GitHub avec notes et `SHA256SUMS.txt`.
- **Signature** : `scripts/sign.ps1` utilise **signtool** (SHA-256 + horodatage RFC 3161) sur l’exécutable puis sur l’installateur. Configurez les secrets GitHub `CODE_SIGN_PFX_BASE64` et `CODE_SIGN_PFX_PASSWORD` (ou localement `CODE_SIGN_PFX_PATH` / `CODE_SIGN_PFX_PASSWORD`, ou `CODE_SIGN_CERT_THUMBPRINT`). Sans certificat, un tag de prérelease (`-beta…`) produit une release non signée ; un tag stable exige une signature. La CI de `main` reste utilisable. Un certificat public reste à fournir ou à obtenir via [SignPath Foundation](https://signpath.org/) pour l’open source.
- **Mise à jour intégrée** : `GET https://api.github.com/repos/FHoulbreque/LotroPluginChecker/releases?per_page=30`. Aucune donnée utilisateur n’est envoyée ; aucun installateur n’est lancé automatiquement.

### Licence

**MIT** — licence open source permissive, courte et largement reconnue, adaptée à ce petit outil et à la réutilisation de son code. Voir [LICENSE](LICENSE). Si vous préférez une clause de brevets explicite, Apache-2.0 est une alternative ; GPL-3.0 convient mieux si vous voulez imposer que les versions dérivées restent open source.

---

## English

**LOTRO Plugin Checker** is a small Windows desktop application (.NET 8, WinForms + WebView2) that manages LOTRO plugins without a separate browser or manual ZIP handling. The interface is available in **French, English, German, Spanish and Italian**. The system language is detected at startup; if it is not supported, English is used. An explicit choice is kept.

### Features

- **Plugin list**: refreshed automatically at startup when it is more than 6 hours old (optional), or manually with **Verify**. LOTRO Interface may ask for a human check: if an “I am human” box appears, tick it in the embedded window.
- **Downloads**: the session obtained from LOTRO Interface is reused to install archives, so you do not have to sign in again.
- **Diagnosis** walks the `Plugins` folder, reads `.plugincompendium` files and local manifests, and reports *Not installed*, *Up to date*, *Update available*, *Local version newer* or *Versions differ*.
- **Catalogue**: search ignoring accents, categories, status filters, sorting, pagination, detail dialogs and multi-selection.
- **Install / update**: ZIP archives only, path and size validation, MD5 verification when advertised, dependencies from the downloaded `.plugincompendium` queued automatically when present in the feed.
- **Required Turbine Utilities**: if Turbine Utilities (id 1064) is missing at startup, it is installed automatically; it is protected against uninstallation from the interface. Turbine Examples remains optional in the catalogue.
- **Reversible by design**: replaced files are copied to `%LOCALAPPDATA%\LotroPluginChecker\Backups` before writing. On failure or cancellation, previous files are restored automatically. Old files are removed only when tracked by the app manifest.
- **Uninstall**: offered for plugins installed (or reinstalled) by the app. Only tracked files are removed, after a backup copy and confirmation; `PluginData` and neighbouring plugins are left alone.
- **Backups** page: archives `PluginData`, `ui\layouts` and `ui\skins` into a ZIP, lists archives and restores or deletes them (with confirmation). **A safety backup of the current state is always taken first** and can itself be restored.
- **App updates**: reads GitHub releases (24-hour cache), offers a download link when a newer version is available, and never installs automatically. The first public version is beta `1.0.0-beta.1`; beta users may receive a newer beta or the final stable release, while stable users are never offered betas.
- **Interface**: light, dark or system theme, five languages (French, English, German, Spanish, Italian), system-language detection with English fallback, remembered choice, no telemetry.
- **Game launcher**: the **Launch game** button opens the official LOTRO launcher, OneLauncher, your custom Steam entry or any executable configured in **Settings**. Installed launchers and OneLauncher’s non-Steam shortcut are detected automatically; the Steam entry is opened with its full shortcut ID so the Steam overlay is preserved.

### Interface skins

LOTRO Interface also hosts genuine **UI skins** (113 entries in OneLauncher’s local cache: “Graphical Modifications (Skins)”, “LotRO Complete Sets”, “LotRO Compilations”…). They belong in `Documents\The Lord of the Rings Online\ui\skins\<Name>\` and are selected in the game’s interface options, not loaded from `Plugins`. The `fav/plugincompendium.xml` feed is a plugin feed: the only entry categorised “Graphical Modifications Skins” is *ControllerMod*, whose own instructions say to extract it into `Plugins`. Real skins are therefore not offered for installation here, but they **are archived and restored** as part of `ui\skins` on the Backups page. Saved UI layouts use `/ui layout save <name>` and `/ui layout load <name>` and live in `ui\layouts`.

### Install and use

1. Download the Inno Setup installer or portable ZIP from [GitHub releases](https://github.com/FHoulbreque/LotroPluginChecker/releases). Windows 10/11 x64 and WebView2 Runtime are required. The installer lets you choose the install and Start Menu folders, creates a launch shortcut and a Desktop shortcut (checked by default), and includes an uninstaller. The default mode is per-user; elevation is only requested if you choose an all-users install. An installed copy keeps its data in `%LOCALAPPDATA%\LotroPluginChecker` regardless of the install mode. Settings, caches and backups are preserved by default on update or uninstall; the unchecked-by-default “Also delete application settings…” option removes them during uninstall. The same AppId and data folder are retained for in-place upgrades. The portable ZIP is fully self-contained: its settings, cache, backups and WebView2 profile live only in the `data` folder next to the executable.
2. On first start, check the auto-detected `Plugins` folder, then click **Verify** to load the feed.
3. Install or update from the **Catalogue** (single or multiple selection). Close LOTRO before changing plugins when files may be locked.
4. **Backups** archives `PluginData`, saved `.layout` files and `ui\skins`; restoring requires LOTRO to be closed.
5. Current builds are unsigned until a certificate is configured, so SmartScreen may show “More info → Run anyway” on first launch.

### Development, tests and releases

```powershell
dotnet restore LotroPluginChecker.sln
dotnet build LotroPluginChecker.sln -c Release
dotnet test LotroPluginChecker.Tests/LotroPluginChecker.Tests.csproj -c Release --no-build
pwsh -File scripts/build-release.ps1 -Version 1.0.0-beta.1
```

- **Versioning**: SemVer `MAJOR.MINOR.PATCH`; single source of truth in `Directory.Build.props`; see [VERSIONING.md](VERSIONING.md) and [CHANGELOG.md](CHANGELOG.md). Pushing a `vX.Y.Z` tag runs [.github/workflows/release.yml](.github/workflows/release.yml): tests, signed build, Inno Setup installer, GitHub release with notes and `SHA256SUMS.txt`.
- **Signing**: `scripts/sign.ps1` invokes **signtool** (SHA-256, RFC 3161 timestamp) on `LotroPluginChecker.exe`, then on the installer. Set GitHub secrets `CODE_SIGN_PFX_BASE64` and `CODE_SIGN_PFX_PASSWORD` (or locally `CODE_SIGN_PFX_PATH` / `CODE_SIGN_PFX_PASSWORD`, or `CODE_SIGN_CERT_THUMBPRINT`). Without a certificate, a prerelease tag (`-beta…`) produces an unsigned release; a stable tag requires a signature. `main` CI works without one. A public certificate must be supplied or obtained through the free [SignPath Foundation](https://signpath.org/) programme for eligible open-source projects.
- **Built-in update check** calls `https://api.github.com/repos/FHoulbreque/LotroPluginChecker/releases?per_page=30`; no personal data is sent and no installer runs automatically.

### License

**MIT** — a short, permissive and widely recognised open-source licence suitable for this small tool and for code reuse. See [LICENSE](LICENSE). Apache-2.0 is a good alternative if you want an explicit patent grant; GPL-3.0 is preferable if derivatives must remain open source.

---

## Deutsch

**LOTRO Plugin Checker** ist eine kleine Windows-Desktopanwendung (.NET 8, WinForms + WebView2) zur Verwaltung von LOTRO-Plugins – ohne separaten Browser und ohne manuelles Entpacken. Die Oberfläche ist auf **Französisch, Englisch, Deutsch, Spanisch und Italienisch** verfügbar. Die Systemsprache wird beim Start erkannt; wird sie nicht unterstützt, wird Englisch verwendet. Eine ausdrückliche Auswahl bleibt erhalten.

### Funktionen

- **Plugin-Liste**: wird beim Start automatisch aktualisiert, wenn sie älter als 6 Stunden ist (abschaltbar), oder manuell über **Prüfen**. LOTRO Interface kann eine menschliche Prüfung verlangen: Erscheint ein Kästchen „Ich bin ein Mensch“, kreuzen Sie es im integrierten Fenster an.
- **Downloads**: Die bei LOTRO Interface erhaltene Sitzung wird zum Installieren der Archive wiederverwendet; Sie müssen sich nicht erneut anmelden.
- **Diagnose** durchsucht den Ordner `Plugins`, liest `.plugincompendium`-Dateien und lokale Manifeste und zeigt *Nicht installiert*, *Aktuell*, *Aktualisierung verfügbar*, *Lokale Version neuer* oder *Versionen unterschiedlich*.
- **Katalog**: akzentunabhängige Suche, Kategorien, Statusfilter, Sortierung, Seiten, Detailansichten und Mehrfachauswahl.
- **Installieren / Aktualisieren**: nur ZIP-Archive, Prüfung von Pfaden und Größen, MD5-Prüfung falls angegeben, Abhängigkeiten aus dem heruntergeladenen `.plugincompendium` werden automatisch vorgemerkt, wenn sie im Feed vorhanden sind.
- **Turbine Utilities erforderlich**: Fehlt Turbine Utilities (ID 1064) beim Start, wird es automatisch installiert; es ist gegen die Deinstallation über die Oberfläche geschützt. Turbine Examples bleibt im Katalog optional.
- **Umkehrbar**: Zu ersetzende Dateien werden vor dem Schreiben nach `%LOCALAPPDATA%\LotroPluginChecker\Backups` kopiert. Bei Fehler oder Abbruch werden die vorherigen Dateien automatisch wiederhergestellt. Alte Dateien werden nur entfernt, wenn sie im App-Manifest erfasst sind.
- **Deinstallation**: für Plugins, die von der App installiert oder neu installiert wurden. Nur erfasste Dateien werden nach Sicherung und Bestätigung entfernt; `PluginData` und benachbarte Plugins bleiben erhalten.
- **Sicherungen**: Eine eigene Seite archiviert `PluginData`, `ui\layouts` und `ui\skins` als ZIP, listet Archive und stellt sie wieder her oder löscht sie (mit Bestätigung). **Vor jeder Wiederherstellung wird automatisch eine Sicherung des aktuellen Zustands erstellt**, die selbst wiederhergestellt werden kann.
- **App-Aktualisierungen**: prüft die GitHub-Releases (24-Stunden-Cache), bietet bei neuer Version einen Download-Link und installiert nie automatisch. Die erste öffentliche Version ist die Beta `1.0.0-beta.1`; Beta-Nutzer können eine neuere Beta oder die finale stabile Version erhalten, stabile Nutzer erhalten nie eine Beta.
- **Oberfläche**: helles, dunkles oder Systemdesign, fünf Sprachen (Französisch, Englisch, Deutsch, Spanisch, Italienisch), Erkennung der Systemsprache mit englischem Fallback, gemerkte Auswahl, keine Telemetrie.
- **Spielstart**: Die Schaltfläche **Spiel starten** öffnet den offiziellen LOTRO-Launcher, OneLauncher, Ihren eigenen Steam-Eintrag oder ein in den **Einstellungen** gewähltes Programm. Installierte Launcher und die Nicht-Steam-Verknüpfung von OneLauncher werden automatisch erkannt; der Steam-Eintrag wird über seine vollständige Kurzbefehls-ID geöffnet, damit das Steam-Overlay erhalten bleibt.

### Oberflächen-Skins

LOTRO Interface beherbergt auch echte **UI-Skins** (113 Einträge im lokalen OneLauncher-Katalog: „Graphical Modifications (Skins)“, „LotRO Complete Sets“, „LotRO Compilations“…). Sie gehören nach `Documents\The Lord of the Rings Online\ui\skins\<Name>\` und werden in den Oberflächenoptionen des Spiels gewählt, nicht aus `Plugins` geladen. Der Feed `fav/plugincompendium.xml` ist ein Plugin-Feed: Der einzige Eintrag in der Kategorie „Graphical Modifications Skins“ ist *ControllerMod*, dessen Anleitung selbst das Entpacken nach `Plugins` verlangt. Echte Skins werden hier daher nicht zur Installation angeboten, aber auf der Seite **Sicherungen** als Teil von `ui\skins` **archiviert und wiederhergestellt**. Gespeicherte Layouts nutzen `/ui layout save <Name>` bzw. `/ui layout load <Name>` und liegen in `ui\layouts`.

### Installation und Bedienung

1. Inno-Setup-Installationsprogramm oder portables ZIP von den [GitHub-Releases](https://github.com/FHoulbreque/LotroPluginChecker/releases) laden. Erforderlich sind Windows 10/11 x64 und WebView2 Runtime. Das Installationsprogramm lässt Sie Installations- und Startmenüordner wählen, legt eine Startverknüpfung und eine Desktop-Verknüpfung an (standardmäßig aktiviert) und enthält eine Deinstallation. Standardmäßig wird pro Benutzer installiert; eine erhöhte Berechtigung wird nur bei einer Installation für alle Benutzer angefordert. Einstellungen und Sicherungen unter `%LOCALAPPDATA%\LotroPluginChecker` bleiben standardmäßig bei Update und Deinstallation erhalten; die standardmäßig nicht angehakte Option „Auch Einstellungen … löschen“ entfernt sie bei der Deinstallation. Dieselbe AppId und derselbe Datenordner werden für In-Place-Upgrades beibehalten.
2. Beim ersten Start den erkannten `Plugins`-Ordner prüfen und auf **Prüfen** klicken, um den Feed zu laden.
3. Im **Katalog** einzeln oder mehrfach installieren/aktualisieren. LOTRO vorher schließen, falls Dateien gesperrt sein können.
4. **Sicherungen** archiviert `PluginData`, gespeicherte `.layout`-Dateien und `ui\skins`; für die Wiederherstellung muss LOTRO geschlossen sein.
5. Aktuelle Builds sind unsigniert, solange kein Zertifikat konfiguriert ist; SmartScreen kann beim ersten Start „Weitere Informationen → Trotzdem ausführen“ anzeigen.

### Entwicklung, Tests und Veröffentlichung

```powershell
dotnet restore LotroPluginChecker.sln
dotnet build LotroPluginChecker.sln -c Release
dotnet test LotroPluginChecker.Tests/LotroPluginChecker.Tests.csproj -c Release --no-build
pwsh -File scripts/build-release.ps1 -Version 1.0.0-beta.1
```

- **Versionierung**: SemVer `MAJOR.MINOR.PATCH`, zentrale Quelle `Directory.Build.props`, Einzelheiten in [VERSIONING.md](VERSIONING.md) und [CHANGELOG.md](CHANGELOG.md). Ein Tag `vX.Y.Z` startet [.github/workflows/release.yml](.github/workflows/release.yml): Tests, signierter Build, Inno-Setup-Installationsprogramm, GitHub-Release mit Hinweisen und `SHA256SUMS.txt`.
- **Signierung**: `scripts/sign.ps1` ruft **signtool** (SHA-256, RFC-3161-Zeitstempel) für `LotroPluginChecker.exe` und anschließend für das Installationsprogramm auf. GitHub-Secrets `CODE_SIGN_PFX_BASE64` und `CODE_SIGN_PFX_PASSWORD` setzen (lokal `CODE_SIGN_PFX_PATH` / `CODE_SIGN_PFX_PASSWORD` oder `CODE_SIGN_CERT_THUMBPRINT`). Ohne Zertifikat erzeugt ein Prerelease-Tag (`-beta…`) eine unsignierte Release; ein stabiles Tag erfordert eine Signatur. Die `main`-CI läuft auch ohne. Ein öffentliches Zertifikat muss bereitgestellt oder für geeignete Open-Source-Projekte kostenlos über die [SignPath Foundation](https://signpath.org/) beantragt werden.
- **Eingebaute Aktualisierungsprüfung**: `https://api.github.com/repos/FHoulbreque/LotroPluginChecker/releases?per_page=30`; es werden keine personenbezogenen Daten gesendet und keine Installationsprogramme automatisch gestartet.

### Lizenz

**MIT** — kurze, permissive und weit verbreitete Open-Source-Lizenz, passend für dieses kleine Werkzeug und die Wiederverwendung des Codes. Siehe [LICENSE](LICENSE). Apache-2.0 bietet sich bei Bedarf wegen der ausdrücklichen Patentklausel an; GPL-3.0 ist sinnvoll, wenn abgeleitete Werke freie Software bleiben müssen.

---

## Español

**LOTRO Plugin Checker** es una pequeña aplicación de escritorio (.NET 8, WinForms + WebView2) para gestionar los plugins de LOTRO. Interfaz en **español, francés, inglés, alemán e italiano**; se detecta el idioma del sistema y se usa inglés si no está disponible.

- Catálogo con búsqueda, categorías, filtros, orden, paginación y selección múltiple.
- Detecta plugins instalados y versiones; instala, actualiza o desinstala los gestionados por la aplicación con copia de seguridad y confirmación.
- La lista de plugins se actualiza automáticamente al iniciar si tiene más de 6 horas; LOTRO Interface puede pedir una comprobación humana («No soy un robot» / «Soy humano»).
- **Copias de seguridad** de `PluginData`, `ui\layouts` y `ui\skins`, con restauración precedida siempre de una copia automática y eliminación con confirmación.
- Instalador Inno Setup con carpeta de instalación y del menú Inicio configurables y acceso directo en el escritorio.
- **Licencia MIT**. Versión actual de desarrollo: `1.0.0-beta.1`. Instrucciones completas en [français](#français) e [English](#english).
- **Inicio del juego**: el botón «Iniciar juego» abre el lanzador oficial de LOTRO, OneLauncher, su entrada personalizada de Steam o un programa configurado en **Ajustes**. Los lanzadores instalados y el acceso directo no Steam de OneLauncher se detectan automáticamente; la entrada de Steam se abre con su ID completo para conservar su superposición.

## Italiano

**LOTRO Plugin Checker** è una piccola applicazione desktop (.NET 8, WinForms + WebView2) per gestire i plugin di LOTRO. Interfaccia in **italiano, francese, inglese, tedesco e spagnolo**; viene rilevata la lingua di sistema e si usa l’inglese se non è supportata.

- Catalogo con ricerca, categorie, filtri, ordinamento, paginazione e selezione multipla.
- Rileva plugin installati e versioni; installa, aggiorna o disinstalla quelli gestiti dall’app con copia di sicurezza e conferma.
- L’elenco dei plugin viene aggiornato automaticamente all’avvio se ha più di 6 ore; LOTRO Interface può chiedere una verifica umana («Non sono un robot» / «Sono umano»).
- **Backup** di `PluginData`, `ui\layouts` e `ui\skins`, con ripristino sempre preceduto da una copia automatica ed eliminazione con conferma.
- Programma di installazione Inno Setup con cartelle di installazione e menu Start configurabili e collegamento sul desktop.
- **Licenza MIT**. Versione di sviluppo attuale: `1.0.0-beta.1`. Istruzioni complete in [français](#français) e [English](#english).
- **Avvio del gioco**: il pulsante «Avvia il gioco» apre il launcher ufficiale di LOTRO, OneLauncher, la tua voce Steam personalizzata o un programma configurato nelle **Impostazioni**. I launcher installati e il collegamento non-Steam di OneLauncher vengono rilevati automaticamente; la voce Steam viene aperta con il suo ID completo per mantenere l’overlay di Steam.
