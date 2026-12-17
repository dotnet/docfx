// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Xunit;

namespace Docfx.Build.Engine.Tests;

public class SiteUrlTest
{
    private static readonly Uri s_site = new("https://docs.example.invalid:8443/articles/toc.json");

    [Theory]
    [InlineData("https://DOCS.example.invalid:443/guide", "https://docs.example.invalid/other?q=1#title", true)]
    [InlineData("https://bücher.example.invalid/", "https://xn--bcher-kva.example.invalid/", true)]
    [InlineData("http://docs.example.invalid:8080/a", "http://docs.example.invalid:8080/b", true)]
    [InlineData("https://docs.example.invalid:8080/", "http://docs.example.invalid:8080/", false)]
    [InlineData("https://docs.example.invalid/", "https://other.example.invalid/", false)]
    [InlineData("https://docs.example.invalid/", "https://docs.example.invalid:8443/", false)]
    [InlineData("https://docs.example.invalid/", "relative.html", false)]
    [InlineData("file:///a.html", "file:///b.html", false)]
    public void ComparesHttpOrigins(string left, string right, bool expected)
    {
        var first = new Uri(left, UriKind.RelativeOrAbsolute);
        var second = new Uri(right, UriKind.RelativeOrAbsolute);
        Assert.Equal(expected, SiteUrl.IsSameOrigin(first, second));
        Assert.Equal(expected, SiteUrl.IsSameOrigin(second, first));
    }

    [Theory]
    [InlineData("")]
    [InlineData("/")]
    [InlineData("https://example.invalid/cover.html")]
    [InlineData("https://docs.example.invalid:8443/cover.html")]
    [InlineData("file:///pdf/cover.html")]
    [InlineData("//example.invalid/cover.html")]
    [InlineData("//docs.example.invalid:8081/cover.html")]
    [InlineData(@"\\example.invalid\cover.html")]
    [InlineData(@"/\example.invalid/cover.html")]
    public void RejectsNonSitePaths(string path)
    {
        Assert.Null(SiteUrl.ResolveFromRoot(s_site, path));
    }

    [Theory]
    [InlineData("pdf/cover.html", "/pdf/cover.html")]
    [InlineData("./pdf/cover.html", "/pdf/cover.html")]
    [InlineData("/pdf/cover.html", "/pdf/cover.html")]
    [InlineData(@"pdf\cover.html", "/pdf/cover.html")]
    [InlineData("cover:2026.html", "/cover:2026.html")]
    [InlineData("pdf/cover:2026*.html", "/pdf/cover:2026*.html")]
    [InlineData("/example.invalid:8080/cover.html", "/example.invalid:8080/cover.html")]
    [InlineData("/127.0.0.1:8081/cover.html", "/127.0.0.1:8081/cover.html")]
    [InlineData("/pdf/my cover.html?v=1#title", "/pdf/my%20cover.html?v=1#title")]
    [InlineData("_pdftoc/articles/my%20guide/toc.json", "/_pdftoc/articles/my%20guide/toc.json")]
    public void ResolvesFromSiteRoot(string path, string expectedPath)
    {
        var url = SiteUrl.ResolveFromRoot(s_site, path);
        Assert.Equal($"https://docs.example.invalid:8443{expectedPath}", url?.AbsoluteUri);
    }
}
