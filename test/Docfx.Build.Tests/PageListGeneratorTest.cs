// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using Docfx.Build.ManagedReference;
using Docfx.Common;
using Docfx.Plugins;
using Docfx.Tests.Common;
using Xunit;

namespace Docfx.Build.Engine.Tests;

[Collection("docfx STA")]
public class PageListGeneratorTest : TestBase
{
    private readonly string _inputFolder;
    private readonly string _outputFolder;
    private readonly string _templateFolder;

    public PageListGeneratorTest()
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

    [Fact]
    public void TestPageListsNestThePagesOfAGroupIntoEachFolderAboveItsOutputFolder()
    {
        // arrange
        var destinations = Destinations(("en", "docs/v1/en"));
        var pagesByGroup = PagesByGroup(("en", ["guide.html", "advanced/x.html"]));

        // act
        var pageLists = PageListGenerator.CollectPageLists(destinations, pagesByGroup);

        // assert: the pages relative to the output folder of the group, and relative to
        // each folder above it, with every segment below that folder
        Assert.Equal(["advanced/x.html", "guide.html"], pageLists["docs/v1/en"].Order());
        Assert.Equal(["en/advanced/x.html", "en/guide.html"], pageLists["docs/v1"].Order());
        Assert.Equal(["v1/en/advanced/x.html", "v1/en/guide.html"], pageLists["docs"].Order());

        // The output root is not a folder above: its page list is the one of the files
        // that belong to no group
        Assert.False(pageLists.ContainsKey(string.Empty));
    }

    [Fact]
    public void TestGroupsBuiltIntoOneOutputFolderShareTheirPageList()
    {
        // arrange: a fallback folder maps the pages of the default locale into the folder
        // of another one
        var destinations = Destinations(("en", "ja"), ("ja", "ja"));
        var pagesByGroup = PagesByGroup(("en", ["index.html", "only-en.html"]), ("ja", ["index.html"]));

        // act
        var pageLists = PageListGenerator.CollectPageLists(destinations, pagesByGroup);

        // assert
        Assert.Equal(["index.html", "only-en.html"], pageLists["ja"].Order());
    }

    [Fact]
    public void TestFoldersAboveTheOutputFolderOfAGroupBuiltWithoutPagesGetAList()
    {
        // arrange: the Japanese locale is built without pages
        var destinations = Destinations(("en", "v1/en"), ("ja", "v1/ja"));
        var pagesByGroup = PagesByGroup(("en", ["index.html"]));

        // act: the list of the version folder exists, so that the pages the group used to
        // have are dropped from it
        var pageLists = PageListGenerator.CollectPageLists(destinations, pagesByGroup);

        // assert
        Assert.Equal(["en/index.html"], pageLists["v1"].Order());
        Assert.False(pageLists.ContainsKey("v1/ja"));
    }

    [Fact]
    public void TestAGroupWithoutPagesGivesTheOutputRootNoPageList()
    {
        // arrange: a group without pages is built into the output root
        var destinations = Destinations(("en", "v1/en"), ("additional", ""));
        var pagesByGroup = PagesByGroup(("en", ["index.html"]), ("additional", []));

        // act
        var pageLists = PageListGenerator.CollectPageLists(destinations, pagesByGroup);

        // assert: a build without pages outside its groups keeps the page list of the
        // output root another build wrote
        Assert.False(pageLists.ContainsKey(string.Empty));
        Assert.Equal(["en/index.html"], pageLists["v1"].Order());
    }

    [Fact]
    public void TestSharedPageListKeepsThePagesOfTheGroupsOfOtherBuilds()
    {
        // arrange: the list a build of the English locale wrote into the version folder,
        // and the pages of the groups of this build, the English and the Japanese locales
        var existing = new[] { "index.html", "en/index.html", "en/old.html", "fr/index.html" };

        // act: this build owns the output folders v1/en and v1/ja below the folder v1
        var merged = PageListGenerator.MergeSharedPages(
            existing,
            ["en/", "ja/"],
            ["en/index.html", "ja/index.html", "ja/new.html"]);

        // assert: the pages of the groups of this build are replaced, the others are kept
        Assert.Equal(["en/index.html", "fr/index.html", "index.html", "ja/index.html", "ja/new.html"], merged.Order());
    }

