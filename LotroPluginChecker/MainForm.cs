using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LotroPluginChecker.Core;
using LotroPluginChecker.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace LotroPluginChecker;

internal sealed class MainForm : Form
{
    private const string VirtualHost = "app.lotrochecker.local";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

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
    private readonly PluginUpdateJournal _updateJournal;
    private readonly CustomCatalogService _customCatalogService;
    private readonly LocalPluginService _localPluginService;
    private readonly PluginCollectionService _collectionService = new();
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
    private Image? _splashLogo;
    private const int MinimumSplashMilliseconds = 1100;
    private long _splashStartedAt;
    private bool _splashHideScheduled;

    private CoreWebView2Environment? _environment;
    private WebView2FeedClient? _feedClient;
    private string? _feedBrowserInitializationError;
    private string _browserVersion = "";
    private AppSettings _settings = new();
    private FeedSnapshot? _feed;
    private readonly Dictionary<int, IReadOnlyList<PluginVersionChoice>> _pluginVersions = new();
    private bool _feedFromCache;
    private IReadOnlyList<string> _feedWarnings = Array.Empty<string>();
    private BrowserSession? _session;
    private InstalledScanResult _scan = new(Array.Empty<InstalledPluginInfo>(), Array.Empty<ScanIssue>());
    private bool _fetching;
    private bool _installing;
    private bool _profileBusy;
    private CancellationTokenSource? _fetchCts;
    private CancellationTokenSource? _installCts;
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
        _profileBackupService = new ProfileBackupService(paths.ProfileBackupsDirectory, CurrentVersion, paths);
        _downloadCacheService = new DownloadCacheService(paths.DownloadsDirectory);
        _updateJournal = new PluginUpdateJournal(paths.UpdateJournalFile);
        _customCatalogService = new CustomCatalogService(paths.CustomCatalogFile, paths.CustomCatalogCacheFile);
        _localPluginService = new LocalPluginService(paths);
        if (WebAssetStore.TryGet("assets/app.png", out var splashLogoAsset))
        {
            try
            {
                using var stream = new MemoryStream(splashLogoAsset.Content);
                using var image = Image.FromStream(stream);
                _splashLogo = new Bitmap(image);
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or OutOfMemoryException)
            {
                // The splash stays usable with the drawn emblem if the image cannot be decoded.
            }
        }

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

        _ui.DefaultBackgroundColor = Color.FromArgb(11, 21, 17);
        _feedBrowser.DefaultBackgroundColor = Color.FromArgb(11, 21, 17);
        _startupSplash.Paint += OnStartupSplashPaint;
        _splashTimer.Tick += (_, _) =>
        {
            _splashAngle = (_splashAngle + 2.4f) % 360f;
            if (!_startupSplash.Visible) return;
            _startupSplash.Invalidate();
        };

