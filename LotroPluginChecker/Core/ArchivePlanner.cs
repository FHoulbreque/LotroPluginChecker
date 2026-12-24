using System.Buffers;
using System.IO.Compression;
using System.Text;

namespace LotroPluginChecker.Core;

public sealed record PlannedFile(ZipArchiveEntry Entry, string TargetPath, long Length);

public sealed record ArchivePlan(
    IReadOnlyList<PlannedFile> Files,
    IReadOnlyList<CompendiumInfo> Compendiums,
    IReadOnlyList<int> Dependencies,
    string? CompendiumTargetPath,
    string FolderTargetPath,
    string StripPrefix)
{
    public long TotalBytes => Files.Sum(f => f.Length);
}

public static class ArchivePlanner
{
    // Large icon-heavy plugins legitimately ship thousands of small textures
    // (RaidCue currently has over 8,300 entries); keep a generous bounded limit.
    public const int MaxFileCount = 50_000;
    public const long MaxUncompressedBytes = 512L * 1024 * 1024;
    public const long MaxCompendiumBytes = 1024 * 1024;

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private sealed record Candidate(ZipArchiveEntry Entry, string Normalized, string[] Segments);

    public static ArchivePlan Plan(ZipArchive archive, string? archiveFileName = null)
    {
        if (archive.Entries.Count == 0)
            throw new AppException("archive.empty");
        if (archive.Entries.Count > MaxFileCount * 2)
            throw new AppException("archive.too_many_files", new { max = MaxFileCount });

        var candidates = new List<Candidate>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long declaredTotal = 0;
        foreach (var entry in archive.Entries)
        {
            var raw = entry.FullName;
            if (string.IsNullOrEmpty(raw)) continue;
            var slashName = raw.Replace('\\', '/');
            if (slashName.EndsWith('/')) continue; // directory entry

            var normalized = NormalizeEntryName(raw, out var segments);
            if (normalized is null) continue; // benign metadata entry
            if (segments.Length > 0 && segments[0].Equals("__MACOSX", StringComparison.OrdinalIgnoreCase)) continue;
            var leaf = segments.Length == 0 ? "" : segments[^1];
            if (leaf.Equals(".DS_Store", StringComparison.OrdinalIgnoreCase) ||
                leaf.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!seen.Add(normalized))
                throw new AppException("archive.duplicate_entry", new { entry = normalized });
            if (entry.Length < 0) throw new AppException("archive.invalid_entry", new { entry = normalized });
            declaredTotal += entry.Length;
            if (declaredTotal > MaxUncompressedBytes)
                throw new AppException("archive.too_large", new { maxBytes = MaxUncompressedBytes });
            if (candidates.Count >= MaxFileCount)
                throw new AppException("archive.too_many_files", new { max = MaxFileCount });
            candidates.Add(new Candidate(entry, normalized, segments));
        }

        if (candidates.Count == 0)
            throw new AppException("archive.empty");

        var compendiums = new List<CompendiumInfo>();
        var compendiumPaths = new List<string>();
        foreach (var candidate in candidates.Where(c =>
                     c.Normalized.EndsWith(".plugincompendium", StringComparison.OrdinalIgnoreCase)))
        {
            if (candidate.Entry.Length > MaxCompendiumBytes)
                throw new AppException("archive.compendium_too_large", new { entry = candidate.Normalized });
            string text;
            using (var stream = candidate.Entry.Open())
            using (var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
            {
                var buffer = new char[MaxCompendiumBytes + 1];
                var read = 0;
                while (read < buffer.Length)
                {
                    var count = reader.Read(buffer, read, buffer.Length - read);
                    if (count == 0) break;
                    read += count;
                }
                if (read > MaxCompendiumBytes)
                    throw new AppException("archive.compendium_too_large", new { entry = candidate.Normalized });
                text = new string(buffer, 0, read);
            }
            try
            {
                compendiums.Add(CompendiumParser.Parse(text));
                compendiumPaths.Add(candidate.Normalized);
            }
            catch (AppException ex)
            {
                throw new AppException("archive.invalid_compendium", new { entry = candidate.Normalized, reason = ex.Code }, innerException: ex);
            }
        }

        var prefix = ChoosePrefix(candidates, compendiums, compendiumPaths, archiveFileName);
        var planned = new List<PlannedFile>();
        var targetSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in candidates)
        {
            if (prefix.Length > 0)
            {
                if (candidate.Segments.Length <= prefix.Length ||
                    !candidate.Segments.Take(prefix.Length).SequenceEqual(prefix, StringComparer.OrdinalIgnoreCase))
                    continue;
            }
            var target = string.Join('/', candidate.Segments.Skip(prefix.Length));
            if (target.Length == 0 || !targetSeen.Add(target))
                throw new AppException("archive.duplicate_entry", new { entry = target });
            planned.Add(new PlannedFile(candidate.Entry, target, candidate.Entry.Length));
        }

        if (planned.Count == 0)
            throw new AppException("archive.empty");
        if (!planned.Any(f =>
                f.TargetPath.EndsWith(".plugin", StringComparison.OrdinalIgnoreCase) ||
                f.TargetPath.EndsWith(".plugincompendium", StringComparison.OrdinalIgnoreCase)))
            throw new AppException("archive.no_plugin_files");

        var dependencies = compendiums.SelectMany(c => c.Dependencies).Where(id => id >= 0).Distinct().ToList();
        var primaryCompendiumTarget = compendiums.Count == 0
            ? null
            : string.Join('/', compendiumPaths[0].Split('/').Skip(prefix.Length));

        var folder = "";
        var primaryFile = compendiums.Count > 0
            ? planned.FirstOrDefault(f => f.TargetPath.Equals(primaryCompendiumTarget, StringComparison.OrdinalIgnoreCase))
            : planned.FirstOrDefault(f => f.TargetPath.EndsWith(".plugin", StringComparison.OrdinalIgnoreCase));
        if (primaryFile is not null)
        {
            var slash = primaryFile.TargetPath.LastIndexOf('/');
            folder = slash < 0 ? "" : primaryFile.TargetPath[..slash];
        }

        return new ArchivePlan(
            planned,
            compendiums,
            dependencies,
            primaryCompendiumTarget,
            folder,
            string.Join('/', prefix));
    }

