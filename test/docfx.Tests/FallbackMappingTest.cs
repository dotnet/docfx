// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Docfx.Common;
using Docfx.Tests.Common;

namespace Docfx.Tests;

/// <summary>
/// End-to-end tests for the fallback folder: a locale or version that maps the folder of
/// the default locale into its own output, declared with <c>"fallback": true</c> on the
/// content mapping. The build resolves links between the folders (#11242) and reports the
/// pages that are served untranslated.
/// </summary>
[Collection("docfx STA")]
public class FallbackMappingTest : TestBase
{
    [Fact]
    public async Task FallbackMappingIsReportedAsServedUntranslated()
    {
        var directory = GetRandomFolder();

        // The ja group maps its own folder and the en folder, excluding the file that the
        // ja folder provides itself: en/only-en.md is served untranslated at the ja URL
        var configPath = CreateFile("docfx.json", """
            {
              "build": {
                "content": [
                  { "files": [ "**/*.md" ], "src": "ja", "dest": ".", "group": "ja" },
                  { "files": [ "**/*.md" ], "src": "en", "dest": ".", "exclude": [ "index.md" ], "group": "ja", "fallback": true }
                ],
                "template": [ "default" ],
                "dest": "_site",
                "groups": {
                  "ja": { "dest": "ja" }
                }
              }
            }
            """, directory);
        CreateFile("en/index.md", "# English home", directory);
        CreateFile("en/only-en.md", "# Only in English", directory);
        CreateFile("ja/index.md", "# Japanese home", directory);

        var listener = new TestLoggerListener(i => i.Code == SuggestionCodes.Versioning.UntranslatedPages || i.Code == SuggestionCodes.Versioning.MissingPages);
        Logger.RegisterListener(listener);
        try
        {
            await Docset.Build(configPath);
        }
        finally
        {
            Logger.UnregisterListener(listener);
        }

        // The untranslated page is suggested, the translated one is not
        var suggestion = Assert.Single(listener.Items, i => i.Code == SuggestionCodes.Versioning.UntranslatedPages);
        Assert.Contains("only-en.html", suggestion.Message);
        Assert.Contains("group 'ja'", suggestion.Message);
        Assert.DoesNotContain(listener.Items, i => i.Code == SuggestionCodes.Versioning.MissingPages && i.Message.Contains("only-en.html"));

        // The page list of the group holds the translated and the untranslated pages
        var site = Path.Combine(directory, "_site");
        Assert.True(File.Exists(Path.Combine(site, "ja", "index.html")));
        Assert.True(File.Exists(Path.Combine(site, "ja", "only-en.html")));
        var pages = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(Path.Combine(site, "ja", "pages.json")))["pages"].Select(t => (string)t);
        Assert.Equal(["index.html", "only-en.html"], pages.OrderBy(p => p));
    }
}
