// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using System.Text.RegularExpressions;
using Docfx.Common;
using Docfx.Tests.Common;

namespace Docfx.Tests;

/// <summary>
/// Tests the text direction that docfx writes to the pages of a docset.
/// </summary>
[Collection("docfx STA")]
public class TextDirectionBuildTest : TestBase
{
    private const string ModernTemplate = """[ "default", "modern" ]""";

    [Fact]
    public async Task PagesGetTheDirectionOfTheirLanguage()
    {
        var directory = GetRandomFolder();
        CreateFile("index.md", "# Home\n\n## Section\n\nText.", directory);

        // (name, global metadata, templates, html tag, stylesheet of the modern template)
        (string Name, string GlobalMetadata, string Templates, string HtmlTag, string? Stylesheet)[] cases =
        [
            // Right-to-left languages get dir="rtl" and the right-to-left stylesheet
            ("fa", """{ "_lang": "fa" }""", ModernTemplate, """<html lang="fa" dir="rtl">""", "docfx.rtl.min.css"),
            ("ar", """{ "_lang": "ar-SA" }""", ModernTemplate, """<html lang="ar-SA" dir="rtl">""", "docfx.rtl.min.css"),
            ("he", """{ "_lang": "he" }""", ModernTemplate, """<html lang="he" dir="rtl">""", "docfx.rtl.min.css"),
            ("ur", """{ "_lang": "ur-PK" }""", ModernTemplate, """<html lang="ur-PK" dir="rtl">""", "docfx.rtl.min.css"),
            ("pa-arab", """{ "_lang": "pa-Arab" }""", ModernTemplate, """<html lang="pa-Arab" dir="rtl">""", "docfx.rtl.min.css"),

            // Left-to-right languages keep the browser default
            ("en", """{ "_lang": "en" }""", ModernTemplate, """<html lang="en">""", "docfx.min.css"),
            ("ja", """{ "_lang": "ja-JP" }""", ModernTemplate, """<html lang="ja-JP">""", "docfx.min.css"),
            ("pa", """{ "_lang": "pa" }""", ModernTemplate, """<html lang="pa">""", "docfx.min.css"),
            ("no-language", "{}", ModernTemplate, "<html>", "docfx.min.css"),

            // The direction can be set explicitly, e.g. for a language docfx doesn't know
            ("dir-rtl", """{ "_dir": "rtl" }""", ModernTemplate, """<html dir="rtl">""", "docfx.rtl.min.css"),
            ("dir-ltr", """{ "_lang": "fa", "_dir": "ltr" }""", ModernTemplate, """<html lang="fa" dir="ltr">""", "docfx.min.css"),

            // The default template writes the direction too
            ("default-template", """{ "_lang": "fa" }""", """[ "default" ]""", """<html lang="fa" dir="rtl">""", null),
        ];

        foreach (var testCase in cases)
        {
            var site = await BuildAsync(directory, testCase.Name, testCase.GlobalMetadata, testCase.Templates);
            var html = File.ReadAllText(Path.Combine(site, "index.html"));

            Assert.Contains(testCase.HtmlTag, html);
            if (testCase.Stylesheet is not null)
            {
                // The page loads the stylesheet of its direction only
                var stylesheet = Assert.Single(html.Split('\n'), line => line.Contains("stylesheet") && line.Contains("docfx."));
                Assert.Equal($"""<link rel="stylesheet" href="public/{testCase.Stylesheet}">""", stylesheet.Trim());
                Assert.True(File.Exists(Path.Combine(site, "public", testCase.Stylesheet)), $"{testCase.Stylesheet} is copied to the site");
            }
        }
    }

