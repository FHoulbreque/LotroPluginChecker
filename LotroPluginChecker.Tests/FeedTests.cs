using LotroPluginChecker.Core;

namespace LotroPluginChecker.Tests;

public sealed class FeedTests
{
    private const string Sample = """
        <?xml version="1.0" encoding="utf-8"?>
        <Favorites>
          <Ui>
            <UID>42</UID><UIName>Sample &amp; Plugin</UIName><UIAuthorName>Ada</UIAuthorName>
            <UIVersion>v1.2.0</UIVersion><UIUpdated>1700000000</UIUpdated><UIDownloads>1234</UIDownloads>
            <UICategory>Utilities</UICategory>
            <UIDescription><![CDATA[<p>Hello &amp;amp; <b>world</b><br/>Next line</p><script>alert(1)</script>]]></UIDescription>
            <UIFile>sample-1.2.zip</UIFile><UIMD5>0123456789abcdef0123456789ABCDEF</UIMD5>
            <UISize>2048</UISize>
            <UIFileURL>http://www.lotrointerface.com/downloads/download42</UIFileURL>
          </Ui>
          <Ui>
            <UID>7</UID><UIName>Minimal</UIName><UIVersion>0.1</UIVersion>
            <UIFileURL>https://example.test/get?id=7</UIFileURL>
          </Ui>
          <Ui>
            <UID>42</UID><UIName>Duplicate</UIName><UIVersion>9</UIVersion><UIFileURL>https://example.test/dup</UIFileURL>
          </Ui>
          <Ui>
            <UID>oops</UID><UIName>Broken</UIName><UIVersion>1</UIVersion><UIFileURL>https://example.test/bad</UIFileURL>
          </Ui>
        </Favorites>
        """;

    [Fact]
    public void Parse_LegacyFavorites_MapsAllFieldsAndWarnings()
    {
        var result = FeedXmlParser.Parse(Sample);

        Assert.Equal(2, result.Items.Count);
        var first = result.Items[0];
        Assert.Equal(42, first.Id);
        Assert.Equal("Sample & Plugin", first.Name);
        Assert.Equal("Ada", first.Author);
        Assert.Equal("v1.2.0", first.Version);
        Assert.Equal(1234, first.Downloads);
        Assert.Equal(2048, first.SizeBytes);
        Assert.Equal("https://www.lotrointerface.com/downloads/download42", first.DownloadUrl);
        Assert.Equal("0123456789abcdef0123456789abcdef", first.Md5);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1700000000), first.UpdatedAt);
        Assert.Equal("Hello & world\nNext line", first.Description);
        Assert.Contains(result.Warnings, w => w.Contains("duplicate UID 42"));
        Assert.Contains(result.Warnings, w => w.Contains("invalid or missing UID"));

        var second = result.Items[1];
        Assert.Equal("Minimal", second.Name);
        Assert.Equal("plugin-7.zip", second.FileName);
        Assert.Equal("https://example.test/get?id=7", second.DownloadUrl);
        Assert.Null(second.UpdatedAt);
    }

    [Fact]
    public void Parse_UnsupportedRoot_IsRejected()
    {
        var ex = Assert.Throws<AppException>(() => FeedXmlParser.Parse("<ArrayOfPlugin><plugin /></ArrayOfPlugin>"));
        Assert.Equal("feed.unsupported_format", ex.Code);
    }

    [Fact]
    public void Parse_Dtd_IsForbidden()
    {
        const string xml = "<!DOCTYPE Favorites [<!ENTITY xxe SYSTEM 'file:///c:/windows/win.ini'>]><Favorites><Ui><UID>1</UID><UIName>&xxe;</UIName><UIVersion>1</UIVersion><UIFileURL>https://example.test/a</UIFileURL></Ui></Favorites>";
        var ex = Assert.Throws<AppException>(() => FeedXmlParser.Parse(xml));
        Assert.Equal("feed.invalid_xml", ex.Code);
    }

    [Theory]
    [InlineData("http://www.lotrointerface.com/downloads/download42", "https://www.lotrointerface.com/downloads/download42")]
    [InlineData("https://cdn.example.test/file.zip", "https://cdn.example.test/file.zip")]
    public void DownloadUrl_IsNormalized(string input, string expected)
    {
        Assert.True(FeedXmlParser.TryNormalizeDownloadUrl(input, out var normalized));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData("ftp://example.test/file.zip")]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///c:/secret.zip")]
    [InlineData("https://user:pass@example.test/file.zip")]
    [InlineData("")]
    public void DownloadUrl_UnsafeSchemes_AreRejected(string input)
    {
        Assert.False(FeedXmlParser.TryNormalizeDownloadUrl(input, out _));
    }

    [Fact]
    public void HtmlToPlainText_EscapedHtmlAndBreaks_AreDecodedSafely()
    {
        var text = FeedXmlParser.HtmlToPlainText("<p>One &amp;amp; two</p><br><strong>three</strong><style>x{}</style>");
        Assert.Equal("One & two\n\nthree", text);
    }

    [Fact]
    public async Task Cache_RoundTripsOnlyForSameSource()
    {
        using var temp = new TempDirectory();
        var store = new FeedCacheStore(temp.Combine("feed.xml"), temp.Combine("feed.meta.json"));
        var parsed = FeedXmlParser.Parse(Sample);
        var snapshot = new FeedSnapshot("https://api.lotrointerface.com/fav/plugincompendium.xml", DateTimeOffset.UtcNow, parsed.Items);

        await store.SaveAsync(snapshot, Sample);
        var loaded = await store.LoadAsync(snapshot.SourceUrl);
        Assert.NotNull(loaded);
        Assert.Equal(2, loaded!.Items.Count);
        Assert.Equal(snapshot.FetchedAt, loaded.FetchedAt);
        Assert.Null(await store.LoadAsync("https://example.test/another.xml"));
    }
}
