// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Docfx.Tests.Common;

using Microsoft.Playwright;

namespace Docfx.Tests;

/// <summary>
/// End-to-end tests for the version selector and the locale selector of the modern template.
/// Builds multi-version, multi-locale and combined sites, serves them over HTTP and drives a
/// headless Chromium through the selectors' navigation behavior.
/// </summary>
[Collection("docfx STA")]
public class VersionLocaleSelectorTest : TestBase
{
    static VersionLocaleSelectorTest()
    {
        PlaywrightHelper.EnsurePlaywrightNodeJsPath();
        Microsoft.Playwright.Program.Main(["install", "chromium", "--only-shell"]);
    }

    [Fact]
    public async Task VersionSelectorNavigatesAndFallsBackToHomePage()
    {
        var directory = GetRandomFolder();

        // Build a versioned site: the default group (stable) at the site root,
        // and one group per version in a subfolder
        var configPath = CreateFile("docfx.json", """
            {
              "build": {
                "content": [
                  { "files": [ "**/*.md" ], "src": "stable", "dest": "." },
                  { "files": [ "**/*.md" ], "src": "main", "dest": ".", "group": "main" },
                  { "files": [ "**/*.md" ], "src": "v1.0", "dest": ".", "group": "v1.0" }
                ],
                "template": [ "default", "modern", "tpl-v" ],
                "dest": "_site",
                "groups": {
                  "main": { "dest": "main" },
                  "v1.0": { "dest": "v1.0" }
                }
              }
            }
            """, directory);
        CreateFile("tpl-v/public/main.js",
            """
            export default {
              versions: [
                { label: 'main', url: '/site/main/', moniker: 'net-main' },
                { label: 'v2.0 (stable)', url: '/site/', moniker: 'net-stable' },
                { label: 'v1.0', url: '/site/v1.0/', moniker: 'net-v1.0' },
              ],
            }
            """, directory);
        CreateFile("tpl-n/public/main.js",
            """
            export default {
              versions: [
                { label: 'main', url: '/site-navbar/main/', moniker: 'net-main' },
                { label: 'v2.0 (stable)', url: '/site-navbar/', moniker: 'net-stable' },
                { label: 'v1.0', url: '/site-navbar/v1.0/', moniker: 'net-v1.0' },
              ],
            }
            """, directory);
        CreateFile("stable/index.md",
            """
            # Stable docs

            ::: moniker range="net-stable"
            ## Stable-only feature

            Stable-only content.
            ::: moniker-end

            ::: moniker range="net-main"
            ## Main-only feature

            Main-only content.
            ::: moniker-end
            """, directory);
        CreateFile("main/index.md",
            """
            # Main docs

            ::: moniker range="net-stable"
            ## Stable-only feature

            Stable-only content.
            ::: moniker-end

            ::: moniker range="net-main"
            ## Main-only feature

            Main-only content.
            ::: moniker-end
            """, directory);
        CreateFile("main/only-main.md", "# Only in main", directory);
        CreateFile("v1.0/index.md", "# v1.0 docs", directory);
        // A page of the stable version (declared moniker net-stable) whose sections
        // are all for other versions' monikers
        CreateFile("stable/other-versions.md",
            """
            # Features from other versions

            ::: moniker range="net-main"
            ## Main-only feature

            Main-only content.
            ::: moniker-end

            ::: moniker range="net-v1.0"
            ## v1.0-only feature

            v1.0-only content.
            ::: moniker-end
            """, directory);
        await Docset.Build(configPath);

        // Simulate a build orchestration publishing the manifest at the site root
        var site = Path.Combine(directory, "_site");
        File.WriteAllText(Path.Combine(site, "versions.json"),
            """
            [
              { "label": "main", "url": "/site/main/", "moniker": "net-main" },
              { "label": "v2.0 (stable)", "url": "/site/", "moniker": "net-stable" },
              { "label": "v1.0", "url": "/site/v1.0/", "moniker": "net-v1.0" }
            ]
            """);

        // Build a site with _disableNavbar: moniker filtering still applies
        // even though the version selector is not rendered
        var navbarConfigPath = CreateFile("docfx-navbar.json", """
            {
              "build": {
                "content": [
                  { "files": [ "**/*.md" ], "src": "stable", "dest": "." },
                  { "files": [ "**/*.md" ], "src": "main", "dest": ".", "group": "main" },
                  { "files": [ "**/*.md" ], "src": "v1.0", "dest": ".", "group": "v1.0" }
                ],
                "template": [ "default", "modern", "tpl-n" ],
                "dest": "_site-navbar",
                "globalMetadata": {
                  "_disableNavbar": true
                },
                "groups": {
                  "main": { "dest": "main" },
                  "v1.0": { "dest": "v1.0" }
                }
              }
            }
            """, directory);
        await Docset.Build(navbarConfigPath);
        var navbarSite = Path.Combine(directory, "_site-navbar");

        // Build a site without the versions option: no selector is rendered and
        // pages don't request the versions.json manifest
        var plainConfigPath = CreateFile("docfx-plain.json", """
            {
              "build": {
                "content": [
                  { "files": [ "**/*.md" ], "src": "stable", "dest": "." },
                  { "files": [ "**/*.md" ], "src": "main", "dest": ".", "group": "main" },
                  { "files": [ "**/*.md" ], "src": "v1.0", "dest": ".", "group": "v1.0" }
                ],
                "template": [ "default", "modern" ],
                "dest": "_site-plain",
                "groups": {
                  "main": { "dest": "main" },
                  "v1.0": { "dest": "v1.0" }
                }
              }
            }
            """, directory);
        await Docset.Build(plainConfigPath);
        var plainSite = Path.Combine(directory, "_site-plain");
        File.WriteAllText(Path.Combine(plainSite, "versions.json"), "[]");

        await BrowserTestServer.RunInBrowserAsync(
            [
                ("/site/", site),
                ("/site-navbar/", navbarSite),
                ("/site-plain/", plainSite),
            ],
            async (page, baseUrl) =>
            {
                var requestedUrls = new List<string>();
                page.Request += (_, request) => requestedUrls.Add(request.Url);

                await page.GotoAsync($"{baseUrl}/site/main/index.html");
                await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
                // The selectors render asynchronously: wait for the icon instead of
                // asserting its presence right after the page is ready
                await page.Locator("nav.navbar .bi-tag").WaitForAsync();

                // The version of the current page is marked as active
                await OpenDropdown(page, "tag");
                Assert.Equal("main", (await page.Locator(".dropdown-menu.show .dropdown-item.active").First.TextContentAsync()).Trim());

                // Moniker sections that don't apply to the current version are hidden
                Assert.True(await page.Locator("div[data-moniker~='net-main']").First.IsVisibleAsync());
                Assert.False(await page.Locator("div[data-moniker~='net-stable']").First.IsVisibleAsync());

                // The outline reflects the content that is visible
                var affix = await page.Locator("#affix").InnerTextAsync();
                Assert.Contains("Main-only feature", affix);
                Assert.DoesNotContain("Stable-only feature", affix);

                // Selecting a version opens the same page in that version
                await page.Locator(".dropdown-menu.show .dropdown-item").Filter(new() { HasTextString = "v2.0 (stable)" }).ClickAsync();
                await page.WaitForURLAsync("**/site/index.html");
                await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
                await OpenDropdown(page, "tag");
                Assert.Equal("v2.0 (stable)", (await page.Locator(".dropdown-menu.show .dropdown-item.active").First.TextContentAsync()).Trim());

                // Switching the version also switches the visible moniker sections and the outline
                Assert.False(await page.Locator("div[data-moniker~='net-main']").First.IsVisibleAsync());
                Assert.True(await page.Locator("div[data-moniker~='net-stable']").First.IsVisibleAsync());
                affix = await page.Locator("#affix").InnerTextAsync();
                Assert.Contains("Stable-only feature", affix);
                Assert.DoesNotContain("Main-only feature", affix);

                await page.Locator(".dropdown-menu.show .dropdown-item").Filter(new() { HasTextString = "main" }).ClickAsync();
                await page.WaitForURLAsync("**/site/main/index.html");

                // The page only-main.html does not exist in v1.0, fall back to the nearest
                // page of v1.0: the index page of the site root folder
                await page.GotoAsync($"{baseUrl}/site/main/only-main.html");
                await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
                await OpenDropdown(page, "tag");
                await page.Locator(".dropdown-menu.show .dropdown-item").Filter(new() { HasTextString = "v1.0" }).ClickAsync();
                await page.WaitForURLAsync("**/site/v1.0/index.html");

                // The query string and the fragment of the current page are preserved exactly once
                await page.GotoAsync($"{baseUrl}/site/main/only-main.html?q=1#intro");
                await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
                await OpenDropdown(page, "tag");
                await page.Locator(".dropdown-menu.show .dropdown-item").Filter(new() { HasTextString = "v1.0" }).ClickAsync();
                // Poll the live page URL: independent of navigation events, and asserts
                // the query string and the fragment appear exactly once
                await page.WaitForFunctionAsync($"window.location.href === '{baseUrl}/site/v1.0/index.html?q=1#intro'");

                // The declared moniker of the version applies even when it covers no moniker
                // of the page, so sections of other versions stay hidden
                await page.GotoAsync($"{baseUrl}/site/other-versions.html");
                await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
                Assert.False(await page.Locator("div[data-moniker~='net-main']").First.IsVisibleAsync());
                Assert.False(await page.Locator("div[data-moniker~='net-v1.0']").First.IsVisibleAsync());

                // Picking a moniker of the page reveals its sections and the outline
                await OpenDropdown(page, "layers");
                await page.Locator(".moniker-menu.show .dropdown-item").Filter(new() { HasTextString = "net-main" }).ClickAsync();
                Assert.True(await page.Locator("div[data-moniker~='net-main']").First.IsVisibleAsync());
                Assert.False(await page.Locator("div[data-moniker~='net-v1.0']").First.IsVisibleAsync());
                affix = await page.Locator("#affix").InnerTextAsync();
                Assert.Contains("Main-only feature", affix);
                Assert.DoesNotContain("v1.0-only feature", affix);

                // Moniker filtering works even when the navbar is disabled
                await page.GotoAsync($"{baseUrl}/site-navbar/main/index.html");
                await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
                Assert.Equal(0, await page.Locator("nav.navbar .bi-tag").CountAsync());
                Assert.True(await page.EvaluateAsync<bool>("document.getElementById('navbar') === null"));
                Assert.True(await page.Locator("div[data-moniker~='net-main']").First.IsVisibleAsync());
                Assert.False(await page.Locator("div[data-moniker~='net-stable']").First.IsVisibleAsync());

                // Without the versions option, no selector is rendered and
                // pages don't request the versions.json manifest
                await page.GotoAsync($"{baseUrl}/site-plain/main/index.html");
                await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
                Assert.Equal(0, await page.Locator("nav.navbar .bi-tag").CountAsync());
                Assert.DoesNotContain(requestedUrls, url => url.Contains("versions.json"));

                // The page lists the build writes are requested
                Assert.Contains(requestedUrls, url => url.EndsWith("/v1.0/pages.json"));
            });
    }

