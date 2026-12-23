// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Collections.Immutable;
using Docfx.Common;
using Docfx.Plugins;

namespace Docfx.Build.Engine;

#pragma warning disable CS0612 // Type or member is obsolete

class SingleDocumentBuilder : IDisposable
{
    private const string XRefMapFileName = "xrefmap.yml";

    public IEnumerable<IDocumentProcessor> Processors { get; set; }
    public IEnumerable<IInputMetadataValidator> MetadataValidators { get; set; }

    public static ImmutableList<FileModel> Build(
        IDocumentProcessor processor,
        DocumentBuildParameters parameters,
        IMarkdownService markdownService)
    {
        var hostServiceCreator = new HostServiceCreator(null);
        var hostService = hostServiceCreator.CreateHostService(
            parameters,
            null,
            markdownService,
            null,
            processor,
            parameters.Files.EnumerateFiles());

        new CompilePhaseHandler(null).Handle([hostService], parameters.MaxParallelism);
        new LinkPhaseHandler(null, null).Handle([hostService], parameters.MaxParallelism);
        return hostService.Models;
    }

    public Manifest Build(DocumentBuildParameters parameters, IMarkdownService markdownService, CancellationToken cancellationToken)
    {
        return Build(parameters, markdownService, cancellationToken, out _);
    }

    /// <summary>
    /// Builds one group. <paramref name="xrefSpecMap"/> returns the uids the group defines,
    /// with the hrefs of their pages, for the groups that are built after it.
    /// </summary>
    public Manifest Build(DocumentBuildParameters parameters, IMarkdownService markdownService, CancellationToken cancellationToken, out ConcurrentDictionary<string, XRefSpec> xrefSpecMap)
    {
        ArgumentNullException.ThrowIfNull(parameters);

        if (parameters.OutputBaseDir == null)
        {
            throw new ArgumentException("Output folder cannot be null.", nameof(parameters) + "." + nameof(parameters.OutputBaseDir));
        }
        if (parameters.Files == null)
        {
            throw new ArgumentException("Source files cannot be null.", nameof(parameters) + "." + nameof(parameters.Files));
        }
        if (parameters.MaxParallelism <= 0)
        {
            parameters.MaxParallelism = Environment.ProcessorCount;
        }
        parameters.Metadata ??= ImmutableDictionary<string, object>.Empty;

        Directory.CreateDirectory(parameters.OutputBaseDir);

        var context = new DocumentBuildContext(parameters, cancellationToken);
        context.MonikerDefinition = parameters.MonikerDefinition;
        context.MonikerRangeMap = MonikerRangeMap.Create(parameters.MonikerRange, parameters.MonikerDefinition);
        context.Routes = Routes.Create(parameters.Routes);

        // Start building document...
        var templateProcessor = parameters.TemplateManager?.GetTemplateProcessor(context, parameters.MaxParallelism)
                ?? new TemplateProcessor(new EmptyResourceReader(), context, 16);

        var hostServiceCreator = new HostServiceCreator(context);
        var hostServices = GetInnerContexts(parameters, Processors, templateProcessor, hostServiceCreator, markdownService, cancellationToken);

        templateProcessor.CopyTemplateResources(context.ApplyTemplateSettings);

        new CompilePhaseHandler(context).Handle(hostServices, parameters.MaxParallelism);
        new LinkPhaseHandler(context, templateProcessor).Handle(hostServices, parameters.MaxParallelism);

        var manifest = new Manifest(context.ManifestItems.Where(m => m.Output?.Count > 0))
        {
            Xrefmap = ExportXRefMap(parameters, context),
            SourceBasePath = StringExtension.ToNormalizedPath(EnvironmentContext.BaseDirectory),
        };
        manifest.Groups = GetManifestGroups(parameters, context);

        // The hrefs of the specs are the paths of the source files: the group that defines
        // them resolves them through its own file map, a group that is built after it
        // can't - give it the paths of the output files
        foreach (var spec in context.AllXRefSpecs())
        {
            if (spec.Href != null && context.FileMap.TryGetValue(spec.Href, out var file))
            {
                spec.Href = file;
            }
        }

        xrefSpecMap = context.DefaultXRefSpecs();
        return manifest;
    }

