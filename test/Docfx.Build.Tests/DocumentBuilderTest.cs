// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using System.Net;
using System.Reflection;
using System.Xml.Linq;
using Docfx.Build.ManagedReference;
using Docfx.Common;
using Docfx.DataContracts.Common;
using Docfx.MarkdigEngine.Extensions;
using Docfx.Plugins;
using Docfx.Tests.Common;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Docfx.Build.Engine.Tests;

[Collection("docfx STA")]
public class DocumentBuilderTest : TestBase
{
    private const string RawModelFileExtension = ".raw.json";

    private readonly string _inputFolder;
    private readonly string _outputFolder;
    private readonly string _templateFolder;
    private TestLoggerListener Listener { get; set; }

    public DocumentBuilderTest()
    {
        _inputFolder = GetRandomFolder();
        _outputFolder = GetRandomFolder();
        _templateFolder = GetRandomFolder();
        EnvironmentContext.SetBaseDirectory(Directory.GetCurrentDirectory());
        EnvironmentContext.SetOutputDirectory(_outputFolder);
    }

    public override void Dispose()
    {
        EnvironmentContext.Clean();
        base.Dispose();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void TestBuildRecordsDocfxVersionInManifest(int documentCount)
    {
        CreateFile("conceptual.html.primary.tmpl", "{{{conceptual}}}", _templateFolder);

        var parameters = new List<DocumentBuildParameters>();
        for (var i = 0; i < Math.Max(1, documentCount); i++)
        {
            FileCollection files = new(Directory.GetCurrentDirectory());
            if (documentCount > 0)
            {
                var file = CreateFile($"test{i}.md", "Hello world.", _inputFolder);
                files.Add(DocumentType.Article, new[] { file }, _inputFolder, ".");
            }

            var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder);
            settings.RawModelExportSettings.Export = true;
            parameters.Add(new DocumentBuildParameters
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                MaxParallelism = 2,
                ApplyTemplateSettings = settings,
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                GroupInfo = documentCount > 1 ? new GroupInfo { Name = $"group{i}" } : null,
            });
        }

        using var builder = new DocumentBuilder(LoadAssemblies(), []);
        builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

        var version = typeof(DocumentBuilder).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion;
        Assert.False(string.IsNullOrEmpty(version));
        var manifestPath = Path.Combine(_outputFolder, "manifest.json");
        var manifest = JsonUtility.Deserialize<Manifest>(manifestPath);
        Assert.Equal(version, manifest.DocfxVersion);
        Assert.Equal(version, (string)JObject.Parse(File.ReadAllText(manifestPath))["docfx_version"]);

        var json = System.Text.Json.JsonSerializer.Serialize(manifest);
        Assert.Equal(version, (string)JObject.Parse(json)["docfx_version"]);
        Assert.Equal(version, System.Text.Json.JsonSerializer.Deserialize<Manifest>(json).DocfxVersion);