    [Fact]
    public async Task LocaleSelectorOpensMissingTranslationsInTheDefaultLocale()
    {
        var directory = GetRandomFolder();

        // Build a multi-locale site: one group per locale in a subfolder, with the
        // English group marked as the default
        var configPath = CreateFile("docfx.json", """
            {
              "build": {
                "content": [
                  { "files": [ "**/*.md" ], "src": "en", "dest": ".", "group": "en" },
                  { "files": [ "**/*.md" ], "src": "ja", "dest": ".", "group": "ja" }
                ],
                "template": [ "default", "modern", "tpl-l" ],
                "dest": "_site",
                "groups": {
                  "en": { "dest": "en", "default": true },
                  "ja": { "dest": "ja" }
                }
              }
            }
            """, directory);
        CreateFile("tpl-l/public/main.js", "export default { locales: '/site-locale/locales.json' }", directory);
        CreateFile("en/index.md", "# English docs", directory);
        CreateFile("en/only-en.md", "# Only in English", directory);
        CreateFile("ja/index.md", "# Japanese docs", directory);
        await Docset.Build(configPath);

        var site = Path.Combine(directory, "_site");
        File.WriteAllText(Path.Combine(site, "locales.json"),
            """
            [
              { "label": "English", "url": "/site-locale/en/", "default": true },
              { "label": "日本語", "url": "/site-locale/ja/" }
            ]
            """);

        await BrowserTestServer.RunInBrowserAsync(
            [
                ("/site-locale/", site),
            ],
            async (page, baseUrl) =>
            {
                await page.GotoAsync($"{baseUrl}/site-locale/en/index.html");
                await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
                // The selectors render asynchronously: wait for the icon
                await page.Locator("nav.navbar .bi-translate").WaitForAsync();

                // The locale of the current page is marked as active
                await OpenDropdown(page, "translate");
                Assert.Equal("English", (await page.Locator(".dropdown-menu.show .dropdown-item.active").First.TextContentAsync()).Trim());

                // Selecting a locale opens the same page in that locale
                await page.Locator(".dropdown-menu.show .dropdown-item").Filter(new() { HasTextString = "日本語" }).ClickAsync();
                await page.WaitForURLAsync("**/site-locale/ja/index.html");
                await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
                await OpenDropdown(page, "translate");
                Assert.Equal("日本語", (await page.Locator(".dropdown-menu.show .dropdown-item.active").First.TextContentAsync()).Trim());

                // The page only-en.html is not translated: the same page of the default
                // locale is opened instead, the reader stays on the untranslated page
                await page.GotoAsync($"{baseUrl}/site-locale/en/only-en.html");
                await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
                await OpenDropdown(page, "translate");
                await page.Locator(".dropdown-menu.show .dropdown-item").Filter(new() { HasTextString = "日本語" }).ClickAsync();
                await page.WaitForFunctionAsync($"window.location.href === '{baseUrl}/site-locale/en/only-en.html'");
            });
    }

