(() => {
  "use strict";

  const I18N = window.LPC_I18N || { fr: {}, en: {}, de: {} };
  const LANG_TAGS = { fr: "fr-FR", en: "en-GB", de: "de-DE", es: "es-ES", it: "it-IT" };
  const DEFAULT_FEED = "https://api.lotrointerface.com/fav/plugincompendium.xml";
  const STATUS_FILTERS = {
    all: null,
    notInstalled: ["notInstalled"],
    updates: ["updateAvailable"],
    installed: ["upToDate", "localNewer", "different"],
  };
  const SELECTABLE = new Set(["notInstalled", "updateAvailable", "different"]);

  const app = {
    data: null,
    page: "overview",
    lang: "fr",
    busy: null,
    catalog: { search: "", status: "all", category: "all", sort: "name", page: 1, pageSize: 15, selected: new Set() },
    settingsDirty: false,
    installedFilter: "all",
    detailId: null,
    progress: null,
  };

  const pending = new Map();
  let nextRequestId = 1;
  let updateChecking = false;
  let confirmResolver = null;
  let launcherSaveQueue = Promise.resolve();

  const $ = (id) => document.getElementById(id);
  const icon = (name, extra = "") =>
    `<svg class="icon${extra ? " " + extra : ""}" aria-hidden="true"><use href="#i-${name}"></use></svg>`;
  const ESC = { "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" };
  const esc = (value) => String(value ?? "").replace(/[&<>"']/g, (c) => ESC[c]);
  const norm = (value) => String(value ?? "").toLowerCase().normalize("NFD").replace(/[\u0300-\u036f]/g, "");

  function t(key, vars = {}) {
    const dict = I18N[app.lang] || I18N.en || {};
    let text = dict[key];
    if (text === undefined) text = I18N.en?.[key];
    if (text === undefined) text = key;
    return String(text).replace(/\{(\w+)\}/g, (_, name) => (vars[name] === undefined || vars[name] === null ? "" : String(vars[name])));
  }

  function hasKey(dict, key) {
    return Object.prototype.hasOwnProperty.call(dict, key);
  }

  function translateError(error) {
    const code = error && error.code ? String(error.code) : "";
    const dict = I18N[app.lang] || {};
    const english = I18N.en || {};
    const key = "error." + code;
    if (code && (hasKey(dict, key) || hasKey(english, key))) {
      return t(key, { ...(error.details || {}), message: error.message || "" });
    }
    return t("error.generic", { message: (error && error.message) || String(error) });
  }

  function resultText(result) {
    const code = result && result.messageCode ? String(result.messageCode) : "";
    const dict = I18N[app.lang] || {};
    const english = I18N.en || {};
    for (const prefix of ["result.", "error."]) {
      const key = prefix + code;
      if (code && (hasKey(dict, key) || hasKey(english, key))) return t(key, { message: result.detail || "" });
    }
    return code || t("result.install.unexpected");
  }

  /* ── Bridge with the WinForms host ─────────────────────────────── */
  function invoke(type, payload = {}) {
    return new Promise((resolve, reject) => {
      const id = nextRequestId++;
      pending.set(id, { resolve, reject });
      try {
        window.chrome.webview.postMessage({ kind: "request", id, type, payload });
      } catch (error) {
        pending.delete(id);
        reject(error);
      }
    });
  }

  function onHostMessage(event) {
    let message = event.data;
    if (typeof message === "string") {
      try { message = JSON.parse(message); } catch { return; }
    }
    if (!message || typeof message !== "object") return;
    if (message.kind === "response") {
      const request = pending.get(message.id);
      if (!request) return;
      pending.delete(message.id);
      if (message.ok) request.resolve(message.data);
      else {
        const error = new Error(message.error?.message || message.error?.code || "error");
        error.code = message.error?.code || "error";
        error.details = message.error?.details || null;
        request.reject(error);
      }
    } else if (message.kind === "event" && message.type === "install.progress") {
      onInstallProgress(message.data);
    }
  }

  /* ── Language, theme, formatting ───────────────────────────────── */
  function localeTag() {
    return LANG_TAGS[app.lang] || "en-GB";
  }

  function applyStaticTranslations() {
    document.querySelectorAll("[data-i18n]").forEach((el) => { el.textContent = t(el.dataset.i18n); });
    document.querySelectorAll("[data-i18n-placeholder]").forEach((el) => { el.placeholder = t(el.dataset.i18nPlaceholder); });
    document.querySelectorAll("[data-i18n-title]").forEach((el) => { el.title = t(el.dataset.i18nTitle); });
    document.querySelectorAll("[data-i18n-aria-label]").forEach((el) => { el.setAttribute("aria-label", t(el.dataset.i18nAriaLabel)); });
    $("topbarTitle").textContent = t("page." + app.page);
    document.title = t("app.title");
  }

  function applyLanguage(language) {
    app.lang = LANG_TAGS[language] ? language : "en";
    document.documentElement.lang = app.lang;
    applyStaticTranslations();
  }

  function resolvedTheme() {
    const preference = app.data?.settings?.theme || "system";
    if (preference !== "system") return preference;
    return window.matchMedia && window.matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light";
  }

  function applyTheme() {
    const theme = resolvedTheme();
    document.documentElement.dataset.theme = theme;
    const isDark = theme === "dark";
    const use = $("themeIconUse");
    if (use) use.setAttribute("href", isDark ? "#i-sun" : "#i-moon");
    const label = t(isDark ? "topbar.themeToLight" : "topbar.themeToDark");
    $("themeToggle").title = label;
    $("themeToggle").setAttribute("aria-label", label);
  }

  function formatNumber(value) {
    const number = Number(value) || 0;
    try {
      return new Intl.NumberFormat(localeTag(), number >= 10000 ? { notation: "compact", maximumFractionDigits: 1 } : {}).format(number);
    } catch { return String(number); }
  }

  function formatBytes(bytes) {
    const value = Number(bytes) || 0;
    if (value <= 0) return "—";
    const units = ["B", "KB", "MB", "GB"];
    let n = value;
    let unit = 0;
    while (n >= 1024 && unit < units.length - 1) { n /= 1024; unit++; }
    try { return `${new Intl.NumberFormat(localeTag(), { maximumFractionDigits: unit === 0 ? 0 : 1 }).format(n)} ${units[unit]}`; }
    catch { return `${n.toFixed(unit === 0 ? 0 : 1)} ${units[unit]}`; }
  }

  function formatDate(value, withTime = false) {
    if (!value) return "—";
    const date = new Date(value);
    if (Number.isNaN(date.getTime())) return "—";
    try {
      return new Intl.DateTimeFormat(localeTag(), withTime
        ? { day: "numeric", month: "short", year: "numeric", hour: "2-digit", minute: "2-digit" }
        : { day: "numeric", month: "short", year: "numeric" }).format(date);
    } catch { return date.toLocaleString(); }
  }

  function formatRelative(value) {
    if (!value) return t("time.unknown");
    const date = new Date(value);
    if (Number.isNaN(date.getTime())) return t("time.unknown");
    const seconds = Math.max(0, Math.round((Date.now() - date.getTime()) / 1000));
    if (seconds < 45) return t("time.justNow");
    if (seconds < 3600) return t("time.minutes", { count: Math.max(1, Math.round(seconds / 60)) });
    if (seconds < 86400) return t("time.hours", { count: Math.round(seconds / 3600) });
    return t("time.days", { count: Math.round(seconds / 86400) });
  }

  function shortPath(path) {
    const parts = String(path || "").split(/[\\/]/).filter(Boolean);
    if (parts.length <= 3) return path || "—";
    return "…\\" + parts.slice(-3).join("\\");
  }

  /* ── Data helpers ──────────────────────────────────────────────── */
  function feed() { return app.data?.feed || null; }
  function catalog() { return app.data?.catalog || []; }
  function entryById(id) { return catalog().find((entry) => entry.id === id) || null; }
  function countStatus(status) { return catalog().filter((entry) => entry.status === status).length; }
  function isSelectable(status) { return SELECTABLE.has(status); }
  function primaryAction(status) {
    if (status === "notInstalled") return { label: "action.install", icon: "download", force: false };
    if (status === "updateAvailable") return { label: "action.update", icon: "download", force: false };
    if (status === "different") return { label: "action.align", icon: "download", force: false };
    return null;
  }
  function avatarTone(id) { return "avatar-tone-" + (Math.abs(Number(id) || 0) % 5); }
  function avatarHtml(entry, extra = "") {
    const initial = (String(entry.name || "?").trim()[0] || "?").toUpperCase();
    return `<span class="plugin-avatar ${avatarTone(entry.id)}${extra ? " " + extra : ""}" aria-hidden="true">${esc(initial)}</span>`;
  }
  function statusPill(status) {
    return `<span class="status-pill status-${esc(status)}">${esc(t("status." + status))}</span>`;
  }
  function emptyState(iconName, title, text, actionsHtml = "") {
    return `<div class="empty-state"><span class="empty-icon">${icon(iconName)}</span><strong>${esc(title)}</strong><p>${esc(text)}</p>${actionsHtml}</div>`;
  }
  function pruneSelection() {
    const allowed = new Map(catalog().map((entry) => [entry.id, entry]));
    for (const id of Array.from(app.catalog.selected)) {
      const entry = allowed.get(id);
      if (!entry || !isSelectable(entry.status)) app.catalog.selected.delete(id);
    }
  }

  /* ── Rendering: shell / navigation ─────────────────────────────── */
  function navigate(page) {
    if (!["overview", "catalog", "installed", "backups", "settings"].includes(page)) return;
    app.page = page;
    document.querySelectorAll(".page").forEach((section) => { section.hidden = section.dataset.page !== page; });
    document.querySelectorAll(".nav-item").forEach((button) => {
      const active = button.dataset.nav === page;
      button.classList.toggle("is-active", active);
      if (active) button.setAttribute("aria-current", "page"); else button.removeAttribute("aria-current");
    });
    $("topbarTitle").textContent = t("page." + page);
    if (page === "settings" && !app.settingsDirty) syncSettingsForm(true);
    document.querySelector(".content")?.scrollTo({ top: 0 });
  }

  function renderNav() {
    const total = catalog().length;
    const navCount = $("navCatalogCount");
    navCount.hidden = total === 0;
    navCount.textContent = formatNumber(total);
    const updates = countStatus("updateAvailable");
    const badge = $("navUpdateBadge");
    badge.hidden = updates === 0;
    badge.textContent = String(updates);
  }

  function renderSidebarFeed() {
    const dot = $("sidebarFeedDot");
    dot.classList.remove("is-live", "is-cached");
    const current = feed();
    if (!current) {
      $("sidebarFeedSub").textContent = t("sidebar.noFeed");
      return;
    }
    if (current.fromCache) {
      dot.classList.add("is-cached");
      $("sidebarFeedSub").textContent = t("sidebar.cachedTime", { time: formatRelative(current.fetchedAt) });
    } else {
      dot.classList.add("is-live");
      $("sidebarFeedSub").textContent = `${t("sidebar.connected")} · ${formatRelative(current.fetchedAt)}`;
    }
  }

  function renderAll() {
    if (!app.data) return;
    applyLanguage(app.data.settings?.language || app.lang);
    applyTheme();
    renderNav();
    renderSidebarFeed();
    renderOverview();
    renderCatalog();
    renderInstalled();
    renderBackups();
    renderSettings();
    renderUpdateUi();
    updateBusyUi();
    if ($("detailDialog").open) renderDetail();
  }

  /* ── Rendering: overview ───────────────────────────────────────── */
  function renderOverview() {
    if (!app.data) return;
    const entries = catalog();
    const current = feed();
    const updates = entries.filter((entry) => entry.status === "updateAvailable");
    const installed = entries.filter((entry) => entry.status !== "notInstalled");
    const upToDate = entries.filter((entry) => entry.status === "upToDate");
    const hasFeed = current !== null;
    let heroClass = "hero-neutral";
    let heroIcon = "globe";
    let eyebrow = "";
    let title = "";
    let text = "";
    let actions = "";

    if (!hasFeed) {
      heroIcon = "globe";
      eyebrow = t("overview.hero.noFeedEyebrow");
      title = t("overview.hero.noFeedTitle");
      text = t("overview.hero.noFeedText");
      actions = `<button type="button" class="btn btn-primary" data-overview-action="refresh">${icon("refresh")}${esc(t("overview.hero.noFeedAction"))}</button>`;
    } else if (updates.length > 0) {
      heroClass = "hero-update";
      heroIcon = "sparkles";
      eyebrow = t("overview.hero.updateEyebrow");
      title = t("overview.hero.updateTitle");
      text = t("overview.hero.updateText");
      actions = `<button type="button" class="btn btn-primary" data-overview-action="updateAll">${icon("download")}${esc(t("action.updateAllCount", { count: updates.length }))}</button>
        <button type="button" class="btn btn-outline-hero" data-nav="catalog">${esc(t("overview.hero.explore"))}</button>`;
    } else if (installed.length > 0) {
      heroClass = "hero-good";
      heroIcon = "check-circle";
      eyebrow = t("overview.hero.goodEyebrow");
      title = t("overview.hero.goodTitle");
      text = t("overview.hero.goodText");
      actions = `<button type="button" class="btn btn-primary" data-nav="catalog">${esc(t("overview.hero.explore"))}</button>`;
    } else {
      heroIcon = "sparkles";
      eyebrow = t("overview.hero.readyEyebrow");
      title = t("overview.hero.readyTitle");
      text = t("overview.hero.readyText", { count: entries.length });
      actions = `<button type="button" class="btn btn-primary" data-nav="catalog">${esc(t("overview.hero.explore"))}</button>`;
    }

    const checkLine = hasFeed
      ? `<p class="hero-check">${esc(t("overview.hero.lastCheck", { time: formatRelative(current.fetchedAt) }))}</p>`
      : "";
    $("heroMount").innerHTML = `<section class="hero ${heroClass}">
      <div class="hero-copy">
        <div class="hero-eyebrow">${icon(heroIcon)}<span>${esc(eyebrow)}</span></div>
        <h2>${esc(title)}</h2>
        <p>${esc(text)}</p>
        ${checkLine}
        <div class="hero-actions">${actions}</div>
      </div>
      <div class="hero-sigil" aria-hidden="true">${icon(hasFeed && updates.length === 0 ? "shield" : heroIcon)}</div>
    </section>`;

    const statDefs = [
      { key: "overview.statUpdates", value: updates.length, cls: "is-update", iconName: "alert" },
      { key: "overview.statUpToDate", value: upToDate.length, cls: "is-good", iconName: "check-circle" },
      { key: "overview.statInstalled", value: installed.length, cls: "is-installed", iconName: "layers" },
      { key: "overview.statCatalog", value: entries.length, cls: "is-total", iconName: "box" },
    ];
    $("statsMount").innerHTML = statDefs.map((stat) => `<div class="stat-card">
      <span class="stat-icon ${stat.cls}">${icon(stat.iconName)}</span>
      <div class="stat-copy"><span class="stat-number">${formatNumber(stat.value)}</span><span class="stat-label">${esc(t(stat.key))}</span></div>
    </div>`).join("");

    renderOverviewList(current, updates);
    renderOverviewInstallation();
    renderOverviewSource(current);
  }

  function renderOverviewList(current, updates) {
    const panel = $("overviewListPanel");
    let heading = "";
    let subtitle = "";
    let body = "";
    let foot = "";
    if (!current) {
      heading = t("overview.updatesTitle");
      subtitle = t("overview.feedNeeded");
      body = `<div class="overview-empty">${icon("info")}<div><strong>${esc(t("overview.feedPendingTitle"))}</strong>${esc(t("overview.feedNeeded"))}</div></div>`;
    } else if (updates.length > 0) {
      heading = t("overview.updatesTitle");
      subtitle = t("overview.updatesSub");
      const list = [...updates].sort((a, b) => a.name.localeCompare(b.name, localeTag())).slice(0, 6);
      body = `<div class="overview-list">${list.map((entry) => overviewRow(
        entry,
        `<span class="overview-version"><strong>${esc(entry.installedVersion || "—")}</strong> → ${esc(entry.version)}</span>`,
        "action.update"
      )).join("")}</div>`;
      if (updates.length > list.length) {
        foot = `<div class="panel-foot"><button type="button" class="btn btn-ghost btn-sm" data-overview-action="viewUpdates">${esc(t("overview.views"))} ${icon("arrow-right")}</button></div>`;
      }
    } else {
      heading = t("overview.suggestionsTitle");
      subtitle = t("overview.suggestionsSub");
      const suggestions = catalog().filter((entry) => entry.status === "notInstalled")
        .sort((a, b) => (b.downloads - a.downloads) || a.name.localeCompare(b.name, localeTag()))
        .slice(0, 5);
      if (suggestions.length === 0) {
        body = `<div class="overview-empty">${icon("check-circle")}<div><strong>${esc(t("overview.noActionTitle"))}</strong>${esc(t("overview.noSuggestionText"))}</div></div>`;
      } else {
        body = `<div class="overview-list">${suggestions.map((entry) => overviewRow(
          entry,
          `<span class="overview-version"><strong>${esc(entry.version)}</strong></span>`,
          "action.install"
        )).join("")}</div>`;
        foot = `<div class="panel-foot"><button type="button" class="btn btn-ghost btn-sm" data-overview-action="viewMissing">${esc(t("overview.views"))} ${icon("arrow-right")}</button></div>`;
      }
    }
    panel.innerHTML = `<div class="panel-head"><div><h2 id="overviewListTitle">${esc(heading)}</h2><p>${esc(subtitle)}</p></div></div>
      ${body}${foot}`;
  }

  function overviewRow(entry, versionHtml, actionKey) {
    return `<div class="overview-row">
      ${avatarHtml(entry)}
      <div class="overview-plugin"><strong>${esc(entry.name)}</strong><span>${esc(t("catalog.by", { author: entry.author || "—" }))}</span></div>
      ${versionHtml}
      <button type="button" class="btn btn-outline btn-sm" data-install-id="${entry.id}" data-force="false"${app.busy ? " disabled" : ""}>${esc(t(actionKey))}</button>
    </div>`;
  }

  function renderOverviewInstallation() {
    const exists = Boolean(app.data.directory?.exists);
    $("installationPanel").innerHTML = `<div class="info-panel-head">${icon("folder")}<h2 id="installationTitle">${esc(t("overview.installCardTitle"))}</h2></div>
      <p class="info-path">${esc(app.data.settings.pluginDirectory)}</p>
      <div class="path-state ${exists ? "is-good" : "is-bad"}">${icon(exists ? "check-circle" : "alert")}<span>${esc(t(exists ? "overview.pathGood" : "overview.pathBad"))}</span></div>
      <div class="info-actions">
        <button type="button" class="btn btn-outline btn-sm" data-open-folder="plugin"${exists ? "" : " disabled"}>${icon("folder")}${esc(t("action.openFolder"))}</button>
        <button type="button" class="btn btn-ghost btn-sm" data-nav="settings">${esc(t("overview.manageSettings"))}</button>
      </div>`;
  }

  function renderOverviewSource(current) {
    let stateText = t("overview.sourceNone");
    if (current) stateText = t(current.fromCache ? "overview.sourceCached" : "overview.sourceLive");
    const items = current ? formatNumber(current.itemCount) : "—";
    const checked = current ? formatRelative(current.fetchedAt) : "—";
    $("sourcePanel").innerHTML = `<div class="info-panel-head">${icon("globe")}<h2 id="sourceTitle">${esc(t("overview.sourceCardTitle"))}</h2></div>
      <div class="info-list">
        <div class="info-line"><span>${esc(t("overview.sourceItems"))}</span><strong>${esc(items)}</strong></div>
        <div class="info-line"><span>${esc(t("overview.sourceState"))}</span><strong>${esc(stateText)}</strong></div>
        <div class="info-line"><span>${esc(t("overview.sourceChecked"))}</span><strong>${esc(checked)}</strong></div>
      </div>
      <div class="info-actions"><button type="button" class="btn btn-outline btn-sm" data-overview-action="refresh"${app.busy ? " disabled" : ""}>${icon("refresh")}${esc(t("topbar.refresh"))}</button></div>`;
  }

  /* ── Rendering: catalog ───────────────────────────────────────── */
  function normalizedSearchText(entry) {
    return norm([entry.name, entry.author, entry.category, entry.description].join(" "));
  }

  function filteredCatalog() {
    let list = catalog().slice();
    const query = norm(app.catalog.search).trim();
    if (query) {
      const tokens = query.split(/\s+/).filter(Boolean);
      list = list.filter((entry) => {
        const haystack = normalizedSearchText(entry);
        return tokens.every((token) => haystack.includes(token));
      });
    }
    const statuses = STATUS_FILTERS[app.catalog.status];
    if (statuses) list = list.filter((entry) => statuses.includes(entry.status));
    if (app.catalog.category !== "all") list = list.filter((entry) => entry.category === app.catalog.category);
    const collator = new Intl.Collator(localeTag(), { sensitivity: "base", numeric: true });
    switch (app.catalog.sort) {
      case "downloads": list.sort((a, b) => (b.downloads - a.downloads) || collator.compare(a.name, b.name)); break;
      case "updated": list.sort((a, b) => (new Date(b.updatedAt || 0) - new Date(a.updatedAt || 0)) || collator.compare(a.name, b.name)); break;
      case "size": list.sort((a, b) => (b.sizeBytes - a.sizeBytes) || collator.compare(a.name, b.name)); break;
      default: list.sort((a, b) => collator.compare(a.name, b.name)); break;
    }
    return list;
  }

  function renderCatalog() {
    const entries = catalog();
    const hasFeed = feed() !== null;
    const search = $("catalogSearch");
    const categorySelect = $("catalogCategory");
    const sortSelect = $("catalogSort");
    search.disabled = !hasFeed;
    categorySelect.disabled = !hasFeed;
    sortSelect.disabled = !hasFeed;
    if (search.value !== app.catalog.search) search.value = app.catalog.search;
    sortSelect.value = app.catalog.sort;
    $("catalogTableWrap").hidden = true;
    $("catalogEmpty").hidden = true;
    $("selectionBar").hidden = true;
    $("catalogPagination").hidden = true;
    $("catalogPagination").innerHTML = "";
    $("catalogResultCount").textContent = "";
    $("catalogBody").innerHTML = "";

    const categories = Array.from(new Set(entries.map((entry) => entry.category).filter(Boolean)))
      .sort((a, b) => a.localeCompare(b, localeTag()));
    if (app.catalog.category !== "all" && !categories.includes(app.catalog.category)) app.catalog.category = "all";
    categorySelect.innerHTML = `<option value="all">${esc(t("catalog.allCategories"))}</option>` +
      categories.map((category) => `<option value="${esc(category)}">${esc(category)}</option>`).join("");
    categorySelect.value = app.catalog.category;

    const filterCounts = {
      all: entries.length,
      notInstalled: countStatus("notInstalled"),
      updates: countStatus("updateAvailable"),
      installed: entries.filter((entry) => STATUS_FILTERS.installed.includes(entry.status)).length,
    };
    $("catalogFilters").innerHTML = Object.keys(STATUS_FILTERS).map((key) =>
      `<button type="button" class="filter-chip${app.catalog.status === key ? " is-active" : ""}" data-filter="${key}" aria-pressed="${app.catalog.status === key ? "true" : "false"}">${esc(t("filter." + key))}<span class="chip-count">${formatNumber(filterCounts[key])}</span></button>`
    ).join("");

    if (!hasFeed) {
      $("catalogEmpty").hidden = false;
      $("catalogEmpty").innerHTML = emptyState("globe", t("catalog.feedMissingTitle"), t("catalog.feedMissingText"),
        `<button type="button" class="btn btn-primary btn-sm" data-overview-action="refresh"${app.busy ? " disabled" : ""}>${icon("refresh")}${esc(t("topbar.refresh"))}</button>`);
      $("selectPageCheckbox").checked = false;
      $("selectPageCheckbox").indeterminate = false;
      $("selectPageCheckbox").disabled = true;
      pruneSelection();
      updateBusyUi();
      return;
    }

    const filtered = filteredCatalog();
    const totalPages = Math.max(1, Math.ceil(filtered.length / app.catalog.pageSize));
    app.catalog.page = Math.min(Math.max(1, app.catalog.page), totalPages);
    const start = (app.catalog.page - 1) * app.catalog.pageSize;
    const pageItems = filtered.slice(start, start + app.catalog.pageSize);
    $("catalogResultCount").textContent = t("catalog.resultCount", { shown: filtered.length, total: entries.length });

    if (filtered.length === 0) {
      $("catalogEmpty").hidden = false;
      $("catalogEmpty").innerHTML = emptyState("search", t("catalog.emptyTitle"), t("catalog.emptyText"),
        `<button type="button" class="btn btn-outline btn-sm" data-catalog-reset>${esc(t("catalog.resetFilters"))}</button>`);
    } else {
      $("catalogTableWrap").hidden = false;
      $("catalogBody").innerHTML = pageItems.map(catalogRowHtml).join("");
    }

    const selectableOnPage = pageItems.filter((entry) => isSelectable(entry.status));
    const selectedOnPage = selectableOnPage.filter((entry) => app.catalog.selected.has(entry.id)).length;
    const selectAll = $("selectPageCheckbox");
    selectAll.disabled = selectableOnPage.length === 0;
    selectAll.checked = selectableOnPage.length > 0 && selectedOnPage === selectableOnPage.length;
    selectAll.indeterminate = selectedOnPage > 0 && selectedOnPage < selectableOnPage.length;

    const selectedEntries = entries.filter((entry) => app.catalog.selected.has(entry.id));
    if (selectedEntries.length > 0) {
      const onlyUpdates = selectedEntries.every((entry) => entry.status === "updateAvailable");
      $("selectionBar").hidden = false;
      $("selectionSummary").textContent = t("catalog.selected", { count: selectedEntries.length });
      $("bulkInstallLabel").textContent = t(onlyUpdates ? "catalog.bulkUpdate" : "catalog.bulkInstall", { count: selectedEntries.length });
    }

    if (totalPages > 1) {
      const pagination = $("catalogPagination");
      pagination.hidden = false;
      pagination.innerHTML = `<span class="pagination-info">${esc(t("catalog.pagination", { page: app.catalog.page, pages: totalPages }))}</span>
        <div class="pagination-buttons">
          <button type="button" class="page-btn" data-page-nav="-1" aria-label="${esc(t("catalog.prev"))}"${app.catalog.page === 1 ? " disabled" : ""}>${icon("chevron-left")}</button>
          ${pageNumbers(app.catalog.page, totalPages).map((value) => value === "…"
            ? `<span class="page-btn" aria-hidden="true">…</span>`
            : `<button type="button" class="page-btn${value === app.catalog.page ? " is-current" : ""}" data-page-num="${value}" aria-current="${value === app.catalog.page ? "page" : "false"}">${value}</button>`).join("")}
          <button type="button" class="page-btn" data-page-nav="1" aria-label="${esc(t("catalog.next"))}"${app.catalog.page === totalPages ? " disabled" : ""}>${icon("chevron-right")}</button>
        </div>`;
    }
    updateBusyUi();
  }

  function catalogRowHtml(entry) {
    const selectable = isSelectable(entry.status);
    const selected = app.catalog.selected.has(entry.id);
    const action = primaryAction(entry.status);
    const installedNote = entry.installedVersion && entry.installedVersion !== entry.version
      ? `<span class="version-old">${esc(t("catalog.installedShort", { version: entry.installedVersion }))}</span>` : "";
    const actionButton = action
      ? `<button type="button" class="btn ${entry.status === "different" ? "btn-outline" : "btn-primary"} btn-sm" data-install-id="${entry.id}" data-force="false"${app.busy ? " disabled" : ""}>${icon(action.icon)}${esc(t(action.label))}</button>`
      : "";
    const uninstallButton = entry.managedByApp
      ? `<button type="button" class="btn btn-ghost btn-sm row-icon-btn" data-uninstall-id="${entry.id}" title="${esc(t("action.uninstall"))}" aria-label="${esc(t("action.uninstall"))}"${app.busy ? " disabled" : ""}>${icon("trash")}</button>`
      : "";
    const primaryCompendium = entry.installations?.[0]?.compendiumPath || "";
    const adoptButton = entry.status !== "notInstalled" && !entry.managedByApp
      ? `<button type="button" class="btn btn-outline btn-sm" data-adopt-id="${entry.id}" data-adopt-path="${esc(primaryCompendium)}"${app.busy ? " disabled" : ""}>${icon("check-circle")}${esc(t("action.adopt"))}</button>`
      : "";
    const managedPill = entry.status !== "notInstalled" && !entry.managedByApp
      ? `<span class="managed-pill">${esc(t("managed.external"))}</span>` : "";
    return `<tr data-row-id="${entry.id}"${selected ? ' class="is-selected"' : ""}>
      <td class="col-check"><input type="checkbox" class="row-check" data-check-id="${entry.id}" aria-label="${esc(t("catalog.selectRow", { name: entry.name }))}"${selected ? " checked" : ""}${selectable ? "" : " disabled"}></td>
      <td><div class="plugin-cell">${avatarHtml(entry)}
        <div class="plugin-cell-copy">
          <button type="button" class="plugin-name-btn" data-details-id="${entry.id}" title="${esc(entry.name)}">${esc(entry.name)}</button>
          <span class="plugin-byline">${esc(t("catalog.by", { author: entry.author || "—" }))}</span>
        </div></div></td>
      <td class="hide-md"><span class="category-tag" title="${esc(entry.category)}">${esc(entry.category || "—")}</span></td>
      <td class="version-cell"><strong>${esc(entry.version)}</strong>${installedNote}</td>
      <td>${statusPill(entry.status)}${managedPill}</td>
      <td class="col-size hide-lg">${esc(formatBytes(entry.sizeBytes))}</td>
      <td class="col-action"><div class="row-actions">${actionButton}
        ${adoptButton}
        ${uninstallButton}
        <button type="button" class="btn btn-ghost btn-sm row-icon-btn" data-details-id="${entry.id}" title="${esc(t("action.details"))}" aria-label="${esc(t("action.details"))}">${icon("info")}</button>
      </div></td>
    </tr>`;
  }

  function pageNumbers(current, total) {
    if (total <= 7) return Array.from({ length: total }, (_, index) => index + 1);
    const pages = [1];
    if (current > 4) pages.push("…");
    for (let page = Math.max(2, current - 1); page <= Math.min(total - 1, current + 1); page++) pages.push(page);
    if (current < total - 3) pages.push("…");
    pages.push(total);
    return pages;
  }

  function updateCatalogAndRender() {
    pruneSelection();
    renderCatalog();
  }

  function resetCatalogFilters() {
    app.catalog.search = "";
    app.catalog.status = "all";
    app.catalog.category = "all";
    app.catalog.sort = "name";
    app.catalog.page = 1;
    app.catalog.selected.clear();
    $("catalogSearch").value = "";
    renderCatalog();
  }

  function openCatalogFilter(filter) {
    app.catalog.search = "";
    app.catalog.status = filter;
    app.catalog.category = "all";
    app.catalog.page = 1;
    app.catalog.selected.clear();
    $("catalogSearch").value = "";
    navigate("catalog");
    renderCatalog();
  }

  /* ── Rendering: installed ──────────────────────────────────────── */
  function renderInstalled() {
    if (!app.data) return;
    const current = feed();
    const listMount = $("installedList");
    const extraMount = $("installedOnlySection");
    extraMount.hidden = true;
    extraMount.innerHTML = "";
    if (!current) {
      $("installedLede").textContent = "";
      $("installedToolbar").hidden = true;
      listMount.innerHTML = emptyState("globe", t("catalog.feedMissingTitle"), t("installed.feedNeeded"),
        `<button type="button" class="btn btn-primary btn-sm" data-overview-action="refresh"${app.busy ? " disabled" : ""}>${icon("refresh")}${esc(t("topbar.refresh"))}</button>`);
      return;
    }
    const installed = catalog().filter((entry) => entry.status !== "notInstalled");
    const updates = installed.filter((entry) => entry.status === "updateAvailable");
    $("installedLede").textContent = t("installed.lede", {
      installed: installed.length,
      upToDate: installed.filter((entry) => entry.status === "upToDate").length,
      updates: updates.length,
    });
    $("installedToolbar").hidden = false;
    $("installedCountAll").textContent = formatNumber(installed.length);
    $("installedCountUpdates").textContent = formatNumber(updates.length);
    document.querySelectorAll("[data-installed-filter]").forEach((button) => {
      const active = button.dataset.installedFilter === app.installedFilter;
      button.classList.toggle("is-active", active);
      button.setAttribute("aria-pressed", active ? "true" : "false");
    });
    const updateAll = $("updateAllInstalledButton");
    updateAll.hidden = updates.length === 0;
    updateAll.disabled = Boolean(app.busy);
    $("updateAllInstalledLabel").textContent = t("action.updateAllCount", { count: updates.length });
    if (installed.length === 0) {
      listMount.innerHTML = emptyState("layers", t("installed.emptyTitle"), t("installed.emptyText"),
        `<button type="button" class="btn btn-primary btn-sm" data-nav="catalog">${esc(t("installed.emptyAction"))}</button>`);
    } else if (app.installedFilter === "updates" && updates.length === 0) {
      listMount.innerHTML = emptyState("check-circle", t("installed.noUpdatesTitle"), t("installed.noUpdatesText"),
        `<button type="button" class="btn btn-outline btn-sm" data-installed-filter="all">${esc(t("installed.showAll"))}</button>`);
    } else {
      const priority = { updateAvailable: 0, different: 1, localNewer: 2, upToDate: 3 };
      const visible = app.installedFilter === "updates" ? updates : installed;
      const sorted = [...visible].sort((a, b) => (priority[a.status] - priority[b.status]) || a.name.localeCompare(b.name, localeTag()));
      listMount.innerHTML = sorted.map(installedRowHtml).join("");
    }

    const extras = app.data.installedOnly || [];
    if (extras.length > 0) {
      extraMount.hidden = false;
      extraMount.innerHTML = `<h2>${esc(t("installed.outsideTitle"))}</h2><p>${esc(t("installed.outsideText"))}</p>
        <div class="panel installed-panel">${extras.map(extraRowHtml).join("")}</div>`;
    }
  }

  function installedRowHtml(entry) {
    const action = primaryAction(entry.status);
    const mainAction = entry.status === "updateAvailable" && action
      ? `<button type="button" class="btn btn-primary btn-sm" data-install-id="${entry.id}" data-force="false"${app.busy ? " disabled" : ""}>${icon("download")}${esc(t("action.update"))}</button>` : "";
    const uninstallButton = entry.managedByApp
      ? `<button type="button" class="btn btn-ghost btn-sm backup-delete-btn" data-uninstall-id="${entry.id}"${app.busy ? " disabled" : ""}>${icon("trash")}${esc(t("action.uninstall"))}</button>`
      : "";
    const adoptButton = !entry.managedByApp
      ? `<button type="button" class="btn btn-outline btn-sm" data-adopt-id="${entry.id}" data-adopt-path="${esc(entry.installations?.[0]?.compendiumPath || "")}"${app.busy ? " disabled" : ""}>${icon("check-circle")}${esc(t("action.adopt"))}</button>`
      : "";
    const managedPill = `<span class="managed-pill${entry.managedByApp ? " is-managed" : ""}">${esc(t(entry.managedByApp ? "managed.byApp" : "managed.external"))}</span>`;
    const versionHtml = entry.status === "upToDate" || !entry.version || entry.installedVersion === entry.version
      ? `<span class="version-chip">${esc(entry.installedVersion || entry.version || "—")}</span>`
      : `<span class="version-chip">${esc(entry.installedVersion || "—")}</span><span class="arrow" aria-hidden="true">→</span><span class="version-chip is-target">${esc(entry.version)}</span>`;
    const count = entry.installations?.length || 1;
    const folder = entry.installations?.[0]?.folderPath || "";
    const more = count > 1 ? ` · ${t("installed.moreInstalls", { count: count - 1 })}` : "";
    return `<div class="installed-item">
      <div class="installed-main">${avatarHtml(entry)}
        <div class="installed-copy"><strong>${esc(entry.name)}</strong>
          <span>${esc(t("catalog.by", { author: entry.author || "—" }))}${entry.category ? " · " + esc(entry.category) : ""}</span>
          <span class="installed-paths">${esc(folder || ".")}${esc(more)}</span>
        </div>
      </div>
      <div class="version-pair" aria-label="${esc(t("catalog.colVersion"))}">${versionHtml}</div>
      <div class="installed-status">${statusPill(entry.status)}${managedPill}</div>
      <div class="installed-actions">${mainAction}
        ${adoptButton}
        <button type="button" class="btn btn-outline btn-sm" data-details-id="${entry.id}">${icon("info")}${esc(t("action.details"))}</button>
        ${uninstallButton}
      </div>
    </div>`;
  }

  function extraRowHtml(plugin) {
    const pseudo = { id: plugin.id || plugin.name, name: plugin.name };
    const folder = plugin.folderPath || ".";
    const managedPill = `<span class="managed-pill${plugin.managedByApp ? " is-managed" : ""}">${esc(t(plugin.managedByApp ? "managed.byApp" : "managed.external"))}</span>`;
    const adoptButton = !plugin.managedByApp && Number.isInteger(plugin.id)
      ? `<button type="button" class="btn btn-outline btn-sm" data-adopt-id="${plugin.id}" data-adopt-path="${esc(plugin.compendiumPath || "")}"${app.busy ? " disabled" : ""}>${icon("check-circle")}${esc(t("action.adopt"))}</button>`
      : "";
    const uninstallButton = plugin.managedByApp
      ? `<button type="button" class="btn btn-ghost btn-sm backup-delete-btn" data-uninstall-id="${plugin.id}"${app.busy ? " disabled" : ""}>${icon("trash")}${esc(t("action.uninstall"))}</button>`
      : "";
    return `<div class="installed-item">
      <div class="installed-main">${avatarHtml(pseudo)}
        <div class="installed-copy"><strong>${esc(plugin.name)}</strong>
          <span>${esc(t("catalog.by", { author: plugin.author || "—" }))}${plugin.id ? ` · #${plugin.id}` : ""}</span>
          <span class="installed-paths">${esc(folder)}</span>
        </div>
      </div>
      <div class="version-pair"><span class="version-chip">${esc(plugin.version || "—")}</span></div>
      <div class="installed-status"><span class="status-pill status-notInstalled">${esc(t("installed.outsideStatus"))}</span>${managedPill}</div>
      <div class="installed-actions">${adoptButton}${uninstallButton}</div>
    </div>`;
  }

  /* ── Backups (PluginData and saved UI layouts) ────────────────── */
  function renderBackups() {
    if (!app.data) return;
    const backups = app.data.backups;
    if (!backups) return;
    const warning = $("backupsGameWarning");
    warning.hidden = !app.data.gameRunning;
    warning.innerHTML = app.data.gameRunning
      ? `${icon("alert")}<div><strong>${esc(t("backups.gameRunningTitle"))}</strong><span>${esc(t("backups.gameRunningText"))}</span></div>`
      : "";

    const pluginData = backups.pluginData;
    const layouts = backups.layouts;
    const skins = backups.skins || { path: "", exists: false, fileCount: 0, totalBytes: 0 };
    const totalFiles = (pluginData.exists ? pluginData.fileCount : 0) + (layouts.exists ? layouts.fileCount : 0) + (skins.exists ? skins.fileCount : 0);
    const sourceCard = (iconName, title, description, info) => `<div class="panel backup-source-card">
      <span class="backup-source-icon">${icon(iconName)}</span>
      <div class="backup-source-copy">
        <h3>${esc(title)}</h3><p>${esc(description)}</p>
        <code>${esc(info.path)}</code>
        <div class="backup-source-stats${info.exists ? "" : " is-missing"}"><span class="source-dot"></span>
          <span>${esc(info.exists ? t("backups.sourceStats", { files: formatNumber(info.fileCount), size: formatBytes(info.totalBytes) }) : t("backups.sourceMissing"))}</span>
        </div>
      </div>
    </div>`;
    $("backupSources").innerHTML =
      sourceCard("database", t("backups.pluginDataTitle"), t("backups.pluginDataDesc"), pluginData) +
      sourceCard("layers", t("backups.layoutsTitle"), t("backups.layoutsDesc"), layouts) +
      sourceCard("box", t("backups.skinsTitle"), t("backups.skinsDesc"), skins);
    const createButton = $("createBackupButton");
    createButton.disabled = Boolean(app.busy) || totalFiles === 0;
    createButton.title = totalFiles === 0 ? t("backups.emptyText") : "";

    const archives = backups.archives || [];
    const mount = $("backupListPanel");
    if (archives.length === 0) {
      mount.innerHTML = emptyState("database", t("backups.emptyTitle"), t("backups.emptyText"));
      return;
    }
    mount.innerHTML = archives.map((archive) => {
      const tags = [];
      if (archive.includesPluginData) tags.push(`<span class="backup-tag is-plugin">${esc(t("backups.tagPluginData"))}</span>`);
      if (archive.includesLayouts) tags.push(`<span class="backup-tag is-layout">${esc(t("backups.tagLayouts"))}</span>`);
      if (archive.includesSkins) tags.push(`<span class="backup-tag is-layout">${esc(t("backups.tagSkins"))}</span>`);
      if (archive.isPreRestoreBackup) tags.push(`<span class="backup-tag is-safety">${esc(t("backups.tagSafety"))}</span>`);
      const restoredFrom = archive.isPreRestoreBackup && archive.restoredFrom
        ? `<div class="backup-restored-from">${esc(t("backups.restoredFrom", { name: archive.restoredFrom }))}</div>` : "";
      return `<div class="backup-row${archive.isPreRestoreBackup ? " is-safety" : ""}">
        <span class="backup-file-icon">${icon("database")}</span>
        <div class="backup-main">
          <strong>${esc(formatDate(archive.createdAtUtc, true))}</strong>
          <span class="backup-file-name">${esc(archive.fileName)}</span>
          ${restoredFrom}
          <div class="backup-meta">
            <span class="backup-tags">${tags.join("")}</span>
            <span>${esc(t("backups.archiveMeta", { files: formatNumber(archive.fileCount), size: formatBytes(archive.sizeBytes) }))}</span>
          </div>
        </div>
        <div class="backup-actions">
          <button type="button" class="btn btn-outline btn-sm" data-backup-restore="${esc(archive.fileName)}"${app.busy ? " disabled" : ""}>${icon("refresh")}${esc(t("backups.restore"))}</button>
          <button type="button" class="btn btn-ghost btn-sm backup-delete-btn" data-backup-delete="${esc(archive.fileName)}" title="${esc(t("backups.delete"))}" aria-label="${esc(t("backups.delete"))}"${app.busy ? " disabled" : ""}>${icon("trash")}${esc(t("backups.delete"))}</button>
        </div>
      </div>`;
    }).join("");
  }

  async function createProfileBackup() {
    if (app.busy || !app.data?.backups) return;
    app.busy = "backup";
    renderBackups();
    updateBusyUi();
    try {
      const result = await invoke("backups.create");
      app.data = result.state;
      app.busy = null;
      pruneSelection();
      if (!app.settingsDirty) syncSettingsForm(true);
      renderAll();
      showToast(t("toast.backupCreated", { name: result.archive.fileName }), "success", 6500);
    } catch (error) {
      showToast(translateError(error), "error", 7000);
    } finally {
      if (app.busy === "backup") app.busy = null;
      updateBusyUi();
      if (app.data) renderBackups();
    }
  }

  async function restoreProfileBackup(fileName) {
    if (app.busy || !fileName) return;
    const archive = (app.data?.backups?.archives || []).find((item) => item.fileName === fileName);
    if (!archive) return;
    const confirmed = await confirmAction(
      t("confirm.restoreTitle"),
      t("confirm.restoreMessage", { name: fileName }),
      t("confirm.restoreOk"),
      true
    );
    if (!confirmed) return;
    app.busy = "restore";
    renderBackups();
    updateBusyUi();
    try {
      const result = await invoke("backups.restore", { fileName });
      app.data = result.state;
      app.busy = null;
      pruneSelection();
      if (!app.settingsDirty) syncSettingsForm(true);
      renderAll();
      showToast(t("toast.backupRestored", {
        files: result.result.filesRestored,
        safety: result.result.safetyBackupFileName || "—",
      }), "success", 8500);
    } catch (error) {
      showToast(translateError(error), "error", 7500);
    } finally {
      if (app.busy === "restore") app.busy = null;
      updateBusyUi();
      if (app.data) renderBackups();
    }
  }

  async function deleteProfileBackup(fileName) {
    if (app.busy || !fileName) return;
    const confirmed = await confirmAction(
      t("confirm.deleteBackupTitle"),
      t("confirm.deleteBackupMessage", { name: fileName }),
      t("confirm.deleteBackupOk"),
      true
    );
    if (!confirmed) return;
    app.busy = "backup";
    renderBackups();
    updateBusyUi();
    try {
      const result = await invoke("backups.delete", { fileName });
      app.data = result.state;
      app.busy = null;
      if (!app.settingsDirty) syncSettingsForm(true);
      renderAll();
      showToast(t("toast.backupDeleted", { name: result.deletedFileName }), "success", 6000);
    } catch (error) {
      showToast(translateError(error), "error", 7000);
    } finally {
      if (app.busy === "backup") app.busy = null;
      updateBusyUi();
      if (app.data) renderBackups();
    }
  }

  async function uninstallPlugin(id) {
    if (app.busy || !id) return;
    const entry = entryById(id);
    if (!entry || !entry.managedByApp) {
      showToast(t("error.uninstall.not_managed"), "error");
      return;
    }
    const confirmed = await confirmAction(
      t("confirm.uninstallTitle"),
      t("confirm.uninstallMessage", { name: entry.name }),
      t("confirm.uninstallOk"),
      true
    );
    if (!confirmed) return;
    app.busy = "uninstall";
    updateBusyUi();
    if ($("detailDialog").open) renderDetail();
    try {
      const result = await invoke("operations.uninstall", { id });
      app.data = result.state;
      closeDetail();
      app.busy = null;
      pruneSelection();
      if (!app.settingsDirty) syncSettingsForm(true);
      renderAll();
      showToast(t("toast.uninstalled", { name: result.result.name, files: result.result.filesRemoved }), "success", 7500);
    } catch (error) {
      showToast(translateError(error), "error", 7500);
    } finally {
      if (app.busy === "uninstall") app.busy = null;
      updateBusyUi();
      if ($("detailDialog").open) renderDetail();
    }
  }

  async function adoptPlugin(id, compendiumPath) {
    if (app.busy) return;
    const entry = entryById(id);
    const extra = (app.data?.installedOnly || []).find((item) => item.id === id && (!compendiumPath || item.compendiumPath === compendiumPath));
    const name = entry?.name || extra?.name || t("progress.unknownItem", { id });
    const confirmed = await confirmAction(
      t("confirm.adoptTitle"),
      t("confirm.adoptMessage", { name }),
      t("action.adopt"),
      false
    );
    if (!confirmed) return;
    app.busy = "adopt";
    updateBusyUi();
    try {
      const result = await invoke("operations.adopt", { id, compendiumPath });
      app.data = result.state;
      app.busy = null;
      if (!app.settingsDirty) syncSettingsForm(true);
      renderAll();
      showToast(t("toast.adopted", { name: result.name, files: formatNumber(result.fileCount) }), "success", 7500);
    } catch (error) {
      showToast(translateError(error), "error", 7500);
    } finally {
      if (app.busy === "adopt") app.busy = null;
      updateBusyUi();
      if ($("detailDialog").open) renderDetail();
    }
  }

  /* ── Rendering: settings ───────────────────────────────────────── */
  function syncSettingsForm(force = false) {
    if (!app.data) return;
    if (app.settingsDirty && !force) return;
    if (force) app.settingsDirty = false;
    $("pluginDirectory").value = app.data.settings.pluginDirectory;
    $("feedUrl").value = app.data.settings.feedUrl;
    $("languageSelect").value = app.data.settings.language;
    $("themeSelect").value = app.data.settings.theme;
    $("autoRefreshFeed").checked = app.data.settings.autoRefreshFeed !== false;
    $("launcherMode").value = app.data.settings.launcherMode || "";
    $("launcherPath").value = app.data.settings.launcherPath || "";
    $("launcherSteamAppId").value = app.data.settings.launcherSteamAppId || "";
    $("launcherArguments").value = app.data.settings.launcherArguments || "";
    syncLauncherFields();
    renderDetectedChips();
    updateDirectoryMessage();
  }

  function syncLauncherFields() {
    const mode = $("launcherMode").value;
    $("launcherPathRow").hidden = !["official", "onelauncher", "custom"].includes(mode);
    $("launcherSteamRow").hidden = mode !== "steam";
    $("launcherArgsRow").hidden = mode !== "custom";
    renderLauncherChips();
  }

  function renderLauncherChips() {
    const mount = $("launcherDetectedChips");
    if (!mount) return;
    const mode = $("launcherMode").value;
    const all = app.data?.launchers || [];
    const candidates = !mode ? all : all.filter((candidate) => candidate.kind === mode);
    if (candidates.length === 0) {
      mount.innerHTML = `<span class="detected-none">${esc(t("launcher.noneDetected"))}</span>`;
      return;
    }
    const kindLabel = (kind) => kind === "steam" ? "Steam" : kind === "official" ? t("launcher.modeOfficial") : kind === "onelauncher" ? "OneLauncher" : t("launcher.modeCustom");
    mount.innerHTML = candidates.map((candidate) =>
      `<button type="button" class="detected-chip" data-launcher-kind="${esc(candidate.kind)}" data-launcher-target="${esc(candidate.target)}" data-launcher-exe="${esc(candidate.executablePath || "")}" data-launcher-name="${esc(candidate.displayName)}" title="${esc(candidate.target)}">${esc(candidate.displayName)} · ${esc(kindLabel(candidate.kind))}</button>`
    ).join("");
  }

  async function browseLauncher() {
    try {
      const result = await invoke("launcher.browse", { current: $("launcherPath").value.trim() });
      if (result && result.path) {
        $("launcherPath").value = result.path;
        await queueLauncherSave();
      }
    } catch (error) { showToast(translateError(error), "error"); }
  }

  function launcherPayload() {
    return {
      ...app.data.settings,
      launcherMode: $("launcherMode").value,
      launcherPath: $("launcherPath").value.trim(),
      launcherArguments: $("launcherArguments").value.trim(),
      launcherSteamAppId: $("launcherSteamAppId").value.trim(),
    };
  }

  function queueLauncherSave() {
    const run = async () => {
      if (!app.data) return;
      try {
        const result = await invoke("settings.save", launcherPayload());
        app.data = result.state;
      } catch (error) { showToast(translateError(error), "error", 7000); }
    };
    launcherSaveQueue = launcherSaveQueue.then(run, run);
    return launcherSaveQueue;
  }

  function handleLauncherModeChange() {
    const mode = $("launcherMode").value;
    const candidates = app.data?.launchers || [];
    if (mode === "official" || mode === "onelauncher") {
      const candidate = candidates.find((item) => item.kind === mode);
      $("launcherPath").value = candidate?.executablePath || "";
    } else if (mode === "steam") {
      const candidate = candidates.find((item) => item.kind === "steam");
      $("launcherSteamAppId").value = candidate?.target || "";
    } else if (mode === "custom") {
      $("launcherPath").value = "";
      $("launcherArguments").value = "";
    } else if (!mode) {
      syncLauncherFields();
      return;
    }
    syncLauncherFields();
    void queueLauncherSave();
  }

  function openLauncherChoice() {
    const mount = $("launcherChoiceList");
    const candidates = app.data?.launchers || [];
    const kindLabel = (kind) => kind === "steam" ? "Steam" : kind === "official" ? t("launcher.modeOfficial") : kind === "onelauncher" ? "OneLauncher" : "";
    mount.innerHTML = candidates.length === 0
      ? `<span class="detected-none">${esc(t("launcher.noneDetected"))}</span>`
      : candidates.map((candidate) => `<button type="button" class="launcher-choice-item" data-choice-kind="${esc(candidate.kind)}" data-choice-target="${esc(candidate.target)}" data-choice-exe="${esc(candidate.executablePath || "")}"><div><strong>${esc(candidate.displayName)}</strong><span>${esc(kindLabel(candidate.kind))}${candidate.target && candidate.kind === "steam" ? " · " + esc(candidate.target) : ""}</span></div>${icon("play")}</button>`).join("");
    const dialog = $("launcherChoiceDialog");
    if (!dialog.open) dialog.showModal();
  }

  async function chooseLauncher(kind, target, executablePath) {
    if (kind === "steam") {
      $("launcherMode").value = "steam";
      $("launcherSteamAppId").value = target || "";
    } else if (kind === "official" || kind === "onelauncher") {
      $("launcherMode").value = kind;
      $("launcherPath").value = executablePath || target || "";
    } else if (kind === "custom") {
      $("launcherMode").value = "custom";
      $("launcherPath").value = executablePath || "";
      $("launcherArguments").value = "";
    }
    syncLauncherFields();
    await queueLauncherSave();
    if ($("launcherChoiceDialog").open) $("launcherChoiceDialog").close();
  }

  async function browseFirstLauncher() {
    try {
      const result = await invoke("launcher.browse", { current: "" });
      if (result && result.path) await chooseLauncher("custom", "", result.path);
    } catch (error) { showToast(translateError(error), "error"); }
  }

  async function launchGame() {
    if (app.busy) return;
    await launcherSaveQueue;
    if (app.busy) return;
    if (!app.data?.settings?.launcherMode) { openLauncherChoice(); return; }
    app.busy = "launch";
    updateBusyUi();
    try {
      const result = await invoke("launcher.launch");
      showToast(t("toast.launcherStarted", { name: result.displayName || "launcher" }), "success");
    } catch (error) {
      showToast(translateError(error), "error", 7000);
    } finally {
      if (app.busy === "launch") app.busy = null;
      updateBusyUi();
    }
  }

  function renderSettings() {
    if (!app.data) return;
    if (!app.settingsDirty) syncSettingsForm(false);
    else updateDirectoryMessage();
    $("dataDirectoryText").textContent = app.data.app.dataDirectory;
    $("backupsDirectoryText").textContent = app.data.app.backupsDirectory;
    $("privacyText").textContent = t("settings.privacy.text");
  }

  function renderDetectedChips() {
    const mount = $("detectedChips");
    const current = app.data?.settings?.pluginDirectory || "";
    const others = (app.data?.detectedDirectories || []).filter((path) => path.toLowerCase() !== current.toLowerCase());
    if (others.length === 0) {
      mount.innerHTML = `<span class="detected-none">${esc(t("settings.directory.noDetected"))}</span>`;
      return;
    }
    mount.innerHTML = others.map((path) =>
      `<button type="button" class="detected-chip" data-detected-path="${esc(path)}" title="${esc(path)}">${esc(shortPath(path))}</button>`
    ).join("");
  }

  function markSettingsDirty() {
    app.settingsDirty = true;
    $("settingsDirtyNote").hidden = false;
    updateDirectoryMessage();
  }

  function updateDirectoryMessage() {
    const mount = $("directoryMessage");
    mount.classList.remove("is-good", "is-bad");
    $("settingsDirtyNote").hidden = !app.settingsDirty;
    if (app.settingsDirty) {
      mount.textContent = t("settings.directory.unsaved");
      return;
    }
    if (app.data?.directory?.exists) {
      mount.classList.add("is-good");
      mount.innerHTML = `${icon("check-circle")}<span>${esc(t("settings.directory.exists"))}</span>`;
    } else {
      mount.classList.add("is-bad");
      mount.innerHTML = `${icon("alert")}<span>${esc(t("settings.directory.missing"))}</span><button type="button" class="btn btn-outline btn-sm" data-create-directory>${esc(t("settings.directory.create"))}</button>`;
    }
  }

  function resetFeedField() {
    $("feedUrl").value = DEFAULT_FEED;
    markSettingsDirty();
    $("feedUrl").focus();
  }

  /* ── Application updates (GitHub releases) ─────────────────────── */
  function updateErrorMessage(update) {
    return translateError({
      code: (update && update.errorCode) || "update.network",
      message: (update && update.errorMessage) || "",
    });
  }

  function renderUpdateUi() {
    if (!app.data) return;
    const update = app.data.update || null;
    const available = Boolean(update && update.status === "available");
    const badge = $("updateButton");
    const badgeLabel = $("updateButtonLabel");
    badge.hidden = !available;
    badge.disabled = Boolean(app.busy);
    if (available) {
      badgeLabel.textContent = t("updates.badge", { version: update.latestVersion });
      badge.title = t("settings.updates.available", { version: update.latestVersion });
    }
    $("currentVersionText").textContent = t("settings.updates.current", { version: app.data.app.version });
    const status = $("updateStatusText");
    status.classList.remove("is-available", "is-error");
    if (!update) {
      status.textContent = t("settings.updates.checking");
    } else if (update.status === "available") {
      status.classList.add("is-available");
      status.textContent = t("settings.updates.available", { version: update.latestVersion });
    } else if (update.status === "upToDate") {
      status.textContent = t("settings.updates.upToDate");
    } else if (update.status === "noReleases") {
      status.textContent = t("settings.updates.noReleases");
    } else {
      status.classList.add("is-error");
      status.textContent = t("settings.updates.error", { message: updateErrorMessage(update) });
    }
    const checkButton = $("checkUpdatesButton");
    checkButton.disabled = Boolean(app.busy) || updateChecking;
    checkButton.querySelector(".icon")?.classList.toggle("is-spinning", updateChecking);
    $("checkUpdatesLabel").textContent = updateChecking ? t("settings.updates.checking") : t("settings.updates.check");
    const download = $("downloadUpdateButton");
    download.hidden = !available;
    download.disabled = Boolean(app.busy);
  }

  async function checkForUpdates({ force = false, silent = false } = {}) {
    if (updateChecking || app.busy || !app.data) return;
    updateChecking = true;
    renderUpdateUi();
    updateBusyUi();
    try {
      const result = await invoke("updates.check", { force });
      app.data.update = result.update;
      renderUpdateUi();
      if (!silent) {
        const update = result.update;
        if (update.status === "available") showToast(t("updates.toastAvailable", { version: update.latestVersion }), "success");
        else if (update.status === "upToDate") showToast(t("updates.toastUpToDate"), "success");
        else if (update.status === "noReleases") showToast(t("updates.toastNoReleases"), "info");
        else showToast(t("settings.updates.error", { message: updateErrorMessage(update) }), "error", 7000);
      }
    } catch (error) {
      if (!silent) showToast(translateError(error), "error", 7000);
    } finally {
      updateChecking = false;
      renderUpdateUi();
      updateBusyUi();
    }
  }

  async function openUpdateDownload() {
    const update = app.data?.update;
    const url = update && (update.downloadUrl || update.releaseUrl);
    if (!url) return;
    try { await invoke("app.openExternal", { url }); }
    catch (error) { showToast(translateError(error), "error"); }
  }

  async function browseDirectory() {
    try {
      const current = $("pluginDirectory").value.trim();
      const result = await invoke("directory.choose", { current });
      if (result && result.path) {
        $("pluginDirectory").value = result.path;
        markSettingsDirty();
      }
    } catch (error) {
      showToast(translateError(error), "error");
    }
  }

  async function saveSettings(andRefresh) {
    if (app.busy) return;
    const payload = {
      pluginDirectory: $("pluginDirectory").value.trim(),
      feedUrl: $("feedUrl").value.trim(),
      language: $("languageSelect").value,
      theme: $("themeSelect").value,
      autoRefreshFeed: $("autoRefreshFeed").checked,
      launcherMode: $("launcherMode").value,
      launcherPath: $("launcherPath").value.trim(),
      launcherArguments: $("launcherArguments").value.trim(),
      launcherSteamAppId: $("launcherSteamAppId").value.trim(),
    };
    app.busy = "settings";
    updateBusyUi();
    try {
      const result = await invoke("settings.save", payload);
      app.data = result.state;
      app.settingsDirty = false;
      applyLanguage(app.data.settings.language);
      applyTheme();
      syncSettingsForm(true);
      app.catalog.page = 1;
      pruneSelection();
      renderAll();
      showToast(t("toast.settingsSaved"), "success");
      if (andRefresh) {
        app.busy = null;
        updateBusyUi();
        await refreshFeed();
      }
    } catch (error) {
      showToast(translateError(error), "error");
    } finally {
      if (app.busy === "settings") app.busy = null;
      updateBusyUi();
    }
  }

  /* ── Rendering: detail dialog ──────────────────────────────────── */
  function openDetail(id) {
    const entry = entryById(id);
    if (!entry) return;
    app.detailId = id;
    renderDetail();
    const dialog = $("detailDialog");
    if (!dialog.open) dialog.showModal();
  }

  function closeDetail() {
    const dialog = $("detailDialog");
    if (dialog.open) dialog.close();
    app.detailId = null;
  }

  function renderDetail() {
    const entry = entryById(app.detailId);
    if (!entry) { closeDetail(); return; }
    const installed = entry.installations || [];
    const noteKey = entry.status === "localNewer" ? "detail.localNewerNote"
      : entry.status === "different" ? "detail.differentNote"
        : entry.status === "upToDate" ? "detail.upToDateNote" : null;
    const noteHtml = noteKey ? `<div class="detail-note${entry.status === "upToDate" ? " is-neutral" : ""}">${icon("info")}<span>${esc(t(noteKey))}</span></div>` : "";
    const installedHtml = installed.length > 0 ? `<div class="detail-installed"><h3>${esc(t("detail.installations"))}</h3>
      ${installed.map((item) => `<div class="detail-path-row"><span>${esc(item.folderPath || ".")}</span><span>${esc(item.version || "—")}${item.managedByApp ? " · " + esc(t("installed.sourceManifest")) : " · " + esc(t("installed.sourceCompendium"))}</span></div>`).join("")}
    </div>` : "";
    let primary = "";
    if (entry.status === "notInstalled") {
      primary = `<button type="button" class="btn btn-primary" data-install-id="${entry.id}" data-force="false"${app.busy ? " disabled" : ""}>${icon("download")}${esc(t("action.install"))}</button>`;
    } else if (entry.status === "updateAvailable") {
      primary = `<button type="button" class="btn btn-primary" data-install-id="${entry.id}" data-force="false"${app.busy ? " disabled" : ""}>${icon("download")}${esc(t("action.update"))}</button>`;
    } else if (entry.status === "different") {
      primary = `<button type="button" class="btn btn-primary" data-install-id="${entry.id}" data-force="false"${app.busy ? " disabled" : ""}>${icon("download")}${esc(t("detail.installFeedVersion"))}</button>`;
    } else if (entry.status === "upToDate") {
      primary = `<button type="button" class="btn btn-primary" data-install-id="${entry.id}" data-force="true"${app.busy ? " disabled" : ""}>${icon("refresh")}${esc(t("action.reinstall"))}</button>`;
    } else if (entry.status === "localNewer") {
      primary = `<button type="button" class="btn btn-primary" data-install-id="${entry.id}" data-force="true"${app.busy ? " disabled" : ""}>${icon("download")}${esc(t("detail.installFeedVersion"))}</button>`;
    }
    const updated = entry.updatedAt ? formatDate(entry.updatedAt) : t("detail.unknownDate");
    $("detailBody").innerHTML = `<div class="detail-inner">
      <button type="button" class="icon-btn detail-close" data-detail-action="close" aria-label="${esc(t("detail.closeAria"))}">${icon("x")}</button>
      <div class="detail-head">${avatarHtml(entry)}
        <div class="detail-title-wrap"><h2 id="detailTitle">${esc(entry.name)}</h2>
          <p class="detail-byline">${esc(t("catalog.by", { author: entry.author || "—" }))}</p>
        </div>
      </div>
      <div class="detail-tags">${statusPill(entry.status)}${entry.category ? `<span class="detail-tag">${icon("box")}${esc(entry.category)}</span>` : ""}<span class="detail-tag">ID ${entry.id}</span></div>
      <p class="detail-description">${esc(entry.description || t("detail.noDescription"))}</p>
      <div class="detail-meta">
        <div class="meta-cell"><span>${esc(t("detail.metaVersion"))}</span><strong>${esc(entry.version || "—")}</strong></div>
        <div class="meta-cell"><span>${esc(t("detail.metaInstalled"))}</span><strong>${esc(entry.installedVersion || "—")}</strong></div>
        <div class="meta-cell"><span>${esc(t("detail.metaSize"))}</span><strong>${esc(formatBytes(entry.sizeBytes))}</strong></div>
        <div class="meta-cell"><span>${esc(t("detail.metaDownloads"))}</span><strong>${esc(formatNumber(entry.downloads))}</strong></div>
        <div class="meta-cell"><span>${esc(t("detail.metaUpdated"))}</span><strong>${esc(updated)}</strong></div>
        <div class="meta-cell"><span>${esc(t("detail.metaCategory"))}</span><strong>${esc(entry.category || "—")}</strong></div>
      </div>
      ${installedHtml}
      ${noteHtml}
      <div class="detail-actions">${primary}
        <button type="button" class="btn btn-outline" data-detail-action="external">${icon("external")}${esc(t("detail.external"))}</button>
        <span class="spacer"></span>
        ${entry.managedByApp ? `<button type="button" class="btn btn-danger" data-detail-action="uninstall"${app.busy ? " disabled" : ""}>${icon("x")}${esc(t("action.uninstall"))}</button>` : ""}
      </div>
      ${installed.length > 0 && !entry.managedByApp ? `<p class="detail-managed-note">${esc(t("detail.unmanagedNote"))}</p>` : ""}
    </div>`;
  }

  /* ── Toasts ────────────────────────────────────────────────────── */
  function showToast(message, kind = "info", duration = 5200) {
    const stack = $("toastStack");
    const toast = document.createElement("div");
    toast.className = `toast is-${kind}`;
    const iconName = kind === "success" ? "check-circle" : kind === "error" ? "alert" : kind === "warning" ? "alert" : "info";
    toast.innerHTML = `${icon(iconName)}<div>${esc(message)}</div>`;
    toast.addEventListener("click", () => toast.remove());
    stack.appendChild(toast);
    while (stack.children.length > 4) stack.firstElementChild.remove();
    window.setTimeout(() => { if (toast.isConnected) toast.remove(); }, duration);
  }

  function updateBusyUi() {
    const busy = app.busy !== null;
    const refreshing = app.busy === "refresh";
    const refreshButton = $("refreshButton");
    refreshButton.disabled = busy;
    $("refreshButtonLabel").textContent = refreshing ? t("topbar.refreshing") : t("topbar.refresh");
    const refreshIcon = refreshButton.querySelector(".refresh-icon");
    if (refreshIcon) refreshIcon.classList.toggle("is-spinning", refreshing);
    $("themeToggle").disabled = busy;
    $("launchButton").disabled = busy;
    $("browseLauncher").disabled = busy;
    $("updateAllInstalledButton").disabled = busy;
    $("updateButton").disabled = busy;
    $("checkUpdatesButton").disabled = busy || updateChecking;
    $("downloadUpdateButton").disabled = busy;
    $("saveSettingsButton").disabled = busy;
    $("saveAndRefreshButton").disabled = busy;
    $("bulkInstallButton").disabled = busy || app.catalog.selected.size === 0;
    document.querySelectorAll("[data-install-id]").forEach((button) => { button.disabled = busy; });
    document.querySelectorAll("[data-uninstall-id]").forEach((button) => { button.disabled = busy; });
    document.querySelectorAll("[data-adopt-id]").forEach((button) => { button.disabled = busy; });
    document.querySelectorAll("[data-overview-action='refresh'], [data-overview-action='updateAll']").forEach((button) => { button.disabled = busy; });
  }

  /* ── Feed refresh and installation ─────────────────────────────── */
  async function refreshFeed({ silent = false } = {}) {
    if (app.busy) return;
    app.busy = "refresh";
    updateBusyUi();
    closeDetail();
    let updatesToInstall = [];
    try {
      const data = await invoke("feed.refresh");
      app.data = data;
      app.catalog.page = 1;
      pruneSelection();
      if (!app.settingsDirty) syncSettingsForm(true);
      renderAll();
      if (!silent) showToast(t("toast.feedUpdated", { count: data.feed?.itemCount ?? data.catalog.length }), "success");
      if (!silent) {
        const updateIds = catalog().filter((entry) => entry.status === "updateAvailable").map((entry) => entry.id);
        if (updateIds.length > 0) {
          const confirmed = await confirmAction(
            t("confirm.updatesAvailableTitle"),
            t("confirm.updatesAvailableMessage", { count: updateIds.length }),
            t("action.updateAllCount", { count: updateIds.length }),
            false
          );
          if (confirmed) updatesToInstall = updateIds;
        }
      }
    } catch (error) {
      if (error.code === "feed.cancelled") showToast(t("toast.feedCancelled"), "info");
      else showToast(translateError(error), "error", 7000);
    } finally {
      app.busy = null;
      updateBusyUi();
      if (app.data) renderAll();
    }
    if (updatesToInstall.length > 0) await runInstall(updatesToInstall, { force: false });
  }

  async function maybeAutoRefreshFeed() {
    if (!app.data?.settings?.autoRefreshFeed || app.busy) return;
    const current = app.data.feed;
    const sixHours = 6 * 60 * 60 * 1000;
    const fetchedAt = current?.fetchedAt ? new Date(current.fetchedAt).getTime() : 0;
    if (!current || !Number.isFinite(fetchedAt) || Date.now() - fetchedAt >= sixHours) {
      await refreshFeed({ silent: true });
    }
  }

  async function runInstall(ids, { force = false } = {}) {
    const unique = Array.from(new Set(ids.filter((id) => Number.isInteger(id))));
    if (unique.length === 0 || app.busy) return;
    if (!app.data?.feed) {
      showToast(t("error.catalog.not_loaded"), "error");
      return;
    }
    closeDetail();
    const entries = unique.map((id) => ({ id, name: entryById(id)?.name || t("progress.unknownItem", { id }) }));
    app.busy = "install";
    app.progress = {
      running: true, failed: false, total: entries.length, index: 0, percent: 0, entries: [], results: [],
      currentName: entries[0].name, currentStage: "starting", currentFraction: 0, errorText: "",
    };
    const dialog = $("progressDialog");
    if (dialog.open) dialog.close();
    dialog.showModal();
    renderProgress();
    updateBusyUi();
    try {
      const result = await invoke("operations.install", { ids: unique, force });
      app.data = result.state;
      pruneSelection();
      if (!app.settingsDirty) syncSettingsForm(true);
      finishProgress(result.summary);
      renderAll();
    } catch (error) {
      finishProgressWithError(error);
      showToast(translateError(error), "error", 7000);
    } finally {
      app.busy = null;
      updateBusyUi();
      if (app.data) renderAll();
    }
  }

  function stageMessage(progress) {
    const name = progress.name || "";
    switch (progress.stage) {
      case "starting": return t("progress.preparingItem", { name });
      case "downloading": return t("progress.downloading", { name });
      case "verifying": return t("progress.verifying", { name });
      case "installing": return t("progress.installing", { name });
      case "dependency": return t("progress.preparingItem", { name });
      default: return t("progress.starting");
    }
  }

  function onInstallProgress(progress) {
    if (!app.progress || !app.progress.running) return;
    app.progress.total = Math.max(app.progress.total, Number(progress.itemCount) || 0);
    app.progress.index = progress.itemIndex;
    app.progress.currentName = progress.name;
    app.progress.currentStage = progress.stage;
    app.progress.currentFraction = Math.max(0, Math.min(1, Number(progress.fraction) || 0));
    const completed = progress.itemIndex - 1 + (["completed", "failed", "skipped"].includes(progress.stage) ? 1 : app.progress.currentFraction);
    app.progress.percent = Math.max(0, Math.min(0.99, completed / Math.max(1, app.progress.total)));
    if (["completed", "failed", "skipped"].includes(progress.stage)) {
      const item = {
        pluginId: progress.pluginId, name: progress.name, messageCode: progress.code || (progress.stage === "completed" ? "install.installed" : progress.stage === "skipped" ? "install.already_up_to_date" : "install.unexpected"),
        isDependency: Boolean(progress.isDependency),
      };
      const existingIndex = app.progress.entries.findIndex((entry) => entry.pluginId === item.pluginId && (entry.isDependency === item.isDependency) && entry.name === item.name);
      if (existingIndex >= 0) app.progress.entries[existingIndex] = item; else app.progress.entries.push(item);
    }
    renderProgress();
  }

  function finishProgress(summary) {
    if (!app.progress) return;
    app.progress.running = false;
    app.progress.failed = false;
    app.progress.percent = 1;
    app.progress.results = summary?.results || [];
    app.progress.entries = app.progress.results.slice();
    app.progress.summary = summary;
    renderProgress();
    const log = $("progressLog");
    if (log) log.scrollTop = log.scrollHeight;
  }

  function finishProgressWithError(error) {
    if (!app.progress) return;
    app.progress.running = false;
    app.progress.failed = true;
    app.progress.errorText = translateError(error);
    app.progress.failedMessage = error.message || "";
    if (error.code === "operation.cancelled") app.progress.errorText = t("error.operation.cancelled");
    renderProgress();
  }

  function progressRowHtml(result) {
    const text = resultText(result);
    const code = String(result.messageCode || "");
    let kind = "is-success";
    let iconName = "check-circle";
    if (["install.installed", "install.updated"].includes(code)) {
      kind = "is-success"; iconName = "check-circle";
    } else if (code === "install.already_up_to_date" || code === "install.local_version_newer") {
      kind = "is-muted"; iconName = "info";
    } else if (code === "dependency.missing_from_feed" || code === "download.pending_validation") {
      kind = "is-warn"; iconName = "alert";
    } else {
      kind = "is-error"; iconName = "alert";
    }
    const depTag = result.isDependency && ["install.installed", "install.updated"].includes(code)
      ? ` <span>(${esc(t("result.dependency.queued"))})</span>` : "";
    const detail = (code && !code.startsWith("install.") && result.detail) ? ` — ${esc(result.detail)}` : "";
    return `<div class="progress-row ${kind}">${icon(iconName)}<div><strong>${esc(result.name || t("progress.unknownItem", { id: result.pluginId }))}</strong> — ${esc(text)}${depTag}${detail}</div></div>`;
  }

  function renderProgress() {
    const progress = app.progress;
    if (!progress) return;
    const dialog = $("progressDialog");
    const symbol = $("progressSymbol");
    const log = $("progressLog");
    $("progressClose").hidden = progress.running;
    $("progressBar").style.width = `${Math.round((progress.running ? progress.percent : 1) * 100)}%`;
    if (progress.running) {
      symbol.className = "progress-symbol is-spinning";
      symbol.innerHTML = icon("refresh");
      $("progressTitle").textContent = t("progress.title");
      $("progressSubtitle").textContent = progress.index > 0
        ? t("progress.itemSubtitle", { index: progress.index, total: progress.total, name: progress.currentName })
        : t("progress.starting");
      $("progressCurrent").textContent = stageMessage({ stage: progress.currentStage, name: progress.currentName });
      $("progressSubtitle").style.color = "";
      log.innerHTML = progress.entries.map(progressRowHtml).join("");
      log.scrollTop = log.scrollHeight;
      return;
    }
    if (progress.failed) {
      symbol.className = "progress-symbol is-error";
      symbol.innerHTML = icon("alert");
      $("progressTitle").textContent = t("progress.titleFailed");
      $("progressSubtitle").textContent = progress.errorText || t("toast.operationFailed");
      $("progressSubtitle").style.color = "var(--red)";
      $("progressCurrent").textContent = "";
      log.innerHTML = progress.entries.map(progressRowHtml).join("");
      return;
    }
    const summary = progress.summary;
    const failedCount = summary?.failedCount || 0;
    const skippedCount = summary?.skippedCount || 0;
    const pendingCount = summary?.pendingCount || 0;
    const anyProblem = failedCount > 0 || pendingCount > 0 || summary?.results?.some((r) => r.messageCode === "dependency.missing_from_feed");
    symbol.className = `progress-symbol ${anyProblem ? "is-warn" : "is-success"}`;
    symbol.innerHTML = icon(anyProblem ? "alert" : "check-circle");
    $("progressTitle").textContent = t("progress.titleDone");
    $("progressSubtitle").style.color = "";
    if (summary && summary.results?.length) {
      $("progressSubtitle").textContent = t("progress.doneSubtitle", {
        installed: summary.installedCount, updated: summary.updatedCount, skipped: skippedCount, failed: failedCount, pending: pendingCount,
      });
    } else {
      $("progressSubtitle").textContent = t("progress.noResults");
    }
    $("progressCurrent").textContent = "";
    log.innerHTML = progress.entries.map(progressRowHtml).join("");
    log.scrollTop = log.scrollHeight;
    dialog.dataset.state = anyProblem ? "warn" : "done";
  }

  function closeProgress() {
    const dialog = $("progressDialog");
    if (app.progress?.running) return;
    if (dialog.open) dialog.close();
  }

  function confirmAction(title, message, okLabel, danger = true) {
    return new Promise((resolve) => {
      if (confirmResolver) {
        const previous = confirmResolver;
        confirmResolver = null;
        previous(false);
      }
      confirmResolver = resolve;
      $("confirmTitle").textContent = title;
      $("confirmMessage").textContent = message;
      $("confirmOk").textContent = okLabel;
      $("confirmOk").className = `btn ${danger ? "btn-danger" : "btn-primary"}`;
      const dialog = $("confirmDialog");
      if (dialog.open) dialog.close();
      dialog.showModal();
      $("confirmCancel").focus();
    });
  }

  function settleConfirm(value) {
    const resolve = confirmResolver;
    confirmResolver = null;
    const dialog = $("confirmDialog");
    if (dialog.open) dialog.close();
    if (resolve) resolve(value);
  }

  /* ── Event binding ─────────────────────────────────────────────── */
  async function onDelegatedClick(event) {
    const target = event.target instanceof Element ? event.target : null;
    if (!target) return;
    const navButton = target.closest("[data-nav]");
    if (navButton && !navButton.disabled) { navigate(navButton.dataset.nav); return; }

    const detailAction = target.closest("[data-detail-action]");
    if (detailAction) {
      const action = detailAction.dataset.detailAction;
      if (action === "close") closeDetail();
      else if (action === "uninstall" && app.detailId) await uninstallPlugin(app.detailId);
      else if (action === "external" && app.detailId) {
        const entry = entryById(app.detailId);
        if (entry) {
          try { await invoke("app.openExternal", { url: entry.infoUrl }); }
          catch (error) { showToast(translateError(error), "error"); }
        }
      }
      return;
    }

    const backupRestoreButton = target.closest("[data-backup-restore]");
    if (backupRestoreButton) {
      if (backupRestoreButton.disabled) return;
      await restoreProfileBackup(backupRestoreButton.dataset.backupRestore);
      return;
    }
    const backupDeleteButton = target.closest("[data-backup-delete]");
    if (backupDeleteButton) {
      if (backupDeleteButton.disabled) return;
      await deleteProfileBackup(backupDeleteButton.dataset.backupDelete);
      return;
    }
    const backupCreateButton = target.closest("[data-backup-create]");
    if (backupCreateButton) {
      if (backupCreateButton.disabled) return;
      await createProfileBackup();
      return;
    }

    const installButton = target.closest("[data-install-id]");
    if (installButton) {
      if (installButton.disabled) return;
      await runInstall([Number(installButton.dataset.installId)], { force: installButton.dataset.force === "true" });
      return;
    }

    const adoptButton = target.closest("[data-adopt-id]");
    if (adoptButton) {
      if (adoptButton.disabled) return;
      await adoptPlugin(Number(adoptButton.dataset.adoptId), adoptButton.dataset.adoptPath || "");
      return;
    }

    const uninstallButton = target.closest("[data-uninstall-id]");
    if (uninstallButton) {
      if (uninstallButton.disabled) return;
      await uninstallPlugin(Number(uninstallButton.dataset.uninstallId));
      return;
    }

    const installedFilterButton = target.closest("[data-installed-filter]");
    if (installedFilterButton) {
      app.installedFilter = installedFilterButton.dataset.installedFilter === "updates" ? "updates" : "all";
      renderInstalled();
      return;
    }

    if (target.closest("#updateAllInstalledButton")) {
      if (app.busy) return;
      const ids = catalog().filter((entry) => entry.status === "updateAvailable").map((entry) => entry.id);
      if (ids.length) await runInstall(ids, { force: false });
      return;
    }

    const detailButton = target.closest("[data-details-id]");
    if (detailButton) { openDetail(Number(detailButton.dataset.detailsId)); return; }

    const overviewAction = target.closest("[data-overview-action]");
    if (overviewAction) {
      const action = overviewAction.dataset.overviewAction;
      if (action === "refresh") await refreshFeed();
      else if (action === "updateAll") {
        const ids = catalog().filter((entry) => entry.status === "updateAvailable").map((entry) => entry.id);
        if (ids.length) await runInstall(ids, { force: false });
      } else if (action === "explore") navigate("catalog");
      else if (action === "viewUpdates") openCatalogFilter("updates");
      else if (action === "viewMissing") openCatalogFilter("notInstalled");
      return;
    }

    const filterButton = target.closest("[data-filter]");
    if (filterButton) {
      app.catalog.status = filterButton.dataset.filter;
      app.catalog.page = 1;
      app.catalog.selected.clear();
      renderCatalog();
      return;
    }
    const pageButton = target.closest("[data-page-num]");
    if (pageButton) {
      app.catalog.page = Number(pageButton.dataset.pageNum) || 1;
      app.catalog.selected.clear();
      renderCatalog();
      return;
    }
    const pageNav = target.closest("[data-page-nav]");
    if (pageNav) {
      app.catalog.page += Number(pageNav.dataset.pageNav) || 0;
      app.catalog.selected.clear();
      renderCatalog();
      return;
    }
    if (target.closest("[data-catalog-reset]")) { resetCatalogFilters(); return; }

    const folderButton = target.closest("[data-open-folder]");
    if (folderButton) {
      try { await invoke("directory.open", { key: folderButton.dataset.openFolder }); }
      catch (error) { showToast(translateError(error), "error"); }
      return;
    }

    const detected = target.closest("[data-detected-path]");
    if (detected) {
      $("pluginDirectory").value = detected.dataset.detectedPath;
      markSettingsDirty();
      return;
    }

    if (target.closest("[data-create-directory]")) {
      if (app.busy) return;
      app.busy = "settings";
      updateBusyUi();
      try {
        app.data = await invoke("directory.create", { path: $("pluginDirectory").value.trim() || app.data.settings.pluginDirectory });
        if (!app.settingsDirty) syncSettingsForm(true);
        renderAll();
        showToast(t("toast.folderCreated"), "success");
      } catch (error) { showToast(translateError(error), "error"); }
      finally { if (app.busy === "settings") app.busy = null; updateBusyUi(); }
      return;
    }
  }

  function bindEvents() {
    window.chrome.webview.addEventListener("message", onHostMessage);
    document.addEventListener("click", (event) => { void onDelegatedClick(event); });

    $("refreshButton").addEventListener("click", () => { void refreshFeed(); });
    $("launchButton").addEventListener("click", () => { void launchGame(); });
    $("updateButton").addEventListener("click", () => { void openUpdateDownload(); });
    $("downloadUpdateButton").addEventListener("click", () => { void openUpdateDownload(); });
    $("checkUpdatesButton").addEventListener("click", () => { void checkForUpdates({ force: true, silent: false }); });
    $("themeToggle").addEventListener("click", async () => {
      if (app.busy || !app.data) return;
      const next = resolvedTheme() === "dark" ? "light" : "dark";
      app.busy = "settings";
      updateBusyUi();
      try {
        const result = await invoke("settings.save", { ...app.data.settings, theme: next });
        app.data = result.state;
        applyTheme();
        renderAll();
      } catch (error) { showToast(translateError(error), "error"); }
      finally { if (app.busy === "settings") app.busy = null; updateBusyUi(); }
    });

    $("catalogSearch").addEventListener("input", (event) => {
      app.catalog.search = event.target.value;
      app.catalog.page = 1;
      app.catalog.selected.clear();
      renderCatalog();
    });
    $("catalogCategory").addEventListener("change", (event) => {
      app.catalog.category = event.target.value;
      app.catalog.page = 1;
      app.catalog.selected.clear();
      renderCatalog();
    });
    $("catalogSort").addEventListener("change", (event) => {
      app.catalog.sort = event.target.value;
      app.catalog.page = 1;
      app.catalog.selected.clear();
      renderCatalog();
    });
    $("catalogBody").addEventListener("change", (event) => {
      const checkbox = event.target.closest(".row-check");
      if (!checkbox || checkbox.disabled) return;
      const id = Number(checkbox.dataset.checkId);
      if (checkbox.checked) app.catalog.selected.add(id); else app.catalog.selected.delete(id);
      renderCatalog();
    });
    $("selectPageCheckbox").addEventListener("change", (event) => {
      const checked = event.target.checked;
      const filtered = filteredCatalog();
      const start = (app.catalog.page - 1) * app.catalog.pageSize;
      for (const entry of filtered.slice(start, start + app.catalog.pageSize)) {
        if (!isSelectable(entry.status)) continue;
        if (checked) app.catalog.selected.add(entry.id); else app.catalog.selected.delete(entry.id);
      }
      renderCatalog();
    });
    $("clearSelection").addEventListener("click", () => { app.catalog.selected.clear(); renderCatalog(); });
    $("bulkInstallButton").addEventListener("click", () => {
      const ids = Array.from(app.catalog.selected);
      if (ids.length) void runInstall(ids, { force: false });
    });

    $("settingsForm").addEventListener("submit", (event) => { event.preventDefault(); void saveSettings(false); });
    $("saveAndRefreshButton").addEventListener("click", () => { void saveSettings(true); });
    $("browseDirectory").addEventListener("click", () => { void browseDirectory(); });
    $("browseLauncher").addEventListener("click", () => { void browseLauncher(); });
    $("launcherMode").addEventListener("change", handleLauncherModeChange);
    for (const id of ["launcherPath", "launcherArguments", "launcherSteamAppId"]) {
      $(id).addEventListener("change", () => { void queueLauncherSave(); });
    }
    $("launcherDetectedChips").addEventListener("click", (event) => {
      const chip = event.target.closest("[data-launcher-kind]");
      if (!chip) return;
      const kind = chip.dataset.launcherKind;
      if (kind === "steam") {
        $("launcherMode").value = "steam";
        $("launcherSteamAppId").value = chip.dataset.launcherTarget || "";
      } else if (kind === "official" || kind === "onelauncher") {
        $("launcherMode").value = kind;
        $("launcherPath").value = chip.dataset.launcherExe || "";
      }
      syncLauncherFields();
      void queueLauncherSave();
    });
    $("launcherChoiceList").addEventListener("click", (event) => {
      const button = event.target.closest("[data-choice-kind]");
      if (!button) return;
      void chooseLauncher(button.dataset.choiceKind, button.dataset.choiceTarget || "", button.dataset.choiceExe || "");
    });
    $("launcherChoiceBrowse").addEventListener("click", () => { void browseFirstLauncher(); });
    $("launcherChoiceLater").addEventListener("click", () => { $("launcherChoiceDialog").close(); });
    $("resetFeedUrl").addEventListener("click", resetFeedField);
    const onSettingsChanged = (event) => {
      if (!["pluginDirectory", "feedUrl", "languageSelect", "themeSelect", "autoRefreshFeed"].includes(event.target.id)) return;
      markSettingsDirty();
    };
    $("settingsForm").addEventListener("input", onSettingsChanged);
    $("settingsForm").addEventListener("change", onSettingsChanged);

    $("progressClose").addEventListener("click", closeProgress);
    $("progressDialog").addEventListener("cancel", (event) => { if (app.progress?.running) event.preventDefault(); });
    $("progressDialog").addEventListener("close", () => { if (!app.progress?.running) app.progress = null; });
    $("confirmOk").addEventListener("click", () => settleConfirm(true));
    $("confirmCancel").addEventListener("click", () => settleConfirm(false));
    $("confirmDialog").addEventListener("cancel", (event) => { event.preventDefault(); settleConfirm(false); });
    $("confirmDialog").addEventListener("close", () => {
      if (confirmResolver) {
        const resolve = confirmResolver;
        confirmResolver = null;
        resolve(false);
      }
    });
    $("detailDialog").addEventListener("cancel", () => { app.detailId = null; });
    $("detailDialog").addEventListener("close", () => { app.detailId = null; });
    $("detailDialog").addEventListener("click", (event) => { if (event.target === $("detailDialog")) closeDetail(); });

    if (window.matchMedia) {
      const media = window.matchMedia("(prefers-color-scheme: dark)");
      const onSchemeChange = () => { if (app.data?.settings?.theme === "system") applyTheme(); };
      if (media.addEventListener) media.addEventListener("change", onSchemeChange);
      else if (media.addListener) media.addListener(onSchemeChange);
    }
  }

  /* ── Startup ───────────────────────────────────────────────────── */
  async function init() {
    bindEvents();
    try {
      const data = await invoke("bootstrap");
      app.data = data;
      app.lang = LANG_TAGS[data.settings.language] ? data.settings.language : "en";
      app.settingsDirty = false;
      applyLanguage(app.lang);
      applyTheme();
      syncSettingsForm(true);
      renderAll();
      navigate("overview");
      if (!data.settings.launcherMode) {
        window.setTimeout(() => openLauncherChoice(), 450);
      }
      if (data.flags?.settingsReset) {
        showToast(t(data.flags.settingsBackupPath ? "toast.settingsReset" : "toast.settingsResetNoBackup"), "warning", 8000);
      }
      if (data.app && data.app.feedBrowserAvailable === false) {
        showToast(t("error.feed.browser_unavailable"), "warning", 8000);
      }
      window.setTimeout(() => {
        void (async () => {
          await maybeAutoRefreshFeed();
          await checkForUpdates({ force: false, silent: true });
        })();
      }, 650);
    } catch (error) {
      $("heroMount").innerHTML = `<section class="hero hero-neutral"><div class="hero-copy">
        <div class="hero-eyebrow">${icon("alert")}<span>${esc(t("app.title"))}</span></div>
        <h2>${esc(t("toast.operationFailed"))}</h2>
        <p>${esc(translateError(error))}</p>
      </div></section>`;
      showToast(translateError(error), "error", 9000);
    }
  }

  init();
})();
