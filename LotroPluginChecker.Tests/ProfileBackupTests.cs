using System.IO.Compression;
using System.Text;
using System.Text.Json;
using LotroPluginChecker.Core;

namespace LotroPluginChecker.Tests;

public sealed class ProfileBackupTests
{
    private sealed class Fixture : IDisposable
    {
        public Fixture()
        {
            Temp = new TempDirectory();
            Game = Temp.Combine("The Lord of the Rings Online");
            Plugins = Path.Combine(Game, "Plugins");
            PluginData = Path.Combine(Game, "PluginData");
            Layouts = Path.Combine(Game, "ui", "layouts");
            Skins = Path.Combine(Game, "ui", "skins");
            Directory.CreateDirectory(Plugins);
            Directory.CreateDirectory(Path.Combine(PluginData, "account", "AllServers"));
            Directory.CreateDirectory(Path.Combine(PluginData, "account", "Server", "Character"));
            Directory.CreateDirectory(Layouts);
            Directory.CreateDirectory(Path.Combine(Skins, "MySkin"));
            File.WriteAllText(Path.Combine(PluginData, "account", "AllServers", "Foo.plugindata"), "original-settings");
            File.WriteAllText(Path.Combine(PluginData, "account", "Server", "Character", "Foo2.plugindata"), "original-character");
            File.WriteAllText(Path.Combine(Layouts, "Hunter.layout"), "layout-v1");
            File.WriteAllText(Path.Combine(Skins, "MySkin", "SkinDefinition.xml"), "<Skin name=\"MySkin\"/>");
            File.WriteAllBytes(Path.Combine(Skins, "MySkin", "panel.tga"), new byte[] { 1, 2, 3, 4 });
            Service = new ProfileBackupService(Temp.Combine("Backups", "Profiles"), "1.0.0-test");
        }

        public TempDirectory Temp { get; }
        public string Game { get; }
        public string Plugins { get; }
        public string PluginData { get; }
        public string Layouts { get; }
        public string Skins { get; }
        public ProfileBackupService Service { get; }
        public void Dispose() => Temp.Dispose();
    }

    [Fact]
    public async Task Backup_ArchivesPluginDataLayoutsAndSkins_AndListsIt()
    {
        using var fixture = new Fixture();

        var archive = await fixture.Service.CreateBackupAsync(fixture.Plugins);

        Assert.True(File.Exists(Path.Combine(fixture.Temp.Path, "Backups", "Profiles", archive.FileName)));
        Assert.Equal(5, archive.FileCount);
        Assert.Equal(2, archive.PluginDataFileCount);
        Assert.Equal(1, archive.LayoutFileCount);
        Assert.Equal(2, archive.SkinFileCount);
        Assert.True(archive.IncludesPluginData);
        Assert.True(archive.IncludesLayouts);
        Assert.True(archive.IncludesSkins);
        Assert.False(archive.IsPreRestoreBackup);
        var list = fixture.Service.ListBackups();
        var listed = Assert.Single(list);
        Assert.Equal(archive.FileName, listed.FileName);
        using var zip = ZipFile.OpenRead(Path.Combine(fixture.Temp.Path, "Backups", "Profiles", archive.FileName));
        Assert.NotNull(zip.GetEntry("manifest.json"));
        Assert.NotNull(zip.GetEntry("PluginData/account/AllServers/Foo.plugindata"));
        Assert.NotNull(zip.GetEntry("ui/layouts/Hunter.layout"));
        Assert.NotNull(zip.GetEntry("ui/skins/MySkin/SkinDefinition.xml"));
    }

