# Journal des modifications / Changelog

Le format suit [Keep a Changelog](https://keepachangelog.com/fr/1.1.0/) et le
versionnement suit [Semantic Versioning 2.0.0](https://semver.org/lang/fr/).

## [Unreleased]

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
- Premier démarrage : l’application demande explicitement de choisir le lanceur (launcher
  officiel, OneLauncher, entrée Steam personnalisée ou exécutable personnalisé). Aucun
  mode automatique ni priorité n’est appliqué ; la bibliothèque Turbine Utilities et
  Turbine Examples peuvent être installées ou retirées via les actions du catalogue.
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
- 105 tests automatisés du parseur XML, des cookies, des versions, des archives ZIP, des
  sauvegardes/restaurations, de la désinstallation, du service de mise à jour et du lanceur.

### Security

- Interdiction des DTD dans les fichiers XML et des chemins dangereux dans les ZIP.
- Téléchargement limité en taille, redirections contrôlées, cookies limités au domaine et
  au chemin concernés.
- Aucune télémétrie ; les cookies Cloudflare restent dans le profil WebView2 local.
- Restauration des profils refusée si le client LOTRO est en cours d’exécution, afin
  d’éviter qu’il réécrive les fichiers pendant l’opération.

[Unreleased]: https://github.com/FHoulbreque/LotroPluginChecker/compare/v1.0.0-beta.1...HEAD
[1.0.0-beta.1]: https://github.com/FHoulbreque/LotroPluginChecker/releases/tag/v1.0.0-beta.1