    /// <summary>Returns null for entries that are safe to ignore (e.g. macOS metadata).</summary>
    internal static string? NormalizeEntryName(string raw, out string[] segments)
    {
        segments = Array.Empty<string>();
        if (raw.IndexOf('\0') >= 0)
            throw new AppException("archive.unsafe_entry", new { entry = raw });
        var name = raw.Replace('\\', '/');
        if (name.StartsWith('/') || (name.Length >= 2 && name[1] == ':'))
            throw new AppException("archive.unsafe_entry", new { entry = raw });

        var parts = new List<string>();
        foreach (var part in name.Split('/'))
        {
            if (part.Length == 0 || part == ".") continue;
            if (part == "..")
                throw new AppException("archive.unsafe_entry", new { entry = raw });
            if (part.Length > 255 || part.EndsWith('.') || part.EndsWith(' ') ||
                part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new AppException("archive.unsafe_entry", new { entry = raw });
            var baseName = part.Split('.')[0];
            if (ReservedDeviceNames.Contains(baseName))
                throw new AppException("archive.unsafe_entry", new { entry = raw });
            parts.Add(part);
        }

        if (parts.Count == 0) return null;
        if (parts[0].Equals("__MACOSX", StringComparison.OrdinalIgnoreCase)) return null;
        segments = parts.ToArray();
        return string.Join('/', parts);
    }

    private static string[] ChoosePrefix(
        IReadOnlyList<Candidate> candidates,
        IReadOnlyList<CompendiumInfo> compendiums,
        IReadOnlyList<string> compendiumPaths,
        string? archiveFileName)
    {
        if (compendiums.Count > 0 && compendiums.Any(c => c.Descriptors.Count > 0))
        {
            var prefixes = new List<string[]>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in compendiumPaths)
            {
                var parts = path.Split('/');
                for (var count = 0; count < parts.Length; count++)
                {
                    var prefix = parts.Take(count).ToArray();
                    var key = string.Join('/', prefix);
                    if (seen.Add(key)) prefixes.Add(prefix);
                }
            }

            string[]? best = null;
            var bestScore = 0;
            foreach (var prefix in prefixes)
            {
                var mapped = new HashSet<string>(
                    candidates.Where(c => prefix.Length == 0 ||
                                          (c.Segments.Length > prefix.Length &&
                                           c.Segments.Take(prefix.Length).SequenceEqual(prefix, StringComparer.OrdinalIgnoreCase)))
                        .Select(c => string.Join('/', c.Segments.Skip(prefix.Length))),
                    StringComparer.OrdinalIgnoreCase);
                var score = 0;
                for (var i = 0; i < compendiums.Count; i++)
                {
                    var descriptors = compendiums[i].Descriptors;
                    if (descriptors.Count > 0 && descriptors.All(d => mapped.Contains(d)))
                        score += descriptors.Count;
                }
                if (score > bestScore || (score == bestScore && score > 0 && best is not null && prefix.Length < best.Length))
                {
                    bestScore = score;
                    best = prefix;
                }
            }
            if (bestScore > 0 && best is not null) return best;
        }

        // Fallback for archives without descriptors: strip a common ".../Plugins" wrapper.
        var positions = new HashSet<int>();
        var possible = true;
        foreach (var candidate in candidates)
        {
            var index = Array.FindIndex(candidate.Segments, s => s.Equals("Plugins", StringComparison.OrdinalIgnoreCase));
            if (index < 0 || index == candidate.Segments.Length - 1)
            {
                possible = false;
                break;
            }
            positions.Add(index);
        }
        if (possible && positions.Count == 1)
        {
            var count = positions.Single() + 1;
            var first = candidates[0].Segments.Take(count).ToArray();
            if (candidates.All(c => c.Segments.Length > count &&
                                    c.Segments.Take(count).SequenceEqual(first, StringComparer.OrdinalIgnoreCase)))
                return first;
        }
        // Some publisher archives (notably Beta_LuaPlugins.zip) have no compendium
        // and wrap their content in a folder named after the archive itself.
        var archiveRoot = Path.GetFileNameWithoutExtension(archiveFileName ?? "");
        if (!string.IsNullOrWhiteSpace(archiveRoot) && candidates.Count > 0 &&
            candidates.All(c => c.Segments.Length > 1 &&
                                c.Segments[0].Equals(archiveRoot, StringComparison.OrdinalIgnoreCase)))
            return new[] { archiveRoot };
        return Array.Empty<string>();
    }
}