    [Fact]
    public async Task Restore_ReplacesSources_CreatesSafetyBackup_AndIsItselfReversible()
    {
        using var fixture = new Fixture();
        var original = await fixture.Service.CreateBackupAsync(fixture.Plugins);

        // Diverge from the backup: change, delete and add data.
        var changedFile = Path.Combine(fixture.PluginData, "account", "AllServers", "Foo.plugindata");
        File.WriteAllText(changedFile, "changed-settings");
        File.WriteAllText(Path.Combine(fixture.PluginData, "account", "new-extra.plugindata"), "extra");
        Directory.Delete(fixture.Layouts, recursive: true);
        File.WriteAllText(Path.Combine(fixture.Skins, "MySkin", "new-panel.tga"), "new");

        var result = await fixture.Service.RestoreAsync(fixture.Plugins, original.FileName);

        Assert.Equal(5, result.FilesRestored);
        Assert.NotNull(result.SafetyBackupFileName);
        Assert.True(File.Exists(Path.Combine(fixture.Temp.Path, "Backups", "Profiles", result.SafetyBackupFileName!)));
        Assert.Equal("original-settings", await File.ReadAllTextAsync(changedFile));
        Assert.Equal("layout-v1", await File.ReadAllTextAsync(Path.Combine(fixture.Layouts, "Hunter.layout")));
        Assert.False(File.Exists(Path.Combine(fixture.PluginData, "account", "new-extra.plugindata")));
        Assert.False(File.Exists(Path.Combine(fixture.Skins, "MySkin", "new-panel.tga")));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(fixture.Skins, "MySkin")).Length);

        var list = fixture.Service.ListBackups();
        var safety = list.Single(b => b.FileName == result.SafetyBackupFileName);
        Assert.True(safety.IsPreRestoreBackup);
        Assert.Equal(original.FileName, safety.RestoredFrom);
        Assert.Equal(3, safety.PluginDataFileCount);
        Assert.Equal(0, safety.LayoutFileCount);
        Assert.Equal(3, safety.SkinFileCount);

        // Restoring the safety backup brings back the state as it was before the first restore.
        var rollback = await fixture.Service.RestoreAsync(fixture.Plugins, safety.FileName);
        Assert.Equal(6, rollback.FilesRestored);
        Assert.Equal("changed-settings", await File.ReadAllTextAsync(changedFile));
        Assert.True(File.Exists(Path.Combine(fixture.PluginData, "account", "new-extra.plugindata")));
        Assert.Equal("new", await File.ReadAllTextAsync(Path.Combine(fixture.Skins, "MySkin", "new-panel.tga")));
        Assert.False(Directory.Exists(fixture.Layouts));
    }

    [Fact]
    public async Task Restore_DoesNotTouchSourcesNotIncludedInArchive()
    {
        using var fixture = new Fixture();
        Directory.Delete(fixture.Skins, recursive: true);
        var archive = await fixture.Service.CreateBackupAsync(fixture.Plugins);
        Directory.CreateDirectory(Path.Combine(fixture.Skins, "AddedLater"));
        var laterSkin = Path.Combine(fixture.Skins, "AddedLater", "SkinDefinition.xml");
        File.WriteAllText(laterSkin, "leave me");

        await fixture.Service.RestoreAsync(fixture.Plugins, archive.FileName);

        Assert.True(File.Exists(laterSkin));
    }

    [Fact]
    public async Task CreateBackup_WithNothingToSave_IsRejected()
    {
        using var temp = new TempDirectory();
        var game = temp.Combine("LOTRO");
        Directory.CreateDirectory(Path.Combine(game, "Plugins"));
        var service = new ProfileBackupService(temp.Combine("backups"), "test");
        var ex = await Assert.ThrowsAsync<AppException>(() => service.CreateBackupAsync(Path.Combine(game, "Plugins")));
        Assert.Equal("backup.nothing_to_save", ex.Code);
    }

    [Fact]
    public async Task Restore_RejectsTraversalAndUnsupportedArchive_WithoutChangingFiles()
    {
        using var fixture = new Fixture();
        var backups = Path.Combine(fixture.Temp.Path, "Backups", "Profiles");
        Directory.CreateDirectory(backups);
        var evilPath = Path.Combine(backups, "evil.zip");
        using (var memory = new MemoryStream())
        {
            using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            {
                WriteZipEntry(zip, "manifest.json", """{"formatVersion":1,"pluginDataIncluded":true,"createdAtUtc":"2026-01-01T00:00:00Z"}""");
                WriteZipEntry(zip, "PluginData/../../evil.txt", "bad");
            }
            await File.WriteAllBytesAsync(evilPath, memory.ToArray());
        }
        var originalFile = Path.Combine(fixture.PluginData, "account", "AllServers", "Foo.plugindata");
        var before = await File.ReadAllTextAsync(originalFile);

        var ex = await Assert.ThrowsAsync<AppException>(() => fixture.Service.RestoreAsync(fixture.Plugins, "evil.zip"));

        Assert.Equal("backup.unsafe_archive", ex.Code);
        Assert.Equal(before, await File.ReadAllTextAsync(originalFile));
        Assert.False(File.Exists(Path.Combine(fixture.Game, "evil.txt")));
        Assert.True(File.Exists(Path.Combine(backups, "evil.zip")));
        Assert.Contains(fixture.Service.ListBackups(), b => b.IsPreRestoreBackup);

        var future = Path.Combine(backups, "future.zip");
        using (var memory = new MemoryStream())
        {
            using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
                WriteZipEntry(zip, "manifest.json", """{"formatVersion":99,"pluginDataIncluded":true}""");
            await File.WriteAllBytesAsync(future, memory.ToArray());
        }
        var unsupported = await Assert.ThrowsAsync<AppException>(() => fixture.Service.RestoreAsync(fixture.Plugins, "future.zip"));
        Assert.Equal("backup.unsupported_version", unsupported.Code);
        Assert.Equal(before, await File.ReadAllTextAsync(originalFile));
    }

    [Fact]
    public async Task Restore_InvalidFileName_IsRejected()
    {
        using var fixture = new Fixture();
        var ex = await Assert.ThrowsAsync<AppException>(() => fixture.Service.RestoreAsync(fixture.Plugins, "..\\something.zip"));
        Assert.Equal("backup.invalid_name", ex.Code);
    }

    [Fact]
    public async Task DeleteBackup_RemovesOnlyTheArchive_AndValidatesItsName()
    {
        using var fixture = new Fixture();
        var archive = await fixture.Service.CreateBackupAsync(fixture.Plugins);
        var archivePath = Path.Combine(fixture.Temp.Path, "Backups", "Profiles", archive.FileName);
        Assert.True(File.Exists(archivePath));

        var deleted = fixture.Service.DeleteBackup(archive.FileName);

        Assert.Equal(archive.FileName, deleted);
        Assert.False(File.Exists(archivePath));
        Assert.Empty(fixture.Service.ListBackups());
        Assert.True(File.Exists(Path.Combine(fixture.PluginData, "account", "AllServers", "Foo.plugindata")));
        var invalid = Assert.Throws<AppException>(() => fixture.Service.DeleteBackup("..\\something.zip"));
        Assert.Equal("backup.invalid_name", invalid.Code);
        var missing = Assert.Throws<AppException>(() => fixture.Service.DeleteBackup("missing.zip"));
        Assert.Equal("backup.not_found", missing.Code);
    }

    private static void WriteZipEntry(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name);
        using var stream = entry.Open();
        stream.Write(Encoding.UTF8.GetBytes(content));
    }
}