    [Fact]
    public void TestBuildKeepsThePagesTheGroupsOfOtherBuildsWroteIntoASharedFolder()
    {
        CreateFile("conceptual.html.primary.tmpl", "{{{conceptual}}}", _templateFolder);

        // One build per locale into the same output folder, like an orchestration that
        // builds each locale on its own: the locales share the folder of their version
        CreateFile("v1/en/index.md", "# English home", _inputFolder);
        CreateFile("v1/en/only-en.md", "# Only in English", _inputFolder);
        CreateFile("v1/ja/index.md", "# Japanese home", _inputFolder);
        CreateFile("v1/ja/old.md", "# To be removed", _inputFolder);
        Build(("en", "v1/en", false));
        Build(("ja", "v1/ja", false));

        // The page list of the version folder holds the pages of both builds
        AssertPageList(Path.Combine(_outputFolder, "v1", "pages.json"), ["en/index.html", "en/only-en.html", "ja/index.html", "ja/old.html"]);
        AssertPageList(Path.Combine(_outputFolder, "v1", "en", "pages.json"), ["index.html", "only-en.html"]);
        AssertPageList(Path.Combine(_outputFolder, "v1", "ja", "pages.json"), ["index.html", "old.html"]);

        // Building a locale again replaces only its own pages in the shared list
        File.Delete(Path.Combine(_inputFolder, "v1", "ja", "old.md"));
        CreateFile("v1/ja/new.md", "# Added", _inputFolder);
        Build(("ja", "v1/ja", false));

        AssertPageList(Path.Combine(_outputFolder, "v1", "pages.json"), ["en/index.html", "en/only-en.html", "ja/index.html", "ja/new.html"]);
        AssertPageList(Path.Combine(_outputFolder, "v1", "ja", "pages.json"), ["index.html", "new.html"]);
    }

    [Fact]
    public void TestBuildReportsAGroupThatGeneratedNoPage()
    {
        CreateFile("conceptual.html.primary.tmpl", "{{{conceptual}}}", _templateFolder);

        // The Japanese locale is built, but generates no page: its only file is a resource
        CreateFile("v1/en/index.md", "# English home", _inputFolder);
        CreateFile("v1/en/only-en.md", "# Only in English", _inputFolder);
        CreateFile("v1/ja/logo.png", "\u0089PNG", _inputFolder);

        using var listener = new TestLoggerListener();
        Logger.RegisterListener(listener);
        try
        {
            Build(("en", "v1/en", true), ("ja", "v1/ja", false));
        }
        finally
        {
            Logger.UnregisterListener(listener);
        }

        // The locale is reported as missing every page of the default group
        var suggestion = Assert.Single(listener.Items, item => item.Code == SuggestionCodes.Versioning.MissingPages);
        Assert.Contains("group 'ja'", suggestion.Message);
        Assert.Contains("index.html", suggestion.Message);
        Assert.Contains("only-en.html", suggestion.Message);

        // Its page list is written, empty, so that the selectors don't serve stale pages
        AssertPageList(Path.Combine(_outputFolder, "v1", "ja", "pages.json"), []);
        AssertPageList(Path.Combine(_outputFolder, "v1", "pages.json"), ["en/index.html", "en/only-en.html"]);
    }

