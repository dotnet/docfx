// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Composition;
using System.Composition.Hosting;
using System.Reflection;
using Docfx.Build.SchemaDriven;
using Docfx.Common;
using Docfx.MarkdigEngine;
using Docfx.Plugins;

namespace Docfx.Build.Engine;

public sealed class DocumentBuilder : IDisposable
{
    [ImportMany]
    internal IEnumerable<IDocumentProcessor> Processors { get; set; }

    [ImportMany]
    internal IEnumerable<IInputMetadataValidator> MetadataValidators { get; set; }

    private readonly CompositionHost _container;
    private readonly PostProcessorsManager _postProcessorsManager;

    public DocumentBuilder(IEnumerable<Assembly> assemblies, ImmutableArray<string> postProcessorNames)
    {
        Logger.LogVerbose("Loading plug-ins and post-processors...");
        var assemblyList = assemblies?.ToList() ?? [];
        assemblyList.Add(typeof(DocumentBuilder).Assembly);
        _container = CompositionContainer.GetContainer(assemblyList);
        _container.SatisfyImports(this);
        _postProcessorsManager = new PostProcessorsManager(_container, postProcessorNames);
    }

    public void Build(DocumentBuildParameters parameter)
    {
        Build(new DocumentBuildParameters[] { parameter }, parameter.OutputBaseDir);
    }

    public void Build(IList<DocumentBuildParameters> parameters, string outputDirectory, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parameters);

        cancellationToken.ThrowIfCancellationRequested();

        if (parameters.Count == 0)
        {
            throw new ArgumentException("Parameters are empty.", nameof(parameters));
        }

        var markdownService = CreateMarkdigMarkdownService(parameters[0]);

        Processors = Processors.Append(new ApiPage.ApiPageDocumentProcessor(markdownService));

        Logger.LogInfo($"{Processors.Count()} plug-in(s) loaded.");
        foreach (var processor in Processors)
        {
            Logger.LogVerbose($"\t{processor.Name} with build steps ({string.Join(", ", from bs in processor.BuildSteps orderby bs.BuildOrder select bs.Name)})");
        }

        // Load schema driven processor from template
        LoadSchemaDrivenDocumentProcessors(parameters[0]);

        var manifests = new List<Manifest>();
        if (parameters.All(p => p.Files.Count == 0))
        {
            Logger.LogSuggestion(
                "No file found, nothing will be generated. Please make sure docfx.json is correctly configured.",
                code: SuggestionCodes.Build.EmptyInputFiles);
        }

        var noContentFound = true;
        var emptyContentGroups = new List<string>();
        var defaultXRefSpecs = default(ConcurrentDictionary<string, XRefSpec>);
        var builtManifests = new Manifest[parameters.Count];

