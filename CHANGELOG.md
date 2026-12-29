# Changelog

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the
versioning follows [Semantic Versioning 2.0.0](https://semver.org/).

## [Unreleased]

## [1.1.1] - 2026-12-29

Faster startup, on-demand Backups metadata, and clearer download errors.

### Changed / Fixed

- Startup no longer computes Backups-page metadata (ZIP inspection and recursive
  profile-folder sizing) during `bootstrap`; it is loaded on demand when the page
  is opened. Manifest JSON files are read in parallel. On the local profile the
  measured bootstrap dropped from ~11.7 s to ~2.8 s and launch-to-rendered-UI
  from ~9.6 s to ~4.6 s (warm run).
- A small corner loading indicator is shown while the Backups metadata or a
  background feed refresh is loading after the interface is already visible.
- Downloader retries transient network/TLS failures once, then reports a
  localized `download.network_error` instead of `install.unexpected`. A 403 from
  `*.lotrointerface.com` is treated as “probably being validated by LOTRO
  Interface” (`download.pending_validation`), with a concise message.

## [1.1.0] - 2026-12-25

Plugin version management, automatic configuration snapshots, grouped update
journal, faster and safer updates, and GitHub/UI refinements.

### Added

- Plugin details now offer an optional version picker to download older releases
  from LOTRO Interface, while the main download button keeps installing the
  latest version. The update journal on the Backups page records version changes
  and can revert the latest update to an official plugin, restoring its saved
  plugin configuration and downloading the previous release again.
- Before updating an existing plugin, its profile configuration (`PluginData`,
  layouts, preferences and keymap) is automatically archived. Automatic config
  backups are rotated with at most **three** kept archives.

### Changed / Fixed

- Updates now use a whole-folder swap when at least 50% of the tracked and
  new files live in a plugin-owned directory (for example `Arebel/RaidCue`).
  The old folder is renamed once into the backup, the extracted folder is renamed
  once into place, and only the few sibling files are handled individually. This
  avoids thousands of per-file OneDrive filter operations during updates,
  including for small plugins as soon as a dedicated folder can be identified.
- During an update the progress dialog says when the automatic configuration
  snapshot is being written; long current-file lines are kept on one line with
  an ellipsis instead of wrapping.
- The automatic configuration snapshot is taken **once per update batch**, before
  downloading/extracting any plugin, and is shared by every journal entry from
  that batch. The progress dialog announces this phase explicitly.
- The update journal is now bundled: one append-only bundle per batch records
  the shared configuration snapshot and every affected plugin with its
  before/after version, action and completed/failed outcome. The Backups page
  renders one card per bundle; legacy single-plugin lines remain readable.
- The version picker in official plugin details is now placed directly below the
  metadata with a clearer "Change version / Choose another version" label.
- Fixed the detail dialog treating the empty version list as already loaded:
  opening a plugin now shows "Choose another version" and actually queries the
  LOTRO Interface archive list when clicked.
- BossCodex adoption no longer fails with `adopt.conflict` when standalone
  descriptors are detected in the shared `Arebel` folder. A compendium in a
  directory containing foreign `.plugin` descriptors only claims its own
  declared descriptors and stem-named folder instead of the whole author folder.
- The row-level "Import" action for an unmanaged detected plugin is now an
  import icon button with tooltip/aria-label. Required managed plugins such as
  Turbine Utilities show a disabled trash button (with protected-plugin hint)
  instead of no button at all.
- The GitHub catalogue toolbar now uses compact icon-only buttons with tooltips
  and accessible labels: a GitHub logo with an overlaid "+" adds a repository,
  followed by import, export and refresh icons.
- The Mes plugins toolbar and collection sharing bar now use compact icon-only
  buttons too: adopt-existing, uninstall-managed and update-all show a count
  badge with translated tooltip/aria-label; collection export/import are icon
  buttons with tooltips.
- Choosing a launcher (including OneLauncher via Steam) now gives immediate
  feedback ("Saving choice…"), disables repeated clicks while saving, and
  launcher-only settings saves skip the expensive catalog rebuild. The first
  import preparation shows "Looking for installed plugins…" while the initial
  feed loads; during the batched import only the compact progress card is
  shown instead of an empty import dialog behind it.
- RaidCue and other official plugins shipped without a `.plugincompendium`
  (plain `.plugin` packages) are now detected and offered for initial import.
  Adoption claims the stem-named plugin folder plus sibling helper descriptors,
  so a fresh profile can manage RaidCue again. On a fresh profile the initial
  import dialog now waits for the first feed refresh, because matching plain
  `.plugin` descriptors to official ids requires the feed; this prevents
  RaidCue from remaining an unmanaged row with an "Import" button after import.
- Initial import of existing plugins is now sent as one backend batch
  (`operations.adoptMany`). Previously every plugin triggered a full catalog
  rescan in `BuildStateAsync`, costing about three seconds per plugin regardless
  of its file count; the state is now rebuilt once after the batch and
  `adopt.progress` events keep the import overlay updated plugin by plugin.
- Installation progress notifications are coalesced to roughly one UI update per
  75 ms for plugins with more than 100 files (the final count is always sent).
  This stops thousands of WebView2 DOM updates per extraction/deployment phase
  from starving the actual file I/O; the extraction/install counters no longer
  appear frozen behind a backlog.
- Completed per-plugin update backups are cleaned on the next application start;
  they are no longer kept indefinitely. The download cache still keeps the last
  installed ZIP of every plugin. For GitHub and manually added plugins, the two
  previous ZIP versions are retained as well.
- Catalog selection was checked across pagination: the selected-ID set is not
  cleared by page navigation and the selection bar counts rows from every page.

## [1.0.1] - 2026-12-25

Faster extraction for large plugin archives.

### Changed

- Plugin archive extraction now runs on a worker thread with synchronous streams,
  a single pooled 80 KiB buffer and one directory creation per unique folder.
  This replaces the per-file asynchronous FileStreams and per-file buffers while
  keeping the same file-by-file extraction progress. On local benchmarks with
  progress callbacks, the median extraction time dropped from about 5.37 s to
  **5.21 s** for RaidCue 1.3.2 (8,370 files) and from about 5.24 s to **4.25 s**
  for ParseGraph 2.1 (6,743 files). Timings vary with disk cache and antivirus
  activity.

## [1.0.0] - 2026-12-25

First stable release — .NET 10 LTS and the stabilizations delivered through RC6.

### Changed

- Retargeted the application and its test suite from .NET 8, whose support ended
  in November 2026, to **.NET 10 LTS**. CI now builds with the .NET 10 SDK, and
  the portable-lite package requires the .NET Desktop Runtime 10 x64.

## [1.0.0-rc.6] - 2026-12-23

Sixth release candidate — faster deployment of large plugins.

### Changed

- Installing large plugins is much faster. The commit phase now runs off the UI
  thread and uses synchronous same-volume moves for staged files and backups
  instead of thousands of small asynchronous copies. The progress dialog also
  reports the deployed file count and current file during this phase.

## [1.0.0-rc.5] - 2026-12-23

Fifth release candidate — large plugin archives.

### Fixed

- Large icon-heavy plugin archives that legitimately contain more than 5,000
  files (for example RaidCue and ParseGraph) are accepted again. The file-count
  safeguard is raised from 5,000 to 50,000 while the 512 MiB uncompressed-size
  limit remains in place.

## [1.0.0-rc.4] - 2026-12-22

Fourth release candidate — lighter home screen and launcher convenience.

### Added

- New launcher setting: **Close the application after launching the game**
  (unchecked by default). When enabled, LOTRO Plugin Checker exits shortly after
  the configured launcher has started successfully; a launcher failure leaves it open.

### Changed

- The animated Overview hero is significantly lighter on the GPU: the canvas is
  capped at about 15 fps, uses fewer particles and shorter comet tails, renders at
  a lower pixel density and drops the full-frame halo redraw. The animation pauses
  when the window is hidden, unfocused or on another page.
- Removed the continuous paint-heavy CSS animations from the hero background and
  dot grid, the sidebar and the active navigation item. The visible sigil float
  and ring rotations are kept, but driven at the same low cadence as the canvas
  instead of 60 fps CSS animations. Functional spinners and short transitions remain.

## [1.0.0-rc.3] - 2026-12-22

Third release candidate — download reliability, progress feedback and startup polish.

### Added

- The installation progress dialog now reports archive extraction file by file
  (completed/total files and the current file) and advances during this stage.
- The installation progress dialog now shows download size progress
  (received/total) and a smoothed transfer-speed indicator with localized
  byte units.

### Changed

- The helper WebView2 used for LOTRO Interface is now created on first use instead
  of before the main interface is shown. The reinstall and handoff documentation
  explicitly lists the .NET Desktop Runtime 8 x64 prerequisite and the local SDK
  PATH caveat.

### Fixed

- A slow ordinary LOTRO Interface plugin page is no longer mistaken for an
  interactive Cloudflare check. The verification overlay is only shown when a
  challenge is actually detected, and the download session page is ready as soon
  as its DOM is interactive instead of waiting for every resource.
- Download-session pages that never become usable report a dedicated timeout
  error instead of a Cloudflare refusal.
- The Cancel button in the verification overlay now also cancels an official
  installation or collection import instead of doing nothing.
- The native splash stays above a dark WebView backdrop and is only removed after
  WebView2 has produced a painted frame, avoiding a blank white flash on slower PCs
  during startup.
- The golden arcs on the splash now trail behind their orbiting particles instead
  of running ahead of them.

## [1.0.0-rc.2] - 2026-12-20

Second release candidate — complete profile backups.

### Added

- Backup archives now contain the complete game profile: the installed `Plugins`
  folder, `lotro.keymap` (keyboard bindings), `UserPreferences.ini` (client
  preferences), `PluginData`, `ui/layouts` and `ui/skins`, plus the application
  plugin manifests and the custom GitHub source list. A single ZIP can therefore
  restore both the appearance and key bindings as well as the installed plugin set.
- The Backups page shows dedicated sources for installed plugins, keyboard bindings,
  client preferences and plugin-management state, with tags on each archive.

### Changed

- Restore uses the same safety backup, staging and rollback mechanism for files and
  folders across the game and application data directories. After restoring
  keybindings or plugins, close and restart LOTRO. Archives created by RC1 remain
  readable and restorable, including their safety backups.

## [1.0.0-rc.1] - 2026-12-20

First release candidate — local plugin archives and shareable plugin collections.

### Added

- Local ZIP installation: drag and drop a ZIP on the GitHub catalogue page (or use the
  file picker). The archive is checked for a readable `.plugin` descriptor; its name,
  version and author are offered in an editable form, then the plugin is installed
  through the normal safe pipeline. Local plugins get a **Local ZIP** badge in
  “My plugins”, can be uninstalled individually, and do not keep a compendium file
  that would duplicate their identity.
- A local ZIP carrying a LOTRO Interface `.plugincompendium` whose ID and normalised
  name match the official feed is recognised as that official plugin and keeps its
  compendium. Its embedded version is compared with the feed: identical version is
  up to date, a newer ZIP is shown as local newer, and an older ZIP leads to the
  normal update offer. Other ZIPs remain local custom plugins.
- Shareable `.lpcpack` collections: export selected installed plugins with a name,
  optional author and description. Official entries are references by ID and version,
  GitHub entries keep repository/tag/asset preferences, and local or off-repository
  plugins are attached as ZIP archives inside the collection. Import shows a preview
  before changing anything, resolves official feed entries, adds missing GitHub
  sources, installs embedded local ZIPs, and reports installed/updated/skipped/failed
  results. An entry whose normalised name already matches a plugin installed from
  another source is skipped instead of creating a duplicate across catalogues.

### Fixed

- Installation result outcomes are serialized as explicit strings (`installed`,
  `updated`, `failed`, …) for the web UI.

### Changed

- Startup now shows only the native splash. It stays until the web interface has
  completed its bootstrap and first render (with a minimum display time of 1.1 s);
  the second HTML splash was removed.
- GitHub releases for tagged builds, including betas, are published as the latest
  release so the download packages are visible from the repository home page. The
  built-in updater still filters beta versions by version string and never offers a
  beta to a stable user.

## [1.0.0-beta.3] - 2026-12-18

Third public beta release.

### Added

- Custom local catalogue of public GitHub plugins: add a repository with a custom display
  name (or fall back to the repository name), optional ZIP asset pattern and pre-release
  preference. The latest release is compared with the installed version and can be
  installed or updated without a `.plugincompendium` manifest.
- Import and export of the custom GitHub catalogue as a JSON list; installed plugins,
  paths, cache entries and any credentials are not exported.
- Custom GitHub entries can be edited afterwards (display name, ZIP asset pattern and
  pre-release preference), and a release version can be selected from the repository
  list (latest matching release by default). A name matching a LOTRO Interface plugin
  is flagged with a direct link to the official page; installing both is blocked
  unless explicitly confirmed.
- Installed GitHub plugins are mixed into “My plugins” with a GitHub badge; “Update
  all” updates both sources. Catalogue refresh also checks GitHub releases when the
  per-entry cache is old enough and the request count stays below the throttling guard.
- The GitHub catalogue has its own sidebar tab with the GitHub icon and a counter.
  Repository URLs containing `/releases`, `/release` or `/releases/tag/...` are
  normalised to `owner/repo`.

### Changed

- Translations are now split into one file per language (`i18n-fr.js`, `i18n-en.js`,
  `i18n-de.js`, `i18n-es.js` and `i18n-it.js`) instead of a shared file for French,
  English and German plus separate Spanish and Italian files.

## [1.0.0-beta.2] - 2026-12-18

Second public beta release.

### Added

- Explicit disclosure of AI-assisted development in the README (five languages), the
  LOTRO Interface community post and this changelog.
- New-version alert at startup or after a manual check, with a **Download update**
  button that opens the GitHub asset and a **Later** button. A given version is offered
  only once per session.

### Fixed

- Plugin downloads behind Cloudflare: the tool first opens the plugin page on
  `www.lotrointerface.com` in the embedded WebView2 browser to obtain the
  `cf_clearance` cookie before the HTTP download. Manual verification remains possible
  when Cloudflare requests it.

### Changed

- Installer: deleting settings, caches and backups is now an unchecked-by-default
  checkbox in the uninstaller, not an install-time task.
- Upgrade: the installer offers an optional reset of existing data; in-place upgrades
  keep settings by default.
- Catalogue: the plugin list is reloaded every time the application starts, without
  waiting six hours, and then at a configurable interval while the application stays
  open (15 min, 30 min by default, 1, 2 or 4 hours; enabled by default, can be disabled).
- Downloads: the last successfully installed archive is kept in the plugin cache; other
  cached versions are removed after a successful installation. It is reused for
  installation when its version and MD5 match the feed. The cache is not backed up,
  expires after 31 days, and can be listed, purged globally or deleted per plugin from
  the Backups page.
- Uninstall: the rollback copy is temporary and deleted after success; no permanent
  backup is kept.
- Multi-selection: the selection is preserved across catalogue pages; plugins installed
  or updated successfully are removed from the selection once the operation completes.
- Cloudflare verification: a prominent banner states **Cloudflare verification
  required** and asks the user to tick the box or follow the instructions shown on the
  page; the application then resumes automatically.
- Startup: a dark waiting screen in the application colours covers initialisation, then
  the interface fades in with the selected theme, avoiding white areas before
  JavaScript has finished initialising.

## [1.0.0-beta.1] - 2026-12-17

First public beta release. It is published as a GitHub *pre-release*; built-in updates
offer newer betas to beta users and only stable versions to stable users.

### Added

- .NET 8 WinForms desktop application with a modern HTML/CSS/JS interface in WebView2.
- Fully multilingual interface: French, English, German, Spanish and Italian; system
  language detection with English fallback; saved choice.
- Automatic plugin-list refresh at startup when it was more than 6 hours old, with an
  option to disable it; simple messages asking users to tick “I am human” when LOTRO
  Interface requests it.
- Configurable **Launch game** button: official LOTRO launcher, OneLauncher, custom
  Steam entry or custom executable. Detection of installed launchers and non-Steam
  shortcuts; Steam entry launched by its full identifier to preserve the Steam overlay.
- Launcher changes applied immediately (saved automatically), without reusing an
  executable path from another mode.
- Uninstall available directly from catalogue rows and the “My plugins” list for
  plugins tracked by the application.
- “My plugins” tab: “Updates” filter, “Update all” button, and, after **Verify**, an
  offer to install detected updates immediately.
- Built-in static LOTRO Plugin Compendium plugins (Turbine Examples and Turbine
  Utilities), including the `0` dependency and their manual installation.
- Deferred download: a “file not found” response is clearly presented as a version
  awaiting validation by LOTRO Interface, without changing the current installation or
  counting it as a definitive failure.
- Import of already installed plugins: the application creates a manifest of existing
  files without moving or modifying them. Unmanaged plugins are reported and can then be
  updated or uninstalled like those installed by the tool. For shared author folders,
  only the compendium, its descriptors and the subfolders named after them are claimed;
  shared resources remain intact.
- Global import from “My plugins” and an offer, on first start, to import all unmanaged
  installed plugins. The import form can select everything or choose plugins one by
  one; bulk uninstallation of managed plugins is also offered.
- “My plugins” sorting: updates first, name A–Z / Z–A, category or last update.
- Detection of LOTRO installed through Steam (official AppID `212500`) and a
  “LOTRO · Steam” suggestion among detected launchers.
- Home: each statistics card opens its corresponding view — updates or up-to-date
  plugins in “My plugins”, installed plugins, or the LOTRO Interface catalogue.
- Clearer labels: “Latest version” in the plugin detail sheet, and explicit references
  to the LOTRO Interface catalogue/plugins.
- Multi-selection in “My plugins” to uninstall selected managed plugins at once, with
  selection of all managed plugins.
- Multi-selection in the catalogue to install/update or uninstall in bulk; installed
  and non-installed plugins cannot be selected together (mutually exclusive selection).
- Uninstall of Turbine Examples (`0` identifier) allowed: the JavaScript guard and C#
  bridge validation confused identifier `0` with a missing identifier.
- Uninstall on OneDrive: folders carrying the Windows `ReadOnly` attribute are cleaned
  before deleting only the tracked files and folders that become empty.
- Static archives without `.plugincompendium`: real installation validated in an
  isolated folder for Turbine Examples (74 files) and Turbine Utilities (38 files). The
  `Beta_LuaPlugins/` prefix is removed automatically from the Examples archive.
- Plugin categories translated into five languages (25 LOTRO Interface feed categories,
  with a fallback to the original label for unknown categories).
- Link to the LOTRO Interface page directly on every catalogue and “My plugins” row, in
  addition to the detail-sheet button; opened in the default browser.
- “Report a bug” link in the sidebar to the project’s GitHub new-issue form, translated
  into five languages.
- Clicking anywhere on a plugin row in the catalogue opens its detail sheet, except
  button or checkbox clicks; install and uninstall actions use same-size icon buttons,
  with a soft red for uninstall.
- “Discover” and “My plugins” rows also open the detail sheet; redundant “Details”
  buttons removed and the install/uninstall action placed at the far right, with the
  same soft red button in both lists.
- Application version displayed in a small box at the bottom of the sidebar.
- Plugin update date displayed after the author in the catalogue and “My plugins”,
  formatted according to the interface language.
- Turbine Utilities (id 1064) installed automatically at startup when missing; it is
  protected against uninstallation and selection for uninstall in the interface.
  Turbine Examples (id 0) remains an optional catalogue plugin.
- Installer: deleting data (`%LOCALAPPDATA%\LotroPluginChecker`) is an option **unchecked
  by default**, with a new task name so it does not inherit the old checked state. Inno
  upgrades are in place with the same AppId and retain settings, caches and backups.
- Structured GitHub issue templates: detailed bug report (version, edition, Windows,
  language, launcher, log, checks) and feature request.
- First start: the application explicitly asks the user to choose a launcher (official
  launcher, OneLauncher, custom Steam entry or custom executable). No automatic mode or
  priority is applied; Turbine Utilities and Turbine Examples can be installed or removed
  through catalogue actions.
- Web interface fully embedded in the executable (HTML, CSS, JavaScript, translations
  and images): no editable `wwwroot` folder is shipped beside the published application.
- Truly standalone portable edition: with the `portable.flag` marker, all data
  (settings, cache, backups, manifests, WebView2 profile) goes into `data\` beside the
  executable, without falling back to AppData. The uninstaller of the installed edition
  offers a separate task to delete `%LOCALAPPDATA%\LotroPluginChecker`.
- Hybrid publishing: application DLLs are bundled into the single-file executable, but
  native libraries (graphics and WebView2) remain alongside it. This avoids apphost
  failure when creating `%TEMP%\.net\LotroPluginChecker` on some machines; the full
  package goes from 247 files to 7, and the lite portable to 2 files.
- Separate `portable-lite-win-x64` ZIP for machines that already have .NET Desktop
  Runtime 8 x64 (not the SDK). The installer and standard portable ZIP remain
  self-contained.
- XML Plugin Compendium feed retrieved through a real WebView2 session, with an
  embedded Cloudflare verification panel when interaction is required.
- Replay of session cookies, including partitioned cookies (CHIPS) read via CDP
  `Storage.getCookies` in addition to `CookieManager.GetCookiesAsync`.
- Recursive detection of installed plugins via `.plugincompendium` and local manifests.
- Dashboard, catalogue of 341 plugins, search, filters, sorting and pagination.
- Version comparison tolerant of `v` prefixes, pre-release suffixes and newer local
  versions; no automatic downgrade.
- Installation and update of ZIP plugins with checks on paths, sizes and MD5 when
  provided.
- Dependencies declared in the downloaded `.plugincompendium`, added automatically when
  available in the feed.
- Prior backup of replaced files, backup journal and automatic restore on failure or
  cancellation during writing.
- Removal only of obsolete files tracked by the application manifest.
- Safe uninstall of plugins installed by the application: prior backup copy, removal
  only of tracked files, preservation of neighbouring user files and `PluginData`,
  automatic restore on failure.
- Backups page: ZIP archiving of `PluginData`, `ui\layouts` and `ui\skins`, archive list,
  restore with automatic prior backup and ability to restore that backup to return to the
  previous state; delete an archive with confirmation.
- Data directory, feed cache, backups and WebView2 profile in
  `%LOCALAPPDATA%\LotroPluginChecker`, with a local fallback if that folder is
  inaccessible.
- New-version check via GitHub releases, 24-hour cache and download link; no update is
  installed automatically.
- Centralised SemVer versioning, changelog, GitHub Actions workflow.
- Inno Setup installer (French, English, German, Spanish, Italian) with choice of install
  folder, Start Menu folder and Desktop shortcut checked by default; portable archive
  included.
- `signtool` signing step ready for a PFX certificate or a certificate thumbprint.
- 107 automated tests for the XML parser, cookies, versions, ZIP archives,
  backup/restore, uninstall, update service and launcher.

### Security

- DTDs forbidden in XML files and dangerous paths forbidden in ZIP archives.
- Size-limited downloads, controlled redirects, cookies limited to the relevant domain
  and path.
- No telemetry; Cloudflare cookies remain in the local WebView2 profile.
- Profile restore refused while the LOTRO client is running, to avoid it rewriting files
  during the operation.

[Unreleased]: https://github.com/FHoulbreque/LotroPluginChecker/compare/v1.1.1...HEAD
[1.1.1]: https://github.com/FHoulbreque/LotroPluginChecker/releases/tag/v1.1.1
[1.1.0]: https://github.com/FHoulbreque/LotroPluginChecker/releases/tag/v1.1.0
[1.0.1]: https://github.com/FHoulbreque/LotroPluginChecker/releases/tag/v1.0.1
[1.0.0]: https://github.com/FHoulbreque/LotroPluginChecker/releases/tag/v1.0.0
[1.0.0-rc.6]: https://github.com/FHoulbreque/LotroPluginChecker/releases/tag/v1.0.0-rc.6
[1.0.0-rc.5]: https://github.com/FHoulbreque/LotroPluginChecker/releases/tag/v1.0.0-rc.5
[1.0.0-rc.4]: https://github.com/FHoulbreque/LotroPluginChecker/releases/tag/v1.0.0-rc.4
[1.0.0-rc.3]: https://github.com/FHoulbreque/LotroPluginChecker/releases/tag/v1.0.0-rc.3
[1.0.0-rc.2]: https://github.com/FHoulbreque/LotroPluginChecker/releases/tag/v1.0.0-rc.2
[1.0.0-rc.1]: https://github.com/FHoulbreque/LotroPluginChecker/releases/tag/v1.0.0-rc.1
[1.0.0-beta.3]: https://github.com/FHoulbreque/LotroPluginChecker/releases/tag/v1.0.0-beta.3
[1.0.0-beta.2]: https://github.com/FHoulbreque/LotroPluginChecker/releases/tag/v1.0.0-beta.2
[1.0.0-beta.1]: https://github.com/FHoulbreque/LotroPluginChecker/releases/tag/v1.0.0-beta.1