    [Fact]
    public void TestBuildWritesAnEmptyPageListWhenAGroupNoLongerHasPages()
    {
        CreateFile("conceptual.html.primary.tmpl", "{{{conceptual}}}", _templateFolder);

        CreateFile("v1/en/index.md", "# English home", _inputFolder);
        CreateFile("v1/ja/index.md", "# Japanese home", _inputFolder);
        CreateFile("v1/ja/old.md", "# To be removed", _inputFolder);
        Build(("en", "v1/en", true), ("ja", "v1/ja", false));
        AssertPageList(Path.Combine(_outputFolder, "v1", "ja", "pages.json"), ["index.html", "old.html"]);

        // The Japanese locale loses its pages on the next build: only a resource is left.
        // A group built into the output root without pages takes part in the build, and
        // another build wrote the page list of the output root
        File.Delete(Path.Combine(_inputFolder, "v1", "ja", "index.md"));
        File.Delete(Path.Combine(_inputFolder, "v1", "ja", "old.md"));
        CreateFile("v1/ja/logo.png", "\u0089PNG", _inputFolder);
        Directory.CreateDirectory(_outputFolder);
        File.WriteAllText(Path.Combine(_outputFolder, "pages.json"), """{"pages":["index.html"]}""");

        Build(("en", "v1/en", true), ("ja", "v1/ja", false), ("additional", "", false));

        // The page lists of the locale hold none of its pages of the previous build
        AssertPageList(Path.Combine(_outputFolder, "v1", "ja", "pages.json"), []);
        AssertPageList(Path.Combine(_outputFolder, "v1", "pages.json"), ["en/index.html"]);

        // The page list of the output root is the one the other build wrote
        Assert.Equal(["index.html"], Newtonsoft.Json.Linq.JArray.Parse(
            Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(Path.Combine(_outputFolder, "pages.json")))["pages"].ToString()).Select(t => (string)t));
    }

    [Fact]
    public void TestGroupsWhoseDestinationsNameTheSameFolderShareTheirPageList()
    {
        CreateFile("conceptual.html.primary.tmpl", "{{{conceptual}}}", _templateFolder);

        // The destinations name folders in more than one way: `.` and no destination both
        // name the output root, `./fr` and `fr/` the same folder below it
        CreateFile("v1/en/index.md", "# English home", _inputFolder);
        CreateFile("v1/en/only-en.md", "# Only in English", _inputFolder);
        CreateFile("v1/additional/extra.md", "# Additional docs", _inputFolder);
        CreateFile("v1/fr/index.md", "# French home", _inputFolder);
        CreateFile("v1/france/only-fr.md", "# Only in French", _inputFolder);

        Build(("en", ".", true), ("additional", string.Empty, false), ("fr", "./fr", false), ("france", "fr/", false));

        // The page list of the output root holds the pages of both groups built into it,
        // instead of the list of one overwriting the list of the other
        AssertPageList(Path.Combine(_outputFolder, "pages.json"), ["extra.html", "index.html", "only-en.html"]);

        // The same for the folder the two French groups are built into
        AssertPageList(Path.Combine(_outputFolder, "fr", "pages.json"), ["index.html", "only-fr.html"]);

        // Each folder has one page list
        Assert.Equal(
            new[] { Path.Combine("fr", "pages.json"), "pages.json" },
            Directory.GetFiles(_outputFolder, "pages.json", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(_outputFolder, path))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase));
    }

    private static Dictionary<string, string> Destinations(params (string Group, string Destination)[] groups)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (group, destination) in groups)
        {
            result[group] = destination;
        }
        return result;
    }

    private static Dictionary<string, HashSet<string>> PagesByGroup(params (string Group, string[] Pages)[] groups)
    {
        var result = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (group, pages) in groups)
        {
            result[group] = [.. pages];
        }
        return result;
    }

    /// <summary>
    /// Builds one docset per group into the same output folder, with the files of the
    /// folder <c>v1/&lt;group&gt;</c> of the input, or none when the folder has no file.
    /// </summary>
    private void Build(params (string Group, string Destination, bool Default)[] groups)
    {
        var parameters = groups.Select(group => new DocumentBuildParameters
        {
            Files = Files(group.Group),
            OutputBaseDir = Path.GetFullPath(_outputFolder),
            ApplyTemplateSettings = new ApplyTemplateSettings(_inputFolder, _outputFolder),
            TemplateManager = new TemplateManager([_templateFolder], null, null),
            MaxParallelism = 2,
            VersionName = group.Group,
            VersionDir = group.Destination,
            GroupInfo = new GroupInfo { Name = group.Group, Destination = group.Destination, Default = group.Default },
        }).ToList();

        using var builder = new DocumentBuilder(LoadAssemblies(), []);
        builder.Build(parameters, Path.GetFullPath(_outputFolder), TestContext.Current.CancellationToken);
    }

    private FileCollection Files(string group)
    {
        var files = new FileCollection(Directory.GetCurrentDirectory());
        var folder = Path.Combine(_inputFolder, "v1", group);
        if (Directory.Exists(folder))
        {
            var groupFiles = Directory.GetFiles(folder);
            files.Add(DocumentType.Article, [.. groupFiles.Where(IsMarkdown)], folder, ".");

            // The other files are resources, which generate no page
            files.Add(DocumentType.Resource, [.. groupFiles.Where(file => !IsMarkdown(file))]);
        }
        return files;
    }

    private static bool IsMarkdown(string file) => file.EndsWith(".md", StringComparison.OrdinalIgnoreCase);

    private static void AssertPageList(string path, string[] expectedPages)
    {
        Assert.True(File.Exists(path), $"The page list {path} does not exist.");
        var pages = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(path))["pages"].Select(t => (string)t);
        Assert.Equal(expectedPages.OrderBy(p => p), pages.OrderBy(p => p));
    }

    private static IEnumerable<Assembly> LoadAssemblies()
    {
        yield return typeof(ManagedReferenceDocumentProcessor).Assembly;
        yield return typeof(PageListGeneratorTest).Assembly;
    }
}
