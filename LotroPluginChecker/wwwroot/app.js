(() => {
  "use strict";

  const I18N = window.LPC_I18N || { fr: {}, en: {}, de: {}, es: {}, it: {} };
  const LANG_TAGS = { fr: "fr-FR", en: "en-GB", de: "de-DE", es: "es-ES", it: "it-IT" };
  const BYTE_UNITS = {
    fr: ["o", "ko", "Mo", "Go"],
    en: ["B", "KB", "MB", "GB"],
    de: ["B", "KB", "MB", "GB"],
    es: ["B", "KB", "MB", "GB"],
    it: ["B", "KB", "MB", "GB"],
  };
  const DEFAULT_FEED = "https://api.lotrointerface.com/fav/plugincompendium.xml";
  let periodicFeedRefreshTimer = null;
  const STATUS_FILTERS = {
    all: null,
    notInstalled: ["notInstalled"],
    updates: ["updateAvailable"],
    installed: ["upToDate", "localNewer", "different"],
  };
  const SELECTABLE = new Set(["notInstalled", "updateAvailable", "different"]);
  const PROTECTED_PLUGIN_IDS = new Set([1064]);
  const CATEGORY_KEYS = {
    "Action Bars & Main Bar": "category.actionBars",
    "Bags Bank & Inventory": "category.bagsInventory",
    "Burglar": "category.burglar",
    "Captain": "category.captain",
    "Champion": "category.champion",
    "Crafting": "category.crafting",
    "Creep Play": "category.creepPlay",
    "Graphical Modifications Skins": "category.graphicalSkins",
    "Hunter": "category.hunter",
    "LoreMaster": "category.loreMaster",
    "LotRO Beta Interfaces": "category.betaInterfaces",
    "LotRO Libraries": "category.libraries",
    "LotRO Patches": "category.patches",
    "LotRO StandAlone Plugins": "category.standalone",
    "LotRO Tools & Utilities for Developers": "category.toolsDevelopers",
    "LotRO Tools & Utilities for Users": "category.toolsUsers",
    "Maps coordinates & compasses": "category.mapsCompasses",
    "Minstrel": "category.minstrel",
    "Other": "category.other",
    "Outdated LotRO Interfaces": "category.outdatedInterfaces",
    "Raiding & Instances": "category.raidingInstances",
    "RolePlay & Music": "category.roleplayMusic",
    "Rune Keeper": "category.runeKeeper",
    "Unit Frames Character Fellowship Target": "category.unitFrames",
    "Warden": "category.warden",
  };

  const app = {
    data: null,
    page: "overview",
    lang: "fr",
    busy: null,
    catalog: { search: "", status: "all", category: "all", sort: "name", page: 1, pageSize: 15, selected: new Set() },
    settingsDirty: false,
    installedFilter: "all",
    installedSort: "priority",
    installedSelected: new Set(),
    detailId: null,
    detailVersions: { id: null, loading: false, error: "", values: [], selected: "latest" },
    progress: null,
  };

  const pending = new Map();
  let nextRequestId = 1;
  let updateChecking = false;
  let backupsLoading = false;
  let notifiedUpdateVersion = null;
  let heroEffectsCleanup = null;
  let editingCustomId = null;
  let customReleaseChoices = [];
  let confirmResolver = null;
  let launcherSaveQueue = Promise.resolve();
  let firstRunImportPending = false;
  let requiredPluginsAttempted = false;

  const $ = (id) => document.getElementById(id);
  function preserveScroll(action) {
    const scroller = document.querySelector(".content");
    const top = scroller ? scroller.scrollTop : 0;
    action();
    if (!scroller) return;
    scroller.scrollTop = top;
    window.requestAnimationFrame(() => { scroller.scrollTop = top; });
  }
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
    } else if (message.kind === "event" && message.type === "adopt.progress") {
      onAdoptProgress(message.data);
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

  function formatBytes(bytes, perSecond = false) {
    const value = Number(bytes) || 0;
    if (value <= 0) return "—";
    const units = BYTE_UNITS[app.lang] || BYTE_UNITS.en;
    let n = value;
    let unit = 0;
    while (n >= 1024 && unit < units.length - 1) { n /= 1024; unit++; }
    const suffix = perSecond ? "/s" : "";
    try { return `${new Intl.NumberFormat(localeTag(), { maximumFractionDigits: unit === 0 ? 0 : 1 }).format(n)} ${units[unit]}${suffix}`; }
    catch { return `${n.toFixed(unit === 0 ? 0 : 1)} ${units[unit]}${suffix}`; }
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
  function entryMode(entry) { return entry.status === "notInstalled" ? "notInstalled" : "installed"; }
  function isSelectable(entry) {
    if (!entry) return false;
    if (entry.status === "notInstalled") return true;
    return Boolean(entry.managedByApp) || entry.status === "updateAvailable" || entry.status === "different";
  }
  function isProtectedPlugin(id) {
    return PROTECTED_PLUGIN_IDS.has(Number(id));
  }
  function selectionMode() {
    for (const id of app.catalog.selected) {
      const entry = entryById(id);
      if (entry) return entryMode(entry);
    }
    return null;
  }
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
  function categoryLabel(category) {
    const key = CATEGORY_KEYS[category];
    return key ? t(key) : category;
  }
  function emptyState(iconName, title, text, actionsHtml = "") {
    return `<div class="empty-state"><span class="empty-icon">${icon(iconName)}</span><strong>${esc(title)}</strong><p>${esc(text)}</p>${actionsHtml}</div>`;
  }
  function pruneSelection() {
    const allowed = new Map(catalog().map((entry) => [entry.id, entry]));
    for (const id of Array.from(app.catalog.selected)) {
      const entry = allowed.get(id);
      if (!entry || !isSelectable(entry)) app.catalog.selected.delete(id);
    }
  }

  /* ── Rendering: shell / navigation ─────────────────────────────── */
  function navigate(page) {
    if (!["overview", "catalog", "custom", "installed", "backups", "settings"].includes(page)) return;
    app.page = page;
    document.querySelectorAll(".page").forEach((section) => { section.hidden = section.dataset.page !== page; });
    document.querySelectorAll(".nav-item").forEach((button) => {
      const active = button.dataset.nav === page;
      button.classList.toggle("is-active", active);
      if (active) button.setAttribute("aria-current", "page"); else button.removeAttribute("aria-current");
    });
    $("topbarTitle").textContent = t("page." + page);
    if (page === "settings" && !app.settingsDirty) syncSettingsForm(true);
    if (page === "backups") void ensureBackupsLoaded(true);
    document.querySelector(".content")?.scrollTo({ top: 0 });
    if (page === "overview") {
      if (!heroEffectsCleanup) startHeroEffects();
    } else if (heroEffectsCleanup) {
      heroEffectsCleanup();
      heroEffectsCleanup = null;
    }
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
    const customCount = (app.data?.customCatalog || []).length;
    const navCustom = $("navCustomCount");
    if (navCustom) {
      navCustom.hidden = customCount === 0;
      navCustom.textContent = formatNumber(customCount);
    }
  }

  function renderSidebarFeed() {
    const dot = $("sidebarFeedDot");
    dot.classList.remove("is-live", "is-cached", "is-loading");
    if (app.busy === "refresh") {
      dot.classList.add("is-loading");
      $("sidebarFeedSub").textContent = t("sidebar.refreshing");
      return;
    }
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
    $("appVersion").textContent = app.data.app?.version || "";
    applyLanguage(app.data.settings?.language || app.lang);
    applyTheme();
    renderNav();
    renderSidebarFeed();
    renderOverview();
    renderCatalog();
    renderCustomCatalog();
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
      <canvas class="hero-particles" id="heroParticles" aria-hidden="true"></canvas>
      <div class="hero-copy">
        <div class="hero-eyebrow">${icon(heroIcon)}<span>${esc(eyebrow)}</span></div>
        <h2>${esc(title)}</h2>
        <p>${esc(text)}</p>
        ${checkLine}
        <div class="hero-actions">${actions}</div>
      </div>
      <div class="hero-sigil" aria-hidden="true">${icon(hasFeed && updates.length === 0 ? "shield" : heroIcon)}</div>
    </section>`;
    startHeroEffects();

    const statDefs = [
      { key: "overview.statUpdates", value: updates.length, cls: "is-update", iconName: "alert", target: "updates" },
      { key: "overview.statUpToDate", value: upToDate.length, cls: "is-good", iconName: "check-circle", target: "upToDate" },
      { key: "overview.statInstalled", value: installed.length, cls: "is-installed", iconName: "layers", target: "installed" },
      { key: "overview.statCatalog", value: entries.length, cls: "is-total", iconName: "box", target: "catalog" },
    ];
    $("statsMount").innerHTML = statDefs.map((stat) => `<button type="button" class="stat-card" data-stat-target="${stat.target}">
      <span class="stat-icon ${stat.cls}">${icon(stat.iconName)}</span>
      <div class="stat-copy"><span class="stat-number">${formatNumber(stat.value)}</span><span class="stat-label">${esc(t(stat.key))}</span></div>
      <span class="stat-link">${icon("arrow-right")}</span>
    </button>`).join("");

    renderOverviewList(current, updates);
    renderOverviewInstallation();
    renderOverviewSource(current);
  }

  function startHeroEffects() {
    if (heroEffectsCleanup) {
      heroEffectsCleanup();
      heroEffectsCleanup = null;
    }
    if (app.page !== "overview") return;
    const canvas = $("heroParticles");
    const hero = canvas?.closest(".hero");
    const ctx = canvas?.getContext("2d");
    if (!canvas || !hero || !ctx) return;
    const reduceMotion = Boolean(window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches);
    let width = 0;
    let height = 0;
    let center = { x: 0, y: 0, radius: 54 };
    let timerId = null;
    let resizeObserver = null;
    let disposed = false;
    const seeded = (seed) => {
      const value = Math.sin(seed * 12.9898 + 78.233) * 43758.5453;
      return value - Math.floor(value);
    };
    // This is ambient decoration: a low frame rate and fewer elements still look
    // smooth enough while avoiding a full 60 fps canvas redraw and its GPU cost.
    const particles = Array.from({ length: 18 }, (_, index) => ({
      x: 0.46 + seeded(index + 1) * 0.62,
      y: seeded(index + 41) * 1.08 - 0.04,
      radius: 0.7 + seeded(index + 81) * 1.7,
      speed: 0.008 + seeded(index + 121) * 0.02,
      phase: seeded(index + 161) * Math.PI * 2,
      alpha: 0.18 + seeded(index + 201) * 0.5,
    }));
    const draw = (timestamp) => {
      ctx.clearRect(0, 0, width, height);
      if (width < 700 || height < 120) return;
      const time = timestamp * 0.001;

      ctx.save();
      ctx.translate(center.x, center.y);
      ctx.rotate(-0.32);
      const rings = [
        { rx: center.radius * 1.78, ry: center.radius * 0.68, alpha: 0.2, line: 1.1 },
        { rx: center.radius * 2.42, ry: center.radius * 0.9, alpha: 0.09, line: 1 },
      ];
      for (const ring of rings) {
        ctx.beginPath();
        ctx.ellipse(0, 0, ring.rx, ring.ry, 0, 0, Math.PI * 2);
        ctx.strokeStyle = `rgba(248, 214, 145, ${ring.alpha})`;
        ctx.lineWidth = ring.line;
        ctx.stroke();
      }
      const comets = [
        { ring: rings[0], phase: time * 0.23, color: "255, 232, 178" },
        { ring: rings[1], phase: time * 0.16 + 2.4, color: "255, 211, 128" },
      ];
      for (const comet of comets) {
        const tail = 9;
        for (let index = tail; index >= 0; index--) {
          const angle = comet.phase - index * 0.028;
          const x = Math.cos(angle) * comet.ring.rx;
          const y = Math.sin(angle) * comet.ring.ry;
          const fade = 1 - index / tail;
          ctx.beginPath();
          ctx.arc(x, y, index === 0 ? 3.4 : 0.4 + 1.9 * fade, 0, Math.PI * 2);
          ctx.fillStyle = `rgba(${comet.color}, ${index === 0 ? 0.95 : 0.36 * fade * fade})`;
          ctx.fill();
        }
      }
      ctx.restore();

      for (const particle of particles) {
        const wrap = ((particle.y - time * particle.speed) % 1.12 + 1.12) % 1.12;
        const y = (wrap - 0.04) * height;
        if (y < -8 || y > height + 8) continue;
        const x = particle.x * width + Math.sin(time * 0.25 + particle.phase) * 8;
        const twinkle = 0.55 + 0.45 * Math.sin(time * (0.5 + particle.speed * 20) + particle.phase);
        const alpha = particle.alpha * twinkle;
        ctx.beginPath();
        ctx.arc(x, y, particle.radius * 2.5, 0, Math.PI * 2);
        ctx.fillStyle = `rgba(247, 210, 132, ${alpha * 0.15})`;
        ctx.fill();
        ctx.beginPath();
        ctx.arc(x, y, particle.radius, 0, Math.PI * 2);
        ctx.fillStyle = `rgba(255, 235, 190, ${alpha})`;
        ctx.fill();
      }
    };
    const resize = () => {
      const rect = hero.getBoundingClientRect();
      width = Math.max(1, rect.width);
      height = Math.max(1, rect.height);
      const dpr = Math.min(1.25, Math.max(1, window.devicePixelRatio || 1));
      canvas.width = Math.round(width * dpr);
      canvas.height = Math.round(height * dpr);
      ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
      const sigil = hero.querySelector(".hero-sigil");
      if (sigil && sigil.offsetParent !== null) {
        const sigilRect = sigil.getBoundingClientRect();
        center = {
          x: sigilRect.left - rect.left + sigilRect.width / 2,
          y: sigilRect.top - rect.top + sigilRect.height / 2,
          radius: sigilRect.width / 2,
        };
      } else {
        center = { x: width * 0.82, y: height * 0.5, radius: Math.min(54, height * 0.22) };
      }
      if (reduceMotion) draw(0);
    };
    const canAnimate = () => app.page === "overview" && !document.hidden && document.hasFocus();
    const sigil = hero.querySelector(".hero-sigil");
    const animateSigil = (timestamp) => {
      if (!sigil) return;
      const seconds = timestamp * 0.001;
      // Move the sigil at the same low cadence as the canvas. CSS animations ran
      // these transforms at 60 fps and were the most expensive part of the hero.
      sigil.style.setProperty("--sigil-ring-angle", `${(seconds * 40) % 360}deg`);
      sigil.style.setProperty("--sigil-ring-reverse-angle", `${(-seconds * 18) % 360}deg`);
      const float = (1 - Math.cos(seconds * (Math.PI * 2 / 7))) / 2;
      sigil.style.transform = `rotate(${-7 + 4 * float}deg) translateY(${-6 * float}px) scale(${1 + 0.025 * float})`;
    };
    const schedule = () => {
      if (disposed || timerId !== null || !canAnimate()) return;
      timerId = window.setTimeout(tick, 66);
    };
    const tick = () => {
      timerId = null;
      if (disposed || !canAnimate()) return;
      const timestamp = performance.now();
      animateSigil(timestamp);
      draw(timestamp);
      schedule();
    };
    const resume = () => schedule();
    resizeObserver = typeof ResizeObserver !== "undefined" ? new ResizeObserver(resize) : null;
    resizeObserver?.observe(hero);
    window.addEventListener("resize", resize);
    window.addEventListener("focus", resume);
    document.addEventListener("visibilitychange", resume);
    resize();
    if (!reduceMotion) schedule();
    heroEffectsCleanup = () => {
      disposed = true;
      if (timerId !== null) window.clearTimeout(timerId);
      resizeObserver?.disconnect();
      window.removeEventListener("resize", resize);
      window.removeEventListener("focus", resume);
      document.removeEventListener("visibilitychange", resume);
    };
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
    const updatedLabel = entry.updatedAt
      ? ` · ${t("catalog.updated", { date: formatDate(entry.updatedAt) })}`
      : "";
    return `<div class="overview-row" data-detail-row-id="${entry.id}">
      ${avatarHtml(entry)}
      <div class="overview-plugin"><strong>${esc(entry.name)}</strong><span>${esc(t("catalog.by", { author: entry.author || "—" }))}${esc(updatedLabel)}</span></div>
      ${versionHtml}
      <button type="button" class="btn btn-primary btn-sm action-icon-btn" data-install-id="${entry.id}" data-force="false" title="${esc(t(actionKey))}" aria-label="${esc(t(actionKey))}"${app.busy ? " disabled" : ""}>${icon("download")}</button>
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
    return norm([entry.name, entry.author, entry.category, categoryLabel(entry.category), entry.description].join(" "));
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
      .sort((a, b) => categoryLabel(a).localeCompare(categoryLabel(b), localeTag()));
    if (app.catalog.category !== "all" && !categories.includes(app.catalog.category)) app.catalog.category = "all";
    categorySelect.innerHTML = `<option value="all">${esc(t("catalog.allCategories"))}</option>` +
        categories.map((category) => `<option value="${esc(category)}">${esc(categoryLabel(category))}</option>`).join("");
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

    const mode = selectionMode();
    const headerMode = mode || (app.catalog.status === "all" ? "notInstalled" : "installed");
    const selectableOnPage = pageItems.filter((entry) => isSelectable(entry) && entryMode(entry) === headerMode);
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
      const selectedManaged = selectedEntries.filter((entry) => entry.managedByApp && !isProtectedPlugin(entry.id));
      const canInstall = selectedEntries.some((entry) => ["notInstalled", "updateAvailable", "different"].includes(entry.status));
      $("bulkInstallButton").hidden = !canInstall;
      $("bulkInstallLabel").textContent = t(onlyUpdates ? "catalog.bulkUpdate" : "catalog.bulkInstall", { count: selectedEntries.length });
      $("bulkUninstallButton").hidden = selectedManaged.length === 0 || selectedEntries.some((entry) => entry.status === "notInstalled");
      $("bulkUninstallLabel").textContent = t("catalog.bulkUninstall", { count: selectedManaged.length });
    } else {
      $("selectionBar").hidden = true;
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
    const mode = selectionMode();
    const selectable = isSelectable(entry) && (!mode || entryMode(entry) === mode);
    const selected = app.catalog.selected.has(entry.id);
    const action = primaryAction(entry.status);
    const installedNote = entry.installedVersion && entry.installedVersion !== entry.version
      ? `<span class="version-old">${esc(t("catalog.installedShort", { version: entry.installedVersion }))}</span>` : "";
    const actionButton = action
      ? `<button type="button" class="btn ${entry.status === "different" ? "btn-outline" : "btn-primary"} btn-sm action-icon-btn" data-install-id="${entry.id}" data-force="false" title="${esc(t(action.label))}" aria-label="${esc(t(action.label))}"${app.busy ? " disabled" : ""}>${icon(action.icon)}</button>`
      : "";
    const uninstallButton = entry.managedByApp
      ? isProtectedPlugin(entry.id)
        ? `<button type="button" class="btn btn-danger btn-sm action-icon-btn" disabled title="${esc(t("installed.protectedHint"))}" aria-label="${esc(t("installed.protectedHint"))}">${icon("trash")}</button>`
        : `<button type="button" class="btn btn-danger btn-sm action-icon-btn" data-uninstall-id="${entry.id}" title="${esc(t("action.uninstall"))}" aria-label="${esc(t("action.uninstall"))}"${app.busy ? " disabled" : ""}>${icon("trash")}</button>`
      : "";
    const primaryCompendium = entry.installations?.[0]?.compendiumPath || "";
    const adoptButton = entry.status !== "notInstalled" && !entry.managedByApp
      ? `<button type="button" class="btn btn-outline btn-sm action-icon-btn" data-adopt-id="${entry.id}" data-adopt-path="${esc(primaryCompendium)}" title="${esc(t("action.adopt"))}" aria-label="${esc(t("action.adopt"))}"${app.busy ? " disabled" : ""}>${icon("download")}</button>`
      : "";
    const managedPill = entry.status !== "notInstalled" && !entry.managedByApp
      ? `<span class="managed-pill">${esc(t("managed.external"))}</span>` : "";
    const requiredPill = isProtectedPlugin(entry.id)
      ? `<span class="managed-pill">${esc(t("managed.required"))}</span>` : "";
    const externalButton = entry.infoUrl
      ? `<button type="button" class="btn btn-ghost btn-sm row-icon-btn" data-open-external="${esc(entry.infoUrl)}" title="${esc(t("detail.external"))}" aria-label="${esc(t("detail.external"))}">${icon("external")}</button>`
      : "";
    const updatedLabel = entry.updatedAt
      ? ` · ${t("catalog.updated", { date: formatDate(entry.updatedAt) })}`
      : "";
    return `<tr data-row-id="${entry.id}" data-detail-row-id="${entry.id}"${selected ? ' class="is-selected"' : ""}>
      <td class="col-check"><input type="checkbox" class="row-check" data-check-id="${entry.id}" aria-label="${esc(t("catalog.selectRow", { name: entry.name }))}"${selected ? " checked" : ""}${selectable ? "" : " disabled"}></td>
      <td><div class="plugin-cell">${avatarHtml(entry)}
        <div class="plugin-cell-copy">
          <button type="button" class="plugin-name-btn" data-details-id="${entry.id}" title="${esc(entry.name)}">${esc(entry.name)}</button>
          <span class="plugin-byline">${esc(t("catalog.by", { author: entry.author || "—" }))}${esc(updatedLabel)}</span>
        </div></div></td>
      <td class="hide-md"><span class="category-tag" title="${esc(categoryLabel(entry.category))}">${esc(categoryLabel(entry.category) || "—")}</span></td>
      <td class="version-cell"><strong>${esc(entry.version)}</strong>${installedNote}</td>
      <td>${statusPill(entry.status)}${managedPill}${requiredPill}</td>
      <td class="col-size hide-lg">${esc(formatBytes(entry.sizeBytes))}</td>
      <td class="col-action"><div class="row-actions">
        ${externalButton}
        ${adoptButton}
        ${actionButton}
        ${uninstallButton}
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

  function renderCustomCatalog() {
    const mount = $("customCatalogList");
    if (!mount || !app.data) return;
    const entries = app.data.customCatalog || [];
    const busy = Boolean(app.busy);
    ["addCustomPluginButton", "importCustomCatalogButton", "exportCustomCatalogButton", "refreshCustomCatalogButton"]
      .forEach((id) => { if ($(id)) $(id).disabled = busy; });
    if (entries.length === 0) {
      mount.innerHTML = emptyState("box", t("custom.emptyTitle"), t("custom.emptyText"));
      return;
    }
    mount.innerHTML = entries.map((entry) => {
      const unavailable = entry.status === "unavailable";
      const statusLabel = unavailable ? t("custom.statusUnavailable") : t(`status.${entry.status}`);
      const versions = [];
      if (entry.installedVersion) versions.push(t("custom.installedVersion", { version: entry.installedVersion }));
      if (entry.latestVersion) versions.push(t("custom.latestVersion", { version: entry.latestVersion }));
      if (entry.assetName) versions.push(t("custom.assetName", { name: entry.assetName }));
      const action = primaryAction(entry.status);
      const installButton = action
        ? `<button type="button" class="btn btn-primary btn-sm action-icon-btn" data-custom-install="${entry.id}" title="${esc(t(action.label))}" aria-label="${esc(t(action.label))}"${busy ? " disabled" : ""}>${icon(action.icon)}</button>`
        : "";
      const uninstallButton = entry.managedByApp
        ? `<button type="button" class="btn btn-danger btn-sm action-icon-btn" data-custom-uninstall="${entry.id}" title="${esc(t("action.uninstall"))}" aria-label="${esc(t("action.uninstall"))}"${busy ? " disabled" : ""}>${icon("trash")}</button>`
        : "";
      const externalUrl = entry.releaseUrl || `https://github.com/${entry.repository}`;
      const error = entry.errorCode
        ? `<p class="custom-plugin-error">${esc(entry.errorMessage || t("custom.releaseUnavailable"))}</p>` : "";
      const conflict = entry.conflictName
        ? `<p class="custom-plugin-conflict">${icon("alert")}<span>${esc(t("custom.collisionNotice", { name: entry.conflictName }))}
          ${esc(entry.conflictBothInstalled ? t("custom.collisionBothInstalled") : entry.conflictInstalled ? t("custom.collisionInstalled") : "")}
          <button type="button" class="text-btn custom-conflict-link" data-open-external="${esc(entry.conflictInfoUrl || "")}">${esc(t("custom.viewOnLotroInterface"))}</button></span></p>` : "";
      return `<div class="custom-plugin-row">
        <span class="custom-plugin-icon">${icon("box")}</span>
        <div class="custom-plugin-main">
          <div class="custom-plugin-title"><strong>${esc(entry.displayName)}</strong><span>${esc(entry.repository)}</span></div>
          <div class="custom-plugin-meta">
            <span class="status-pill status-${esc(entry.status)}">${esc(statusLabel)}</span>
            ${versions.map((value) => `<span>${esc(value)}</span>`).join("")}
          </div>
          ${error}
          ${conflict}
        </div>
        <div class="custom-plugin-actions">
          ${installButton}
          ${uninstallButton}
          <button type="button" class="btn btn-ghost btn-sm row-icon-btn" data-open-external="${esc(externalUrl)}" title="${esc(t("detail.external"))}" aria-label="${esc(t("detail.external"))}">${icon("external")}</button>
          <button type="button" class="btn btn-ghost btn-sm row-icon-btn" data-custom-edit="${entry.id}" title="${esc(t("custom.edit"))}" aria-label="${esc(t("custom.edit"))}"${busy ? " disabled" : ""}>${icon("sliders")}</button>
          <button type="button" class="btn btn-ghost btn-sm backup-delete-btn" data-custom-remove="${entry.id}" title="${esc(t("custom.remove"))}" aria-label="${esc(t("custom.remove"))}"${busy ? " disabled" : ""}>${icon("x")}</button>
        </div>
      </div>`;
    }).join("");
  }

  function populateCustomReleaseOptions(selectedTag = "") {
    const select = $("customReleaseTag");
    if (!select) return;
    const includePrereleases = $("customIncludePrereleases").checked;
    const choices = customReleaseChoices.filter((release) => includePrereleases || !release.isPrerelease);
    select.innerHTML = `<option value="">${esc(t("custom.releaseDefault"))}</option>` +
      choices.map((release) => `<option value="${esc(release.tag)}">${esc(release.tag)}${release.isPrerelease ? " (" + esc(t("custom.prereleaseTag")) + ")" : ""}</option>`).join("");
    select.value = choices.some((release) => release.tag === selectedTag) ? selectedTag : "";
  }

  async function loadCustomReleases(selectedTag = "") {
    const repository = $("customRepository").value.trim();
    if (!repository) return;
    const button = $("customLoadReleasesButton");
    if (button) button.disabled = true;
    try {
      const result = await invoke("custom.releases", {
        repository,
        assetPattern: $("customAssetPattern").value.trim(),
      });
      customReleaseChoices = result.releases || [];
      populateCustomReleaseOptions(selectedTag || $("customReleaseTag").value);
    } catch (error) {
      customReleaseChoices = [];
      populateCustomReleaseOptions("");
      showToast(translateError(error), "error", 7000);
    } finally {
      if (button) button.disabled = false;
    }
  }

  function openCustomPluginDialog(id = null) {
    if (app.busy) return;
    const entry = id === null ? null : (app.data?.customCatalog || []).find((item) => item.id === id);
    if (id !== null && !entry) return;
    editingCustomId = entry ? entry.id : null;
    $("customPluginForm").reset();
    $("customRepository").disabled = Boolean(entry);
    $("customRepository").value = entry?.repository || "";
    $("customDisplayName").value = entry?.customName || "";
    $("customAssetPattern").value = entry?.assetPattern || "";
    $("customIncludePrereleases").checked = Boolean(entry?.includePrereleases);
    customReleaseChoices = [];
    populateCustomReleaseOptions(entry?.selectedTag || "");
    $("customDialogTitle").textContent = t(entry ? "custom.editTitle" : "custom.addTitle");
    $("customPluginSubmit").textContent = t(entry ? "custom.save" : "custom.addConfirm");
    $("customPluginDialog").showModal();
    $(entry ? "customDisplayName" : "customRepository").focus();
    if (entry) void loadCustomReleases(entry.selectedTag || "");
  }

  async function submitCustomPlugin(event) {
    event.preventDefault();
    if (app.busy) return;
    const repository = $("customRepository").value.trim();
    if (!repository) {
      showToast(t("custom.repositoryRequired"), "error", 6000);
      $("customRepository").focus();
      return;
    }
    app.busy = "custom";
    updateBusyUi();
    try {
      const payload = {
        displayName: $("customDisplayName").value.trim(),
        assetPattern: $("customAssetPattern").value.trim(),
        includePrereleases: $("customIncludePrereleases").checked,
        selectedTag: $("customReleaseTag").value,
      };
      const result = editingCustomId === null
        ? await invoke("custom.add", { ...payload, repository })
        : await invoke("custom.update", { ...payload, id: editingCustomId });
      app.data = result.state;
      $("customPluginDialog").close();
      renderAll();
      if (editingCustomId !== null) {
        showToast(t(result.release?.errorCode ? "custom.savedWithError" : "custom.saved", { name: result.source.displayName }),
          result.release?.errorCode ? "warning" : "success", 7500);
      } else {
        showToast(t(result.release?.errorCode ? "custom.addedWithError" : "custom.added", { name: result.source.displayName }),
          result.release?.errorCode ? "warning" : "success", 7500);
      }
    } catch (error) {
      showToast(translateError(error), "error", 7000);
    } finally {
      if (app.busy === "custom") app.busy = null;
      updateBusyUi();
      if (app.data) renderAll();
    }
  }

  async function refreshCustomCatalog() {
    if (app.busy) return;
    app.busy = "custom";
    updateBusyUi();
    try {
      const result = await invoke("custom.refresh");
      app.data = result.state;
      renderAll();
      showToast(t("custom.refreshed", { count: result.refreshed, errors: result.errors }),
        result.errors ? "warning" : "success", 7000);
    } catch (error) {
      showToast(translateError(error), "error", 7000);
    } finally {
      if (app.busy === "custom") app.busy = null;
      updateBusyUi();
      if (app.data) renderAll();
    }
  }

  async function exportCustomCatalog() {
    if (app.busy) return;
    try {
      const result = await invoke("custom.export");
      if (result.exported) showToast(t("custom.exported", { path: result.path }), "success", 7000);
    } catch (error) { showToast(translateError(error), "error", 7000); }
  }

  async function importCustomCatalog() {
    if (app.busy) return;
    app.busy = "custom";
    updateBusyUi();
    try {
      const result = await invoke("custom.import");
      if (!result.imported) return;
      app.data = result.state;
      renderAll();
      showToast(t("custom.imported", { added: result.result.added, skipped: result.result.skipped, invalid: result.result.invalid }),
        result.result.invalid ? "warning" : "success", 7500);
    } catch (error) {
      showToast(translateError(error), "error", 7000);
    } finally {
      if (app.busy === "custom") app.busy = null;
      updateBusyUi();
      if (app.data) renderAll();
    }
  }

  async function installCustomPlugin(id) {
    if (app.busy) return;
    const entry = (app.data?.customCatalog || []).find((item) => item.id === id);
    if (!entry) return;
    let allowCollisionOverride = false;
    if (entry.conflictInstalled) {
      allowCollisionOverride = await confirmAction(
        t("custom.collisionOverrideTitle"),
        t("custom.collisionOverrideMessage", { name: entry.displayName, official: entry.conflictName }),
        t("custom.installAnyway"), true);
      if (!allowCollisionOverride) return;
    }
    app.busy = "install";
    updateBusyUi();
    try {
      const result = await invoke("custom.install", { id, allowCollisionOverride });
      app.data = result.state;
      renderAll();
      const row = (result.summary?.results || []).find((item) => item.pluginId === id);
      const code = row?.messageCode || "";
      if (code === "install.installed" || code === "install.updated") {
        showToast(t(code === "install.updated" ? "custom.updated" : "custom.installed", { name: entry.displayName }), "success", 7500);
      } else {
        showToast(`${entry.displayName} : ${row ? resultText(row) : t("result.install.unexpected")}`, "error", 8000);
      }
    } catch (error) {
      showToast(translateError(error), "error", 7500);
    } finally {
      if (app.busy === "install") app.busy = null;
      updateBusyUi();
      if (app.data) renderAll();
    }
  }

  async function uninstallCustomPlugin(id) {
    if (app.busy) return;
    const entry = (app.data?.customCatalog || []).find((item) => item.id === id);
    if (!entry) return;
    const confirmed = await confirmAction(
      t("confirm.uninstallTitle"), t("confirm.uninstallMessage", { name: entry.displayName }), t("confirm.uninstallOk"), true);
    if (!confirmed) return;
    app.busy = "uninstall";
    updateBusyUi();
    try {
      const result = await invoke("operations.uninstall", { id });
      app.data = result.state;
      pruneSelection();
      renderAll();
      showToast(t("toast.uninstalled", { name: result.result.name, files: result.result.filesRemoved }), "success", 7500);
    } catch (error) { showToast(translateError(error), "error", 7500); }
    finally { if (app.busy === "uninstall") app.busy = null; updateBusyUi(); if (app.data) renderAll(); }
  }

  async function uninstallLocalPlugin(id) {
    if (app.busy) return;
    const entry = installedEntriesAll().find((item) => item.id === id);
    if (!entry) return;
    const confirmed = await confirmAction(
      t("confirm.uninstallTitle"), t("confirm.uninstallMessage", { name: entry.name }), t("confirm.uninstallOk"), true);
    if (!confirmed) return;
    app.busy = "uninstall";
    updateBusyUi();
    try {
      const result = await invoke("operations.uninstall", { id });
      app.data = result.state;
      pruneSelection();
      renderAll();
      showToast(t("toast.uninstalled", { name: result.result.name, files: result.result.filesRemoved }), "success", 7500);
    } catch (error) { showToast(translateError(error), "error", 7500); }
    finally { if (app.busy === "uninstall") app.busy = null; updateBusyUi(); if (app.data) renderAll(); }
  }

  async function removeCustomPlugin(id) {
    if (app.busy) return;
    const entry = (app.data?.customCatalog || []).find((item) => item.id === id);
    if (!entry) return;
    const confirmed = await confirmAction(
      t("custom.removeConfirmTitle"), t("custom.removeConfirmMessage", { name: entry.displayName }), t("custom.removeConfirmOk"), true);
    if (!confirmed) return;
    app.busy = "custom";
    updateBusyUi();
    try {
      const result = await invoke("custom.remove", { id });
      app.data = result.state;
      renderAll();
      showToast(t("custom.removed", { name: entry.displayName }), "success", 6500);
    } catch (error) { showToast(translateError(error), "error", 7000); }
    finally { if (app.busy === "custom") app.busy = null; updateBusyUi(); if (app.data) renderAll(); }
  }

  /* ── Local ZIP and shareable collections ──────────────────────── */
  let pendingLocalZip = null;
  let localZipUploading = false;
  let collectionExportCandidates = [];
  let pendingCollection = null;

  function bytesToBase64(bytes) {
    let binary = "";
    const chunk = 0x8000;
    for (let offset = 0; offset < bytes.length; offset += chunk)
      binary += String.fromCharCode.apply(null, bytes.subarray(offset, offset + chunk));
    return btoa(binary);
  }

  function localNameKey(value) {
    return (value || "").normalize("NFD").replace(/[\u0300-\u036f]/g, "")
      .toLowerCase().replace(/[^a-z0-9]/g, "");
  }

  function setLocalZipProgress(text) {
    const progress = $("localZipProgress");
    progress.hidden = !text;
    progress.textContent = text || "";
  }

  async function cancelLocalZipUpload() {
    const pending = pendingLocalZip;
    pendingLocalZip = null;
    if (pending?.uploadId) {
      try { await invoke("local.cancel", { token: pending.uploadId }); } catch { /* temporary upload only */ }
    }
  }

  async function closeLocalZipDialog() {
    if ($("localZipDialog").open) $("localZipDialog").close();
    await cancelLocalZipUpload();
  }

  function openLocalZipPicker() {
    if (app.busy || localZipUploading) return;
    $("localZipInput").value = "";
    $("localZipInput").click();
  }

  async function handleLocalZipFile(file) {
    if (app.busy || localZipUploading || !file) return;
    if (!file.name.toLowerCase().endsWith(".zip")) {
      showToast(t("local.notZip"), "error", 6500);
      return;
    }
    if (file.size <= 0) {
      showToast(t("local.emptyFile"), "error", 6500);
      return;
    }
    let token = null;
    localZipUploading = true;
    const zone = $("localZipDropzone");
    zone.classList.add("is-uploading");
    try {
      const random = crypto.getRandomValues(new Uint8Array(16));
      token = Array.from(random, (value) => value.toString(16).padStart(2, "0")).join("");
      const chunkSize = 1024 * 1024;
      for (let offset = 0; offset < file.size; offset += chunkSize) {
        const slice = await file.slice(offset, offset + chunkSize).arrayBuffer();
        const dataBase64 = bytesToBase64(new Uint8Array(slice));
        await invoke("local.upload", { token, offset, dataBase64 });
        const percent = Math.min(100, Math.round((offset + slice.byteLength) * 100 / file.size));
        setLocalZipProgress(t("local.uploading", { percent }));
        zone.classList.toggle("is-dragover", false);
      }
      setLocalZipProgress(t("local.analyzing"));
      const preview = await invoke("local.analyze", { token, fileName: file.name });
      pendingLocalZip = preview;
      $("localZipSummary").textContent =
        `${preview.fileName} · ${formatBytes(preview.sizeBytes)} · ${t("local.fileCount", { count: preview.fileCount })}`;
      const official = Boolean(preview.officialPluginId);
      $("localZipName").readOnly = official;
      $("localZipVersion").readOnly = official;
      $("localZipAuthor").readOnly = official;
      if (official) {
        $("localZipName").value = preview.officialName || preview.suggestedName || "";
        $("localZipVersion").value = preview.suggestedVersion || "";
        $("localZipAuthor").value = preview.officialAuthor || preview.suggestedAuthor || "";
        let relation;
        if (preview.officialVersionRelation === "Equal") {
          relation = t("local.officialEqual", { version: preview.suggestedVersion });
        } else if (preview.officialVersionRelation === "RemoteNewer") {
          relation = t("local.officialOlder", { zip: preview.suggestedVersion, feed: preview.feedVersion });
        } else if (preview.officialVersionRelation === "RemoteOlder") {
          relation = t("local.officialNewer", { zip: preview.suggestedVersion, feed: preview.feedVersion });
        } else {
          relation = t("local.officialUnknown", { zip: preview.suggestedVersion, feed: preview.feedVersion });
        }
        $("localZipOfficialNotice").hidden = false;
        $("localZipOfficialNotice").textContent =
          `${t("local.officialNotice", { id: preview.officialPluginId, name: preview.officialName })} ${relation}`;
      } else {
        $("localZipName").value = preview.suggestedName || "";
        $("localZipVersion").value = preview.suggestedVersion || "";
        $("localZipAuthor").value = preview.suggestedAuthor || "";
        $("localZipOfficialNotice").hidden = true;
        $("localZipOfficialNotice").textContent = "";
      }
      $("localZipDialog").showModal();
      $("localZipName").focus();
      $("localZipName").select();
    } catch (error) {
      pendingLocalZip = null;
      if (token) { try { await invoke("local.cancel", { token }); } catch { /* temporary upload only */ } }
      showToast(translateError(error), "error", 8000);
    } finally {
      localZipUploading = false;
      zone.classList.remove("is-uploading", "is-dragover");
      setLocalZipProgress("");
    }
  }

  async function submitLocalZip(event) {
    event.preventDefault();
    if (app.busy || !pendingLocalZip) return;
    const name = $("localZipName").value.trim();
    const version = $("localZipVersion").value.trim();
    const author = $("localZipAuthor").value.trim();
    if (!name || !version) {
      showToast(t("local.nameVersionRequired"), "error", 6500);
      return;
    }
    let allowCollisionOverride = false;
    const ownId = pendingLocalZip.officialPluginId ?? pendingLocalZip.localPluginId;
    const conflict = installedEntriesAll().find((entry) =>
      entry.id !== ownId && entry.status !== "notInstalled" &&
      localNameKey(entry.name) === localNameKey(name));
    if (conflict) {
      allowCollisionOverride = await confirmAction(
        t("custom.collisionOverrideTitle"),
        t("custom.collisionOverrideMessage", { name, official: conflict.name }),
        t("custom.installAnyway"), true);
      if (!allowCollisionOverride) return;
    }
    app.busy = "install";
    updateBusyUi();
    try {
      const result = await invoke("local.install", {
        token: pendingLocalZip.uploadId, fileName: pendingLocalZip.fileName,
        name, version, author, allowCollisionOverride,
      });
      app.data = result.state;
      const installedId = pendingLocalZip.officialPluginId ?? pendingLocalZip.localPluginId;
      const row = (result.summary?.results || []).find((item) => item.pluginId === installedId);
      const code = row?.messageCode || "";
      const success = row && row.outcome !== "failed";
      if (success) {
        if (code === "install.installed" || code === "install.updated") {
          showToast(t(code === "install.updated" ? "local.updated" : "local.installed", { name }), "success", 7500);
        } else {
          showToast(`${name} : ${resultText(row)}`, "warning", 7500);
        }
        const dialog = $("localZipDialog");
        if (dialog.open) dialog.close();
        pendingLocalZip = null;
      } else {
        showToast(`${name} : ${row ? resultText(row) : t("result.install.unexpected")}`, "error", 8000);
      }
      renderAll();
    } catch (error) {
      showToast(translateError(error), "error", 8000);
    } finally {
      if (app.busy === "install") app.busy = null;
      updateBusyUi();
      if (app.data) renderAll();
    }
  }

  function collectionSourceLabel(source) {
    return t(source === "lotrointerface" ? "collection.sourceOfficial" : source === "github" ? "collection.sourceGithub" : "collection.sourceLocal");
  }

  function collectionCandidates() {
    const result = [];
    for (const entry of catalog()) {
      if (entry.status === "notInstalled") continue;
      result.push({
        key: `lotrointerface:${entry.id}`, source: "lotrointerface", id: entry.id,
        name: entry.name, version: entry.installedVersion || entry.version, author: entry.author || "",
      });
    }
    const customIds = new Set();
    for (const entry of app.data?.customCatalog || []) {
      if (!entry.managedByApp) continue;
      customIds.add(entry.id);
      result.push({
        key: `github:${entry.id}`, source: "github", id: entry.id,
        name: entry.displayName, version: entry.installedVersion || entry.latestVersion, author: entry.repository || "",
      });
    }
    for (const entry of localExtraEntries()) {
      result.push({
        key: `local:${entry.id}`, source: "local", id: entry.id,
        name: entry.name, version: entry.version, author: entry.author || "",
      });
    }
    const seen = new Set();
    return result.filter((entry) => !seen.has(entry.key) && seen.add(entry.key));
  }

  function collectionEntryHtml({ keyAttr, index, entry, checked }) {
    const source = entry.source;
    const version = entry.version || "";
    const installed = entry.installedVersion || "";
    const unavailable = entry.available === false;
    const checkAttr = keyAttr === "export"
      ? `data-collection-export-key="${esc(entry.key)}"`
      : `data-collection-import-index="${index}"`;
    const note = keyAttr === "export"
      ? (source === "local" ? `<span class="collection-entry-note">${esc(t("collection.localAttached"))}</span>` : "")
      : `${unavailable ? `<span class="collection-entry-note is-warning">${esc(t("error.collection.official_missing"))}</span>` : ""}
         ${installed ? `<span class="collection-entry-note">${esc(installed === version ? t("collection.alreadyInstalled") : t("collection.installedVersion", { version: installed }))}</span>` : ""}`;
    return `<label class="collection-entry-row">
      <input type="checkbox" ${checkAttr}${checked && !unavailable ? " checked" : ""}${unavailable ? " disabled" : ""}>
      <span class="collection-entry-main">
        <span class="collection-entry-title"><strong>${esc(entry.name)}</strong><span class="collection-source-pill">${esc(collectionSourceLabel(source))}</span></span>
        <span class="collection-entry-meta">${esc(version)}${entry.author ? " · " + esc(entry.author) : ""}</span>
        ${note}
      </span>
    </label>`;
  }

  function updateCollectionExportCount() {
    const inputs = Array.from(document.querySelectorAll("[data-collection-export-key]"));
    const selected = inputs.filter((input) => input.checked).length;
    $("collectionExportCount").textContent = t("collection.selectedOf", { selected, total: inputs.length });
  }

  function openCollectionExportDialog() {
    if (app.busy) return;
    collectionExportCandidates = collectionCandidates();
    if (collectionExportCandidates.length === 0) {
      showToast(t("collection.nothingInstalled"), "warning", 6500);
      return;
    }
    $("collectionExportForm").reset();
    $("collectionName").value = t("collection.defaultName");
    $("collectionExportList").innerHTML = collectionExportCandidates.map((entry) =>
      collectionEntryHtml({ keyAttr: "export", entry, checked: true })).join("");
    updateCollectionExportCount();
    $("collectionExportDialog").showModal();
    $("collectionName").focus();
    $("collectionName").select();
  }

  async function submitCollectionExport(event) {
    event.preventDefault();
    if (app.busy) return;
    const name = $("collectionName").value.trim();
    if (!name) {
      showToast(t("collection.nameRequired"), "error", 6500);
      return;
    }
    const keys = new Set(Array.from(document.querySelectorAll("[data-collection-export-key]:checked"))
      .map((input) => input.dataset.collectionExportKey));
    const entries = collectionExportCandidates.filter((entry) => keys.has(entry.key))
      .map((entry) => ({ source: entry.source, id: entry.id }));
    if (entries.length === 0) {
      showToast(t("collection.noneSelected"), "error", 6500);
      return;
    }
    app.busy = "collection";
    updateBusyUi();
    try {
      const result = await invoke("collection.export", {
        name, author: $("collectionAuthor").value.trim(), description: $("collectionDescription").value.trim(), entries,
      });
      if (!result.exported) return;
      $("collectionExportDialog").close();
      showToast(t("collection.exported", { name, count: result.count, local: result.localArchives }),
        "success", 9000);
    } catch (error) {
      showToast(translateError(error), "error", 8000);
    } finally {
      if (app.busy === "collection") app.busy = null;
      updateBusyUi();
    }
  }

  function updateCollectionImportCount() {
    const inputs = Array.from(document.querySelectorAll("[data-collection-import-index]"));
    const selected = inputs.filter((input) => input.checked && !input.disabled).length;
    $("collectionImportCount").textContent = t("collection.selectedOf", { selected, total: inputs.length });
    $("collectionImportSubmit").disabled = selected === 0 || Boolean(app.busy);
  }

  function renderCollectionImport(result) {
    const meta = [];
    meta.push(`<strong>${esc(result.name)}</strong>`);
    if (result.author) meta.push(esc(result.author));
    if (result.description) meta.push(esc(result.description));
    meta.push(esc(t("collection.importCount", { count: (result.entries || []).length })));
    $("collectionImportMeta").innerHTML = meta.join("<br>");
    $("collectionImportList").innerHTML = (result.entries || []).map((entry) =>
      collectionEntryHtml({ keyAttr: "import", index: entry.index, entry, checked: true })).join("");
    updateCollectionImportCount();
  }

  async function openCollectionImportDialog() {
    if (app.busy) return;
    app.busy = "collection";
    updateBusyUi();
    try {
      const result = await invoke("collection.pick");
      if (!result.picked) return;
      pendingCollection = result;
      renderCollectionImport(result);
      $("collectionImportDialog").showModal();
    } catch (error) {
      showToast(translateError(error), "error", 8000);
    } finally {
      if (app.busy === "collection") app.busy = null;
      updateBusyUi();
    }
  }

  async function closeCollectionImportDialog() {
    if ($("collectionImportDialog").open) $("collectionImportDialog").close();
    const pending = pendingCollection;
    pendingCollection = null;
    if (pending?.token) {
      try { await invoke("collection.cancel", { token: pending.token }); } catch { /* staging cleanup is best-effort */ }
    }
  }

  async function submitCollectionImport(event) {
    event.preventDefault();
    if (app.busy || !pendingCollection) return;
    const indices = Array.from(document.querySelectorAll("[data-collection-import-index]:checked:not(:disabled)"))
      .map((input) => Number(input.dataset.collectionImportIndex));
    if (indices.length === 0) {
      showToast(t("collection.noneSelected"), "error", 6500);
      return;
    }
    app.busy = "collection";
    updateBusyUi();
    try {
      const result = await invoke("collection.install", { token: pendingCollection.token, indices });
      app.data = result.state;
      pendingCollection = null;
      $("collectionImportDialog").close();
      renderAll();
      const rows = result.results || [];
      const count = (outcome) => rows.filter((row) => row.outcome === outcome).length;
      const failed = count("failed");
      showToast(t("collection.imported", {
        installed: count("installed"), updated: count("updated"),
        skipped: count("upToDate") + count("skipped"), failed,
      }), failed ? "warning" : "success", 10000);
    } catch (error) {
      showToast(translateError(error), "error", 8500);
    } finally {
      if (app.busy === "collection") app.busy = null;
      updateBusyUi();
      if (app.data) renderAll();
    }
  }

  /* ── Rendering: installed ──────────────────────────────────────── */
  function localExtraEntries() {
    const customIds = new Set((app.data?.customCatalog || []).map((item) => item.id));
    const feedLoaded = Boolean(app.data?.feed);
    return (app.data?.installedOnly || []).filter((item) =>
      item.managedByApp && !customIds.has(item.id) &&
      (feedLoaded || (item.id >= 2000000000 && item.id < 2147000000)));
  }

  function installedEntriesAll() {
    const official = catalog();
    const custom = (app.data?.customCatalog || []).filter((item) => item.managedByApp).map((item) => ({
      id: item.id,
      name: item.displayName,
      author: item.repository,
      version: item.latestVersion || item.installedVersion,
      category: "GitHub",
      description: "",
      fileName: "",
      downloadUrl: "",
      infoUrl: item.releaseUrl || `https://github.com/${item.repository}`,
      sizeBytes: item.assetSizeBytes || 0,
      updatedAt: item.checkedAtUtc,
      downloads: 0,
      status: item.status === "unavailable" ? "upToDate" : item.status,
      installedVersion: item.installedVersion,
      installations: [{ name: item.displayName, version: item.installedVersion, author: item.repository, folderPath: "", compendiumPath: null, source: "custom", managedByApp: true }],
      managedByApp: true,
      isGitHub: true,
      blockedByCustomCollision: null,
    }));
    const local = localExtraEntries().filter((item) => Number.isInteger(item.id)).map((item) => ({
      id: item.id,
      name: item.name,
      author: item.author || "",
      version: item.version || "",
      category: "Local ZIP",
      description: "",
      fileName: "",
      downloadUrl: "",
      infoUrl: "",
      sizeBytes: 0,
      updatedAt: null,
      downloads: 0,
      status: "upToDate",
      installedVersion: item.version || "",
      installations: [{ name: item.name, version: item.version || "", author: item.author || "", folderPath: item.folderPath || "", compendiumPath: item.compendiumPath || null, source: item.source || "manifest", managedByApp: true }],
      managedByApp: true,
      isGitHub: false,
      isLocal: true,
      blockedByCustomCollision: null,
    }));
    return official.concat(custom, local);
  }

  function renderInstalled() {
    if (!app.data) return;
    const current = feed();
    const listMount = $("installedList");
    const extraMount = $("installedOnlySection");
    extraMount.hidden = true;
    extraMount.innerHTML = "";
    const customInstalled = (app.data.customCatalog || []).filter((item) => item.managedByApp);
    const localInstalled = localExtraEntries();
    if (!current && customInstalled.length === 0 && localInstalled.length === 0) {
      $("installedLede").textContent = "";
      $("installedToolbar").hidden = true;
      $("collectionShareBar").hidden = true;
      listMount.innerHTML = emptyState("globe", t("catalog.feedMissingTitle"), t("installed.feedNeeded"),
        `<button type="button" class="btn btn-primary btn-sm" data-overview-action="refresh"${app.busy ? " disabled" : ""}>${icon("refresh")}${esc(t("topbar.refresh"))}</button>`);
      return;
    }
    const installed = installedEntriesAll().filter((entry) => entry.status !== "notInstalled");
    const updates = installed.filter((entry) => entry.status === "updateAvailable");
    const upToDate = installed.filter((entry) => entry.status === "upToDate");
    const managed = installed.filter((entry) => entry.managedByApp && !entry.isGitHub && !entry.isLocal && !isProtectedPlugin(entry.id));
    const adoptable = app.data.adoptable || [];
    const managedIds = new Set(managed.map((entry) => entry.id));
    for (const id of Array.from(app.installedSelected)) if (!managedIds.has(id)) app.installedSelected.delete(id);
    const selectedManaged = managed.filter((entry) => app.installedSelected.has(entry.id));
    $("installedLede").textContent = t("installed.lede", {
      installed: installed.length,
      upToDate: installed.filter((entry) => entry.status === "upToDate").length,
      updates: updates.length,
    });
    $("installedToolbar").hidden = false;
    $("collectionShareBar").hidden = installed.length === 0;
    $("installedCountAll").textContent = formatNumber(installed.length);
    $("installedCountUpdates").textContent = formatNumber(updates.length);
    $("installedCountUpToDate").textContent = formatNumber(upToDate.length);
    $("installedSort").value = app.installedSort;
    document.querySelectorAll("[data-installed-filter]").forEach((button) => {
      const active = button.dataset.installedFilter === app.installedFilter;
      button.classList.toggle("is-active", active);
      button.setAttribute("aria-pressed", active ? "true" : "false");
    });
    const updateAll = $("updateAllInstalledButton");
    updateAll.hidden = updates.length === 0;
    updateAll.disabled = Boolean(app.busy);
    const updateAllText = t("action.updateAllCount", { count: updates.length });
    $("updateAllInstalledLabel").textContent = String(updates.length);
    updateAll.title = updateAllText;
    updateAll.setAttribute("aria-label", updateAllText);
    const importExisting = $("importExistingButton");
    importExisting.hidden = adoptable.length === 0;
    importExisting.disabled = Boolean(app.busy);
    const importExistingText = t("installed.importExistingCount", { count: adoptable.length });
    $("importExistingLabel").textContent = String(adoptable.length);
    importExisting.title = importExistingText;
    importExisting.setAttribute("aria-label", importExistingText);
    const uninstallManaged = $("uninstallManagedButton");
    uninstallManaged.hidden = managed.length === 0;
    uninstallManaged.disabled = Boolean(app.busy);
    const uninstallCount = selectedManaged.length > 0 ? selectedManaged.length : managed.length;
    const uninstallText = t(selectedManaged.length > 0 ? "installed.uninstallSelectedCount" : "installed.uninstallManagedCount", { count: uninstallCount });
    $("uninstallManagedLabel").textContent = String(uninstallCount);
    uninstallManaged.title = uninstallText;
    uninstallManaged.setAttribute("aria-label", uninstallText);
    if (installed.length === 0) {
      listMount.innerHTML = emptyState("layers", t("installed.emptyTitle"), t("installed.emptyText"),
        `<button type="button" class="btn btn-primary btn-sm" data-nav="catalog">${esc(t("installed.emptyAction"))}</button>`);
    } else if (app.installedFilter === "updates" && updates.length === 0) {
      listMount.innerHTML = emptyState("check-circle", t("installed.noUpdatesTitle"), t("installed.noUpdatesText"),
        `<button type="button" class="btn btn-outline btn-sm" data-installed-filter="all">${esc(t("installed.showAll"))}</button>`);
    } else if (app.installedFilter === "upToDate" && upToDate.length === 0) {
      listMount.innerHTML = emptyState("check-circle", t("installed.noUpToDateTitle"), t("installed.noUpToDateText"),
        `<button type="button" class="btn btn-outline btn-sm" data-installed-filter="all">${esc(t("installed.showAll"))}</button>`);
    } else {
      const priority = { updateAvailable: 0, different: 1, localNewer: 2, upToDate: 3 };
      const visible = app.installedFilter === "updates" ? updates : app.installedFilter === "upToDate" ? upToDate : installed;
      const byName = (a, b) => a.name.localeCompare(b.name, localeTag());
      const sorted = [...visible].sort((a, b) => {
        switch (app.installedSort) {
          case "nameAsc": return byName(a, b);
          case "nameDesc": return byName(b, a);
          case "category": return categoryLabel(a.category || "").localeCompare(categoryLabel(b.category || ""), localeTag()) || byName(a, b);
          case "updated": return (new Date(b.updatedAt || 0).getTime() || 0) - (new Date(a.updatedAt || 0).getTime() || 0) || byName(a, b);
          default: return (priority[a.status] - priority[b.status]) || byName(a, b);
        }
      });
      const selectBar = managed.length > 0
        ? `<div class="installed-select-bar"><label class="import-select-all"><input type="checkbox" id="installedSelectAll"${selectedManaged.length === managed.length && managed.length > 0 ? " checked" : ""}${app.busy ? " disabled" : ""}><span>${esc(t("installed.selectManaged", { count: managed.length }))}</span></label><span>${esc(t("installed.selectedCount", { count: selectedManaged.length }))}</span></div>`
        : "";
      listMount.innerHTML = selectBar + sorted.map(installedRowHtml).join("");
    }

    const mainIds = new Set(installed.map((entry) => entry.id));
    const extras = (app.data.installedOnly || []).filter((plugin) => plugin.id === null || plugin.id === undefined || !mainIds.has(plugin.id));
    if (extras.length > 0) {
      extraMount.hidden = false;
      extraMount.innerHTML = `<h2>${esc(t("installed.outsideTitle"))}</h2><p>${esc(t("installed.outsideText"))}</p>
        <div class="panel installed-panel">${extras.map(extraRowHtml).join("")}</div>`;
    }
  }

  function installedRowHtml(entry) {
    const action = primaryAction(entry.status);
    const installAttr = entry.isGitHub ? `data-custom-install="${entry.id}"` : `data-install-id="${entry.id}" data-force="false"`;
    const mainAction = entry.status === "updateAvailable" && action
      ? `<button type="button" class="btn btn-primary btn-sm action-icon-btn" ${installAttr} title="${esc(t("action.update"))}" aria-label="${esc(t("action.update"))}"${app.busy ? " disabled" : ""}>${icon("download")}</button>` : "";
    const uninstallAttr = entry.isGitHub
      ? `data-custom-uninstall="${entry.id}"`
      : entry.isLocal ? `data-local-uninstall="${entry.id}"` : `data-uninstall-id="${entry.id}"`;
    const protectedPlugin = isProtectedPlugin(entry.id);
    const uninstallButton = entry.managedByApp
      ? protectedPlugin
        ? `<button type="button" class="btn btn-danger btn-sm action-icon-btn" disabled title="${esc(t("installed.protectedHint"))}" aria-label="${esc(t("installed.protectedHint"))}">${icon("trash")}</button>`
        : `<button type="button" class="btn btn-danger btn-sm action-icon-btn" ${uninstallAttr} title="${esc(t("action.uninstall"))}" aria-label="${esc(t("action.uninstall"))}"${app.busy ? " disabled" : ""}>${icon("trash")}</button>`
      : "";
    const adoptButton = !entry.managedByApp
      ? `<button type="button" class="btn btn-outline btn-sm action-icon-btn" data-adopt-id="${entry.id}" data-adopt-path="${esc(entry.installations?.[0]?.compendiumPath || "")}" title="${esc(t("action.adopt"))}" aria-label="${esc(t("action.adopt"))}"${app.busy ? " disabled" : ""}>${icon("download")}</button>`
      : "";
    const managedPill = `<span class="managed-pill${entry.managedByApp ? " is-managed" : ""}">${esc(t(entry.managedByApp ? "managed.byApp" : "managed.external"))}</span>${protectedPlugin ? `<span class="managed-pill">${esc(t("managed.required"))}</span>` : ""}`;
    const githubPill = entry.isGitHub
      ? `<span class="managed-pill github-source-pill" title="GitHub"><svg class="icon github-icon" aria-hidden="true"><use href="#i-github"></use></svg>GitHub</span>` : "";
    const localPill = entry.isLocal
      ? `<span class="managed-pill local-source-pill" title="${esc(t("local.badgeTitle"))}">${esc(t("local.badge"))}</span>` : "";
    const check = `<input type="checkbox" class="installed-check" data-installed-check-id="${entry.id}" aria-label="${esc(t("catalog.selectRow", { name: entry.name }))}"${app.installedSelected.has(entry.id) ? " checked" : ""}${!entry.managedByApp || entry.isGitHub || entry.isLocal || protectedPlugin || app.busy ? " disabled" : ""} title="${entry.isGitHub ? "GitHub" : entry.isLocal ? esc(t("installed.selectManagedOnly")) : protectedPlugin ? esc(t("installed.protectedHint")) : entry.managedByApp ? "" : esc(t("installed.selectManagedOnly"))}">`;
    const externalButton = entry.infoUrl
      ? `<button type="button" class="btn btn-ghost btn-sm row-icon-btn" data-open-external="${esc(entry.infoUrl)}" title="${esc(t("detail.external"))}" aria-label="${esc(t("detail.external"))}">${icon("external")}</button>`
      : "";
    const versionHtml = entry.status === "upToDate" || !entry.version || entry.installedVersion === entry.version
      ? `<span class="version-chip">${esc(entry.installedVersion || entry.version || "—")}</span>`
      : `<span class="version-chip">${esc(entry.installedVersion || "—")}</span><span class="arrow" aria-hidden="true">→</span><span class="version-chip is-target">${esc(entry.version)}</span>`;
    const count = entry.installations?.length || 1;
    const folder = entry.installations?.[0]?.folderPath || "";
    const more = count > 1 ? ` · ${t("installed.moreInstalls", { count: count - 1 })}` : "";
    const updatedLabel = entry.updatedAt
      ? ` · ${t("catalog.updated", { date: formatDate(entry.updatedAt) })}`
      : "";
    return `<div class="installed-item" data-detail-row-id="${entry.id}">
      ${check}
      <div class="installed-main">${avatarHtml(entry)}
        <div class="installed-copy"><strong>${esc(entry.name)}</strong>
          <span>${esc(t("catalog.by", { author: entry.author || "—" }))}${esc(updatedLabel)}${entry.category ? " · " + esc(categoryLabel(entry.category)) : ""}</span>
          <span class="installed-paths">${esc(folder || ".")}${esc(more)}</span>
        </div>
      </div>
      <div class="version-pair" aria-label="${esc(t("catalog.colVersion"))}">${versionHtml}</div>
      <div class="installed-status">${statusPill(entry.status)}${managedPill}${githubPill}${localPill}</div>
      <div class="installed-actions">
        ${externalButton}
        ${adoptButton}
        ${mainAction}
        ${uninstallButton}
      </div>
    </div>`;
  }

  function extraRowHtml(plugin) {
    const pseudo = { id: plugin.id || plugin.name, name: plugin.name };
    const folder = plugin.folderPath || ".";
    const managedPill = `<span class="managed-pill${plugin.managedByApp ? " is-managed" : ""}">${esc(t(plugin.managedByApp ? "managed.byApp" : "managed.external"))}</span>`;
    const adoptButton = !plugin.managedByApp && Number.isInteger(plugin.id)
      ? `<button type="button" class="btn btn-outline btn-sm action-icon-btn" data-adopt-id="${plugin.id}" data-adopt-path="${esc(plugin.compendiumPath || "")}" title="${esc(t("action.adopt"))}" aria-label="${esc(t("action.adopt"))}"${app.busy ? " disabled" : ""}>${icon("download")}</button>`
      : "";
    const uninstallButton = plugin.managedByApp && !isProtectedPlugin(plugin.id)
      ? `<button type="button" class="btn btn-danger btn-sm action-icon-btn" data-uninstall-id="${plugin.id}" title="${esc(t("action.uninstall"))}" aria-label="${esc(t("action.uninstall"))}"${app.busy ? " disabled" : ""}>${icon("trash")}</button>`
      : "";
    return `<div class="installed-item is-extra">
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
    renderDownloadCache(backups);
    renderUpdateJournal();
    const warning = $("backupsGameWarning");
    warning.hidden = !app.data.gameRunning;
    warning.innerHTML = app.data.gameRunning
      ? `${icon("alert")}<div><strong>${esc(t("backups.gameRunningTitle"))}</strong><span>${esc(t("backups.gameRunningText"))}</span></div>`
      : "";

    const pluginData = backups.pluginData;
    const layouts = backups.layouts;
    const skins = backups.skins || { path: "", exists: false, fileCount: 0, totalBytes: 0 };
    const plugins = backups.plugins || { path: "", exists: false, fileCount: 0, totalBytes: 0 };
    const keymap = backups.keymap || { path: "", exists: false, fileCount: 0, totalBytes: 0 };
    const preferences = backups.preferences || { path: "", exists: false, fileCount: 0, totalBytes: 0 };
    const manifests = backups.manifests || { path: "", exists: false, fileCount: 0, totalBytes: 0 };
    const customCatalog = backups.customCatalog || { path: "", exists: false, fileCount: 0, totalBytes: 0 };
    const appState = {
      path: manifests.path || customCatalog.path,
      exists: manifests.exists || customCatalog.exists,
      fileCount: (manifests.exists ? manifests.fileCount : 0) + (customCatalog.exists ? customCatalog.fileCount : 0),
      totalBytes: (manifests.exists ? manifests.totalBytes : 0) + (customCatalog.exists ? customCatalog.totalBytes : 0),
    };
    const totalFiles = [pluginData, layouts, skins, plugins, keymap, preferences, appState]
      .reduce((total, source) => total + (source.exists ? source.fileCount : 0), 0);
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
      sourceCard("box", t("backups.skinsTitle"), t("backups.skinsDesc"), skins) +
      sourceCard("layers", t("backups.pluginsTitle"), t("backups.pluginsDesc"), plugins) +
      sourceCard("sliders", t("backups.keymapTitle"), t("backups.keymapDesc"), keymap) +
      sourceCard("shield", t("backups.preferencesTitle"), t("backups.preferencesDesc"), preferences) +
      sourceCard("database", t("backups.appStateTitle"), t("backups.appStateDesc"), appState);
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
      if (archive.includesPlugins) tags.push(`<span class="backup-tag is-plugin">${esc(t("backups.tagPlugins"))}</span>`);
      if (archive.includesKeymap) tags.push(`<span class="backup-tag is-layout">${esc(t("backups.tagKeymap"))}</span>`);
      if (archive.includesPreferences) tags.push(`<span class="backup-tag is-layout">${esc(t("backups.tagPreferences"))}</span>`);
      if (archive.includesManifests || archive.includesCustomCatalog) tags.push(`<span class="backup-tag is-safety">${esc(t("backups.tagAppState"))}</span>`);
      if (archive.isPreRestoreBackup) tags.push(`<span class="backup-tag is-safety">${esc(t("backups.tagSafety"))}</span>`);
      if (archive.isAutomaticUpdateBackup) tags.push(`<span class="backup-tag is-safety" title="${esc(archive.updateNote || "")}">${esc(t("backups.tagAutoConfig"))}</span>`);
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

  async function ensureBackupsLoaded(force = false) {
    if (!app.data || backupsLoading || (!force && app.data.backups)) return;
    backupsLoading = true;
    updateCornerLoader();
    try {
      const result = await invoke("backups.state");
      if (app.data) app.data.backups = result.backups;
      renderBackups();
    } catch (error) {
      showToast(translateError(error), "error", 7000);
    } finally {
      backupsLoading = false;
      updateCornerLoader();
    }
  }

  function updateCornerLoader() {
    const loader = $("cornerLoader");
    if (loader) loader.hidden = !(backupsLoading || app.busy === "refresh");
  }

  function renderDownloadCache(backups) {
    const mount = $("downloadCachePanel");
    if (!mount) return;
    const entries = backups.downloadCache || [];
    const purgeButton = $("purgeDownloadCacheButton");
    if (purgeButton) purgeButton.disabled = Boolean(app.busy) || entries.length === 0;
    if (entries.length === 0) {
      mount.innerHTML = emptyState("download", t("backups.cacheEmptyTitle"), t("backups.cacheEmptyText"));
      return;
    }
    mount.innerHTML = entries.map((entry) => `<div class="backup-row plugin-backup-row">
      <span class="backup-file-icon">${icon("download")}</span>
      <div class="backup-main">
        <strong>${esc(entry.name || `#${entry.pluginId}`)}</strong>
        <span class="backup-file-name">${esc(t("backups.cacheVersion", { version: entry.version || "?" }))}</span>
        <div class="backup-meta">
          <span>${esc(t("backups.cacheMeta", { size: formatBytes(entry.sizeBytes), date: formatDate(entry.cachedAtUtc, true) }))}</span>
        </div>
      </div>
      <div class="backup-actions">
        <span class="backup-tag is-plugin">${esc(t("backups.cacheTag"))}</span>
        <button type="button" class="btn btn-ghost btn-sm backup-delete-btn cache-delete-btn" data-cache-delete="${esc(entry.archiveFileName)}" title="${esc(t("backups.cacheDelete"))}" aria-label="${esc(t("backups.cacheDelete"))}"${app.busy ? " disabled" : ""}>${icon("trash")}</button>
      </div>
    </div>`).join("");
  }

  function renderUpdateJournal() {
    const mount = $("updateJournalPanel");
    if (!mount) return;
    const entries = app.data?.updateJournal || [];
    if (entries.length === 0) {
      mount.innerHTML = emptyState("database", t("backups.journalEmptyTitle"), t("backups.journalEmptyText"));
      return;
    }
    const actionKeys = {
      update: "backups.journalUpdated",
      downgrade: "backups.journalDowngraded",
      reinstall: "backups.journalReinstalled",
      change: "backups.journalUpdated",
    };
    const seen = new Set();
    mount.innerHTML = entries.map((bundle) => {
      const items = bundle.plugins || [];
      const rows = items.map((item) => {
        const isLatest = !seen.has(item.pluginId);
        seen.add(item.pluginId);
        const canRevert = isLatest && Number(item.pluginId) < 1_000_000_000 &&
          item.fromVersion && item.action !== "reinstall" && item.outcome === "completed";
        const failed = item.outcome === "failed"
          ? ` · ${esc(item.errorCode || t("toast.operationFailed"))}` : "";
        return `<div class="journal-bundle-item">
          <span><strong>${esc(item.name)}</strong> <span class="version-chip">${esc(item.fromVersion || "—")} → ${esc(item.toVersion || "—")}</span></span>
          <span class="journal-item-status${item.outcome === "failed" ? " is-failed" : ""}">${esc(t(actionKeys[item.action] || "backups.journalUpdated"))}${failed}</span>
          ${canRevert ? `<button type="button" class="btn btn-outline btn-sm action-icon-btn" data-revert-id="${item.pluginId}" data-revert-version="${esc(item.fromVersion)}" data-revert-backup="${esc(bundle.configBackup || "")}" title="${esc(t("backups.journalRevert"))}" aria-label="${esc(t("backups.journalRevert"))}"${app.busy ? " disabled" : ""}>${icon("refresh")}</button>` : ""}
        </div>`;
      }).join("");
      return `<div class="backup-row">
        <span class="backup-file-icon">${icon("database")}</span>
        <div class="backup-main">
          <strong>${esc(t("backups.journalBundleCount", { count: items.length }))}</strong>
          <span class="backup-file-name">${esc(formatDate(bundle.timestampUtc, true))}</span>
          ${bundle.configBackup ? `<div class="backup-restored-from">${esc(t("backups.journalConfigBackup", { name: bundle.configBackup }))}</div>` : ""}
          <div class="journal-bundle-items">${rows}</div>
        </div>
      </div>`;
    }).join("");
  }

  async function revertLastUpdate(id, previousVersion, configBackup) {
    const entry = entryById(id);
    if (!entry || app.busy) return;
    const ok = await confirmAction(
      t("backups.journalRevertTitle", { name: entry.name, version: previousVersion }),
      t("backups.journalRevertConfirm", { name: entry.name, version: previousVersion }),
      t("backups.journalRevert"), false);
    if (!ok) return;
    app.busy = "install";
    app.progress = {
      running: true, failed: false, total: 1, index: 0, percent: 0, entries: [], results: [],
      currentName: entry.name, currentStage: "starting", currentFraction: 0, errorText: "",
      filesCompleted: 0, filesTotal: 0, currentFile: "",
      downloadKey: "", downloadLastBytes: 0, downloadLastAt: 0, downloadSpeed: 0, downloadReceived: 0, downloadTotal: 0,
    };
    const dialog = $("progressDialog");
    if (dialog.open) dialog.close();
    dialog.showModal();
    renderProgress();
    updateBusyUi();
    try {
      const result = await invoke("operations.revertUpdate", { id, previousVersion, configBackup: configBackup || "" });
      app.data = result.state;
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

  async function createProfileBackup() {
    if (app.busy || !app.data?.backups) return;
    app.busy = "backup";
    renderBackups();
    updateBusyUi();
    try {
      const result = await invoke("backups.create");
      app.data = result.state;
      await ensureBackupsLoaded(true);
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
      await ensureBackupsLoaded(true);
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
      await ensureBackupsLoaded(true);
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

  async function purgeDownloadCache() {
    if (app.busy) return;
    const entries = app.data?.backups?.downloadCache || [];
    if (entries.length === 0) return;
    const confirmed = await confirmAction(
      t("confirm.purgeCacheTitle"),
      t("confirm.purgeCacheMessage", { count: entries.length }),
      t("confirm.purgeCacheOk"),
      true
    );
    if (!confirmed) return;
    app.busy = "backup";
    renderBackups();
    updateBusyUi();
    try {
      const result = await invoke("backups.cachePurge");
      app.data = result.state;
      await ensureBackupsLoaded(true);
      app.busy = null;
      pruneSelection();
      if (!app.settingsDirty) syncSettingsForm(true);
      renderAll();
      showToast(t("toast.cachePurged", { count: result.result.removedFiles }), "success", 6500);
    } catch (error) {
      showToast(translateError(error), "error", 7000);
    } finally {
      if (app.busy === "backup") app.busy = null;
      updateBusyUi();
      if (app.data) renderBackups();
    }
  }

  async function deleteDownloadCacheEntry(archiveFileName) {
    if (app.busy || !archiveFileName) return;
    const entry = (app.data?.backups?.downloadCache || []).find((item) => item.archiveFileName === archiveFileName);
    if (!entry) return;
    const name = `${entry.name || `#${entry.pluginId}`} ${entry.version || ""}`.trim();
    const confirmed = await confirmAction(
      t("confirm.deleteCacheEntryTitle"),
      t("confirm.deleteCacheEntryMessage", { name }),
      t("confirm.deleteCacheEntryOk"),
      true
    );
    if (!confirmed) return;
    app.busy = "backup";
    renderBackups();
    updateBusyUi();
    try {
      const result = await invoke("backups.cacheDelete", { archiveFileName });
      app.data = result.state;
      await ensureBackupsLoaded(true);
      app.busy = null;
      pruneSelection();
      if (!app.settingsDirty) syncSettingsForm(true);
      renderAll();
      showToast(t("toast.cacheEntryDeleted", { name }), "success", 6000);
    } catch (error) {
      showToast(translateError(error), "error", 7000);
    } finally {
      if (app.busy === "backup") app.busy = null;
      updateBusyUi();
      if (app.data) renderBackups();
    }
  }

  async function uninstallPlugin(id) {
    if (app.busy || !Number.isInteger(id)) return;
    const entry = entryById(id);
    if (!entry || !entry.managedByApp) {
      showToast(t("error.uninstall.not_managed"), "error");
      return;
    }
    if (isProtectedPlugin(id)) {
      showToast(t("error.uninstall.protected"), "warning");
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

  function openImportDialog(items = null) {
    const all = app.data?.adoptable || [];
    const selected = items || all;
    if (!selected.length) return;
    $("importList").innerHTML = selected.map((item, index) =>
      `<label class="import-item"><input type="checkbox" data-import-index="${index}" checked>
        <span class="import-item-icon">${icon("box")}</span>
        <span class="import-item-copy"><strong>${esc(item.name)}</strong><span>${esc(item.author || "—")} · ${esc(item.version || "—")} · ${esc(item.folderPath || ".")}</span></span>
      </label>`).join("");
    $("importList").dataset.items = JSON.stringify(selected);
    $("importStatus").textContent = "";
    $("importLater").disabled = false;
    const dialog = $("importDialog");
    if (!dialog.open) dialog.showModal();
    updateImportSelection();
  }

  function updateImportSelection() {
    const boxes = Array.from(document.querySelectorAll("#importList input[type=checkbox]"));
    const checked = boxes.filter((box) => box.checked).length;
    const all = $("importSelectAll");
    all.checked = boxes.length > 0 && checked === boxes.length;
    all.indeterminate = checked > 0 && checked < boxes.length;
    $("importSelectionCount").textContent = t("import.count", { selected: checked, total: boxes.length });
    $("importConfirmLabel").textContent = t("import.confirm", { count: checked });
    $("importConfirm").disabled = checked === 0 || Boolean(app.busy);
  }

  async function importSelectedPlugins() {
    if (app.busy) return;
    const items = JSON.parse($("importList").dataset.items || "[]");
    const chosen = Array.from(document.querySelectorAll("#importList input[type=checkbox]:checked"))
      .map((box) => items[Number(box.dataset.importIndex)]).filter(Boolean);
    if (!chosen.length) return;
    app.busy = "adopt";
    updateBusyUi();
    $("importLater").disabled = true;
    $("importSelectAll").disabled = true;
    $("importConfirm").disabled = true;
    $("importDialog").classList.add("is-importing");
    $("importProgressOverlay").hidden = false;
    $("importProgressFill").style.width = "0%";
    $("importProgressText").textContent = t("import.overlayProgress", { done: 0, total: chosen.length, name: chosen[0].name });
    let done = 0;
    let errors = 0;
    try {
      // One backend batch: rebuild the full catalog state only once after all additions.
      const result = await invoke("operations.adoptMany", {
        items: chosen.map((item) => ({ id: item.id, compendiumPath: item.compendiumPath || "" })),
      });
      app.data = result.state;
      const byId = new Map(chosen.map((item) => [item.id, item]));
      for (const row of result.results || []) {
        if (row.ok) { done++; continue; }
        errors++;
        const item = byId.get(row.id) || { name: `#${row.id}` };
        showToast(`${item.name} : ${translateError({ code: row.errorCode || "adopt.failed" })}`, "error", 7000);
      }
    } catch (error) {
      errors = chosen.length;
      showToast(translateError(error), "error", 7000);
    }
    $("importProgressFill").style.width = "100%";
    await new Promise((resolve) => window.setTimeout(resolve, 260));
    $("importProgressOverlay").hidden = true;
    $("importDialog").classList.remove("is-importing");
    app.busy = null;
    updateBusyUi();
    $("importLater").disabled = false;
    $("importSelectAll").disabled = false;
    renderAll();
    if ($("importDialog").open) $("importDialog").close();
    if (done > 0) showToast(errors ? t("import.partial", { count: done, errors }) : t("import.done", { count: done }), errors ? "warning" : "success", 7500);
  }

  function onAdoptProgress(progress) {
    if (app.busy !== "adopt" || !progress) return;
    const total = Math.max(0, Number(progress.total) || 0);
    const done = Math.max(0, Math.min(total, Number(progress.done) || 0));
    $("importStatus").textContent = t("import.status", { done, total });
    $("importProgressText").textContent = t("import.overlayProgress", { done, total, name: progress.name || "" });
    $("importProgressFill").style.width = total > 0 ? `${Math.round((done / total) * 100)}%` : "0%";
  }

  async function uninstallManagedPlugins(ids = null) {
    if (app.busy) return;
    const wanted = ids ? new Set(ids) : null;
    const entries = catalog().filter((entry) => entry.status !== "notInstalled" && entry.managedByApp && !isProtectedPlugin(entry.id) && (!wanted || wanted.has(entry.id)));
    if (!entries.length) return;
    const confirmed = await confirmAction(
      t(ids ? "confirm.uninstallSelectionTitle" : "confirm.uninstallAllTitle"),
      t("confirm.uninstallAllMessage", { count: entries.length }),
      t("action.uninstall"),
      true
    );
    if (!confirmed) return;
    app.busy = "uninstall";
    updateBusyUi();
    let done = 0;
    let errors = 0;
    for (const entry of entries) {
      try {
        const result = await invoke("operations.uninstall", { id: entry.id });
        app.data = result.state;
        done++;
      } catch (error) {
        errors++;
        showToast(`${entry.name} : ${translateError(error)}`, "error", 7000);
      }
    }
    app.busy = null;
    updateBusyUi();
    app.installedSelected.clear();
    if (ids) app.catalog.selected.clear();
    renderAll();
    if (done > 0) showToast(t("toast.uninstalledAll", { count: done, errors }), errors ? "warning" : "success", 7500);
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
    $("autoRefreshMinutes").value = String(app.data.settings.autoRefreshMinutes || 30);
    $("launcherMode").value = app.data.settings.launcherMode || "";
    $("launcherPath").value = app.data.settings.launcherPath || "";
    $("launcherSteamAppId").value = app.data.settings.launcherSteamAppId || "";
    $("launcherArguments").value = app.data.settings.launcherArguments || "";
    $("closeAfterLaunch").checked = Boolean(app.data.settings.closeAfterLaunch);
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
      closeAfterLaunch: $("closeAfterLaunch").checked,
    };
  }

  function queueLauncherSave() {
    const run = async () => {
      if (!app.data) return;
      try {
        const result = await invoke("settings.save", launcherPayload());
        if (result.state) app.data = result.state;
        else if (app.data) app.data.settings = { ...app.data.settings, ...result.settings };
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
    const choiceIcon = (kind) => kind === "steam" ? "globe" : kind === "official" ? "shield" : kind === "onelauncher" ? "sparkles" : "folder";
    mount.innerHTML = candidates.length === 0
      ? `<span class="detected-none">${esc(t("launcher.noneDetected"))}</span>`
      : candidates.map((candidate) => `<button type="button" class="launcher-choice-item" data-choice-kind="${esc(candidate.kind)}" data-choice-target="${esc(candidate.target)}" data-choice-exe="${esc(candidate.executablePath || "")}">
          <span class="launcher-choice-main"><span class="launcher-choice-icon">${icon(choiceIcon(candidate.kind))}</span>
          <span class="launcher-choice-copy"><strong>${esc(candidate.displayName)}</strong><span>${esc(kindLabel(candidate.kind))}${candidate.kind === "steam" ? " · " + esc(t("launcherChoice.steamOverlay")) : ""}${candidate.kind !== "steam" && candidate.executablePath ? " · " + esc(candidate.executablePath) : ""}</span></span></span>
          <span class="launcher-choice-arrow">${icon("arrow-right")}</span>
        </button>`).join("");
    const dialog = $("launcherChoiceDialog");
    if (!dialog.open) dialog.showModal();
  }

  async function chooseLauncher(kind, target, executablePath) {
    const dialog = $("launcherChoiceDialog");
    dialog.classList.add("is-saving");
    dialog.querySelectorAll(".launcher-choice-item, #launcherChoiceBrowse, #launcherChoiceLater").forEach((button) => { button.disabled = true; });
    const chosen = Array.from(dialog.querySelectorAll(".launcher-choice-item"))
      .find((button) => button.dataset.choiceKind === kind && button.dataset.choiceTarget === (target || ""));
    if (chosen) chosen.classList.add("is-pending");
    $("launcherChoiceSaving").hidden = false;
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
    try {
      await queueLauncherSave();
    } finally {
      dialog.classList.remove("is-saving");
      dialog.querySelectorAll(".launcher-choice-item, #launcherChoiceBrowse, #launcherChoiceLater").forEach((button) => { button.disabled = false; });
      if (chosen) chosen.classList.remove("is-pending");
      $("launcherChoiceSaving").hidden = true;
    }
    if (dialog.open) dialog.close();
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
      if (!result.closing) {
        showToast(t("toast.launcherStarted", { name: result.displayName || "launcher" }), "success");
      }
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
      if (result.update?.status === "available") await maybeNotifyAppUpdate();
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

  async function maybeNotifyAppUpdate() {
    const update = app.data?.update;
    if (!update || update.status !== "available" || !update.latestVersion) return;
    if (notifiedUpdateVersion === update.latestVersion) return;
    notifiedUpdateVersion = update.latestVersion;
    const download = await confirmAction(
      t("updates.alertTitle"),
      t("updates.alertMessage", {
        version: update.latestVersion,
        current: app.data.app?.version || "",
      }),
      t("updates.alertDownload"),
      false,
      t("updates.alertLater")
    );
    if (download) await openUpdateDownload();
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
      autoRefreshMinutes: Number($("autoRefreshMinutes").value) || 30,
      launcherMode: $("launcherMode").value,
      launcherPath: $("launcherPath").value.trim(),
      launcherArguments: $("launcherArguments").value.trim(),
      launcherSteamAppId: $("launcherSteamAppId").value.trim(),
      closeAfterLaunch: $("closeAfterLaunch").checked,
    };
    app.busy = "settings";
    updateBusyUi();
    try {
      const result = await invoke("settings.save", payload);
      if (result.state) app.data = result.state;
      else app.data.settings = { ...app.data.settings, ...result.settings };
      app.settingsDirty = false;
      applyLanguage(app.data.settings.language);
      applyTheme();
      syncSettingsForm(true);
      startPeriodicFeedRefresh();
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
    await ensureRequiredPlugins();
  }

  /* ── Rendering: detail dialog ──────────────────────────────────── */
  function openDetail(id) {
    const entry = entryById(id);
    if (!entry) return;
    // Keep the "not loaded yet" sentinel distinct from a successfully loaded empty list.
    if (app.detailVersions.id !== id) app.detailVersions = { id: null, loading: false, error: "", values: [], selected: "latest" };
    app.detailId = id;
    renderDetail();
    const dialog = $("detailDialog");
    if (!dialog.open) dialog.showModal();
  }

  function closeDetail() {
    const dialog = $("detailDialog");
    if (dialog.open) dialog.close();
    app.detailId = null;
    app.detailVersions = { id: null, loading: false, error: "", values: [], selected: "latest" };
  }

  async function loadDetailVersions(id) {
    app.detailVersions = { id, loading: true, error: "", values: [], selected: "latest" };
    renderDetail();
    try {
      const result = await invoke("plugin.versions", { id });
      if (app.detailId !== id) return;
      app.detailVersions = { id, loading: false, error: "", values: result.versions || [], selected: "latest" };
      renderDetail();
    } catch (error) {
      if (app.detailId !== id) return;
      app.detailVersions = { id, loading: false, error: translateError(error), values: [], selected: "latest" };
      renderDetail();
    }
  }

  async function installSelectedDetailVersion(id) {
    const entry = entryById(id);
    const chosen = app.detailVersions.values.find((v) => v.version === app.detailVersions.selected);
    if (!entry || !chosen || app.busy) return;
    app.busy = "install";
    app.progress = {
      running: true, failed: false, total: 1, index: 0, percent: 0, entries: [], results: [],
      currentName: entry.name, currentStage: "starting", currentFraction: 0, errorText: "",
      filesCompleted: 0, filesTotal: 0, currentFile: "",
      downloadKey: "", downloadLastBytes: 0, downloadLastAt: 0, downloadSpeed: 0, downloadReceived: 0, downloadTotal: 0,
    };
    const dialog = $("progressDialog");
    if (dialog.open) dialog.close();
    dialog.showModal();
    renderProgress();
    updateBusyUi();
    try {
      const result = await invoke("operations.installVersion", { id, version: chosen.version });
      app.data = result.state;
      finishProgress(result.summary);
      app.detailVersions.selected = "latest";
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
    const isOfficial = Number.isInteger(entry.id) && entry.id < 1_000_000_000 && !entry.isGitHub && !entry.isLocal;
    let versionsHtml = "";
    if (isOfficial) {
      const dv = app.detailVersions;
      let content;
      if (dv.id === entry.id && dv.loading) {
        content = `<p class="detail-versions-note">${esc(t("detail.versionsLoading"))}</p>`;
      } else if (dv.id === entry.id && dv.error) {
        content = `<p class="detail-versions-note">${esc(dv.error)}</p>`;
      } else if (dv.id === entry.id && dv.values.length) {
        const selected = dv.selected || "latest";
        content = `<div class="detail-version-row">
          <select id="detailVersionSelect" aria-label="${esc(t("detail.chooseVersion"))}">
            <option value="latest"${selected === "latest" ? " selected" : ""}>${esc(t("detail.latestVersion", { version: entry.version }))}</option>
            ${dv.values.map((v) => `<option value="${esc(v.version)}"${selected === v.version ? " selected" : ""}>${esc(v.version)}${v.sizeText ? " · " + esc(v.sizeText) : ""}${v.dateText ? " · " + esc(v.dateText) : ""}</option>`).join("")}
          </select>
          <button type="button" class="btn btn-outline btn-sm" data-detail-action="installSelectedVersion"${app.busy || selected === "latest" ? " disabled" : ""}>${icon("download")}${esc(t("detail.installSelectedVersion"))}</button>
        </div>`;
      } else if (dv.id === entry.id) {
        content = `<p class="detail-versions-note">${esc(t("detail.noOlderVersions"))}</p>`;
      } else {
        content = `<button type="button" class="btn btn-outline btn-sm" data-detail-action="loadVersions"${app.busy ? " disabled" : ""}>${esc(t("detail.loadVersions"))}</button>`;
      }
      versionsHtml = `<div class="detail-versions"><h3>${esc(t("detail.versionsTitle"))}</h3><p class="detail-versions-note">${esc(t("detail.versionsHint"))}</p>${content}</div>`;
    }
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
      <div class="detail-tags">${statusPill(entry.status)}${entry.category ? `<span class="detail-tag">${icon("box")}${esc(categoryLabel(entry.category))}</span>` : ""}<span class="detail-tag">ID ${entry.id}</span></div>
      <p class="detail-description">${esc(entry.description || t("detail.noDescription"))}</p>
      <div class="detail-meta">
        <div class="meta-cell"><span>${esc(t("detail.metaVersion"))}</span><strong>${esc(entry.version || "—")}</strong></div>
        <div class="meta-cell"><span>${esc(t("detail.metaInstalled"))}</span><strong>${esc(entry.installedVersion || "—")}</strong></div>
        <div class="meta-cell"><span>${esc(t("detail.metaSize"))}</span><strong>${esc(formatBytes(entry.sizeBytes))}</strong></div>
        <div class="meta-cell"><span>${esc(t("detail.metaDownloads"))}</span><strong>${esc(formatNumber(entry.downloads))}</strong></div>
        <div class="meta-cell"><span>${esc(t("detail.metaUpdated"))}</span><strong>${esc(updated)}</strong></div>
        <div class="meta-cell"><span>${esc(t("detail.metaCategory"))}</span><strong>${esc(categoryLabel(entry.category) || "—")}</strong></div>
      </div>
      ${versionsHtml}
      ${installedHtml}
      ${noteHtml}
      <div class="detail-actions">${primary}
        <button type="button" class="btn btn-outline" data-detail-action="external">${icon("external")}${esc(t("detail.external"))}</button>
        <span class="spacer"></span>
        ${entry.managedByApp && !isProtectedPlugin(entry.id) ? `<button type="button" class="btn btn-danger" data-detail-action="uninstall"${app.busy ? " disabled" : ""}>${icon("x")}${esc(t("action.uninstall"))}</button>` : ""}
      </div>
      ${installed.length > 0 && !entry.managedByApp ? `<p class="detail-managed-note">${esc(t("detail.unmanagedNote"))}</p>` : ""}
      ${isProtectedPlugin(entry.id) ? `<p class="detail-managed-note">${esc(t("installed.protectedHint"))}</p>` : ""}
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
    updateCornerLoader();
    const refreshButton = $("refreshButton");
    refreshButton.disabled = busy;
    $("refreshButtonLabel").textContent = refreshing ? t("topbar.refreshing") : t("topbar.refresh");
    const refreshIcon = refreshButton.querySelector(".refresh-icon");
    if (refreshIcon) refreshIcon.classList.toggle("is-spinning", refreshing);
    $("themeToggle").disabled = busy;
    $("launchButton").disabled = busy;
    $("browseLauncher").disabled = busy;
    $("updateAllInstalledButton").disabled = busy;
    $("importExistingButton").disabled = busy;
    $("uninstallManagedButton").disabled = busy;
    $("exportCollectionButton").disabled = busy;
    $("importCollectionButton").disabled = busy;
    $("installedSort").disabled = busy;
    $("updateButton").disabled = busy;
    $("checkUpdatesButton").disabled = busy || updateChecking;
    $("downloadUpdateButton").disabled = busy;
    $("saveSettingsButton").disabled = busy;
    $("saveAndRefreshButton").disabled = busy;
    $("bulkInstallButton").disabled = busy || app.catalog.selected.size === 0;
    document.querySelectorAll("[data-install-id]").forEach((button) => { button.disabled = busy; });
    document.querySelectorAll("[data-uninstall-id]").forEach((button) => { button.disabled = busy; });
    document.querySelectorAll("[data-adopt-id]").forEach((button) => { button.disabled = busy; });
    if ($("importDialog").open && $("importList").children.length > 0) updateImportSelection();
    document.querySelectorAll("[data-overview-action='refresh'], [data-overview-action='updateAll']").forEach((button) => { button.disabled = busy; });
    $("appLoadingBar").hidden = !busy;
    renderSidebarFeed();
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
    await ensureRequiredPlugins();
  }

  async function maybeAutoRefreshFeed() {
    if (!app.data?.settings?.autoRefreshFeed || app.busy) return;
    // Refresh the catalogue on every application start, even when the cached
    // copy is recent: the feed is the source of truth for available versions.
    await refreshFeed({ silent: true });
  }

  function startPeriodicFeedRefresh() {
    if (periodicFeedRefreshTimer !== null) window.clearInterval(periodicFeedRefreshTimer);
    const configuredMinutes = Number(app.data?.settings?.autoRefreshMinutes);
    const minutes = Number.isFinite(configuredMinutes) && configuredMinutes >= 1 ? configuredMinutes : 30;
    periodicFeedRefreshTimer = window.setInterval(() => {
      if (!app.data?.settings?.autoRefreshFeed || app.busy) return;
      if (firstRunImportPending || $("launcherChoiceDialog").open || $("importDialog").open) return;
      void maybeAutoRefreshFeed();
    }, minutes * 60 * 1000);
  }

  async function ensureRequiredPlugins() {
    if (requiredPluginsAttempted || app.busy) return;
    if (!app.data?.feed || !app.data?.directory?.exists) return;
    const utilities = entryById(1064);
    if (!utilities) return;
    requiredPluginsAttempted = true;
    if (utilities.status === "notInstalled") await runInstall([1064], { force: false });
  }

  async function runInstall(ids, { force = false, allowCollisionOverride = false } = {}) {
    const unique = Array.from(new Set(ids.filter((id) => Number.isInteger(id))));
    if (unique.length === 0 || app.busy) return;
    if (!app.data?.feed) {
      showToast(t("error.catalog.not_loaded"), "error");
      return;
    }
    closeDetail();
    let overrideCollision = allowCollisionOverride;
    if (!overrideCollision) {
      const blocked = unique.map((id) => entryById(id)).filter((entry) => entry?.blockedByCustomCollision);
      if (blocked.length > 0) {
        const names = blocked.map((entry) => `${entry.name} (${entry.blockedByCustomCollision})`).join(", ");
        overrideCollision = await confirmAction(
          t("custom.collisionOverrideTitle"),
          t("custom.officialCollisionOverrideMessage", { names }),
          t("custom.installAnyway"), true);
        if (!overrideCollision) return;
      }
    }
    const entries = unique.map((id) => ({ id, name: entryById(id)?.name || t("progress.unknownItem", { id }) }));
    app.busy = "install";
    app.progress = {
      running: true, failed: false, total: entries.length, index: 0, percent: 0, entries: [], results: [],
      currentName: entries[0].name, currentStage: "starting", currentFraction: 0, errorText: "",
      filesCompleted: 0, filesTotal: 0, currentFile: "",
      downloadKey: "", downloadLastBytes: 0, downloadLastAt: 0, downloadSpeed: 0, downloadReceived: 0, downloadTotal: 0,
    };
    const dialog = $("progressDialog");
    if (dialog.open) dialog.close();
    dialog.showModal();
    renderProgress();
    updateBusyUi();
    try {
      const result = await invoke("operations.install", { ids: unique, force, allowCollisionOverride: overrideCollision });
      app.data = result.state;
      const failedIds = new Set((result.summary?.results || [])
        .filter((row) => String(row.outcome || "").toLowerCase() === "failed")
        .map((row) => Number(row.pluginId)));
      for (const id of unique) {
        if (failedIds.has(id)) continue;
        app.catalog.selected.delete(id);
        app.installedSelected.delete(id);
      }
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
      case "downloading": {
        const received = Math.max(0, Number(progress.downloadReceived) || 0);
        const total = Math.max(0, Number(progress.downloadTotal) || 0);
        if (received <= 0 || total <= 0) return t("progress.downloading", { name });
        const args = { name, received: formatBytes(received), total: formatBytes(total) };
        if ((Number(progress.downloadSpeed) || 0) > 0) {
          args.speed = formatBytes(progress.downloadSpeed, true);
          return t("progress.downloadingSpeed", args);
        }
        return t("progress.downloadingSize", args);
      }
      case "verifying": return t("progress.verifying", { name });
      case "configBackup": return t("progress.configBackup", { name });
      case "extracting": return t("progress.extracting", {
        name, completed: Number(progress.filesCompleted) || 0, total: Number(progress.filesTotal) || 0,
        file: progress.currentFile || "",
      });
      case "installing": {
        const total = Math.max(0, Number(progress.filesTotal) || 0);
        if (total <= 0) return t("progress.installing", { name });
        return t("progress.installingFiles", {
          name, completed: Number(progress.filesCompleted) || 0, total,
          file: progress.currentFile || "",
        });
      }
      case "dependency": return t("progress.preparingItem", { name });
      default: return t("progress.starting");
    }
  }

  function onInstallProgress(progress) {
    if (!app.progress || !app.progress.running) return;
    if (progress.stage === "downloading") {
      const received = Math.max(0, Number(progress.bytesReceived) || 0);
      const total = Math.max(0, Number(progress.bytesTotal) || 0);
      const key = `${progress.pluginId}:${progress.itemIndex}`;
      const now = performance.now();
      if (app.progress.currentStage !== "downloading" || app.progress.downloadKey !== key) {
        app.progress.downloadKey = key;
        app.progress.downloadSpeed = 0;
        app.progress.downloadLastBytes = received;
        app.progress.downloadLastAt = now;
      } else {
        const elapsed = now - app.progress.downloadLastAt;
        const delta = received - app.progress.downloadLastBytes;
        if (elapsed >= 300 && delta >= 0) {
          const sample = delta / (elapsed / 1000);
          app.progress.downloadSpeed = app.progress.downloadSpeed > 0
            ? app.progress.downloadSpeed * 0.65 + sample * 0.35 : sample;
          app.progress.downloadLastBytes = received;
          app.progress.downloadLastAt = now;
        }
      }
      app.progress.downloadReceived = received;
      app.progress.downloadTotal = total;
    }
    app.progress.total = Math.max(app.progress.total, Number(progress.itemCount) || 0);
    app.progress.index = progress.itemIndex;
    app.progress.currentName = progress.name;
    app.progress.currentStage = progress.stage;
    app.progress.currentFraction = Math.max(0, Math.min(1, Number(progress.fraction) || 0));
    app.progress.filesCompleted = Math.max(0, Number(progress.filesCompleted) || 0);
    app.progress.filesTotal = Math.max(0, Number(progress.filesTotal) || 0);
    app.progress.currentFile = progress.currentFile || "";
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
      const currentMessage = stageMessage({
        stage: progress.currentStage, name: progress.currentName,
        filesCompleted: progress.filesCompleted, filesTotal: progress.filesTotal, currentFile: progress.currentFile,
        downloadReceived: progress.downloadReceived, downloadTotal: progress.downloadTotal, downloadSpeed: progress.downloadSpeed,
      });
      $("progressCurrent").textContent = currentMessage;
      $("progressCurrent").title = currentMessage;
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

  function confirmAction(title, message, okLabel, danger = true, cancelLabel = "") {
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
    $("confirmCancel").textContent = cancelLabel || t("common.cancel");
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

    const statCard = target.closest("[data-stat-target]");
    if (statCard) {
      const statTarget = statCard.dataset.statTarget;
      if (statTarget === "catalog") {
        app.catalog.search = "";
        app.catalog.status = "all";
        app.catalog.category = "all";
        app.catalog.page = 1;
        $("catalogSearch").value = "";
        navigate("catalog");
        renderCatalog();
      } else {
        app.installedFilter = statTarget === "installed" ? "all" : statTarget;
        navigate("installed");
        renderInstalled();
      }
      return;
    }

    const externalLink = target.closest("[data-open-external]");
    if (externalLink) {
      try { await invoke("app.openExternal", { url: externalLink.dataset.openExternal }); }
      catch (error) { showToast(translateError(error), "error"); }
      return;
    }

    const detailRow = target.closest("[data-detail-row-id]");
    if (detailRow && !target.closest("button, input, a, select, label")) {
      openDetail(Number(detailRow.dataset.detailRowId));
      return;
    }

    const detailAction = target.closest("[data-detail-action]");
    if (detailAction) {
      const action = detailAction.dataset.detailAction;
    if (action === "close") closeDetail();
      else if (action === "uninstall" && app.detailId !== null) await uninstallPlugin(app.detailId);
      else if (action === "loadVersions" && app.detailId !== null) await loadDetailVersions(app.detailId);
      else if (action === "installSelectedVersion" && app.detailId !== null) await installSelectedDetailVersion(app.detailId);
      else if (action === "external" && app.detailId !== null) {
        const entry = entryById(app.detailId);
        if (entry) {
          try { await invoke("app.openExternal", { url: entry.infoUrl }); }
          catch (error) { showToast(translateError(error), "error"); }
        }
      }
      return;
    }

    const revertButton = target.closest("[data-revert-id]");
    if (revertButton) {
      if (revertButton.disabled) return;
      await revertLastUpdate(Number(revertButton.dataset.revertId), revertButton.dataset.revertVersion, revertButton.dataset.revertBackup || "");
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
    const cacheDeleteButton = target.closest("[data-cache-delete]");
    if (cacheDeleteButton) {
      if (cacheDeleteButton.disabled) return;
      await deleteDownloadCacheEntry(cacheDeleteButton.dataset.cacheDelete);
      return;
    }
    const purgeCacheButton = target.closest("[data-cache-purge]");
    if (purgeCacheButton) {
      if (purgeCacheButton.disabled) return;
      await purgeDownloadCache();
      return;
    }

    const customInstallButton = target.closest("[data-custom-install]");
    if (customInstallButton) {
      if (customInstallButton.disabled) return;
      await installCustomPlugin(Number(customInstallButton.dataset.customInstall));
      return;
    }
    const customUninstallButton = target.closest("[data-custom-uninstall]");
    if (customUninstallButton) {
      if (customUninstallButton.disabled) return;
      await uninstallCustomPlugin(Number(customUninstallButton.dataset.customUninstall));
      return;
    }
    const localUninstallButton = target.closest("[data-local-uninstall]");
    if (localUninstallButton) {
      if (localUninstallButton.disabled) return;
      await uninstallLocalPlugin(Number(localUninstallButton.dataset.localUninstall));
      return;
    }
    const customRemoveButton = target.closest("[data-custom-remove]");
    if (customRemoveButton) {
      if (customRemoveButton.disabled) return;
      await removeCustomPlugin(Number(customRemoveButton.dataset.customRemove));
      return;
    }
    const customEditButton = target.closest("[data-custom-edit]");
    if (customEditButton) {
      if (customEditButton.disabled) return;
      openCustomPluginDialog(Number(customEditButton.dataset.customEdit));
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
      const id = Number(adoptButton.dataset.adoptId);
      const path = adoptButton.dataset.adoptPath || "";
      const items = (app.data.adoptable || []).filter((item) => item.id === id && (!path || item.compendiumPath === path));
      openImportDialog(items.length ? items : null);
      return;
    }

    if (target.closest("#importExistingButton")) {
      if (!app.busy) openImportDialog();
      return;
    }

    if (target.closest("#uninstallManagedButton")) {
      if (!app.busy) await uninstallManagedPlugins(app.installedSelected.size ? Array.from(app.installedSelected) : null);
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
      const customIds = (app.data?.customCatalog || []).filter((entry) => entry.managedByApp && entry.status === "updateAvailable").map((entry) => entry.id);
      if (ids.length) await runInstall(ids, { force: false });
      for (const id of customIds) { if (!app.busy) await installCustomPlugin(id); }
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
      renderCatalog();
      return;
    }
    const pageNav = target.closest("[data-page-nav]");
    if (pageNav) {
      app.catalog.page += Number(pageNav.dataset.pageNav) || 0;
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
    $("addCustomPluginButton").addEventListener("click", () => openCustomPluginDialog());
    $("customPluginCancel").addEventListener("click", () => $("customPluginDialog").close());
    $("customPluginForm").addEventListener("submit", (event) => { void submitCustomPlugin(event); });
    $("customLoadReleasesButton").addEventListener("click", () => { void loadCustomReleases(); });
    $("customRepository").addEventListener("change", () => { void loadCustomReleases(); });
    $("customAssetPattern").addEventListener("change", () => { void loadCustomReleases(); });
    $("customIncludePrereleases").addEventListener("change", () => populateCustomReleaseOptions($("customReleaseTag").value));
    $("customPluginDialog").addEventListener("click", (event) => {
      if (event.target === $("customPluginDialog")) $("customPluginDialog").close();
    });
    $("localZipDropzone").addEventListener("click", openLocalZipPicker);
    $("localZipDropzone").addEventListener("keydown", (event) => {
      if (event.key === "Enter" || event.key === " ") { event.preventDefault(); openLocalZipPicker(); }
    });
    $("localZipInput").addEventListener("change", (event) => {
      const file = event.target.files?.[0];
      event.target.value = "";
      if (file) void handleLocalZipFile(file);
    });
    $("localZipDropzone").addEventListener("dragover", (event) => {
      event.preventDefault();
      if (!app.busy && !localZipUploading) $("localZipDropzone").classList.add("is-dragover");
    });
    $("localZipDropzone").addEventListener("dragleave", () => $("localZipDropzone").classList.remove("is-dragover"));
    $("localZipDropzone").addEventListener("drop", (event) => {
      event.preventDefault();
      event.stopPropagation();
      $("localZipDropzone").classList.remove("is-dragover");
      const file = event.dataTransfer?.files?.[0];
      if (file) void handleLocalZipFile(file);
    });
    document.addEventListener("dragover", (event) => {
      if ((event.dataTransfer?.types || []).includes("Files")) event.preventDefault();
    });
    document.addEventListener("drop", (event) => {
      if ((event.dataTransfer?.types || []).includes("Files")) event.preventDefault();
    });
    $("localZipForm").addEventListener("submit", (event) => { void submitLocalZip(event); });
    $("localZipCancel").addEventListener("click", () => { void closeLocalZipDialog(); });
    $("localZipDialog").addEventListener("cancel", (event) => {
      event.preventDefault();
      void closeLocalZipDialog();
    });
    $("localZipDialog").addEventListener("click", (event) => {
      if (event.target === $("localZipDialog")) void closeLocalZipDialog();
    });
    $("exportCollectionButton").addEventListener("click", openCollectionExportDialog);
    $("importCollectionButton").addEventListener("click", () => { void openCollectionImportDialog(); });
    $("collectionExportForm").addEventListener("submit", (event) => { void submitCollectionExport(event); });
    $("collectionExportCancel").addEventListener("click", () => $("collectionExportDialog").close());
    $("collectionExportList").addEventListener("change", updateCollectionExportCount);
    $("collectionExportDialog").addEventListener("click", (event) => {
      if (event.target === $("collectionExportDialog")) $("collectionExportDialog").close();
    });
    $("collectionImportForm").addEventListener("submit", (event) => { void submitCollectionImport(event); });
    $("collectionImportCancel").addEventListener("click", () => { void closeCollectionImportDialog(); });
    $("collectionImportList").addEventListener("change", updateCollectionImportCount);
    $("collectionImportDialog").addEventListener("cancel", (event) => {
      event.preventDefault();
      void closeCollectionImportDialog();
    });
    $("collectionImportDialog").addEventListener("click", (event) => {
      if (event.target === $("collectionImportDialog")) void closeCollectionImportDialog();
    });
    $("refreshCustomCatalogButton").addEventListener("click", () => { void refreshCustomCatalog(); });
    $("exportCustomCatalogButton").addEventListener("click", () => { void exportCustomCatalog(); });
    $("importCustomCatalogButton").addEventListener("click", () => { void importCustomCatalog(); });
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
      const entry = entryById(id);
      if (checkbox.checked) {
        if (!isSelectable(entry)) return;
        const mode = selectionMode();
        if (mode && mode !== entryMode(entry)) { checkbox.checked = false; return; }
        app.catalog.selected.add(id);
      } else app.catalog.selected.delete(id);
      preserveScroll(renderCatalog);
    });
    $("selectPageCheckbox").addEventListener("change", (event) => {
      const checked = event.target.checked;
      const mode = selectionMode() || (app.catalog.status === "all" ? "notInstalled" : "installed");
      const start = (app.catalog.page - 1) * app.catalog.pageSize;
      for (const entry of filteredCatalog().slice(start, start + app.catalog.pageSize)) {
        if (!isSelectable(entry) || entryMode(entry) !== mode) continue;
        if (checked) app.catalog.selected.add(entry.id); else app.catalog.selected.delete(entry.id);
      }
      preserveScroll(renderCatalog);
    });
    $("clearSelection").addEventListener("click", () => { app.catalog.selected.clear(); preserveScroll(renderCatalog); });
    $("bulkInstallButton").addEventListener("click", () => {
      const ids = Array.from(app.catalog.selected);
      if (ids.length) void runInstall(ids, { force: false });
    });
    $("bulkUninstallButton").addEventListener("click", () => {
      const ids = catalog().filter((entry) => app.catalog.selected.has(entry.id) && entry.managedByApp && !isProtectedPlugin(entry.id)).map((entry) => entry.id);
      if (ids.length) void uninstallManagedPlugins(ids);
    });

    $("settingsForm").addEventListener("submit", (event) => { event.preventDefault(); void saveSettings(false); });
    $("saveAndRefreshButton").addEventListener("click", () => { void saveSettings(true); });
    $("browseDirectory").addEventListener("click", () => { void browseDirectory(); });
    $("browseLauncher").addEventListener("click", () => { void browseLauncher(); });
    $("launcherMode").addEventListener("change", handleLauncherModeChange);
    for (const id of ["launcherPath", "launcherArguments", "launcherSteamAppId", "closeAfterLaunch"]) {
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
    $("launcherChoiceDialog").addEventListener("close", () => {
      if (firstRunImportPending) {
        void (async () => {
          showToast(t("import.preparing"), "info", 5000);
          await new Promise((resolve) => window.setTimeout(resolve, 100));
          try {
            // Standalone .plugin recognition needs the official feed (name mapping).
            // Load it before opening the first-run import list on a fresh profile.
            if (!feed()) await refreshFeed({ silent: true });
            if ((app.data?.adoptable || []).length) openImportDialog();
          } finally {
            firstRunImportPending = false;
          }
        })();
      }
    });
    $("installedSort").addEventListener("change", (event) => {
      app.installedSort = event.target.value;
      renderInstalled();
    });
    $("installedList").addEventListener("change", (event) => {
      if (event.target.id === "installedSelectAll") {
        if (event.target.checked) {
          for (const entry of catalog()) if (entry.status !== "notInstalled" && entry.managedByApp && !isProtectedPlugin(entry.id)) app.installedSelected.add(entry.id);
        } else app.installedSelected.clear();
        preserveScroll(renderInstalled);
        return;
      }
      const box = event.target.closest("[data-installed-check-id]");
      if (!box || box.disabled) return;
      const id = Number(box.dataset.installedCheckId);
      if (box.checked) app.installedSelected.add(id); else app.installedSelected.delete(id);
      preserveScroll(renderInstalled);
    });
    $("importSelectAll").addEventListener("change", (event) => {
      document.querySelectorAll("#importList input[type=checkbox]").forEach((box) => { box.checked = event.target.checked; });
      updateImportSelection();
    });
    $("importList").addEventListener("change", updateImportSelection);
    $("importConfirm").addEventListener("click", () => { void importSelectedPlugins(); });
    $("importLater").addEventListener("click", () => { if (!app.busy) $("importDialog").close(); });
    $("importDialog").addEventListener("cancel", (event) => { if (app.busy) event.preventDefault(); });
    $("resetFeedUrl").addEventListener("click", resetFeedField);
    const onSettingsChanged = (event) => {
      if (!["pluginDirectory", "feedUrl", "languageSelect", "themeSelect", "autoRefreshFeed", "autoRefreshMinutes"].includes(event.target.id)) return;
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
    $("detailDialog").addEventListener("cancel", () => { app.detailId = null; app.detailVersions = { id: null, loading: false, error: "", values: [], selected: "latest" }; });
    $("detailDialog").addEventListener("close", () => { app.detailId = null; app.detailVersions = { id: null, loading: false, error: "", values: [], selected: "latest" }; });
    $("detailDialog").addEventListener("click", (event) => { if (event.target === $("detailDialog")) closeDetail(); });
    $("detailDialog").addEventListener("change", (event) => {
      if (event.target.id !== "detailVersionSelect") return;
      app.detailVersions.selected = event.target.value;
      renderDetail();
    });

    if (window.matchMedia) {
      const media = window.matchMedia("(prefers-color-scheme: dark)");
      const onSchemeChange = () => { if (app.data?.settings?.theme === "system") applyTheme(); };
      if (media.addEventListener) media.addEventListener("change", onSchemeChange);
      else if (media.addListener) media.addListener(onSchemeChange);
    }
  }

  /* ── Startup ───────────────────────────────────────────────────── */
  function signalUiReady() {
    window.requestAnimationFrame(() => window.requestAnimationFrame(() => {
      // Let the frame containing the ready interface reach the compositor before
      // the native splash is removed; otherwise a slow PC can briefly show a blank page.
      window.setTimeout(() => { void invoke("app.ready").catch(() => {}); }, 50);
    }));
  }

  async function init() {
    try {
      bindEvents();
      const data = await invoke("bootstrap");
      app.data = data;
      app.lang = LANG_TAGS[data.settings.language] ? data.settings.language : "en";
      app.settingsDirty = false;
      applyLanguage(app.lang);
      applyTheme();
      syncSettingsForm(true);
      renderAll();
      navigate("overview");
      document.documentElement.classList.add("app-ready");
      signalUiReady();
      if (!data.settings.launcherMode) {
        firstRunImportPending = (data.adoptable || []).length > 0 || !data.feed;
        window.setTimeout(() => openLauncherChoice(), 450);
      }
      if (data.flags?.settingsReset) {
        showToast(t(data.flags.settingsBackupPath ? "toast.settingsReset" : "toast.settingsResetNoBackup"), "warning", 8000);
      }
      if (data.app && data.app.feedBrowserAvailable === false) {
        showToast(t("error.feed.browser_unavailable"), "warning", 8000);
      }
      startPeriodicFeedRefresh();
      window.setTimeout(() => {
        void (async () => {
          while (firstRunImportPending || $("launcherChoiceDialog").open || $("importDialog").open) {
            await new Promise((resolve) => window.setTimeout(resolve, 150));
          }
          await maybeAutoRefreshFeed();
          await ensureRequiredPlugins();
          await checkForUpdates({ force: false, silent: true });
        })();
      }, 650);
    } catch (error) {
      document.documentElement.classList.add("app-ready");
      $("heroMount").innerHTML = `<section class="hero hero-neutral"><div class="hero-copy">
        <div class="hero-eyebrow">${icon("alert")}<span>${esc(t("app.title"))}</span></div>
        <h2>${esc(t("toast.operationFailed"))}</h2>
        <p>${esc(translateError(error))}</p>
      </div></section>`;
      showToast(translateError(error), "error", 9000);
      signalUiReady();
    }
  }

  init();
})();
