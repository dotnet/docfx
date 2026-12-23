// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Docfx.Common;
using Docfx.Tests.Common;

namespace Docfx.Tests;

/// <summary>
/// End-to-end tests for the fallback folder: a locale or version that maps the folder of
/// the default locale into its own output, declared with <c>"fallback": true</c> on the
/// content mapping. The build resolves the links between the folders (#11240).
/// </summary>
[Collection("docfx STA")]
public class FallbackMappingTest : TestBase
{
    [Fact]
    public async Task FallbackMappingResolvesTheLinksBetweenTheFolders()
    {
        var (site, log) = await BuildSite(fallback: true);

        // The translated page links to the untranslated one, which links back to it
        Assert.DoesNotContain(log.Items, i => i.Code == WarningCodes.Build.InvalidFileLink);
        Assert.Contains("""<a href="guide/intro.html">Guide</a>""", File.ReadAllText(Path.Combine(site, "ja", "index.html")));
        Assert.Contains("""<a href="../index.html">Home</a>""", File.ReadAllText(Path.Combine(site, "ja", "guide", "intro.html")));
    }

    [Fact]
    public async Task FoldersThatOnlyShareADestinationKeepTheirInvalidLinks()
    {
        // Without the marker, the folders are not fallbacks of each other: nothing changes
        var (_, log) = await BuildSite(fallback: false);

        Assert.Contains(log.Items, i => i.Code == WarningCodes.Build.InvalidFileLink && i.Message.Contains("ja/guide/intro.md"));
        Assert.Contains(log.Items, i => i.Code == WarningCodes.Build.InvalidFileLink && i.Message.Contains("en/index.md"));
    }

    /// <summary>
    /// Builds a site whose ja group maps its own folder and the en folder, excluding the home
    /// page that it translates itself, with or without the marker on the mapping of the en folder.
    /// </summary>
    private async Task<(string Site, TestLoggerListener Log)> BuildSite(bool fallback)
    {
        var directory = GetRandomFolder();
        var marker = fallback ? ", \"fallback\": true" : string.Empty;
        var configPath = CreateFile("docfx.json",
            $$"""
            {
              "build": {
                "content": [
                  { "files": [ "**/*.md" ], "src": "ja", "dest": ".", "group": "ja" },
                  { "files": [ "**/*.md" ], "src": "en", "dest": ".", "exclude": [ "index.md" ], "group": "ja"{{marker}} }
                ],
                "template": [ "default" ],
                "dest": "_site",
                "groups": {
                  "ja": { "dest": "ja" }
                }
              }
            }
            """, directory);
        CreateFile("ja/index.md", "# Japanese home\n\n[Guide](guide/intro.md)", directory);
        CreateFile("en/index.md", "# English home", directory);
        CreateFile("en/guide/intro.md", "# Intro\n\nNot translated. Back to [Home](../index.md).", directory);

        var log = new TestLoggerListener();
        Logger.RegisterListener(log);
        try
        {
            await Docset.Build(configPath);
        }
        finally
        {
            Logger.UnregisterListener(log);
        }
        return (Path.Combine(directory, "_site"), log);
    }
}
