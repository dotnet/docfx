// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Xml.Linq;
using Docfx.Tests.Common;

namespace Docfx.Tests;

[Collection("docfx STA")]
public class DocsetBuildTest : TestBase
{
    private static async Task<Dictionary<string, Func<string>>> Build(Dictionary<string, string> files, [CallerMemberName] string testName = null)
    {
        var testDirectory = $"{nameof(DocsetBuildTest)}/{testName}";
        var outputDirectory = $"{testDirectory}/_site";

        if (Directory.Exists(testDirectory))
            Directory.Delete(testDirectory, recursive: true);

        Directory.CreateDirectory(testDirectory);
        foreach (var (path, content) in files)
        {
            var filePath = Path.GetFullPath(Path.Combine(testDirectory, path));
            Directory.CreateDirectory(Path.GetDirectoryName(filePath));
            await File.WriteAllTextAsync(filePath, content);
        }

        if (!files.ContainsKey("docfx.json"))
        {
            await File.WriteAllTextAsync($"{testDirectory}/docfx.json",
                """
                {
                    "build": {
                        "content": [{ "files": [ "**/*.md", "**/*.yml" ] }],
                        "template": ["default", "modern"],
                        "dest": "_site"
                    }
                }
                """);
        }

        await Docset.Build($"{testDirectory}/docfx.json");

        return Directory.GetFiles(outputDirectory, "*", SearchOption.AllDirectories)
                        .ToDictionary(
                            f => Path.GetRelativePath(outputDirectory, f),
                            f => new Func<string>(() => File.ReadAllText(f)));
    }

    [Theory]
    [InlineData("yml", false)]
    [InlineData("json", true)]
    public async Task IgnoreRemoteXrefMapRedirections(string extension, bool throughLocalMap)
    {
        var folder = Path.GetFullPath(GetRandomFolder());
        using var server = BrowserTestServer.CreateServer([("/", folder)], "127.0.0.1", out var url);
        var remote = $"{url}/root.{extension}";
        var configuredMap = throughLocalMap ? "maps/parent.yml" : remote;
        var file = new Uri(CreateFile("local.yml", "references:\n- uid: Local\n  href: https://example.org/local.html", folder));
        CreateFile("part.yml", "references:\n- uid: Part\n  href: part.html", folder);
        CreateFile($"root.{extension}", extension == "yml" ? $"""
            references:
            - uid: Root
              href: root.html
            redirections:
            - href: part.yml
            - href: {file.AbsoluteUri}
            """ : $$"""
            {
              "references": [{"uid":"Root", "href":"root.html"}],
              "redirections": [{"href":"part.yml"}, {"href":"{{file.AbsoluteUri}}"}]
            }
            """, folder);

        var listener = new TestLoggerListener();
        Docfx.Common.Logger.RegisterListener(listener);
        var outputs = await Build(new()
        {
            ["docfx.json"] = $$"""
                {
                  "build": {
                    "content": [{ "files": ["index.md"] }],
                    "xref": ["{{configuredMap}}"],
                    "dest": "_site"
                  }
                }
                """,
            ["maps/parent.yml"] = $"redirections:\n- href: ../shared.yml\n- href: {remote}",
            ["shared.yml"] = "references:\n- uid: Shared\n  href: https://example.org/shared.html",
            ["index.md"] = "<xref:Root> <xref:Part> <xref:Local>" + (throughLocalMap ? " <xref:Shared>" : ""),
        });

        var html = outputs["index.html"]();
        if (throughLocalMap)
            Assert.Contains("https://example.org/shared.html", html);
        Assert.Contains($"{url}/root.html", html);
        Assert.DoesNotContain($"{url}/part.html", html);
        Assert.DoesNotContain("https://example.org/local.html", html);
        Assert.Single(listener.Items, item => item.Message.Contains("redirections") && item.Message.Contains(remote));
    }

