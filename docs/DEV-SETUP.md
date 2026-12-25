# Réinstallation de l’environnement de développement

Procédure pour repartir d’un PC portable Windows vierge et reconstruire LOTRO Plugin Checker. Elle ne nécessite ni Visual Studio ni droits administrateur permanents (Inno Setup peut demander une élévation pour s’installer). Pour l’état du projet et les règles de release, voir [`HANDOFF.md`](HANDOFF.md).

## 1. Prérequis

| Outil | Version / remarque | Utilité |
|---|---|---|
| Windows 10/11 x64 | — | cible de l’application |
| Git for Windows | récent | clone, commits, tags |
| .NET SDK 10 | 10.0.x (10.0.405 au 2026-12-25) | build, tests, publication ; inclut le runtime |
| .NET Desktop Runtime 10 x64 | 10.0.x (10.0.16 avec le SDK local) | exécuter l’application et le ZIP `portable-lite` ; requis même si le SDK est installé dans le profil utilisateur |
| Microsoft Edge WebView2 Runtime | Evergreen, souvent déjà installé sur Windows 11 | interface embarquée et téléchargements |
| Node.js LTS | 20+ (v24.22.3 au handoff) | contrôle des traductions et syntaxe JS uniquement |
| PowerShell 7 (`pwsh`) | 7.x (7.6.11 au handoff) | scripts `build-release.ps1` et `sign.ps1` |
| Inno Setup 6 | fournit `ISCC.exe` | création de l’installateur |
| GitHub CLI (`gh`) | optionnel mais recommandé | authentification, publication, suivi des workflows |
| Certificat de signature | optionnel, même pour une version stable | signe les exécutables s’il est configuré ; sinon la release est non signée et SmartScreen peut avertir |

Avec `winget`, exemple d’installation (les identifiants peuvent varier selon le canal ; vérifier avec `winget search` si besoin) :

```powershell
winget install --id Git.Git -e
winget install --id Microsoft.DotNet.SDK.10 -e
winget install --id Microsoft.DotNet.DesktopRuntime.10 -e
winget install --id OpenJS.NodeJS.LTS -e
winget install --id Microsoft.PowerShell -e
winget install --id GitHub.cli -e
winget install --id JRSoftware.InnoSetup -e
```

WebView2 Runtime : <https://developer.microsoft.com/microsoft-edge/webview2/> (Evergreen Bootstrapper si absent).

> **PC de reprise — 2026-12-25.** Le projet cible désormais **.NET 10 LTS**. Le SDK
> 10.0.405 est installé dans `%USERPROFILE%\.dotnet` avec le Desktop Runtime 10.0.16 ;
> le SDK 8.0.428 et ses composants locaux ont été supprimés (`.dotnet` occupe 793,8 Mo).
> Le PC garde le runtime 8.0.34 machine dans `C:\Program Files\dotnet`, sans SDK :
> mettre `%USERPROFILE%\.dotnet` en tête du PATH de la session ou appeler
> `%USERPROFILE%\.dotnet\dotnet.exe` pour compiler avec .NET 10. Le ZIP
> `portable-lite` .NET 10 nécessite le .NET Desktop Runtime 10 x64 sur la machine cible.

Visual Studio n’est pas requis. Un redémarrage du terminal après installation peut être nécessaire pour obtenir le `PATH` à jour. Vérifier :

```powershell
git --version
dotnet --version
node --version
pwsh --version
gh --version
Test-Path 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'
```

## 2. Authentification GitHub et clonage

Le dépôt actuel utilise SSH (`git@github.com:FHoulbreque/LotroPluginChecker.git`). Sur un PC neuf, le plus simple est de se connecter avec `gh` puis de cloner en HTTPS, ou de créer une clé SSH.

```powershell
gh auth login
gh auth status
gh auth setup-git
```

Clonage HTTPS (utilise les identifiants gérés par Git/GitHub CLI) :

```powershell
New-Item -ItemType Directory -Force -Path J:\Dev | Out-Null
Set-Location J:\Dev
git clone https://github.com/FHoulbreque/LotroPluginChecker.git
Set-Location .\LotroPluginChecker
```

Ou, si l’on préfère conserver l’URL SSH :

```powershell
# Créer une clé si le portable n'en a pas déjà une
ssh-keygen -t ed25519 -C "<votre-email-github>"
Get-Content "$HOME\.ssh\id_ed25519.pub"
gh ssh-key add "$HOME\.ssh\id_ed25519.pub" --title "Portable"
git clone git@github.com:FHoulbreque/LotroPluginChecker.git
```