        _authPanel.BackColor = Color.FromArgb(11, 21, 17);
        _authHeader.BackColor = Color.FromArgb(82, 57, 20);
        _authLabel.ForeColor = Color.FromArgb(255, 235, 184);
        _authLabel.Font = new Font("Segoe UI", 10.5f, FontStyle.Regular);
        _authLabel.Text = "Connexion à LOTRO Interface…";
        _authCancel.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        _authCancel.Text = "Annuler";
        _authCancel.FlatAppearance.BorderColor = Color.FromArgb(88, 110, 96);
        _authCancel.Cursor = Cursors.Hand;
        _authCancel.Click += (_, _) =>
        {
            _fetchCts?.Cancel();
            _installCts?.Cancel();
        };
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
            _splashStartedAt = Environment.TickCount64;
            _splashTimer.Start();
            await InitializeAsync();
        };
        FormClosing += (_, _) =>
        {
            try { _lifetime.Cancel(); }
            catch (ObjectDisposedException) { }
            try { _fetchCts?.Cancel(); }
            catch (ObjectDisposedException) { }
            try { _installCts?.Cancel(); }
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
            _splashLogo?.Dispose();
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
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.CompositingQuality = CompositingQuality.HighQuality;
        graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        var width = Math.Max(1, _startupSplash.ClientSize.Width);
        var height = Math.Max(1, _startupSplash.ClientSize.Height);
        var bounds = new Rectangle(0, 0, width, height);
        using (var background = new LinearGradientBrush(
                   bounds, Color.FromArgb(25, 47, 37), Color.FromArgb(8, 17, 13), 148f))
            graphics.FillRectangle(background, bounds);

        var centerX = width / 2f;
        var centerY = height / 2f - 24f;
        var radius = Math.Clamp(Math.Min(width, height) * 0.078f, 52f, 70f);

        // Broad green ambience and a more concentrated warm glow behind the emblem.
        using (var glowPath = new GraphicsPath())
        {
            glowPath.AddEllipse(centerX - 460, centerY - 350, 920, 680);
            using var glow = new PathGradientBrush(glowPath)
            {
                CenterPoint = new PointF(centerX, centerY),
                CenterColor = Color.FromArgb(38, 40, 108, 78),
            };
            var surround = new Color[glowPath.PointCount];
            Array.Fill(surround, Color.FromArgb(0, 40, 108, 78));
            glow.SurroundColors = surround;
            graphics.FillPath(glow, glowPath);
        }
        using (var warmPath = new GraphicsPath())
        {
            warmPath.AddEllipse(centerX - 230, centerY - 195, 460, 370);
            using var warm = new PathGradientBrush(warmPath)
            {
                CenterPoint = new PointF(centerX, centerY),
                CenterColor = Color.FromArgb(42, 216, 170, 80),
            };
            var surround = new Color[warmPath.PointCount];
            Array.Fill(surround, Color.FromArgb(0, 216, 170, 80));
            warm.SurroundColors = surround;
            graphics.FillPath(warm, warmPath);
        }

        // Fine elliptical orbits, echoing the animated hero of the main window.
        var orbitState = graphics.Save();
        try
        {
            graphics.TranslateTransform(centerX, centerY);
            using var orbitPen = new Pen(Color.FromArgb(24, 240, 218, 170), 1f);
            graphics.RotateTransform(-22f);
            graphics.DrawEllipse(orbitPen, -215, -82, 430, 164);
            graphics.RotateTransform(46f);
            graphics.DrawEllipse(orbitPen, -265, -108, 530, 216);
            var orbitRadians = _splashAngle * MathF.PI / 180f;
            using var orbitBrush = new SolidBrush(Color.FromArgb(185, 244, 224, 169));
            graphics.FillEllipse(orbitBrush, MathF.Cos(orbitRadians) * 215f - 2f, MathF.Sin(orbitRadians) * 82f - 2f, 4f, 4f);
            graphics.FillEllipse(orbitBrush, MathF.Cos(orbitRadians + 2.1f) * 265f - 1.5f, MathF.Sin(orbitRadians + 2.1f) * 108f - 1.5f, 3f, 3f);
        }
        finally { graphics.Restore(orbitState); }

        // Sparse, slowly twinkling dust.
        using (var starBrush = new SolidBrush(Color.White))
        {
            for (var i = 0; i < 42; i++)
            {
                var fx = ((i * 73 + 11) % 101) / 100f;
                var fy = ((i * 47 + (i * i * 13)) % 97) / 96f;
                var twinkle = 0.25f + 0.75f * (0.5f + 0.5f * MathF.Sin(_splashAngle * MathF.PI / 90f + i * 1.7f));
                var alpha = (int)(twinkle * (i % 7 == 0 ? 110 : 62));
                var size = i % 9 == 0 ? 3.2f : i % 5 == 0 ? 2.2f : 1.5f;
                starBrush.Color = Color.FromArgb(alpha, 244, 226, 180);
                var x = fx * width;
                var y = fy * height;
                graphics.FillEllipse(starBrush, x - size / 2f, y - size / 2f, size, size);
            }
        }

        var emblemRect = new RectangleF(centerX - radius, centerY - radius, radius * 2f, radius * 2f);
        using (var halo = new Pen(Color.FromArgb(44, 241, 206, 131), 1.2f))
            graphics.DrawEllipse(halo, emblemRect);
        using (var ring = new Pen(Color.FromArgb(232, 224, 177, 92), 3f)
               {
                   StartCap = LineCap.Round,
                   EndCap = LineCap.Round,
               })
            // Positive sweep follows the clockwise rotation. Start behind the particle
            // so its glowing trail stays behind it instead of running ahead of it.
            graphics.DrawArc(ring, emblemRect, _splashAngle - 98f, 98f);
        using (var ringAccent = new Pen(Color.FromArgb(110, 241, 214, 155), 1.4f)
               {
                   StartCap = LineCap.Round,
                   EndCap = LineCap.Round,
               })
            graphics.DrawArc(ringAccent, emblemRect, _splashAngle + 138f, 42f);
        using (var particleGlow = new SolidBrush(Color.FromArgb(42, 230, 188, 100)))
        using (var particleCore = new SolidBrush(Color.FromArgb(245, 247, 225, 170)))
        {
            for (var i = 0; i < 2; i++)
            {
                var angle = (_splashAngle + i * 180f) * MathF.PI / 180f;
                var x = centerX + MathF.Cos(angle) * radius;
                var y = centerY + MathF.Sin(angle) * radius;
                graphics.FillEllipse(particleGlow, x - 7f, y - 7f, 14f, 14f);
                graphics.FillEllipse(particleCore, x - 2.4f, y - 2.4f, 4.8f, 4.8f);
            }
        }

        var logoSize = radius * 1.08f;
        if (_splashLogo is not null)
        {
            using var logoShadow = new SolidBrush(Color.FromArgb(72, 2, 8, 6));
            graphics.FillEllipse(logoShadow, centerX - logoSize * 0.62f, centerY - logoSize * 0.6f + 4f, logoSize * 1.24f, logoSize * 1.24f);
            graphics.DrawImage(_splashLogo, new RectangleF(centerX - logoSize / 2f, centerY - logoSize / 2f, logoSize, logoSize));
        }

        using var titleFont = new Font("Palatino Linotype", 25f, FontStyle.Bold);
        using var titleBrush = new SolidBrush(Color.FromArgb(243, 223, 174));
        using var titleShadow = new SolidBrush(Color.FromArgb(135, 3, 10, 7));
        const string title = "LOTRO Plugin Checker";
        var titleSize = graphics.MeasureString(title, titleFont);
        var titleTop = centerY + radius + 44f;
        graphics.DrawString(title, titleFont, titleShadow, (width - titleSize.Width) / 2f + 1.5f, titleTop + 2f);
        graphics.DrawString(title, titleFont, titleBrush, (width - titleSize.Width) / 2f, titleTop);
        using var subtitleFont = new Font("Segoe UI", 10.5f, FontStyle.Regular);
        using var subtitleBrush = new SolidBrush(Color.FromArgb(167, 185, 174));
        var subtitle = _settings.Language switch
        {
            "en" => "Loading…",
            "de" => "Wird geladen…",
            "es" => "Cargando…",
            "it" => "Caricamento…",
            _ => "Chargement…",
        };
        var subtitleSize = graphics.MeasureString(subtitle, subtitleFont);
        var subtitleTop = titleTop + titleSize.Height + 2f;
        var subtitleLeft = (width - subtitleSize.Width) / 2f;
        graphics.DrawString(subtitle, subtitleFont, subtitleBrush, subtitleLeft, subtitleTop);
        using var divider = new Pen(Color.FromArgb(64, 216, 170, 79), 1f);
        var dividerY = subtitleTop + subtitleSize.Height * 0.55f;
        graphics.DrawLine(divider, subtitleLeft - 54f, dividerY, subtitleLeft - 16f, dividerY);
        graphics.DrawLine(divider, subtitleLeft + subtitleSize.Width + 16f, dividerY, subtitleLeft + subtitleSize.Width + 54f, dividerY);
        using var dotBrush = new SolidBrush(Color.White);
        for (var i = 0; i < 3; i++)
        {
            var pulse = 0.3f + 0.7f * (0.5f + 0.5f * MathF.Sin(_splashAngle * MathF.PI / 45f - i * 0.9f));
            dotBrush.Color = Color.FromArgb((int)(pulse * 220), 216, 170, 79);
            graphics.FillEllipse(dotBrush, centerX - 10f + i * 9f, subtitleTop + subtitleSize.Height + 12f, 4f, 4f);
        }
    }

    private async Task InitializeAsync()
    {
        try
        {
            var startupClock = Stopwatch.StartNew();
            Log("Startup: initialization begin.");
            var fallbackDirectory = PluginDirectoryLocator.GetFallbackDirectory();
            var loaded = await _settingsStore.LoadAsync(fallbackDirectory);
            Log($"Startup: settings loaded at {startupClock.ElapsedMilliseconds} ms.");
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
            Log($"Startup: feed cache loaded at {startupClock.ElapsedMilliseconds} ms.");
            _ = Task.Run(() =>
            {
                var removed = InstallTransaction.CleanupCompletedBackups(_paths.BackupsDirectory);
                if (removed > 0) Log($"Previous update backup cleanup: removed={removed}.");
            });

            Directory.CreateDirectory(_paths.WebView2ProfileDirectory);
            _environment = await CoreWebView2Environment.CreateAsync(null, _paths.WebView2ProfileDirectory);
            _browserVersion = _environment.BrowserVersionString;
            Log($"Startup: WebView2 environment ready at {startupClock.ElapsedMilliseconds} ms.");

            await _ui.EnsureCoreWebView2Async(_environment);
            Log($"Startup: UI WebView2 ready at {startupClock.ElapsedMilliseconds} ms.");
            // Reapply once the controller exists so no white WebView surface can show
            // behind the splash or during the hand-off to the page.
            _ui.DefaultBackgroundColor = Color.FromArgb(11, 21, 17);
            ConfigureUiWebView(_ui.CoreWebView2);

            // The helper WebView2 is intentionally created on first use (feed refresh,
            // install, collection import). Creating it before showing the main UI made
            // the splash wait for a second Chromium initialization.
            _ui.BringToFront();
            _startupSplash.BringToFront();
            _ui.CoreWebView2.Navigate($"https://{VirtualHost}/index.html");
            Log($"Startup: local UI navigation requested at {startupClock.ElapsedMilliseconds} ms.");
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
            if (!args.IsSuccess)
            {
                Log($"UI navigation failed: {args.WebErrorStatus}");
                HideStartupSplash();
            }
            // On success the native splash stays visible until the web UI has rendered
            // its bootstrap state and sends the app.ready command.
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

    private object MarkUiReady()
    {
        if (!_splashHideScheduled) _ = HideStartupSplashWhenReadyAsync();
        return new { ready = true };
    }

    private async Task HideStartupSplashWhenReadyAsync()
    {
        _splashHideScheduled = true;
        var elapsed = Environment.TickCount64 - _splashStartedAt;
        var remaining = MinimumSplashMilliseconds - elapsed;
        if (remaining > 0) await Task.Delay((int)remaining);
        await WaitForRenderedUiAsync();
        if (IsDisposed) return;
        if (InvokeRequired) BeginInvoke(new Action(HideStartupSplash));
        else HideStartupSplash();
    }

    /// <summary>
    /// A rAF callback proves that the DOM is ready, not that WebView2 has presented the
    /// new frame to the window. Wait for a non-trivial preview capture so the splash is
    /// not removed while slower PCs would still show an empty dark/white surface.
    /// </summary>
    private async Task WaitForRenderedUiAsync()
    {
        const int minimumPreviewBytes = 32 * 1024;
        var service = _ui.CoreWebView2;
        if (service is null) return;
        var stopwatch = Stopwatch.StartNew();
        try
        {
            while (!IsDisposed && stopwatch.Elapsed < TimeSpan.FromSeconds(4))
            {
                using var preview = new MemoryStream();
                await service.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, preview);
                if (preview.Length >= minimumPreviewBytes)
                {
                    Log($"UI preview ready: {preview.Length} bytes after {stopwatch.ElapsedMilliseconds} ms.");
                    return;
                }
                await Task.Delay(100);
            }
            Log("UI preview stayed below the paint threshold; revealing after timeout.");
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ObjectDisposedException)
        {
            Log($"UI preview capture failed: {ex.Message}");
            await Task.Delay(150);
        }
    }

    private async Task HandleRequestAsync(int id, string type, JsonElement payload)
    {
        try
        {
            object? data = type switch
            {
                "bootstrap" => await BuildStateAsync(_lifetime.Token),
                "app.ready" => MarkUiReady(),
        "state.get" or "installed.rescan" => await BuildStateAsync(_lifetime.Token),
        "backups.state" => new { backups = await GetBackupsViewAsync() },
                "settings.save" => await SaveSettingsAsync(payload),
        "directory.choose" => ChooseDirectory(payload),
        "launcher.browse" => ChooseLauncherFile(payload),
                "directory.create" => await CreateConfiguredDirectoryAsync(payload),
                "directory.open" => OpenFolder(payload),
                "app.openExternal" => OpenExternal(payload),
                "feed.refresh" => await RefreshFeedAsync(),
        "operations.install" => await InstallAsync(payload),
        "plugin.versions" => await GetPluginVersionsAsync(payload),
        "operations.installVersion" => await InstallVersionAsync(payload),
        "operations.revertUpdate" => await RevertUpdateAsync(payload),
        "operations.adopt" => await AdoptAsync(payload),
        "operations.adoptMany" => await AdoptManyAsync(payload),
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
            "local.upload" => UploadLocalZipChunk(payload),
            "local.analyze" => AnalyzeLocalZip(payload),
            "local.cancel" => CancelLocalZip(payload),
            "local.install" => await InstallLocalZipAsync(payload),
            "collection.pick" => await PickCollectionAsync(),
            "collection.install" => await ImportCollectionAsync(payload),
            "collection.cancel" => CancelCollection(payload),
            "collection.export" => await ExportCollectionAsync(payload),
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
        var previous = _settings;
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

        var launcherOnly = !urlChanged && !directoryChanged &&
                           normalized.Language == previous.Language &&
                           normalized.Theme == previous.Theme &&
                           normalized.AutoRefreshFeed == previous.AutoRefreshFeed &&
                           normalized.AutoRefreshMinutes == previous.AutoRefreshMinutes;
        if (launcherOnly)
        {
            // Launcher choices do not affect the catalog/scan; avoid a multi-second
            // full plugin tree rescan just to acknowledge and persist the click.
            return new { state = (object?)null, settings = normalized, language = normalized.Language, theme = normalized.Theme };
        }

        var state = await BuildStateAsync(_lifetime.Token);
        return new { state = (object?)state, settings = normalized, language = _settings.Language, theme = _settings.Theme };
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
        _installCts = cts;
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
            if (ReferenceEquals(_installCts, cts)) _installCts = null;
            _installing = false;
        }
    }

    private async Task<object> GetPluginVersionsAsync(JsonElement payload)
    {
        if (_installing || _fetching || _profileBusy) throw new AppException("busy");
        if (_feed is null) throw new AppException("catalog.not_loaded");
        var id = PayloadInt(payload, "id");
        var item = StaticPluginCatalog.Merge(_feed.Items).FirstOrDefault(i => i.Id == id)
            ?? throw new AppException("catalog.missing");
        var client = await GetFeedClientOrThrowAsync();
        try
        {
            var versions = await client.GetArchiveVersionsAsync(item, _lifetime.Token);
            _pluginVersions[id] = versions;
            Log($"Archive versions loaded: {item.Name} (#{id}), {versions.Count} older version(s).");
            return new { versions };
        }
        finally
        {
            HideAuthOverlay();
        }
    }

    private async Task<object> InstallVersionAsync(JsonElement payload)
    {
        if (_installing || _fetching || _profileBusy) throw new AppException("busy");
        if (_feed is null) throw new AppException("catalog.not_loaded");
        var id = PayloadInt(payload, "id");
        var version = PayloadString(payload, "version").Trim();
        _pluginVersions.TryGetValue(id, out var versions);
        var selected = versions?.FirstOrDefault(v => v.Version.Equals(version, StringComparison.OrdinalIgnoreCase));
        if (selected is null)
            throw new AppException("version.unavailable", new { version });

        var mergedItems = StaticPluginCatalog.Merge(_feed.Items);
        var current = mergedItems.FirstOrDefault(i => i.Id == id) ?? throw new AppException("catalog.missing");
        var chosen = current with
        {
            Version = selected.Version,
            DownloadUrl = selected.DownloadUrl,
            Md5 = "",
            SizeBytes = 0,
        };
        var items = mergedItems.Where(i => i.Id != id).Append(chosen).ToList();
        var feed = new FeedSnapshot(_feed.SourceUrl, _feed.FetchedAt, items);

        _installing = true;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _installCts = cts;
        try
        {
            var client = await GetFeedClientOrThrowAsync();
            try { await client.PrepareDownloadSessionAsync(chosen, cts.Token); }
            finally { HideAuthOverlay(); }
            var session = await client.GetSessionAsync(new Uri(_settings.FeedUrl), cts.Token);
            var progress = new Progress<InstallProgress>(p => PostEvent("install.progress", p));
            var summary = await _installService.InstallAsync(
                _settings.PluginDirectory,
                feed,
                new[] { id },
                false,
                session,
                progress,
                cts.Token,
                allowVersionChangeIds: new HashSet<int> { id });
            _session = session;
            Log($"Version install finished: {chosen.Name} (#{id}) -> {selected.Version}, installed={summary.InstalledCount}, updated={summary.UpdatedCount}, failed={summary.FailedCount}, skipped={summary.SkippedCount}.");
            foreach (var failure in summary.Results.Where(r => r.Outcome == OperationOutcome.Failed))
                Log($"Version install failed: {failure.Name} (#{id}): {failure.MessageCode} {failure.Detail}");
            return new { summary, state = await BuildStateAsync(cts.Token) };
        }
        finally
        {
            if (ReferenceEquals(_installCts, cts)) _installCts = null;
            _installing = false;
        }
    }

    private async Task<object> RevertUpdateAsync(JsonElement payload)
    {
        if (_installing || _fetching || _profileBusy) throw new AppException("busy");
        if (_feed is null) throw new AppException("catalog.not_loaded");
        var id = PayloadInt(payload, "id");
        var previousVersion = PayloadString(payload, "previousVersion").Trim();
        var configBackup = PayloadString(payload, "configBackup").Trim();
        var mergedItems = StaticPluginCatalog.Merge(_feed.Items);
        var current = mergedItems.FirstOrDefault(i => i.Id == id) ?? throw new AppException("catalog.missing");
        _pluginVersions.TryGetValue(id, out var versions);
        var selected = versions?.FirstOrDefault(v => v.Version.Equals(previousVersion, StringComparison.OrdinalIgnoreCase));
        _installing = true;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _installCts = cts;
        try
        {
            var client = await GetFeedClientOrThrowAsync();
            if (selected is null)
            {
                versions = await client.GetArchiveVersionsAsync(current, cts.Token);
                _pluginVersions[id] = versions;
                selected = versions.FirstOrDefault(v => v.Version.Equals(previousVersion, StringComparison.OrdinalIgnoreCase))
                    ?? throw new AppException("version.unavailable", new { version = previousVersion });
            }
            var backup = string.IsNullOrWhiteSpace(configBackup)
                ? null
                : _profileBackupService.ListBackups().FirstOrDefault(b => b.FileName.Equals(configBackup, StringComparison.OrdinalIgnoreCase));
            var chosen = current with { Version = selected.Version, DownloadUrl = selected.DownloadUrl, Md5 = "", SizeBytes = 0 };
            var feed = new FeedSnapshot(_feed.SourceUrl, _feed.FetchedAt, mergedItems.Where(i => i.Id != id).Append(chosen).ToList());
            try { await client.PrepareDownloadSessionAsync(chosen, cts.Token); }
            finally { HideAuthOverlay(); }
            var session = await client.GetSessionAsync(new Uri(_settings.FeedUrl), cts.Token);
            var progress = new Progress<InstallProgress>(p => PostEvent("install.progress", p));
            var summary = await _installService.InstallAsync(
                _settings.PluginDirectory, feed, new[] { id }, false, session, progress, cts.Token,
                allowVersionChangeIds: new HashSet<int> { id });
            _session = session;
            if (summary.FailedCount == 0 && backup is not null)
            {
                try { await _profileBackupService.RestoreAsync(_settings.PluginDirectory, backup.FileName, cts.Token); }
                finally { HideAuthOverlay(); }
            }
            Log($"Revert completed: {chosen.Name} (#{id}) -> {selected.Version}, configBackup={backup?.FileName ?? "(none)"}.");
            return new { summary, state = await BuildStateAsync(cts.Token) };
        }
        finally
        {
            if (ReferenceEquals(_installCts, cts)) _installCts = null;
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
            p.Id == id && p.Source is ("compendium" or "plugin") &&
            (compendiumPath.Length == 0 || string.Equals(NormalizeRelative(p.CompendiumRelativePath), compendiumPath, StringComparison.OrdinalIgnoreCase)));
        if (target is null) throw new AppException("adopt.not_found");
        var manifest = await new PluginAdoptionService(_manifestStore).AdoptAsync(
            _settings.PluginDirectory, target, _scan.Plugins, _lifetime.Token);
        Log($"Plugin adopted: {manifest.Name} (id {manifest.PluginId}, {manifest.Files.Count} files).");
        var state = await BuildStateAsync(_lifetime.Token);
        return new { adopted = true, name = manifest.Name, fileCount = manifest.Files.Count, state };
    }

    private static string NormalizeRelative(string? value) => (value ?? "").Replace('\\', '/').Trim().Trim('/');

    private async Task<object> AdoptManyAsync(JsonElement payload)
    {
        if (_installing || _fetching) throw new AppException("busy");
        var requested = new List<(int Id, string CompendiumPath)>();
        if (payload.ValueKind == JsonValueKind.Object &&
            payload.TryGetProperty("items", out var itemsElement) && itemsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in itemsElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object ||
                    !item.TryGetProperty("id", out var idElement) || !idElement.TryGetInt32(out var id))
                    continue;
                var path = item.TryGetProperty("compendiumPath", out var pathElement) && pathElement.ValueKind == JsonValueKind.String
                    ? NormalizeRelative(pathElement.GetString()) : "";
                requested.Add((id, path));
            }
        }
        if (requested.Count == 0) return new { results = Array.Empty<object>(), state = await BuildStateAsync(_lifetime.Token) };

        var adoption = new PluginAdoptionService(_manifestStore);
        var results = new List<object>();
        for (var index = 0; index < requested.Count; index++)
        {
            var (id, compendiumPath) = requested[index];
            var target = _scan.Plugins.FirstOrDefault(p =>
                p.Id == id && p.Source is ("compendium" or "plugin") &&
                (compendiumPath.Length == 0 || string.Equals(NormalizeRelative(p.CompendiumRelativePath), compendiumPath, StringComparison.OrdinalIgnoreCase)));
            var displayName = target?.Name ?? $"#{id}";
            PostEvent("adopt.progress", new { done = index, total = requested.Count, name = displayName });
            try
            {
                if (target is null) throw new AppException("adopt.not_found");
                var manifest = await adoption.AdoptAsync(
                    _settings.PluginDirectory, target, _scan.Plugins, _lifetime.Token);
                Log($"Plugin adopted: {manifest.Name} (id {manifest.PluginId}, {manifest.Files.Count} files).");
                results.Add(new { id, ok = true, name = manifest.Name, fileCount = manifest.Files.Count });
                PostEvent("adopt.progress", new { done = index + 1, total = requested.Count, name = manifest.Name });
            }
            catch (OperationCanceledException) { throw; }
            catch (AppException ex)
            {
                results.Add(new { id, ok = false, errorCode = ex.Code });
                PostEvent("adopt.progress", new { done = index + 1, total = requested.Count, name = displayName });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Log($"Plugin adoption failed: #{id}: {ex.Message}");
                results.Add(new { id, ok = false, errorCode = "adopt.failed" });
                PostEvent("adopt.progress", new { done = index + 1, total = requested.Count, name = displayName });
            }
        }
        // Re-scan once for the whole initial-import batch instead of once per plugin.
        return new { results, state = await BuildStateAsync(_lifetime.Token) };
    }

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
            var closing = _settings.CloseAfterLaunch;
            Log($"Launcher started: kind={target.Kind}, name={target.DisplayName}; closeAfterLaunch={closing}.");
            if (closing) _ = CloseAfterLaunchAsync();
            return new { launched = true, kind = target.Kind, displayName = target.DisplayName, closing };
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

    private async Task CloseAfterLaunchAsync()
    {
        // Let the bridge response and the launcher startup settle before closing.
        await Task.Delay(350);
        if (IsDisposed) return;
        void CloseNow()
        {
            if (!IsDisposed) Close();
        }
        if (InvokeRequired) BeginInvoke(new Action(CloseNow));
        else CloseNow();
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

    private static bool PayloadBool(JsonElement payload, string name) =>
        payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.True;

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
            var manifests = await _manifestStore.LoadAllAsync(_lifetime.Token);
            var conflict = FindInstalledNameConflict(name, id, _scan, manifests);
            if (conflict is not null)
                throw new AppException("custom.collision_installed", new { name = conflict, officialId = id });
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
        foreach (var id in ids)
        {
            var item = items.FirstOrDefault(i => i.Id == id);
            if (item is null) continue;
            var conflict = FindInstalledNameConflict(item.Name, id, _scan, manifests);
            if (conflict is not null)
                throw new AppException("custom.collision_installed", new { name = conflict, officialId = item.Id });
        }
    }

    private static string? FindInstalledNameConflict(
        string name, int ownId, InstalledScanResult scan, IReadOnlyDictionary<int, InstallManifest> manifests)
    {
        var key = CustomCatalogService.NameKey(name);
        if (key.Length == 0) return null;
        foreach (var manifest in manifests.Values)
        {
            if (manifest.PluginId != ownId && CustomCatalogService.NameKey(manifest.Name) == key)
                return manifest.Name;
        }
        foreach (var plugin in scan.Plugins)
        {
            if ((plugin.Id is null || plugin.Id.Value != ownId) && CustomCatalogService.NameKey(plugin.Name) == key)
                return plugin.Name;
        }
        return null;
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

    private object UploadLocalZipChunk(JsonElement payload)
    {
        if (_installing || _fetching || _profileBusy) throw new AppException("busy");
        var offset = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("offset", out var offsetElement) &&
                     offsetElement.TryGetInt64(out var parsedOffset) ? parsedOffset : -1;
        var received = _localPluginService.SaveChunk(
            PayloadString(payload, "token"), offset, PayloadString(payload, "dataBase64"));
        return new { received };
    }

    private object AnalyzeLocalZip(JsonElement payload)
    {
        if (_installing || _fetching || _profileBusy) throw new AppException("busy");
        var fileName = Path.GetFileName(PayloadString(payload, "fileName"));
        if (string.IsNullOrWhiteSpace(fileName)) fileName = "plugin.zip";
        var preview = _localPluginService.Analyze(PayloadString(payload, "token"), fileName);
        var officialItems = StaticPluginCatalog.Merge(
            _feed is null ? Array.Empty<FeedItem>() : _feed.Items).Where(i => i.Id < 1_000_000_000).ToList();
        preview = LocalPluginService.EnrichWithOfficialRecognition(preview, officialItems);
        return new
        {
            uploadId = preview.UploadId, fileName = preview.FileName, sizeBytes = preview.SizeBytes,
            fileCount = preview.FileCount, hasCompendium = preview.HasCompendium,
            suggestedName = preview.SuggestedName, suggestedVersion = preview.SuggestedVersion,
            suggestedAuthor = preview.SuggestedAuthor, description = preview.Description,
            localPluginId = preview.LocalPluginId,
            compendiumId = preview.CompendiumId, compendiumName = preview.CompendiumName,
            compendiumVersion = preview.CompendiumVersion,
            officialPluginId = preview.OfficialPluginId, officialName = preview.OfficialName,
            officialAuthor = preview.OfficialAuthor, feedVersion = preview.FeedVersion,
            officialVersionRelation = preview.OfficialVersionRelation?.ToString(),
        };
    }

    private object CancelLocalZip(JsonElement payload)
    {
        _localPluginService.DeleteUpload(PayloadString(payload, "token"));
        return new { cancelled = true };
    }

    private async Task<object> InstallLocalZipAsync(JsonElement payload)
    {
        if (_installing || _fetching || _profileBusy) throw new AppException("busy");
        var token = PayloadString(payload, "token");
        var fileName = Path.GetFileName(PayloadString(payload, "fileName"));
        if (string.IsNullOrWhiteSpace(fileName)) fileName = "plugin.zip";
        var preview = _localPluginService.Analyze(token, fileName);
        var allowCollisionOverride = PayloadBool(payload, "allowCollisionOverride");
        var allItems = StaticPluginCatalog.Merge(_feed is null ? Array.Empty<FeedItem>() : _feed.Items).ToList();
        var officialItems = allItems.Where(i => i.Id < 1_000_000_000).ToList();
        preview = LocalPluginService.EnrichWithOfficialRecognition(preview, officialItems);
        int id;
        string name;
        string version;
        string author;
        var stripCompendium = preview.OfficialPluginId is null;
        if (preview.OfficialPluginId is int officialId)
        {
            id = officialId;
            name = preview.OfficialName ?? preview.SuggestedName;
            version = preview.SuggestedVersion;
            author = preview.OfficialAuthor ?? preview.SuggestedAuthor;
        }
        else
        {
            id = preview.LocalPluginId;
            name = PayloadString(payload, "name").Trim();
            version = PayloadString(payload, "version").Trim();
            author = PayloadString(payload, "author").Trim();
            if (name.Length == 0) name = preview.SuggestedName;
            if (version.Length == 0) version = preview.SuggestedVersion;
        }
        if (name.Length == 0) throw new AppException("local.name_required");
        if (version.Length == 0) throw new AppException("local.version_required");
        if (name.Length > 150 || version.Length > 100 || author.Length > 100)
            throw new AppException("custom.text_too_long");
        if (!allowCollisionOverride)
        {
            var manifests = await _manifestStore.LoadAllAsync(_lifetime.Token);
            var conflict = FindInstalledNameConflict(name, id, _scan, manifests);
            if (conflict is not null)
                throw new AppException("custom.collision_installed", new { name = conflict, officialId = id });
        }
        var item = new FeedItem
        {
            Id = id, Name = name, Author = author, Version = version,
            Category = preview.OfficialPluginId is null ? "Local ZIP" : "LOTRO Interface",
            Description = preview.Description, FileName = fileName, SizeBytes = preview.SizeBytes,
            UpdatedAt = DateTimeOffset.UtcNow, Md5 = "",
        };
        _installing = true;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        try
        {
            var session = new BrowserSession("LotroPluginChecker/" + CurrentVersion, CookieJar.Empty);
            var snapshotItems = allItems.Where(i => i.Id != id).Append(item).ToList();
            var snapshot = new FeedSnapshot("local-upload:" + token, DateTimeOffset.UtcNow, snapshotItems);
            var summary = await _installService.InstallAsync(
                _settings.PluginDirectory, snapshot, new[] { id }, false, session, null, cts.Token,
                localArchives: new Dictionary<int, string> { [id] = _localPluginService.UploadPath(token) },
                stripCompendiumIds: stripCompendium ? new HashSet<int> { id } : null);
            foreach (var failure in summary.Results.Where(r => r.Outcome == OperationOutcome.Failed))
                Log($"Local ZIP install failed: {failure.Name} (#{id}): {failure.MessageCode} {failure.Detail}");
            Log($"Local ZIP install finished: {name} (#{id}), installed={summary.InstalledCount}, updated={summary.UpdatedCount}, failed={summary.FailedCount}, skipped={summary.SkippedCount}.");
            var hasSuccess = summary.Results.Any(r => r.Outcome != OperationOutcome.Failed);
            if (hasSuccess) _localPluginService.DeleteUpload(token);
            return new { summary, state = await BuildStateAsync(cts.Token) };
        }
        finally { _installing = false; }
    }

    private static string CollectionOutcomeKey(OperationOutcome? outcome) => outcome switch
    {
        OperationOutcome.Installed => "installed",
        OperationOutcome.Updated => "updated",
        OperationOutcome.UpToDate => "upToDate",
        OperationOutcome.Skipped => "skipped",
        _ => "failed",
    };

    private async Task<object> ExportCollectionAsync(JsonElement payload)
    {
        if (_installing || _fetching || _profileBusy) throw new AppException("busy");
        var name = PayloadString(payload, "name").Trim();
        if (name.Length == 0) throw new AppException("collection.name_required");
        if (name.Length > 100) throw new AppException("custom.text_too_long");
        var description = PayloadString(payload, "description").Trim();
        var author = PayloadString(payload, "author").Trim();
        if (description.Length > 1000 || author.Length > 100) throw new AppException("custom.text_too_long");
        var selections = new List<(string Source, int Id)>();
        if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("entries", out var entriesElement) &&
            entriesElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in entriesElement.EnumerateArray())
            {
                var source = PayloadString(item, "source");
                var id = PayloadInt(item, "id");
                if (id >= 0) selections.Add((source, id));
            }
        }
        selections = selections.Distinct().Take(PluginCollectionService.MaxEntries + 1).ToList();
        if (selections.Count == 0) throw new AppException("collection.empty");
        if (selections.Count > PluginCollectionService.MaxEntries) throw new AppException("collection.too_many");
        _profileBusy = true;
        try
        {
            var manifests = await _manifestStore.LoadAllAsync(_lifetime.Token);
            var allItems = _feed is null ? new List<FeedItem>() : StaticPluginCatalog.Merge(_feed.Items).ToList();
            var officialItems = allItems.Where(i => i.Id < 1_000_000_000).ToList();
            var customSources = _customCatalogService.LoadCatalog().Plugins;
            var customCache = _customCatalogService.LoadCache();
            var pack = new PluginCollectionPack
            {
                Name = name, Description = description, Author = author, CreatedAtUtc = DateTimeOffset.UtcNow,
            };
            foreach (var (source, id) in selections)
            {
                if (source == "lotrointerface")
                {
                    var item = officialItems.FirstOrDefault(i => i.Id == id)
                        ?? throw new AppException("collection.not_installed", new { id });
                    var installedVersion = manifests.TryGetValue(id, out var manifest)
                        ? manifest.Version
                        : _scan.Plugins.FirstOrDefault(p => p.Id == id)?.Version;
                    if (string.IsNullOrWhiteSpace(installedVersion))
                        throw new AppException("collection.not_installed", new { id });
                    pack.Plugins.Add(new PluginCollectionEntry
                    {
                        Source = "lotrointerface", Id = id, Name = item.Name,
                        Version = installedVersion, Author = item.Author,
                    });
                }
                else if (source == "github")
                {
                    var custom = customSources.FirstOrDefault(p => p.Id == id)
                        ?? throw new AppException("collection.not_installed", new { id });
                    var installedVersion = manifests.TryGetValue(id, out var manifest)
                        ? manifest.Version
                        : _scan.Plugins.FirstOrDefault(p => p.Id == id)?.Version;
                    if (string.IsNullOrWhiteSpace(installedVersion))
                        throw new AppException("collection.not_installed", new { id });
                    string? tag = null;
                    if (!string.IsNullOrWhiteSpace(custom.SelectedTag)) tag = custom.SelectedTag;
                    else if (customCache.TryGetValue(id, out var release) &&
                             string.Equals(release.Version, installedVersion, StringComparison.OrdinalIgnoreCase))
                        tag = release.Tag;
                    pack.Plugins.Add(new PluginCollectionEntry
                    {
                        Source = "github", Id = id, Name = CustomCatalogService.EffectiveName(custom),
                        Version = installedVersion, Author = custom.Repository, Repository = custom.Repository,
                        DisplayName = custom.DisplayName, Tag = tag, AssetPattern = custom.AssetPattern,
                        IncludePrereleases = custom.IncludePrereleases,
                    });
                }
                else if (source == "local")
                {
                    if (!manifests.TryGetValue(id, out var manifest) ||
                        officialItems.Any(i => i.Id == id) || customSources.Any(p => p.Id == id))
                        throw new AppException("collection.local_not_managed", new { id });
                    var archiveName = Path.GetFileName(manifest.ArchiveFileName);
                    if (string.IsNullOrWhiteSpace(archiveName)) archiveName = $"plugin-{id}.zip";
                    pack.Plugins.Add(new PluginCollectionEntry
                    {
                        Source = "local", Id = id, Name = manifest.Name, Version = manifest.Version,
                        Author = manifest.Author, ArchiveName = archiveName,
                    });
                }
                else
                {
                    throw new AppException("collection.invalid_selection");
                }
            }
            var safeName = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
            if (safeName.Length == 0) safeName = "LOTRO-Plugin-Collection";
            using var dialog = new SaveFileDialog
            {
                Title = "Exporter la collection de plugins",
                Filter = "Collection LOTRO Plugin Checker (*.lpcpack)|*.lpcpack",
                FileName = safeName + ".lpcpack",
                OverwritePrompt = true,
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return new { exported = false };
            var result = await _collectionService.WriteAsync(
                dialog.FileName, _settings.PluginDirectory, manifests, pack, _lifetime.Token);
            Log($"Plugin collection exported: {dialog.FileName}, entries={result.PluginCount}, localArchives={result.LocalArchiveCount}.");
            return new
            {
                exported = true, path = dialog.FileName, count = result.PluginCount,
                localArchives = result.LocalArchiveCount, sizeBytes = result.SizeBytes,
            };
        }
        finally { _profileBusy = false; }
    }

    private async Task<object> PickCollectionAsync()
    {
        if (_installing || _fetching || _profileBusy) throw new AppException("busy");
        using var dialog = new OpenFileDialog
        {
            Title = "Importer une collection de plugins",
            Filter = "Collection LOTRO Plugin Checker (*.lpcpack)|*.lpcpack|Tous les fichiers|*.*",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return new { picked = false };
        _profileBusy = true;
        try
        {
            var pack = await _collectionService.ReadAsync(dialog.FileName, _lifetime.Token);
            var token = Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(_paths.StagingDirectory);
            var staging = Path.Combine(_paths.StagingDirectory, $"collection-{token}.lpcpack");
            File.Copy(dialog.FileName, staging, overwrite: true);
            var manifests = await _manifestStore.LoadAllAsync(_lifetime.Token);
            var allItems = _feed is null ? new List<FeedItem>() : StaticPluginCatalog.Merge(_feed.Items).ToList();
            var officialItems = allItems.Where(i => i.Id < 1_000_000_000).ToList();
            var customSources = _customCatalogService.LoadCatalog().Plugins;
            var previewEntries = new List<object>();
            for (var index = 0; index < pack.Plugins.Count; index++)
            {
                var entry = pack.Plugins[index];
                string name = entry.Name;
                string version = entry.Version;
                string? installed = null;
                string? issue = null;
                var available = true;
                if (entry.Source == "lotrointerface")
                {
                    var official = officialItems.FirstOrDefault(i => i.Id == entry.Id);
                    if (official is null) { available = false; issue = "collection.official_missing"; }
                    else { name = official.Name; if (string.IsNullOrWhiteSpace(version)) version = official.Version; }
                    installed = manifests.TryGetValue(entry.Id, out var manifest)
                        ? manifest.Version
                        : _scan.Plugins.FirstOrDefault(p => p.Id == entry.Id)?.Version;
                }
                else if (entry.Source == "github")
                {
                    var custom = customSources.FirstOrDefault(s => s.Repository.Equals(entry.Repository, StringComparison.OrdinalIgnoreCase));
                    if (custom is not null)
                        installed = manifests.TryGetValue(custom.Id, out var manifest)
                            ? manifest.Version
                            : _scan.Plugins.FirstOrDefault(p => p.Id == custom.Id)?.Version;
                    if (string.IsNullOrWhiteSpace(name)) name = entry.DisplayName ?? entry.Repository ?? "";
                }
                else
                {
                    installed = manifests.TryGetValue(entry.Id, out var manifest) ? manifest.Version : null;
                    available = !string.IsNullOrWhiteSpace(entry.ArchiveFile);
                }
                previewEntries.Add(new
                {
                    index, source = entry.Source, id = entry.Id, name, version, author = entry.Author,
                    repository = entry.Repository, installedVersion = installed, available, issueCode = issue,
                    hasArchive = entry.Source == "local",
                });
            }
            return new
            {
                picked = true, token, name = pack.Name, description = pack.Description, author = pack.Author,
                createdAtUtc = pack.CreatedAtUtc, entries = previewEntries,
            };
        }
        finally { _profileBusy = false; }
    }

    private object CancelCollection(JsonElement payload)
    {
        var token = PayloadString(payload, "token");
        if (token.Length == 32 && token.All(char.IsAsciiHexDigit))
        {
            var path = Path.Combine(_paths.StagingDirectory, $"collection-{token}.lpcpack");
            try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
        }
        return new { cancelled = true };
    }

    private async Task<object> ImportCollectionAsync(JsonElement payload)
    {
        if (_installing || _fetching || _profileBusy) throw new AppException("busy");
        var token = PayloadString(payload, "token");
        if (token.Length != 32 || !token.All(char.IsAsciiHexDigit)) throw new AppException("collection.expired");
        var packPath = Path.Combine(_paths.StagingDirectory, $"collection-{token}.lpcpack");
        if (!File.Exists(packPath)) throw new AppException("collection.expired");
        var indices = new List<int>();
        if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("indices", out var indicesElement) &&
            indicesElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var value in indicesElement.EnumerateArray())
                if (value.TryGetInt32(out var index) && index >= 0 && !indices.Contains(index)) indices.Add(index);
        }
        var pack = await _collectionService.ReadAsync(packPath, _lifetime.Token);
        var selected = indices.Where(i => i < pack.Plugins.Count).ToList();
        if (selected.Count == 0) throw new AppException("collection.none_selected");
        var results = new List<object>();
        _installing = true;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _installCts = cts;
        try
        {
            var manifests = await _manifestStore.LoadAllAsync(cts.Token);
            var allItems = _feed is null ? new List<FeedItem>() : StaticPluginCatalog.Merge(_feed.Items).ToList();
            var officialItems = allItems.Where(i => i.Id < 1_000_000_000).ToList();
            var customSources = _customCatalogService.LoadCatalog().Plugins.ToList();

            // Official LOTRO Interface entries are resolved against the current feed and
            // installed together so shared dependencies are queued only once.
            var officialSelected = selected.Where(i => pack.Plugins[i].Source == "lotrointerface").ToList();
            if (officialSelected.Count > 0)
            {
                if (_feed is null)
                {
                    foreach (var index in officialSelected)
                    {
                        var entry = pack.Plugins[index];
                        results.Add(new { index, source = entry.Source, name = entry.Name, outcome = "failed", code = "catalog.not_loaded" });
                    }
                }
                else
                {
                    var existingIds = new List<int>();
                    var officialSkipped = new Dictionary<int, string>();
                    foreach (var index in officialSelected)
                    {
                        var entry = pack.Plugins[index];
                        var official = allItems.FirstOrDefault(i => i.Id == entry.Id && i.Id < 1_000_000_000);
                        if (official is null)
                        {
                            results.Add(new { index, source = entry.Source, name = entry.Name, outcome = "failed", code = "catalog.missing" });
                            continue;
                        }
                        var conflict = FindInstalledNameConflict(official.Name, official.Id, _scan, manifests);
                        if (conflict is not null)
                        {
                            officialSkipped[index] = conflict;
                            continue;
                        }
                        if (!existingIds.Contains(official.Id)) existingIds.Add(official.Id);
                    }
                    InstallSummary? officialSummary = null;
                    AppException? officialFailure = null;
                    if (existingIds.Count > 0)
                    {
                        try
                        {
                            await ThrowIfOfficialCollisionAsync(existingIds, allItems, cts.Token);
                            var client = await GetFeedClientOrThrowAsync();
                            var warmUp = allItems.FirstOrDefault(i => existingIds.Contains(i.Id)) ?? new FeedItem { Id = existingIds[0] };
                            try { await client.PrepareDownloadSessionAsync(warmUp, cts.Token); }
                            finally { HideAuthOverlay(); }
                            var session = await client.GetSessionAsync(new Uri(_settings.FeedUrl), cts.Token);
                            officialSummary = await _installService.InstallAsync(
                                _settings.PluginDirectory, _feed with { Items = allItems }, existingIds, false,
                                session, null, cts.Token);
                            _session = session;
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (AppException ex) { officialFailure = ex; }
                        catch (Exception ex)
                        {
                            officialFailure = new AppException("install.unexpected", new { message = ex.Message }, innerException: ex);
                        }
                    }
                    foreach (var index in officialSelected)
                    {
                        var entry = pack.Plugins[index];
                        var official = allItems.FirstOrDefault(i => i.Id == entry.Id && i.Id < 1_000_000_000);
                        if (official is null) continue;
                        if (officialSkipped.ContainsKey(index))
                        {
                            results.Add(new
                            {
                                index, source = entry.Source, name = official.Name,
                                outcome = "skipped", code = "collection.duplicate_other_source",
                            });
                            continue;
                        }
                        if (officialFailure is not null)
                        {
                            results.Add(new { index, source = entry.Source, name = official.Name, outcome = "failed", code = officialFailure.Code });
                            continue;
                        }
                        var row = officialSummary?.Results.FirstOrDefault(r => r.PluginId == official.Id);
                        results.Add(new
                        {
                            index, source = entry.Source, name = official.Name,
                            outcome = CollectionOutcomeKey(row?.Outcome), code = row?.MessageCode,
                        });
                    }
                    manifests = await _manifestStore.LoadAllAsync(cts.Token);
                }
            }

            foreach (var index in selected.Where(i => pack.Plugins[i].Source == "github"))
            {
                var entry = pack.Plugins[index];
                try
                {
                    var source = customSources.FirstOrDefault(s => s.Repository.Equals(entry.Repository, StringComparison.OrdinalIgnoreCase));
                    if (source is null)
                    {
                        source = await _customCatalogService.AddSourceAsync(
                            entry.Repository!, entry.DisplayName, entry.AssetPattern ?? "", entry.IncludePrereleases,
                            string.IsNullOrWhiteSpace(entry.Tag) ? null : entry.Tag, cts.Token);
                        customSources.Add(source);
                    }
                    else if (!string.IsNullOrWhiteSpace(entry.Tag) &&
                             !string.Equals(source.SelectedTag, entry.Tag, StringComparison.OrdinalIgnoreCase))
                    {
                        var updated = await _customCatalogService.UpdateSourceAsync(
                            source.Id, source.DisplayName, source.AssetPattern, source.IncludePrereleases, entry.Tag, cts.Token);
                        customSources[customSources.FindIndex(s => s.Id == source.Id)] = updated;
                        source = updated;
                    }
                    var release = await _customCatalogService.RefreshPluginAsync(source, cts.Token);
                    if (!string.IsNullOrWhiteSpace(release.ErrorCode) || string.IsNullOrWhiteSpace(release.AssetUrl) ||
                        string.IsNullOrWhiteSpace(release.Version))
                        throw new AppException("custom.release_unavailable");
                    var name = CustomCatalogService.EffectiveName(source);
                    var conflict = FindInstalledNameConflict(name, source.Id, _scan, manifests);
                    if (conflict is not null)
                    {
                        results.Add(new
                        {
                            index, source = entry.Source, name, outcome = "skipped", code = "collection.duplicate_other_source",
                        });
                        continue;
                    }
                    var item = new FeedItem
                    {
                        Id = source.Id, Name = name, Author = source.Repository, Version = release.Version,
                        Category = "GitHub", Description = release.ReleaseName, FileName = release.AssetName,
                        DownloadUrl = release.AssetUrl, InfoUrl = release.ReleaseUrl, SizeBytes = release.AssetSizeBytes,
                        UpdatedAt = release.PublishedAt,
                    };
                    var session = new BrowserSession("LotroPluginChecker/" + CurrentVersion, CookieJar.Empty);
                    var summary = await _installService.InstallAsync(
                        _settings.PluginDirectory, new FeedSnapshot(release.ReleaseUrl, DateTimeOffset.UtcNow, new[] { item }),
                        new[] { source.Id }, false, session, null, cts.Token);
                    var row = summary.Results.FirstOrDefault(r => r.PluginId == source.Id);
                    Log($"Collection GitHub import: {source.Repository} as {name} (#{source.Id}) => {row?.Outcome} {row?.MessageCode}.");
                    results.Add(new
                    {
                        index, source = entry.Source, name, outcome = CollectionOutcomeKey(row?.Outcome), code = row?.MessageCode,
                    });
                    manifests = await _manifestStore.LoadAllAsync(cts.Token);
                }
                catch (OperationCanceledException) { throw; }
                catch (AppException ex)
                {
                    results.Add(new { index, source = entry.Source, name = entry.Name, outcome = "failed", code = ex.Code });
                }
                catch (Exception ex)
                {
                    Log($"Collection GitHub import failed: {entry.Repository}: {ex.Message}");
                    results.Add(new { index, source = entry.Source, name = entry.Name, outcome = "failed", code = "install.unexpected" });
                }
            }

            foreach (var index in selected.Where(i => pack.Plugins[i].Source == "local"))
            {
                var entry = pack.Plugins[index];
                var temp = Path.Combine(_paths.StagingDirectory, $"collection-{token}-{index}.zip");
                try
                {
                    if (File.Exists(temp)) File.Delete(temp);
                    await _collectionService.ExtractLocalArchiveAsync(packPath, entry.ArchiveFile!, temp, cts.Token);
                    var archiveName = string.IsNullOrWhiteSpace(entry.ArchiveName) ? $"plugin-{entry.Id}.zip" : entry.ArchiveName!;
                    var preview = _localPluginService.AnalyzeArchive(temp, token, archiveName);
                    preview = LocalPluginService.EnrichWithOfficialRecognition(preview, officialItems);
                    int id;
                    string name;
                    string version;
                    string author;
                    var stripCompendium = preview.OfficialPluginId is null;
                    if (preview.OfficialPluginId is int officialPluginId)
                    {
                        id = officialPluginId;
                        name = preview.OfficialName ?? preview.SuggestedName;
                        version = preview.SuggestedVersion;
                        author = preview.OfficialAuthor ?? preview.SuggestedAuthor;
                    }
                    else
                    {
                        id = entry.Id;
                        name = string.IsNullOrWhiteSpace(entry.Name) ? preview.SuggestedName : entry.Name;
                        version = string.IsNullOrWhiteSpace(entry.Version) ? preview.SuggestedVersion : entry.Version;
                        author = string.IsNullOrWhiteSpace(entry.Author) ? preview.SuggestedAuthor : entry.Author;
                    }
                    var conflict = FindInstalledNameConflict(name, id, _scan, manifests);
                    if (conflict is not null)
                    {
                        results.Add(new
                        {
                            index, source = entry.Source, name, outcome = "skipped", code = "collection.duplicate_other_source",
                        });
                        continue;
                    }
                    var item = new FeedItem
                    {
                        Id = id, Name = name, Version = version, Author = author,
                        Category = preview.OfficialPluginId is null ? "Local ZIP" : "LOTRO Interface",
                        Description = preview.Description, FileName = archiveName, SizeBytes = preview.SizeBytes,
                        UpdatedAt = DateTimeOffset.UtcNow,
                    };
                    var session = new BrowserSession("LotroPluginChecker/" + CurrentVersion, CookieJar.Empty);
                    var summary = await _installService.InstallAsync(
                        _settings.PluginDirectory,
                        new FeedSnapshot("local-collection:" + token, DateTimeOffset.UtcNow,
                            allItems.Where(i => i.Id != id).Append(item).ToList()),
                        new[] { id }, false, session, null, cts.Token,
                        localArchives: new Dictionary<int, string> { [id] = temp },
                        stripCompendiumIds: stripCompendium ? new HashSet<int> { id } : null);
                    var row = summary.Results.FirstOrDefault(r => r.PluginId == id);
                    Log($"Collection local import: {name} (#{id}) => {row?.Outcome} {row?.MessageCode}.");
                    results.Add(new
                    {
                        index, source = entry.Source, name, outcome = CollectionOutcomeKey(row?.Outcome), code = row?.MessageCode,
                    });
                    manifests = await _manifestStore.LoadAllAsync(cts.Token);
                }
                catch (OperationCanceledException) { throw; }
                catch (AppException ex)
                {
                    results.Add(new { index, source = entry.Source, name = entry.Name, outcome = "failed", code = ex.Code });
                }
                catch (Exception ex)
                {
                    Log($"Collection local import failed: {entry.Name}: {ex.Message}");
                    results.Add(new { index, source = entry.Source, name = entry.Name, outcome = "failed", code = "install.unexpected" });
                }
                finally
                {
                    try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { }
                }
            }

            return new { token, results, state = await BuildStateAsync(cts.Token) };
        }
        finally
        {
            if (ReferenceEquals(_installCts, cts)) _installCts = null;
            _installing = false;
            try { if (File.Exists(packPath)) File.Delete(packPath); } catch (IOException) { }
        }
    }

    private async Task<WebView2FeedClient> GetFeedClientOrThrowAsync()
    {
        try
        {
            await EnsureFeedClientAsync();
        }
        catch (Exception ex) when (ex is not AppException)
        {
            _feedBrowserInitializationError = $"{ex.GetType().Name}: {ex.Message}";
            Log($"Feed browser initialisation failed: {ex}");
            throw new AppException("feed.browser_unavailable", new { detail = _feedBrowserInitializationError }, innerException: ex);
        }
        return _feedClient ?? throw new AppException("feed.browser_unavailable");
    }

    private async Task<object> BuildStateAsync(CancellationToken cancellationToken)
    {
        var buildClock = Stopwatch.StartNew();
        _ = _feedWarnings;
        var manifests = await _manifestStore.LoadAllAsync(cancellationToken);
        var manifestMs = buildClock.ElapsedMilliseconds;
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
        var scanMs = buildClock.ElapsedMilliseconds;
        var allItems = _feed is null ? Array.Empty<FeedItem>() : StaticPluginCatalog.Merge(_feed.Items);
        var officialItems = allItems.Where(i => i.Id < 1_000_000_000).ToList();
        if (_feed is not null)
            scan = PluginAdoptionService.EnrichWithStandalonePlugins(_settings.PluginDirectory, scan, officialItems);
        var enrichMs = buildClock.ElapsedMilliseconds;
        _scan = scan;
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
            .Where(p => !p.ManagedByApp && p.Id is >= 0 && p.Source is ("compendium" or "plugin") && !string.IsNullOrWhiteSpace(p.CompendiumRelativePath))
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

        var detected = PluginDirectoryLocator.FindCandidates(_settings.PluginDirectory)
            .Where(c => c.Exists)
            .Select(c => c.Path)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var version = CurrentVersion;
        var cachedUpdate = await _updateService.LoadCachedAsync(version, cancellationToken);
        var launcherCandidates = await Task.Run(LauncherResolver.Detect, cancellationToken);
        var launcherMs = buildClock.ElapsedMilliseconds;
        Log($"BuildState timing: total={buildClock.ElapsedMilliseconds} ms, manifests={manifestMs}, scan={scanMs - manifestMs}, enrich={enrichMs - scanMs}, launchers={launcherMs - enrichMs}.");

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
                closeAfterLaunch = _settings.CloseAfterLaunch,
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
            // Backups metadata (ZIP inspection + profile folder sizing) is loaded
            // only when the Backups page is opened; it must not block app startup.
            backups = (object?)null,
            updateJournal = _updateJournal.ReadRecent(50),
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

    private async Task<object> GetBackupsViewAsync()
    {
        return await Task.Run(() =>
        {
            var context = _profileBackupService.GetContext(_settings.PluginDirectory);
            _downloadCacheService.PruneExpired();
            return new
            {
                gameDirectory = context.GameDirectory,
                pluginData = context.PluginData,
                layouts = context.Layouts,
                skins = context.Skins,
                plugins = context.Plugins,
                keymap = context.Keymap,
                preferences = context.Preferences,
                manifests = context.Manifests,
                customCatalog = context.CustomCatalog,
                archives = _profileBackupService.ListBackups(),
                directory = _paths.ProfileBackupsDirectory,
                downloadCache = _downloadCacheService.ListEntries(),
                downloadCacheDirectory = _paths.DownloadsDirectory,
            };
        });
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
