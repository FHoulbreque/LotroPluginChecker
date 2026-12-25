using System.Text.Json;

namespace LotroPluginChecker.Core;

public sealed class BackupRecord
{
    public int PluginId { get; set; }
    public string Name { get; set; } = "";
    public string PreviousVersion { get; set; } = "";
    public string NewVersion { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string PluginRoot { get; set; } = "";
    public string BackupDirectory { get; set; } = "";
    public List<string> BackedUpFiles { get; set; } = new();
    public List<string> CreatedFiles { get; set; } = new();
    public List<string> RemovedFiles { get; set; } = new();
    public bool Completed { get; set; }
}

internal static class InstallTransaction
{
    internal sealed record CommitProgress(int FilesCompleted, int FilesTotal, string CurrentFile);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    internal static async Task<InstallManifest> CommitAsync(
        string pluginRoot,
        string stagingDirectory,
        ArchivePlan plan,
        FeedItem item,
        string archiveFileName,
        InstallManifest? previousManifest,
        ManifestStore manifestStore,
        string backupsRoot,
        CancellationToken cancellationToken,
        Func<string, Task>? beforeWriteForTests = null,
        Action<CommitProgress>? onProgress = null)
    {
        // File copy/move APIs are synchronous; running them on a worker keeps the UI
        // responsive (and avoids thousands of async FileStream round-trips per archive).
        return await Task.Run(
            () => CommitOnWorkerAsync(
                pluginRoot, stagingDirectory, plan, item, archiveFileName, previousManifest,
                manifestStore, backupsRoot, cancellationToken, beforeWriteForTests, onProgress),
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<InstallManifest> CommitOnWorkerAsync(
        string pluginRoot,
        string stagingDirectory,
        ArchivePlan plan,
        FeedItem item,
        string archiveFileName,
        InstallManifest? previousManifest,
        ManifestStore manifestStore,
        string backupsRoot,
        CancellationToken cancellationToken,
        Func<string, Task>? beforeWriteForTests,
        Action<CommitProgress>? onProgress)
    {
        var newTargets = plan.Files.Select(f => f.TargetPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var newTargetSet = new HashSet<string>(newTargets, StringComparer.OrdinalIgnoreCase);
        var obsolete = (previousManifest?.Files ?? new List<string>())
            .Select(InstallPaths.NormalizeRelative)
            .Where(IsSafeRelative)
            .Where(f => !newTargetSet.Contains(f))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var totalFiles = plan.Files.Count;
        var filesCompleted = 0;

        var backupDirectory = GetBackupDirectory(backupsRoot, item.Id);
        var backupFiles = new List<string>();
        var createdFiles = new List<string>();
        var createdDirectories = new List<string>();
        BackupRecord? record = null;
        var metadataWritten = false;
        string? bulkPrefix = null;
        string? bulkRoot = null;
        string? backupBulkRoot = null;
        string? stagingBulkRoot = null;
        string? createdBulkRoot = null;
        var previousTargets = (previousManifest?.Files ?? new List<string>())
            .Select(InstallPaths.NormalizeRelative).Where(IsSafeRelative)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var bulkTargets = new List<string>();
        try
        {
            Directory.CreateDirectory(Path.Combine(backupDirectory, "files"));
            var allManifests = await manifestStore.LoadAllAsync(cancellationToken);
            bulkPrefix = beforeWriteForTests is null
                ? FindBulkPrefix(pluginRoot, stagingDirectory, backupsRoot, item.Id,
                    newTargets, previousTargets, allManifests)
                : null;
            if (bulkPrefix is not null)
            {
                bulkRoot = InstallPaths.ResolveUnderRoot(pluginRoot, bulkPrefix);
                stagingBulkRoot = Path.Combine(stagingDirectory, bulkPrefix.Replace('/', Path.DirectorySeparatorChar));
                backupBulkRoot = InstallPaths.ResolveUnderRoot(Path.Combine(backupDirectory, "files"), bulkPrefix);
                bulkTargets = newTargets.Where(f => IsUnderPrefix(f, bulkPrefix)).ToList();
                if (Directory.Exists(bulkRoot))
                {
                    var actualOldFiles = EnumerateRelativeFiles(pluginRoot, bulkRoot);
                    Directory.CreateDirectory(Path.GetDirectoryName(backupBulkRoot)!);
                    Directory.Move(bulkRoot, backupBulkRoot);
                    backupFiles.AddRange(actualOldFiles);
                    foreach (var relative in bulkTargets.Where(f => !actualOldFiles.Contains(f, StringComparer.OrdinalIgnoreCase)))
                        createdFiles.Add(relative);
                }
                else
                {
                    createdBulkRoot = bulkRoot;
                    createdFiles.AddRange(bulkTargets);
                }
            }
            var existedBefore = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var relative in newTargets.Concat(obsolete).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (bulkPrefix is not null && IsUnderPrefix(relative, bulkPrefix)) continue;
                var destination = InstallPaths.ResolveUnderRoot(pluginRoot, relative);
                var existed = File.Exists(destination);
                if (newTargetSet.Contains(relative)) existedBefore[relative] = existed;
                if (!existed) continue;
                if (Directory.Exists(destination))
                    throw new AppException("install.target_is_directory", new { path = relative });
                var backupCopy = InstallPaths.ResolveUnderRoot(Path.Combine(backupDirectory, "files"), relative);
                Directory.CreateDirectory(Path.GetDirectoryName(backupCopy)!);
                MoveOrCopyFile(destination, backupCopy, overwrite: false);
                backupFiles.Add(relative);
            }

            var now = DateTimeOffset.UtcNow;
            record = new BackupRecord
            {
                PluginId = item.Id,
                Name = item.Name,
                PreviousVersion = previousManifest?.Version ?? "",
                NewVersion = item.Version,
                CreatedAtUtc = now,
                PluginRoot = pluginRoot,
                BackupDirectory = backupDirectory,
                BackedUpFiles = backupFiles.ToList(),
                RemovedFiles = obsolete.ToList(),
            };
            await AtomicFile.WriteAllTextAsync(
                Path.Combine(backupDirectory, "backup.json"),
                JsonSerializer.Serialize(record, JsonOptions),
                cancellationToken);
            metadataWritten = true;

            if (bulkPrefix is not null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(bulkRoot!)!);
                Directory.Move(stagingBulkRoot!, bulkRoot!);
                filesCompleted += bulkTargets.Count;
                onProgress?.Invoke(new CommitProgress(filesCompleted, totalFiles, bulkPrefix + "/"));
            }

            foreach (var file in plan.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (bulkPrefix is not null && IsUnderPrefix(file.TargetPath, bulkPrefix)) continue;
                if (beforeWriteForTests is not null)
                    await beforeWriteForTests(file.TargetPath);
                var destination = InstallPaths.ResolveUnderRoot(pluginRoot, file.TargetPath);
                var parent = Path.GetDirectoryName(destination)!;
                RecordNewDirectories(pluginRoot, parent, createdDirectories);
                Directory.CreateDirectory(parent);
                var existed = existedBefore.TryGetValue(file.TargetPath, out var value) && value;
                var source = Path.Combine(
                    stagingDirectory, file.TargetPath.Replace('/', Path.DirectorySeparatorChar));
                if (Directory.Exists(destination))
                    throw new AppException("install.target_is_directory", new { path = file.TargetPath });
                if (existed)
                {
                    MoveOrCopyFile(source, destination, overwrite: true);
                }
                else
                {
                    if (File.Exists(destination))
                    {
                        // It appeared after planning. Refuse to overwrite without a backup.
                        throw new AppException("install.target_changed", new { path = file.TargetPath });
                    }
                    createdFiles.Add(file.TargetPath);
                    MoveOrCopyFile(source, destination, overwrite: false);
                }
                filesCompleted++;
                onProgress?.Invoke(new CommitProgress(filesCompleted, totalFiles, file.TargetPath));
            }

            foreach (var relative in obsolete)
            {
                if (bulkPrefix is not null && IsUnderPrefix(relative, bulkPrefix)) continue;
                var destination = InstallPaths.ResolveUnderRoot(pluginRoot, relative);
                if (!File.Exists(destination)) continue;
                cancellationToken.ThrowIfCancellationRequested();
                File.Delete(destination);
            }

            var manifest = new InstallManifest
            {
                PluginId = item.Id,
                Name = item.Name,
                Version = item.Version,
                Author = item.Author,
                InstalledAtUtc = now,
                ArchiveFileName = archiveFileName,
                CompendiumPath = plan.CompendiumTargetPath,
                FolderPath = plan.FolderTargetPath,
                Files = newTargets,
            };
            await manifestStore.SaveAsync(manifest, cancellationToken);
            record.CreatedFiles = createdFiles.ToList();
            record.Completed = true;
            try
            {
                await AtomicFile.WriteAllTextAsync(
                    Path.Combine(backupDirectory, "backup.json"),
                    JsonSerializer.Serialize(record, JsonOptions),
                    CancellationToken.None);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The plugin is installed; a failure to update the informational backup record is not fatal.
            }
            return manifest;
        }
        catch (Exception ex)
        {
            // Anything that fails after backup creation must restore the previous files.
            try
            {
                foreach (var relative in createdFiles)
                {
                    var destination = InstallPaths.ResolveUnderRoot(pluginRoot, relative);
                    if (File.Exists(destination)) File.Delete(destination);
                }
                foreach (var relative in backupFiles)
                {
                    var destination = InstallPaths.ResolveUnderRoot(pluginRoot, relative);
                    var backupCopy = InstallPaths.ResolveUnderRoot(Path.Combine(backupDirectory, "files"), relative);
                    if (!File.Exists(backupCopy)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Copy(backupCopy, destination, overwrite: true);
                }
                if (createdBulkRoot is not null && Directory.Exists(createdBulkRoot))
                {
                    try { Directory.Delete(createdBulkRoot, recursive: true); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                foreach (var directory in createdDirectories.Distinct(StringComparer.OrdinalIgnoreCase)
                             .OrderByDescending(d => d.Length))
                {
                    if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
                        Directory.Delete(directory);
                }
            }
            catch (Exception rollbackError)
            {
                throw new AppException(
                    "install.rollback_failed",
                    new { backupDirectory, rollbackError = rollbackError.Message },
                    innerException: ex);
            }

            if (!metadataWritten && Directory.Exists(backupDirectory))
            {
                try { Directory.Delete(backupDirectory, recursive: true); }
                catch (IOException) { }
            }
            if (ex is OperationCanceledException) throw;
            if (ex is AppException app)
                throw new AppException(app.Code, app.Details, app.Message, app);
            throw new AppException(
                "install.commit_failed",
                new { backupDirectory, message = ex.Message },
                innerException: ex);
        }
    }

    private static string? FindBulkPrefix(
        string pluginRoot,
        string stagingDirectory,
        string backupsRoot,
        int pluginId,
        IReadOnlyList<string> newTargets,
        IReadOnlyList<string> previousTargets,
        IReadOnlyDictionary<int, InstallManifest> allManifests)
    {
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var target in newTargets.Concat(previousTargets))
        {
            var parts = target.Split('/');
            for (var count = 1; count < parts.Length; count++)
                candidates.Add(string.Join('/', parts.Take(count)));
        }
        string? best = null;
        var bestScore = 0;
        foreach (var prefix in candidates)
        {
            var newCount = newTargets.Count(f => IsUnderPrefix(f, prefix));
            if (newCount < 1 || newCount < newTargets.Count * 0.5) continue;
            var previousSet = new HashSet<string>(previousTargets, StringComparer.OrdinalIgnoreCase);
            var oldCount = previousTargets.Count(f => IsUnderPrefix(f, prefix));
            if (previousTargets.Count > 0 && oldCount < previousTargets.Count * 0.5) continue;
            if (allManifests.Any(pair => pair.Key != pluginId && pair.Value.Files.Any(f => IsUnderPrefix(InstallPaths.NormalizeRelative(f), prefix))))
                continue;
            string bulkRoot, stagingRoot, backupRoot;
            try
            {
                bulkRoot = InstallPaths.ResolveUnderRoot(pluginRoot, prefix);
                stagingRoot = Path.Combine(stagingDirectory, prefix.Replace('/', Path.DirectorySeparatorChar));
                backupRoot = InstallPaths.ResolveUnderRoot(backupsRoot, prefix);
            }
            catch (AppException) { continue; }
            if (!Directory.Exists(stagingRoot)) continue;
            if (!SameVolume(pluginRoot, stagingDirectory) || !SameVolume(pluginRoot, backupsRoot)) continue;
            if (previousTargets.Count > 0)
            {
                if (!Directory.Exists(bulkRoot)) continue;
                try
                {
                    var actual = EnumerateRelativeFiles(pluginRoot, bulkRoot);
                    if (actual.Any(relative => !previousSet.Contains(relative))) continue;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            }
            else if (Directory.Exists(bulkRoot) || File.Exists(bulkRoot)) continue;
            var score = newCount + oldCount;
            if (score > bestScore || (score == bestScore && best is not null && prefix.Length > best.Length))
            {
                best = prefix;
                bestScore = score;
            }
        }
        return best;
    }

    private static bool SameVolume(string first, string second) =>
        string.Equals(
            Path.GetPathRoot(Path.GetFullPath(first)),
            Path.GetPathRoot(Path.GetFullPath(second)),
            StringComparison.OrdinalIgnoreCase);

    private static bool IsUnderPrefix(string relative, string prefix) =>
        relative.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
        relative.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase);

    private static List<string> EnumerateRelativeFiles(string pluginRoot, string directory)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            MatchCasing = MatchCasing.CaseInsensitive,
        };
        return Directory.EnumerateFiles(directory, "*", options)
            .Select(file => InstallPaths.NormalizeRelative(Path.GetRelativePath(pluginRoot, file)))
            .ToList();
    }

    private static string GetBackupDirectory(string backupsRoot, int pluginId)
    {
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff");
        var path = Path.Combine(backupsRoot, $"{stamp}-{pluginId}");
        var suffix = 1;
        while (Directory.Exists(path))
            path = Path.Combine(backupsRoot, $"{stamp}-{pluginId}-{++suffix}");
        return Path.GetFullPath(path);
    }

    /// <summary>
    /// Removes completed in-place-update backups from previous runs. A successful
    /// install leaves its backup until the next application start so the just-updated
    /// files are never deleted while the current process is still using them.
    /// The user's profile backups live under Backups\Profiles and are never touched.
    /// </summary>
    internal static int CleanupCompletedBackups(string backupsRoot)
    {
        if (!Directory.Exists(backupsRoot)) return 0;
        var removed = 0;
        foreach (var directory in Directory.EnumerateDirectories(backupsRoot).ToList())
        {
            if (Path.GetFileName(directory).Equals("Profiles", StringComparison.OrdinalIgnoreCase)) continue;
            var recordPath = Path.Combine(directory, "backup.json");
            if (!File.Exists(recordPath)) continue;
            BackupRecord? record;
            try
            {
                record = JsonSerializer.Deserialize<BackupRecord>(File.ReadAllText(recordPath), JsonOptions);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                continue;
            }
            if (record is not { Completed: true }) continue;
            try
            {
                ClearReadOnlyTree(directory);
                Directory.Delete(directory, recursive: true);
                removed++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Leave a locked backup for the next start; never fail application startup.
            }
        }
        return removed;
    }

    private static void ClearReadOnlyTree(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            var attributes = File.GetAttributes(file);
            if ((attributes & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
        }
        foreach (var subdirectory in Directory.EnumerateDirectories(directory, "*", SearchOption.AllDirectories)
                     .OrderByDescending(path => path.Length))
        {
            var attributes = File.GetAttributes(subdirectory);
            if ((attributes & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(subdirectory, attributes & ~FileAttributes.ReadOnly);
        }
        var rootAttributes = File.GetAttributes(directory);
        if ((rootAttributes & FileAttributes.ReadOnly) != 0)
            File.SetAttributes(directory, rootAttributes & ~FileAttributes.ReadOnly);
    }

    private static bool IsSafeRelative(string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative)) return false;
        var parts = relative.Replace('\\', '/').Split('/');
        return parts.All(p => p.Length > 0 && p != "." && p != "..");
    }

    private static void RecordNewDirectories(string root, string targetDirectory, List<string> created)
    {
        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var stack = new Stack<string>();
        var current = targetDirectory;
        while (!string.IsNullOrEmpty(current) && !Directory.Exists(current) &&
               current.Length > rootFull.Length)
        {
            stack.Push(current);
            current = Path.GetDirectoryName(current);
        }
        while (stack.Count > 0) created.Add(stack.Pop());
    }

    /// <summary>
    /// A same-volume rename is nearly free compared with copying thousands of small
    /// files; different volumes still fall back to a bounded synchronous copy.
    /// </summary>
    private static void MoveOrCopyFile(string source, string destination, bool overwrite)
    {
        var sourceRoot = Path.GetPathRoot(Path.GetFullPath(source));
        var destinationRoot = Path.GetPathRoot(Path.GetFullPath(destination));
        if (string.Equals(sourceRoot, destinationRoot, StringComparison.OrdinalIgnoreCase))
            File.Move(source, destination, overwrite);
        else
            File.Copy(source, destination, overwrite);
    }

    internal static async Task CopyFileAsync(string source, string destination, bool overwrite, CancellationToken cancellationToken)
    {
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        await using var output = new FileStream(destination, overwrite ? FileMode.Create : FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await input.CopyToAsync(output, cancellationToken);
    }
}