Configurer l’identité Git si ce n’est pas déjà fait globalement :

```powershell
git config --global user.name "FHoulbreque"
git config --global user.email "<votre-email-github>"
```

Après clonage :

```powershell
git switch main
git pull --ff-only
git fetch --tags
git log -5 --oneline --decorate
git status --short --branch
```

Le tag de référence de la version stable est `v1.1.0`. Les docs `HANDOFF.md`, `DEV-SETUP.md` et `discord-post.md` sont sur `main`.

## 3. Restaurer, compiler et tester

Depuis la racine du dépôt :

```powershell
dotnet restore .\LotroPluginChecker.sln
dotnet build .\LotroPluginChecker.sln -c Release --no-restore
dotnet test .\LotroPluginChecker.Tests\LotroPluginChecker.Tests.csproj -c Release --no-build --no-restore --nologo -v:q
node .\scripts\check-localizations.mjs
node --check .\LotroPluginChecker\wwwroot\app.js
```

Au moment du handoff : build sans avertissement et **146 tests réussis** sous **SDK .NET 10.0.405** et cible `net10.0-windows` (128 au handoff RC2 ; la RC3 en ajoute 12 pour le faux défi Cloudflare, la progression d’extraction et le fond de démarrage ; la RC4 en ajoute 1 pour l’option de fermeture après lancement ; la RC5 en ajoute 2 pour les archives dépassant l’ancienne limite de fichiers ; l’optimisation d’extraction de la 1.1.0 en ajoute 1 pour un fichier plus grand que le buffer ; le nettoyage différé des anciens backups en ajoute 1 ; le swap de dossier des gros plugins en ajoute 1), traductions `fr, en, de, es, it` OK. Si `node` n’est pas reconnu, rouvrir le terminal ou utiliser le chemin complet de l’installation Node.

### Lancer l’application en développement

Pour ne pas mélanger les réglages de développement avec une installation réelle, utiliser un dossier de données isolé :

```powershell
$env:LOTROCHECKER_DATA_DIR = Join-Path $env:TEMP 'LotroPluginChecker-dev'
dotnet run --project .\LotroPluginChecker\LotroPluginChecker.csproj -c Release
```

L’application normale (sans `portable.flag` et sans variable d’environnement) écrit dans `%LOCALAPPDATA%\LotroPluginChecker`. En portable, tout reste dans `data\` à côté de l’exécutable. L’application ouvre une fenêtre WinForms/WebView2 ; les tests unitaires, eux, ne lancent pas d’interface.

## 4. Construire les paquets localement

```powershell
pwsh -NoProfile -ExecutionPolicy Bypass -File .\scripts\build-release.ps1 -Version 1.1.0
```

- La version passée à `-Version` doit être **identique** à `Directory.Build.props` et avoir une section datée dans `CHANGELOG.md` (sinon le script s’arrête).
- Le script supprime d’abord `artifacts/` puis restaure, build, teste, publie les portables, construit l’installateur et génère `RELEASE_NOTES.md` + `SHA256SUMS.txt`.
- **Fermer toute instance portable lancée depuis `artifacts/`** avant de relancer : sinon des fichiers WebView2 verrouillés font échouer la suppression de `artifacts/`.
- Le script local crée l’installateur EXE, les deux ZIP portables et leurs hashes. Le workflow GitHub crée en plus le **ZIP de l’installateur** et ajoute son hash. Pour reproduire localement :

```powershell
$version = '1.1.0'
$zip = ".\artifacts\LotroPluginChecker-Setup-$version.zip"
Compress-Archive -LiteralPath ".\artifacts\installer\LotroPluginChecker-Setup-$version.exe" -DestinationPath $zip -CompressionLevel Optimal
$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
Add-Content -LiteralPath '.\artifacts\SHA256SUMS.txt' -Value "$hash  LotroPluginChecker-Setup-$version.zip"
```

Le dossier `artifacts/` est ignoré par Git. Les paquets de la version 1.1.0 publiés sur GitHub peuvent aussi être récupérés sans rebuild : `gh release download v1.1.0 --repo FHoulbreque/LotroPluginChecker --dir .\artifacts`.

Les assets de chaque release publiée (les 4 binaires, `RELEASE_NOTES.md` et `SHA256SUMS.txt`) sont conservés localement dans `local-releases/<tag>/`, également ignoré par Git.

## 5. Signer (optionnel)

Sans certificat, la version — stable ou prérelease — se construit non signée : la CI émet un avertissement et ajoute une mention **Unsigned build** aux notes. Le commutateur `-RequireSignature` permet d’exiger volontairement une signature. Variables locales supportées par `scripts/build-release.ps1` / `scripts/sign.ps1` :

- `CODE_SIGN_PFX_PATH` (fichier `.pfx`)
- `CODE_SIGN_PFX_PASSWORD`
- ou `CODE_SIGN_CERT_THUMBPRINT`
- éventuellement `CODE_SIGN_TIMESTAMP_URL`

Dans GitHub, les secrets sont `CODE_SIGN_PFX_BASE64` et `CODE_SIGN_PFX_PASSWORD` ; `CODE_SIGN_TIMESTAMP_URL` est une variable de dépôt optionnelle. Ne jamais committer un certificat, un mot de passe ou un jeton.

Un build non signé déclenche un avertissement SmartScreen normal : « More info → Run anyway ». Vérifier les sommes SHA-256 publiées avant d’exécuter le paquet.

## 6. Publier une nouvelle version

1. Mettre à jour `Directory.Build.props` (`Version`, `InformationalVersion`, éventuellement `AssemblyVersion`/`FileVersion`), `installer/LotroPluginChecker.iss` (`MyAppVersion`) et la section du `CHANGELOG.md` (anglais, date, titre exact `## [<version>] - YYYY-MM-DD`).
2. Lancer les vérifications de la section 3, puis le build local de la section 4.
3. Committer sur `main` puis pousser :
   ```powershell
   git add -A
   git commit -m "release: prepare <version>"
   git push origin main
   ```
