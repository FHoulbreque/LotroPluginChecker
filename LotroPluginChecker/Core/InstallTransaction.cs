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
        try
        {
            Directory.CreateDirectory(Path.Combine(backupDirectory, "files"));
            var existedBefore = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var relative in newTargets.Concat(obsolete).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();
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

            foreach (var file in plan.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();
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

    private static string GetBackupDirectory(string backupsRoot, int pluginId)
    {
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff");
        var path = Path.Combine(backupsRoot, $"{stamp}-{pluginId}");
        var suffix = 1;
        while (Directory.Exists(path))
            path = Path.Combine(backupsRoot, $"{stamp}-{pluginId}-{++suffix}");
        return Path.GetFullPath(path);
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