        // The groups whose file sets are disjoint — the version groups, whose folders hold
        // one version each — build in one round: one host service set, one compile and one
        // link phase for all of them, each file keeping the group it was collected for.
        // Groups that share files, as the fallback folders of the locales do, build one
        // round per group, as always: their shared files are built per group, once each.
        // A build in which a group declares a fallback folder builds one round per group
        // too: the links of a group resolve between its own folder and its fallback folder.
        var foldToOneRound = parameters.Count > 1
            && HasDisjointFileSets(parameters)
            && !parameters.Any(p => p.FallbackSourceFolders is { Count: > 0 });
        if (foldToOneRound)
        {
            if (parameters[0].CustomLinkResolver != null)
            {
                if (_container.TryGetExport(parameters[0].CustomLinkResolver, out ICustomHrefGenerator chg))
                {
                    parameters[0].ApplyTemplateSettings.HrefGenerator = chg;
                }
                else
                {
                    Logger.LogWarning($"Custom href generator({parameters[0].CustomLinkResolver}) is not found.");
                }
            }
            EnvironmentContext.FileAbstractLayerImpl = FileAbstractLayerBuilder.Default
                .ReadFromRealFileSystem(EnvironmentContext.BaseDirectory)
                .WriteToRealFileSystem(parameters[0].OutputBaseDir)
                .Create();

            foreach (var parameter in parameters)
            {
                if (!parameter.Files.EnumerateFiles().Any(static s => s.Type == DocumentType.Article))
                {
                    if (!string.IsNullOrEmpty(parameter.GroupInfo?.Name))
                    {
                        emptyContentGroups.Add(parameter.GroupInfo.Name);
                    }
                }
                else
                {
                    noContentFound = false;
                }

                parameter.Metadata = _postProcessorsManager.PrepareMetadata(parameter.Metadata);
                parameter.Metadata = TextDirection.RemoveInvalidDir(parameter.Metadata);
                if (!string.IsNullOrEmpty(parameter.VersionName))
                {
                    Logger.LogInfo($"Start building for version: {parameter.VersionName}");
                }
            }

            var oneRoundParameters = CreateOneRoundParameters(parameters);
            using (var oneRoundBuilder = new SingleDocumentBuilder
            {
                MetadataValidators = MetadataValidators.ToList(),
                Processors = Processors,
            })
            {
                builtManifests[0] = oneRoundBuilder.Build(oneRoundParameters, markdownService, cancellationToken, out _);
            }
        }
        else
        {
            // The default group builds first, whatever the order of the groups in the config,
            // so that the uids it defines are the fallback of the other groups: a uid that only
            // the default group defines resolves to its page, like a page without a translation
            // resolves to the page of the default locale. The manifests keep the order of the
            // groups of the config.
            foreach (var (parameter, index) in parameters.Select((p, i) => (p, i)).OrderBy(p => p.p.GroupInfo?.Default == true ? 0 : 1))
            {
                if (parameter.CustomLinkResolver != null)
                {
                    if (_container.TryGetExport(parameter.CustomLinkResolver, out ICustomHrefGenerator chg))
                    {
                        parameter.ApplyTemplateSettings.HrefGenerator = chg;
                    }
                    else
                    {
                        Logger.LogWarning($"Custom href generator({parameter.CustomLinkResolver}) is not found.");
                    }
                }
                FileAbstractLayerBuilder falBuilder = FileAbstractLayerBuilder.Default
                        .ReadFromRealFileSystem(EnvironmentContext.BaseDirectory)
                        .WriteToRealFileSystem(parameter.OutputBaseDir);

                EnvironmentContext.FileAbstractLayerImpl = falBuilder.Create();

                if (parameter.Files.Count == 0)
                {
                    builtManifests[index] = new Manifest { SourceBasePath = StringExtension.ToNormalizedPath(EnvironmentContext.BaseDirectory) };
                }
                else
                {
                    if (!parameter.Files.EnumerateFiles().Any(static s => s.Type == DocumentType.Article))
                    {
                        if (!string.IsNullOrEmpty(parameter.GroupInfo?.Name))
                        {
                            emptyContentGroups.Add(parameter.GroupInfo.Name);
                        }
                    }
                    else
                    {
                        noContentFound = false;
                    }

                    parameter.Metadata = _postProcessorsManager.PrepareMetadata(parameter.Metadata);
                    parameter.Metadata = TextDirection.RemoveInvalidDir(parameter.Metadata);
                    if (!string.IsNullOrEmpty(parameter.VersionName))
                    {
                        Logger.LogInfo($"Start building for version: {parameter.VersionName}");
                    }

                    // The uids of the default group are the fallback of every other group
                    parameter.FallbackXRefSpecs = parameter.GroupInfo?.Default == true ? null : defaultXRefSpecs;

                    using var builder = new SingleDocumentBuilder
                    {
                        MetadataValidators = MetadataValidators.ToList(),
                        Processors = Processors,
                    };
                    builtManifests[index] = builder.Build(parameter, markdownService, cancellationToken, out var xrefSpecs);

                    // The first group marked as the default is the fallback of the others
                    if (parameter.GroupInfo?.Default == true && defaultXRefSpecs == null)
                    {
                        defaultXRefSpecs = xrefSpecs;
                    }
                }
            }
        }
        manifests.AddRange(builtManifests.Where(manifest => manifest != null));
        if (noContentFound)
        {
            Logger.LogSuggestion(
                "No content file found. Please make sure the content section of docfx.json is correctly configured.",
                code: SuggestionCodes.Build.EmptyInputContents);
        }
        else if (emptyContentGroups.Count > 0)
        {
            Logger.LogSuggestion(
                $"No content file found in group: {string.Join(',', emptyContentGroups)}. Please make sure the content section of docfx.json is correctly configured.",
                code: SuggestionCodes.Build.EmptyInputContents);
        }

        var generatedManifest = ManifestUtility.MergeManifest(manifests);
        generatedManifest.Sitemap = parameters.FirstOrDefault()?.SitemapOptions;
        ManifestUtility.RemoveDuplicateOutputFiles(generatedManifest.Files);

        EnvironmentContext.FileAbstractLayerImpl =
            FileAbstractLayerBuilder.Default
            .ReadFromManifest(generatedManifest, parameters[0].OutputBaseDir)
            .WriteToManifest(generatedManifest, parameters[0].OutputBaseDir)
            .Create();

        _postProcessorsManager.Process(generatedManifest, outputDirectory, cancellationToken);

        generatedManifest.Dereference(parameters[0].OutputBaseDir, parameters[0].MaxParallelism);

        // Save to manifest.json
        EnvironmentContext.FileAbstractLayerImpl =
            FileAbstractLayerBuilder.Default
            .ReadFromRealFileSystem(parameters[0].OutputBaseDir)
            .WriteToRealFileSystem(parameters[0].OutputBaseDir)
            .Create();

