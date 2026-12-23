// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Collections.Immutable;
using Docfx.MarkdigEngine.Extensions;
using Docfx.Plugins;
using Markdig;

namespace Docfx.Build.Engine;

public class DocumentBuildParameters
{
    public FileCollection Files { get; set; }

    public string OutputBaseDir { get; set; }

    public ImmutableArray<string> XRefMaps { get; set; } = [];

    public ImmutableDictionary<string, object> Metadata { get; set; } = ImmutableDictionary<string, object>.Empty;

    public FileMetadata FileMetadata { get; set; }

    public ImmutableArray<string> PostProcessors { get; set; } = [];

    public TemplateManager TemplateManager { get; set; }

    public ApplyTemplateSettings ApplyTemplateSettings { get; set; }

    public int MaxParallelism { get; set; }

    public MarkdownServiceProperties MarkdownEngineParameters { get; set; } = new();

    /// <summary>
    /// The source folders of the fallback mappings of the group, as full paths: the pages of the
    /// group that are built from them come from the folder of the default locale, next to the
    /// pages of the group's own folders. Links between the two are resolved, and the pages
    /// served untranslated are reported while building.
    /// </summary>
    internal List<string> FallbackSourceFolders { get; set; } = [];

    /// <summary>
    /// The definition of the monikers the documentation set covers, used to evaluate
    /// <c>::: moniker range="..."</c> at build time. Null when no moniker definition is
    /// configured.
    /// </summary>
    public MonikerDefinition MonikerDefinition { get; set; }

    /// <summary>
    /// The <c>monikerRange</c> build option: a map of glob patterns to moniker ranges, the
    /// monikers a file covers, by its path. Each range is evaluated against the
    /// <see cref="MonikerDefinition"/> at build time.
    /// </summary>
    public ImmutableArray<KeyValuePair<string, string>> MonikerRange { get; set; } = [];

    /// <summary>
    /// The <c>routes</c> build option: a map of source folders to output folders, where a
    /// file is published, by where it comes from. A route wins over the <c>src</c>/<c>dest</c>
    /// mapping of the <see cref="Files"/> that collected the file.
    /// </summary>
    public ImmutableArray<KeyValuePair<string, string>> Routes { get; set; } = [];

    /// <summary>
    /// The group of each file of a one-round build, by the path the file was collected
    /// under: the build folds the groups of the docset into one round when their file sets
    /// are disjoint, and each file keeps the group it was collected for — its output
    /// folder, its metadata and its root TOC. Null when the build runs one round per
    /// group, as builds with overlapping file sets do.
    /// </summary>
    internal Dictionary<string, FileGroup> FileGroups { get; set; }

    /// <summary>
    /// The uids the default group of the build defines, as the fallback of the uids of this
    /// group: a uid that this group doesn't define resolves to the page of the default
    /// group, like a page without a translation resolves to the page of the default locale.
    /// Null for the default group itself and for builds without one.
    /// </summary>
    internal ConcurrentDictionary<string, XRefSpec> FallbackXRefSpecs { get; set; }

    public Func<MarkdownPipelineBuilder, MarkdownPipelineBuilder> ConfigureMarkdig { get; set; }

    public string VersionName { get; set; }

    public string VersionDir { get; set; }

    public GroupInfo GroupInfo { get; set; }

    public string RootTocPath { get; set; }

    public string TemplateDir { get; set; }

    public string CustomLinkResolver { get; set; }

    public SitemapOptions SitemapOptions { get; set; }

    public bool DisableGitFeatures { get; set; }

    public DocumentBuildParameters Clone() =>
        (DocumentBuildParameters)MemberwiseClone();
}