    [Fact]
    public async Task SelectorsNavigateInCombinedVersionAndLocaleSite()
    {
        var directory = GetRandomFolder();

        // Build a site with one documentation set per version and locale,
        // e.g. /main/en/, /main/ja/, /v2.0/en/ and /v2.0/ja/
        var configPath = CreateFile("docfx.json", """
            {
              "build": {
                "content": [
                  { "files": [ "**/*.md" ], "src": "main/en", "dest": ".", "group": "main-en" },
                  { "files": [ "**/*.md" ], "src": "main/ja", "dest": ".", "group": "main-ja" },
                  { "files": [ "**/*.md" ], "src": "v2.0/en", "dest": ".", "group": "v2.0-en" },
                  { "files": [ "**/*.md" ], "src": "v2.0/ja", "dest": ".", "group": "v2.0-ja" }
                ],
                "template": [ "default", "modern", "tpl-c" ],
                "dest": "_site",
                "groups": {
                  "main-en": { "dest": "main/en" },
                  "main-ja": { "dest": "main/ja" },
                  "v2.0-en": { "dest": "v2.0/en" },
                  "v2.0-ja": { "dest": "v2.0/ja" }
                }
              }
            }
            """, directory);
        CreateFile("tpl-c/public/main.js",
            """
            export default {
              versions: '/site/versions.json',
              locales: '/site/locales.json',
            }
            """, directory);
        CreateFile("main/en/index.md", "# Main docs (en)", directory);
        CreateFile("main/ja/index.md", "# Main docs (ja)", directory);
        CreateFile("v2.0/en/index.md", "# v2.0 docs (en)", directory);
        CreateFile("v2.0/ja/index.md", "# v2.0 docs (ja)", directory);
        CreateFile("v2.0/en/only-v2.md", "# Only in v2.0 (en)", directory);
        await Docset.Build(configPath);

        var site = Path.Combine(directory, "_site");
        File.WriteAllText(Path.Combine(site, "versions.json"),
            """
            [
              { "label": "main", "url": "/site/main/" },
              { "label": "v2.0 (stable)", "url": "/site/v2.0/" }
            ]
            """);

        // One entry per version and locale combination, with one label per locale. The
        // English entries are marked as the default locale
        File.WriteAllText(Path.Combine(site, "locales.json"),
            """
            [
              { "label": "English", "url": "/site/main/en/", "default": true },
              { "label": "English", "url": "/site/v2.0/en/" },
              { "label": "日本語", "url": "/site/main/ja/" },
              { "label": "日本語", "url": "/site/v2.0/ja/" }
            ]
            """);

        await BrowserTestServer.RunInBrowserAsync(
            [
                ("/site/", site),
            ],
            async (page, baseUrl) =>
            {
                await page.GotoAsync($"{baseUrl}/site/v2.0/en/index.html");
                await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");

                // Entries with the same label are displayed once. The selectors render
                // asynchronously: wait for the icons instead of asserting their presence
                await page.Locator("nav.navbar .bi-tag").WaitForAsync();
                await page.Locator("nav.navbar .bi-translate").WaitForAsync();
                await OpenDropdown(page, "tag");
                Assert.Equal(2, await page.Locator(".dropdown-menu.show .dropdown-item").CountAsync());
                await page.Locator("nav.navbar .bi-tag").ClickAsync();
                await OpenDropdown(page, "translate");
                Assert.Equal(2, await page.Locator(".dropdown-menu.show .dropdown-item").CountAsync());

                // Switching the locale keeps the version segment of the URL
                await page.Locator(".dropdown-menu.show .dropdown-item").Filter(new() { HasTextString = "日本語" }).ClickAsync();
                await page.WaitForURLAsync("**/site/v2.0/ja/index.html");
                await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
                await OpenDropdown(page, "translate");
                Assert.Equal("日本語", (await page.Locator(".dropdown-menu.show .dropdown-item.active").First.TextContentAsync()).Trim());

                // Switching the version keeps the locale segment of the URL
                await OpenDropdown(page, "tag");
                await page.Locator(".dropdown-menu.show .dropdown-item").Filter(new() { HasTextString = "main" }).ClickAsync();
                await page.WaitForURLAsync("**/site/main/ja/index.html");
                await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
                await OpenDropdown(page, "tag");
                Assert.Equal("main", (await page.Locator(".dropdown-menu.show .dropdown-item.active").First.TextContentAsync()).Trim());
                await OpenDropdown(page, "translate");
                Assert.Equal("日本語", (await page.Locator(".dropdown-menu.show .dropdown-item.active").First.TextContentAsync()).Trim());

                // The page only-v2.html does not exist in main, the walk-up fallback
                // preserves the locale segment of the URL
                await page.GotoAsync($"{baseUrl}/site/v2.0/en/only-v2.html");
                await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
                await OpenDropdown(page, "tag");
                await page.Locator(".dropdown-menu.show .dropdown-item").Filter(new() { HasTextString = "main" }).ClickAsync();
                await page.WaitForURLAsync("**/site/main/en/index.html");
                await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
                await OpenDropdown(page, "translate");
                Assert.Equal("English", (await page.Locator(".dropdown-menu.show .dropdown-item.active").First.TextContentAsync()).Trim());

                // The page only-v2.html has no translation in the Japanese locale of v2.0:
                // the same page of the default locale, English of v2.0, is opened
                await page.GotoAsync($"{baseUrl}/site/v2.0/en/only-v2.html");
                await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
                await OpenDropdown(page, "translate");
                await page.Locator(".dropdown-menu.show .dropdown-item").Filter(new() { HasTextString = "日本語" }).ClickAsync();
                await page.WaitForFunctionAsync($"window.location.href === '{baseUrl}/site/v2.0/en/only-v2.html'");
            });
    }