    [Fact]
    public async Task APagesDirectionIsDeterminedFromItsOwnLanguage()
    {
        var directory = GetRandomFolder();

        // A Persian docset with pages in other languages, and one that is forced left-to-right
        CreateFile("index.md", "# خانه\n\nمتن.", directory);
        CreateFile("english.md", "# English\n\nText.", directory);
        CreateFile("swedish.md", "---\n_lang: sv\n---\n\n# Svenska\n\nText.", directory);
        CreateFile("forced.md", "# Forced\n\nText.", directory);
        var site = await BuildAsync(directory, "fa", """{ "_lang": "fa" }""", ModernTemplate,
            fileMetadata: """{ "_lang": { "english.md": "en" }, "_dir": { "forced.md": "ltr" } }""");

        AssertPage(site, "index.html", """<html lang="fa" dir="rtl">""", "docfx.rtl.min.css");

        // The language of a page wins over the language of the docset, whether it is set by
        // file metadata or in the YAML header of the page
        AssertPage(site, "english.html", """<html lang="en">""", "docfx.min.css");
        AssertPage(site, "swedish.html", """<html lang="sv">""", "docfx.min.css");

        // An explicit direction is kept
        AssertPage(site, "forced.html", """<html lang="fa" dir="ltr">""", "docfx.min.css");

        // An English docset with an Arabic page
        CreateFile("index.md", "# Home\n\nText.", directory);
        CreateFile("arabic.md", "# مقدمة\n\nنص.", directory);
        site = await BuildAsync(directory, "en", """{ "_lang": "en" }""", ModernTemplate,
            fileMetadata: """{ "_lang": { "arabic.md": "ar" } }""");

        AssertPage(site, "index.html", """<html lang="en">""", "docfx.min.css");
        AssertPage(site, "arabic.html", """<html lang="ar" dir="rtl">""", "docfx.rtl.min.css");
    }

    [Fact]
    public async Task AnInvalidDirectionIsReportedOnce()
    {
        var directory = GetRandomFolder();
        CreateFile("index.md", "# Home\n\nText.", directory);
        CreateFile("toc.yml", "- name: Home\n  href: index.md", directory);

        // The warning is logged once for the docset, not for every page. The direction falls
        // back to the language.
        var listener = TestLoggerListener.CreateLoggerListenerWithCodeFilter(WarningCodes.Build.InvalidTextDirection);
        Logger.RegisterListener(listener);
        string html;
        try
        {
            var site = await BuildAsync(directory, "invalid", """{ "_lang": "fa", "_dir": "auto" }""", ModernTemplate);
            html = File.ReadAllText(Path.Combine(site, "index.html"));
        }
        finally
        {
            Logger.UnregisterListener(listener);
        }

        var warning = Assert.Single(listener.Items);
        Assert.Equal("""Invalid value "auto" for _dir, expected "rtl" or "ltr".""", warning.Message);
        Assert.Contains("""<html lang="fa" dir="rtl">""", html);
    }

    private static void AssertPage(string site, string page, string htmlTag, string stylesheet)
    {
        var html = File.ReadAllText(Path.Combine(site, page));

        Assert.Equal(htmlTag, Regex.Match(html, @"<html[^>]*>").Value);

        // The page loads the stylesheet of its direction only
        var link = Assert.Single(html.Split('\n'), line => line.Contains("stylesheet") && line.Contains("docfx."));
        Assert.Equal($"""<link rel="stylesheet" href="public/{stylesheet}">""", link.Trim());
    }

    private static async Task<string> BuildAsync(string directory, string name, string globalMetadata, string templates, string? fileMetadata = null)
    {
        var config = CreateFile($"docfx-{name}.json",
            $$"""
            {
              "build": {
                "content": [{ "files": [ "**/*.md", "**/*.yml" ], "exclude": [ "_site*/**" ] }],
                "template": {{templates}},
                "dest": "_site-{{name}}",
                "globalMetadata": {{globalMetadata}}{{(fileMetadata is null ? "" : $",\n    \"fileMetadata\": {fileMetadata}")}}
              }
            }
            """, directory);
        await Docset.Build(config);
        return Path.Combine(directory, $"_site-{name}");
    }
}