public static class ZipInstaller
{
    public sealed record ExtractionProgress(
        int FilesCompleted,
        int FilesTotal,
        string CurrentFile,
        long BytesExtracted,
        long BytesTotal);

    public static Task ExtractToStagingAsync(
        ArchivePlan plan,
        string stagingDirectory,
        CancellationToken cancellationToken = default,
        Action<ExtractionProgress>? onProgress = null)
    {
        // Synchronous streams avoid one async FileStream per small file and keep
        // the extraction loop off the UI thread. The caller's progress callback
        // still marshals updates to the UI through its own IProgress instance.
        return Task.Run(
            () => ExtractToStagingCore(plan, stagingDirectory, cancellationToken, onProgress),
            cancellationToken);
    }

    private static void ExtractToStagingCore(
        ArchivePlan plan,
        string stagingDirectory,
        CancellationToken cancellationToken,
        Action<ExtractionProgress>? onProgress)
    {
        if (Directory.Exists(stagingDirectory))
            Directory.Delete(stagingDirectory, recursive: true);
        Directory.CreateDirectory(stagingDirectory);
        var totalFiles = plan.Files.Count;
        var totalBytes = plan.TotalBytes;
        long actualTotal = 0;
        var filesCompleted = 0;
        var createdDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var buffer = ArrayPool<byte>.Shared.Rent(81920);

        void Report(string currentFile)
        {
            onProgress?.Invoke(new ExtractionProgress(filesCompleted, totalFiles, currentFile, actualTotal, totalBytes));
        }

        try
        {
            for (var index = 0; index < totalFiles; index++)
            {
                var file = plan.Files[index];
                cancellationToken.ThrowIfCancellationRequested();
                Report(file.TargetPath);
                var destination = InstallPaths.ResolveUnderRoot(stagingDirectory, file.TargetPath);
                var directory = Path.GetDirectoryName(destination)!;
                if (createdDirectories.Add(directory))
                    Directory.CreateDirectory(directory);
                using var source = file.Entry.Open();
                using var target = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.None);
                int read;
                while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    actualTotal += read;
                    if (actualTotal > ArchivePlanner.MaxUncompressedBytes)
                        throw new AppException("archive.too_large", new { maxBytes = ArchivePlanner.MaxUncompressedBytes });
                    target.Write(buffer, 0, read);
                }
                filesCompleted++;
                if (filesCompleted == totalFiles)
                    Report(file.TargetPath);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}

public static class InstallPaths
{
    public static string ResolveUnderRoot(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative))
            throw new AppException("path.outside_root", new { root, relative });
        var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var combined = Path.GetFullPath(Path.Combine(fullRoot, relative.Replace('/', Path.DirectorySeparatorChar)));
        var prefix = fullRoot + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!combined.StartsWith(prefix, comparison))
            throw new AppException("path.outside_root", new { root, relative });
        return combined;
    }

    public static string NormalizeRelative(string relative) =>
        relative.Replace('\\', '/').Trim().Trim('/');
}