    [Fact]
    public static async Task CustomLogo_Override_LogoFromTemplate()
    {
        var outputs = await Build(new()
        {
            ["docfx.json"] =
                """
                {
                    "build": {
                        "resource": [{ "files": [ "logo.svg" ] }],
                        "template": ["default"],
                        "dest": "_site"
                    }
                }
                """,
            ["logo.svg"] = "<svg>my svg</svg>"
        });

        Assert.Equal("<svg>my svg</svg>", outputs["logo.svg"]());
    }

    [Fact]
    public static async Task Load_Custom_Plugin_From_Template()
    {
        var outputs = await Build(new()
        {
            ["docfx.json"] =
                """
                {
                    "build": {
                        "content": [{ "files": [ "*.md" ] }],
                        "template": ["default", "../../Assets/template"],
                        "dest": "_site",
                        "postProcessors": ["CustomPostProcessor"]
                    }
                }
                """,
            ["index.md"] = ""
        });

        Assert.Equal("customPostProcessor", outputs["customPostProcessor.txt"]());
    }

    [Fact]
    public static async Task Build_With_Global_Metadata_Files()
    {
        var outputs = await Build(new()
        {
            ["docfx.json"] =
                """
                {
                    "build": {
                        "content": [{ "files": [ "*.md" ] }],
                        "dest": "_site",
                        "exportRawModel": true,
                        "globalMetadataFiles": ["projectMetadata1.json", "projectMetadata2.json"],
                        "globalMetadata": {
                            "meta1": "docfx.json",
                            "meta3": "docfx.json"
                        }
                    }
                }
                """,
            ["projectMetadata1.json"] =
                """
                {
                    "meta1": "projectMetadata1.json",
                    "meta2": "projectMetadata2.json"
                }
                """,
            ["projectMetadata2.json"] =
                """
                {
                    "meta2": "projectMetadata2.json"
                }
                """,
            ["index.md"] = ""
        });

        var metadata = JsonDocument.Parse(outputs["index.raw.json"]()).RootElement;
        Assert.Equal("projectMetadata1.json", metadata.GetProperty("meta1").GetString());
        Assert.Equal("projectMetadata2.json", metadata.GetProperty("meta2").GetString());
        Assert.Equal("docfx.json", metadata.GetProperty("meta3").GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CommandLineMetadataOverridesGlobalMetadataFiles(bool buildCommand)
    {
        var folder = GetRandomFolder();
        var config = CreateFile("docfx.json",
            """
            {
                "build": {
                    "content": [{ "files": [ "*.md" ] }],
                    "dest": "_site",
                    "exportRawModel": true,
                    "globalMetadataFiles": ["global.json"],
                    "globalMetadata": {
                        "meta1": "docfx.json",
                        "meta2": "docfx.json",
                        "meta3": "docfx.json"
                    }
                }
            }
            """, folder);
        CreateFile("global.json", """{ "meta1": "global.json", "meta2": "global.json" }""", folder);
        CreateFile("index.md", "", folder);

        string[] args = [config, "-m", "meta1=command line"];
        Assert.Equal(0, Program.Main(buildCommand ? ["build", .. args] : args));

        var metadata = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "_site", "index.raw.json"))).RootElement;
        Assert.Equal("command line", metadata.GetProperty("meta1").GetString());
        Assert.Equal("global.json", metadata.GetProperty("meta2").GetString());
        Assert.Equal("docfx.json", metadata.GetProperty("meta3").GetString());
    }

    [Fact]
    public void CommandLineMetadataKeepsPdfTocHeadingDepthReadable()
    {
        var folder = GetRandomFolder();
        var config = CreateFile("docfx.json",
            """
            {
                "build": {
                    "content": ["*.md", "*.yml"],
                    "template": ["default", "modern"],
                    "dest": "_site",
                    "globalMetadataFiles": ["global.json"]
                }
            }
            """, folder);
        CreateFile("global.json", """{ "pdf": false, "pdfTocHeadingDepth": 2 }""", folder);
        CreateFile("index.md", "# Home", folder);
        CreateFile("toc.yml", "- href: index.md", folder);

        try
        {
            Assert.Equal(0, Program.Main([config, "-m", "pdfTocHeadingDepth=2"]));
        }
        finally
        {
            Docfx.Common.Logger.ResetCount();
        }
    }

    [Fact]
    public static async Task Build_With_File_Metadata_Files()
    {
        var outputs = await Build(new()
        {
            ["docfx.json"] =
                """
                {
                    "build": {
                        "content": [{ "files": [ "*.md" ] }],
                        "dest": "_site",
                        "exportRawModel": true,
                        "fileMetadataFiles": ["fileMetadata1.json", "fileMetadata2.json"],
                        "fileMetadata": {
                            "meta1": {
                              "a.md": "docfx.json"
                            }
                        }
                    }
                }
                """,
            ["fileMetadata1.json"] =
                """
                {
                    "meta1": {
                        "a.md": "fileMetadata1.json",
                        "b.md": "fileMetadata1.json"
                    }
                }
                """,
            ["fileMetadata2.json"] =
                """
                {
                    "meta1": {
                        "b.md": "fileMetadata2.json"
                    }
                }
                """,
            ["a.md"] = "",
            ["b.md"] = ""
        });

        var a = JsonDocument.Parse(outputs["a.raw.json"]()).RootElement;
        var b = JsonDocument.Parse(outputs["b.raw.json"]()).RootElement;
        Assert.Equal("fileMetadata1.json", a.GetProperty("meta1").GetString());
        Assert.Equal("fileMetadata2.json", b.GetProperty("meta1").GetString());
    }

    [Fact]
    public static async Task Build_With_Groups_Metadata()
    {
        var outputs = await Build(new()
        {
            ["docfx.json"] =
                """
                {
                    "build": {
                        "content": [
                            { "files": [ "**/*.md" ], "src": "v1", "dest": ".", "group": "v1" },
                            { "files": [ "**/*.md" ], "src": "v2", "dest": ".", "group": "v2" }
                        ],
                        "dest": "_site",
                        "exportRawModel": true,
                        "globalMetadata": { "custom": "global" },
                        "groups": {
                            "v1": { "dest": "v1", "moniker_range": "net-1.0" },
                            "v2": { "dest": "v2", "moniker_range": "net-2.0", "custom": "group" }
                        }
                    }
                }
                """,
            ["v1/index.md"] = "",
            ["v2/index.md"] = ""
        });

        // Group metadata is applied to every file built in the group
        var v1 = JsonDocument.Parse(outputs[Path.Combine("v1", "index.raw.json")]()).RootElement;
        var v2 = JsonDocument.Parse(outputs[Path.Combine("v2", "index.raw.json")]()).RootElement;
        Assert.Equal("net-1.0", v1.GetProperty("moniker_range").GetString());
        Assert.Equal("net-2.0", v2.GetProperty("moniker_range").GetString());
        Assert.Equal("global", v1.GetProperty("custom").GetString());

        // Group metadata overrides global metadata
        Assert.Equal("group", v2.GetProperty("custom").GetString());
    }

    [Fact]
    public static async Task Build_With_RedirectUri_Files()
    {
        // Act
        var outputs = await Build(new()
        {
            ["docfx.json"] =
                """
                {
                    "build": {
                        "content": [{ "files": [ "*.md" ] }],
                        "dest": "_site",
                        "exportRawModel": true,
                        "sitemap": {
                          "baseUrl": "https://dotnet.github.io/docfx",
                          "priority": 0.5,
                          "changefreq": "daily"
                        }
                    }
                }
                """,
            ["index.md"] =
                """
                ---
                redirect_url: "redirected.html"
                ---
                # Dummy Heading1
                """
        });


        // Assert
        var result = outputs["index.html"]();
        Assert.Equal(
            """
            <!DOCTYPE html>
            <html>
              <head>
                <meta charset="utf-8">
                <meta http-equiv="refresh" content="0;URL='redirected.html'">
              </head>
            </html>
            """.Replace("\r\n", "\n"), result.Trim());

        // Test redirect page.is excluded from sitemap.
        var sitemapXml = outputs["sitemap.xml"]();
        var urls = XDocument.Parse(sitemapXml).Root.Elements();
        Assert.False(urls.Any());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static async Task Build_Toc_Metadata_Precedence(bool globalPdf)
    {
        var outputs = await Build(new()
        {
            ["docfx.json"] = $$"""
                {
                  "build": {
                    "content": [{ "files": ["**/*.md", "**/*.yml"] }],
                    "template": ["default"],
                    "dest": "_site",
                    "exportRawModel": true,
                    "globalMetadata": {
                      "pdf": {{JsonSerializer.Serialize(globalPdf)}},
                      "pdfFileName": "global.pdf",
                      "pdfTocPage": true,
                      "custom": "global"
                    },
                    "fileMetadata": {
                      "pdf": {
                        "toc.yml": {{JsonSerializer.Serialize(globalPdf)}},
                        "overridden/toc.yml": {{JsonSerializer.Serialize(!globalPdf)}}
                      },
                      "pdfFileName": {
                        "toc.yml": "file.pdf",
                        "overridden/toc.yml": "file-only.pdf"
                      },
                      "custom": { "**/*.md": "file" }
                    }
                  }
                }
                """,
            ["toc.yml"] = $$"""
                pdf: {{JsonSerializer.Serialize(!globalPdf)}}
                pdfFileName: local.pdf
                items:
                - href: index.md
                - href: local/
                - href: inherited/
                - href: overridden/
                """,
            ["local/toc.yml"] = $$"""
                pdf: {{JsonSerializer.Serialize(!globalPdf)}}
                pdfFileName: local.pdf
                items:
                - href: ../index.md
                """,
            ["inherited/toc.yml"] = "- href: ../index.md",
            ["overridden/toc.yml"] = "- href: ../index.md",
            ["index.md"] = """
                ---
                custom: inline
                ---
                # Article
                """,
        });

        AssertToc("toc.json", globalPdf, "file.pdf");
        AssertToc(Path.Combine("local", "toc.json"), !globalPdf, "local.pdf");
        AssertToc(Path.Combine("inherited", "toc.json"), globalPdf, "global.pdf");
        AssertToc(Path.Combine("overridden", "toc.json"), !globalPdf, "file-only.pdf");
        using var article = JsonDocument.Parse(outputs["index.raw.json"]());
        Assert.Equal("inline", article.RootElement.GetProperty("custom").GetString());

        void AssertToc(string path, bool pdf, string pdfFileName)
        {
            using var toc = JsonDocument.Parse(outputs[path]());
            Assert.Equal(pdf, toc.RootElement.GetProperty("pdf").GetBoolean());
            Assert.Equal(pdfFileName, toc.RootElement.GetProperty("pdfFileName").GetString());
            Assert.True(toc.RootElement.GetProperty("pdfTocPage").GetBoolean());
        }
    }

    [Fact]
    public static async Task Build_Toc_Gen_Name()
    {
        var outputs = await Build(new()
        {
            ["toc.yml"] =
                """
                - href: from-h1.md
                - href: from-title.md
                - href: folder-ref/sub-folder/
                - href: nested-toc%3F/toc.yml
                """,
            ["from-h1.md"] = "# H1",
            ["from-title.md"] =
                """
                ---
                title: Title
                ---
                """,
            ["folder-ref/sub-folder/toc.yml"] = "- name: Folder Ref",
            ["nested-toc%3F/toc.yml"] = "- name: Nested TOC",
        });

        AssertJsonEquivalent(
            """
            {
              "items": [
                { "name": "H1", "href": "from-h1.html" },
                { "name": "Title", "href": "from-title.html" },
                { "name": "folder ref/sub folder" },
                { "name": "nested toc?" },
              ]
            }
            """, outputs["toc.json"]());
    }

    [Fact]
    public static async Task Issue5174()
    {
        var outputs = await Build(new()
        {
            ["index.md"] = "[link](On%25252Dcall-duties.md)",
            ["On%252Dcall-duties.md"] = "a",
        });
        Assert.NotEmpty(outputs["On%252Dcall-duties.html"]());
    }
}
