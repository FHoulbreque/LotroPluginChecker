using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using LotroPluginChecker.Core;
using LotroPluginChecker.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace LotroPluginChecker;

internal sealed class MainForm : Form
{
    private const string VirtualHost = "app.lotrochecker.local";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly AppPaths _paths;
    private readonly SettingsStore _settingsStore;
    private readonly FeedCacheStore _feedCacheStore;
    private readonly ManifestStore _manifestStore;
    private readonly InstalledPluginScanner _scanner = new();
    private readonly AddonDownloader _downloader;
    private readonly PluginInstallService _installService;
    private readonly GitHubUpdateService _updateService;
    private readonly ProfileBackupService _profileBackupService;
    private readonly DownloadCacheService _downloadCacheService;
    private readonly CustomCatalogService _customCatalogService;
    private readonly CancellationTokenSource _lifetime = new();

    private readonly WebView2 _ui = new() { Dock = DockStyle.Fill };
    private readonly Panel _authPanel = new() { Dock = DockStyle.Fill, Visible = true };
    private readonly Panel _authHeader = new() { Dock = DockStyle.Top, Height = 104, Padding = new Padding(20, 12, 20, 12) };
    private readonly Label _authLabel = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.FromArgb(243, 236, 220) };
    private readonly Button _authCancel = new() { Dock = DockStyle.Right, Width = 140, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(40, 59, 49), ForeColor = Color.FromArgb(246, 239, 221) };
    private readonly WebView2 _feedBrowser = new() { Dock = DockStyle.Fill };
    private readonly BufferedPanel _startupSplash = new() { Dock = DockStyle.Fill, BackColor = Color.FromArgb(11, 21, 17) };
    private readonly System.Windows.Forms.Timer _splashTimer = new() { Interval = 33 };
    private float _splashAngle;

    private CoreWebView2Environment? _environment;
    private WebView2FeedClient? _feedClient;
    private string? _feedBrowserInitializationError;
    private string _browserVersion = "";
    private AppSettings _settings = new();
    private FeedSnapshot? _feed;
    private bool _feedFromCache;
    private IReadOnlyList<string> _feedWarnings = Array.Empty<string>();
    private BrowserSession? _session;
    private InstalledScanResult _scan = new(Array.Empty<InstalledPluginInfo>(), Array.Empty<ScanIssue>());
    private bool _fetching;
    private bool _installing;
    private bool _profileBusy;
    private CancellationTokenSource? _fetchCts;
    private bool _settingsReset;
    private string? _settingsBackupPath;

    public MainForm(AppPaths paths)
    {
        _paths = paths;
        _settingsStore = new SettingsStore(paths.SettingsFile);
        _feedCacheStore = new FeedCacheStore(paths.FeedCacheFile, paths.FeedCacheMetadataFile);
        _manifestStore = new ManifestStore(paths.ManifestsDirectory);
        _downloader = new AddonDownloader();
        _installService = new PluginInstallService(paths, _downloader);
        _updateService = new GitHubUpdateService(paths.UpdateCacheFile);
        _profileBackupService = new ProfileBackupService(paths.ProfileBackupsDirectory, CurrentVersion);
        _downloadCacheService = new DownloadCacheService(paths.DownloadsDirectory);
        _customCatalogService = new CustomCatalogService(paths.CustomCatalogFile, paths.CustomCatalogCacheFile);

        Text = "LOTRO Plugin Checker";
        Width = 1380;
        Height = 880;
        MinimumSize = new Size(1040, 680);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(16, 24, 20);
        AutoScaleMode = AutoScaleMode.Dpi;
        KeyPreview = false;
        try
        {
            var executableIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            if (executableIcon is not null) Icon = executableIcon;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException)
        {
            // The window still works with the default icon.
        }

        _ui.DefaultBackgroundColor = Color.FromArgb(18, 24, 21);
        _feedBrowser.DefaultBackgroundColor = Color.FromArgb(16, 24, 20);
        _startupSplash.Paint += OnStartupSplashPaint;
        _splashTimer.Tick += (_, _) =>
        {
            _splashAngle = (_splashAngle + 3.2f) % 360f;
            if (!_startupSplash.Visible) return;
            var centerX = _startupSplash.ClientSize.Width / 2;
            var centerY = _startupSplash.ClientSize.Height / 2 - 30;
            _startupSplash.Invalidate(new Rectangle(centerX - 72, centerY - 72, 144, 144));
        };

        _authPanel.BackColor = Color.FromArgb(16, 24, 20);
        _authHeader.BackColor = Color.FromArgb(82, 57, 20);
        _authLabel.ForeColor = Color.FromArgb(255, 235, 184);
        _authLabel.Font = new Font("Segoe UI", 10.5f, FontStyle.Regular);
        _authLabel.Text = "Connexion à LOTRO Interface…";
        _authCancel.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        _authCancel.Text = "Annuler";
        _authCancel.FlatAppearance.BorderColor = Color.FromArgb(88, 110, 96);
        _authCancel.Cursor = Cursors.Hand;
        _authCancel.Click += (_, _) => _fetchCts?.Cancel();
        _authHeader.Controls.Add(_authLabel);
        _authHeader.Controls.Add(_authCancel);
        _authPanel.Controls.Add(_feedBrowser);
        _authPanel.Controls.Add(_authHeader);

        Controls.Add(_ui);
        Controls.Add(_authPanel);
        _authPanel.BringToFront(); // keep the helper browser visible while both WebView2 controls initialise
        Controls.Add(_startupSplash);
        _startupSplash.BringToFront();

        Shown += async (_, _) =>
        {
            _splashTimer.Start();
            await InitializeAsync();
        };
        FormClosing += (_, _) =>
        {
            try { _lifetime.Cancel(); }
            catch (ObjectDisposedException) { }
            try { _fetchCts?.Cancel(); }
            catch (ObjectDisposedException) { }
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _downloader.Dispose();
            _updateService.Dispose();
            _customCatalogService.Dispose();
            _splashTimer.Stop();
            _splashTimer.Dispose();
            _fetchCts?.Dispose();
            _lifetime.Dispose();
        }
        base.Dispose(disposing);
    }

    private void OnStartupSplashPaint(object? sender, PaintEventArgs e)
    {
        var graphics = e.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        var width = _startupSplash.ClientSize.Width;
        var height = _startupSplash.ClientSize.Height;
        using (var background = new LinearGradientBrush(
                   new Rectangle(0, 0, Math.Max(1, width), Math.Max(1, height)),
                   Color.FromArgb(20, 37, 29), Color.FromArgb(11, 21, 17), 155f))
            graphics.FillRectangle(background, 0, 0, width, height);
        var centerX = width / 2f;
        var centerY = height / 2f - 30f;
        using (var glow = new SolidBrush(Color.FromArgb(18, 216, 170, 79)))
            graphics.FillEllipse(glow, centerX - 170, centerY - 190, 340, 340);
        using (var halo = new Pen(Color.FromArgb(56, 241, 206, 131), 1.2f))
            graphics.DrawEllipse(halo, centerX - 62, centerY - 62, 124, 124);
        using (var ring = new Pen(Color.FromArgb(225, 216, 170, 79), 3.2f)
               {
                   StartCap = LineCap.Round,
                   EndCap = LineCap.Round,
               })
            graphics.DrawArc(ring, centerX - 52, centerY - 52, 104, 104, _splashAngle, 92f);
        using var titleFont = new Font("Palatino Linotype", 24f, FontStyle.Bold);
        using var titleBrush = new SolidBrush(Color.FromArgb(241, 219, 167));
        const string title = "LOTRO Plugin Checker";
        var titleSize = graphics.MeasureString(title, titleFont);
        graphics.DrawString(title, titleFont, titleBrush, (width - titleSize.Width) / 2f, centerY + 78f);
        using var subtitleFont = new Font("Segoe UI", 10f, FontStyle.Regular);
        using var subtitleBrush = new SolidBrush(Color.FromArgb(167, 185, 174));
        const string subtitle = "Chargement…";
        var subtitleSize = graphics.MeasureString(subtitle, subtitleFont);
        graphics.DrawString(subtitle, subtitleFont, subtitleBrush, (width - subtitleSize.Width) / 2f, centerY + 122f);
    }

    private async Task InitializeAsync()
    {
        try
        {
            var fallbackDirectory = PluginDirectoryLocator.GetFallbackDirectory();
            var loaded = await _settingsStore.LoadAsync(fallbackDirectory);
            _settingsReset = loaded.ResetFromCorruptFile;
            _settingsBackupPath = loaded.BackupPath;
            try
            {
                _settings = SettingsValidator.NormalizeAndValidate(loaded.Settings);
            }
            catch (AppException)
            {
                _settings = new AppSettings
                {
                    PluginDirectory = fallbackDirectory,
                    FeedUrl = AppSettings.DefaultFeedUrl,
                    Language = SettingsValidator.DetectDefaultLanguage(),
                    Theme = "system",
                };
                _settingsReset = true;
            }

            _feed = await _feedCacheStore.LoadAsync(_settings.FeedUrl);
            _feedFromCache = _feed is not null;

            Directory.CreateDirectory(_paths.WebView2ProfileDirectory);
            _environment = await CoreWebView2Environment.CreateAsync(null, _paths.WebView2ProfileDirectory);
            _browserVersion = _environment.BrowserVersionString;

            await _ui.EnsureCoreWebView2Async(_environment);
            ConfigureUiWebView(_ui.CoreWebView2);

            try
            {
                await EnsureFeedClientAsync();
            }
            catch (Exception ex)
            {
                _feedBrowserInitializationError = $"{ex.GetType().Name}: {ex.Message}";
                Log($"Feed browser initialisation failed: {ex}");
            }

            _ui.BringToFront();
            _startupSplash.BringToFront();
            _ui.CoreWebView2.Navigate($"https://{VirtualHost}/index.html");
        }
        catch (Exception ex)
        {
            Log($"Initialisation failed: {ex}");
            var language = _settings.Language;
            var message = ex is WebView2RuntimeNotFoundException
                ? NativeText.Get(language, "webview.missing")
                : NativeText.Get(language, "webview.init_failed") + "\n\n" + ex.Message;
            MessageBox.Show(this, message, "LOTRO Plugin Checker", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
        }
    }

    private void ConfigureUiWebView(CoreWebView2 core)
    {
        var settings = core.Settings;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreDevToolsEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsZoomControlEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsBuiltInErrorPageEnabled = true;

        core.AddWebResourceRequestedFilter($"https://{VirtualHost}/*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += OnUiWebResourceRequested;
        core.WebMessageReceived += OnWebMessageReceived;
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            TryOpenExternal(e.Uri);
        };
        core.NavigationCompleted += (_, args) =>
        {
            if (!args.IsSuccess) Log($"UI navigation failed: {args.WebErrorStatus}");
            HideStartupSplash();
        };
    }

    private void OnUiWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (_ui.CoreWebView2 is not { } core) return;
        try
        {
            var uri = new Uri(e.Request.Uri);
            if (!uri.Host.Equals(VirtualHost, StringComparison.OrdinalIgnoreCase))
                return;
            var path = Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/');
            if (WebAssetStore.TryGet(path, out var asset))
            {
                var stream = new MemoryStream(asset.Content, writable: false);
                e.Response = core.Environment.CreateWebResourceResponse(
                    stream, 200, "OK", $"Content-Type: {asset.ContentType}\r\nCache-Control: no-store");
                return;
            }
            e.Response = core.Environment.CreateWebResourceResponse(
                new MemoryStream(), 404, "Not Found", "Content-Type: text/plain; charset=utf-8");
        }
        catch (Exception ex) when (ex is UriFormatException or ArgumentException or InvalidOperationException)
        {
            Log($"Embedded web asset request failed: {ex.Message}");
        }
    }

    private async Task EnsureFeedClientAsync()
    {
        if (_feedClient is not null) return;
        if (_environment is null || _feedBrowserInitializationError is not null)
            throw new AppException("feed.browser_unavailable", new { detail = _feedBrowserInitializationError });

        await _feedBrowser.EnsureCoreWebView2Async(_environment);
        var core = _feedBrowser.CoreWebView2;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.NewWindowRequested += (_, e) => e.Handled = true;

        _feedClient = new WebView2FeedClient(core, line => Log("feed browser: " + line));
        _feedClient.InteractionRequested += OnFeedInteractionRequested;
    }

    private void OnFeedInteractionRequested()
    {
        if (IsDisposed) return;
        void ShowOverlay()
        {
            _authLabel.Text = NativeText.Get(_settings.Language, "auth.waiting");
            _authCancel.Text = NativeText.Get(_settings.Language, "common.cancel");
            _authPanel.Visible = true;
            _authPanel.BringToFront();
        }
        if (InvokeRequired) BeginInvoke(ShowOverlay);
        else ShowOverlay();
    }

    private void HideAuthOverlay()
    {
        if (IsDisposed) return;
        _authPanel.Visible = false;
        _ui.BringToFront();
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var document = JsonDocument.Parse(e.WebMessageAsJson);
            var root = document.RootElement;
            if (!root.TryGetProperty("kind", out var kind) || kind.GetString() != "request") return;
            if (!root.TryGetProperty("id", out var idElement) || !idElement.TryGetInt32(out var id)) return;
            if (!root.TryGetProperty("type", out var typeElement)) return;
            var type = typeElement.GetString() ?? "";
            var payload = root.TryGetProperty("payload", out var payloadElement)
                ? payloadElement.Clone()
                : default;
            _ = HandleRequestAsync(id, type, payload);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ObjectDisposedException)
        {
            Log($"Web message error: {ex.Message}");
        }
    }

    private void HideStartupSplash()
    {
        if (IsDisposed) return;
        void Hide()
        {
            if (!_startupSplash.Visible) return;
            _splashTimer.Stop();
            _startupSplash.Visible = false;
            _ui.BringToFront();
        }
        if (InvokeRequired) BeginInvoke(Hide);
        else Hide();
    }

    private async Task HandleRequestAsync(int id, string type, JsonElement payload)
    {
        try
        {
            object? data = type switch
            {
                "bootstrap" => await BuildStateAsync(_lifetime.Token),
                "state.get" or "installed.rescan" => await BuildStateAsync(_lifetime.Token),
                "settings.save" => await SaveSettingsAsync(payload),
        "directory.choose" => ChooseDirectory(payload),
        "launcher.browse" => ChooseLauncherFile(payload),
                "directory.create" => await CreateConfiguredDirectoryAsync(payload),
                "directory.open" => OpenFolder(payload),
                "app.openExternal" => OpenExternal(payload),
                "feed.refresh" => await RefreshFeedAsync(),
        "operations.install" => await InstallAsync(payload),
        "operations.adopt" => await AdoptAsync(payload),
                "operations.uninstall" => await UninstallAsync(payload),
            "backups.create" => await CreateProfileBackupAsync(),
            "backups.restore" => await RestoreProfileBackupAsync(payload),
            "backups.delete" => await DeleteProfileBackupAsync(payload),
            "backups.cachePurge" => await PurgeDownloadCacheAsync(),
            "backups.cacheDelete" => await DeleteDownloadCacheEntryAsync(payload),
            "custom.add" => await AddCustomPluginAsync(payload),
            "custom.update" => await UpdateCustomPluginAsync(payload),
            "custom.remove" => await RemoveCustomPluginAsync(payload),
            "custom.refresh" => await RefreshCustomPluginsAsync(),
            "custom.releases" => await ListCustomReleasesAsync(payload),
            "custom.install" => await InstallCustomPluginAsync(payload),
            "custom.export" => ExportCustomCatalog(),
            "custom.import" => await ImportCustomCatalogAsync(),
                "updates.check" => await CheckUpdatesAsync(payload),
                "launcher.launch" => await LaunchAsync(),
                _ => throw new AppException("bridge.unknown_command", new { type }),
            };
            await PostResponseAsync(id, data, null);
        }
        catch (OperationCanceledException)
        {
            await PostResponseAsync(id, null, new AppException("operation.cancelled"));
        }
        catch (AppException ex)
        {
            await PostResponseAsync(id, null, ex);
        }
        catch (Exception ex)
        {
            Log($"Request {type} failed: {ex}");
            await PostResponseAsync(id, null, new AppException("error.unexpected", new { message = ex.Message }));
        }
    }

    private async Task PostResponseAsync(int id, object? data, AppException? error)
    {
        if (IsDisposed || _ui.IsDisposed || _ui.CoreWebView2 is null) return;
        object envelope = error is null
            ? new { kind = "response", id, ok = true, data }
            : new { kind = "response", id, ok = false, error = new { code = error.Code, details = error.Details, message = error.Message } };
        try
        {
            _ui.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(envelope, JsonOptions));
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException or InvalidOperationException)
        {
            Log($"PostResponse failed: {ex.Message}");
        }
        await Task.CompletedTask;
    }

    private void PostEvent(string type, object data)
    {
        if (IsDisposed || _ui.IsDisposed || _ui.CoreWebView2 is null) return;
        try
        {
            _ui.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { kind = "event", type, data }, JsonOptions));
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException or InvalidOperationException)
        {
            // Event delivery is best effort; the final command response still carries the result.
        }
    }

    private async Task<object> SaveSettingsAsync(JsonElement payload)
    {
        var input = payload.Deserialize<AppSettings>(JsonOptions)
            ?? throw new AppException("settings.invalid_payload");
        var normalized = SettingsValidator.NormalizeAndValidate(input);
        var urlChanged = !string.Equals(normalized.FeedUrl, _settings.FeedUrl, StringComparison.Ordinal);
        var directoryChanged = !string.Equals(normalized.PluginDirectory, _settings.PluginDirectory, StringComparison.OrdinalIgnoreCase);
        await _settingsStore.SaveAsync(normalized, _lifetime.Token);
        _settings = normalized;
        _settingsReset = false;
        _settingsBackupPath = null;
        if (urlChanged)
        {
            _feed = await _feedCacheStore.LoadAsync(_settings.FeedUrl, _lifetime.Token);
            _feedFromCache = _feed is not null;
            _feedWarnings = Array.Empty<string>();
            _session = null;
        }
        if (urlChanged || directoryChanged)
            _feedWarnings = Array.Empty<string>();

        var state = await BuildStateAsync(_lifetime.Token);
        return new { state, language = _settings.Language, theme = _settings.Theme };
    }

    private object ChooseDirectory(JsonElement payload)
    {
        string? current = null;
        if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("current", out var cur) &&
            cur.ValueKind == JsonValueKind.String)
            current = cur.GetString();
        var initial = _settings.PluginDirectory;
        if (!string.IsNullOrWhiteSpace(current) && Directory.Exists(current)) initial = current;
        if (!Directory.Exists(initial))
        {
            var parent = Path.GetDirectoryName(initial);
            initial = Directory.Exists(parent) ? parent! : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        }

        using var dialog = new FolderBrowserDialog
        {
            Description = NativeText.Get(_settings.Language, "folderPicker.description"),
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true,
            InitialDirectory = initial,
        };
        return dialog.ShowDialog(this) == DialogResult.OK
            ? new { path = (string?)dialog.SelectedPath }
            : new { path = (string?)null };
    }

    private object ChooseLauncherFile(JsonElement payload)
    {
        string? current = null;
        if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("current", out var cur) &&
            cur.ValueKind == JsonValueKind.String)
            current = cur.GetString();
        var initial = "";
        if (!string.IsNullOrWhiteSpace(current))
        {
            if (File.Exists(current)) initial = Path.GetDirectoryName(current) ?? "";
            else if (Directory.Exists(current)) initial = current;
        }
        using var dialog = new OpenFileDialog
        {
            Title = NativeText.Get(_settings.Language, "launcher.chooseTitle"),
            Filter = "Executables (*.exe)|*.exe|Tous les fichiers (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
            InitialDirectory = Directory.Exists(initial) ? initial : "",
        };
        return dialog.ShowDialog(this) == DialogResult.OK
            ? new { path = (string?)dialog.FileName }
            : new { path = (string?)null };
    }

    private async Task<object> CreateConfiguredDirectoryAsync(JsonElement payload)
    {
        string? candidate = null;
        if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("path", out var p) &&
            p.ValueKind == JsonValueKind.String)
            candidate = p.GetString();
        candidate ??= _settings.PluginDirectory;
        if (string.IsNullOrWhiteSpace(candidate) || !Path.IsPathFullyQualified(candidate))
            throw new AppException("settings.directory_not_absolute");
        var full = Path.GetFullPath(candidate);
        if (File.Exists(full))
            throw new AppException("settings.directory_is_file", new { path = full });
        var root = Path.GetPathRoot(full);
        if (!string.IsNullOrEmpty(root) &&
            string.Equals(Path.TrimEndingDirectorySeparator(full), Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase))
            throw new AppException("settings.directory_must_not_be_root");
        Directory.CreateDirectory(full);
        return await BuildStateAsync(_lifetime.Token);
    }

    private object OpenFolder(JsonElement payload)
    {
        var key = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("key", out var k)
            ? k.GetString() ?? ""
            : "";
        var path = key switch
        {
            "plugin" => _settings.PluginDirectory,
            "backups" => _paths.BackupsDirectory,
            "profiles" => _paths.ProfileBackupsDirectory,
            "downloads" => _paths.DownloadsDirectory,
            "data" => _paths.DataDirectory,
            _ => throw new AppException("folder.unknown_key", new { key }),
        };
        if (!Directory.Exists(path))
            throw new AppException("directory.missing", new { path });
        Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        return new { opened = true };
    }

    private object OpenExternal(JsonElement payload)
    {
        var url = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("url", out var u)
            ? u.GetString() ?? ""
            : "";
        Log($"External link requested: {url}");
        if (!TryOpenExternal(url))
            throw new AppException("open_external.failed", new { url });
        return new { opened = true };
    }

    private static bool TryOpenExternal(string? raw)
    {
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)) return false;
        try
        {
            using var process = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{uri.AbsoluteUri}\"") { UseShellExecute = false });
            if (process is not null) return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        try
        {
            using var process = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            return process is not null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
    }

    private async Task<object> RefreshFeedAsync()
    {
        if (_fetching || _installing) throw new AppException("busy");
        _fetching = true;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _fetchCts = cts;
        try
        {
            var uri = new Uri(_settings.FeedUrl);
            var client = await GetFeedClientOrThrowAsync();
            var result = await client.FetchAsync(uri, cts.Token);
            var parsed = FeedXmlParser.Parse(result.Xml);
            var snapshot = new FeedSnapshot(uri.AbsoluteUri, DateTimeOffset.UtcNow, parsed.Items);
            await _feedCacheStore.SaveAsync(snapshot, result.Xml, cts.Token);
            _feed = snapshot;
            _feedFromCache = false;
            _feedWarnings = parsed.Warnings;
            _session = new BrowserSession(result.UserAgent, new CookieJar(result.Cookies));
            Log($"Feed refreshed: {parsed.Items.Count} items, {result.CookieCount} cookies ({result.PartitionedCookieCount} partitioned; CDP={result.CdpCookieCount}, CookieManager={result.CookieManagerCookieCount}).");
            var refreshedCustom = await _customCatalogService.RefreshStaleAsync(
                TimeSpan.FromMinutes(15), 15, cts.Token);
            if (refreshedCustom > 0) Log($"Custom GitHub releases refreshed during catalogue refresh: {refreshedCustom}.");
            return await BuildStateAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            throw new AppException("feed.cancelled");
        }
        finally
        {
            HideAuthOverlay();
            _fetchCts = null;
            _fetching = false;
        }
    }

    private async Task<object> InstallAsync(JsonElement payload)
    {
        if (_installing || _fetching) throw new AppException("busy");
        if (_feed is null) throw new AppException("catalog.not_loaded");
        var ids = new List<int>();
        if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("ids", out var idsElement) &&
            idsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var value in idsElement.EnumerateArray())
                if (value.TryGetInt32(out var id) && id >= 0 && !ids.Contains(id)) ids.Add(id);
        }
        var force = payload.ValueKind == JsonValueKind.Object &&
                    payload.TryGetProperty("force", out var forceElement) &&
                    forceElement.ValueKind == JsonValueKind.True;
        var allowCollisionOverride = payload.ValueKind == JsonValueKind.Object &&
                    payload.TryGetProperty("allowCollisionOverride", out var overrideElement) &&
                    overrideElement.ValueKind == JsonValueKind.True;
        if (ids.Count == 0)
            return new { summary = new InstallSummary(Array.Empty<InstallResult>()), state = await BuildStateAsync(_lifetime.Token) };

        _installing = true;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        try
        {
            var client = await GetFeedClientOrThrowAsync();
            var mergedItems = StaticPluginCatalog.Merge(_feed.Items);
            if (!allowCollisionOverride)
                await ThrowIfOfficialCollisionAsync(ids, mergedItems, cts.Token);
            var warmUpItem = mergedItems.FirstOrDefault(i => ids.Contains(i.Id)) ?? new FeedItem { Id = ids[0] };
            try
            {
                await client.PrepareDownloadSessionAsync(warmUpItem, cts.Token);
            }
            finally
            {
                HideAuthOverlay();
            }
            var session = await client.GetSessionAsync(new Uri(_settings.FeedUrl), cts.Token);
            var progress = new Progress<InstallProgress>(p => PostEvent("install.progress", p));
            var summary = await _installService.InstallAsync(
                _settings.PluginDirectory,
                _feed with { Items = mergedItems },
                ids,
                force,
                session,
                progress,
                cts.Token);
            _session = session;
            Log($"Install finished: installed={summary.InstalledCount}, updated={summary.UpdatedCount}, failed={summary.FailedCount}, skipped={summary.SkippedCount}.");
            foreach (var failure in summary.Results.Where(r => r.Outcome == OperationOutcome.Failed))
                Log($"Install failed: {failure.Name} (#{failure.PluginId}): {failure.MessageCode} {failure.Detail}");
            var state = await BuildStateAsync(cts.Token);
            return new { summary, state };
        }
        finally
        {
            _installing = false;
        }
    }

    private async Task<object> AdoptAsync(JsonElement payload)
    {
        if (_installing || _fetching) throw new AppException("busy");
        if (payload.ValueKind != JsonValueKind.Object ||
            !payload.TryGetProperty("id", out var idElement) || !idElement.TryGetInt32(out var id))
            throw new AppException("adopt.not_found");
        var compendiumPath = payload.TryGetProperty("compendiumPath", out var pathElement) &&
                             pathElement.ValueKind == JsonValueKind.String
            ? NormalizeRelative(pathElement.GetString()) : "";
        var target = _scan.Plugins.FirstOrDefault(p =>
            p.Id == id && p.Source == "compendium" &&
            (compendiumPath.Length == 0 || string.Equals(NormalizeRelative(p.CompendiumRelativePath), compendiumPath, StringComparison.OrdinalIgnoreCase)));
        if (target is null) throw new AppException("adopt.not_found");
        var manifest = await new PluginAdoptionService(_manifestStore).AdoptAsync(
            _settings.PluginDirectory, target, _scan.Plugins, _lifetime.Token);
        Log($"Plugin adopted: {manifest.Name} (id {manifest.PluginId}, {manifest.Files.Count} files).");
        var state = await BuildStateAsync(_lifetime.Token);
        return new { adopted = true, name = manifest.Name, fileCount = manifest.Files.Count, state };
    }

    private static string NormalizeRelative(string? value) => (value ?? "").Replace('\\', '/').Trim().Trim('/');

    private async Task<object> CheckUpdatesAsync(JsonElement payload)
    {
        var force = payload.ValueKind == JsonValueKind.Object &&
                    payload.TryGetProperty("force", out var forceElement) &&
                    forceElement.ValueKind == JsonValueKind.True;
        var result = await _updateService.CheckAsync(CurrentVersion, force, _lifetime.Token);
        return new { update = result };
    }

    private async Task<object> LaunchAsync()
    {
        try
        {
            var candidates = await Task.Run(LauncherResolver.Detect, _lifetime.Token);
            var target = LauncherResolver.Resolve(_settings, candidates);
            var startInfo = new ProcessStartInfo
            {
                FileName = target.FileName,
                UseShellExecute = true,
            };
            if (!string.IsNullOrEmpty(target.Arguments)) startInfo.Arguments = target.Arguments;
            if (!string.IsNullOrEmpty(target.WorkingDirectory)) startInfo.WorkingDirectory = target.WorkingDirectory;
            Process.Start(startInfo);
            Log($"Launcher started: kind={target.Kind}, name={target.DisplayName}.");
            return new { launched = true, kind = target.Kind, displayName = target.DisplayName };
        }
        catch (AppException)
        {
            throw;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            throw new AppException("launcher.launch_failed", new { message = ex.Message }, innerException: ex);
        }
    }

    private async Task<object> UninstallAsync(JsonElement payload)
    {
        if (_installing || _fetching || _profileBusy) throw new AppException("busy");
        if (payload.ValueKind != JsonValueKind.Object ||
            !payload.TryGetProperty("id", out var idElement) ||
            !idElement.TryGetInt32(out var id) || id < 0)
            throw new AppException("uninstall.invalid_id");
        if (StaticPluginCatalog.IsProtectedFromUninstall(id))
            throw new AppException("uninstall.protected");
        _installing = true;
        try
        {
            var result = await _installService.UninstallAsync(_settings.PluginDirectory, id, _lifetime.Token);
            var state = await BuildStateAsync(_lifetime.Token);
            Log($"Uninstall finished: {result.Name} (#{id}), filesRemoved={result.FilesRemoved}.");
            return new { result, state };
        }
        finally
        {
            _installing = false;
        }
    }

    private async Task<object> CreateProfileBackupAsync()
    {
        if (_installing || _fetching || _profileBusy) throw new AppException("busy");
        _profileBusy = true;
        try
        {
            var archive = await _profileBackupService.CreateBackupAsync(
                _settings.PluginDirectory,
                preRestore: false,
                restoredFrom: null,
                _lifetime.Token);
            var state = await BuildStateAsync(_lifetime.Token);
            Log($"Profile backup created: {archive.FileName} ({archive.FileCount} files).");
            return new { archive, state };
        }
        finally
        {
            _profileBusy = false;
        }
    }

    private async Task<object> RestoreProfileBackupAsync(JsonElement payload)
    {
        if (_installing || _fetching || _profileBusy) throw new AppException("busy");
        if (GameProcessDetector.IsGameRunning())
            throw new AppException("game.running");
        var fileName = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("fileName", out var nameElement)
            ? nameElement.GetString() ?? ""
            : "";
        _profileBusy = true;
        try
        {
            var result = await _profileBackupService.RestoreAsync(_settings.PluginDirectory, fileName, _lifetime.Token);
            var state = await BuildStateAsync(_lifetime.Token);
            Log($"Profile backup restored: {fileName} ({result.FilesRestored} files), safety={result.SafetyBackupFileName}.");
            return new { result, state };
        }
        finally
        {
            _profileBusy = false;
        }
    }

    private async Task<object> DeleteProfileBackupAsync(JsonElement payload)
    {
        if (_installing || _fetching || _profileBusy) throw new AppException("busy");
        var fileName = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("fileName", out var nameElement)
            ? nameElement.GetString() ?? ""
            : "";
        _profileBusy = true;
        try
        {
            var deletedFileName = _profileBackupService.DeleteBackup(fileName);
            var state = await BuildStateAsync(_lifetime.Token);
            Log($"Profile backup deleted: {deletedFileName}.");
            return new { deletedFileName, state };
        }
        finally
        {
            _profileBusy = false;
        }
    }

    private async Task<object> PurgeDownloadCacheAsync()
    {
        if (_installing || _fetching || _profileBusy) throw new AppException("busy");
        _profileBusy = true;
        try
        {
            var result = _downloadCacheService.PurgeAll();
            var state = await BuildStateAsync(_lifetime.Token);
            Log($"Download cache purged: {result.RemovedFiles} files, {result.FreedBytes} bytes.");
            return new { result, state };
        }
        finally
        {
            _profileBusy = false;
        }
    }

    private async Task<object> DeleteDownloadCacheEntryAsync(JsonElement payload)
    {
        if (_installing || _fetching || _profileBusy) throw new AppException("busy");
        var archiveFileName = payload.ValueKind == JsonValueKind.Object &&
                              payload.TryGetProperty("archiveFileName", out var nameElement)
            ? nameElement.GetString() ?? ""
            : "";
        _profileBusy = true;
        try
        {
            if (!_downloadCacheService.DeleteEntry(archiveFileName))
                throw new AppException("backup.not_found");
            var state = await BuildStateAsync(_lifetime.Token);
            Log($"Download cache entry deleted: {archiveFileName}.");
            return new { deletedFileName = archiveFileName, state };
        }
        finally
        {
            _profileBusy = false;
        }
    }

    private static string PayloadString(JsonElement payload, string name) =>
        payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private static int PayloadInt(JsonElement payload, string name) =>
        payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(name, out var value) &&
        value.TryGetInt32(out var id) ? id : -1;

    private async Task<object> AddCustomPluginAsync(JsonElement payload)
    {
        if (_installing || _fetching || _profileBusy) throw new AppException("busy");
        _profileBusy = true;
        try
        {
            var includePrereleases = payload.ValueKind == JsonValueKind.Object &&
                payload.TryGetProperty("includePrereleases", out var pre) && pre.ValueKind == JsonValueKind.True;
            var selectedTag = PayloadString(payload, "selectedTag");
            var source = await _customCatalogService.AddSourceAsync(
                PayloadString(payload, "repository"), PayloadString(payload, "displayName"),
                PayloadString(payload, "assetPattern"), includePrereleases, selectedTag, _lifetime.Token);
            var release = await _customCatalogService.RefreshPluginAsync(source, _lifetime.Token);
            Log($"Custom plugin added: {source.Repository} as {CustomCatalogService.EffectiveName(source)} (#{source.Id}); release error={release.ErrorCode}.");
            return new { source = new { id = source.Id, repository = source.Repository, displayName = CustomCatalogService.EffectiveName(source) }, release, state = await BuildStateAsync(_lifetime.Token) };
        }
        finally { _profileBusy = false; }
    }

    private async Task<object> RemoveCustomPluginAsync(JsonElement payload)
    {
        if (_installing || _fetching || _profileBusy) throw new AppException("busy");
        var id = PayloadInt(payload, "id");
        _profileBusy = true;
        try
        {
            var removed = id >= 0 && await _customCatalogService.RemoveSourceAsync(id, _lifetime.Token);
            if (!removed) throw new AppException("custom.not_found");
            Log($"Custom plugin removed from catalogue: #{id}.");
            return new { removed = true, state = await BuildStateAsync(_lifetime.Token) };
        }
        finally { _profileBusy = false; }
    }

    private async Task<object> UpdateCustomPluginAsync(JsonElement payload)
    {
        if (_installing || _fetching || _profileBusy) throw new AppException("busy");
        var id = PayloadInt(payload, "id");
        var includePrereleases = payload.ValueKind == JsonValueKind.Object &&
            payload.TryGetProperty("includePrereleases", out var pre) && pre.ValueKind == JsonValueKind.True;
        var selectedTag = PayloadString(payload, "selectedTag");
        _profileBusy = true;
        try
        {
            var source = await _customCatalogService.UpdateSourceAsync(
                id, PayloadString(payload, "displayName"), PayloadString(payload, "assetPattern"),
                includePrereleases, selectedTag, _lifetime.Token);
            var release = await _customCatalogService.RefreshPluginAsync(source, _lifetime.Token);
            Log($"Custom plugin updated: {source.Repository} as {CustomCatalogService.EffectiveName(source)} (#{source.Id}); release error={release.ErrorCode}.");
            return new { source = new { id = source.Id, repository = source.Repository, displayName = CustomCatalogService.EffectiveName(source) }, release, state = await BuildStateAsync(_lifetime.Token) };
        }
        finally { _profileBusy = false; }
    }

    private async Task<object> RefreshCustomPluginsAsync()
    {
        if (_installing || _fetching || _profileBusy) throw new AppException("busy");
        _profileBusy = true;
        try
        {
            var results = await _customCatalogService.RefreshAllAsync(_lifetime.Token);
            Log($"Custom catalogue refreshed: {results.Count} entries, {results.Count(r => r.ErrorCode is not null)} errors.");
            return new { refreshed = results.Count, errors = results.Count(r => r.ErrorCode is not null), state = await BuildStateAsync(_lifetime.Token) };
        }
        finally { _profileBusy = false; }
    }

    private async Task<object> ListCustomReleasesAsync(JsonElement payload)
    {
        if (_installing || _fetching || _profileBusy) throw new AppException("busy");
        var releases = await _customCatalogService.ListReleaseChoicesAsync(
            PayloadString(payload, "repository"), PayloadString(payload, "assetPattern"), _lifetime.Token);
        return new { releases };
    }

    private async Task<object> InstallCustomPluginAsync(JsonElement payload)
    {
        if (_installing || _fetching || _profileBusy) throw new AppException("busy");
        var id = PayloadInt(payload, "id");
        var source = _customCatalogService.LoadCatalog().Plugins.FirstOrDefault(p => p.Id == id)
            ?? throw new AppException("custom.not_found");
        var cache = _customCatalogService.LoadCache();
        if (!cache.TryGetValue(id, out var release) || string.IsNullOrWhiteSpace(release.AssetUrl) ||
            !string.IsNullOrWhiteSpace(release.ErrorCode) || string.IsNullOrWhiteSpace(release.Version))
            throw new AppException("custom.release_unavailable");
        var name = CustomCatalogService.EffectiveName(source);
        var allowCollisionOverride = payload.ValueKind == JsonValueKind.Object &&
            payload.TryGetProperty("allowCollisionOverride", out var overrideElement) &&
            overrideElement.ValueKind == JsonValueKind.True;
        if (!allowCollisionOverride)
        {
            var official = _feed is null ? null : StaticPluginCatalog.Merge(_feed.Items).FirstOrDefault(i =>
                i.Id < 1_000_000_000 && CustomCatalogService.NameKey(i.Name) == CustomCatalogService.NameKey(name));
            if (official is not null)
            {
                var officialInstalled = _scan.Plugins.Any(p => p.Id == official.Id) ||
                    (await _manifestStore.LoadAllAsync(_lifetime.Token)).ContainsKey(official.Id);
                if (officialInstalled)
                    throw new AppException("custom.collision_installed", new { name, officialId = official.Id });
            }
        }
        var item = new FeedItem
        {
            Id = id, Name = name, Author = source.Repository, Version = release.Version,
            Category = "GitHub", Description = release.ReleaseName, FileName = release.AssetName,
            DownloadUrl = release.AssetUrl, InfoUrl = release.ReleaseUrl, SizeBytes = release.AssetSizeBytes,
            UpdatedAt = release.PublishedAt,
        };
        _installing = true;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        try
        {
            var progress = new Progress<InstallProgress>(p => PostEvent("install.progress", p));
            var session = new BrowserSession("LotroPluginChecker/" + CurrentVersion, CookieJar.Empty);
            var summary = await _installService.InstallAsync(
                _settings.PluginDirectory,
                new FeedSnapshot(release.ReleaseUrl, DateTimeOffset.UtcNow, new[] { item }),
                new[] { id }, false, session, progress, cts.Token);
            foreach (var failure in summary.Results.Where(r => r.Outcome == OperationOutcome.Failed))
                Log($"Custom install failed: {failure.Name} (#{id}): {failure.MessageCode} {failure.Detail}");
            Log($"Custom install finished: {name} (#{id}), installed={summary.InstalledCount}, updated={summary.UpdatedCount}, failed={summary.FailedCount}, skipped={summary.SkippedCount}.");
            return new { summary, state = await BuildStateAsync(cts.Token) };
        }
        finally { _installing = false; }
    }

    private async Task ThrowIfOfficialCollisionAsync(IReadOnlyCollection<int> ids, IReadOnlyList<FeedItem> items, CancellationToken ct)
    {
        var manifests = await _manifestStore.LoadAllAsync(ct);
        var installedCustom = _customCatalogService.LoadCatalog().Plugins
            .Where(p => manifests.ContainsKey(p.Id))
            .Select(p => new { Source = p, Key = CustomCatalogService.NameKey(CustomCatalogService.EffectiveName(p)) })
            .ToList();
        if (installedCustom.Count == 0) return;
        foreach (var id in ids)
        {
            var item = items.FirstOrDefault(i => i.Id == id);
            if (item is null) continue;
            var key = CustomCatalogService.NameKey(item.Name);
            var conflict = installedCustom.FirstOrDefault(c => c.Key == key);
            if (conflict is not null)
                throw new AppException("custom.collision_installed", new { name = CustomCatalogService.EffectiveName(conflict.Source), officialId = item.Id });
        }
    }

    private object ExportCustomCatalog()
    {
        if (_installing || _fetching || _profileBusy) throw new AppException("busy");
        using var dialog = new SaveFileDialog
        {
            Title = "Exporter le catalogue personnalisé",
            Filter = "Catalogue LOTRO Plugin Checker (*.json)|*.json",
            FileName = "LotroPluginChecker-custom-catalogue.json",
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return new { exported = false };
        File.WriteAllText(dialog.FileName, _customCatalogService.ExportJson(), new UTF8Encoding(false));
        Log($"Custom catalogue exported: {dialog.FileName}.");
        return new { exported = true, path = dialog.FileName };
    }

    private async Task<object> ImportCustomCatalogAsync()
    {
        if (_installing || _fetching || _profileBusy) throw new AppException("busy");
        using var dialog = new OpenFileDialog
        {
            Title = "Importer un catalogue personnalisé",
            Filter = "Catalogue LOTRO Plugin Checker (*.json)|*.json|Tous les fichiers|*.*",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return new { imported = false };
        _profileBusy = true;
        try
        {
            var result = await _customCatalogService.ImportJsonAsync(await File.ReadAllTextAsync(dialog.FileName, _lifetime.Token), _lifetime.Token);
            foreach (var source in _customCatalogService.LoadCatalog().Plugins.Where(p => result.AddedIds.Contains(p.Id)))
                await _customCatalogService.RefreshPluginAsync(source, _lifetime.Token);
            Log($"Custom catalogue imported: added={result.Added}, skipped={result.Skipped}, invalid={result.Invalid}.");
            return new { imported = true, result, state = await BuildStateAsync(_lifetime.Token) };
        }
        finally { _profileBusy = false; }
    }

    private async Task<WebView2FeedClient> GetFeedClientOrThrowAsync()
    {
        try
        {
            await EnsureFeedClientAsync();
        }
        catch (Exception ex) when (ex is not AppException)
        {
            throw new AppException("feed.browser_unavailable", new { detail = ex.Message }, innerException: ex);
        }
        return _feedClient ?? throw new AppException("feed.browser_unavailable");
    }

    private async Task<object> BuildStateAsync(CancellationToken cancellationToken)
    {
        _ = _feedWarnings;
        var manifests = await _manifestStore.LoadAllAsync(cancellationToken);
        var directoryExists = Directory.Exists(_settings.PluginDirectory);
        InstalledScanResult scan;
        if (!directoryExists)
        {
            scan = new InstalledScanResult(
                Array.Empty<InstalledPluginInfo>(),
                new[] { new ScanIssue("", "directory.missing", _settings.PluginDirectory) });
        }
        else
        {
            try
            {
                scan = await Task.Run(() => _scanner.Scan(_settings.PluginDirectory, manifests), cancellationToken);
            }
            catch (Exception ex) when (ex is AppException or IOException or UnauthorizedAccessException)
            {
                scan = new InstalledScanResult(
                    Array.Empty<InstalledPluginInfo>(),
                    new[] { new ScanIssue("", ex is AppException app ? app.Code : "directory.unreadable", ex.Message) });
            }
        }
        _scan = scan;
        var allItems = _feed is null ? Array.Empty<FeedItem>() : StaticPluginCatalog.Merge(_feed.Items);
        var officialItems = allItems.Where(i => i.Id < 1_000_000_000).ToList();
        var customSources = _customCatalogService.LoadCatalog().Plugins;
        var customViewsBase = _customCatalogService.GetViews(manifests);
        var customCatalogView = customViewsBase.Select(view =>
        {
            var nameKey = CustomCatalogService.NameKey(view.DisplayName);
            var official = officialItems.FirstOrDefault(i => CustomCatalogService.NameKey(i.Name) == nameKey);
            if (official is null) return view;
            var officialInstalled = manifests.ContainsKey(official.Id) || scan.Plugins.Any(p => p.Id == official.Id);
            return view with
            {
                ConflictPluginId = official.Id, ConflictName = official.Name,
                ConflictInfoUrl = string.IsNullOrWhiteSpace(official.InfoUrl)
                    ? $"https://www.lotrointerface.com/downloads/info{official.Id}" : official.InfoUrl,
                ConflictInstalled = officialInstalled,
                ConflictBothInstalled = officialInstalled && view.ManagedByApp,
            };
        }).ToList();
        var installedCustom = customSources.Where(s => manifests.ContainsKey(s.Id))
            .ToDictionary(s => s.Id, s => CustomCatalogService.NameKey(CustomCatalogService.EffectiveName(s)));
        var officialBlockedByCustom = new Dictionary<int, string>();
        foreach (var official in officialItems)
        {
            var match = customViewsBase.FirstOrDefault(v => installedCustom.TryGetValue(v.Id, out var key) &&
                key == CustomCatalogService.NameKey(official.Name));
            if (match is not null) officialBlockedByCustom[official.Id] = match.DisplayName;
        }
        var adoptable = scan.Plugins
            .Where(p => !p.ManagedByApp && p.Id is >= 0 && p.Source == "compendium" && !string.IsNullOrWhiteSpace(p.CompendiumRelativePath))
            .Select(p => new
            {
                id = p.Id,
                name = p.Name,
                version = p.Version,
                author = p.Author,
                folderPath = p.FolderRelativePath,
                compendiumPath = p.CompendiumRelativePath,
            }).ToList();

        object? feedView = null;
        if (_feed is not null)
        {
            feedView = new
            {
                sourceUrl = _feed.SourceUrl,
                fetchedAt = _feed.FetchedAt,
                itemCount = allItems.Count,
                fromCache = _feedFromCache,
                warningCount = _feedWarnings.Count,
            };
        }

        var catalogView = new List<object>();
        var installedOnly = new List<object>();
        if (_feed is not null)
        {
            foreach (var state in CatalogAnalyzer.Analyze(allItems, scan, manifests))
            {
                var item = state.Item;
                catalogView.Add(new
                {
                    id = item.Id,
                    name = item.Name,
                    author = item.Author,
                    version = item.Version,
                    category = item.Category,
                    description = item.Description,
                    fileName = item.FileName,
                    downloadUrl = item.DownloadUrl,
                    infoUrl = string.IsNullOrWhiteSpace(item.InfoUrl) ? $"https://www.lotrointerface.com/downloads/info{item.Id}" : item.InfoUrl,
                    sizeBytes = item.SizeBytes,
                    updatedAt = item.UpdatedAt,
                    downloads = item.Downloads,
                    status = StatusKey(state.Status),
                    installedVersion = state.PrimaryInstallation?.Version,
                    installations = state.Installations.Select(p => new
                    {
                        name = p.Name,
                        version = p.Version,
                        author = p.Author,
                        folderPath = p.FolderRelativePath,
                        compendiumPath = p.CompendiumRelativePath,
                        source = p.Source,
                        managedByApp = p.ManagedByApp,
                    }).ToList(),
                    managedByApp = state.ManagedByApp,
                    blockedByCustomCollision = officialBlockedByCustom.TryGetValue(item.Id, out var customCollisionName) ? customCollisionName : null,
                });
            }
            var feedIds = allItems.Select(i => i.Id).ToHashSet();
            foreach (var plugin in scan.Plugins.Where(p => p.Id is null || !feedIds.Contains(p.Id.Value)))
            {
                installedOnly.Add(new
                {
                    id = plugin.Id,
                    name = plugin.Name,
                    version = plugin.Version,
                    author = plugin.Author,
                    folderPath = plugin.FolderRelativePath,
                    compendiumPath = plugin.CompendiumRelativePath,
                    source = plugin.Source,
                    managedByApp = plugin.ManagedByApp,
                });
            }
        }

        var detected = PluginDirectoryLocator.FindCandidates(_settings.PluginDirectory)
            .Where(c => c.Exists)
            .Select(c => c.Path)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var version = CurrentVersion;
        var cachedUpdate = await _updateService.LoadCachedAsync(version, cancellationToken);
        var backupsView = await Task.Run(() =>
        {
            var context = _profileBackupService.GetContext(_settings.PluginDirectory);
            _downloadCacheService.PruneExpired();
            return new
            {
                gameDirectory = context.GameDirectory,
                pluginData = context.PluginData,
                layouts = context.Layouts,
                skins = context.Skins,
                archives = _profileBackupService.ListBackups(),
                directory = _paths.ProfileBackupsDirectory,
                downloadCache = _downloadCacheService.ListEntries(),
                downloadCacheDirectory = _paths.DownloadsDirectory,
            };
        }, cancellationToken);
        var launcherCandidates = await Task.Run(LauncherResolver.Detect, cancellationToken);

        return new
        {
            feed = feedView,
            settings = new
            {
                pluginDirectory = _settings.PluginDirectory,
                feedUrl = _settings.FeedUrl,
                language = _settings.Language,
                theme = _settings.Theme,
                autoRefreshFeed = _settings.AutoRefreshFeed,
                autoRefreshMinutes = _settings.AutoRefreshMinutes,
                launcherMode = _settings.LauncherMode,
                launcherPath = _settings.LauncherPath,
                launcherArguments = _settings.LauncherArguments,
                launcherSteamAppId = _settings.LauncherSteamAppId,
            },
            detectedDirectories = detected,
            suggestedDirectory = PluginDirectoryLocator.GetFallbackDirectory(),
            directory = new { path = _settings.PluginDirectory, exists = directoryExists },
            catalog = catalogView,
            installedOnly,
            scanIssues = scan.Issues.Select(i => new { path = i.RelativePath, code = i.Code, detail = i.Detail }).ToList(),
            app = new
            {
                version,
                webView2Version = _browserVersion,
                dataDirectory = _paths.DataDirectory,
                backupsDirectory = _paths.BackupsDirectory,
                feedBrowserAvailable = _feedBrowserInitializationError is null,
                rawFeedCache = _paths.FeedCacheFile,
            },
            update = cachedUpdate,
            backups = backupsView,
            gameRunning = GameProcessDetector.IsGameRunning(),
            launchers = launcherCandidates,
            adoptable,
            customCatalog = customCatalogView,
            flags = new
            {
                settingsReset = _settingsReset,
                settingsBackupPath = _settingsBackupPath,
            },
        };
    }

    private static string StatusKey(CatalogStatus status) => status switch
    {
        CatalogStatus.NotInstalled => "notInstalled",
        CatalogStatus.UpToDate => "upToDate",
        CatalogStatus.UpdateAvailable => "updateAvailable",
        CatalogStatus.LocalNewer => "localNewer",
        CatalogStatus.Different => "different",
        _ => "notInstalled",
    };

    private static string CurrentVersion
    {
        get
        {
            var assembly = Assembly.GetExecutingAssembly();
            var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(informational))
                return informational.Split('+')[0];
            return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        }
    }

    private void Log(string message)
    {
        try
        {
            var line = $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}";
            File.AppendAllText(Path.Combine(_paths.DataDirectory, "app.log"), line);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

internal sealed class BufferedPanel : Panel
{
    public BufferedPanel()
    {
        DoubleBuffered = true;
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw,
            true);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        // The startup splash paints its full background in OnPaint.
    }
}

internal static class NativeText
{
    private static readonly Dictionary<string, Dictionary<string, string>> Texts = new()
    {
        ["fr"] = new()
        {
            ["auth.waiting"] = "Vérification Cloudflare requise\nCochez « Je suis un humain » dans la page ci-dessous, puis suivez les instructions affichées. L’application reprendra automatiquement le téléchargement.",
            ["common.cancel"] = "Annuler",
            ["folderPicker.description"] = "Choisissez le dossier Plugins de LOTRO",
            ["webview.missing"] = "Le WebView2 Runtime de Microsoft Edge est requis.\nInstallez-le depuis https://developer.microsoft.com/microsoft-edge/webview2/ puis relancez l'application.",
            ["webview.init_failed"] = "Impossible d'initialiser l'interface WebView2.",
            ["startup.failure"] = "LOTRO Plugin Checker n’a pas pu démarrer.",
            ["launcher.chooseTitle"] = "Choisir l’exécutable du lanceur",
        },
        ["en"] = new()
        {
            ["auth.waiting"] = "Cloudflare verification required\nTick “I am human” in the page below, then follow the instructions shown. The application will resume the download automatically.",
            ["common.cancel"] = "Cancel",
            ["folderPicker.description"] = "Choose the LOTRO Plugins folder",
            ["webview.missing"] = "The Microsoft Edge WebView2 Runtime is required.\nInstall it from https://developer.microsoft.com/microsoft-edge/webview2/ and start the app again.",
            ["webview.init_failed"] = "The WebView2 interface could not be initialised.",
            ["startup.failure"] = "LOTRO Plugin Checker could not start.",
            ["launcher.chooseTitle"] = "Choose a launcher executable",
        },
        ["de"] = new()
        {
            ["auth.waiting"] = "Cloudflare-Prüfung erforderlich\nKreuzen Sie unten auf der Seite „Ich bin ein Mensch“ an und folgen Sie den angezeigten Anweisungen. Die Anwendung setzt den Download automatisch fort.",
            ["common.cancel"] = "Abbrechen",
            ["folderPicker.description"] = "Wählen Sie den LOTRO-Ordner „Plugins“",
            ["webview.missing"] = "Die Microsoft Edge WebView2 Runtime ist erforderlich.\nInstallieren Sie sie von https://developer.microsoft.com/microsoft-edge/webview2/ und starten Sie die App erneut.",
            ["webview.init_failed"] = "Die WebView2-Oberfläche konnte nicht initialisiert werden.",
            ["startup.failure"] = "LOTRO Plugin Checker konnte nicht gestartet werden.",
            ["launcher.chooseTitle"] = "Launcher-Programm auswählen",
        },
        ["es"] = new()
        {
            ["auth.waiting"] = "Se requiere verificación de Cloudflare\nMarque «Soy humano» en la página de abajo y siga las instrucciones mostradas. La aplicación reanudará la descarga automáticamente.",
            ["common.cancel"] = "Cancelar",
            ["folderPicker.description"] = "Elige la carpeta Plugins de LOTRO",
            ["webview.missing"] = "Se requiere Microsoft Edge WebView2 Runtime.\nInstálalo desde https://developer.microsoft.com/microsoft-edge/webview2/ y vuelve a iniciar la aplicación.",
            ["webview.init_failed"] = "No se pudo inicializar la interfaz WebView2.",
            ["startup.failure"] = "LOTRO Plugin Checker no pudo iniciarse.",
            ["launcher.chooseTitle"] = "Elegir el ejecutable del lanzador",
        },
        ["it"] = new()
        {
            ["auth.waiting"] = "Verifica Cloudflare richiesta\nSpunta «Sono umano» nella pagina sottostante e segui le istruzioni mostrate. L’applicazione riprenderà automaticamente il download.",
            ["common.cancel"] = "Annulla",
            ["folderPicker.description"] = "Scegli la cartella Plugins di LOTRO",
            ["webview.missing"] = "È necessario Microsoft Edge WebView2 Runtime.\nInstallalo da https://developer.microsoft.com/microsoft-edge/webview2/ e avvia di nuovo l’applicazione.",
            ["webview.init_failed"] = "Impossibile inizializzare l’interfaccia WebView2.",
            ["startup.failure"] = "Impossibile avviare LOTRO Plugin Checker.",
            ["launcher.chooseTitle"] = "Scegli l’eseguibile del launcher",
        },
    };

    public static string Get(string? language, string key)
    {
        var lang = SettingsValidator.IsSupportedLanguage(language) ? language! : "en";
        return Texts[lang].TryGetValue(key, out var value) ? value : key;
    }
}
