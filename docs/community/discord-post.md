# Post Discord — forum de présentation

## Titre suggéré

LOTRO Plugin Checker — free, open-source Windows companion for LOTRO plugins

## Corps du post (anglais, prêt à coller)

Hi everyone! I'd like to share **LOTRO Plugin Checker**, a free and open-source Windows desktop companion for managing *The Lord of the Rings Online* plugins from one place.

It brings the LOTRO Interface catalogue, safe installs and updates, backups, an optional GitHub catalogue, local ZIP installation and shareable plugin collections together in a single app. It is a desktop utility, not an in-game plugin, and it collects no telemetry.

**What it does**

• **LOTRO Interface catalogue** — search the plugin feed, filter and sort results, open details and go straight to the plugin page. Multi-selection is kept across pages.
• **Install and update safely** — files are backed up before replacement and restored automatically if something fails. Supported dependencies are queued when the archive provides them, and Turbine Utilities is installed/protected automatically when needed.
• **Other sources — GitHub and local ZIPs** — add public GitHub repositories in the **Other sources** tab, choose a custom name and an optional ZIP asset pattern, include pre-releases if you want, and pick a release from the list (latest matching release by default). It installs or updates plugins from ZIP releases even without a `.plugincompendium`. You can also drag and drop a local plugin ZIP: its `.plugin` descriptor is checked, its name/version/author can be edited for a custom plugin, and a ZIP containing a matching official LOTRO Interface `.plugincompendium` is recognised as that official plugin and compared with the feed.
• **Shareable collections** — export selected installed plugins as a `.lpcpack` file (name, optional author and description). Official and GitHub plugins are references; local or off-repository plugins are embedded as ZIP archives. Import shows a preview before changing anything, adds missing GitHub sources and installs the selected ZIPs.
• **GitHub source list import / export** — save the list of custom GitHub repositories and preferences as JSON and import it on another PC. No tokens, local paths or cache are included.
• **One mixed “My plugins” list** — official, GitHub and local plugins appear together, with a GitHub badge or a Local ZIP badge. **Update all** covers official and GitHub updates.
• **Same-name protection** — if a GitHub or local plugin has the same name as one installed from another source (LOTRO Interface, GitHub or local), the app warns you and links to the official page. Having both installed is blocked by default, with a clear opt-in override; collection imports skip such duplicates automatically.
• **Backups and download cache** — back up PluginData, saved UI layouts and UI skins as ZIP files; restore or delete archives. The download cache keeps the last successful archive per plugin, reuses it when valid, and expires entries after 31 days.
• **Small conveniences** — choose your game launcher, switch light/dark theme, use the app in English, French, German, Spanish or Italian.

**Screenshots**

Overview
https://raw.githubusercontent.com/FHoulbreque/LotroPluginChecker/main/docs/screenshots/forum-overview-en-800.png

LOTRO Interface catalogue
https://raw.githubusercontent.com/FHoulbreque/LotroPluginChecker/main/docs/screenshots/forum-catalogue-en-800.png

Other sources — GitHub catalogue and local ZIPs
https://raw.githubusercontent.com/FHoulbreque/LotroPluginChecker/main/docs/screenshots/forum-github-en-800.png

My plugins — official, GitHub and local plugins together
https://raw.githubusercontent.com/FHoulbreque/LotroPluginChecker/main/docs/screenshots/forum-my-plugins-en-800.png

Backups
https://raw.githubusercontent.com/FHoulbreque/LotroPluginChecker/main/docs/screenshots/forum-backups-en-800.png

Settings
https://raw.githubusercontent.com/FHoulbreque/LotroPluginChecker/main/docs/screenshots/forum-settings-en-800.png

**Download and requirements**

Get it on GitHub: https://github.com/FHoulbreque/LotroPluginChecker

The installer and portable ZIPs are on the **Releases** page. Windows 10/11 x64 and Microsoft Edge WebView2 Runtime are required. The project is MIT-licensed.

The current build is a release candidate and is unsigned, so Windows SmartScreen may show a warning. Choose **More info → Run anyway** if you downloaded it from the GitHub release.

**Transparency:** this project was developed with AI assistance for code, debugging, documentation and visual design. Changes are reviewed and tested before release.

Feedback and bug reports are welcome on GitHub Issues or in this thread. Thanks for taking a look!

## Notes d’utilisation

- Le texte ci-dessus est en anglais et le lien principal pointe vers le dépôt GitHub.
- Les six URL d’images sont les versions forum 800 px déjà présentes dans le dépôt. Coller le corps tel quel dans Discord : les URL brutes d’images sont automatiquement intégrées par Discord.
- Si l’intégration automatique ne fonctionne pas dans le salon, joindre directement les fichiers `forum-overview-en-800.png`, `forum-catalogue-en-800.png`, `forum-github-en-800.png`, `forum-my-plugins-en-800.png`, `forum-backups-en-800.png` et `forum-settings-en-800.png` du dossier `docs/screenshots/`, puis retirer les lignes d’URL correspondantes.
- Aucun numéro de version n’apparaît dans le titre ni dans le texte : le post reste valable pour les prochaines mises à jour.