    [Fact]
    public async Task LocaleSelectorCombinesLocalesBuiltSeparately()
    {
        var directory = GetRandomFolder();

        // Build one docset per locale into the same site folder, like a build
        // orchestration that builds each locale on its own
        var enConfigPath = CreateFile("docfx-en.json", """
            {
              "build": {
                "content": [{ "files": [ "**/*.md" ], "src": "en", "dest": ".", "group": "en" }],
                "template": [ "default", "modern", "tpl-s" ],
                "dest": "_site",
                "groups": {
                  "en": { "dest": "en", "default": true }
                }
              }
            }
            """, directory);
        var jaConfigPath = CreateFile("docfx-ja.json", """
            {
              "build": {
                "content": [{ "files": [ "**/*.md" ], "src": "ja", "dest": ".", "group": "ja" }],
                "template": [ "default", "modern", "tpl-s" ],
                "dest": "_site",
                "groups": {
                  "ja": { "dest": "ja" }
                }
              }
            }
            """, directory);
        CreateFile("tpl-s/public/main.js", "export default { locales: '/site-split/locales.json' }", directory);
        CreateFile("ja/index.md", "# Japanese docs", directory);
        CreateFile("en/index.md", "# English docs", directory);
        CreateFile("en/only-en.md", "# Only in English", directory);
        await Docset.Build(jaConfigPath);
        await Docset.Build(enConfigPath);

        // Each build writes the page list of its own locale next to its pages
        var site = Path.Combine(directory, "_site");
        Assert.True(File.Exists(Path.Combine(site, "en", "pages.json")));
        Assert.True(File.Exists(Path.Combine(site, "ja", "pages.json")));
        Assert.Equal(["index.html", "only-en.html"], Newtonsoft.Json.Linq.JArray.Parse(
            Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(Path.Combine(site, "en", "pages.json")))["pages"].ToString()).Select(t => (string)t));

