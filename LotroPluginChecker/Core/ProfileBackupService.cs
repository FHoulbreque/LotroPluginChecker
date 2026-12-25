using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace LotroPluginChecker.Core;

public sealed record ProfileSourceInfo(string Path, bool Exists, int FileCount, long TotalBytes);

public sealed record ProfileBackupContext(
    string GameDirectory,
    ProfileSourceInfo PluginData,
    ProfileSourceInfo Layouts,
    ProfileSourceInfo Skins,
    ProfileSourceInfo Plugins,
    ProfileSourceInfo Keymap,
    ProfileSourceInfo Preferences,
    ProfileSourceInfo Manifests,
    ProfileSourceInfo CustomCatalog);

public sealed record ProfileBackupInfo(
    string FileName,
    DateTimeOffset CreatedAtUtc,
    long SizeBytes,
    int FileCount,
    int PluginDataFileCount,
    int LayoutFileCount,
    int SkinFileCount,
    bool IncludesPluginData,
    bool IncludesLayouts,
    bool IncludesSkins,
    bool IsPreRestoreBackup,
    string? RestoredFrom,
    int PluginFileCount = 0,
    bool IncludesPlugins = false,
    bool IncludesKeymap = false,
    bool IncludesPreferences = false,
    int ManifestFileCount = 0,
    bool IncludesManifests = false,
    bool IncludesCustomCatalog = false,
    bool IsAutomaticUpdateBackup = false,
    string? UpdateNote = null);

public sealed record ProfileRestoreResult(
    ProfileBackupInfo RestoredArchive,
    string? SafetyBackupFileName,
    int FilesRestored);

/// <summary>
/// Archives the portable user data that is not kept in the Plugins tree:
/// PluginData (saved variables written by plugins) and ui/layouts/*.layout
/// (created in game with "/ui layout save NAME"). Restores always create a
/// safety archive first and use a same-volume staging/rollback swap.
/// </summary>
public sealed class ProfileBackupService
{
    public const int FormatVersion = 2;
    public const int MinSupportedFormatVersion = 1;
    public const int MaxFiles = 100_000;
    public const long MaxTotalBytes = 8L * 1024 * 1024 * 1024;
    private const long MaxManifestBytes = 128 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly string _backupDirectory;
    private readonly string _appVersion;
    private readonly AppPaths? _appPaths;

    public ProfileBackupService(string backupDirectory, string appVersion, AppPaths? appPaths = null)
    {
        _backupDirectory = backupDirectory;
        _appVersion = appVersion;
        _appPaths = appPaths;
    }

