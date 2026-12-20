Hi everyone! I'd like to share **LOTRO Plugin Checker**, an open-source Windows desktop companion for managing *The Lord of the Rings Online* plugins.

It combines the LOTRO Interface catalogue, safe installs and updates, backups, an optional GitHub catalogue, local ZIP installs and shareable collections in one app. It is a desktop utility, not an in-game plugin, and collects no telemetry.

**What it does**

• **LOTRO Interface catalogue** — search, filter and sort the plugin feed, open details and go straight to the plugin page. Multi-selection is kept across pages.
• **Safe install and updates** — files are backed up before replacement and restored on failure. Supported dependencies are queued automatically, and Turbine Utilities is installed and protected when needed.
• **Other sources: GitHub and local ZIPs** — add public GitHub repositories in the **Other sources** tab with a custom name, optional ZIP pattern, pre-releases and release selection; install/update from ZIP releases even without a `.plugincompendium`. You can also drop a local plugin ZIP: its `.plugin` descriptor is checked and its name/version/author can be edited. A ZIP with a matching official LOTRO Interface `.plugincompendium` is recognised as that official plugin and compared with the feed. Custom GitHub sources can be exported/imported as JSON.
• **Shareable collections** — export selected installed plugins as a `.lpcpack` file. Official and GitHub plugins are references; local or off-repository plugins are embedded as ZIPs. Import shows a preview, adds missing GitHub sources and installs the selected ZIPs.
• **One mixed “My plugins” list** — official, GitHub and local plugins together, with GitHub or Local ZIP badges. **Update all** covers official and GitHub updates.
• **Same-name protection** — warns and links to the official page when a GitHub or local plugin shares a name with another installed source. Both installs are blocked by default (with an opt-in override); collection imports skip duplicates automatically.
• **Full profile backups and download cache** — save installed plugins, keyboard bindings (`lotro.keymap`), client preferences (`UserPreferences.ini`), PluginData, layouts, skins, the plugin list and GitHub sources in one ZIP. Restore creates a safety backup and rollback. The download cache reuses valid archives and expires after 31 days.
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

Installers and portable ZIPs are on the **Releases** page. Requires Windows 10/11 x64 and Microsoft Edge WebView2 Runtime. MIT-licensed.

This release candidate is unsigned, so Windows SmartScreen may show a warning. Choose **More info → Run anyway** if downloaded from the GitHub release.

**AI-assisted development:** code, debugging, docs and visual design. Changes are reviewed and tested before release.

Feedback and bug reports are welcome on GitHub Issues or in this thread. Thanks for taking a look!