        File.WriteAllText(Path.Combine(site, "locales.json"),
            """
            [
              { "label": "English", "url": "/site-split/en/", "default": true },
              { "label": "日本語", "url": "/site-split/ja/" }
            ]
            """);

        await BrowserTestServer.RunInBrowserAsync(
            [
                ("/site-split/", site),
            ],
            async (page, baseUrl) =>
            {
                // Selecting the locale of the other build opens the same page when it is
                // translated, and the untranslated page falls back to the default locale
                await page.GotoAsync($"{baseUrl}/site-split/en/index.html");
                await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
                await page.Locator("nav.navbar .bi-translate").WaitForAsync();

                await OpenDropdown(page, "translate");
                await page.Locator(".dropdown-menu.show .dropdown-item").Filter(new() { HasTextString = "日本語" }).ClickAsync();
                await page.WaitForURLAsync("**/site-split/ja/index.html");

                await page.GotoAsync($"{baseUrl}/site-split/en/only-en.html");
                await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
                await OpenDropdown(page, "translate");
                await page.Locator(".dropdown-menu.show .dropdown-item").Filter(new() { HasTextString = "日本語" }).ClickAsync();
                await page.WaitForFunctionAsync($"window.location.href === '{baseUrl}/site-split/en/only-en.html'");
            });
    }

    [Fact]
    public async Task LocaleSelectorOpensThePagesOfALocaleBuiltIntoASharedVersionFolder()
    {
        var directory = GetRandomFolder();

        // Build one docset per locale into the same site folder, the locales below the
        // folder of their version
        var enConfigPath = CreateFile("docfx-en.json", """
            {
              "build": {
                "content": [{ "files": [ "**/*.md" ], "src": "en", "dest": ".", "group": "en" }],
                "template": [ "default", "modern", "tpl-s" ],
                "dest": "_site",
                "groups": {
                  "en": { "dest": "v1/en", "default": true }
                }
              }
            }
            """, directory);
        var jaConfigPath = CreateFile("docfx-ja.json", """
            {
              "build": {
                "content": [{ "files": [ "**/*.md" ], "src": "ja", "dest": ".", "group": "ja" }],
                "template": [ "default", "modern", "tpl-s" ],
                "dest": "_site",
                "groups": {
                  "ja": { "dest": "v1/ja" }
                }
              }
            }
            """, directory);
        CreateFile("tpl-s/public/main.js", "export default { locales: '/site-shared/locales.json' }", directory);

        // A page whose name the browser URL percent-encodes, and a page served as a folder
        foreach (var locale in new[] { "en", "ja" })
        {
            CreateFile($"{locale}/index.md", $"# {locale} home", directory);
            CreateFile($"{locale}/hello world.md", $"# {locale} page with a space", directory);
            CreateFile($"{locale}/guide/index.md", $"# {locale} guide", directory);
        }
        await Docset.Build(jaConfigPath);
        await Docset.Build(enConfigPath);

        // The page list of the version folder holds the pages of both builds
        var site = Path.Combine(directory, "_site");
        Assert.Equal(
            ["en/guide/index.html", "en/hello world.html", "en/index.html", "ja/guide/index.html", "ja/hello world.html", "ja/index.html"],
            Newtonsoft.Json.Linq.JArray.Parse(
                Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(Path.Combine(site, "v1", "pages.json")))["pages"].ToString()).Select(t => (string)t));

        File.WriteAllText(Path.Combine(site, "locales.json"),
            """
            [
              { "label": "English", "url": "/site-shared/v1/en/", "default": true },
              { "label": "日本語", "url": "/site-shared/v1/ja/" }
            ]
            """);

        await BrowserTestServer.RunInBrowserAsync(
            [
                ("/site-shared/", site),
            ],
            async (page, baseUrl) =>
            {
                // The page whose name has a space is found in the page list of the other
                // locale, although the browser URL encodes the space: the same page opens
                await page.GotoAsync($"{baseUrl}/site-shared/v1/en/hello%20world.html");
                await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
                await page.Locator("nav.navbar .bi-translate").WaitForAsync();

                await OpenDropdown(page, "translate");
                await page.Locator(".dropdown-menu.show .dropdown-item").Filter(new() { HasTextString = "日本語" }).ClickAsync();
                await page.WaitForURLAsync("**/site-shared/v1/ja/hello%20world.html");

                // The page served as a folder is found as the index page of the folder
                await page.GotoAsync($"{baseUrl}/site-shared/v1/ja/guide/");
                await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
                await OpenDropdown(page, "translate");
                await page.Locator(".dropdown-menu.show .dropdown-item").Filter(new() { HasTextString = "English" }).ClickAsync();
                await page.WaitForFunctionAsync($"window.location.href === '{baseUrl}/site-shared/v1/en/guide/'");
            });
    }

    [Fact]
    public async Task MonikerRangesAreEvaluatedAgainstTheMonikerDefinition()
    {
        var directory = GetRandomFolder();

        var configPath = CreateFile("docfx.json", """
            {
              "build": {
                "content": [{ "files": [ "**/*.md" ] }],
                "template": [ "default", "modern" ],
                "dest": "_site",
                "monikerDefinition": {
                  "monikers": [
                    { "moniker_name": "net-7.0", "product_name": ".NET", "order": 70 },
                    { "moniker_name": "net-8.0", "product_name": ".NET", "order": 80 },
                    { "moniker_name": "net-9.0", "product_name": ".NET", "order": 90 }
                  ]
                }
              }
            }
            """, directory);
        CreateFile("index.md", """
            # Features

            ::: moniker range=">= net-8.0"
            ## Available from net-8.0

            Content for net-8.0 and later.
            ::: moniker-end

            ::: moniker range="< net-7.0"
            ## Dropped feature

            Content of a zone that resolves to no moniker.
            ::: moniker-end
            """, directory);
        await Docset.Build(configPath);

        var site = Path.Combine(directory, "_site");
        var html = File.ReadAllText(Path.Combine(site, "index.html"));

        // The range is evaluated to the monikers it covers, in the order of the definition
        Assert.Contains("data-moniker=\"net-8.0 net-9.0\"", html);

        // The zone that resolves to no moniker is dropped, its content with it
        Assert.DoesNotContain("Dropped feature", html);

        await BrowserTestServer.RunInBrowserAsync([("/", site)], async (page, baseUrl) =>
        {
            await page.GotoAsync($"{baseUrl}/index.html");
            await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");

            // The moniker selector lists the evaluated monikers of the page
            await page.Locator("nav.navbar .bi-layers").WaitForAsync();
            await OpenDropdown(page, "layers");
            Assert.Equal(2, await page.Locator(".moniker-menu.show .dropdown-item").CountAsync());
        });
    }

    [Fact]
    public async Task MonikerRangesAreEvaluatedAgainstAMonikerDefinitionFile()
    {
        var directory = GetRandomFolder();

        var configPath = CreateFile("docfx.json", """
            {
              "build": {
                "content": [{ "files": [ "**/*.md" ] }],
                "template": [ "default", "modern" ],
                "dest": "_site",
                "monikerDefinition": "monikers.json"
              }
            }
            """, directory);
        CreateFile("monikers.json", """
            [
              { "moniker_name": "net-7.0", "product_name": ".NET", "order": 70 },
              { "moniker_name": "net-8.0", "product_name": ".NET", "order": 80 }
            ]
            """, directory);
        CreateFile("index.md", """
            # Features

            ::: moniker range="net-7.0 || net-8.0"
            Content for both monikers.
            ::: moniker-end

            ::: moniker range="net-9.0"
            Content for an undefined moniker.
            ::: moniker-end
            """, directory);
        await Docset.Build(configPath);

        var site = Path.Combine(directory, "_site");
        var html = File.ReadAllText(Path.Combine(site, "index.html"));

        // A moniker definition file holds the moniker list directly
        Assert.Contains("data-moniker=\"net-7.0 net-8.0\"", html);

        // A range that refers to an undefined moniker resolves to no moniker:
        // the zone is dropped and its content with it
        Assert.DoesNotContain("Content for an undefined moniker", html);
    }

    [Fact]
    public async Task MonikerSelectorPersistsSelectionAndFiltersContent()
    {
        var directory = GetRandomFolder();

        // Build a site with moniker sections on two pages, without the versions option:
        // the moniker selector is driven by the monikers found on the pages
        var configPath = CreateFile("docfx.json", """
            {
              "build": {
                "content": [{ "files": [ "**/*.md" ] }],
                "template": [ "default", "modern" ],
                "dest": "_site"
              }
            }
            """, directory);
        var monikerSections =
            """
            ::: moniker range="net-8.0"
            ## net-8.0 only feature

            Content for net-8.0.
            ::: moniker-end

            ::: moniker range="net-9.0"
            ## net-9.0 only feature

            Content for net-9.0.
            ::: moniker-end
            """;
        CreateFile("index.md", "# Home\n\n" + monikerSections, directory);
        CreateFile("other.md", "# Other\n\n" + monikerSections, directory);
        CreateFile("plain.md", "# A page without moniker sections", directory);
        await Docset.Build(configPath);
        var site = Path.Combine(directory, "_site");

        await BrowserTestServer.RunInBrowserAsync([("/", site)], async (page, baseUrl) =>
        {
            await page.GotoAsync($"{baseUrl}/index.html");
            await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");

            // The moniker selector lists the monikers found on the page. It renders
            // asynchronously: wait for the icon
            await page.Locator("nav.navbar .bi-layers").WaitForAsync();
            await OpenDropdown(page, "layers");
            Assert.Equal(2, await page.Locator(".moniker-menu.show .dropdown-item").CountAsync());

            // Without a selected moniker, all sections are visible
            Assert.True(await page.Locator("div[data-moniker~='net-8.0']").First.IsVisibleAsync());
            Assert.True(await page.Locator("div[data-moniker~='net-9.0']").First.IsVisibleAsync());

            // Selecting a moniker hides the moniker sections that don't apply to it,
            // and the outline reflects the content that is visible
            await page.Locator(".moniker-menu.show .dropdown-item").Filter(new() { HasTextString = "net-9.0" }).ClickAsync();
            Assert.False(await page.Locator("div[data-moniker~='net-8.0']").First.IsVisibleAsync());
            Assert.True(await page.Locator("div[data-moniker~='net-9.0']").First.IsVisibleAsync());
            var affix = await page.Locator("#affix").InnerTextAsync();
            Assert.Contains("net-9.0 only feature", affix);
            Assert.DoesNotContain("net-8.0 only feature", affix);

            // Switching back to the initial moniker restores the content, the outline
            // and the active item of the menu
            await OpenDropdown(page, "layers");
            await page.Locator(".moniker-menu.show .dropdown-item").Filter(new() { HasTextString = "net-8.0" }).ClickAsync();
            Assert.True(await page.Locator("div[data-moniker~='net-8.0']").First.IsVisibleAsync());
            Assert.False(await page.Locator("div[data-moniker~='net-9.0']").First.IsVisibleAsync());
            affix = await page.Locator("#affix").InnerTextAsync();
            Assert.Contains("net-8.0 only feature", affix);
            Assert.DoesNotContain("net-9.0 only feature", affix);
            await OpenDropdown(page, "layers");
            Assert.Equal("net-8.0", (await page.Locator(".moniker-menu.show .dropdown-item.active").First.TextContentAsync()).Trim());

            // The selection is persisted and applied when browsing to other pages
            await page.GotoAsync($"{baseUrl}/other.html");
            await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
            Assert.True(await page.Locator("div[data-moniker~='net-8.0']").First.IsVisibleAsync());
            Assert.False(await page.Locator("div[data-moniker~='net-9.0']").First.IsVisibleAsync());
            await OpenDropdown(page, "layers");
            Assert.Equal("net-8.0", (await page.Locator(".moniker-menu.show .dropdown-item.active").First.TextContentAsync()).Trim());

            // Pages without moniker sections keep all their content and no selector
            await page.GotoAsync($"{baseUrl}/plain.html");
            await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
            Assert.Equal(0, await page.Locator("nav.navbar .bi-layers").CountAsync());
            Assert.Equal(0, await page.Locator("article div[data-moniker]").CountAsync());
        });
    }

    [Fact]
    public async Task VersionSelectorPreservesTargetOriginWhenFallingBack()
    {
        var directory = GetRandomFolder();

        // Build a versioned site whose versions are hosted on different origins:
        // the current version on http://127.0.0.1:<port>, the target version on
        // http://localhost:<port> (a different origin for the browser)
        var configPath = CreateFile("docfx.json", """
            {
              "build": {
                "content": [
                  { "files": [ "**/*.md" ], "src": "stable", "dest": "." },
                  { "files": [ "**/*.md" ], "src": "main", "dest": ".", "group": "main" },
                  { "files": [ "**/*.md" ], "src": "v1.0", "dest": ".", "group": "v1.0" }
                ],
                "template": [ "default", "modern", "tpl-x" ],
                "dest": "_site",
                "groups": {
                  "main": { "dest": "main" },
                  "v1.0": { "dest": "v1.0" }
                }
              }
            }
            """, directory);
        CreateFile("tpl-x/public/main.js", "export default { versions: '/site/versions.json' }", directory);
        CreateFile("stable/index.md", "# Stable docs", directory);
        CreateFile("main/index.md", "# Main docs", directory);
        CreateFile("v1.0/index.md", "# v1.0 docs", directory);
        CreateFile("v1.0/only-v1.md", "# Only in v1.0", directory);
        await Docset.Build(configPath);
        var site = Path.Combine(directory, "_site");

        using var currentOrigin = BrowserTestServer.CreateServer([("/site/", site)], "127.0.0.1", out var currentUrl);
        using var targetOrigin = BrowserTestServer.CreateServer([("/site/", site)], "localhost", out var targetUrl);

        // The main version is hosted on the other origin
        File.WriteAllText(Path.Combine(site, "versions.json"),
            $$"""
            [
              { "label": "main", "url": "{{targetUrl}}/site/main/" },
              { "label": "v1.0", "url": "/site/v1.0/" }
            ]
            """);

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var page = await browser.NewPageAsync();

        // The page only-v1.html does not exist in main: the page list of the target
        // origin resolves the fallback to its index page
        await page.GotoAsync($"{currentUrl}/site/v1.0/only-v1.html");
        await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
        await OpenDropdown(page, "tag");
        await page.Locator(".dropdown-menu.show .dropdown-item").Filter(new() { HasTextString = "main" }).ClickAsync();
        // Poll the live page URL instead of waiting for a navigation event
        await page.WaitForFunctionAsync($"window.location.href === '{targetUrl}/site/main/index.html'");
        await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
    }

    [Fact]
    public async Task VersionSelectorKeepsSamePageWhenProbingIsUnavailable()
    {
        var directory = GetRandomFolder();

        // A version hosted on another origin that doesn't allow cross-origin probes
        // (no CORS): the selector can't determine whether the same page exists there,
        // so it navigates to it like a plain link instead of falling back to the home page
        var configPath = CreateFile("docfx.json", """
            {
              "build": {
                "content": [
                  { "files": [ "**/*.md" ], "src": "stable", "dest": "." },
                  { "files": [ "**/*.md" ], "src": "main", "dest": ".", "group": "main" },
                  { "files": [ "**/*.md" ], "src": "v1.0", "dest": ".", "group": "v1.0" }
                ],
                "template": [ "default", "modern", "tpl-np" ],
                "dest": "_site",
                "groups": {
                  "main": { "dest": "main" },
                  "v1.0": { "dest": "v1.0" }
                }
              }
            }
            """, directory);
        CreateFile("tpl-np/public/main.js", "export default { versions: '/site/versions.json' }", directory);
        CreateFile("stable/index.md", "# Stable docs", directory);
        CreateFile("main/index.md", "# Main docs", directory);
        CreateFile("v1.0/index.md", "# v1.0 docs", directory);
        await Docset.Build(configPath);
        var site = Path.Combine(directory, "_site");

        using var currentOrigin = BrowserTestServer.CreateServer([("/site/", site)], "127.0.0.1", out var currentUrl);
        using var targetOrigin = BrowserTestServer.CreateServer([("/site/", site)], "localhost", out var targetUrl, cors: false);

        File.WriteAllText(Path.Combine(site, "versions.json"),
            $$"""
            [
              { "label": "main", "url": "{{targetUrl}}/site/main/" },
              { "label": "v1.0", "url": "/site/v1.0/" }
            ]
            """);

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var page = await browser.NewPageAsync();

        // index.html exists in both versions: without a usable probe the same page is
        // opened on the target origin, like a plain link to it
        await page.GotoAsync($"{currentUrl}/site/v1.0/index.html");
        await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
        await OpenDropdown(page, "tag");
        await page.Locator(".dropdown-menu.show .dropdown-item").Filter(new() { HasTextString = "main" }).ClickAsync();
        await page.WaitForFunctionAsync($"window.location.href === '{targetUrl}/site/main/index.html'");
        await page.WaitForFunctionAsync("window.docfx && window.docfx.ready === true");
    }

    private static async Task OpenDropdown(IPage page, string icon)
    {
        await page.Locator($"nav.navbar .bi-{icon}").ClickAsync();
        await page.Locator(".dropdown-menu.show").WaitForAsync();
    }
}