        // The page lists of the versions and locales of the build, for the selectors and the
        // report of the pages missing from a version or locale
        PageListGenerator.Generate(parameters, generatedManifest);

        // The root page that redirects the reader to the locale of their browser
        RootRedirectGenerator.Generate(generatedManifest);

        // The manifests of the version and locale selectors, from the groups of the build
        SelectorManifestGenerator.Generate(generatedManifest);

        generatedManifest.Files.Sort((a, b) => (a.SourceRelativePath ?? "").CompareTo(b.SourceRelativePath ?? ""));
        generatedManifest.DocfxVersion = typeof(DocumentBuilder).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion;
        JsonUtility.Serialize("manifest.json", generatedManifest, indented: true);

        EnvironmentContext.FileAbstractLayerImpl = null;

        List<IDocumentProcessor> LoadSchemaDrivenDocumentProcessors(DocumentBuildParameters parameter)
        {
            var result = new List<IDocumentProcessor>();

            var resource = parameter?.TemplateManager?.CreateTemplateResource();
            if (resource == null || resource.IsEmpty)
            {
                return result;
            }

            foreach (var pair in resource.GetResources(@"^schemas/.*\.schema\.json"))
            {
                var fileName = Path.GetFileName(pair.Path);

                using (new LoggerFileScope(fileName))
                {
                    var schema = DocumentSchema.Load(pair.Content, fileName.Remove(fileName.Length - ".schema.json".Length));
                    var sdp = new SchemaDrivenDocumentProcessor(
                        schema,
                        new CompositionContainer(CompositionContainer.DefaultContainer),
                        markdownService);
                    Logger.LogVerbose($"\t{sdp.Name} with build steps ({string.Join(", ", from bs in sdp.BuildSteps orderby bs.BuildOrder select bs.Name)})");
                    result.Add(sdp);
                }
            }

            if (result.Count > 0)
            {
                Logger.LogInfo($"{result.Count} schema driven document processor plug-in(s) loaded.");
                Processors = Processors.Union(result);
            }
            return result;
        }
    }

    /// <summary>
    /// Whether no file is collected by two of the builds: the one-round fold keeps the
    /// path of a file unique, so builds that share files — the fallback folders of the
    /// locales — build one round per group, as always.
    /// </summary>
    private static bool HasDisjointFileSets(IList<DocumentBuildParameters> parameters)
    {
        var seen = new HashSet<string>(FilePathComparer.OSPlatformSensitiveStringComparer);
        return parameters.All(parameter => parameter.Files.EnumerateFiles().All(file => seen.Add(file.File)));
    }

    /// <summary>
    /// The parameters of the one-round build of the groups: the files of every group in
    /// one collection, each keeping the group it was collected for — its output folder,
    /// its metadata and its root TOC — while the build itself carries what the groups
    /// share: the template, the moniker definition, the routes and the external xref maps.
    /// </summary>
    private static DocumentBuildParameters CreateOneRoundParameters(IList<DocumentBuildParameters> parameters)
    {
        var merged = parameters[0].Clone();
        merged.VersionName = null;
        merged.VersionDir = null;
        merged.GroupInfo = null;
        merged.RootTocPath = null;
        merged.FallbackXRefSpecs = null;

        var files = new FileCollection(parameters[0].Files);
        var fileGroups = new Dictionary<string, FileGroup>(FilePathComparer.OSPlatformSensitiveStringComparer);
        foreach (var parameter in parameters)
        {
            foreach (var file in parameter.Files.EnumerateFiles())
            {
                files.Add(file.Type, file.BaseDir, [file.File], file.SourceDir, file.DestinationDir);
                fileGroups[file.File] = new FileGroup(parameter.GroupInfo, parameter.Metadata, parameter.RootTocPath);
            }
        }

        merged.Files = files;
        merged.FileGroups = fileGroups;
        return merged;
    }

    private static MarkdigMarkdownService CreateMarkdigMarkdownService(DocumentBuildParameters parameters)
    {
        var resource = parameters.TemplateManager?.CreateTemplateResource();

        return new MarkdigMarkdownService(
            new MarkdownServiceParameters
            {
                BasePath = parameters.Files.DefaultBaseDir,
                TemplateDir = parameters.TemplateDir,
                Extensions = parameters.MarkdownEngineParameters,
                Tokens = resource is null ? null : TemplateProcessorUtility.LoadTokens(resource)?.ToImmutableDictionary(),
                MonikerDefinition = parameters.MonikerDefinition,
            },
            parameters.ConfigureMarkdig);
    }

    public void Dispose()
    {
        _postProcessorsManager.Dispose();
    }
}
