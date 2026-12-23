// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Docfx.Common;
using Docfx.Plugins;
using Docfx.Tests.Common;

using Xunit;

namespace Docfx.Build.Engine.Tests;

[Collection("docfx STA")]
public class TemplateProcessorUnitTest : TestBase
{
    private readonly string _inputFolder;
    private readonly string _outputFolder;
    private readonly string _templateFolder;

    public TemplateProcessorUnitTest()
    {
        _inputFolder = GetRandomFolder();
        _outputFolder = GetRandomFolder();
        _templateFolder = GetRandomFolder();
    }

    [Fact]
    public void TestXrefWithTemplate()
    {
        CreateFile("partials/xref.html.tmpl", "<h2>{{uid}}</h2><p>{{summary}}</p>{{#isGood}}Good!{{/isGood}}", _templateFolder);
        CreateFile("index.html.tmpl", @"
<xref uid=""{{reference}}"" template=""partials/xref.html.tmpl"" />
", _templateFolder);

        var xref = new XRefSpec
        {
            Uid = "reference",
            Href = "ref.html",
            ["summary"] = "hello world",
            ["isGood"] = true,
        };
        var output = Process("index", "input", new { reference = "reference" }, xref);

        Assert.Equal($"{_outputFolder}/input.html".ToNormalizedFullPath(), output.Output[".html"].RelativePath.ToNormalizedPath());
        Assert.Equal(@"
<h2>reference</h2><p>hello world</p>Good!
", File.ReadAllText(Path.Combine(_outputFolder, "input.html")));

    }

    [Fact]
    public void TestItemsGeneratedToTheSameFileAreTransformedOneAfterAnother()
    {
        CreateFile("index.html.tmpl", "<h1>{{title}}</h1>", _templateFolder);

        var reader = new LocalFileResourceReader(_templateFolder);
        var context = new DocumentBuildContext(_outputFolder);
        var processor = new TemplateProcessor(reader, context, 64);

        // In parallel, the items would open index.html at the same time, which fails the build.
        // Which item is kept is reported by RemoveDuplicateOutputFiles after the templates are applied.
        var items = Enumerable.Range(0, 32).Select(i => new InternalManifestItem
        {
            DocumentType = "index",
            Extension = "html",
            FileWithoutExtension = Path.Combine(_outputFolder, "index"),
            LocalPathFromRoot = $"{i}/index.md",
            Content = new Dictionary<string, object> { ["title"] = $"Home {i}" },
        }).ToList();

        var manifest = processor.Process(items, new ApplyTemplateSettings(_inputFolder, _outputFolder));

        Assert.Equal(items.Count, manifest.Count);
        var html = File.ReadAllText(Path.Combine(_outputFolder, "index.html"));
        Assert.True(Enumerable.Range(0, items.Count).Any(i => html == $"<h1>Home {i}</h1>"), html);
    }

    private ManifestItem Process(string documentType, string fileName, object content, XRefSpec spec)
    {
        var reader = new LocalFileResourceReader(_templateFolder);
        var context = new DocumentBuildContext(_outputFolder);
        context.RegisterInternalXrefSpec(spec);
        var processor = new TemplateProcessor(reader, context, 64);
        var inputItem = new InternalManifestItem
        {
            DocumentType = documentType,
            Extension = "html",
            FileWithoutExtension = Path.GetFullPath(Path.Combine(_outputFolder, Path.GetFileNameWithoutExtension(fileName))),
            LocalPathFromRoot = fileName,
            Content = content,
        };
        return processor.Process([inputItem], new ApplyTemplateSettings(_inputFolder, _outputFolder))[0];
    }
}