4. Créer et pousser un tag annoté (le workflow Release se déclenche sur `v*`) :
   ```powershell
   git tag -a v<version> -m "LOTRO Plugin Checker <version>"
   git push origin v<version>
   ```
5. Suivre et vérifier :
   ```powershell
   gh run list --repo FHoulbreque/LotroPluginChecker --limit 5
   gh run watch <run-id> --repo FHoulbreque/LotroPluginChecker --exit-status
   gh release view v<version> --repo FHoulbreque/LotroPluginChecker
   ```
6. Le workflow `release.yml` publie tous les tags en `--latest` (y compris les bêta) pour que la release apparaisse sur la page d’accueil GitHub. Le mécanisme de mise à jour intégré continue de filtrer les bêtas par version : un utilisateur stable ne se verra pas proposer une bêta. La release beta 3 a été repassée manuellement de Pre-release à Latest ; si une release venait à être créée comme pre-release, vérifier `gh api repos/FHoulbreque/LotroPluginChecker/releases/latest --jq .tag_name` et corriger avec `gh release edit <tag> --prerelease=false --latest=true`.
7. Le README, le champ website du dépôt et les posts ne contiennent pas de numéro de version en titre : pas besoin de les refaire à chaque petite release. Le post forum/Discord n’est à refaire que pour un gros changement d’interface (nouvelles captures).

## 7. Dépannage rapide

- **`ISCC.exe` introuvable** : installer Inno Setup 6 ; le script le cherche dans le `PATH` et dans `C:\Program Files (x86)\Inno Setup 6\`.
- **`Remove-Item` : fichier utilisé par un autre processus** lors du build : un exe portable dans `artifacts/` est encore ouvert (`Get-Process LotroPluginChecker`), le fermer et relancer.
- **Localisations en échec** : `node scripts/check-localizations.mjs` indique les clés manquantes/en trop ; corriger les 5 fichiers `wwwroot/i18n-*.js`. Ne pas recréer `i18n.js`.
- **WebView2 introuvable / fenêtre vide** : installer le WebView2 Runtime Evergreen et vérifier Windows Update.
- **« You must install or update .NET to run this application » au lancement de l’exe** :
  installer le **.NET Desktop Runtime 10 x64** (`winget install --id Microsoft.DotNet.DesktopRuntime.10 -e`).
  Un SDK installé localement dans `%USERPROFILE%\.dotnet` ne suffit pas à l’apphost Windows.
- **`git` demande une passphrase SSH** : normal avec une clé protégée ; utiliser `gh auth setup-git` + clone HTTPS si on préfère.
- **Doubles fins de ligne CRLF/LF** : Git peut afficher des warnings de conversion sur les fichiers texte, sans impact sur le build.
- Les dossiers `artifacts/`, `tools/` et `local-releases/` sont ignorés et ne viennent pas du clone ; `artifacts/` est reconstruit par le script. Aucun secret ni fichier de données utilisateur n’est dans le dépôt.