        for (var i = 0; i < documentCount; i++)
        {
            Assert.Equal("<p>Hello world.</p>\n", File.ReadAllText(Path.Combine(_outputFolder, $"test{i}.html")));
            var model = JObject.Parse(File.ReadAllText(Path.Combine(_outputFolder, $"test{i}.raw.json")));
            Assert.Null(model["docfx_version"]);
            Assert.Null(model["_docfxVersion"]);
        }
    }

    [Fact]
    public void TestDeserializeManifestWithoutDocfxVersion()
    {
        Assert.Null(Newtonsoft.Json.JsonConvert.DeserializeObject<Manifest>("{}").DocfxVersion);
        Assert.Null(System.Text.Json.JsonSerializer.Deserialize<Manifest>("{}").DocfxVersion);
    }

    [Fact]
    public void TestBuildWritesPageListsAndSuggestsPagesMissingFromAGroup()
    {
        Init();
        try
        {
            CreateFile("conceptual.html.primary.tmpl", "{{{conceptual}}}", _templateFolder);

            // Build a multi-locale site: one group per locale in its own output folder,
            // with the English group marked as the default
            var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder);
            var parameters = new List<DocumentBuildParameters>
            {
                CreateGroupParameters("en", ["index.md", "only-en.md"], settings, @default: true),
                CreateGroupParameters("ja", ["index.md"], settings),
            };

            using var builder = new DocumentBuilder(LoadAssemblies(), []);
            builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

            // The page list of each locale holds its pages relative to the locale folder
            AssertPageList(Path.Combine(_outputFolder, "en", "pages.json"), ["index.html", "only-en.html"]);
            AssertPageList(Path.Combine(_outputFolder, "ja", "pages.json"), ["index.html"]);

            // The page missing from the ja locale is suggested against the default group
            var items = Listener.Items.Where(i => i.Code == SuggestionCodes.Versioning.MissingPages).ToList();
            var suggestion = Assert.Single(items);
            Assert.Contains("only-en.html", suggestion.Message);
            Assert.Contains("group 'ja'", suggestion.Message);
            Assert.Contains("group 'en'", suggestion.Message);
        }
        finally
        {
            CleanUp();
        }

        DocumentBuildParameters CreateGroupParameters(string group, string[] markdownFiles, ApplyTemplateSettings applyTemplateSettings, bool @default = false)
        {
            var files = new FileCollection(Directory.GetCurrentDirectory());
            files.Add(DocumentType.Article, [.. markdownFiles.Select(file => CreateFile($"{group}/{file}", $"# {group}", _inputFolder))], Path.Combine(_inputFolder, group), ".");
            return new DocumentBuildParameters
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = applyTemplateSettings,
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
                VersionName = group,
                VersionDir = group,
                GroupInfo = new GroupInfo { Name = group, Destination = group, Default = @default },
            };
        }
    }

    [Fact]
    public void TestBuildWritesPageListOfTheSiteRoot()
    {
        CreateFile("conceptual.html.primary.tmpl", "{{{conceptual}}}", _templateFolder);

        var files = new FileCollection(Directory.GetCurrentDirectory());
        files.Add(DocumentType.Article, [CreateFile("index.md", "# Home", _inputFolder)], _inputFolder, ".");

        var parameters = new List<DocumentBuildParameters>
        {
            new()
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = new ApplyTemplateSettings(_inputFolder, _outputFolder),
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
            },
        };

        using var builder = new DocumentBuilder(LoadAssemblies(), []);
        builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

        // The page list of the files that belong to no group is written to the output root
        AssertPageList(Path.Combine(_outputFolder, "pages.json"), ["index.html"]);
    }

    [Fact]
    public void TestBuildSuggestsPagesServedUntranslatedFromAFallbackFolder()
    {
        Init();
        try
        {
            CreateFile("conceptual.html.primary.tmpl", "{{{conceptual}}}", _templateFolder);

            // Build a fallback-folder site: the ja group maps its own folder and the
            // folder of the default locale, which is declared as the group's fallback
            var files = new FileCollection(Directory.GetCurrentDirectory());
            files.Add(DocumentType.Article, [CreateFile("ja/index.md", "# Japanese", _inputFolder)], Path.Combine(_inputFolder, "ja"), ".");
            files.Add(DocumentType.Article, [CreateFile("en/only-en.md", "# Only in English", _inputFolder)], Path.Combine(_inputFolder, "en"), ".");

            var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder);
            var parameters = new List<DocumentBuildParameters>
            {
                new()
                {
                    Files = files,
                    OutputBaseDir = Path.GetFullPath(_outputFolder),
                    ApplyTemplateSettings = settings,
                    TemplateManager = new TemplateManager([_templateFolder], null, null),
                    MaxParallelism = 2,
                    VersionName = "ja",
                    VersionDir = "ja",
                    GroupInfo = new GroupInfo { Name = "ja", Destination = "ja" },
                    FallbackSourceFolders = [Path.Combine(_inputFolder, "en")],
                },
            };

            using var builder = new DocumentBuilder(LoadAssemblies(), []);
            builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

            // The page list of the group holds the translated and the untranslated pages
            AssertPageList(Path.Combine(_outputFolder, "ja", "pages.json"), ["index.html", "only-en.html"]);

            // The page from the fallback folder is reported as served untranslated
            var items = Listener.Items.Where(i => i.Code == SuggestionCodes.Versioning.UntranslatedPages).ToList();
            var suggestion = Assert.Single(items);
            Assert.Contains("only-en.html", suggestion.Message);
            Assert.Contains("group 'ja'", suggestion.Message);
            Assert.DoesNotContain("index.html", suggestion.Message);
        }
        finally
        {
            CleanUp();
        }
    }

    [Fact]
    public void TestBuildDoesNotSuggestPagesMissingFromGroupsThatShareAnOutputFolder()
    {
        Init();
        try
        {
            CreateFile("conceptual.html.primary.tmpl", "{{{conceptual}}}", _templateFolder);

            // Two groups that share the output root, next to the default group in its own
            // output folder: the pages of both root groups form one documentation set
            var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder);
            var parameters = new List<DocumentBuildParameters>
            {
                CreateGroupParameters("en", ["index.md"], settings, destination: "en", @default: true),
                CreateGroupParameters("conceptual", ["guide/index.md"], settings, destination: string.Empty),
                CreateGroupParameters("additional", ["index.md"], settings, destination: string.Empty),
            };

            using var builder = new DocumentBuilder(LoadAssemblies(), []);
            builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

            // The page list of the shared output folder holds the pages of both groups
            AssertPageList(Path.Combine(_outputFolder, "pages.json"), ["index.html", "guide/index.html"]);

            // No page of the default group is missing: the pages of the two groups of the
            // output root are compared as one documentation set, and additional provides
            // the index page that conceptual doesn't have
            var items = Listener.Items.Where(i => i.Code == SuggestionCodes.Versioning.MissingPages).ToList();
            Assert.Empty(items);
        }
        finally
        {
            CleanUp();
        }

        DocumentBuildParameters CreateGroupParameters(string group, string[] markdownFiles, ApplyTemplateSettings applyTemplateSettings, string destination, bool @default = false)
        {
            var files = new FileCollection(Directory.GetCurrentDirectory());
            files.Add(DocumentType.Article, [.. markdownFiles.Select(file => CreateFile($"{group}/{file}", $"# {group}", _inputFolder))], Path.Combine(_inputFolder, group), ".");
            return new DocumentBuildParameters
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = applyTemplateSettings,
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
                VersionName = group,
                VersionDir = destination,
                GroupInfo = new GroupInfo { Name = group, Destination = destination, Default = @default },
            };
        }
    }

    [Fact]
    public void TestBuildRecordsTheLocaleOfEachGroupInTheManifest()
    {
        CreateFile("conceptual.html.primary.tmpl", "{{{conceptual}}}", _templateFolder);

        var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder);
        var parameters = new List<DocumentBuildParameters>
        {
            CreateGroupParameters("en", ["index.md"], settings, locale: "en"),
            CreateGroupParameters("ja", ["index.md"], settings, locale: "ja"),
        };

        using var builder = new DocumentBuilder(LoadAssemblies(), []);
        builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

        // The locale of each group is recorded in the manifest, for the tooling that needs
        // the locale of a version or locale site
        var manifest = JsonUtility.Deserialize<Manifest>(Path.Combine(_outputFolder, "manifest.json"));
        var groups = manifest.Groups.ToDictionary(g => g.Name, g => g.Locale);
        Assert.Equal("en", groups["en"]);
        Assert.Equal("ja", groups["ja"]);

        DocumentBuildParameters CreateGroupParameters(string group, string[] markdownFiles, ApplyTemplateSettings applyTemplateSettings, string locale = null)
        {
            var files = new FileCollection(Directory.GetCurrentDirectory());
            files.Add(DocumentType.Article, [.. markdownFiles.Select(file => CreateFile($"{group}/{file}", $"# {group}", _inputFolder))], Path.Combine(_inputFolder, group), ".");
            return new DocumentBuildParameters
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = applyTemplateSettings,
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
                VersionName = group,
                VersionDir = group,
                GroupInfo = new GroupInfo { Name = group, Destination = group, Locale = locale },
            };
        }
    }

    [Fact]
    public void TestBuildWritesHreflangAlternatesForPagesThatExistInSeveralLocales()
    {
        CreateFile("conceptual.html.primary.tmpl", "<html><head><title>{{{title}}}</title></head><body>{{{conceptual}}}</body></html>", _templateFolder);

        // Build a two-locale site with the locale of each group and the base URL of the
        // site declared, so search engines can be told where the translations of a page are
        var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder);
        var sitemapOptions = new SitemapOptions { BaseUrl = "https://example.com/site" };
        var parameters = new List<DocumentBuildParameters>
        {
            CreateGroupParameters("en", ["index.md", "only-en.md"], settings, "en", sitemapOptions),
            CreateGroupParameters("ja", ["index.md"], settings, "ja", sitemapOptions),
        };

        using var builder = new DocumentBuilder(LoadAssemblies(), []);
        builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

        // The page that exists in both locales declares its translations, in both directions
        // and including its own locale
        Assert.Contains("""<link rel="alternate" hreflang="en" href="https://example.com/site/en/index.html">""", File.ReadAllText(Path.Combine(_outputFolder, "en", "index.html")));
        Assert.Contains("""<link rel="alternate" hreflang="ja" href="https://example.com/site/ja/index.html">""", File.ReadAllText(Path.Combine(_outputFolder, "en", "index.html")));
        Assert.Contains("""<link rel="alternate" hreflang="ja" href="https://example.com/site/ja/index.html">""", File.ReadAllText(Path.Combine(_outputFolder, "ja", "index.html")));
        Assert.Contains("""<link rel="alternate" hreflang="en" href="https://example.com/site/en/index.html">""", File.ReadAllText(Path.Combine(_outputFolder, "ja", "index.html")));

        // The page that exists in a single locale gets no alternates
        Assert.DoesNotContain("hreflang", File.ReadAllText(Path.Combine(_outputFolder, "en", "only-en.html")));

        DocumentBuildParameters CreateGroupParameters(string group, string[] markdownFiles, ApplyTemplateSettings applyTemplateSettings, string locale, SitemapOptions sitemap)
        {
            var files = new FileCollection(Directory.GetCurrentDirectory());
            files.Add(DocumentType.Article, [.. markdownFiles.Select(file => CreateFile($"{group}/{file}", $"# {group}", _inputFolder))], Path.Combine(_inputFolder, group), ".");
            return new DocumentBuildParameters
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = applyTemplateSettings,
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
                VersionName = group,
                VersionDir = group,
                GroupInfo = new GroupInfo { Name = group, Destination = group, Locale = locale },
                SitemapOptions = sitemap,
            };
        }
    }

    [Fact]
    public void TestBuildWritesTheAlternatesOfTheLocalizedPagesInTheSitemap()
    {
        CreateFile("conceptual.html.primary.tmpl", "<html><head><title>{{{title}}}</title></head><body>{{{conceptual}}}</body></html>", _templateFolder);

        // Build a two-locale site with the locale of each group and the base URL of the
        // site declared, so the sitemap can tell search engines the translations of a page
        var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder);
        var sitemapOptions = new SitemapOptions { BaseUrl = "https://example.com/site" };
        var parameters = new List<DocumentBuildParameters>
        {
            CreateGroupParameters("en", ["index.md", "only-en.md"], settings, "en", sitemapOptions),
            CreateGroupParameters("ja", ["index.md"], settings, "ja", sitemapOptions),
        };

        using var builder = new DocumentBuilder(LoadAssemblies(), ["SitemapGenerator"]);
        builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

        // Every URL of the sitemap that exists in more than one locale declares the same
        // alternates as the page itself
        var sitemap = XDocument.Load(Path.Combine(_outputFolder, "sitemap.xml"));
        var sitemapNamespace = XNamespace.Get("http://www.sitemaps.org/schemas/sitemap/0.9");
        var xhtmlNamespace = XNamespace.Get("http://www.w3.org/1999/xhtml");
        Assert.Contains("http://www.w3.org/1999/xhtml", sitemap.Root.Attributes().Select(a => a.Value));

        foreach (var url in sitemap.Root.Elements(sitemapNamespace + "url"))
        {
            var loc = (string)url.Element(sitemapNamespace + "loc");
            var hreflangs = url.Elements(xhtmlNamespace + "link").Select(link => (string)link.Attribute("hreflang")).OrderBy(locale => locale).ToList();

            if (loc.EndsWith("/index.html", StringComparison.OrdinalIgnoreCase))
            {
                Assert.Equal(["en", "ja"], hreflangs);
                Assert.Contains(url.Elements(xhtmlNamespace + "link"), link => (string)link.Attribute("href") == "https://example.com/site/ja/index.html");
            }
            else
            {
                Assert.Equal("https://example.com/site/en/only-en.html", loc);
                Assert.Empty(hreflangs);
            }
        }

        DocumentBuildParameters CreateGroupParameters(string group, string[] markdownFiles, ApplyTemplateSettings applyTemplateSettings, string locale, SitemapOptions sitemap)
        {
            var files = new FileCollection(Directory.GetCurrentDirectory());
            files.Add(DocumentType.Article, [.. markdownFiles.Select(file => CreateFile($"{group}/{file}", $"# {group}", _inputFolder))], Path.Combine(_inputFolder, group), ".");
            return new DocumentBuildParameters
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = applyTemplateSettings,
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
                VersionName = group,
                VersionDir = group,
                GroupInfo = new GroupInfo { Name = group, Destination = group, Locale = locale },
                SitemapOptions = sitemap,
            };
        }
    }

    [Fact]
    public void TestBuildWritesARootPageThatRedirectsToTheLocaleOfTheReader()
    {
        CreateFile("conceptual.html.primary.tmpl", "<html><head><title>{{{title}}}</title></head><body>{{{conceptual}}}</body></html>", _templateFolder);

        // Build a two-locale site with the locale of each group and the English group as
        // the default, so the site root redirects the reader to their language
        var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder);
        var parameters = new List<DocumentBuildParameters>
        {
            CreateGroupParameters("en", ["index.md"], settings, "en", @default: true),
            CreateGroupParameters("ja", ["index.md"], settings, "ja", @default: false),
        };

        using var builder = new DocumentBuilder(LoadAssemblies(), []);
        builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

        // The root page matches the language of the browser against the locales, longest
        // locale first, and falls back to the default group
        var root = File.ReadAllText(Path.Combine(_outputFolder, "index.html"));
        Assert.Contains("""["en", "./en/"]""", root);
        Assert.Contains("""["ja", "./ja/"]""", root);
        Assert.Contains("""window.location.replace(match || "./en/")""", root);
        Assert.Contains("""<meta http-equiv="refresh" content="0;URL='./en/'">""", root);

        DocumentBuildParameters CreateGroupParameters(string group, string[] markdownFiles, ApplyTemplateSettings applyTemplateSettings, string locale, bool @default)
        {
            var files = new FileCollection(Directory.GetCurrentDirectory());
            files.Add(DocumentType.Article, [.. markdownFiles.Select(file => CreateFile($"{group}/{file}", $"# {group}", _inputFolder))], Path.Combine(_inputFolder, group), ".");
            return new DocumentBuildParameters
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = applyTemplateSettings,
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
                VersionName = group,
                VersionDir = group,
                GroupInfo = new GroupInfo { Name = group, Destination = group, Locale = locale, Default = @default },
            };
        }
    }

    [Fact]
    public void TestBuildDoesNotOverwriteARootPageWithTheRedirect()
    {
        CreateFile("conceptual.html.primary.tmpl", "<html><head><title>{{{title}}}</title></head><body>{{{conceptual}}}</body></html>", _templateFolder);

        // Build a two-locale site next to a group whose pages are written to the site root:
        // the home page of the root group stays, the redirect is not written over it
        var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder);
        var rootFiles = new FileCollection(Directory.GetCurrentDirectory());
        rootFiles.Add(DocumentType.Article, [CreateFile("root/index.md", "The home page of the site root", _inputFolder)], Path.Combine(_inputFolder, "root"), ".");
        var parameters = new List<DocumentBuildParameters>
        {
            new()
            {
                Files = rootFiles,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = settings,
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
            },
            CreateGroupParameters("en", ["index.md"], settings, "en"),
            CreateGroupParameters("ja", ["index.md"], settings, "ja"),
        };

        using var builder = new DocumentBuilder(LoadAssemblies(), []);
        builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

        // The root page is the one the root files built
        var root = File.ReadAllText(Path.Combine(_outputFolder, "index.html"));
        Assert.Contains("""<p>The home page of the site root</p>""", root);
        Assert.DoesNotContain("window.location.replace", root);

        DocumentBuildParameters CreateGroupParameters(string group, string[] markdownFiles, ApplyTemplateSettings applyTemplateSettings, string locale)
        {
            var files = new FileCollection(Directory.GetCurrentDirectory());
            files.Add(DocumentType.Article, [.. markdownFiles.Select(file => CreateFile($"{group}/{file}", $"# {group}", _inputFolder))], Path.Combine(_inputFolder, group), ".");
            return new DocumentBuildParameters
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = applyTemplateSettings,
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
                VersionName = group,
                VersionDir = group,
                GroupInfo = new GroupInfo { Name = group, Destination = group, Locale = locale },
            };
        }
    }

    [Fact]
    public void TestBuildWritesTheLocaleManifestFromTheGroups()
    {
        CreateFile("conceptual.html.primary.tmpl", "<html><head><title>{{{title}}}</title></head><body>{{{conceptual}}}</body></html>", _templateFolder);

        // Build a two-locale site: the manifest of the locale selector is written from
        // the groups, the label of the en group and the locale of the ja group. The
        // destination of the ja group names its folder in another way
        var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder);
        var parameters = new List<DocumentBuildParameters>
        {
            CreateGroupParameters("en", ["index.md"], settings, locale: "en", label: "English", @default: true),
            CreateGroupParameters("ja", ["index.md"], settings, locale: "ja", destination: "./ja"),
        };

        using var builder = new DocumentBuilder(LoadAssemblies(), []);
        builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

        var entries = ReadManifestEntries(Path.Combine(_outputFolder, "locales.json"));
        Assert.Equal(2, entries.Count);

        Assert.Equal("English", (string)entries[0]["label"]);
        Assert.Equal("./en/", (string)entries[0]["url"]);
        Assert.Equal(true, (bool?)entries[0]["default"]);

        Assert.Equal("ja", (string)entries[1]["label"]);
        Assert.Equal("./ja/", (string)entries[1]["url"]);
        Assert.Null((bool?)entries[1]["default"]);

        // The groups declare locales, so there is no version manifest
        Assert.False(File.Exists(Path.Combine(_outputFolder, "versions.json")));

        DocumentBuildParameters CreateGroupParameters(string group, string[] markdownFiles, ApplyTemplateSettings applyTemplateSettings, string locale = null, string label = null, bool @default = false, string destination = null)
        {
            var files = new FileCollection(Directory.GetCurrentDirectory());
            files.Add(DocumentType.Article, [.. markdownFiles.Select(file => CreateFile($"{group}/{file}", $"# {group}", _inputFolder))], Path.Combine(_inputFolder, group), ".");
            return new DocumentBuildParameters
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = applyTemplateSettings,
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
                VersionName = group,
                VersionDir = destination ?? group,
                GroupInfo = new GroupInfo { Name = group, Destination = destination ?? group, Locale = locale, Label = label, Default = @default },
            };
        }
    }

    [Fact]
    public void TestBuildWritesTheVersionManifestFromTheGroups()
    {
        CreateFile("conceptual.html.primary.tmpl", "<html><head><title>{{{title}}}</title></head><body>{{{conceptual}}}</body></html>", _templateFolder);

        // Build a two-version site: the manifest of the version selector is written from
        // the groups, the label of the main group and the name of the v1.0 group
        var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder);
        var parameters = new List<DocumentBuildParameters>
        {
            CreateGroupParameters("main", ["index.md"], settings, label: "main (preview)"),
            CreateGroupParameters("v1.0", ["index.md"], settings),
        };

        using var builder = new DocumentBuilder(LoadAssemblies(), []);
        builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

        var entries = ReadManifestEntries(Path.Combine(_outputFolder, "versions.json"));
        Assert.Equal(2, entries.Count);

        Assert.Equal("main (preview)", (string)entries[0]["label"]);
        Assert.Equal("./main/", (string)entries[0]["url"]);
        Assert.Null((bool?)entries[0]["default"]);

        Assert.Equal("v1.0", (string)entries[1]["label"]);
        Assert.Equal("./v1.0/", (string)entries[1]["url"]);

        // No group declares a locale, so there is no locale manifest
        Assert.False(File.Exists(Path.Combine(_outputFolder, "locales.json")));

        DocumentBuildParameters CreateGroupParameters(string group, string[] markdownFiles, ApplyTemplateSettings applyTemplateSettings, string label = null)
        {
            var files = new FileCollection(Directory.GetCurrentDirectory());
            files.Add(DocumentType.Article, [.. markdownFiles.Select(file => CreateFile($"{group}/{file}", $"# {group}", _inputFolder))], Path.Combine(_inputFolder, group), ".");
            return new DocumentBuildParameters
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = applyTemplateSettings,
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
                VersionName = group,
                VersionDir = group,
                GroupInfo = new GroupInfo { Name = group, Destination = group, Label = label },
            };
        }
    }

    [Fact]
    public void TestBuildDoesNotOverwriteAManifestTheSiteProvides()
    {
        CreateFile("conceptual.html.primary.tmpl", "<html><head><title>{{{title}}}</title></head><body>{{{conceptual}}}</body></html>", _templateFolder);

        // Build a two-locale site next to a hand-written manifest: the build leaves it
        // alone, so a site with entries it can't derive keeps them
        var handWritten = """
            [
              { "label": "English (stable)", "url": "./en/" },
              { "label": "日本語", "url": "./ja/" },
              { "label": "English (preview)", "url": "./preview/en/" }
            ]
            """;
        File.WriteAllText(Path.Combine(_outputFolder, "locales.json"), handWritten);

        var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder);
        var parameters = new List<DocumentBuildParameters>
        {
            CreateGroupParameters("en", ["index.md"], settings, locale: "en"),
            CreateGroupParameters("ja", ["index.md"], settings, locale: "ja"),
        };

        using var builder = new DocumentBuilder(LoadAssemblies(), []);
        builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

        Assert.Equal(handWritten, File.ReadAllText(Path.Combine(_outputFolder, "locales.json")));

        DocumentBuildParameters CreateGroupParameters(string group, string[] markdownFiles, ApplyTemplateSettings applyTemplateSettings, string locale = null)
        {
            var files = new FileCollection(Directory.GetCurrentDirectory());
            files.Add(DocumentType.Article, [.. markdownFiles.Select(file => CreateFile($"{group}/{file}", $"# {group}", _inputFolder))], Path.Combine(_inputFolder, group), ".");
            return new DocumentBuildParameters
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = applyTemplateSettings,
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
                VersionName = group,
                VersionDir = group,
                GroupInfo = new GroupInfo { Name = group, Destination = group, Locale = locale },
            };
        }
    }

    [Fact]
    public void TestBuildWritesALocaleEntryForEachVersionOfALocale()
    {
        CreateFile("conceptual.html.primary.tmpl", "<html><head><title>{{{title}}}</title></head><body>{{{conceptual}}}</body></html>", _templateFolder);

        // Build a combined version and locale site: every group of a locale gets its own
        // entry, the labels of one locale are shared, like the manifest the docs describe
        var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder);
        var parameters = new List<DocumentBuildParameters>
        {
            CreateGroupParameters("main-en", ["index.md"], settings, destination: "main/en", locale: "en"),
            CreateGroupParameters("main-ja", ["index.md"], settings, destination: "main/ja", locale: "ja"),
            CreateGroupParameters("v2.0-en", ["index.md"], settings, destination: "v2.0/en", locale: "en"),
            CreateGroupParameters("v2.0-ja", ["index.md"], settings, destination: "v2.0/ja", locale: "ja"),
        };

        using var builder = new DocumentBuilder(LoadAssemblies(), []);
        builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

        var entries = ReadManifestEntries(Path.Combine(_outputFolder, "locales.json"));
        Assert.Equal(
            [
                ("en", "./main/en/"),
                ("ja", "./main/ja/"),
                ("en", "./v2.0/en/"),
                ("ja", "./v2.0/ja/"),
            ],
            entries.Select(e => ((string)e["label"], (string)e["url"])));

        // Every group declares a locale, so there is no version manifest: the version
        // entries of a combined site are written by hand
        Assert.False(File.Exists(Path.Combine(_outputFolder, "versions.json")));

        DocumentBuildParameters CreateGroupParameters(string group, string[] markdownFiles, ApplyTemplateSettings applyTemplateSettings, string destination, string locale = null)
        {
            var files = new FileCollection(Directory.GetCurrentDirectory());
            files.Add(DocumentType.Article, [.. markdownFiles.Select(file => CreateFile($"{group}/{file}", $"# {group}", _inputFolder))], Path.Combine(_inputFolder, group), ".");
            return new DocumentBuildParameters
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = applyTemplateSettings,
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
                VersionName = group,
                VersionDir = destination,
                GroupInfo = new GroupInfo { Name = group, Destination = destination, Locale = locale },
            };
        }
    }

    [Fact]
    public void TestBuildWritesNoManifestOfASingleGroupOrOfASiteRootWithPages()
    {
        CreateFile("conceptual.html.primary.tmpl", "<html><head><title>{{{title}}}</title></head><body>{{{conceptual}}}</body></html>", _templateFolder);

        var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder);

        // A single group: a build that runs per version or locale must not overwrite the
        // manifest of the other builds with its own entry
        var singleLocaleParameters = new List<DocumentBuildParameters> { CreateGroupParameters("en", ["index.md"], settings, locale: "en") };
        using (var builder = new DocumentBuilder(LoadAssemblies(), []))
        {
            builder.Build(singleLocaleParameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);
        }
        Assert.False(File.Exists(Path.Combine(_outputFolder, "locales.json")));
        Assert.False(File.Exists(Path.Combine(_outputFolder, "versions.json")));

        // The site root serves pages: an entry for them can't be derived from the groups
        var rootFiles = new FileCollection(Directory.GetCurrentDirectory());
        rootFiles.Add(DocumentType.Article, [CreateFile("root/index.md", "The home page of the site root", _inputFolder)], Path.Combine(_inputFolder, "root"), ".");
        var rootedParameters = new List<DocumentBuildParameters>
        {
            new()
            {
                Files = rootFiles,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = settings,
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
            },
            CreateGroupParameters("v1.0", ["index.md"], settings),
            CreateGroupParameters("v2.0", ["index.md"], settings),
        };
        using (var builder = new DocumentBuilder(LoadAssemblies(), []))
        {
            builder.Build(rootedParameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);
        }
        Assert.False(File.Exists(Path.Combine(_outputFolder, "locales.json")));
        Assert.False(File.Exists(Path.Combine(_outputFolder, "versions.json")));

        DocumentBuildParameters CreateGroupParameters(string group, string[] markdownFiles, ApplyTemplateSettings applyTemplateSettings, string locale = null)
        {
            var files = new FileCollection(Directory.GetCurrentDirectory());
            files.Add(DocumentType.Article, [.. markdownFiles.Select(file => CreateFile($"{group}/{file}", $"# {group}", _inputFolder))], Path.Combine(_inputFolder, group), ".");
            return new DocumentBuildParameters
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = applyTemplateSettings,
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
                VersionName = group,
                VersionDir = group,
                GroupInfo = new GroupInfo { Name = group, Destination = group, Locale = locale },
            };
        }
    }

    private static System.Collections.Generic.List<Newtonsoft.Json.Linq.JObject> ReadManifestEntries(string path)
    {
        Assert.True(File.Exists(path), $"The manifest {path} does not exist.");
        return Newtonsoft.Json.Linq.JArray.Parse(File.ReadAllText(path)).Cast<Newtonsoft.Json.Linq.JObject>().ToList();
    }

    [Fact]
    public void TestBuildUsesTheUiStringsOfTheLocaleOfEachPage()
    {
        // The template defines its UI strings in token.json, and the strings of the ja
        // locale in a token.ja.json next to it, which overrides the strings it defines
        CreateFile("conceptual.html.primary.tmpl", "<html><head><title>{{__global.inThisArticle}}</title></head><body>{{{conceptual}}}</body></html>", _templateFolder);
        CreateFile("token.json", """{ "inThisArticle": "In this article", "tocFilter": "Filter by title" }""", _templateFolder);
        CreateFile("token.ja.json", """{ "inThisArticle": "この記事の内容" }""", _templateFolder);

        // Build a three-locale site: the pages of the ja group are in Japanese, the pages
        // of the en and fr groups in the UI language of the build — fr has no strings of
        // its own, en doesn't declare a language
        var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder);
        var parameters = new List<DocumentBuildParameters>
        {
            CreateGroupParameters("en", ["index.md"], settings, lang: null),
            CreateGroupParameters("ja", ["index.md"], settings, lang: "ja"),
            CreateGroupParameters("fr", ["index.md"], settings, lang: "fr"),
        };

        using var builder = new DocumentBuilder(LoadAssemblies(), []);
        builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

        // The page of the ja locale gets the UI strings of its locale
        var ja = File.ReadAllText(Path.Combine(_outputFolder, "ja", "index.html"));
        Assert.Contains("""<title>この記事の内容</title>""", ja);

        // The other pages get the UI strings of the build, also the fr locale that the
        // template defines no strings for
        foreach (var group in new[] { "en", "fr" })
        {
            var page = File.ReadAllText(Path.Combine(_outputFolder, group, "index.html"));
            Assert.Contains("""<title>In this article</title>""", page);
            Assert.DoesNotContain("この記事の内容", page);
        }

        DocumentBuildParameters CreateGroupParameters(string group, string[] markdownFiles, ApplyTemplateSettings applyTemplateSettings, string lang)
        {
            var files = new FileCollection(Directory.GetCurrentDirectory());
            files.Add(DocumentType.Article, [.. markdownFiles.Select(file => CreateFile($"{group}/{file}", $"# {group}", _inputFolder))], Path.Combine(_inputFolder, group), ".");
            return new DocumentBuildParameters
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = applyTemplateSettings,
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
                VersionName = group,
                VersionDir = group,
                GroupInfo = new GroupInfo { Name = group, Destination = group },
                Metadata = lang == null
                    ? ImmutableDictionary<string, object>.Empty
                    : ImmutableDictionary<string, object>.Empty.Add("_lang", lang),
            };
        }
    }

    [Fact]
    public void TestBuildResolvesUidsFromTheDefaultGroup()
    {
        CreateFile("conceptual.html.primary.tmpl", "<html><head><title>{{{title}}}</title></head><body>{{{conceptual}}}</body></html>", _templateFolder);

        // Build a two-locale site: the English page defines a uid that the Japanese page
        // references — it resolves to the English page, like a page without a translation
        var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder);
        var parameters = new List<DocumentBuildParameters>
        {
            CreateGroupParameters("en", [("uid-page.md", """
                ---
                uid: EnArticle
                title: The English article
                ---
                Defines a uid.
                """), ("index.md", "# English home")], settings, @default: true),
            CreateGroupParameters("ja", [("index.md", """
                # Japanese home

                [英語の記事](xref:EnArticle)
                [日本語の記事](xref:JaArticle)
                """), ("own-uid.md", """
                ---
                uid: JaArticle
                title: The Japanese article
                ---
                Defines a uid of the ja group.
                """)], settings, @default: false),
        };

        using var builder = new DocumentBuilder(LoadAssemblies(), []);
        builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

        // The xref from the ja page to the uid of the default group links to the English
        // page: the groups build in one round, and the uid resolves with its source path,
        // which the link then resolves to the output page, relative to the Japanese one
        var ja = File.ReadAllText(Path.Combine(_outputFolder, "ja", "index.html"));
        Assert.Contains("""<a class="xref" href="../en/uid-page.html">""", ja);

        // A uid the group defines itself still resolves inside the group
        Assert.Contains("""<a class="xref" href="own-uid.html">""", ja);

        DocumentBuildParameters CreateGroupParameters(string group, (string file, string content)[] markdownFiles, ApplyTemplateSettings applyTemplateSettings, bool @default)
        {
            var files = new FileCollection(Directory.GetCurrentDirectory());
            files.Add(DocumentType.Article, [.. markdownFiles.Select(f => CreateFile($"{group}/{f.file}", f.content, _inputFolder))], Path.Combine(_inputFolder, group), ".");
            return new DocumentBuildParameters
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = applyTemplateSettings,
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
                VersionName = group,
                VersionDir = group,
                GroupInfo = new GroupInfo { Name = group, Destination = group, Default = @default },
            };
        }
    }

    [Fact]
    public void TestBuildResolvesUidsFromTheDefaultGroupHoweverTheGroupsAreOrdered()
    {
        CreateFile("conceptual.html.primary.tmpl", "<html><head><title>{{{title}}}</title></head><body>{{{conceptual}}}</body></html>", _templateFolder);

        // The Japanese group is listed before the English one, the default: the build
        // reorders the groups so that the default one defines its uids first, and the
        // manifests keep the order of the config
        var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder);
        var parameters = new List<DocumentBuildParameters>
        {
            CreateGroupParameters("ja", [("index.md", "[英語の記事](xref:EnArticle)")], settings),
            CreateGroupParameters("en", [("uid-page.md", """
                ---
                uid: EnArticle
                title: The English article
                ---
                Defines a uid.
                """)], settings, @default: true),
        };

        using var builder = new DocumentBuilder(LoadAssemblies(), []);
        builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

        // The xref resolves although the default group comes last in the config: the groups
        // build in one round, and the uid resolves with its source path, which the link
        // then resolves to the output page, relative to the Japanese one
        var ja = File.ReadAllText(Path.Combine(_outputFolder, "ja", "index.html"));
        Assert.Contains("""<a class="xref" href="../en/uid-page.html">""", ja);

        // The manifest keeps the order of the groups: the ja group first
        var manifest = JsonUtility.Deserialize<Manifest>(Path.Combine(_outputFolder, "manifest.json"));
        Assert.Equal("ja", manifest.Groups[0].Name);
        Assert.Equal("en", manifest.Groups[1].Name);

        DocumentBuildParameters CreateGroupParameters(string group, (string file, string content)[] markdownFiles, ApplyTemplateSettings applyTemplateSettings, bool @default = false)
        {
            var files = new FileCollection(Directory.GetCurrentDirectory());
            files.Add(DocumentType.Article, [.. markdownFiles.Select(f => CreateFile($"{group}/{f.file}", f.content, _inputFolder))], Path.Combine(_inputFolder, group), ".");
            return new DocumentBuildParameters
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = applyTemplateSettings,
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
                VersionName = group,
                VersionDir = group,
                GroupInfo = new GroupInfo { Name = group, Destination = group, Default = @default },
            };
        }
    }

    [Fact]
    public void TestBuildReportsAUidThatNoGroupDefines()
    {
        Init();
        try
        {
            CreateFile("conceptual.html.primary.tmpl", "<html><head><title>{{{title}}}</title></head><body>{{{conceptual}}}</body></html>", _templateFolder);

            // A uid that neither the group nor the default group defines stays unresolved
            var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder);
            var parameters = new List<DocumentBuildParameters>
            {
                CreateGroupParameters("en", [("index.md", "# English home")], settings, @default: true),
                CreateGroupParameters("ja", [("index.md", "[いない記事](xref:Nowhere)")], settings),
            };

            using var builder = new DocumentBuilder(LoadAssemblies(), []);
            builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

            Assert.Contains(Listener.Items, i => i.Code == WarningCodes.Build.UidNotFound && i.Message.Contains("Nowhere"));

            DocumentBuildParameters CreateGroupParameters(string group, (string file, string content)[] markdownFiles, ApplyTemplateSettings applyTemplateSettings, bool @default = false)
            {
                var files = new FileCollection(Directory.GetCurrentDirectory());
                files.Add(DocumentType.Article, [.. markdownFiles.Select(f => CreateFile($"{group}/{f.file}", f.content, _inputFolder))], Path.Combine(_inputFolder, group), ".");
                return new DocumentBuildParameters
                {
                    Files = files,
                    OutputBaseDir = Path.GetFullPath(_outputFolder),
                    ApplyTemplateSettings = applyTemplateSettings,
                    TemplateManager = new TemplateManager([_templateFolder], null, null),
                    MaxParallelism = 2,
                    VersionName = group,
                    VersionDir = group,
                    GroupInfo = new GroupInfo { Name = group, Destination = group, Default = @default },
                };
            }
        }
        finally
        {
            CleanUp();
        }
    }

    [Fact]
    public void TestBuildWarnsAboutALinkViewThatTheMonikerDefinitionDoesNotContain()
    {
        Init();
        try
        {
            CreateFile("conceptual.html.primary.tmpl", "<html><head><title>{{{title}}}</title></head><body>{{{conceptual}}}</body></html>", _templateFolder);

            // A page links to itself with views of a moniker definition: net-8.0 is one of
            // its monikers, net-9.0 is not
            var files = new FileCollection(Directory.GetCurrentDirectory());
            files.Add(DocumentType.Article, [CreateFile("index.md", """
                # Link views

                [The current version](index.md?view=net-8.0)
                [An undefined version](index.md?view=net-9.0)
                [An undefined version elsewhere](https://example.com/api?view=net-9.0#member)
                [No view](index.md)
                """, _inputFolder)], _inputFolder, ".");

            var definition = new MonikerDefinition
            {
                Monikers =
                [
                    new Moniker { MonikerName = "net-7.0", ProductName = ".NET", Order = 70 },
                    new Moniker { MonikerName = "net-8.0", ProductName = ".NET", Order = 80 },
                ],
            };

            var parameters = new List<DocumentBuildParameters>
            {
                new()
                {
                    Files = files,
                    OutputBaseDir = Path.GetFullPath(_outputFolder),
                    ApplyTemplateSettings = new ApplyTemplateSettings(_inputFolder, _outputFolder),
                    TemplateManager = new TemplateManager([_templateFolder], null, null),
                    MaxParallelism = 2,
                    MonikerDefinition = definition,
                },
            };

            using var builder = new DocumentBuilder(LoadAssemblies(), []);
            builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

            // The links with the undefined moniker are reported, wherever they point; the
            // defined one and the links without a view are not
            var warnings = Listener.Items.Where(i => i.Code == WarningCodes.Build.UndefinedViewMoniker).ToList();
            Assert.Equal(2, warnings.Count);
            Assert.All(warnings, warning => Assert.Contains("net-9.0", warning.Message));

            // The query string of the link is kept as written
            var html = File.ReadAllText(Path.Combine(_outputFolder, "index.html"));
            Assert.Contains("""href="index.html?view=net-8.0">""", html);

            // Without a moniker definition, the views are not checked
            Listener.Items.Clear();
            parameters[0].MonikerDefinition = null;
            using (var builderWithoutDefinition = new DocumentBuilder(LoadAssemblies(), []))
            {
                builderWithoutDefinition.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);
            }
            Assert.DoesNotContain(Listener.Items, i => i.Code == WarningCodes.Build.UndefinedViewMoniker);
        }
        finally
        {
            CleanUp();
        }
    }

    [Fact]
    public void TestBuildRecordsTheMonikersOfEachPageInTheModelAndTheManifest()
    {
        CreateFile("conceptual.html.primary.tmpl", "<html><head><title>{{{title}}}</title></head><body>{{{conceptual}}}</body></html>", _templateFolder);

        // A page with moniker zones against a definition, and a page without any
        var files = new FileCollection(Directory.GetCurrentDirectory());
        files.Add(DocumentType.Article, [CreateFile("zoned.md", """
            # Zoned page

            ::: moniker range=">= net-8.0"
            For net-8.0 and later.
            ::: moniker-end

            ::: moniker range="net-7.0"
            For net-7.0.
            ::: moniker-end
            """, _inputFolder)], _inputFolder, ".");
        files.Add(DocumentType.Article, [CreateFile("plain.md", "# A page without moniker zones", _inputFolder)], _inputFolder, ".");

        var definition = new MonikerDefinition
        {
            Monikers =
            [
                new Moniker { MonikerName = "net-7.0", ProductName = ".NET", Order = 70 },
                new Moniker { MonikerName = "net-8.0", ProductName = ".NET", Order = 80 },
                new Moniker { MonikerName = "net-9.0", ProductName = ".NET", Order = 90 },
            ],
        };
        var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder) { RawModelExportSettings = { Export = true } };

        var parameters = new List<DocumentBuildParameters>
        {
            new()
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = settings,
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
                MonikerDefinition = definition,
            },
        };

        using var builder = new DocumentBuilder(LoadAssemblies(), []);
        builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

        // The manifest carries the monikers of each page: the union of the monikers its
        // zones cover, in the order they first appear, and none for a page without a zone
        var manifest = JsonUtility.Deserialize<Manifest>(Path.Combine(_outputFolder, "manifest.json"));
        var monikersByFile = manifest.Files.ToDictionary(f => Path.GetFileName(f.SourceRelativePath), f => f.Monikers);
        Assert.Equal(["net-8.0", "net-9.0", "net-7.0"], monikersByFile["zoned.md"]);
        Assert.Null(monikersByFile["plain.md"]);

        // The raw model of the page carries its monikers, for the templates
        var rawModel = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(Path.Combine(_outputFolder, "zoned.raw.json")));
        Assert.Equal(["net-8.0", "net-9.0", "net-7.0"], rawModel["monikers"].Select(t => (string)t));

        // Without a moniker definition, the zones are not evaluated and the pages carry no
        // monikers
        Directory.Delete(_outputFolder, recursive: true);
        parameters[0].MonikerDefinition = null;
        using (var builderWithoutDefinition = new DocumentBuilder(LoadAssemblies(), []))
        {
            builderWithoutDefinition.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);
        }
        var manifestWithoutDefinition = JsonUtility.Deserialize<Manifest>(Path.Combine(_outputFolder, "manifest.json"));
        Assert.All(manifestWithoutDefinition.Files, file => Assert.Null(file.Monikers));
    }

    [Fact]
    public void TestBuildAnnotatesTocEntriesWithTheMonikersOfTheirPages()
    {
        CreateFile("conceptual.html.primary.tmpl", "<html><head><title>{{{title}}}</title></head><body>{{{conceptual}}}</body></html>", _templateFolder);

        // A TOC links zoned pages: an entry takes the monikers of the page it links to,
        // and a container entry the union with the monikers of its children
        var files = new FileCollection(Directory.GetCurrentDirectory());
        files.Add(DocumentType.Article, [CreateFile("toc.yml", """
            - href: zoned.md
            - name: Folder
              topicHref: zoned.md
              items:
                - href: zoned7.md
                - href: plain.md
            """, _inputFolder)], _inputFolder, ".");
        files.Add(DocumentType.Article, [CreateFile("zoned.md", """
            # For net-8.0 and later

            ::: moniker range=">= net-8.0"
            For net-8.0 and later.
            ::: moniker-end
            """, _inputFolder)], _inputFolder, ".");
        files.Add(DocumentType.Article, [CreateFile("zoned7.md", """
            # For net-7.0

            ::: moniker range="net-7.0"
            For net-7.0.
            ::: moniker-end
            """, _inputFolder)], _inputFolder, ".");
        files.Add(DocumentType.Article, [CreateFile("plain.md", "# A page without moniker zones", _inputFolder)], _inputFolder, ".");

        var definition = new MonikerDefinition
        {
            Monikers =
            [
                new Moniker { MonikerName = "net-7.0", ProductName = ".NET", Order = 70 },
                new Moniker { MonikerName = "net-8.0", ProductName = ".NET", Order = 80 },
                new Moniker { MonikerName = "net-9.0", ProductName = ".NET", Order = 90 },
            ],
        };

        var parameters = new List<DocumentBuildParameters>
        {
            new()
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = new ApplyTemplateSettings(_inputFolder, _outputFolder) { RawModelExportSettings = { Export = true } },
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
                MonikerDefinition = definition,
            },
        };

        using var builder = new DocumentBuilder(LoadAssemblies(), []);
        builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

        // The TOC model carries the monikers of its entries
        var toc = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(Path.Combine(_outputFolder, "toc.raw.json")));
        var items = toc["items"].Children().ToList();

        // The leaf entry takes the monikers of the page it links to
        Assert.Equal(["net-8.0", "net-9.0"], items[0]["monikers"].Select(t => (string)t));

        // The container entry takes them too, unioned with the monikers of its children;
        // the entry without monikers contributes none
        Assert.Equal(["net-8.0", "net-9.0", "net-7.0"], items[1]["monikers"].Select(t => (string)t));
        var children = items[1]["items"].Children().ToList();
        Assert.Equal(["net-7.0"], children[0]["monikers"].Select(t => (string)t));
        Assert.Null(children[1]["monikers"]);

        // Without a moniker definition, the entries carry no monikers
        Directory.Delete(_outputFolder, recursive: true);
        parameters[0].MonikerDefinition = null;
        using (var builderWithoutDefinition = new DocumentBuilder(LoadAssemblies(), []))
        {
            builderWithoutDefinition.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);
        }
        var tocWithoutDefinition = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(Path.Combine(_outputFolder, "toc.raw.json")));
        Assert.Null(tocWithoutDefinition["items"][0]["monikers"]);
    }

    [Fact]
    public void TestBuildWarnsAboutATocEntryToAPageWhoseZonesAreAllDropped()
    {
        Init();
        try
        {
            CreateFile("conceptual.html.primary.tmpl", "<html><head><title>{{{title}}}</title></head><body>{{{conceptual}}}</body></html>", _templateFolder);

            // A TOC links a page whose only zone is dropped, a page with a surviving zone,
            // and a page without any zone: only the first is reported
            var files = new FileCollection(Directory.GetCurrentDirectory());
            files.Add(DocumentType.Article, [CreateFile("toc.yml", """
            - href: blank.md
            - href: zoned.md
            - href: plain.md
            """, _inputFolder)], _inputFolder, ".");
            files.Add(DocumentType.Article, [CreateFile("blank.md", """
            # A page whose zones are all dropped

            ::: moniker range="< net-7.0"
            For nothing: the definition starts at net-7.0.
            ::: moniker-end
            """, _inputFolder)], _inputFolder, ".");
            files.Add(DocumentType.Article, [CreateFile("zoned.md", """
            # A page with a surviving zone

            ::: moniker range=">= net-8.0"
            For net-8.0 and later.
            ::: moniker-end
            """, _inputFolder)], _inputFolder, ".");
            files.Add(DocumentType.Article, [CreateFile("plain.md", "# A page without moniker zones", _inputFolder)], _inputFolder, ".");

            var definition = new MonikerDefinition
            {
                Monikers =
                [
                    new Moniker { MonikerName = "net-7.0", ProductName = ".NET", Order = 70 },
                    new Moniker { MonikerName = "net-8.0", ProductName = ".NET", Order = 80 },
                    new Moniker { MonikerName = "net-9.0", ProductName = ".NET", Order = 90 },
                ],
            };

            var parameters = new List<DocumentBuildParameters>
            {
                new()
                {
                    Files = files,
                    OutputBaseDir = Path.GetFullPath(_outputFolder),
                    ApplyTemplateSettings = new ApplyTemplateSettings(_inputFolder, _outputFolder),
                    TemplateManager = new TemplateManager([_templateFolder], null, null),
                    MaxParallelism = 2,
                    MonikerDefinition = definition,
                },
            };

            using var builder = new DocumentBuilder(LoadAssemblies(), []);
            builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

            // The entry to the page whose zones are all dropped is reported; the entries
            // to a zoned page and to a page without zones are not
            var warnings = Listener.Items.Where(i => i.Code == WarningCodes.Build.BlankTocPage).ToList();
            var warning = Assert.Single(warnings);
            Assert.Contains("blank.md", warning.Message);
            Assert.EndsWith("toc.yml", warning.File);

            // Without a moniker definition, the zones are not dropped and nothing is
            // reported
            Listener.Items.Clear();
            parameters[0].MonikerDefinition = null;
            using (var builderWithoutDefinition = new DocumentBuilder(LoadAssemblies(), []))
            {
                builderWithoutDefinition.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);
            }
            Assert.DoesNotContain(Listener.Items, i => i.Code == WarningCodes.Build.BlankTocPage);
        }
        finally
        {
            CleanUp();
        }
    }

    [Fact]
    public void TestBuildAppliesTheMonikerRangeMapToFilesByPath()
    {
        Init();
        try
        {
            CreateFile("conceptual.html.primary.tmpl", "<html><head><title>{{{title}}}</title></head><body>{{{conceptual}}}</body></html>", _templateFolder);

            // A TOC links the pages of the map-covered folders and one out of them
            var files = new FileCollection(Directory.GetCurrentDirectory());
            files.Add(DocumentType.Article, [CreateFile("toc.yml", """
                - href: v8/b.md
                - href: v8/blank.md
                - href: v7/a.md
                - href: plain.md
                """, _inputFolder)], _inputFolder, ".");
            files.Add(DocumentType.Article, [CreateFile("v7/a.md", "# For net-7.0", _inputFolder)], _inputFolder, ".");
            files.Add(DocumentType.Article, [CreateFile("v8/b.md", "# For net-8.0 and later", _inputFolder)], _inputFolder, ".");
            files.Add(DocumentType.Article, [CreateFile("v8/zoned.md", """
                # Zoned under a covered folder

                ::: moniker range="net-7.0"
                For net-7.0.
                ::: moniker-end
                """, _inputFolder)], _inputFolder, ".");
            files.Add(DocumentType.Article, [CreateFile("v8/blank.md", """
                # A page whose zone is dropped, under a covered folder

                ::: moniker range="< net-7.0"
                For nothing: the definition starts at net-7.0.
                ::: moniker-end
                """, _inputFolder)], _inputFolder, ".");
            files.Add(DocumentType.Article, [CreateFile("plain.md", "# A page no pattern matches", _inputFolder)], _inputFolder, ".");
            files.Add(DocumentType.Article, [CreateFile("broken/x.md", "# A page whose pattern's range is invalid", _inputFolder)], _inputFolder, ".");

            var definition = new MonikerDefinition
            {
                Monikers =
                [
                    new Moniker { MonikerName = "net-7.0", ProductName = ".NET", Order = 70 },
                    new Moniker { MonikerName = "net-8.0", ProductName = ".NET", Order = 80 },
                    new Moniker { MonikerName = "net-9.0", ProductName = ".NET", Order = 90 },
                ],
            };
            var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder) { RawModelExportSettings = { Export = true } };

            var parameters = new List<DocumentBuildParameters>
            {
                new()
                {
                    Files = files,
                    OutputBaseDir = Path.GetFullPath(_outputFolder),
                    ApplyTemplateSettings = settings,
                    TemplateManager = new TemplateManager([_templateFolder], null, null),
                    MaxParallelism = 2,
                    MonikerDefinition = definition,
                    MonikerRange =
                    [
                        new("**/v7/**", "net-7.0"),
                        new("**/v8/**", ">= net-8.0"),
                        new("**/broken/**", "not-a-moniker"),
                        new("**/outside/**", "< net-7.0"),
                    ],
                },
            };

            using var builder = new DocumentBuilder(LoadAssemblies(), []);
            builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

            // The manifest carries the monikers of each page: the ones the map assigns its
            // file, unioned with the ones of its zones, and none for a page out of the map
            var manifest = JsonUtility.Deserialize<Manifest>(Path.Combine(_outputFolder, "manifest.json"));
            List<string> MonikersOf(string file) =>
                manifest.Files.Single(f => f.SourceRelativePath.Replace('\\', '/').EndsWith(file)).Monikers;
            Assert.Equal(["net-7.0"], MonikersOf("v7/a.md"));
            Assert.Equal(["net-8.0", "net-9.0"], MonikersOf("v8/b.md"));
            Assert.Equal(["net-8.0", "net-9.0", "net-7.0"], MonikersOf("v8/zoned.md"));
            Assert.Equal(["net-8.0", "net-9.0"], MonikersOf("v8/blank.md"));
            Assert.Null(MonikersOf("plain.md"));
            Assert.Null(MonikersOf("broken/x.md"));

            // The raw model of a page carries its monikers, for the templates
            var rawModel = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(Path.Combine(_outputFolder, "v8", "zoned.raw.json")));
            Assert.Equal(["net-8.0", "net-9.0", "net-7.0"], rawModel["monikers"].Select(t => (string)t));

            // The TOC entries carry them too, and the page of a dropped zone under a
            // covered folder is not blank: the map still covers it
            var toc = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(Path.Combine(_outputFolder, "toc.raw.json")));
            var items = toc["items"].Children().ToList();
            Assert.Equal(["net-8.0", "net-9.0"], items[0]["monikers"].Select(t => (string)t));
            Assert.Equal(["net-8.0", "net-9.0"], items[1]["monikers"].Select(t => (string)t));
            Assert.Equal(["net-7.0"], items[2]["monikers"].Select(t => (string)t));
            Assert.Null(items[3]["monikers"]);
            Assert.DoesNotContain(Listener.Items, i => i.Code == WarningCodes.Build.BlankTocPage);

            // The ranges of the map that don't evaluate are reported: an undefined moniker
            // and a range that resolves to no moniker
            Assert.Contains(Listener.Items, i => i.Code == "undefined-moniker" && i.Message.Contains("not-a-moniker"));
            Assert.Contains(Listener.Items, i => i.Code == WarningCodes.Build.EmptyMonikerRange && i.Message.Contains("**/outside/**"));

            // Without a moniker definition, the map is ignored — reported once — and the
            // pages carry no monikers
            Listener.Items.Clear();
            Directory.Delete(_outputFolder, recursive: true);
            parameters[0].MonikerDefinition = null;
            using (var builderWithoutDefinition = new DocumentBuilder(LoadAssemblies(), []))
            {
                builderWithoutDefinition.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);
            }
            Assert.Contains(Listener.Items, i => i.Code == WarningCodes.Build.MonikerRangeWithoutDefinition);
            var manifestWithoutDefinition = JsonUtility.Deserialize<Manifest>(Path.Combine(_outputFolder, "manifest.json"));
            Assert.All(manifestWithoutDefinition.Files, file => Assert.Null(file.Monikers));
        }
        finally
        {
            CleanUp();
        }
    }

    [Fact]
    public void TestBuildRoutesTheOutputPathsOfFilesBySourceFolder()
    {
        CreateFile("conceptual.html.primary.tmpl", "<html><body>{{{conceptual}}}</body></html>", _templateFolder);

        // A page links its siblings under the routed folder: the links must follow the
        // routing, and a page no route matches stays where it is
        var files = new FileCollection(Directory.GetCurrentDirectory());
        files.Add(DocumentType.Article, [CreateFile("v1/a.md", """
            # A routed page

            [B](b.md) and [C](sub/c.md).
            """, _inputFolder)], _inputFolder, ".");
        files.Add(DocumentType.Article, [CreateFile("v1/b.md", "# B", _inputFolder)], _inputFolder, ".");
        files.Add(DocumentType.Article, [CreateFile("v1/sub/c.md", "# C", _inputFolder)], _inputFolder, ".");
        files.Add(DocumentType.Article, [CreateFile("plain.md", "# A page no route matches", _inputFolder)], _inputFolder, ".");

        var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder);

        var parameters = new List<DocumentBuildParameters>
        {
            new()
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = settings,
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
                Routes = [new($"{_inputFolder}/v1/", "docs/")],
            },
        };

        using var builder = new DocumentBuilder(LoadAssemblies(), []);
        builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

        // The routed pages are written under the destination folder, at the path they have
        // below the source one, and the page out of the route stays at its own path
        Assert.True(File.Exists(Path.Combine(_outputFolder, "docs", "a.html")), "docs/a.html is missing");
        Assert.True(File.Exists(Path.Combine(_outputFolder, "docs", "b.html")), "docs/b.html is missing");
        Assert.True(File.Exists(Path.Combine(_outputFolder, "docs", "sub", "c.html")), "docs/sub/c.html is missing");
        Assert.True(File.Exists(Path.Combine(_outputFolder, "plain.html")), "plain.html is missing");
        Assert.False(Directory.Exists(Path.Combine(_outputFolder, "v1")), "v1/ is published unrouted");

        // The links of a routed page resolve inside the routed tree
        var html = File.ReadAllText(Path.Combine(_outputFolder, "docs", "a.html"));
        Assert.Contains("""<a href="b.html">""", html);
        Assert.Contains("""<a href="sub/c.html">""", html);

        // The manifest records the routed output next to the source path
        var manifest = JsonUtility.Deserialize<Manifest>(Path.Combine(_outputFolder, "manifest.json"));
        var entry = Assert.Single(manifest.Files, f => f.SourceRelativePath.Replace('\\', '/').EndsWith("v1/a.md"));
        Assert.Equal("docs/a.html", entry.Output[".html"].RelativePath.ToNormalizedPath());
        var unrouted = Assert.Single(manifest.Files, f => f.SourceRelativePath.Replace('\\', '/').EndsWith("plain.md"));
        Assert.Equal("plain.html", unrouted.Output[".html"].RelativePath.ToNormalizedPath());
    }

    [Fact]
    public void TestBuildFoldsTheGroupsWithDisjointFileSetsIntoOneRound()
    {
        CreateFile("conceptual.html.primary.tmpl", "<html><head><title>{{{title}}}</title></head><body>{{{conceptual}}}</body></html>", _templateFolder);

        // Two version groups with disjoint file sets, built in one round: both define the
        // same uid, and each page resolves it to the page of its own group; a page of one
        // group links a page of the other, and a uid only the default group defines
        // resolves to it, as it does in builds that run one round per group
        var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder);
        var parameters = new List<DocumentBuildParameters>
        {
            CreateGroupParameters("v1", @default: true,
            [
                ("a.md", """
                    ---
                    uid: Shared
                    title: The v1 page
                    ---
                    Defines the uid of v1.
                    """),
                ("only-v1.md", """
                    ---
                    uid: OnlyV1
                    title: Only in v1
                    ---
                    Defines a uid only v1 has.
                    """),
                ("x.md", """
                    # A page of v1

                    [The shared page](xref:Shared), [the v2 page](../v2/b.md) and [the page only v1 has](xref:OnlyV1).
                    """),
            ]),
            CreateGroupParameters("v2", @default: false,
            [
                ("a.md", """
                    ---
                    uid: Shared
                    title: The v2 page
                    ---
                    Defines the uid of v2.
                    """),
                ("b.md", "# A page of v2"),
                ("y.md", """
                    # A page of v2

                    [The shared page](xref:Shared) and [the page only v1 has](xref:OnlyV1).
                    """),
            ]),
        };

        using var builder = new DocumentBuilder(LoadAssemblies(), []);
        builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

        // The pages of each group are published under its own folder
        Assert.True(File.Exists(Path.Combine(_outputFolder, "v1", "a.html")), "v1/a.html is missing");
        Assert.True(File.Exists(Path.Combine(_outputFolder, "v2", "a.html")), "v2/a.html is missing");

        // The same uid resolves to the page of the group that references it, and a uid
        // only the default group defines resolves to it
        var x = File.ReadAllText(Path.Combine(_outputFolder, "v1", "x.html"));
        Assert.Contains("""<a class="xref" href="a.html">""", x);
        Assert.Contains("""<a class="xref" href="only-v1.html">""", x);
        var y = File.ReadAllText(Path.Combine(_outputFolder, "v2", "y.html"));
        Assert.Contains("""<a class="xref" href="a.html">""", y);
        Assert.Contains("""<a class="xref" href="../v1/only-v1.html">""", y);

        // A link to a page of the other group resolves, as the groups build together
        Assert.Contains("""<a href="../v2/b.html">""", x);

        // The manifest carries the group of each page, and its output under the group's
        // folder
        var manifest = JsonUtility.Deserialize<Manifest>(Path.Combine(_outputFolder, "manifest.json"));
        var shared = manifest.Files.Where(f => Path.GetFileName(f.SourceRelativePath) == "a.md").ToList();
        Assert.Equal(2, shared.Count);
        Assert.Contains(shared, f => f.Version == "v1" && f.Group == "v1" && f.Output[".html"].RelativePath == "v1/a.html");
        Assert.Contains(shared, f => f.Version == "v2" && f.Group == "v2" && f.Output[".html"].RelativePath == "v2/a.html");
        Assert.Contains(manifest.Groups, g => g.Name == "v1" && g.XRefmap == "v1.xrefmap.yml");
        Assert.Contains(manifest.Groups, g => g.Name == "v2" && g.XRefmap == "v2.xrefmap.yml");

        // Each group keeps the xref map of its own uids
        var v1Map = File.ReadAllText(Path.Combine(_outputFolder, "v1.xrefmap.yml"));
        Assert.Contains("v1/a.html", v1Map);
        Assert.DoesNotContain("v2/a.html", v1Map);
        var v2Map = File.ReadAllText(Path.Combine(_outputFolder, "v2.xrefmap.yml"));
        Assert.Contains("v2/a.html", v2Map);
        Assert.DoesNotContain("v1/a.html", v2Map);

        DocumentBuildParameters CreateGroupParameters(string group, bool @default, (string file, string content)[] markdownFiles)
        {
            var files = new FileCollection(Directory.GetCurrentDirectory());
            files.Add(DocumentType.Article, [.. markdownFiles.Select(f => CreateFile($"{group}/{f.file}", f.content, _inputFolder))], Path.Combine(_inputFolder, group), ".");
            return new DocumentBuildParameters
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = settings,
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
                VersionName = group,
                VersionDir = group,
                GroupInfo = new GroupInfo { Name = group, Destination = group, Default = @default },
            };
        }
    }

    [Fact]
    public void TestBuildMergesTheVersionsOfAPageRoutedToOnePath()
    {
        Init();
        try
        {
            CreateFile("conceptual.html.primary.tmpl", "<html><head><title>{{{title}}}</title></head><body>{{{conceptual}}}</body></html>", _templateFolder);

            // Two version folders route to one output folder: the pages at one path, with
            // exclusive monikers, merge into one page — the content of each version in its
            // own moniker zone
            var files = new FileCollection(Directory.GetCurrentDirectory());
            files.Add(DocumentType.Article, [CreateFile("toc.yml", """
            - href: v1/a.md
            - href: v2/a.md
            - href: plain.md
            """, _inputFolder)], _inputFolder, ".");
            files.Add(DocumentType.Article, [CreateFile("v1/a.md", """
            ---
            title: The page
            ---
            For net-7.0.
            """, _inputFolder)], _inputFolder, ".");
            files.Add(DocumentType.Article, [CreateFile("v1/b.md", "# Also for net-7.0", _inputFolder)], _inputFolder, ".");
            files.Add(DocumentType.Article, [CreateFile("v2/a.md", """
            ---
            title: The page
            ---
            For net-8.0 and later, linking [the other page](b.md).
            """, _inputFolder)], _inputFolder, ".");
            files.Add(DocumentType.Article, [CreateFile("v2/b.md", "# Also for net-8.0 and later", _inputFolder)], _inputFolder, ".");
            files.Add(DocumentType.Article, [CreateFile("plain.md", "# A page no route matches", _inputFolder)], _inputFolder, ".");

            var definition = new MonikerDefinition
            {
                Monikers =
                [
                    new Moniker { MonikerName = "net-7.0", ProductName = ".NET", Order = 70 },
                new Moniker { MonikerName = "net-8.0", ProductName = ".NET", Order = 80 },
                new Moniker { MonikerName = "net-9.0", ProductName = ".NET", Order = 90 },
            ],
            };
            var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder) { RawModelExportSettings = { Export = true } };

            var parameters = new List<DocumentBuildParameters>
        {
            new()
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = settings,
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
                MonikerDefinition = definition,
                MonikerRange =
                [
                    new("**/v1/**", "net-7.0"),
                    new("**/v2/**", ">= net-8.0"),
                ],
                Routes =
                [
                    new($"{_inputFolder}/v1/", "docs/"),
                    new($"{_inputFolder}/v2/", "docs/"),
                ],
            },
        };

            using var builder = new DocumentBuilder(LoadAssemblies(), []);
            builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

            // One page is written at the shared path, with the content of each version in its
            // own moniker zone
            Assert.True(File.Exists(Path.Combine(_outputFolder, "docs", "a.html")), "docs/a.html is missing");
            var page = File.ReadAllText(Path.Combine(_outputFolder, "docs", "a.html"));
            Assert.Contains("""<div class="monikerRange" data-moniker="net-7.0">""", page);
            Assert.Contains("""<div class="monikerRange" data-moniker="net-8.0 net-9.0">""", page);
            Assert.Contains("For net-7.0.", page);
            Assert.Contains("For net-8.0 and later", page);

            // The link of the merged content resolves from the file it was written in
            Assert.Contains("""<a href="b.html">""", page);

            // The raw model of the page carries the union of the monikers of its versions
            var rawModel = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(Path.Combine(_outputFolder, "docs", "a.raw.json")));
            Assert.Equal(["net-7.0", "net-8.0", "net-9.0"], rawModel["monikers"].Select(t => (string)t));

            // The manifest records one page at the shared path, covering the union, with no
            // duplicate output
            var manifest = JsonUtility.Deserialize<Manifest>(Path.Combine(_outputFolder, "manifest.json"));
            var merged = manifest.Files.Where(f => f.Output.Values.Any(o => o.RelativePath == "docs/a.html")).ToList();
            var entry = Assert.Single(merged);
            Assert.Equal(["net-7.0", "net-8.0", "net-9.0"], entry.Monikers);
            Assert.DoesNotContain(Listener.Items, i => i.Code == WarningCodes.Build.DuplicateOutputFiles);

            // The TOC entries that link the merged files resolve to the one page, and carry
            // the monikers it covers
            var toc = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(Path.Combine(_outputFolder, "toc.raw.json")));
            var items = toc["items"].Children().ToList();
            Assert.All(items.Take(2), item => Assert.Equal(["net-7.0", "net-8.0", "net-9.0"], item["monikers"].Select(t => (string)t)));
            Assert.Null(items[2]["monikers"]);
        }
        finally
        {
            CleanUp();
        }
    }

    [Fact]
    public void TestBuildReportsPagesRoutedToOnePathWithOverlappingMonikersAsDuplicates()
    {
        Init();
        try
        {
            CreateFile("conceptual.html.primary.tmpl", "<html><head><title>{{{title}}}</title></head><body>{{{conceptual}}}</body></html>", _templateFolder);

            // Two version folders route to one output folder, but their ranges overlap: both
            // pages apply to net-8.0, so they are duplicates, not versions of one page
            var files = new FileCollection(Directory.GetCurrentDirectory());
            files.Add(DocumentType.Article, [CreateFile("v1/a.md", "# One page", _inputFolder)], _inputFolder, ".");
            files.Add(DocumentType.Article, [CreateFile("v2/a.md", "# Another page", _inputFolder)], _inputFolder, ".");

            var definition = new MonikerDefinition
            {
                Monikers =
                [
                    new Moniker { MonikerName = "net-7.0", ProductName = ".NET", Order = 70 },
                new Moniker { MonikerName = "net-8.0", ProductName = ".NET", Order = 80 },
                new Moniker { MonikerName = "net-9.0", ProductName = ".NET", Order = 90 },
            ],
            };

            var parameters = new List<DocumentBuildParameters>
        {
            new()
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = new ApplyTemplateSettings(_inputFolder, _outputFolder),
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
                MonikerDefinition = definition,
                MonikerRange =
                [
                    new("**/v1/**", ">= net-7.0"),
                    new("**/v2/**", ">= net-8.0"),
                ],
                Routes =
                [
                    new($"{_inputFolder}/v1/", "docs/"),
                    new($"{_inputFolder}/v2/", "docs/"),
                ],
            },
        };

            using var builder = new DocumentBuilder(LoadAssemblies(), []);
            builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

            // The pages are not merged: the duplicate output is reported, as files collected
            // into the same dest are
            Assert.Contains(Listener.Items, i => i.Code == WarningCodes.Build.DuplicateOutputFiles);
            var page = File.ReadAllText(Path.Combine(_outputFolder, "docs", "a.html"));
            Assert.DoesNotContain("monikerRange", page);
        }
        finally
        {
            CleanUp();
        }
    }

    [Fact]
    public void TestBuildCarriesTheVersionsOfAUidMergedAtOnePath()
    {
        Init();
        try
        {
            CreateFile("conceptual.html.primary.tmpl", "<html><head><title>{{{title}}}</title></head><body>{{{conceptual}}}</body></html>", _templateFolder);

            // The versions of a page, routed to one path, define the same uid: the uid
            // belongs to the merged page, covers the union of their monikers, and a
            // reference to it opens the page
            var files = new FileCollection(Directory.GetCurrentDirectory());
            files.Add(DocumentType.Article, [CreateFile("v1/a.md", """
                ---
                uid: A
                title: The page
                ---
                For net-7.0.
                """, _inputFolder)], _inputFolder, ".");
            files.Add(DocumentType.Article, [CreateFile("v2/a.md", """
                ---
                uid: A
                title: The page
                ---
                For net-8.0 and later.
                """, _inputFolder)], _inputFolder, ".");
            files.Add(DocumentType.Article, [CreateFile("plain.md", """
                # A page that references the uid

                [The page](xref:A).
                """, _inputFolder)], _inputFolder, ".");

            var definition = new MonikerDefinition
            {
                Monikers =
                [
                    new Moniker { MonikerName = "net-7.0", ProductName = ".NET", Order = 70 },
                    new Moniker { MonikerName = "net-8.0", ProductName = ".NET", Order = 80 },
                    new Moniker { MonikerName = "net-9.0", ProductName = ".NET", Order = 90 },
                ],
            };
            var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder);

            var parameters = new List<DocumentBuildParameters>
            {
                new()
                {
                    Files = files,
                    OutputBaseDir = Path.GetFullPath(_outputFolder),
                    ApplyTemplateSettings = settings,
                    TemplateManager = new TemplateManager([_templateFolder], null, null),
                    MaxParallelism = 2,
                    MonikerDefinition = definition,
                    MonikerRange =
                    [
                        new("**/v1/**", "net-7.0"),
                        new("**/v2/**", ">= net-8.0"),
                    ],
                    Routes =
                    [
                        new($"{_inputFolder}/v1/", "docs/"),
                        new($"{_inputFolder}/v2/", "docs/"),
                    ],
                },
            };

            using var builder = new DocumentBuilder(LoadAssemblies(), []);
            builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

            // The uid resolves to the merged page
            var plain = File.ReadAllText(Path.Combine(_outputFolder, "plain.html"));
            Assert.Contains("""<a class="xref" href="docs/a.html">""", plain);

            // The uid covers the union of the monikers of the page's versions, and no
            // duplicate is reported: the versions are one uid
            var map = File.ReadAllText(Path.Combine(_outputFolder, "xrefmap.yml"));
            Assert.Contains("docs/a.html", map);
            Assert.Contains("monikers:", map);
            Assert.Contains("net-7.0", map);
            Assert.Contains("net-9.0", map);
            Assert.DoesNotContain(Listener.Items, i => i.Code == WarningCodes.Build.DuplicateUids);
        }
        finally
        {
            CleanUp();
        }
    }

    [Fact]
    public void TestBuildErrorsOnAUidDefinedByVersionPagesAtDifferentPaths()
    {
        CreateFile("conceptual.html.primary.tmpl", "<html><head><title>{{{title}}}</title></head><body>{{{conceptual}}}</body></html>", _templateFolder);

        // The versions of a page stay at their own paths and define the same uid: a
        // reference to the uid couldn't tell which page to open — an error, unless the
        // pages publish at one path and merge, or build in different groups
        var files = new FileCollection(Directory.GetCurrentDirectory());
        files.Add(DocumentType.Article, [CreateFile("v1/a.md", """
            ---
            uid: A
            title: One page
            ---
            For net-7.0.
            """, _inputFolder)], _inputFolder, ".");
        files.Add(DocumentType.Article, [CreateFile("v2/a.md", """
            ---
            uid: A
            title: Another page
            ---
            For net-8.0 and later.
            """, _inputFolder)], _inputFolder, ".");

        var definition = new MonikerDefinition
        {
            Monikers =
            [
                new Moniker { MonikerName = "net-7.0", ProductName = ".NET", Order = 70 },
                new Moniker { MonikerName = "net-8.0", ProductName = ".NET", Order = 80 },
            ],
        };

        var parameters = new List<DocumentBuildParameters>
        {
            new()
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = new ApplyTemplateSettings(_inputFolder, _outputFolder),
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
                MonikerDefinition = definition,
                MonikerRange =
                [
                    new("**/v1/**", "net-7.0"),
                    new("**/v2/**", ">= net-8.0"),
                ],
            },
        };

        using var builder = new DocumentBuilder(LoadAssemblies(), []);
        var exception = Assert.Throws<DocumentException>(
            () => builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken));
        Assert.Contains("Uid(A)", exception.Message);
        Assert.Contains("different paths", exception.Message);
    }

    [Fact]
    public void TestGroupsWithAFallbackFolderBuildOneRoundPerGroup()
    {
        CreateFile("conceptual.html.primary.tmpl", "{{{conceptual}}}", _templateFolder);

        // Two locale groups with disjoint file sets. The Japanese one takes the page it
        // doesn't translate from the folder of the default locale, whose mapping is marked
        // as its fallback. The build keeps a round per group: the pages link to each other,
        // and a page of the German group still can't link to a page of the Japanese one
        var settings = new ApplyTemplateSettings(_inputFolder, _outputFolder);
        var japaneseFiles = new FileCollection(Directory.GetCurrentDirectory());
        japaneseFiles.Add(
            DocumentType.Article,
            [CreateFile("ja/index.md", "# Home\n\n[Guide](guide/intro.md)", _inputFolder)],
            Path.Combine(_inputFolder, "ja"),
            ".");
        japaneseFiles.Add(
            DocumentType.Article,
            [CreateFile("en/guide/intro.md", "# Intro\n\nNot translated. Back to [Home](../index.md).", _inputFolder)],
            Path.Combine(_inputFolder, "en"),
            ".");
        var germanFiles = new FileCollection(Directory.GetCurrentDirectory());
        germanFiles.Add(
            DocumentType.Article,
            [CreateFile("de/index.md", "# Start\n\n[The Japanese home](../ja/index.md)", _inputFolder)],
            Path.Combine(_inputFolder, "de"),
            ".");
        var parameters = new List<DocumentBuildParameters>
        {
            CreateGroupParameters("de", @default: true, germanFiles, []),
            CreateGroupParameters("ja", @default: false, japaneseFiles, [Path.GetFullPath(Path.Combine(_inputFolder, "en"))]),
        };

        using var builder = new DocumentBuilder(LoadAssemblies(), []);
        Init();
        try
        {
            builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);

            // The links between the folders of the Japanese group resolve
            var invalidLinks = Listener.Items.Where(item => item.Code == WarningCodes.Build.InvalidFileLink).Select(item => item.Message).ToList();
            Assert.DoesNotContain(invalidLinks, message => message.Contains("ja/guide/intro.md") || message.Contains("en/index.md"));
            Assert.Contains("""<a href="guide/intro.html">Guide</a>""", File.ReadAllText(Path.Combine(_outputFolder, "ja", "index.html")));
            Assert.Contains("""<a href="../index.html">Home</a>""", File.ReadAllText(Path.Combine(_outputFolder, "ja", "guide", "intro.html")));

            // The groups didn't build together: a page of the German group can't link to a page of the Japanese one
            Assert.Contains(invalidLinks, message => message.Contains("/ja/index.md"));
            Assert.True(File.Exists(Path.Combine(_outputFolder, "de", "index.html")), "de/index.html is missing");
        }
        finally
        {
            CleanUp();
        }

        DocumentBuildParameters CreateGroupParameters(string group, bool @default, FileCollection files, List<string> fallbackSourceFolders)
        {
            return new DocumentBuildParameters
            {
                Files = files,
                OutputBaseDir = Path.GetFullPath(_outputFolder),
                ApplyTemplateSettings = settings,
                TemplateManager = new TemplateManager([_templateFolder], null, null),
                MaxParallelism = 2,
                VersionName = group,
                VersionDir = group,
                GroupInfo = new GroupInfo { Name = group, Destination = group, Default = @default },
                FallbackSourceFolders = fallbackSourceFolders,
            };
        }
    }

    private static void AssertPageList(string path, string[] expectedPages)
    {
        Assert.True(File.Exists(path), $"The page list {path} does not exist.");
        var pages = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(path))["pages"].Select(t => (string)t);
        Assert.Equal(expectedPages.OrderBy(p => p), pages.OrderBy(p => p));
    }

    [Fact]
    public void TestBuild()
    {
        #region Prepare test data
        var resourceFile = Path.GetFileName(typeof(DocumentBuilderTest).Assembly.Location);

        CreateFile("conceptual.html.primary.tmpl", "{{{conceptual}}}", _templateFolder);

        var tocFile = CreateFile("toc.md",
            [
                "# [test1](test.md#bookmark)",
                "## [test2](test/test.md)",
                "## [GitHub](GitHub.md?shouldBeAbbreviated=true#test)",
                "# Api",
                "## [Console](@System.Console)",
                "## [ConsoleColor](xref:System.ConsoleColor)",
            ],
            _inputFolder);
        var conceptualFile = CreateFile("test.md",
            [
                "---",
                "uid: XRef1",
                "a: b",
                "b:",
                "  c: e",
                "---",
                "<!-- I'm comment -->",
                "<!-- I'm not title-->",
                "<!-- Raw title is in the line below -->",
                "# Hello World",
                "Test XRef: @XRef1",
                "Test link: [link text](test/test.md)",
                "Test link: [link text 2](../" + resourceFile + ")",
                "Test link style xref: [link text 3](xref:XRef2 \"title\")",
                "Test link style xref with anchor: [link text 4](xref:XRef2#anchor \"title\")",
                "Test encoded link style xref with anchor: [link text 5](xref:%58%52%65%66%32#anchor \"title\")",
                "Test invalid link style xref with anchor: [link text 6](xref:invalid#anchor \"title\")",
                "Test autolink style xref: <xref:XRef2>",
                "Test autolink style xref with anchor: <xref:XRef2#anchor>",
                "Test encoded autolink style xref with anchor: <xref:%58%52%65%66%32#anchor>",
                "Test invalid autolink style xref with anchor: <xref:invalid#anchor>",
                "Test short xref: @XRef2",
                "Test xref with query string: <xref href=\"XRef2?text=Foo%3CT%3E&it=remain\"/>",
                "Test xref with query and bookmark carried to output: <xref href=\"XRef2?view=query#bookmark\"/>",
                "Test invalid xref with query string: <xref href=\"invalid?alt=Foo%3CT%3E\"/>",
                "Test xref with attribute: <xref href=\"XRef2\" text=\"Foo&lt;T&gt;\"/>",
                "Test xref with attribute: <xref href=\"XRef2\" name=\"Foo&lt;T&gt;\"/>",
                "Test invalid xref with attribute: <xref href=\"invalid\" alt=\"Foo&lt;T&gt;\"/>",
                "Test invalid xref with attribute: <xref href=\"invalid\" fullname=\"Foo&lt;T&gt;\"/>",
                "Test external xref with absolute URL and anchor: @str",
                "Test invalid autolink xref: <xref:?displayProperty=fullName>",
                "Test href generator: [GitHub](GitHub.md?shouldBeAbbreviated=true#test)",
                "Test href generator: [Git](Git.md?shouldBeAbbreviated=true#test)",
                "<p>",
                "test",
            ],
            _inputFolder);
        var conceptualFile2 = CreateFile("test/test.md",
            [
                "---",
                "uid: XRef2",
                "a: b",
                "b:",
                "  c: e",
                "---",
                "# Hello World",
                "Test XRef: @XRef2",
                "Test link: [link text](../test.md)",
                "<p>",
                "test",
            ],
            _inputFolder);
        var conceptualFile3 = CreateFile("check-xrefmap.md",
            [
                "---",
                "uid: XRef1",
                "a: b",
                "b:",
                "  c: e",
                "---",
                "# Hello World",
                "Test xrefmap with duplicate uid in different files: XRef1 should be recorded with file check-xrefmap.md"
            ],
            _inputFolder);
        var conceptualFile4 = CreateFile("test/verify-xrefmap.md",
            [
                "---",
                "uid: XRef2",
                "a: b",
                "b:",
                "  c: e",
                "---",
                "# Hello World",
                "Test xrefmap with duplicate uid in different files: XRef2 should be recorded with file test/test.md"
            ],
            _inputFolder);

        FileCollection files = new(Directory.GetCurrentDirectory());
        files.Add(DocumentType.Article, new[] { tocFile, conceptualFile, conceptualFile2, conceptualFile3, conceptualFile4 });
        files.Add(DocumentType.Article, new[] { "TestData/System.Console.csyml", "TestData/System.ConsoleColor.csyml" }, "TestData/", null);
        files.Add(DocumentType.Resource, new[] { resourceFile });
        #endregion

        Init();
        try
        {
            var applyTemplateSettings = new ApplyTemplateSettings(_inputFolder, _outputFolder);
            applyTemplateSettings.RawModelExportSettings.Export = true;
            applyTemplateSettings.HrefGenerator = new AbbrHrefGenerator();

            BuildDocument(
                files,
                new Dictionary<string, object>
                {
                    ["meta"] = "Hello world!",
                },
                applyTemplateSettings: applyTemplateSettings,
                templateFolder: _templateFolder);

            {
                // check toc.
                Assert.True(File.Exists(Path.Combine(_outputFolder, Path.ChangeExtension(tocFile, RawModelFileExtension))));
                var model = JsonUtility.Deserialize<TocItemViewModel>(Path.Combine(_outputFolder, Path.ChangeExtension(tocFile, RawModelFileExtension))).Items;
                Assert.NotNull(model);
                Assert.Equal("test1", model[0].Name);
                Assert.Equal("test.html#bookmark", model[0].Href);
                Assert.NotNull(model[0].Items);
                Assert.Equal("test2", model[0].Items[0].Name);
                Assert.Equal("test/test.html", model[0].Items[0].Href);
                Assert.Equal("GitHub", model[0].Items[1].Name);
                Assert.Equal("GH.md?isAbbreviated=true&shouldBeAbbreviated=true#test", model[0].Items[1].Href);
                Assert.Equal("Api", model[1].Name);
                Assert.Null(model[1].Href);
                Assert.NotNull(model[1].Items);
                Assert.Equal("Console", model[1].Items[0].Name);
                Assert.Equal("../System.Console.csyml", model[1].Items[0].Href);
                Assert.Equal("ConsoleColor", model[1].Items[1].Name);
                Assert.Equal("../System.ConsoleColor.csyml", model[1].Items[1].Href);
            }

            {
                // check conceptual.
                var conceptualOutputPath = Path.Combine(_outputFolder, Path.ChangeExtension(conceptualFile, ".html"));
                Assert.True(File.Exists(conceptualOutputPath));
                Assert.True(File.Exists(Path.Combine(_outputFolder, Path.ChangeExtension(conceptualFile, RawModelFileExtension))));
                var model = JsonUtility.Deserialize<Dictionary<string, object>>(Path.Combine(_outputFolder, Path.ChangeExtension(conceptualFile, RawModelFileExtension)));
                Assert.Equal(
                    $"<h1 id=\"hello-world\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"10\">Hello World</h1>",
                    model["rawTitle"]);
                Assert.Equal(
                    string.Join(
                        "\n",
                        "<!-- I'm comment -->",
                        "<!-- I'm not title-->",
                        "<!-- Raw title is in the line below -->",
                        "",
                        $"<p sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"11\">Test XRef: <xref href=\"XRef1\" data-throw-if-not-resolved=\"False\" data-raw-source=\"@XRef1\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"11\"></xref>",
                        $"Test link: <a href=\"~/{_inputFolder}/test/test.md\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"12\">link text</a>",
                        $"Test link: <a href=\"~/{resourceFile}\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"13\">link text 2</a>",
                        $"Test link style xref: <a href=\"xref:XRef2\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"14\" title=\"title\">link text 3</a>",
                        $"Test link style xref with anchor: <a href=\"xref:XRef2#anchor\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"15\" title=\"title\">link text 4</a>",
                        $"Test encoded link style xref with anchor: <a href=\"xref:%58%52%65%66%32#anchor\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"16\" title=\"title\">link text 5</a>",
                        $"Test invalid link style xref with anchor: <a href=\"xref:invalid#anchor\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"17\" title=\"title\">link text 6</a>",
                        $"Test autolink style xref: <xref href=\"XRef2\" data-throw-if-not-resolved=\"True\" data-raw-source=\"&lt;xref:XRef2&gt;\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"18\"></xref>",
                        $"Test autolink style xref with anchor: <xref href=\"XRef2#anchor\" data-throw-if-not-resolved=\"True\" data-raw-source=\"&lt;xref:XRef2#anchor&gt;\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"19\"></xref>",
                        $"Test encoded autolink style xref with anchor: <xref href=\"%58%52%65%66%32#anchor\" data-throw-if-not-resolved=\"True\" data-raw-source=\"&lt;xref:%58%52%65%66%32#anchor&gt;\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"20\"></xref>",
                        $"Test invalid autolink style xref with anchor: <xref href=\"invalid#anchor\" data-throw-if-not-resolved=\"True\" data-raw-source=\"&lt;xref:invalid#anchor&gt;\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"21\"></xref>",
                        $"Test short xref: <xref href=\"XRef2\" data-throw-if-not-resolved=\"False\" data-raw-source=\"@XRef2\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"22\"></xref>",
                        "Test xref with query string: <xref href=\"XRef2?text=Foo%3CT%3E&it=remain\"></xref>",
                        "Test xref with query and bookmark carried to output: <xref href=\"XRef2?view=query#bookmark\"></xref>",
                        "Test invalid xref with query string: <xref href=\"invalid?alt=Foo%3CT%3E\"></xref>",
                        "Test xref with attribute: <xref href=\"XRef2\" text=\"Foo&lt;T&gt;\"></xref>",
                        "Test xref with attribute: <xref href=\"XRef2\" name=\"Foo&lt;T&gt;\"></xref>",
                        "Test invalid xref with attribute: <xref href=\"invalid\" alt=\"Foo&lt;T&gt;\"></xref>",
                        "Test invalid xref with attribute: <xref href=\"invalid\" fullname=\"Foo&lt;T&gt;\"></xref>",
                        $"Test external xref with absolute URL and anchor: <xref href=\"str\" data-throw-if-not-resolved=\"False\" data-raw-source=\"@str\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"30\"></xref>",
                        $"Test invalid autolink xref: <xref href=\"?displayProperty=fullName\" data-throw-if-not-resolved=\"True\" data-raw-source=\"&lt;xref:?displayProperty=fullName&gt;\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"31\"></xref>",
                        $"Test href generator: <a href=\"GitHub.md?shouldBeAbbreviated=true#test\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"32\">GitHub</a>",
                        $"Test href generator: <a href=\"Git.md?shouldBeAbbreviated=true#test\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"33\">Git</a></p>",
                        "<p>",
                        "test",
                        "</p>"),
                    model["conceptual"]);
                Assert.Equal(
                    string.Join(
                        "\n",
                        "<!-- I'm comment -->",
                        "<!-- I'm not title-->",
                        "<!-- Raw title is in the line below -->",
                        "",
                        "<p>Test XRef: <a class=\"xref\" href=\"check-xrefmap.html\">Hello World</a>",
                        "Test link: <a href=\"test/test.html\">link text</a>",
                        "Test link: <a href=\"../Docfx.Build.Tests.dll\">link text 2</a>",
                        "Test link style xref: <a class=\"xref\" href=\"test/test.html\" title=\"title\">link text 3</a>",
                        "Test link style xref with anchor: <a class=\"xref\" href=\"test/test.html#anchor\" title=\"title\">link text 4</a>",
                        "Test encoded link style xref with anchor: <a class=\"xref\" href=\"test/test.html#anchor\" title=\"title\">link text 5</a>",
                        "Test invalid link style xref with anchor: <a href=\"xref:invalid#anchor\" title=\"title\">link text 6</a>",
                        "Test autolink style xref: <a class=\"xref\" href=\"test/test.html\">Hello World</a>",
                        "Test autolink style xref with anchor: <a class=\"xref\" href=\"test/test.html#anchor\">Hello World</a>",
                        "Test encoded autolink style xref with anchor: <a class=\"xref\" href=\"test/test.html#anchor\">Hello World</a>",
                        "Test invalid autolink style xref with anchor: &lt;xref:invalid#anchor&gt;",
                        "Test short xref: <a class=\"xref\" href=\"test/test.html\">Hello World</a>",
                        "Test xref with query string: <a class=\"xref\" href=\"test/test.html?it=remain\">Foo&lt;T&gt;</a>",
                        "Test xref with query and bookmark carried to output: <a class=\"xref\" href=\"test/test.html?view=query#bookmark\">Hello World</a>",
                        "Test invalid xref with query string: <span class=\"xref\">Foo&lt;T&gt;</span>",
                        "Test xref with attribute: <a class=\"xref\" href=\"test/test.html\">Foo&lt;T&gt;</a>",
                        "Test xref with attribute: <a class=\"xref\" href=\"test/test.html\">Foo&lt;T&gt;</a>",
                        "Test invalid xref with attribute: <span class=\"xref\">Foo&lt;T&gt;</span>",
                        "Test invalid xref with attribute: <span class=\"xref\">Foo&lt;T&gt;</span>",
                        "Test external xref with absolute URL and anchor: <a class=\"xref\" href=\"https://docs.python.org/3.5/library/stdtypes.html#str\">str</a>",
                        "Test invalid autolink xref: &lt;xref:?displayProperty=fullName&gt;",
                        "Test href generator: <a href=\"GH.md?isAbbreviated=true&shouldBeAbbreviated=true#test\">GitHub</a>",
                        "Test href generator: <a href=\"Git.md?shouldBeAbbreviated=true#test\">Git</a></p>",
                        "<p>",
                        "test",
                        "</p>"),
                    File.ReadAllText(conceptualOutputPath));
                Assert.Equal("Conceptual", model["type"]);
                Assert.Equal("Hello world!", model["meta"]);
                Assert.Equal("b", model["a"]);
            }

            {
                // check mref.
                Assert.True(File.Exists(Path.Combine(_outputFolder, Path.ChangeExtension("System.Console.csyml", RawModelFileExtension))));
                Assert.True(File.Exists(Path.Combine(_outputFolder, Path.ChangeExtension("System.ConsoleColor.csyml", RawModelFileExtension))));
            }

            {
                // check resource.
                Assert.True(File.Exists(Path.Combine(_outputFolder, resourceFile)));
                Assert.True(File.Exists(Path.Combine(_outputFolder, resourceFile + RawModelFileExtension)));
                var meta = JsonUtility.Deserialize<Dictionary<string, object>>(Path.Combine(_outputFolder, resourceFile + RawModelFileExtension));
                Assert.Single(meta);
                Assert.False(meta.ContainsKey("meta"));
            }

            {
                // check xrefmap
                Assert.True(File.Exists(Path.Combine(_outputFolder, "xrefmap.yml")));
                var xrefMap = YamlUtility.Deserialize<XRefMap>(Path.Combine(_outputFolder, "xrefmap.yml"));
                Assert.Equal(71, xrefMap.References.Count);

                var xref1 = xrefMap.References.Where(xref => xref.Uid.Equals("XRef1")).ToList();
                Assert.Single(xref1);
                Assert.Equal(Path.ChangeExtension(conceptualFile3, "html").ToNormalizedPath(), xref1[0]?.Href);

                var xref2 = xrefMap.References.Where(xref => xref.Uid.Equals("XRef2")).ToList();
                Assert.Single(xref2);
                Assert.Equal(Path.ChangeExtension(conceptualFile2, "html").ToNormalizedPath(), xref2[0]?.Href);
            }
        }
        finally
        {
            CleanUp();
        }
    }

    [Fact]
    public void TestBuildConceptualWithTemplateShouldSucceed()
    {
        CreateFile("conceptual.html.js", @"
exports.transform = function (model){
  return JSON.stringify(model, null, '  ');
};
exports.xref = null;
", _templateFolder);
        CreateFile("toc.tmpl.js", @"
exports.getOptions = function (){
    return {
        isShared: true
    };
};
", _templateFolder);
        CreateFile("conceptual.html.tmpl", "{{.}}", _templateFolder);
        var conceptualFile = CreateFile("test.md",
            [
                "---",
                "uid: XRef1",
                "---",
                "# Hello World",
                "Test link: [link text](test/test.md)",
                "test",
            ],
            _inputFolder);
        var conceptualFile2 = CreateFile("test/test.md",
            [
                "---",
                "uid: XRef2",
                "---",
                "test",
            ],
            _inputFolder);
        var tocFile = CreateFile("toc.md",
            [
                "#[Test](test.md)"
            ],
            _inputFolder);
        var tocFile2 = CreateFile("test/toc.md",
            [
                "#[Test](test.md)"
            ],
            _inputFolder);
        FileCollection files = new(Directory.GetCurrentDirectory());
        files.Add(DocumentType.Article, new[] { conceptualFile, conceptualFile2, tocFile, tocFile2 });
        BuildDocument(
            files,
            new Dictionary<string, object>
            {
                ["meta"] = "Hello world!",
            },
            templateFolder: _templateFolder);

        {
            // check toc.
            Assert.True(File.Exists(Path.Combine(_outputFolder, Path.ChangeExtension(tocFile, RawModelFileExtension))));
            var model = JsonUtility.Deserialize<Dictionary<string, object>>(Path.Combine(_outputFolder, Path.ChangeExtension(tocFile, RawModelFileExtension)));
            var expected = new Dictionary<string, object>
            {
                ["_tocPath"] = $"{_inputFolder}/toc",
                ["_rel"] = "../",
                ["_path"] = $"{_inputFolder}/toc",
                ["_key"] = $"{_inputFolder}/toc.md",
                ["_tocRel"] = "toc",
                ["_tocKey"] = $"~/{_inputFolder}/toc.md",
                ["items"] = new object[]
                {
                    new {
                        name = "Test",
                        href = "test.html",
                        topicHref = "test.html"
                    }
                },
                ["__global"] = new
                {
                    _shared = new Dictionary<string, object>
                    {
                        [$"~/{_inputFolder}/toc.md"] = new Dictionary<string, object>
                        {
                            ["_tocPath"] = $"{_inputFolder}/toc",
                            ["_rel"] = "../",
                            ["_path"] = $"{_inputFolder}/toc",
                            ["_key"] = $"{_inputFolder}/toc.md",
                            ["_tocRel"] = "toc",
                            ["_tocKey"] = $"~/{_inputFolder}/toc.md",
                            ["items"] = new object[]
                            {
                                new {
                                    name = "Test",
                                    href = "test.html",
                                    topicHref = "test.html"
                                }
                            },
                            ["meta"] = "Hello world!",
                        },
                        [$"~/{_inputFolder}/test/toc.md"] = new Dictionary<string, object>
                        {
                            ["_tocPath"] = $"{_inputFolder}/test/toc",
                            ["_rel"] = "../../",
                            ["_path"] = $"{_inputFolder}/test/toc",
                            ["_key"] = $"{_inputFolder}/test/toc.md",
                            ["_tocRel"] = "toc",
                            ["_tocKey"] = $"~/{_inputFolder}/test/toc.md",
                            ["items"] = new object[]
                            {
                                new {
                                    name = "Test",
                                    href = "test.html",
                                    topicHref = "test.html"
                                }
                            },
                            ["meta"] = "Hello world!",
                        }
                    }
                },
                ["meta"] = "Hello world!",
            };
            AssertMetadataEqual(expected, model);
        }

        {
            // check conceptual.
            var conceptualOutputPath = Path.Combine(_outputFolder, Path.ChangeExtension(conceptualFile, ".html"));
            Assert.True(File.Exists(conceptualOutputPath));
            Assert.True(File.Exists(Path.Combine(_outputFolder, Path.ChangeExtension(conceptualFile, RawModelFileExtension))));
            var model = JsonUtility.Deserialize<Dictionary<string, object>>(Path.Combine(_outputFolder, Path.ChangeExtension(conceptualFile, RawModelFileExtension)));
            var expected = new Dictionary<string, object>
            {
                ["_tocPath"] = $"{_inputFolder}/toc",
                ["_rel"] = "../",
                ["_path"] = $"{_inputFolder}/test.html",
                ["_key"] = $"{_inputFolder}/test.md",
                ["_tocRel"] = "toc",
                ["_tocKey"] = $"~/{_inputFolder}/toc.md",
                ["_systemKeys"] = new[] {
                    "conceptual",
                    "type",
                    "source",
                    "path",
                    "documentation",
                    "title",
                    "rawTitle",
                    "wordCount"
                },
                ["conceptual"] = $"\n<p sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"5\">Test link: <a href=\"~/{_inputFolder}/test/test.md\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"5\">link text</a>\ntest</p>\n",
                ["type"] = "Conceptual",
                ["source"] = model["source"], // reuse model's source, not testing this
                ["documentation"] = model["source"],
                ["path"] = $"{_inputFolder}/test.md",
                ["meta"] = "Hello world!",
                ["title"] = "Hello World",
                ["rawTitle"] = $"<h1 id=\"hello-world\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"4\">Hello World</h1>",
                ["uid"] = "XRef1",
                ["wordCount"] = 5,
                ["__global"] = new
                {
                    _shared = new Dictionary<string, object>
                    {
                        [$"~/{_inputFolder}/toc.md"] = new Dictionary<string, object>
                        {
                            ["_tocPath"] = $"{_inputFolder}/toc",
                            ["_rel"] = "../",
                            ["_path"] = $"{_inputFolder}/toc",
                            ["_key"] = $"{_inputFolder}/toc.md",
                            ["_tocRel"] = "toc",
                            ["_tocKey"] = $"~/{_inputFolder}/toc.md",
                            ["items"] = new object[]
                            {
                                new {
                                    name = "Test",
                                    href = "test.html",
                                    topicHref = "test.html"
                                }
                            },
                            ["meta"] = "Hello world!",
                        },
                        [$"~/{_inputFolder}/test/toc.md"] = new Dictionary<string, object>
                        {
                            ["_tocPath"] = $"{_inputFolder}/test/toc",
                            ["_rel"] = "../../",
                            ["_path"] = $"{_inputFolder}/test/toc",
                            ["_key"] = $"{_inputFolder}/test/toc.md",
                            ["_tocRel"] = "toc",
                            ["_tocKey"] = $"~/{_inputFolder}/test/toc.md",
                            ["items"] = new object[]
                            {
                                new {
                                    name = "Test",
                                    href = "test.html",
                                    topicHref = "test.html"
                                }
                            },
                            ["meta"] = "Hello world!",
                        }
                    }
                }
            };
            AssertMetadataEqual(expected, model);
        }
    }

    [Fact]
    public void TestBuildWithInvalidPath()
    {
        #region Prepare test data
        var resourceFile = Path.GetFileName(typeof(DocumentBuilderTest).Assembly.Location);
        var resourceMetaFile = resourceFile + ".meta";

        CreateFile("conceptual.html.primary.tmpl", "{{{conceptual}}}", _templateFolder);

        var tocFile = CreateFile("toc.md",
            [
                "# [test1](test.md)",
                "## [test2](test/test.md)",
            ],
            _inputFolder);
        var conceptualFile = CreateFile("test.md",
            [
                "# Hello World",
                "Test link: [link 1](test/test.md)",
                "Test link: [link 2](http://www.microsoft.com)",
                "Test link: [link 3](a%20b%20c.md)",
                "Test link: [link 4](c:\\a.md)",
                "Test link: [link 5](\\a.md)",
                "Test link: [link 6](urn:a.md)",
                "Test link: [link 7](bad urn:a.md)",
                "Test link: [link 8](test/test.md#top)",
                "Test link: [link 9](a.md#top)",
                "Test link: [link 10](#top)",
            ],
            _inputFolder);
        var conceptualFile2 = CreateFile("test/test.md",
            [
                "# Hello World",
                "Test link: [link 1](../test.md)",
            ],
            _inputFolder);

        FileCollection files = new(Directory.GetCurrentDirectory());
        files.Add(DocumentType.Article, new[] { tocFile, conceptualFile, conceptualFile2 });
        #endregion

        try
        {
            BuildDocument(
                files,
                new Dictionary<string, object>
                {
                    ["meta"] = "Hello world!",
                },
                templateFolder: _templateFolder);

            {
                // check toc.
                Assert.True(File.Exists(Path.Combine(_outputFolder, Path.ChangeExtension(tocFile, RawModelFileExtension))));
                var model = JsonUtility.Deserialize<TocItemViewModel>(Path.Combine(_outputFolder, Path.ChangeExtension(tocFile, RawModelFileExtension))).Items;
                Assert.NotNull(model);
                Assert.Equal("test1", model[0].Name);
                Assert.Equal("test.html", model[0].Href);
                Assert.NotNull(model[0].Items);
                Assert.Equal("test2", model[0].Items[0].Name);
                Assert.Equal("test/test.html", model[0].Items[0].Href);
            }

            {
                // check conceptual.
                var conceptualOutputPath = Path.Combine(_outputFolder, Path.ChangeExtension(conceptualFile, ".html"));
                Assert.True(File.Exists(conceptualOutputPath));
                Assert.True(File.Exists(Path.Combine(_outputFolder, Path.ChangeExtension(conceptualFile, RawModelFileExtension))));
                var model = JsonUtility.Deserialize<Dictionary<string, object>>(Path.Combine(_outputFolder, Path.ChangeExtension(conceptualFile, RawModelFileExtension)));
                Assert.Equal(
                    $"<h1 id=\"hello-world\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"1\">Hello World</h1>",
                    model["rawTitle"]);
                Assert.Equal(
                    string.Join(
                        "\n",
                        "",
                        $"<p sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"2\">Test link: <a href=\"~/{_inputFolder}/test/test.md\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"2\">link 1</a>",
                        $"Test link: <a href=\"http://www.microsoft.com\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"3\">link 2</a>",
                        $"Test link: <a href=\"a%20b%20c.md\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"4\">link 3</a>",
                        $"Test link: <a href=\"c:%5Ca.md\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"5\">link 4</a>",
                        $"Test link: <a href=\"%5Ca.md\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"6\">link 5</a>",
                        $"Test link: <a href=\"urn:a.md\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"7\">link 6</a>",
                        "Test link: [link 7](bad urn:a.md)",
                        $"Test link: <a href=\"~/{_inputFolder}/test/test.md#top\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"9\">link 8</a>",
                        $"Test link: <a href=\"a.md#top\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"10\">link 9</a>",
                        $"Test link: <a href=\"#top\" sourcefile=\"{_inputFolder}/test.md\" sourcestartlinenumber=\"11\">link 10</a></p>",
                        ""),
                    model["conceptual"].ToString().Replace("\r", ""));
                Assert.Equal(
                    string.Join(
                        "\n",
                        "",
                        "<p>Test link: <a href=\"test/test.html\">link 1</a>",
                        "Test link: <a href=\"http://www.microsoft.com\">link 2</a>",
                        "Test link: <a href=\"a%20b%20c.md\">link 3</a>",
                        "Test link: <a href=\"c:%5Ca.md\">link 4</a>",
                        "Test link: <a href=\"%5Ca.md\">link 5</a>",
                        "Test link: <a href=\"urn:a.md\">link 6</a>",
                        "Test link: [link 7](bad urn:a.md)",
                        "Test link: <a href=\"test/test.html#top\">link 8</a>",
                        "Test link: <a href=\"a.md#top\">link 9</a>",
                        "Test link: <a href=\"#top\">link 10</a></p>",
                        ""),
                    File.ReadAllText(conceptualOutputPath));
                Assert.Equal("Conceptual", model["type"]);
                Assert.Equal("Hello world!", model["meta"]);
            }
        }
        finally
        {
        }
    }

    [Fact]
    public void TestBuildKeepsQueryAndFragmentOfSrc()
    {
        #region Prepare test data
        var resourceFile = Path.GetFileName(typeof(DocumentBuilderTest).Assembly.Location);

        CreateFile("conceptual.html.primary.tmpl", "{{{conceptual}}}", _templateFolder);

        var conceptualFile = CreateFile("test.md",
            [
                "# Hello World",
                "Test image: ![image 1](../" + resourceFile + "#gh-dark-mode-only)",
                "Test image: ![image 2](../" + resourceFile + "?v=2#gh-dark-mode-only)",
                "Test video: <video src=\"../" + resourceFile + "#t=10\"></video>",
                "Test link: [link](../" + resourceFile + "#page=5)",
            ],
            _inputFolder);

        FileCollection files = new(Directory.GetCurrentDirectory());
        files.Add(DocumentType.Article, new[] { conceptualFile });
        files.Add(DocumentType.Resource, new[] { resourceFile });
        #endregion

        BuildDocument(files, new Dictionary<string, object>(), templateFolder: _templateFolder);

        var conceptualOutputPath = Path.Combine(_outputFolder, Path.ChangeExtension(conceptualFile, ".html"));
        Assert.Equal(
            string.Join(
                "\n",
                "",
                $"<p>Test image: <img src=\"../{resourceFile}#gh-dark-mode-only\" alt=\"image 1\">",
                $"Test image: <img src=\"../{resourceFile}?v=2#gh-dark-mode-only\" alt=\"image 2\">",
                $"Test video: <video src=\"../{resourceFile}#t=10\"></video>",
                $"Test link: <a href=\"../{resourceFile}#page=5\">link</a></p>",
                ""),
            File.ReadAllText(conceptualOutputPath));
    }

    [Fact]
    public void TestBuildWithInvalidPathWithTokenAndMapping()
    {
        #region Prepare test data
        CreateFile("conceptual.html.primary.tmpl", "{{{conceptual}}}", _templateFolder);

        var conceptualFile = CreateFile("a/a.md",
            [
                "[link a](invalid-a.md)",
                "[link b](../b/invalid-b.md)",
                "[!include[](../b/token.md)]",
            ],
            _inputFolder);
        var tokenFile = CreateFile("b/token.md",
            [
                "[link a](../a/invalid-a.md)",
                "[link b](invalid-b.md)",
            ],
            _inputFolder);

        FileCollection files = new(Directory.GetCurrentDirectory());
        files.Add(DocumentType.Article, new[] { conceptualFile }, Path.Combine(_inputFolder, "a"), ".");
        #endregion

        BuildDocument(
            files,
            [],
            templateFolder: _templateFolder);

        {
            // check conceptual.
            var conceptualOutputPath = Path.Combine(_outputFolder, "a.html");
            Assert.True(File.Exists(conceptualOutputPath));
            Assert.True(File.Exists(Path.Combine(_outputFolder, Path.ChangeExtension("a.md", RawModelFileExtension))));
            Assert.Equal(
                string.Join(
                    "\n",
                    "<p><a href=\"invalid-a.md\">link a</a>",
                    "<a href=\"../b/invalid-b.md\">link b</a></p>",
                    "<p><a href=\"invalid-a.md\">link a</a>",
                    "<a href=\"../b/invalid-b.md\">link b</a></p>", ""),
                File.ReadAllText(conceptualOutputPath));
        }
    }

    private class FakeResponseHandler : DelegatingHandler
    {
        private readonly Dictionary<Uri, HttpResponseMessage> _fakeResponses = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (_fakeResponses.TryGetValue(request.RequestUri, out HttpResponseMessage response))
            {
                return Task.FromResult(response);
            }
            else
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request });
            }
        }
    }

    [Fact]
    public void TestBuildWithMultipleVersion()
    {
        #region Prepare test data
        var conceptualFile = CreateFile("a.md", "*test*", _inputFolder);
        var conceptualFileWithFileMapping = CreateFile("b.md", "output to `sub` folder", _inputFolder);
        var versionDir = "v0.1";
        var subDir = "sub";

        FileCollection files = new(Directory.GetCurrentDirectory());
        files.Add(DocumentType.Article, new[] { conceptualFile }, _inputFolder, ".");
        files.Add(DocumentType.Article, new[] { conceptualFileWithFileMapping }, _inputFolder, subDir);
        #endregion

        BuildDocument(
            files,
            [],
            templateFolder: _templateFolder,
            versionDir: versionDir);

        var conceptualOutputPath = Path.Combine(_outputFolder, versionDir, Path.ChangeExtension("a.md", RawModelFileExtension));
        Assert.True(File.Exists(conceptualOutputPath));
        var conceptualWithFileMappingOutputPath = Path.Combine(_outputFolder, versionDir, subDir, Path.ChangeExtension("b.md", RawModelFileExtension));
        Assert.True(File.Exists(conceptualWithFileMappingOutputPath));
    }

    [Fact]
    public void TestLinkToAFileFromAFallbackFolder()
    {
        // The folder of a locale takes the pages that it doesn't translate from the folder of the
        // default locale, whose mapping is marked as the fallback
        var toc = CreateFile("ja/toc.yml",
        [
            "- name: Home",
            "  href: index.md",
            "- name: Guide",
            "  href: guide/intro.md",
        ], _inputFolder);
        var home = CreateFile("ja/index.md",
        [
            "# Home",
            "",
            "[Guide](guide/intro.md)",
            "![logo](images/logo.png)",
        ], _inputFolder);
        var guide = CreateFile("en/guide/intro.md",
        [
            "# Guide",
            "",
            "Not translated. Back to [Home](../index.md).",
        ], _inputFolder);
        var image = CreateFile("en/images/logo.png", string.Empty, _inputFolder);

        var files = new FileCollection(Directory.GetCurrentDirectory());
        files.Add(DocumentType.Article, [toc, home], _inputFolder + "/ja", ".");
        files.Add(DocumentType.Article, [guide], _inputFolder + "/en", ".");
        files.Add(DocumentType.Resource, [image], _inputFolder + "/en", ".");

        CreateFile("conceptual.html.primary.tmpl", "{{{conceptual}}}", _templateFolder);
        Init();
        try
        {
            BuildDocument(files, [], templateFolder: _templateFolder, fallbackSourceFolder: _inputFolder + "/en");

            // The links are resolved to the files that the other folder is generated to
            Assert.DoesNotContain(Listener.Items, item => item.Code == WarningCodes.Build.InvalidFileLink);
            var homeHtml = File.ReadAllText(Path.Combine(_outputFolder, "index.html"));
            Assert.Contains("""<a href="guide/intro.html">Guide</a>""", homeHtml);
            Assert.Contains("""<img src="images/logo.png" alt="logo">""", homeHtml);
            Assert.True(File.Exists(Path.Combine(_outputFolder, "images/logo.png")));

            // ...and a page of that folder links back to the translated page
            Assert.Contains("""<a href="../index.html">Home</a>""", File.ReadAllText(Path.Combine(_outputFolder, "guide/intro.html")));

            var model = JsonUtility.Deserialize<TocItemViewModel>(Path.Combine(_outputFolder, "toc.raw.json"));
            Assert.Equal("index.html", model.Items[0].Href);
            Assert.Equal("guide/intro.html", model.Items[1].Href);
        }
        finally
        {
            CleanUp();
        }
    }

    [Fact]
    public void TestIncludeATocFromAFallbackFolder()
    {
        // A locale includes the tables of contents of the API reference, which it doesn't translate
        var toc = CreateFile("ja/toc.yml",
        [
            "- name: API",
            "  tocHref: api/toc.yml",
            "- name: Reference",
            "  href: reference/",
            "- name: Articles",
            "  href: articles/toc.yml",
        ], _inputFolder);
        var apiToc = CreateFile("en/api/toc.yml", ["- name: Intro", "  href: intro.md"], _inputFolder);
        var intro = CreateFile("en/api/intro.md", "# Intro", _inputFolder);
        var referenceToc = CreateFile("en/reference/toc.yml", ["- name: Index", "  href: index.md"], _inputFolder);
        var referenceIndex = CreateFile("en/reference/index.md", "# Reference", _inputFolder);
        var articlesToc = CreateFile("en/articles/toc.yml", ["- name: Article", "  href: article.md"], _inputFolder);
        var article = CreateFile("en/articles/article.md", "# Article", _inputFolder);

        var files = new FileCollection(Directory.GetCurrentDirectory());
        files.Add(DocumentType.Article, [toc], _inputFolder + "/ja", ".");
        files.Add(DocumentType.Article, [apiToc, intro, referenceToc, referenceIndex, articlesToc, article], _inputFolder + "/en", ".");

        CreateFile("conceptual.html.primary.tmpl", "{{{conceptual}}}", _templateFolder);
        Init();
        try
        {
            BuildDocument(files, [], templateFolder: _templateFolder, fallbackSourceFolder: _inputFolder + "/en");

            Assert.DoesNotContain(Listener.Items, item => item.Code is WarningCodes.Build.InvalidFileLink or WarningCodes.Build.InvalidTocInclude);
            var model = JsonUtility.Deserialize<TocItemViewModel>(Path.Combine(_outputFolder, "toc.raw.json"));

            // ...by tocHref, by a folder and by a TOC file: the pages of the other folder are linked
            Assert.Equal("api/intro.html", model.Items[0].TopicHref);
            Assert.Equal("reference/index.html", model.Items[1].TopicHref);
            Assert.Equal("articles/article.html", model.Items[2].Items[0].TopicHref);
        }
        finally
        {
            CleanUp();
        }
    }

    [Fact]
    public void TestLinkToAFileFromAnotherFolderIsNotResolvedWithoutTheFallbackMarker()
    {
        // Two folders that only share a destination are not fallbacks of each other: a link is
        // resolved from the folder of the file only, as before
        var home = CreateFile("ja/index.md",
        [
            "# Home",
            "",
            "[Guide](guide/intro.md)",
        ], _inputFolder);
        var guide = CreateFile("en/guide/intro.md",
        [
            "# Guide",
            "",
            "Back to [Home](../index.md).",
        ], _inputFolder);

        var files = new FileCollection(Directory.GetCurrentDirectory());
        files.Add(DocumentType.Article, [home], _inputFolder + "/ja", ".");
        files.Add(DocumentType.Article, [guide], _inputFolder + "/en", ".");

        CreateFile("conceptual.html.primary.tmpl", "{{{conceptual}}}", _templateFolder);
        Init();
        try
        {
            BuildDocument(files, [], templateFolder: _templateFolder);

            Assert.Contains(Listener.Items, item => item.Code == WarningCodes.Build.InvalidFileLink && item.Message.Contains("ja/guide/intro.md"));
            Assert.Contains(Listener.Items, item => item.Code == WarningCodes.Build.InvalidFileLink && item.Message.Contains("en/index.md"));
            Assert.Contains("""<a href="guide/intro.md">Guide</a>""", File.ReadAllText(Path.Combine(_outputFolder, "index.html")));
            Assert.Contains("""<a href="../index.md">Home</a>""", File.ReadAllText(Path.Combine(_outputFolder, "guide/intro.html")));
        }
        finally
        {
            CleanUp();
        }
    }

    [Fact]
    public void TestLinkToTheOutputLocationOfAnotherDestinationIsNotResolved()
    {
        // A link refers to a source file. The destination of a mapping with another destination names
        // an output location, which stays InvalidFileLink, as the documentation describes in
        // "Links to mapped resources"
        var home = CreateFile("index.md",
        [
            "# Home",
            "",
            $"![By source path](~/{_inputFolder}/screenshots/logo.png)",
            "![By output location](~/assets/images/logo.png)",
        ], _inputFolder);
        var image = CreateFile("screenshots/logo.png", string.Empty, _inputFolder);

        var files = new FileCollection(Directory.GetCurrentDirectory());
        files.Add(DocumentType.Article, [home], null, null);
        files.Add(DocumentType.Resource, [image], _inputFolder + "/screenshots", "assets/images");

        CreateFile("conceptual.html.primary.tmpl", "{{{conceptual}}}", _templateFolder);
        Init();
        try
        {
            BuildDocument(files, [], templateFolder: _templateFolder);

            Assert.Contains(Listener.Items, item => item.Code == WarningCodes.Build.InvalidFileLink && item.Message.Contains("~/assets/images/logo.png"));
            Assert.DoesNotContain(Listener.Items, item => item.Code == WarningCodes.Build.InvalidFileLink && item.Message.Contains("screenshots/logo.png") && !item.Message.Contains("assets"));
            Assert.True(File.Exists(Path.Combine(_outputFolder, "assets/images/logo.png")));
        }
        finally
        {
            CleanUp();
        }
    }

    private static void AssertMetadataEqual(object expected, object actual)
    {
        var expectedJObject = JObject.FromObject(expected);
        var actualJObject = JObject.FromObject(actual);
        var equal = JObject.DeepEquals(expectedJObject, actualJObject);
        Assert.True(equal, $"Expected: {expectedJObject.ToJsonString()};{Environment.NewLine}Actual: {actualJObject.ToJsonString()}.");
    }

    private void BuildDocument(
        FileCollection files,
        Dictionary<string, object> metadata = null,
        ApplyTemplateSettings applyTemplateSettings = null,
        string templateFolder = null,
        string versionDir = null,
        string fallbackSourceFolder = null)
    {
        using var builder = new DocumentBuilder(LoadAssemblies(), []);
        if (applyTemplateSettings == null)
        {
            applyTemplateSettings = new ApplyTemplateSettings(_inputFolder, _outputFolder);
            applyTemplateSettings.RawModelExportSettings.Export = true;
        }
        var parameters = new DocumentBuildParameters
        {
            Files = files,
            OutputBaseDir = Path.Combine(Directory.GetCurrentDirectory(), _outputFolder),
            ApplyTemplateSettings = applyTemplateSettings,
            Metadata = metadata?.ToImmutableDictionary(),
            TemplateManager = new TemplateManager([_templateFolder], null, null),
            TemplateDir = templateFolder,
            VersionDir = versionDir,
            XRefMaps = ["TestData/xrefmap.yml"],
            FallbackSourceFolders = fallbackSourceFolder == null ? [] : [Path.GetFullPath(fallbackSourceFolder)],
        };
        builder.Build(parameters);
    }

    private static IEnumerable<Assembly> LoadAssemblies()
    {
        yield return typeof(ManagedReferenceDocumentProcessor).Assembly;
        yield return typeof(DocumentBuilderTest).Assembly;
    }

    private void Init()
    {
        Listener = new();
        Logger.RegisterListener(Listener);
    }

    private void CleanUp()
    {
        Logger.UnregisterListener(Listener);
        Listener = null;
    }

    public class AbbrHrefGenerator : ICustomHrefGenerator
    {
        public string GenerateHref(IFileLinkInfo href)
        {
            var result = href.Href;
            if (result.Contains("GitHub"))
            {
                result = result.Replace("GitHub", "GH") + "?isAbbreviated=true";
            }
            return result;
        }
    }
}