    private List<HostService> GetInnerContexts(
        DocumentBuildParameters parameters,
        IEnumerable<IDocumentProcessor> processors,
        TemplateProcessor templateProcessor,
        HostServiceCreator creator,
        IMarkdownService markdownService,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var files = (from file in parameters.Files.EnumerateFiles().AsParallel()
                                                                   .WithDegreeOfParallelism(parameters.MaxParallelism)
                                                                   .WithCancellation(cancellationToken)
                     from p in (from processor in processors
                                let priority = processor.GetProcessingPriority(file)
                                where priority != ProcessingPriority.NotSupported
                                group processor by priority into ps
                                orderby ps.Key descending
                                select ps.ToList()).FirstOrDefault() ?? [null]
                     group file by p).ToList();

        var toHandleItems = files.Where(s => s.Key != null);
        var notToHandleItems = files
            .Where(s => s.Key == null)
            .SelectMany(s => s)
            .Where(s => s.Type != DocumentType.Overwrite &&
                !s.File.EndsWith(".yaml.md", StringComparison.OrdinalIgnoreCase) &&
                !s.File.EndsWith(".yml.md", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (notToHandleItems.Count > 0)
        {
            Logger.LogWarning(
                $"Unable to handle following files: {notToHandleItems.Select(s => s.File).ToDelimitedString()}. Do they miss `YamlMime` as the first line of file, e.g.: `### YamlMime:ManagedReference`?",
                code: WarningCodes.Build.UnknownContentType);
        }

        try
        {
            return (from processor in processors.AsParallel()
                                                .WithDegreeOfParallelism(parameters.MaxParallelism)
                                                .WithCancellation(cancellationToken)
                    join item in toHandleItems.AsParallel() on processor equals item.Key into g
                    from item in g.DefaultIfEmpty()
                    where item != null && item.Any(s => s.Type != DocumentType.Overwrite) // when normal file exists then processing is needed
                    select creator.CreateHostService(
                            parameters,
                            templateProcessor,
                            markdownService,
                            MetadataValidators,
                            processor,
                            item)).ToList();
        }
        catch (AggregateException ex)
        {
            throw ex.GetBaseException();
        }
    }

    /// <summary>
    /// Export xref map file.
    /// </summary>
    private static object ExportXRefMap(DocumentBuildParameters parameters, DocumentBuildContext context)
    {
        Logger.LogVerbose("Exporting xref map...");

        context.CancellationToken.ThrowIfCancellationRequested();

        // A one-round build exports the map of every group: the uids a group defines stay
        // apart from the ones of the other groups, and its map carries the name of the
        // group, as the map of a round of its own does
        if (context.XRefSpecMapsByGroup is { Count: > 0 })
        {
            var xrefMaps = GetGroupNamesWithFiles(parameters)
                .Select(groupName => ExportSingleXRefMap(parameters, context, context.XRefSpecMapsByGroup[groupName], GetXrefMapFileName(groupName)))
                .ToList();

            Logger.LogInfo("XRef map exported.");
            return xrefMaps.Count switch
            {
                1 => xrefMaps[0],
                > 1 => xrefMaps,
                _ => null,
            };
        }

        return ExportSingleXRefMap(parameters, context, context.XRefSpecMap, GetXrefMapFileNameWithGroup(parameters));
    }

    /// <summary>
    /// The groups of a one-round build, in the order of the groups of the config, with the
    /// map of their uids.
    /// </summary>
    private static List<ManifestGroupInfo> GetManifestGroups(DocumentBuildParameters parameters, DocumentBuildContext context)
    {
        if (context.XRefSpecMapsByGroup is not { Count: > 0 })
        {
            return
                [
                    new(parameters.GroupInfo)
                    {
                        XRefmap = GetXrefMapFileNameWithGroup(parameters)
                    }
                ];
        }

        return GetGroupNamesWithFiles(parameters)
            .Select(groupName => new ManifestGroupInfo(GetGroupInfo(parameters, groupName))
            {
                XRefmap = GetXrefMapFileName(groupName)
            })
            .ToList();
    }

    /// <summary>
    /// The names of the groups that have files, in the order of the groups of the config.
    /// </summary>
    private static IEnumerable<string> GetGroupNamesWithFiles(DocumentBuildParameters parameters)
    {
        return parameters.FileGroups.Values
            .Select(fileGroup => fileGroup.Group?.Name ?? string.Empty)
            .Distinct();
    }

    private static GroupInfo GetGroupInfo(DocumentBuildParameters parameters, string groupName)
    {
        return parameters.FileGroups.Values
            .FirstOrDefault(fileGroup => (fileGroup.Group?.Name ?? string.Empty) == groupName)?.Group;
    }

    private static string ExportSingleXRefMap(
        DocumentBuildParameters parameters,
        DocumentBuildContext context,
        ConcurrentDictionary<string, XRefSpec> specMap,
        string xrefMapFileNameWithVersion)
    {
        var xrefMap = new XRefMap
        {
            References = (from xref in specMap.Values.AsParallel()
                                                                 .WithDegreeOfParallelism(parameters.MaxParallelism)
                                                                 .WithCancellation(context.CancellationToken)
                          select new XRefSpec(xref)
                          {
                              Href = context.UpdateHref(xref.Href, RelativePath.WorkingFolder)
                          }).ToList(),
        };
        xrefMap.Sort();
        YamlUtility.Serialize(
            Path.GetFullPath(Environment.ExpandEnvironmentVariables(Path.Combine(parameters.OutputBaseDir, xrefMapFileNameWithVersion))),
            xrefMap,
            YamlMime.XRefMap);
        Logger.LogInfo("XRef map exported.");
        return xrefMapFileNameWithVersion;
    }

    private static string GetXrefMapFileNameWithGroup(DocumentBuildParameters parameters)
    {
        if (!string.IsNullOrEmpty(parameters.GroupInfo?.Name))
        {
            return parameters.GroupInfo.Name + "." + XRefMapFileName;
        }
        if (!string.IsNullOrEmpty(parameters.VersionName))
        {
            return Uri.EscapeDataString(parameters.VersionName) + "." + XRefMapFileName;
        }
        return XRefMapFileName;
    }

    private static string GetXrefMapFileName(string groupName)
    {
        return string.IsNullOrEmpty(groupName) ? XRefMapFileName : groupName + "." + XRefMapFileName;
    }

    public void Dispose()
    {
        foreach (var processor in Processors)
        {
            Logger.LogVerbose($"Disposing processor {processor.Name} ...");
            (processor as IDisposable)?.Dispose();
        }
    }
}

