# Journal des modifications / Changelog

Le format suit [Keep a Changelog](https://keepachangelog.com/fr/1.1.0/) et le
versionnement suit [Semantic Versioning 2.0.0](https://semver.org/lang/fr/).

## [Unreleased]

## [1.0.0-beta.2] - 2026-12-18

Deuxième version bêta publique.

### Added

- Mention explicite du développement assisté par IA dans le README (cinq langues), le
  post communautaire LOTRO Interface et ce journal.
- Alerte de nouvelle version au démarrage ou après un contrôle manuel, avec un bouton
  « Télécharger la mise à jour » qui ouvre l’asset GitHub et un bouton « Plus tard ».
  Une même version n’est proposée qu’une fois par session.

### Fixed

- Téléchargement des plugins derrière Cloudflare : l’outil ouvre d’abord la fiche du
  plugin sur `www.lotrointerface.com` dans le navigateur WebView2 intégré afin d’obtenir
  le cookie `cf_clearance` avant le téléchargement HTTP. Une validation manuelle reste
  possible si Cloudflare la demande.

### Changed

- Installateur : la suppression des réglages, caches et sauvegardes est désormais une
  case à cocher décochée par défaut dans le désinstalleur, et non plus une tâche
  d’installation.
- Mise à jour : l’installateur propose une option facultative pour effacer les données
  existantes ; les mises à jour en place conservent les réglages par défaut.
- Catalogue : la liste des plugins est rechargée à chaque ouverture de l’application,
  sans attendre six heures, puis à une fréquence configurable dans les réglages tant
  que l’application reste ouverte (15 min, 30 min par défaut, 1, 2 ou 4 heures ;
  réglage désactivable, activé par défaut).
- Téléchargements : la dernière archive installée avec succès est conservée dans le
  cache du plugin ; les autres versions en cache sont supprimées après le succès de
  l’installation. Il est réutilisé pour installer lorsque la version et le MD5
  correspondent au flux. Le cache n’est pas sauvegardé, expire après 31 jours et peut
  être listé, purgé globalement ou archivé par plugin depuis la page « Sauvegardes ».
- Désinstallation : la copie de rollback reste temporaire et est supprimée après
  succès ; aucune sauvegarde permanente n’est conservée.
- Sélection multiple : la sélection est conservée entre les pages du catalogue ; les
  plugins installés ou mis à jour avec succès sont retirés de la sélection à la fin de
  l’opération.
- Validation Cloudflare : bandeau d’alerte mis en évidence indiquant « Vérification
  Cloudflare requise » et demandant de cocher la case ou de suivre les instructions
  affichées dans la page ; l’application reprend ensuite seule.
- Démarrage : écran d’attente sombre aux couleurs de l’application pendant
  l’initialisation, puis affichage en fondu de l’interface avec le thème choisi ; évite
  les zones blanches avant l’initialisation du JavaScript.

## [1.0.0-beta.1] - 2026-12-17

Première version bêta publique. Elle est publiée comme *pre-release* GitHub ; les mises à
jour intégrées proposent les bêtas plus récentes aux utilisateurs de bêta et ne proposent
que les versions stables aux utilisateurs stables.

### Added

- Application de bureau WinForms .NET 8 avec interface HTML/CSS/JS moderne dans WebView2.
- Interface entièrement multilingue : français, anglais, allemand, espagnol et italien ;
  détection de la langue du système avec repli anglais ; choix mémorisé.
- Actualisation automatique de la liste des plugins au démarrage lorsqu’elle date de plus
  de 6 heures, avec option désactivable ; messages simples invitant à cocher « Je suis un
  humain » lorsque LOTRO Interface le demande.
- Bouton « Lancer le jeu » configurable : lanceur officiel LOTRO, OneLauncher, entrée
  Steam personnalisée ou exécutable personnalisé. Détection des lanceurs installés et des
  raccourcis non-Steam ; lancement de l’entrée Steam via son identifiant complet pour
  conserver l’overlay Steam.
- Changement de lanceur appliqué immédiatement (enregistré automatiquement) et sans
  réutiliser un chemin d’exécutable provenant d’un autre mode.
- Désinstallation accessible directement depuis les lignes du catalogue et la liste
  « Mes plugins » pour les plugins suivis par l’application.
- Onglet « Mes plugins » : filtre « À mettre à jour », bouton « Mettre à jour tout », et
  après « Vérifier », proposition d’installer immédiatement les mises à jour détectées.
- Plugins statiques du LOTRO Plugin Compendium intégrés (Turbine Examples et Turbine
  Utilities), y compris la dépendance d’identifiant `0` et leur installation manuelle.
- Téléchargement différé : une réponse « fichier introuvable » est présentée clairement
  comme une version en attente de validation par LOTRO Interface, sans modifier
  l’installation actuelle ni la compter comme un échec définitif.
- Import des plugins déjà installés : l’application crée un manifeste des fichiers
  existants sans les déplacer ni les modifier. Les plugins non gérés sont signalés et
  peuvent ensuite être mis à jour ou désinstallés comme ceux installés par l’outil.
  Pour les dossiers d’auteur partagés, seuls le compendium, ses descripteurs et les
  sous-dossiers portant leur nom sont revendiqués ; les ressources communes restent
  intactes.
- Import global depuis « Mes plugins » et proposition, au premier démarrage, d’importer
  tous les plugins installés non gérés. Le formulaire d’import permet de tout
  sélectionner ou de choisir les plugins un par un ; la désinstallation groupée des
  plugins gérés est également proposée.
- Tri de « Mes plugins » : mises à jour d’abord, nom A–Z / Z–A, catégorie ou dernière
  mise à jour.
- Détection de LOTRO installé via Steam (AppID officiel `212500`) et proposition
  « LOTRO · Steam » dans les lanceurs détectés.
- Accueil : chaque carte de statistiques ouvre la vue correspondante — mises à jour ou
  plugins à jour dans « Mes plugins », plugins installés, ou catalogue LOTRO Interface.
- Libellés clarifiés : « Dernière version » dans la fiche d’un plugin, et mentions
  explicites du catalogue/des plugins LOTRO Interface.
- Sélection multiple dans « Mes plugins » pour désinstaller en une fois les plugins
  gérés sélectionnés, avec sélection de tous les plugins gérés.
- Sélection multiple dans le catalogue pour installer/mettre à jour ou désinstaller en
  masse ; les plugins installés et non installés ne peuvent pas être sélectionnés
  ensemble (sélection mutuellement exclusive).
- Désinstallation de Turbine Examples (identifiant `0`) autorisée : le garde-fou
  JavaScript et la validation du pont C# confondaient l’identifiant `0` avec une absence
  d’identifiant.
- Désinstallation sur OneDrive : les dossiers portant l’attribut Windows `ReadOnly` sont
  nettoyés avant suppression des seuls fichiers suivis et des dossiers devenus vides.
- Archives statiques sans `.plugincompendium` : installation réelle validée dans un
  dossier isolé pour Turbine Examples (74 fichiers) et Turbine Utilities (38 fichiers).
  Le préfixe `Beta_LuaPlugins/` de l’archive Examples est retiré automatiquement.
- Catégories de plugins traduites dans les cinq langues (25 catégories du flux
  LOTRO Interface, avec repli sur le libellé d’origine pour les catégories inconnues).
- Lien vers la fiche LOTRO Interface directement sur chaque ligne du catalogue et de
  « Mes plugins », en plus du bouton de la fiche détaillée ; ouverture dans le navigateur
  par défaut.
- Lien « Signaler un bug » dans la barre latérale vers le formulaire de nouvelle issue
  GitHub du projet, traduit dans les cinq langues.
- Toute la ligne d’un plugin dans le catalogue ouvre sa fiche détaillée, hors clic sur
  un bouton ou une case à cocher ; les actions installer et désinstaller sont des
  boutons icône de même taille, en rouge doux pour la désinstallation.
- Les lignes « À découvrir » et « Mes plugins » ouvrent aussi la fiche détaillée ;
  les boutons « Détails » redondants sont retirés et l’action installer/désinstaller
  est placée à l’extrémité droite, avec le même bouton rouge doux dans les deux listes.
- Version de l’application affichée dans un petit encadré en bas de la barre latérale.
- Date de mise à jour du plugin affichée après l’auteur dans le catalogue et dans
  « Mes plugins », formatée selon la langue de l’interface.
- Turbine Utilities (id 1064) est installé automatiquement au démarrage s’il est absent ;
  il est protégé contre la désinstallation et la sélection pour désinstallation dans
  l’interface. Turbine Examples (id 0) reste un plugin facultatif du catalogue.
- Installateur : la suppression des données (`%LOCALAPPDATA%\LotroPluginChecker`) est
  une option désormais **décochée par défaut**, avec un nouveau nom de tâche pour ne pas
  hériter de l’ancien état coché. Les mises à jour Inno se font en place avec le même
  AppId et conservent les réglages, caches et sauvegardes.
- Modèles d’issue GitHub structurés : formulaire de bug détaillé (version, édition,
  Windows, langue, lanceur, journal, vérifications) et proposition d’amélioration.
- Premier démarrage : l’application demande explicitement de choisir le lanceur (launcher
  officiel, OneLauncher, entrée Steam personnalisée ou exécutable personnalisé). Aucun
  mode automatique ni priorité n’est appliqué ; la bibliothèque Turbine Utilities et
  Turbine Examples peuvent être installées ou retirées via les actions du catalogue.
- Interface Web entièrement incorporée dans l’exécutable (HTML, CSS, JavaScript,
  traductions et images) : aucun dossier `wwwroot` modifiable n’est livré à côté de
  l’application publiée.
- Version portable réellement autonome : avec le marqueur `portable.flag`, toutes les
  données (réglages, cache, sauvegardes, manifestes, profil WebView2) vont dans `data\`
  à côté de l’exécutable, sans repli vers AppData. Le désinstalleur de la version
  installée propose une tâche séparée pour supprimer `%LOCALAPPDATA%\LotroPluginChecker`.
- Publication hybride : les DLL d’application sont regroupées dans l’exécutable
  single-file, mais les bibliothèques natives (graphiques et WebView2) restent à côté.
  Cela évite l’échec de l’apphost lors de la création de
  `%TEMP%\.net\LotroPluginChecker` sur certaines machines ; le paquet complet passe de
  247 fichiers à 7, et le portable lite à 2 fichiers.
- ZIP `portable-lite-win-x64` séparé pour les postes ayant déjà le .NET Desktop Runtime
  8 x64 (pas le SDK). L’installateur et le ZIP portable standard restent auto-contenus.
- Récupération du flux XML du Plugin Compendium via une vraie session WebView2, avec
  panneau de validation Cloudflare intégré si une interaction est nécessaire.
- Rejeu des cookies de la session, y compris les cookies partitionnés (CHIPS) lus via
  CDP `Storage.getCookies` en complément de `CookieManager.GetCookiesAsync`.
- Détection récursive des plugins installés via `.plugincompendium` et manifestes locaux.
- Tableau de bord, catalogue de 341 plugins, recherche, filtres, tri et pagination.
- Comparaison de versions tolérante aux préfixes `v`, aux suffixes pré-release et aux
  versions locales plus récentes ; aucune rétrogradation automatique.
- Installation et mise à jour de plugins ZIP avec contrôle du chemin, des tailles et de
  l’empreinte MD5 lorsqu’elle est fournie.
- Dépendances déclarées dans le `.plugincompendium` téléchargé, ajoutées automatiquement
  lorsqu’elles sont disponibles dans le flux.
- Sauvegarde préalable des fichiers remplacés, journal de sauvegarde et restauration
  automatique en cas d’échec ou d’annulation pendant l’écriture.
- Suppression des seuls anciens fichiers suivis par le manifeste de l’application.
- Désinstallation sécurisée des plugins installés par l’application : copie de secours
  préalable, suppression des seuls fichiers suivis, conservation des fichiers utilisateur
  voisins et de `PluginData`, restauration automatique en cas d’échec.
- Page Sauvegardes : archivage ZIP de `PluginData`, `ui\layouts` et `ui\skins`, liste des
  archives, restauration avec sauvegarde automatique préalable et possibilité de restaurer
  cette sauvegarde pour revenir à l’état antérieur ; suppression d’une archive avec
  confirmation.
- Dossier de données, cache du flux, sauvegardes et profil WebView2 dans
  `%LOCALAPPDATA%\LotroPluginChecker`, avec repli local si ce dossier est inaccessible.
- Vérification des nouvelles versions via les releases GitHub, cache de 24 h et lien de
  téléchargement ; aucune mise à jour n’est installée automatiquement.
- Versionnement SemVer centralisé, journal des modifications, workflow GitHub Actions.
- Installateur Inno Setup (français, anglais, allemand, espagnol, italien) avec choix du dossier d’installation,
  du dossier du menu Démarrer et raccourci Bureau coché par défaut ; archive portable incluse.
- Étape de signature `signtool` prête pour un certificat PFX ou une empreinte de certificat.
- 107 tests automatisés du parseur XML, des cookies, des versions, des archives ZIP, des
  sauvegardes/restaurations, de la désinstallation, du service de mise à jour et du lanceur.

### Security

- Interdiction des DTD dans les fichiers XML et des chemins dangereux dans les ZIP.
- Téléchargement limité en taille, redirections contrôlées, cookies limités au domaine et
  au chemin concernés.
- Aucune télémétrie ; les cookies Cloudflare restent dans le profil WebView2 local.
- Restauration des profils refusée si le client LOTRO est en cours d’exécution, afin
  d’éviter qu’il réécrive les fichiers pendant l’opération.

[Unreleased]: https://github.com/FHoulbreque/LotroPluginChecker/compare/v1.0.0-beta.2...HEAD
[1.0.0-beta.2]: https://github.com/FHoulbreque/LotroPluginChecker/releases/tag/v1.0.0-beta.2
[1.0.0-beta.1]: https://github.com/FHoulbreque/LotroPluginChecker/releases/tag/v1.0.0-beta.1