    public ProfileBackupContext GetContext(string pluginDirectory)
    {
        var fullPluginDirectory = Path.GetFullPath(pluginDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var gameDirectory = Directory.GetParent(fullPluginDirectory)?.FullName
            ?? throw new AppException("backup.no_game_directory", new { pluginDirectory });
        var pluginData = Path.Combine(gameDirectory, "PluginData");
        var layouts = Path.Combine(gameDirectory, "ui", "layouts");
        var skins = Path.Combine(gameDirectory, "ui", "skins");
        var plugins = fullPluginDirectory;
        var keymap = Path.Combine(gameDirectory, "lotro.keymap");
        var preferences = Path.Combine(gameDirectory, "UserPreferences.ini");
        var manifests = _appPaths?.ManifestsDirectory ?? "";
        var customCatalog = _appPaths?.CustomCatalogFile ?? "";
        return new ProfileBackupContext(
            gameDirectory,
            ReadSourceInfo(pluginData), ReadSourceInfo(layouts), ReadSourceInfo(skins),
            ReadSourceInfo(plugins), ReadFileSourceInfo(keymap), ReadFileSourceInfo(preferences),
            ReadSourceInfo(manifests), ReadFileSourceInfo(customCatalog));
    }

    public IReadOnlyList<ProfileBackupInfo> ListBackups()
    {
        if (!Directory.Exists(_backupDirectory)) return Array.Empty<ProfileBackupInfo>();
        var result = new List<ProfileBackupInfo>();
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(_backupDirectory, "*.zip", SearchOption.TopDirectoryOnly); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return result; }
        foreach (var file in files)
        {
            try
            {
                using var archive = ZipFile.OpenRead(file);
                var manifest = ReadManifest(archive);
                if (manifest is null || manifest.FormatVersion < MinSupportedFormatVersion ||
                    manifest.FormatVersion > FormatVersion) continue;
                if (!HasAnySource(manifest)) continue;
                result.Add(ToInfo(Path.GetFileName(file), new FileInfo(file).Length, manifest));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                // A corrupt archive is not offered for restore.
            }
        }
        return result.OrderByDescending(b => b.CreatedAtUtc).ThenByDescending(b => b.FileName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<ProfileBackupInfo> CreateBackupAsync(
        string pluginDirectory,
        bool preRestore = false,
        string? restoredFrom = null,
        CancellationToken cancellationToken = default,
        bool configOnly = false,
        bool automaticUpdate = false,
        string? updateNote = null)
    {
        var context = GetContext(pluginDirectory);
        var pluginFiles = context.PluginData.Exists ? EnumerateDataFiles(context.PluginData.Path) : new List<string>();
        var layoutFiles = context.Layouts.Exists ? EnumerateDataFiles(context.Layouts.Path) : new List<string>();
        var skinFiles = !configOnly && context.Skins.Exists ? EnumerateDataFiles(context.Skins.Path) : new List<string>();
        var installedPluginFiles = !configOnly && context.Plugins.Exists ? EnumerateDataFiles(context.Plugins.Path) : new List<string>();
        var manifestFiles = !configOnly && context.Manifests.Exists ? EnumerateDataFiles(context.Manifests.Path) : new List<string>();
        var singleFileCount = (context.Keymap.Exists ? 1 : 0) + (context.Preferences.Exists ? 1 : 0) +
                              (!configOnly && context.CustomCatalog.Exists ? 1 : 0);
        var archiveFileCount = pluginFiles.Count + layoutFiles.Count + skinFiles.Count +
                               installedPluginFiles.Count + manifestFiles.Count + singleFileCount;
        if (archiveFileCount == 0)
            throw new AppException("backup.nothing_to_save");
        if (archiveFileCount > MaxFiles)
            throw new AppException("backup.too_many_files", new { max = MaxFiles });
        var totalBytes = pluginFiles.Concat(layoutFiles).Concat(skinFiles).Concat(installedPluginFiles)
            .Concat(manifestFiles).Sum(f => SafeLength(f)) +
            (context.Keymap.Exists ? context.Keymap.TotalBytes : 0) +
            (context.Preferences.Exists ? context.Preferences.TotalBytes : 0) +
            (context.CustomCatalog.Exists ? context.CustomCatalog.TotalBytes : 0);
        if (totalBytes > MaxTotalBytes)
            throw new AppException("backup.too_large", new { maxBytes = MaxTotalBytes });

        Directory.CreateDirectory(_backupDirectory);
        var now = DateTimeOffset.UtcNow;
        var stem = preRestore ? "LOTRO-Profile-Backup-pre-restore"
            : automaticUpdate ? "LOTRO-Plugin-Config-Backup"
            : "LOTRO-Profile-Backup";
        var fileName = $"{stem}-{now:yyyyMMdd-HHmmssfff}.zip";
        var suffix = 1;
        while (File.Exists(Path.Combine(_backupDirectory, fileName)))
            fileName = $"{stem}-{now:yyyyMMdd-HHmmssfff}-{++suffix}.zip";
        var finalPath = Path.Combine(_backupDirectory, fileName);
        var tempPath = Path.Combine(_backupDirectory, $".{fileName}.tmp");
        ProfileArchiveManifest manifest;
        try
        {
            await using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, useAsync: true))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false, entryNameEncoding: Encoding.UTF8))
            {
                manifest = new ProfileArchiveManifest
                {
                    FormatVersion = FormatVersion,
                    CreatedAtUtc = now,
                    AppVersion = _appVersion,
                    PluginDataIncluded = context.PluginData.Exists,
                    LayoutsIncluded = context.Layouts.Exists,
                    SkinsIncluded = !configOnly && context.Skins.Exists,
                    PluginDataFiles = pluginFiles.Count,
                    LayoutFiles = layoutFiles.Count,
                    SkinFiles = skinFiles.Count,
                    PluginsIncluded = !configOnly && context.Plugins.Exists,
                    PluginFiles = installedPluginFiles.Count,
                    KeymapIncluded = context.Keymap.Exists,
                    PreferencesIncluded = context.Preferences.Exists,
                    ManifestsIncluded = !configOnly && context.Manifests.Exists,
                    ManifestFiles = manifestFiles.Count,
                    CustomCatalogIncluded = !configOnly && context.CustomCatalog.Exists,
                    IsPreRestoreBackup = preRestore,
                    RestoredFrom = restoredFrom,
                    IsAutomaticUpdateBackup = automaticUpdate,
                    UpdateNote = updateNote,
                };
                await WriteTextEntryAsync(archive, "manifest.json", JsonSerializer.Serialize(manifest, JsonOptions), cancellationToken);
                await AddFolderAsync(archive, context.PluginData, "PluginData", pluginFiles, cancellationToken);
                await AddFolderAsync(archive, context.Layouts, "ui/layouts", layoutFiles, cancellationToken);
                if (!configOnly)
                {
                    await AddFolderAsync(archive, context.Skins, "ui/skins", skinFiles, cancellationToken);
                    await AddFolderAsync(archive, context.Plugins, "Plugins", installedPluginFiles, cancellationToken);
                }
                await AddFileAsync(archive, context.Keymap, "lotro.keymap", cancellationToken);
                await AddFileAsync(archive, context.Preferences, "UserPreferences.ini", cancellationToken);
                if (!configOnly)
                {
                    await AddFolderAsync(archive, context.Manifests, "app/Manifests", manifestFiles, cancellationToken);
                    await AddFileAsync(archive, context.CustomCatalog, "app/custom-catalog.json", cancellationToken);
                }
            }
            File.Move(tempPath, finalPath);
            if (automaticUpdate) PruneAutomaticBackups(3);
            return ToInfo(fileName, new FileInfo(finalPath).Length, manifest);
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private void PruneAutomaticBackups(int keep)
    {
        foreach (var backup in ListBackups().Where(b => b.IsAutomaticUpdateBackup)
                     .OrderByDescending(b => b.CreatedAtUtc).ThenByDescending(b => b.FileName, StringComparer.OrdinalIgnoreCase)
                     .Skip(Math.Max(0, keep)))
        {
            try { File.Delete(Path.Combine(_backupDirectory, backup.FileName)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public async Task<ProfileRestoreResult> RestoreAsync(
        string pluginDirectory,
        string fileName,
        CancellationToken cancellationToken = default)
    {
        if (!IsValidBackupName(fileName))
            throw new AppException("backup.invalid_name");
        var archivePath = Path.Combine(_backupDirectory, fileName);
        if (!File.Exists(archivePath))
            throw new AppException("backup.not_found", new { fileName });

        var context = GetContext(pluginDirectory);
        ProfileArchiveManifest manifest;
        ProfileBackupInfo archiveInfo;
        try
        {
            using var archive = ZipFile.OpenRead(archivePath);
            manifest = ReadManifest(archive) ?? throw new AppException("backup.invalid_archive");
            if (manifest.FormatVersion < MinSupportedFormatVersion || manifest.FormatVersion > FormatVersion)
                throw new AppException("backup.unsupported_version", new { version = manifest.FormatVersion });
            archiveInfo = ToInfo(fileName, new FileInfo(archivePath).Length, manifest);
        }
        catch (InvalidDataException ex)
        {
            throw new AppException("backup.invalid_archive", innerException: ex);
        }
        if (!HasAnySource(manifest))
            throw new AppException("backup.invalid_archive");

        string? safetyBackupName = null;
        if (HasExistingContent(context))
        {
            var safety = await CreateBackupAsync(pluginDirectory, preRestore: true, restoredFrom: fileName, cancellationToken);
            safetyBackupName = safety.FileName;
        }

        var token = Guid.NewGuid().ToString("N");
        var gameStagingRoot = Path.Combine(context.GameDirectory, $".lpc-restore-{token}");
        var appStagingRoot = _appPaths is null ? null : Path.Combine(_appPaths.DataDirectory, $".lpc-restore-{token}");
        var createdGameStaging = false;
        var createdAppStaging = false;
        var swaps = new List<SwapInfo>();
        var filesRestored = 0;
        try
        {
            Directory.CreateDirectory(gameStagingRoot);
            createdGameStaging = true;
            var stagedPluginData = Path.Combine(gameStagingRoot, "PluginData");
            var stagedLayouts = Path.Combine(gameStagingRoot, "Layouts");
            var stagedSkins = Path.Combine(gameStagingRoot, "Skins");
            var stagedPlugins = Path.Combine(gameStagingRoot, "Plugins");
            var stagedKeymap = Path.Combine(gameStagingRoot, "lotro.keymap");
            var stagedPreferences = Path.Combine(gameStagingRoot, "UserPreferences.ini");
            Directory.CreateDirectory(stagedPluginData);
            Directory.CreateDirectory(stagedLayouts);
            Directory.CreateDirectory(stagedSkins);
            Directory.CreateDirectory(stagedPlugins);
            string? stagedManifests = null;
            var stagedCustomCatalog = "";
            if (appStagingRoot is not null)
            {
                Directory.CreateDirectory(appStagingRoot);
                createdAppStaging = true;
                stagedManifests = Path.Combine(appStagingRoot, "Manifests");
                stagedCustomCatalog = Path.Combine(appStagingRoot, "custom-catalog.json");
                Directory.CreateDirectory(stagedManifests);
            }

            using (var archive = ZipFile.OpenRead(archivePath))
            {
                long totalBytes = 0;
                var fileCount = 0;
                foreach (var entry in archive.Entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\')) continue;
                    string? normalized;
                    string[] segments;
                    try { normalized = ArchivePlanner.NormalizeEntryName(entry.FullName, out segments); }
                    catch (AppException ex) { throw new AppException("backup.unsafe_archive", new { entry = entry.FullName }, innerException: ex); }
                    if (normalized is null) continue;
                    if (normalized == "manifest.json") continue;
                    string? destination = null;
                    if (manifest.PluginDataIncluded && segments.Length > 1 && segments[0].Equals("PluginData", StringComparison.OrdinalIgnoreCase))
                        destination = InstallPaths.ResolveUnderRoot(stagedPluginData, string.Join('/', segments.Skip(1)));
                    else if (manifest.LayoutsIncluded && segments.Length > 2 &&
                             segments[0].Equals("ui", StringComparison.OrdinalIgnoreCase) &&
                             segments[1].Equals("layouts", StringComparison.OrdinalIgnoreCase))
                        destination = InstallPaths.ResolveUnderRoot(stagedLayouts, string.Join('/', segments.Skip(2)));
                    else if (manifest.SkinsIncluded && segments.Length > 2 &&
                             segments[0].Equals("ui", StringComparison.OrdinalIgnoreCase) &&
                             segments[1].Equals("skins", StringComparison.OrdinalIgnoreCase))
                        destination = InstallPaths.ResolveUnderRoot(stagedSkins, string.Join('/', segments.Skip(2)));
                    else if (manifest.PluginsIncluded && segments.Length > 1 && segments[0].Equals("Plugins", StringComparison.OrdinalIgnoreCase))
                        destination = InstallPaths.ResolveUnderRoot(stagedPlugins, string.Join('/', segments.Skip(1)));
                    else if (manifest.KeymapIncluded && normalized.Equals("lotro.keymap", StringComparison.OrdinalIgnoreCase))
                        destination = stagedKeymap;
                    else if (manifest.PreferencesIncluded && normalized.Equals("UserPreferences.ini", StringComparison.OrdinalIgnoreCase))
                        destination = stagedPreferences;
                    else if (manifest.ManifestsIncluded && stagedManifests is not null && segments.Length > 2 &&
                             segments[0].Equals("app", StringComparison.OrdinalIgnoreCase) &&
                             segments[1].Equals("Manifests", StringComparison.OrdinalIgnoreCase))
                        destination = InstallPaths.ResolveUnderRoot(stagedManifests, string.Join('/', segments.Skip(2)));
                    else if (manifest.CustomCatalogIncluded && stagedCustomCatalog.Length > 0 &&
                             normalized.Equals("app/custom-catalog.json", StringComparison.OrdinalIgnoreCase))
                        destination = stagedCustomCatalog;
                    if (destination is null)
                        throw new AppException("backup.unsafe_archive", new { entry = normalized });
                    fileCount++;
                    if (fileCount > MaxFiles) throw new AppException("backup.too_many_files", new { max = MaxFiles });
                    totalBytes += entry.Length;
                    if (totalBytes > MaxTotalBytes) throw new AppException("backup.too_large", new { maxBytes = MaxTotalBytes });
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    await using var source = entry.Open();
                    await using var target = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                    await source.CopyToAsync(target, cancellationToken);
                    filesRestored++;
                }
            }

            if (manifest.PluginDataIncluded)
            {
                swaps.Add(SwapPath(context.PluginData.Path, stagedPluginData, token, "PluginData", isDirectory: true));
            }
            if (manifest.LayoutsIncluded)
            {
                swaps.Add(SwapPath(context.Layouts.Path, stagedLayouts, token, "Layouts", isDirectory: true));
            }
            if (manifest.SkinsIncluded)
            {
                swaps.Add(SwapPath(context.Skins.Path, stagedSkins, token, "Skins", isDirectory: true));
            }
            if (manifest.PluginsIncluded)
            {
                swaps.Add(SwapPath(context.Plugins.Path, stagedPlugins, token, "Plugins", isDirectory: true));
            }
            if (manifest.KeymapIncluded)
            {
                swaps.Add(SwapPath(context.Keymap.Path, stagedKeymap, token, "Keymap", isDirectory: false));
            }
            if (manifest.PreferencesIncluded)
            {
                swaps.Add(SwapPath(context.Preferences.Path, stagedPreferences, token, "Preferences", isDirectory: false));
            }
            if (manifest.ManifestsIncluded && stagedManifests is not null)
            {
                swaps.Add(SwapPath(context.Manifests.Path, stagedManifests, token, "Manifests", isDirectory: true));
            }
            if (manifest.CustomCatalogIncluded && stagedCustomCatalog.Length > 0)
            {
                swaps.Add(SwapPath(context.CustomCatalog.Path, stagedCustomCatalog, token, "CustomCatalog", isDirectory: false));
            }

            // A safety archive must be able to restore the exact previous presence of a source:
            // a source absent before the restore stays absent after restoring that safety archive.
            if (manifest.IsPreRestoreBackup)
            {
                if (!manifest.PluginDataIncluded) AddAbsentSourceSwap(context.PluginData.Path, token, "PluginData", true, swaps);
                if (!manifest.LayoutsIncluded) AddAbsentSourceSwap(context.Layouts.Path, token, "Layouts", true, swaps);
                if (!manifest.SkinsIncluded) AddAbsentSourceSwap(context.Skins.Path, token, "Skins", true, swaps);
                if (manifest.FormatVersion >= 2)
                {
                    if (!manifest.PluginsIncluded) AddAbsentSourceSwap(context.Plugins.Path, token, "Plugins", true, swaps);
                    if (!manifest.KeymapIncluded) AddAbsentSourceSwap(context.Keymap.Path, token, "Keymap", false, swaps);
                    if (!manifest.PreferencesIncluded) AddAbsentSourceSwap(context.Preferences.Path, token, "Preferences", false, swaps);
                    if (!manifest.ManifestsIncluded) AddAbsentSourceSwap(context.Manifests.Path, token, "Manifests", true, swaps);
                    if (!manifest.CustomCatalogIncluded) AddAbsentSourceSwap(context.CustomCatalog.Path, token, "CustomCatalog", false, swaps);
                }
            }

            foreach (var swap in swaps)
            {
                if (swap.OldPath is not null)
                {
                    try
                    {
                        if (swap.IsDirectory) Directory.Delete(swap.OldPath, recursive: true);
                        else File.Delete(swap.OldPath);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
            }
            TryDeleteDirectory(gameStagingRoot);
            if (appStagingRoot is not null) TryDeleteDirectory(appStagingRoot);
            return new ProfileRestoreResult(archiveInfo, safetyBackupName, filesRestored);
        }
        catch (OperationCanceledException)
        {
            RollbackSwaps(swaps);
            if (createdGameStaging) TryDeleteDirectory(gameStagingRoot);
            if (createdAppStaging && appStagingRoot is not null) TryDeleteDirectory(appStagingRoot);
            throw;
        }
        catch (Exception ex)
        {
            try { RollbackSwaps(swaps); }
            catch (Exception rollbackError)
            {
                throw new AppException(
                    "backup.restore_rollback_failed",
                    new { safetyBackupName, rollbackError = rollbackError.Message },
                    innerException: ex);
            }
            finally
            {
                if (createdGameStaging) TryDeleteDirectory(gameStagingRoot);
                if (createdAppStaging && appStagingRoot is not null) TryDeleteDirectory(appStagingRoot);
            }
            if (ex is AppException app) throw new AppException(app.Code, app.Details, app.Message, app);
            throw new AppException(
                "backup.restore_failed",
                new { safetyBackupName, message = ex.Message },
                innerException: ex);
        }
    }

    public string DeleteBackup(string fileName)
    {
        if (!IsValidBackupName(fileName))
            throw new AppException("backup.invalid_name");
        var archivePath = Path.Combine(_backupDirectory, fileName);
        if (!File.Exists(archivePath))
            throw new AppException("backup.not_found", new { fileName });
        try
        {
            File.Delete(archivePath);
            return fileName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new AppException("backup.delete_failed", new { fileName, message = ex.Message }, innerException: ex);
        }
    }

    private static bool IsValidBackupName(string? fileName) =>
        !string.IsNullOrWhiteSpace(fileName) &&
        string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal) &&
        fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

    private static SwapInfo SwapPath(string target, string staged, string token, string label, bool isDirectory)
    {
        if (string.IsNullOrWhiteSpace(target))
            throw new AppException("backup.invalid_archive");
        if (isDirectory && File.Exists(target))
            throw new AppException("backup.target_is_file", new { path = target });
        if (!isDirectory && Directory.Exists(target))
            throw new AppException("backup.target_is_directory", new { path = target });
        var oldPath = (string?)null;
        if (isDirectory ? Directory.Exists(target) : File.Exists(target))
        {
            oldPath = target.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + $".lpc-old-{token}-{label}";
            if (isDirectory) Directory.Move(target, oldPath);
            else File.Move(target, oldPath);
        }
        try
        {
            var parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            if (isDirectory) Directory.Move(staged, target);
            else File.Move(staged, target);
            return new SwapInfo(target, oldPath, isDirectory);
        }
        catch
        {
            if (oldPath is not null && !(isDirectory ? Directory.Exists(target) : File.Exists(target)))
            {
                try
                {
                    if (isDirectory) Directory.Move(oldPath, target);
                    else File.Move(oldPath, target);
                }
                catch (IOException) { }
            }
            throw;
        }
    }

    private static void RollbackSwaps(List<SwapInfo> swaps)
    {
        for (var i = swaps.Count - 1; i >= 0; i--)
        {
            var swap = swaps[i];
            if (swap.IsDirectory && Directory.Exists(swap.Target)) Directory.Delete(swap.Target, recursive: true);
            if (!swap.IsDirectory && File.Exists(swap.Target)) File.Delete(swap.Target);
            if (swap.OldPath is not null &&
                (swap.IsDirectory ? Directory.Exists(swap.OldPath) : File.Exists(swap.OldPath)))
            {
                var parent = Path.GetDirectoryName(swap.Target);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                if (swap.IsDirectory) Directory.Move(swap.OldPath, swap.Target);
                else File.Move(swap.OldPath, swap.Target);
            }
        }
    }

    private sealed record SwapInfo(string Target, string? OldPath, bool IsDirectory);

    private static void AddAbsentSourceSwap(string target, string token, string label, bool isDirectory, List<SwapInfo> swaps)
    {
        if (string.IsNullOrWhiteSpace(target)) return;
        if (!(isDirectory ? Directory.Exists(target) : File.Exists(target)))
        {
            return;
        }
        var oldPath = target.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + $".lpc-old-{token}-{label}";
        if (isDirectory) Directory.Move(target, oldPath);
        else File.Move(target, oldPath);
        swaps.Add(new SwapInfo(target, oldPath, isDirectory));
    }

    private static async Task AddFolderAsync(
        ZipArchive archive,
        ProfileSourceInfo source,
        string prefix,
        IReadOnlyList<string> files,
        CancellationToken cancellationToken)
    {
        if (!source.Exists) return;
        if (files.Count == 0)
        {
            archive.CreateEntry(prefix + "/");
            return;
        }
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(source.Path, file).Replace('\\', '/');
            var entryName = prefix + "/" + relative;
            var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
            await using var output = entry.Open();
            await using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 81920, useAsync: true);
            await input.CopyToAsync(output, cancellationToken);
        }
    }

    private static async Task WriteTextEntryAsync(ZipArchive archive, string name, string content, CancellationToken cancellationToken)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        await using var stream = entry.Open();
        var bytes = Encoding.UTF8.GetBytes(content);
        await stream.WriteAsync(bytes, cancellationToken);
    }

    private static async Task AddFileAsync(ZipArchive archive, ProfileSourceInfo source, string entryName, CancellationToken cancellationToken)
    {
        if (!source.Exists || string.IsNullOrWhiteSpace(source.Path)) return;
        var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        await using var output = entry.Open();
        await using var input = new FileStream(source.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 81920, useAsync: true);
        await input.CopyToAsync(output, cancellationToken);
    }

    private static ProfileSourceInfo ReadSourceInfo(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return new ProfileSourceInfo("", false, 0, 0);
        if (!Directory.Exists(path)) return new ProfileSourceInfo(path, false, 0, 0);
        try
        {
            var files = EnumerateDataFiles(path);
            return new ProfileSourceInfo(path, true, files.Count, files.Sum(SafeLength));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ProfileSourceInfo(path, false, 0, 0);
        }
    }

    private static ProfileSourceInfo ReadFileSourceInfo(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return new ProfileSourceInfo(path, false, 0, 0);
        try { return new ProfileSourceInfo(path, true, 1, new FileInfo(path).Length); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ProfileSourceInfo(path, false, 0, 0);
        }
    }

    private static bool HasAnySource(ProfileArchiveManifest manifest) =>
        manifest.PluginDataIncluded || manifest.LayoutsIncluded || manifest.SkinsIncluded ||
        manifest.PluginsIncluded || manifest.KeymapIncluded || manifest.PreferencesIncluded ||
        manifest.ManifestsIncluded || manifest.CustomCatalogIncluded;

    private static bool HasExistingContent(ProfileBackupContext context) =>
        (context.PluginData.Exists && context.PluginData.FileCount > 0) ||
        (context.Layouts.Exists && context.Layouts.FileCount > 0) ||
        (context.Skins.Exists && context.Skins.FileCount > 0) ||
        context.Plugins.FileCount > 0 || context.Keymap.Exists || context.Preferences.Exists ||
        (context.Manifests.Exists && context.Manifests.FileCount > 0) || context.CustomCatalog.Exists;

    private static List<string> EnumerateDataFiles(string root)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        return Directory.EnumerateFiles(root, "*", options).ToList();
    }

    private static long SafeLength(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static ProfileArchiveManifest? ReadManifest(ZipArchive archive)
    {
        var entry = archive.GetEntry("manifest.json");
        if (entry is null || entry.Length > MaxManifestBytes) return null;
        try
        {
            using var stream = entry.Open();
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return JsonSerializer.Deserialize<ProfileArchiveManifest>(reader.ReadToEnd(), JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static ProfileBackupInfo ToInfo(string fileName, long sizeBytes, ProfileArchiveManifest manifest) =>
        new(fileName,
            manifest.CreatedAtUtc,
            sizeBytes,
            manifest.PluginDataFiles + manifest.LayoutFiles + manifest.SkinFiles +
            manifest.PluginFiles + manifest.ManifestFiles +
            (manifest.KeymapIncluded ? 1 : 0) + (manifest.PreferencesIncluded ? 1 : 0) +
            (manifest.CustomCatalogIncluded ? 1 : 0),
            manifest.PluginDataFiles,
            manifest.LayoutFiles,
            manifest.SkinFiles,
            manifest.PluginDataIncluded,
            manifest.LayoutsIncluded,
            manifest.SkinsIncluded,
            manifest.IsPreRestoreBackup,
            manifest.RestoredFrom,
            manifest.PluginFiles,
            manifest.PluginsIncluded,
            manifest.KeymapIncluded,
            manifest.PreferencesIncluded,
            manifest.ManifestFiles,
            manifest.ManifestsIncluded,
            manifest.CustomCatalogIncluded,
            manifest.IsAutomaticUpdateBackup,
            manifest.UpdateNote);

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

public sealed class ProfileArchiveManifest
{
    public int FormatVersion { get; set; } = 1;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string AppVersion { get; set; } = "";
    public bool PluginDataIncluded { get; set; }
    public bool LayoutsIncluded { get; set; }
    public int PluginDataFiles { get; set; }
    public int LayoutFiles { get; set; }
    public bool SkinsIncluded { get; set; }
    public int SkinFiles { get; set; }
    public bool PluginsIncluded { get; set; }
    public int PluginFiles { get; set; }
    public bool KeymapIncluded { get; set; }
    public bool PreferencesIncluded { get; set; }
    public bool ManifestsIncluded { get; set; }
    public int ManifestFiles { get; set; }
    public bool CustomCatalogIncluded { get; set; }
    public bool IsPreRestoreBackup { get; set; }
    public string? RestoredFrom { get; set; }
    public bool IsAutomaticUpdateBackup { get; set; }
    public string? UpdateNote { get; set; }
}
