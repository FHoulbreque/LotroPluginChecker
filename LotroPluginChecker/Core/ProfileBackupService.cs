using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace LotroPluginChecker.Core;

public sealed record ProfileSourceInfo(string Path, bool Exists, int FileCount, long TotalBytes);

public sealed record ProfileBackupContext(
    string GameDirectory,
    ProfileSourceInfo PluginData,
    ProfileSourceInfo Layouts,
    ProfileSourceInfo Skins);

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
    string? RestoredFrom);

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
    public const int FormatVersion = 1;
    public const int MaxFiles = 20_000;
    public const long MaxTotalBytes = 2L * 1024 * 1024 * 1024;
    private const long MaxManifestBytes = 128 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly string _backupDirectory;
    private readonly string _appVersion;

    public ProfileBackupService(string backupDirectory, string appVersion)
    {
        _backupDirectory = backupDirectory;
        _appVersion = appVersion;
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
        return new ProfileBackupContext(gameDirectory, ReadSourceInfo(pluginData), ReadSourceInfo(layouts), ReadSourceInfo(skins));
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
                if (manifest is null || manifest.FormatVersion != FormatVersion) continue;
                if (!manifest.PluginDataIncluded && !manifest.LayoutsIncluded && !manifest.SkinsIncluded) continue;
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
        CancellationToken cancellationToken = default)
    {
        var context = GetContext(pluginDirectory);
        var pluginFiles = context.PluginData.Exists ? EnumerateDataFiles(context.PluginData.Path) : new List<string>();
        var layoutFiles = context.Layouts.Exists ? EnumerateDataFiles(context.Layouts.Path) : new List<string>();
        var skinFiles = context.Skins.Exists ? EnumerateDataFiles(context.Skins.Path) : new List<string>();
        if (pluginFiles.Count + layoutFiles.Count + skinFiles.Count == 0)
            throw new AppException("backup.nothing_to_save");
        if (pluginFiles.Count + layoutFiles.Count + skinFiles.Count > MaxFiles)
            throw new AppException("backup.too_many_files", new { max = MaxFiles });
        var totalBytes = pluginFiles.Concat(layoutFiles).Concat(skinFiles).Sum(f => SafeLength(f));
        if (totalBytes > MaxTotalBytes)
            throw new AppException("backup.too_large", new { maxBytes = MaxTotalBytes });

        Directory.CreateDirectory(_backupDirectory);
        var now = DateTimeOffset.UtcNow;
        var stem = preRestore ? "LOTRO-Profile-Backup-pre-restore" : "LOTRO-Profile-Backup";
        var fileName = $"{stem}-{now:yyyyMMdd-HHmmssfff}.zip";
        var suffix = 1;
        while (File.Exists(Path.Combine(_backupDirectory, fileName)))
            fileName = $"{stem}-{now:yyyyMMdd-HHmmssfff}-{++suffix}.zip";
        var finalPath = Path.Combine(_backupDirectory, fileName);
        var tempPath = Path.Combine(_backupDirectory, $".{fileName}.tmp");
        try
        {
            await using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, useAsync: true))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false, entryNameEncoding: Encoding.UTF8))
            {
                var manifest = new ProfileArchiveManifest
                {
                    FormatVersion = FormatVersion,
                    CreatedAtUtc = now,
                    AppVersion = _appVersion,
                    PluginDataIncluded = context.PluginData.Exists,
                    LayoutsIncluded = context.Layouts.Exists,
                    SkinsIncluded = context.Skins.Exists,
                    PluginDataFiles = pluginFiles.Count,
                    LayoutFiles = layoutFiles.Count,
                    SkinFiles = skinFiles.Count,
                    IsPreRestoreBackup = preRestore,
                    RestoredFrom = restoredFrom,
                };
                await WriteTextEntryAsync(archive, "manifest.json", JsonSerializer.Serialize(manifest, JsonOptions), cancellationToken);
                await AddFolderAsync(archive, context.PluginData, "PluginData", pluginFiles, cancellationToken);
                await AddFolderAsync(archive, context.Layouts, "ui/layouts", layoutFiles, cancellationToken);
                await AddFolderAsync(archive, context.Skins, "ui/skins", skinFiles, cancellationToken);
            }
            File.Move(tempPath, finalPath);
            var info = new ProfileBackupInfo(
                fileName,
                now,
                new FileInfo(finalPath).Length,
                pluginFiles.Count + layoutFiles.Count + skinFiles.Count,
                pluginFiles.Count,
                layoutFiles.Count,
                skinFiles.Count,
                context.PluginData.Exists,
                context.Layouts.Exists,
                context.Skins.Exists,
                preRestore,
                restoredFrom);
            return info;
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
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
            if (manifest.FormatVersion != FormatVersion)
                throw new AppException("backup.unsupported_version", new { version = manifest.FormatVersion });
            archiveInfo = ToInfo(fileName, new FileInfo(archivePath).Length, manifest);
        }
        catch (InvalidDataException ex)
        {
            throw new AppException("backup.invalid_archive", innerException: ex);
        }
        if (!manifest.PluginDataIncluded && !manifest.LayoutsIncluded && !manifest.SkinsIncluded)
            throw new AppException("backup.invalid_archive");

        string? safetyBackupName = null;
        if ((context.PluginData.Exists && context.PluginData.FileCount > 0) ||
            (context.Layouts.Exists && context.Layouts.FileCount > 0) ||
            (context.Skins.Exists && context.Skins.FileCount > 0))
        {
            var safety = await CreateBackupAsync(pluginDirectory, preRestore: true, restoredFrom: fileName, cancellationToken);
            safetyBackupName = safety.FileName;
        }

        var token = Guid.NewGuid().ToString("N");
        var stagingRoot = Path.Combine(context.GameDirectory, $".lpc-restore-{token}");
        var createdStaging = false;
        var swaps = new List<SwapInfo>();
        var filesRestored = 0;
        try
        {
            Directory.CreateDirectory(stagingRoot);
            createdStaging = true;
            var stagedPluginData = Path.Combine(stagingRoot, "PluginData");
            var stagedLayouts = Path.Combine(stagingRoot, "Layouts");
            var stagedSkins = Path.Combine(stagingRoot, "Skins");
            Directory.CreateDirectory(stagedPluginData);
            Directory.CreateDirectory(stagedLayouts);
            Directory.CreateDirectory(stagedSkins);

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
                swaps.Add(SwapDirectory(context.PluginData.Path, stagedPluginData, token, "PluginData"));
            }
            if (manifest.LayoutsIncluded)
            {
                swaps.Add(SwapDirectory(context.Layouts.Path, stagedLayouts, token, "Layouts"));
            }
            if (manifest.SkinsIncluded)
            {
                swaps.Add(SwapDirectory(context.Skins.Path, stagedSkins, token, "Skins"));
            }

            // A safety archive must be able to restore the exact previous presence of a source:
            // a source absent before the restore stays absent after restoring that safety archive.
            if (manifest.IsPreRestoreBackup)
            {
                if (!manifest.PluginDataIncluded) AddAbsentSourceSwap(context.PluginData.Path, token, "PluginData", swaps);
                if (!manifest.LayoutsIncluded) AddAbsentSourceSwap(context.Layouts.Path, token, "Layouts", swaps);
                if (!manifest.SkinsIncluded) AddAbsentSourceSwap(context.Skins.Path, token, "Skins", swaps);
            }

            foreach (var swap in swaps)
            {
                if (swap.OldPath is not null)
                {
                    try { if (Directory.Exists(swap.OldPath)) Directory.Delete(swap.OldPath, recursive: true); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
            }
            TryDeleteDirectory(stagingRoot);
            return new ProfileRestoreResult(archiveInfo, safetyBackupName, filesRestored);
        }
        catch (OperationCanceledException)
        {
            RollbackSwaps(swaps);
            if (createdStaging) TryDeleteDirectory(stagingRoot);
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
                if (createdStaging) TryDeleteDirectory(stagingRoot);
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

    private static SwapInfo SwapDirectory(string target, string staged, string token, string label)
    {
        if (File.Exists(target))
            throw new AppException("backup.target_is_file", new { path = target });
        var oldPath = (string?)null;
        if (Directory.Exists(target))
        {
            oldPath = target.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + $".lpc-old-{token}-{label}";
            Directory.Move(target, oldPath);
        }
        try
        {
            var parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            Directory.Move(staged, target);
            return new SwapInfo(target, oldPath);
        }
        catch
        {
            if (oldPath is not null && Directory.Exists(oldPath) && !Directory.Exists(target))
            {
                try { Directory.Move(oldPath, target); }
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
            if (Directory.Exists(swap.Target)) Directory.Delete(swap.Target, recursive: true);
            if (swap.OldPath is not null && Directory.Exists(swap.OldPath))
            {
                var parent = Path.GetDirectoryName(swap.Target);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                Directory.Move(swap.OldPath, swap.Target);
            }
        }
    }

    private sealed record SwapInfo(string Target, string? OldPath);

    private static void AddAbsentSourceSwap(string target, string token, string label, List<SwapInfo> swaps)
    {
        if (!Directory.Exists(target))
        {
            if (File.Exists(target))
                throw new AppException("backup.target_is_file", new { path = target });
            return;
        }
        var oldPath = target.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + $".lpc-old-{token}-{label}";
        Directory.Move(target, oldPath);
        swaps.Add(new SwapInfo(target, oldPath));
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

    private static ProfileSourceInfo ReadSourceInfo(string path)
    {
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
            manifest.PluginDataFiles + manifest.LayoutFiles + manifest.SkinFiles,
            manifest.PluginDataFiles,
            manifest.LayoutFiles,
            manifest.SkinFiles,
            manifest.PluginDataIncluded,
            manifest.LayoutsIncluded,
            manifest.SkinsIncluded,
            manifest.IsPreRestoreBackup,
            manifest.RestoredFrom);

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
    public bool IsPreRestoreBackup { get; set; }
    public string? RestoredFrom { get; set; }
}
