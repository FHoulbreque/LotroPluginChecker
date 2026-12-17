# Politique de versionnement / Versioning policy

## Français

LOTRO Plugin Checker suit **Semantic Versioning 2.0.0** : `MAJEUR.MINEUR.CORRECTIF`.

- **MAJEUR** : rupture de compatibilité (format des réglages, des manifestes ou de l’API
  interne), changement important de comportement ou fin de support d’une version de Windows.
- **MINEUR** : nouvelle fonctionnalité compatible avec les réglages et installations existants.
- **CORRECTIF** : correction de bug ou petite amélioration sans changement de comportement
  attendu.
- Les versions de prévisualisation utilisent un suffixe SemVer, par exemple `1.1.0-rc.1`.
  **La première publication publique est `1.0.0-beta.1`** (release GitHub marquée
  *pre-release*). Un utilisateur d’une bêta se voit proposer une bêta plus récente ou la
  stable finale ; un utilisateur d’une version stable ne se voit jamais proposer de bêta.

### Source de vérité et synchronisation

1. La version de développement est définie dans `Directory.Build.props` (`Version`,
   `AssemblyVersion`, `FileVersion`, `InformationalVersion`).
2. L’interface et la vérification des mises à jour lisent la version informationale de
   l’assembly ; le numéro affiché est par exemple `1.0.0`.
3. `CHANGELOG.md` reçoit une section datée `## [X.Y.Z] - AAAA-MM-JJ`.
4. L’installateur reçoit la même version via `-MyAppVersion` et `-MyAppVersionNumeric`.
5. Le tag Git est annoté et nommé `vX.Y.Z`.

### Cycle de publication

1. Déplacer les éléments de `[Unreleased]` dans une nouvelle section datée du changelog.
2. Mettre à jour `Directory.Build.props` avec la nouvelle version.
3. Exécuter les tests et `scripts/build-release.ps1`.
4. Committer `chore(release): vX.Y.Z`, puis créer le tag : `git tag -a vX.Y.Z -m "vX.Y.Z"`.
5. Pousser le commit et le tag. Le workflow GitHub Actions construit, teste, signe si les
   secrets de signature sont présents, crée l’installateur Inno Setup et publie une release
   GitHub avec les notes extraites du changelog.

Ne jamais réutiliser un numéro de version publié : une correction se publie en `X.Y.Z+1`.
Une version retirée peut être marquée « yanked » dans les notes, mais son tag reste immuable.

### Vérification côté application

L’application interroge `GET /repos/FHoulbreque/LotroPluginChecker/releases?per_page=30`
sur l’API publique GitHub, ignore les brouillons et choisit la version la plus récente
autorisée pour le canal de l’utilisateur. Le résultat est mis en cache 24 h et aucune
donnée personnelle n’est envoyée.
Elle ouvre seulement la page ou le fichier de téléchargement dans le navigateur système ;
elle n’exécute jamais un installateur à l’insu de l’utilisateur.

## English

LOTRO Plugin Checker follows **Semantic Versioning 2.0.0**: `MAJOR.MINOR.PATCH`.

- **MAJOR**: incompatible change (settings, manifests, internal API), major behaviour change
  or dropping support for a Windows version.
- **MINOR**: backward-compatible feature.
- **PATCH**: backward-compatible bug fix.
- Pre-releases use SemVer suffixes such as `1.1.0-rc.1`. **The first public release is
  `1.0.0-beta.1`** and is marked as a GitHub pre-release. Beta users may be offered a newer
  beta or the final stable release; stable users are never offered a pre-release.

`Directory.Build.props` is the single source of the assembly/displayed version.
`CHANGELOG.md`, Git tag `vX.Y.Z`, release title and installer version must match it.
The release workflow builds and tests on a tag, signs when the signing secrets are
configured, builds the Inno Setup installer and creates the GitHub release. Never reuse a
published version; fixes increment the patch number.
