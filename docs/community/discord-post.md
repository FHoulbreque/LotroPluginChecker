# Post Discord — forum de présentation

## Titre suggéré

LOTRO Plugin Checker — open-source Windows companion for LOTRO plugins

## Corps du post (anglais, prêt à coller)

Hi everyone! I'd like to share **LOTRO Plugin Checker**, an open-source Windows desktop companion for managing *The Lord of the Rings Online* plugins from one place.

It combines the LOTRO Interface catalogue, safe installs and updates, backups, an optional GitHub catalogue, local ZIP installs and shareable collections in one app. It is a desktop utility, not an in-game plugin, and collects no telemetry.

**What it does**

• **LOTRO Interface catalogue** — search, filter and sort the plugin feed, open details and go straight to the plugin page. Multi-selection is kept across pages.
• **Safe install and updates** — files are backed up before replacement and restored on failure. Supported dependencies are queued automatically, and Turbine Utilities is installed and protected when needed.
• **Other sources: GitHub and local ZIPs** — add public GitHub repositories in the **Other sources** tab, with a custom name, optional ZIP pattern, pre-releases and release selection. Install/update from ZIP releases even without a `.plugincompendium`. You can also drag and drop a local plugin ZIP: its `.plugin` descriptor is checked, its name/version/author can be edited, and an official LOTRO Interface `.plugincompendium` is recognised as that official plugin and compared with the feed.
• **Shareable collections** — export selected installed plugins as a `.lpcpack` file (name, optional author and description). Official and GitHub plugins are references; local or off-repository plugins are embedded as ZIPs. Import shows a preview, adds missing GitHub sources and installs the selected ZIPs.
• **GitHub source list import/export** — save custom GitHub repositories and preferences as JSON.
• **One mixed “My plugins” list** — official, GitHub and local plugins together, with GitHub or Local ZIP badges. **Update all** covers official and GitHub updates.
• **Same-name protection** — warns and links to the official page when a GitHub or local plugin shares a name with another installed source. Both installs are blocked by default (with an opt-in override); collection imports skip duplicates automatically.
• **Backups and download cache** — back up PluginData, saved UI layouts and UI skins as ZIPs; restore or delete archives. The download cache reuses valid archives and expires entries after 31 days.
• **Conveniences** — launcher choice, light/dark theme, five languages (English, French, German, Spanish, Italian), no telemetry.

**Screenshots**

Overview
https://raw.githubusercontent.com/FHoulbreque/LotroPluginChecker/main/docs/screenshots/forum-overview-en-800.png

LOTRO Interface catalogue
https://raw.githubusercontent.com/FHoulbreque/LotroPluginChecker/main/docs/screenshots/forum-catalogue-en-800.png

Other sources — GitHub and local ZIPs
https://raw.githubusercontent.com/FHoulbreque/LotroPluginChecker/main/docs/screenshots/forum-github-en-800.png

My plugins — all sources together
https://raw.githubusercontent.com/FHoulbreque/LotroPluginChecker/main/docs/screenshots/forum-my-plugins-en-800.png

Backups
https://raw.githubusercontent.com/FHoulbreque/LotroPluginChecker/main/docs/screenshots/forum-backups-en-800.png

Settings
https://raw.githubusercontent.com/FHoulbreque/LotroPluginChecker/main/docs/screenshots/forum-settings-en-800.png

**Download and requirements**

Get it on GitHub: https://github.com/FHoulbreque/LotroPluginChecker

Installers and portable ZIPs are on the **Releases** page. Windows 10/11 x64 and Microsoft Edge WebView2 Runtime are required. MIT-licensed.

This release candidate is unsigned, so Windows SmartScreen may show a warning. Choose **More info → Run anyway** if downloaded from the GitHub release.

**Transparency:** developed with AI assistance for code, debugging, docs and visual design. Changes are reviewed and tested before release.

Feedback and bug reports are welcome on GitHub Issues or in this thread. Thanks for taking a look!

## Notes d’utilisation

- Le texte ci-dessus est en anglais et le lien principal pointe vers le dépôt GitHub.
- Les six URL d’images sont les versions forum 800 px déjà présentes dans le dépôt. Coller le corps tel quel dans Discord : les URL brutes d’images sont automatiquement intégrées par Discord.
- Si l’intégration automatique ne fonctionne pas dans le salon, joindre directement les fichiers `forum-overview-en-800.png`, `forum-catalogue-en-800.png`, `forum-github-en-800.png`, `forum-my-plugins-en-800.png`, `forum-backups-en-800.png` et `forum-settings-en-800.png` du dossier `docs/screenshots/`, puis retirer les lignes d’URL correspondantes.
- Aucun numéro de version n’apparaît dans le titre ni dans le texte : le post reste valable pour les prochaines mises à jour.
