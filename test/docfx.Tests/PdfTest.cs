// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Docfx.Pdf;
using Docfx.Tests.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Actions;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Outline;
using UglyToad.PdfPig.Outline.Destinations;

namespace Docfx.Tests;

[Collection("docfx STA")]
public class PdfTest : TestBase
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void UnsetCoverPageDoesNotWarn(string coverPage)
    {
        using var listener = new TestListenerScope();
        Assert.Null(PdfBuilder.GetCoverPageUrl(new Uri("http://127.0.0.1:8080/toc.json"), coverPage, "toc.json"));
        Assert.Empty(listener.Items);
    }

    [Fact]
    public void RootRelativeCoverPageDoesNotWarn()
    {
        using var listener = new TestListenerScope();
        var outlineUrl = new Uri("http://127.0.0.1:8080/articles/toc.json");
        var url = PdfBuilder.GetCoverPageUrl(outlineUrl, "/pdf/cover.html", "articles/toc.json");
        Assert.Equal("http://127.0.0.1:8080/pdf/cover.html", url?.AbsoluteUri);
        Assert.Empty(listener.Items);
    }

    [Fact]
    public async Task RootRelativeCoverPageIsExcludedFromHeadersAndHeadingToc()
    {
        using var pdf = await BuildPdf(false, false, customTemplates: true, coverPage: "/cover.html", useHeadings: true);

        var cover = pdf.GetPage(1).Text;
        Assert.Contains("Cover body", cover);
        Assert.DoesNotContain("HEADER-", cover);
        Assert.DoesNotContain("FOOTER-", cover);
        var toc = pdf.GetPage(2).Text;
        Assert.Contains("First article body", toc);
        Assert.DoesNotContain("Cover body", toc);
    }

    [Fact]
    public async Task InvalidCoverPageWarnsOnceAndKeepsContent()
    {
        using var listener = new TestLoggerListener();
        using var pdf = await BuildPdf(false, false, customTemplates: false, coverPage: "//example.invalid/cover.html", listener: listener);

        var warning = Assert.Single(listener.GetItemsByLogLevel(Docfx.Common.LogLevel.Warning), item => item.Message.Contains("pdfCoverPage"));
        Assert.EndsWith(Path.Combine("_site", "toc.json"), warning.File);
        Assert.Equal(4, pdf.NumberOfPages);
        Assert.Contains("Table of Contents", pdf.GetPage(1).Text);
        Assert.Contains("First article body", pdf.GetPage(3).Text);
        Assert.Contains("Second article body", pdf.GetPage(4).Text);
    }

    [Fact]
    public async Task APageThatDoesNotAnswerIsGivenUpOn()
    {
        // as a page whose own script keeps it busy answers nothing, which Playwright waits for without a timeout
        var never = new TaskCompletionSource<string>();
        var (answered, answer) = await PdfBuilder.WaitOrGiveUp(never.Task, TimeSpan.FromMilliseconds(10), CancellationToken.None);
        Assert.False(answered);
        Assert.Null(answer);
        // failing once given up on, as when the page is closed, says nothing
        never.SetException(new InvalidOperationException("closed"));

        Assert.Equal((true, "state"), await PdfBuilder.WaitOrGiveUp(Task.FromResult("state"), TimeSpan.FromMilliseconds(10), CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => PdfBuilder.WaitOrGiveUp(Task.FromException<string>(new InvalidOperationException()), TimeSpan.FromSeconds(1), CancellationToken.None));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task HeaderFooterOnCoverAndToc(bool? onCover, bool? onToc)
    {
        using var pdf = await BuildPdf(onCover, onToc, customTemplates: true);

        AssertPages(pdf);
        foreach (var page in pdf.GetPages())
        {
            var showHeaderFooter = page.Number switch
            {
                1 => onCover is true,
                2 or 3 => onToc is true,
                _ => true,
            };

            var header = string.Concat(page.Letters.Where(l => l.BoundingBox.Bottom > page.Height - 50).Select(l => l.Value));
            var footer = string.Concat(page.Letters.Where(l => l.BoundingBox.Top < 50).Select(l => l.Value));
            if (showHeaderFooter)
            {
                Assert.Equal($"HEADER-{page.Number}-OF-5", header);
                Assert.Equal($"FOOTER-{page.Number}-OF-5", footer);
            }
            else
            {
                Assert.Empty(header);
                Assert.Empty(footer);
                Assert.DoesNotContain("HEADER-", page.Text);
                Assert.DoesNotContain("FOOTER-", page.Text);
            }
        }
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task DefaultFooterOnCoverAndToc(bool? onCover, bool? onToc)
    {
        using var pdf = await BuildPdf(onCover, onToc, customTemplates: false);

        AssertPages(pdf);
        foreach (var page in pdf.GetPages())
        {
            var showFooter = page.Number switch
            {
                1 => onCover is true,
                2 or 3 => onToc is true,
                _ => true,
            };

            var header = string.Concat(page.Letters.Where(l => l.BoundingBox.Bottom > page.Height - 50).Select(l => l.Value));
            var footer = string.Concat(page.Letters.Where(l => l.BoundingBox.Top < 50).Select(l => l.Value));
            Assert.Empty(header);
            Assert.Equal(showFooter ? $"{page.Number} / 5" : "", footer);
        }
    }

    [Theory]
    [InlineData("A4 landscape", 842, 595, true)]
    [InlineData("A3 portrait", 842, 1191, true)]
    [InlineData("160mm 230mm", 454, 652, true)]
    [InlineData("230mm 160mm", 652, 454, true)]
    [InlineData("A4 landscape", 842, 595, false)]
    public async Task StaticHeaderFooterOnDifferentPageSizes(string coverPageSize, double coverWidth, double coverHeight, bool onCover)
    {
        using var pdf = await BuildPdf(onCover, true, customTemplates: true, coverPageSize, staticTemplates: true);

        AssertPages(pdf);
        Assert.InRange(pdf.GetPage(1).Width, coverWidth - 1, coverWidth + 1);
        Assert.InRange(pdf.GetPage(1).Height, coverHeight - 1, coverHeight + 1);

        foreach (var page in pdf.GetPages())
        {
            if (page.Number > 1)
            {
                Assert.InRange(page.Width, 594, 596);
                Assert.InRange(page.Height, 841, 843);
            }

            var showHeaderFooter = page.Number > 1 || onCover;
            AssertMargin(page, showHeaderFooter ? "HEADER-STATIC" : "", header: true);
            AssertMargin(page, showHeaderFooter ? "FOOTER-STATIC" : "", header: false);
        }

        static void AssertMargin(Page page, string expected, bool header)
        {
            var letters = page.Letters.Where(l => header
                ? l.BoundingBox.Bottom > page.Height - 50
                : l.BoundingBox.Top < 50).ToArray();

            Assert.Equal(expected, string.Concat(letters.Select(l => l.Value)));
            if (expected.Length == 0)
                return;

            Assert.All(letters, letter =>
            {
                Assert.InRange(letter.BoundingBox.Left, 0, page.Width);
                Assert.InRange(letter.BoundingBox.Right, 0, page.Width);
                Assert.InRange(letter.BoundingBox.Bottom, header ? page.Height - 50 : 0, header ? page.Height : 50);
                Assert.InRange(letter.BoundingBox.Top, header ? page.Height - 50 : 0, header ? page.Height : 50);
            });
            Assert.InRange(letters.Max(l => l.BoundingBox.Right), page.Width - 50, page.Width);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BookmarksNavigateToTopOfPage(bool groupChapters)
    {
        using var pdf = await BuildPdf(false, false, customTemplates: false,
            firstPageSize: "Letter", secondPageSize: "A4 landscape", groupChapters: groupChapters);

        Assert.True(pdf.TryGetBookmarks(out var bookmarks));
        var chapters = bookmarks.Roots;
        if (groupChapters)
        {
            var group = Assert.IsType<DocumentBookmarkNode>(Assert.Single(chapters));
            AssertPageDestination(pdf, group.Destination, 4);
            chapters = group.Children;
        }

        Assert.Collection(chapters,
            bookmark => AssertPageDestination(pdf, Assert.IsType<DocumentBookmarkNode>(bookmark).Destination, 4),
            bookmark => AssertPageDestination(pdf, Assert.IsType<DocumentBookmarkNode>(bookmark).Destination, 5));
    }

    [Fact]
    public async Task TocLinksNavigateToTopOfPage()
    {
        using var pdf = await BuildPdf(false, false, customTemplates: false,
            firstPageSize: "Letter", secondPageSize: "A4 landscape");

        for (var pageNumber = 2; pageNumber <= 3; pageNumber++)
        {
            var links = pdf.GetPage(pageNumber).GetAnnotations()
                .Select(annotation => annotation.Action).OfType<GoToAction>().ToArray();

            Assert.NotEmpty(links);
            Assert.All(links, link => AssertPageDestination(pdf, link.Destination, pageNumber + 2));
        }
    }

    [Fact]
    public async Task HeadingsTocListsTheHeadingsOfThePage()
    {
        var directory = GetRandomFolder();
        var configPath = CreateFile("docfx.json",
            """
            {
                "build": {
                    "content": [{ "files": [ "*.md", "toc.yml" ] }],
                    "template": ["default"],
                    "dest": "_site"
                }
            }
            """, directory);
        CreateFile("toc.yml",
            """
            pdf: true
            pdfTocPage: true
            pdfTocSource: headings
            pdfTocHeadingDepth: 3
            items:
            - name: Setup
              href: setup.md
            """, directory);
        CreateFile("setup.md",
            """
            # Setup

            ## Install the tool

            ### Check the prerequisites

            #### Deeper than the depth

            ## Run the tool

            <div id="component"></div>
            <script>
            document.getElementById('component').attachShadow({ mode: 'open' }).innerHTML = '<h2 id="shadow">Inside a component</h2>';
            </script>
            """, directory);

        await Docset.Build(configPath);
        await Docset.Pdf(configPath);

        using var pdf = PdfDocument.Open(Path.Combine(directory, "_site", "toc.pdf"));
        var toc = pdf.GetPage(1).Text;
        Assert.Contains("Install the tool", toc);
        Assert.Contains("Check the prerequisites", toc);
        Assert.Contains("Run the tool", toc);
        // Playwright selectors look inside open shadow roots
        Assert.Contains("Inside a component", toc);
        Assert.DoesNotContain("Deeper than the depth", toc);
        Assert.True(toc.IndexOf("Install the tool") < toc.IndexOf("Check the prerequisites"));
        Assert.True(toc.IndexOf("Check the prerequisites") < toc.IndexOf("Run the tool"));
    }

    [Theory]
    [InlineData("\"default\"", false)]
    [InlineData("\"default\", \"modern\"", true)]
    public async Task HeadingsTocListsTheHeadingsOfATabThatIsNotSelectedOnlyIfItIsPrinted(string templates, bool printed)
    {
        var directory = GetRandomFolder();
        var configPath = CreateFile("docfx.json",
            $$"""
            {
                "build": {
                    "content": [{ "files": [ "*.md", "toc.yml" ] }],
                    "template": [{{templates}}],
                    "dest": "_site"
                }
            }
            """, directory);
        CreateFile("toc.yml",
            """
            pdf: true
            pdfTocPage: true
            pdfTocSource: headings
            items:
            - name: Setup
              href: setup.md
            """, directory);
        CreateFile("setup.md",
            """
            # Setup

            ## Before the tabs

            # [Windows](#tab/windows)

            ## On Windows

            Windows text.

            # [Linux](#tab/linux)

            ## On Linux

            Linux text.

            ---

            ## After the tabs
            """, directory);

        await Docset.Build(configPath);
        await Docset.Pdf(configPath);

        using var pdf = PdfDocument.Open(Path.Combine(directory, "_site", "toc.pdf"));
        var toc = pdf.GetPage(1).Text;
        Assert.Contains("Before the tabs", toc);
        Assert.Contains("On Windows", toc);
        Assert.Contains("After the tabs", toc);
        // the modern template prints every tab, the default template only the selected one
        var content = pdf.GetPages().Skip(1).Select(page => page.Text).ToArray();
        Assert.Equal(printed, content.Any(text => text.Contains("On Linux")));
        Assert.Equal(printed, toc.Contains("On Linux"));
    }

    [Fact]
    public async Task LoadsPagesFromAPortChromiumRestricts()
    {
        await using var server = await ServeOnRestrictedPort();
        var url = server.Urls.First();

        PlaywrightHelper.EnsurePlaywrightNodeJsPath();
        Microsoft.Playwright.Program.Main(["install", "chromium", "--only-shell"]);
        using var playwright = await Playwright.CreateAsync();

        await using (var browser = await playwright.Chromium.LaunchAsync())
        {
            var page = await browser.NewPageAsync();
            var error = await Assert.ThrowsAsync<PlaywrightException>(() => page.GotoAsync(url));
            Assert.Contains("ERR_UNSAFE_PORT", error.Message);
        }

        await using (var browser = await playwright.Chromium.LaunchAsync(new() { Args = PdfBuilder.GetBrowserArgs(new(url)) }))
        {
            var page = await browser.NewPageAsync();
            await page.GotoAsync(url);
            Assert.Equal("Served", await page.TextContentAsync("body"));
        }

        static async Task<WebApplication> ServeOnRestrictedPort()
        {
            foreach (var port in new[] { 1723, 6000, 6665, 10080, 5060 })
            {
                var builder = WebApplication.CreateBuilder();
                builder.Logging.ClearProviders();
                builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
                var app = builder.Build();
                app.MapGet("/", () => Results.Content("<html><body>Served</body></html>", "text/html"));
                try
                {
                    await app.StartAsync();
                    return app;
                }
                catch (IOException)
                {
                    // the port is taken on this machine: another restricted one shows the same
                    await app.DisposeAsync();
                }
            }

            Assert.Skip("Every restricted port tried is taken.");
            return null;
        }
    }

    private static void AssertPageDestination(PdfDocument pdf, ExplicitDestination destination, int pageNumber)
    {
        Assert.Equal(pageNumber, destination.PageNumber);
        Assert.Equal(ExplicitDestinationType.FitHorizontally, destination.Type);
        Assert.Equal(pdf.GetPage(pageNumber).MediaBox.Bounds.Top, destination.Coordinates.Top);
    }

    private async Task<PdfDocument> BuildPdf(
        bool? onCover, bool? onToc, bool customTemplates, string coverPageSize = null, bool staticTemplates = false,
        string firstPageSize = null, string secondPageSize = null, bool groupChapters = false,
        string coverPage = "cover.html", bool useHeadings = false, TestLoggerListener listener = null)
    {
        var directory = GetRandomFolder();
        var configPath = CreateFile("docfx.json",
            """
            {
                "build": {
                    "content": [{ "files": [ "toc.yml" ] }],
                    "resource": [{ "files": [ "*.html", "public/*.css" ] }],
                    "template": ["default"],
                    "dest": "_site"
                }
            }
            """, directory);

        var chapters =
            """
            - name: ChapterOne
              href: first.html
            - name: ChapterTwo
              href: second.html
            """;
        if (groupChapters)
            chapters = "- name: Chapters\n  items:\n  " + chapters.Replace("\n", "\n  ");

        var toc =
            $"""
            pdf: true
            pdfCoverPage: {coverPage}
            pdfTocPage: true
            items:
            """ + "\n" + chapters;
        if (useHeadings)
            toc += "\npdfTocSource: headings";
        if (onCover.HasValue)
            toc += $"\npdfHeaderFooterOnCover: {onCover.Value.ToString().ToLowerInvariant()}";
        if (onToc.HasValue)
            toc += $"\npdfHeaderFooterOnToc: {onToc.Value.ToString().ToLowerInvariant()}";
        if (customTemplates)
        {
            var header = staticTemplates
                ? "HEADER-STATIC"
                : """HEADER-<span class="pageNumber"></span>-OF-<span class="totalPages"></span>""";
            var footer = staticTemplates
                ? "FOOTER-STATIC"
                : """FOOTER-<span class='pageNumber'></span>-OF-<span class='totalPages'></span>""";
            toc += $"""

                pdfHeaderTemplate: '{Template(header)}'
                pdfFooterTemplate: footer.html
                """;
            CreateFile("footer.html", Template(footer), directory);
        }

        CreateFile("toc.yml", toc, directory);
        CreateFile("public/main.css",
            """
            @page { size: A4; margin: 1in; }
            body { font-family: Arial, sans-serif; font-size: 16px; }
            .pdftoc li + li { break-before: page; }
            """, directory);
        CreateFile("public/docfx.min.css", "", directory);
        CreateFile("cover.html", Html("Cover body", coverPageSize), directory);
        CreateFile("first.html", Html("First article body", firstPageSize), directory);
        CreateFile("second.html", Html("Second article body", secondPageSize), directory);

        await Docset.Build(configPath);
        if (listener != null)
            Docfx.Common.Logger.RegisterListener(listener);
        await Docset.Pdf(configPath);

        return PdfDocument.Open(Path.Combine(directory, "_site", "toc.pdf"));

        string Html(string body, string pageSize = null)
        {
            if (useHeadings)
                body = $"""<article><h1 id="title">{body}</h1></article>""";
            return $$"""<!DOCTYPE html><html><head><link rel="stylesheet" href="public/main.css"><style>@page { size: {{pageSize ?? "A4"}}; }</style></head><body>{{body}}</body></html>""";
        }

        static string Template(string text) =>
            $"""<div style="width: 100%; font-size: 12px;"><div style="float: right; padding: 0 2em;">{text}</div></div>""";
    }

    private static void AssertPages(PdfDocument pdf)
    {
        Assert.Equal(5, pdf.NumberOfPages);
        Assert.Contains("Cover body", pdf.GetPage(1).Text);
        Assert.Contains("Table of Contents", pdf.GetPage(2).Text);
        Assert.Matches(@"ChapterOne\s*4", pdf.GetPage(2).Text);
        Assert.Matches(@"ChapterTwo\s*5", pdf.GetPage(3).Text);
        Assert.Contains("First article body", pdf.GetPage(4).Text);
        Assert.Contains("Second article body", pdf.GetPage(5).Text);

        Assert.True(pdf.TryGetBookmarks(out var bookmarks));
        Assert.Collection(bookmarks.Roots,
            bookmark => Assert.Equal(4, Assert.IsType<DocumentBookmarkNode>(bookmark).Destination.PageNumber),
            bookmark => Assert.Equal(5, Assert.IsType<DocumentBookmarkNode>(bookmark).Destination.PageNumber));
    }
}
