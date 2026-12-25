using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace LotroPluginChecker.Core;

public sealed class PluginInstallService
{
    private readonly AppPaths _paths;
    private readonly AddonDownloader _downloader;
    private readonly InstalledPluginScanner _scanner;
    private readonly ManifestStore _manifestStore;
    private readonly DownloadCacheService _downloadCache;
    private readonly ProfileBackupService _profileBackups;
    private readonly PluginUpdateJournal _updateJournal;

    public PluginInstallService(AppPaths paths, AddonDownloader downloader)
    {
        _paths = paths;
        _downloader = downloader;
        _scanner = new InstalledPluginScanner();
        _manifestStore = new ManifestStore(paths.ManifestsDirectory);
        _downloadCache = new DownloadCacheService(paths.DownloadsDirectory);
        var version = typeof(PluginInstallService).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "0.0.0";
        _profileBackups = new ProfileBackupService(paths.ProfileBackupsDirectory, version, paths);
        _updateJournal = new PluginUpdateJournal(paths.UpdateJournalFile);
    }

    public async Task<InstallSummary> InstallAsync(
        string pluginRoot,
        FeedSnapshot feed,
        IReadOnlyList<int> requestedIds,
        bool force,
        BrowserSession session,
        IProgress<InstallProgress>? progress = null,
        CancellationToken cancellationToken = default,
        IReadOnlyDictionary<int, string>? localArchives = null,
        IReadOnlySet<int>? stripCompendiumIds = null,
        IReadOnlySet<int>? allowVersionChangeIds = null)
    {
        if (!Directory.Exists(pluginRoot))
            throw new AppException("directory.missing", new { path = pluginRoot });
        if (string.IsNullOrWhiteSpace(session.UserAgent))
            throw new AppException("session.missing_user_agent");

        var feedById = feed.Items.ToDictionary(i => i.Id);
        var initial = requestedIds.Where(id => id >= 0).Distinct().ToList();
        if (initial.Count == 0) return new InstallSummary(Array.Empty<InstallResult>());

        var manifests = await _manifestStore.LoadAllAsync(cancellationToken);
        var installed = await Task.Run(() => _scanner.Scan(pluginRoot, manifests), cancellationToken);
        var installedById = installed.Plugins.Where(p => p.Id is >= 0)
            .GroupBy(p => p.Id!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        var queue = new Queue<(int Id, bool IsInitial)>(initial.Select(id => (id, true)));
        var queued = new HashSet<int>(initial);
        var initialSet = new HashSet<int>(initial);
        var processed = new HashSet<int>();
        var results = new List<InstallResult>();
        var totalEstimate = initial.Count;
        var index = 0;
        var versionChangeIds = allowVersionChangeIds ?? new HashSet<int>();

        bool WillChangeExisting(int id)
        {
            if (!installedById.TryGetValue(id, out var installations) ||
                installations.FirstOrDefault() is not { } installedPlugin ||
                !feedById.TryGetValue(id, out var feedItem))
                return false;
            if (force || versionChangeIds.Contains(id)) return true;
            var relation = VersionComparer.CompareRemoteToInstalled(feedItem.Version, installedPlugin.Version);
            return relation is not (VersionRelation.Equal or VersionRelation.RemoteOlder);
        }

        var backupTarget = initial.Where(WillChangeExisting)
            .Select(id => new { Id = id, Existing = installedById[id][0], Feed = feedById[id] })
            .FirstOrDefault();
        var batchConfigBackup = "";
        var journalItems = new List<PluginUpdateBundleItem>();
        static string ActionFor(string previousVersion, string newVersion)
        {
            var relation = VersionComparer.CompareRemoteToInstalled(newVersion, previousVersion);
            return relation switch
            {
                VersionRelation.RemoteNewer => "update",
                VersionRelation.RemoteOlder => "downgrade",
                VersionRelation.Equal => "reinstall",
                _ => "change",
            };
        }
        if (backupTarget is not null)
        {
            progress?.Report(new InstallProgress(
                "configBackup", backupTarget.Id, backupTarget.Feed.Name, 1, totalEstimate,
                0, 0, 0, false, null));
            try
            {
                var snapshot = await _profileBackups.CreateBackupAsync(
                    pluginRoot,
                    cancellationToken: cancellationToken,
                    configOnly: true,
                    automaticUpdate: true,
                    updateNote: $"{initial.Count} plugin update(s)");
                batchConfigBackup = snapshot.FileName;
            }
            catch (Exception ex) when (ex is AppException or IOException or UnauthorizedAccessException)
            {
                // A missing/unreadable config must never prevent plugin updates.
            }
        }

        while (queue.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (id, _) = queue.Dequeue();
            if (!processed.Add(id)) continue;
            index++;
            var isInitial = initialSet.Contains(id);
            if (!feedById.TryGetValue(id, out var item))
            {
                var result = new InstallResult(id, $"#{id}", OperationOutcome.Failed, "catalog.missing", null, !isInitial, 0);
                results.Add(result);
                progress?.Report(new InstallProgress("failed", id, result.Name, index, totalEstimate, 1, 0, 0, !isInitial, result.MessageCode));
                continue;
            }

            installedById.TryGetValue(id, out var existingInstallations);
            var existing = existingInstallations?.FirstOrDefault();
            var versionChangeRequested = isInitial && allowVersionChangeIds?.Contains(id) == true;
            if (existing is not null && !(force && isInitial) && !versionChangeRequested)
            {
                var relation = VersionComparer.CompareRemoteToInstalled(item.Version, existing.Version);
                if (relation is VersionRelation.Equal or VersionRelation.RemoteOlder)
                {
                    var outcome = relation == VersionRelation.Equal ? OperationOutcome.UpToDate : OperationOutcome.Skipped;
                    var code = relation == VersionRelation.Equal ? "install.already_up_to_date" : "install.local_version_newer";
                    var skip = new InstallResult(id, item.Name, outcome, code, existing.Version, !isInitial, 0);
                    results.Add(skip);
                    progress?.Report(new InstallProgress("skipped", id, item.Name, index, totalEstimate, 1, 0, 0, !isInitial, code));
                    continue;
                }
            }

            var token = Guid.NewGuid().ToString("N");
            var zipPath = Path.Combine(_paths.DownloadsDirectory, $"{id}-{token}.zip");
            var staging = Path.Combine(_paths.StagingDirectory, $"{id}-{token}");
            try
            {
                progress?.Report(new InstallProgress("starting", id, item.Name, index, totalEstimate, 0, 0, item.SizeBytes, !isInitial, null));
                var cachedArchive = _downloadCache.TryGetUsableArchive(item);
                string? localArchivePath = null;
                var isLocalArchive = localArchives is not null &&
                                     localArchives.TryGetValue(id, out localArchivePath) &&
                                     !string.IsNullOrWhiteSpace(localArchivePath);
                long downloadedBytes;
                if (isLocalArchive)
                {
                    File.Copy(localArchivePath!, zipPath, overwrite: true);
                    downloadedBytes = new FileInfo(zipPath).Length;
                }
                else if (cachedArchive is not null)
                {
                    File.Copy(cachedArchive, zipPath, overwrite: true);
                    downloadedBytes = new FileInfo(zipPath).Length;
                }
                else
                {
                    var receipt = await _downloader.DownloadAsync(item, session, zipPath, (received, total) =>
                    {
                        var fraction = total > 0 ? Math.Clamp((double)received / total, 0, 1) * 0.72 : 0.36;
                        progress?.Report(new InstallProgress("downloading", id, item.Name, index, totalEstimate, fraction, received, total, !isInitial, null));
                    }, cancellationToken);
                    downloadedBytes = receipt.Bytes;
                }

                VerifyMd5(item, zipPath);
                progress?.Report(new InstallProgress("verifying", id, item.Name, index, totalEstimate, 0.75, downloadedBytes, downloadedBytes, !isInitial, null));

                ArchivePlan plan;
                try
                {
                    using var archive = ZipFile.OpenRead(zipPath);
                    plan = ArchivePlanner.Plan(archive, item.FileName);
                    if (stripCompendiumIds is not null && stripCompendiumIds.Contains(id) &&
                        plan.CompendiumTargetPath is not null)
                    {
                        // A locally installed custom package gets its own local identity.
                        // Keep its dependency information already read into plan.Dependencies,
                        // but do not leave a compendium descriptor that would make the scanner
                        // report the same files a second time under the embedded author ID.
                        plan = plan with
                        {
                            Files = plan.Files.Where(f => !f.TargetPath.EndsWith(".plugincompendium", StringComparison.OrdinalIgnoreCase)).ToList(),
                            CompendiumTargetPath = null,
                        };
                    }
                    var extractionClock = Stopwatch.StartNew();
                    long lastExtractionReport = -1;
                    Action<ZipInstaller.ExtractionProgress>? extractionProgress = progress is null
                        ? null
                        : extracted =>
                        {
                            var isFinal = extracted.FilesCompleted >= extracted.FilesTotal;
                            var now = extractionClock.ElapsedMilliseconds;
                            // Thousands of DOM updates are much slower than the disk I/O.
                            // Keep exact counters, but coalesce UI notifications for big plugins.
                            if (plan.Files.Count > 100 && !isFinal &&
                                lastExtractionReport >= 0 && now - lastExtractionReport < 75)
                                return;
                            lastExtractionReport = now;
                            var ratio = extracted.BytesTotal > 0
                                ? Math.Clamp((double)extracted.BytesExtracted / extracted.BytesTotal, 0, 1)
                                : extracted.FilesTotal > 0
                                    ? (double)extracted.FilesCompleted / extracted.FilesTotal
                                    : 0;
                            progress.Report(new InstallProgress(
                                "extracting", id, item.Name, index, totalEstimate,
                                0.75 + ratio * 0.15,
                                extracted.BytesExtracted, extracted.BytesTotal,
                                !isInitial, null,
                                extracted.FilesCompleted, extracted.FilesTotal, extracted.CurrentFile));
                        };
                    await ZipInstaller.ExtractToStagingAsync(plan, staging, cancellationToken, extractionProgress);
                }
                catch (InvalidDataException ex)
                {
                    throw new AppException("archive.invalid_zip", innerException: ex);
                }

                // Dependencies are read from the downloaded compendium, just like LPC did.
                foreach (var dependency in plan.Dependencies)
                {
                    if (dependency == id || queued.Contains(dependency) || installedById.ContainsKey(dependency)) continue;
                    if (!feedById.TryGetValue(dependency, out var dependencyItem))
                    {
                        results.Add(new InstallResult(
                            dependency,
                            $"#{dependency}",
                            OperationOutcome.Skipped,
                            "dependency.missing_from_feed",
                            item.Name,
                            true,
                            0));
                        continue;
                    }
                    queued.Add(dependency);
                    queue.Enqueue((dependency, false));
                    totalEstimate++;
                    progress?.Report(new InstallProgress("dependency", dependency, dependencyItem.Name, index, totalEstimate, 0, 0, 0, true, "dependency.queued"));
                }

                var configBackup = batchConfigBackup;
                var firstTarget = plan.Files.Count > 0 ? plan.Files[0].TargetPath : "";
                progress?.Report(new InstallProgress("installing", id, item.Name, index, totalEstimate, 0.9, downloadedBytes, downloadedBytes, !isInitial, null, 0, plan.Files.Count, firstTarget));
                manifests.TryGetValue(id, out var previousManifest);
                var commitClock = Stopwatch.StartNew();
                long lastCommitReport = -1;
                Action<InstallTransaction.CommitProgress>? commitProgress = progress is null
                    ? null
                    : committed =>
                    {
                        var isFinal = committed.FilesCompleted >= committed.FilesTotal;
                        var now = commitClock.ElapsedMilliseconds;
                        if (plan.Files.Count > 100 && !isFinal &&
                            lastCommitReport >= 0 && now - lastCommitReport < 75)
                            return;
                        lastCommitReport = now;
                        var ratio = committed.FilesTotal > 0
                            ? Math.Clamp((double)committed.FilesCompleted / committed.FilesTotal, 0, 1)
                            : 0;
                        progress.Report(new InstallProgress(
                            "installing", id, item.Name, index, totalEstimate,
                            0.9 + ratio * 0.08, downloadedBytes, downloadedBytes,
                            !isInitial, null,
                            committed.FilesCompleted, committed.FilesTotal, committed.CurrentFile));
                    };
                var manifest = await InstallTransaction.CommitAsync(
                    pluginRoot,
                    staging,
                    plan,
                    item,
                    item.FileName,
                    previousManifest,
                    _manifestStore,
                    _paths.BackupsDirectory,
                    cancellationToken,
                    onProgress: commitProgress);
                manifests[id] = manifest;
                if (existing is not null)
                {
                    journalItems.Add(new PluginUpdateBundleItem(
                        id, item.Name, existing.Version, item.Version,
                        ActionFor(existing.Version, item.Version), "completed", ""));
                }
                if (cachedArchive is null)
                {
                    try
                    {
                        // The installed commit is final before the cache is promoted, so a
                        // failed installation never replaces or removes a cached version.
                        await _downloadCache.StoreSuccessfulDownloadAsync(item, zipPath, CancellationToken.None);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
                    {
                        // The cache is optional: an installed plugin stays installed even if
                        // the archive cannot be retained.
                    }
                }

                var outcome = existing is null ? OperationOutcome.Installed : OperationOutcome.Updated;
                var code = outcome == OperationOutcome.Installed ? "install.installed" : "install.updated";
                var ok = new InstallResult(id, item.Name, outcome, code, null, !isInitial, plan.Files.Count);
                results.Add(ok);
                progress?.Report(new InstallProgress("completed", id, item.Name, index, totalEstimate, 1, downloadedBytes, downloadedBytes, !isInitial, code));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (AppException ex)
            {
                if (existing is not null)
                    journalItems.Add(new PluginUpdateBundleItem(
                        id, item.Name, existing.Version, item.Version,
                        ActionFor(existing.Version, item.Version), "failed", ex.Code));
                var failure = new InstallResult(id, item.Name, OperationOutcome.Failed, ex.Code, SerializeDetails(ex.Details), !isInitial, 0);
                results.Add(failure);
                progress?.Report(new InstallProgress("failed", id, item.Name, index, totalEstimate, 1, 0, 0, !isInitial, ex.Code));
            }
            catch (Exception ex)
            {
                if (existing is not null)
                    journalItems.Add(new PluginUpdateBundleItem(
                        id, item.Name, existing.Version, item.Version,
                        ActionFor(existing.Version, item.Version), "failed", "install.unexpected"));
                var failure = new InstallResult(id, item.Name, OperationOutcome.Failed, "install.unexpected", ex.Message, !isInitial, 0);
                results.Add(failure);
                progress?.Report(new InstallProgress("failed", id, item.Name, index, totalEstimate, 1, 0, 0, !isInitial, "install.unexpected"));
            }
            finally
            {
                TryDeleteFile(zipPath);
                TryDeleteDirectory(staging);
            }
        }

        if (journalItems.Count > 0)
            _updateJournal.Append(new PluginUpdateBundle(
                Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow, batchConfigBackup, journalItems));
        return new InstallSummary(results);
    }

    /// <summary>
    /// Removes only files recorded in the app's own manifest. A sibling plugin in the same
    /// author folder, and all PluginData/settings, are left untouched. Files are copied to
    /// a temporary rollback folder before any deletion; that copy is deleted after success
    /// (and after a successful rollback), so uninstalling keeps no permanent backup.
    /// </summary>
    public async Task<UninstallResult> UninstallAsync(
        string pluginRoot,
        int pluginId,
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(pluginRoot))
            throw new AppException("directory.missing", new { path = pluginRoot });
        var manifests = await _manifestStore.LoadAllAsync(cancellationToken);
        if (!manifests.TryGetValue(pluginId, out var manifest))
            throw new AppException("uninstall.not_managed", new { pluginId });

        var files = manifest.Files
            .Select(InstallPaths.NormalizeRelative)
            .Where(IsSafeRelativePath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff");
        var backupDirectory = GetUniqueDirectory(
            Path.Combine(_paths.StagingDirectory, $"{stamp}-{pluginId}-uninstall-rollback"));
        var copied = new List<string>();
        var removed = new List<string>();
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rootFull = Path.GetFullPath(pluginRoot)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        try
        {
            Directory.CreateDirectory(Path.Combine(backupDirectory, "files"));
            foreach (var relative in files)
            {
                var destination = InstallPaths.ResolveUnderRoot(pluginRoot, relative);
                if (!File.Exists(destination)) continue;
                var copy = InstallPaths.ResolveUnderRoot(Path.Combine(backupDirectory, "files"), relative);
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                await InstallTransaction.CopyFileAsync(destination, copy, overwrite: false, cancellationToken);
                copied.Add(relative);
            }
            foreach (var relative in copied)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var destination = InstallPaths.ResolveUnderRoot(pluginRoot, relative);
                ClearReadOnly(destination);
                File.Delete(destination);
                removed.Add(relative);
                var parent = Path.GetDirectoryName(destination);
                while (!string.IsNullOrEmpty(parent) &&
                       parent.StartsWith(rootFull + Path.DirectorySeparatorChar, comparison))
                {
                    directories.Add(parent);
                    parent = Path.GetDirectoryName(parent);
                }
            }
            foreach (var directory in directories.OrderByDescending(d => d.Length))
            {
                if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
                {
                    ClearReadOnly(directory);
                    Directory.Delete(directory);
                }
            }
            _manifestStore.Delete(pluginId);
            TryDeleteDirectory(backupDirectory);
            return new UninstallResult(pluginId, manifest.Name, removed.Count);
        }
        catch (Exception ex)
        {
            try
            {
                foreach (var relative in copied)
                {
                    var backup = InstallPaths.ResolveUnderRoot(Path.Combine(backupDirectory, "files"), relative);
                    if (!File.Exists(backup)) continue;
                    var destination = InstallPaths.ResolveUnderRoot(pluginRoot, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Copy(backup, destination, overwrite: true);
                }
            }
            catch (Exception rollbackError)
            {
                throw new AppException(
                    "uninstall.rollback_failed",
                    new { backupDirectory, rollbackError = rollbackError.Message },
                    innerException: ex);
            }
            TryDeleteDirectory(backupDirectory);
            if (ex is OperationCanceledException) throw;
            throw new AppException(
                "uninstall.failed",
                new { backupDirectory, message = ex.Message },
                innerException: ex);
        }
    }

    private static void VerifyMd5(FeedItem item, string zipPath)
    {
        if (string.IsNullOrWhiteSpace(item.Md5)) return;
        using var stream = File.OpenRead(zipPath);
        var hash = Convert.ToHexString(MD5.HashData(stream)).ToLowerInvariant();
        if (!hash.Equals(item.Md5, StringComparison.OrdinalIgnoreCase))
            throw new AppException("download.md5_mismatch", new { expected = item.Md5, actual = hash });
    }

    /// <summary>
    /// OneDrive Documents folders can carry the ReadOnly attribute. Windows refuses
    /// to delete such files/directories even though ReadOnly is only a marker here.
    /// Only called after the backup is complete and only for manifest-tracked paths.
    /// </summary>
    private static void ClearReadOnly(string path)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReadOnly) != 0)
            File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
    }

    private static bool IsSafeRelativePath(string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative)) return false;
        var parts = relative.Replace('\\', '/').Split('/');
        return parts.All(part => part.Length > 0 && part != "." && part != "..");
    }

    private static string GetUniqueDirectory(string path)
    {
        var full = Path.GetFullPath(path);
        var candidate = full;
        var suffix = 1;
        while (Directory.Exists(candidate))
            candidate = $"{full}-{++suffix}";
        return candidate;
    }

    private static string? SerializeDetails(object? details)
    {
        if (details is null) return null;
        try { return JsonSerializer.Serialize(details); }
        catch (NotSupportedException) { return details.ToString(); }
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
