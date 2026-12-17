namespace LotroPluginChecker.Tests;

internal sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        var configuredRoot = Environment.GetEnvironmentVariable("LOTRO_TEST_TEMP");
        var root = string.IsNullOrWhiteSpace(configuredRoot)
            ? System.IO.Path.Combine(AppContext.BaseDirectory, "test-temp")
            : System.IO.Path.GetFullPath(configuredRoot);
        Path = System.IO.Path.Combine(root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string Combine(params string[] parts) =>
        System.IO.Path.Combine(new[] { Path }.Concat(parts).ToArray());

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
