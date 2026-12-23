// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Collections.Immutable;

using Docfx.Common;
using Docfx.DataContracts.Common;
using Docfx.Exceptions;
using Docfx.MarkdigEngine.Extensions;
using Docfx.Plugins;

namespace Docfx.Build.Engine;

public sealed class DocumentBuildContext : IDocumentBuildContext
{
    private readonly ConcurrentDictionary<string, TocInfo> _tableOfContents = new(FilePathComparer.OSPlatformSensitiveStringComparer);
    private readonly Task<IXRefContainerReader> _reader;

    public DocumentBuildContext(DocumentBuildParameters parameters, CancellationToken cancellationToken)
    {
        BuildOutputFolder = Path.Combine(Path.GetFullPath(EnvironmentContext.BaseDirectory), parameters.OutputBaseDir);
        VersionName = parameters.VersionName;
        ApplyTemplateSettings = parameters.ApplyTemplateSettings;
        HrefGenerator = parameters.ApplyTemplateSettings?.HrefGenerator;
        AllSourceFiles = GetAllSourceFiles(parameters.Files.EnumerateFiles(), parameters.FallbackSourceFolders);
        GroupInfo = parameters.GroupInfo;
        MaxParallelism = parameters.MaxParallelism;
        FallbackXRefSpecs = parameters.FallbackXRefSpecs;

        if (parameters.XRefMaps.Length > 0)
        {
            // Note: `_reader` task is processed asyncronously and await is called later. So OperationCancellationException is not thrown by this lines.
            _reader = new XRefCollection(
                from u in parameters.XRefMaps
                select new Uri(u, UriKind.RelativeOrAbsolute)).GetReaderAsync(parameters.Files.DefaultBaseDir, parameters.MarkdownEngineParameters?.FallbackFolders, cancellationToken);
        }
        RootTocPath = parameters.RootTocPath;

        if (!string.IsNullOrEmpty(parameters.VersionDir) && Path.IsPathRooted(parameters.VersionDir))
        {
            throw new ArgumentException("VersionDir cannot be rooted.", nameof(parameters));
        }
        var versionDir = parameters.VersionDir;
        if (!string.IsNullOrEmpty(versionDir))
        {
            versionDir = versionDir.Replace('\\', '/');
            if (!versionDir.EndsWith('/'))
            {
                versionDir += "/";
            }
        }
        VersionFolder = versionDir;
        CancellationToken = cancellationToken;
        FileGroups = parameters.FileGroups;
        XRefSpecMapsByGroup = CreateXrefSpecMapsByGroup(parameters.FileGroups);
        DefaultGroupName = parameters.FileGroups?.Values
            .FirstOrDefault(fileGroup => fileGroup.Group?.Default == true)?.Group?.Name;
    }

    /// <summary>
    /// The uid maps of a one-round build, by group name: the uids a group's pages define
    /// stay apart from the ones of the other groups, so the same uid can exist in several
    /// groups, and a uid resolves from the group of the page that references it, then from
    /// the default group. Null when the build runs one round per group.
    /// </summary>
    internal Dictionary<string, ConcurrentDictionary<string, XRefSpec>> XRefSpecMapsByGroup { get; }

    /// <summary>
    /// The name of the group marked as the default of a one-round build, the fallback of
    /// the uids of every other group. Null when no group is marked, and for builds that
    /// run one round per group.
    /// </summary>
    internal string DefaultGroupName { get; }

    /// <summary>
    /// The group each file was collected for, by the path it was collected under. Null
    /// for builds that run one round per group.
    /// </summary>
    internal IReadOnlyDictionary<string, FileGroup> FileGroups { get; }

    private static Dictionary<string, ConcurrentDictionary<string, XRefSpec>> CreateXrefSpecMapsByGroup(
        Dictionary<string, FileGroup> fileGroups)
    {
        if (fileGroups is not { Count: > 0 })
        {
            return null;
        }

        // One map per group, and one for the files that belong to no group
        var maps = fileGroups.Values
            .Select(fileGroup => fileGroup.Group?.Name)
            .Distinct()
            .ToDictionary(name => name ?? string.Empty, _ => new ConcurrentDictionary<string, XRefSpec>());
        maps[string.Empty] = new();
        return maps;
    }

    /// <summary>
    /// The group the file was collected for, looked up by its path: the <c>~</c> prefix of
    /// the working folder is accepted, as the file keys carry it. Null when the build runs
    /// one round per group, or the file belongs to no group.
    /// </summary>
    internal FileGroup GetFileGroup(string file)
    {
        if (FileGroups is not { Count: > 0 } || string.IsNullOrEmpty(file))
        {
            return null;
        }

        var normalized = file.Replace('\\', '/');
        if (normalized.StartsWith("~/", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        return FileGroups.TryGetValue(normalized, out var fileGroup) ? fileGroup : null;
    }

    /// <summary>
    /// The monikers a page covers: the ones the <c>monikerRange</c> map assigns its file by
    /// its path, unioned with the ones its moniker zones evaluate to, in the order they
    /// first appear. Null when the page covers none.
    /// </summary>
    internal List<string> ComputeFileMonikers(string localPathFromRoot, object content)
    {
        if (MonikerDefinition == null)
        {
            return null;
        }

        List<string> monikers = null;
        if (MonikerRangeMap?.GetMonikers(localPathFromRoot) is { Count: > 0 } fileMonikers)
        {
            monikers = fileMonikers;
        }

        if (content is IDictionary<string, object> model
            && model.TryGetValue(DataContracts.Common.Constants.PropertyName.Conceptual, out var conceptual)
            && conceptual is string html
            && MonikerZones.GetMonikers(html) is { Count: > 0 } zones)
        {
            monikers ??= [];
            foreach (var name in zones)
            {
                if (!monikers.Contains(name))
                {
                    monikers.Add(name);
                }
            }
        }

        return monikers;
    }

    #region Constructors that used by test code.

    internal DocumentBuildContext(string buildOutputFolder)
        : this(buildOutputFolder, [], [], [], 1, Directory.GetCurrentDirectory(), string.Empty, null, null) { }

    private DocumentBuildContext(string buildOutputFolder, IEnumerable<FileAndType> allSourceFiles, ImmutableArray<string> externalReferencePackages, ImmutableArray<string> xrefMaps, int maxParallelism, string baseFolder, string versionName, ApplyTemplateSettings applyTemplateSetting, string rootTocPath)
        : this(buildOutputFolder, allSourceFiles, externalReferencePackages, xrefMaps, maxParallelism, baseFolder, versionName, applyTemplateSetting, rootTocPath, null, null) { }

    private DocumentBuildContext(
        string buildOutputFolder,
        IEnumerable<FileAndType> allSourceFiles,
        ImmutableArray<string> externalReferencePackages,
        ImmutableArray<string> xrefMaps,
        int maxParallelism,
        string baseFolder,
        string versionName,
        ApplyTemplateSettings applyTemplateSetting,
        string rootTocPath,
        string versionFolder,
        GroupInfo groupInfo)
    {
        BuildOutputFolder = buildOutputFolder;
        VersionName = versionName;
        ApplyTemplateSettings = applyTemplateSetting;
        HrefGenerator = applyTemplateSetting?.HrefGenerator;
        AllSourceFiles = GetAllSourceFiles(allSourceFiles, []);
        ExternalReferencePackages = externalReferencePackages;
        GroupInfo = groupInfo;
        MaxParallelism = maxParallelism;
        if (xrefMaps.Length > 0)
        {
            _reader = new XRefCollection(
                from u in xrefMaps
                select new Uri(u, UriKind.RelativeOrAbsolute)).GetReaderAsync(baseFolder);
        }
        RootTocPath = rootTocPath;
        if (!string.IsNullOrEmpty(versionFolder) && Path.IsPathRooted(versionFolder))
        {
            throw new ArgumentException("Path cannot be rooted.", nameof(versionFolder));
        }
        if (!string.IsNullOrEmpty(versionFolder))
        {
            versionFolder = versionFolder.Replace('\\', '/');
            if (!versionFolder.EndsWith('/'))
            {
                versionFolder += "/";
            }
        }
        VersionFolder = versionFolder;
    }
    #endregion

    public string BuildOutputFolder { get; }

    public string VersionName { get; }

    public string VersionFolder { get; }

    public GroupInfo GroupInfo { get; }

    public ApplyTemplateSettings ApplyTemplateSettings { get; set; }

    public ImmutableArray<string> ExternalReferencePackages { get; } = [];

    public ImmutableDictionary<string, FileAndType> AllSourceFiles { get; }

    public int MaxParallelism { get; }

    public ConcurrentDictionary<string, string> FileMap { get; } = new(FilePathComparer.OSPlatformSensitiveStringComparer);

    public ConcurrentDictionary<string, XRefSpec> XRefSpecMap { get; } = new();

    /// <summary>
    /// The uids the default group of the build defines, as the fallback of the uids of this
    /// group: a uid that this group doesn't define resolves to the page of the default
    /// group. Null for the default group itself and for builds without one.
    /// </summary>
    public ConcurrentDictionary<string, XRefSpec> FallbackXRefSpecs { get; }

    /// <summary>
    /// The monikers the pages of the build cover, by file key: the union of the monikers
    /// their moniker zones evaluate to.
    /// </summary>
    public ConcurrentDictionary<string, List<string>> FileMonikers { get; } = new(FilePathComparer.OSPlatformSensitiveStringComparer);

    /// <summary>
    /// The definition of the monikers the documentation set covers. Null when no moniker
    /// definition is configured.
    /// </summary>
    public MonikerDefinition MonikerDefinition { get; set; }

    /// <summary>
    /// The <c>monikerRange</c> map of the build, its ranges evaluated against the
    /// definition: the monikers a file covers, by its path. Null when no map is configured.
    /// </summary>
    internal MonikerRangeMap MonikerRangeMap { get; set; }

    /// <summary>
    /// The <c>routes</c> map of the build: where a file is published, by where it comes
    /// from. Null when no route is configured.
    /// </summary>
    internal Routes Routes { get; set; }

    public ConcurrentDictionary<string, HashSet<string>> TocMap { get; } = new(FilePathComparer.OSPlatformSensitiveStringComparer);

    public HashSet<string> XRef { get; } = [];

    public string RootTocPath { get; }

    public IMarkdownService MarkdownService { get; set; }

    public ICustomHrefGenerator HrefGenerator { get; }

    public CancellationToken CancellationToken { get; } = CancellationToken.None;

    internal ConcurrentBag<ManifestItem> ManifestItems { get; } = [];

    private ConcurrentDictionary<string, XRefSpec> ExternalXRefSpec { get; } = new();

    private ConcurrentDictionary<string, object> UnknownUids { get; } = new();

    public void ReportExternalXRefSpec(XRefSpec spec)
    {
        if (string.IsNullOrWhiteSpace(spec.Uid))
        {
            return;
        }

        ExternalXRefSpec.AddOrUpdate(
            spec.Uid,
            spec,
            (uid, old) => old + spec);
    }

    public void ResolveExternalXRefSpec()
    {
        Task.WaitAll([
            Task.Run(ResolveExternalXRefSpecForSpecs),
            Task.Run(ResolveExternalXRefSpecForNoneSpecsAsync)
        ], CancellationToken);
    }

    private void ResolveExternalXRefSpecForSpecs()
    {
        foreach (var item in from spec in ExternalXRefSpec.Values
                             where spec.Href == null && spec.IsSpec
                             select spec.Uid)
        {
            UnknownUids.TryAdd(item, null);
        }
    }

    public void ResolveExternalXRefSpecForNoneSpecsAsync()
    {
        // remove internal xref.
        var uidList =
            (from uid in XRef
             where !ExternalXRefSpec.ContainsKey(uid) && !XRefSpecMap.ContainsKey(uid)
             select uid)
            .Concat(
             from spec in ExternalXRefSpec.Values
             where spec.Href == null && !spec.IsSpec && !XRefSpecMap.ContainsKey(spec.Uid)
             select spec.Uid)
            .ToList();

        if (uidList.Count == 0)
        {
            return;
        }
        uidList = ResolveByXRefMaps(uidList, ExternalXRefSpec);
        if (uidList.Count > 0)
        {
            uidList = ResolveByExternalReferencePackages(uidList, ExternalXRefSpec);
        }

        Logger.LogVerbose($"{uidList.Count} uids are unresolved.");

        foreach (var uid in uidList)
        {
            UnknownUids.TryAdd(uid, null);
        }
    }

    private List<string> ResolveByExternalReferencePackages(List<string> uidList, ConcurrentDictionary<string, XRefSpec> externalXRefSpec)
    {
        if (ExternalReferencePackages.Length == 0)
        {
            return uidList;
        }

        var oldSpecCount = externalXRefSpec.Count;
        var list = new List<string>();
        using (var externalReferences = new ExternalReferencePackageCollection(ExternalReferencePackages, MaxParallelism, CancellationToken))
        {
            foreach (var uid in uidList)
            {
                var spec = GetExternalReference(externalReferences, uid);
                if (spec != null)
                {
                    externalXRefSpec.AddOrUpdate(uid, spec, (_, old) => old + spec);
                }
                else
                {
                    list.Add(uid);
                }
            }
        }

        Logger.LogInfo($"{externalXRefSpec.Count - oldSpecCount} external references found in {ExternalReferencePackages.Length} packages.");
        return list;
    }

    private List<string> ResolveByXRefMaps(List<string> uidList, ConcurrentDictionary<string, XRefSpec> externalXRefSpec)
    {
        if (_reader == null)
        {
            return uidList;
        }
        var reader = _reader.Result;
        var list = new List<string>();
        foreach (var uid in uidList)
        {
            var spec = reader.Find(uid);
            if (spec != null)
            {
                externalXRefSpec.AddOrUpdate(uid, spec, (_, old) => old + spec);
            }
            else
            {
                list.Add(uid);
            }
        }
        Logger.LogInfo($"{uidList.Count - list.Count} external references found in xref maps.");
        return list;
    }

    public string GetFilePath(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        if (key.Length == 0)
        {
            throw new ArgumentException("Key cannot be empty.", nameof(key));
        }

        var filePath = FileMap.GetValueOrDefault(key);
        if (filePath != null)
        {
            return filePath;
        }

        // A file from another folder is registered under the path it has there, while its output
        // file is registered under its own path
        if (AllSourceFiles.TryGetValue(key, out var file))
        {
            return FileMap.GetValueOrDefault(((RelativePath)file.File).GetPathFromWorkingFolder());
        }

        return null;
    }

    // TODO: use this method instead of directly accessing FileMap
    public void SetFilePath(string key, string filePath)
    {
        FileMap[key] = filePath;
    }

    /// <summary>
    /// The monikers the page covers, from the moniker zones of its content, evaluated
    /// against the moniker definition of the build: null when the page has no zones, and
    /// an empty list when it has zones but every one of them is dropped — the page covers
    /// no moniker and shows only its content outside the zones.
    /// </summary>
    public IReadOnlyList<string> GetFileMonikers(string key)
    {
        return key == null ? null : FileMonikers.GetValueOrDefault(key);
    }

    public string UpdateHref(string href)
    {
        ArgumentNullException.ThrowIfNull(href);

        return UpdateHrefCore(href, null);
    }

    public string UpdateHref(string href, RelativePath fromFile)
    {
        ArgumentNullException.ThrowIfNull(href);

        if (fromFile != null && !fromFile.IsFromWorkingFolder())
        {
            throw new ArgumentException("File must be from working folder (i.e. start with '~/').", nameof(fromFile));
        }
        return UpdateHrefCore(href, fromFile);
    }

    private string UpdateHrefCore(string href, RelativePath fromFile)
    {
        if (href.Length == 0)
        {
            return string.Empty;
        }
        var path = UriUtility.GetPath(href);
        if (path.Length == 0)
        {
            return href;
        }
        var qf = UriUtility.GetQueryStringAndFragment(href);
        var rp = RelativePath.TryParse(path);
        if (rp == null || !rp.IsFromWorkingFolder())
        {
            return href;
        }
        if (!FileMap.TryGetValue(rp.UrlDecode(), out string filePath))
        {
            return href;
        }
        string modifiedPath;
        if (fromFile == null)
        {
            modifiedPath = ((RelativePath)filePath).UrlEncode();
        }
        else
        {
            modifiedPath = ((RelativePath)filePath - fromFile).UrlEncode();
        }
        return modifiedPath + qf;
    }

    // TODO: use this method instead of directly accessing UidMap
    public void RegisterInternalXrefSpec(XRefSpec xrefSpec)
    {
        AddSpec(XRefSpecMap, xrefSpec, null);
    }

    /// <summary>
    /// Registers the uid a page of the group defines, in the uid map of its group: the
    /// uids of a one-round build stay apart per group, so the same uid can be defined in
    /// several of them. The uid carries the monikers the page covers — the versions it
    /// applies to.
    /// </summary>
    internal void RegisterXrefSpec(XRefSpec xrefSpec, string group, List<string> monikers)
    {
        if (XRefSpecMapsByGroup == null)
        {
            AddSpec(XRefSpecMap, xrefSpec, monikers);
            return;
        }

        AddSpec(XRefSpecMapsByGroup[group ?? string.Empty], xrefSpec, monikers);
    }

    private void AddSpec(ConcurrentDictionary<string, XRefSpec> map, XRefSpec xrefSpec, List<string> monikers)
    {
        ArgumentNullException.ThrowIfNull(xrefSpec);

        if (string.IsNullOrEmpty(xrefSpec.Href))
        {
            throw new ArgumentException("Href for xref spec must contain value");
        }
        if (!PathUtility.IsRelativePath(xrefSpec.Href))
        {
            throw new ArgumentException("Only relative href path is supported");
        }

        // The monikers the page covers — kept when the page covers none but its model
        // declares them, as a model's own monikers metadata
        if (monikers is { Count: > 0 })
        {
            xrefSpec.Monikers = monikers;
        }
        map.AddOrUpdate(xrefSpec.Uid, xrefSpec, (_, old) => ResolveUidConflict(old, xrefSpec));
    }

    /// <summary>
    /// Resolves two pages defining the same uid:
    /// <list type="bullet">
    /// <item>the pages publish at one path: they are versions of one uid, and the page —
    /// the one the routes merge — covers the union of their monikers. The first of them
    /// stays, its uid follows the page.</item>
    /// <item>the pages cover monikers and publish at different paths: a reference to the
    /// uid couldn't tell which page to open, for the versions they share and the ones
    /// they don't — an error.</item>
    /// <item>otherwise the duplicate is reported, and the page with the smaller href
    /// stays, as it always was.</item>
    /// </list>
    /// </summary>
    private XRefSpec ResolveUidConflict(XRefSpec old, XRefSpec added)
    {
        if (FileMap.TryGetValue(old.Href, out var oldOutput)
            && FileMap.TryGetValue(added.Href, out var addedOutput)
            && FilePathComparer.OSPlatformSensitiveStringComparer.Equals(oldOutput, addedOutput))
        {
            return FilePathComparer.OSPlatformSensitiveStringComparer.Compare(old.Href, added.Href) > 0 ? added : old;
        }

        if (old.Monikers is { Count: > 0 } && added.Monikers is { Count: > 0 })
        {
            throw new DocumentException(
                $"Uid({old.Uid}) is defined by \"{((RelativePath)old.Href).RemoveWorkingFolder()}\" and \"{((RelativePath)added.Href).RemoveWorkingFolder()}\", which cover versions at different paths: a reference to the uid couldn't tell which page to open. Publish the pages at one path so they merge, or build them in different groups.");
        }

        Logger.LogWarning($"Uid({old.Uid}) has already been defined in {((RelativePath)old.Href).RemoveWorkingFolder()}.",
            code: WarningCodes.Build.DuplicateUids);
        return FilePathComparer.OSPlatformSensitiveStringComparer.Compare(old.Href, added.Href) > 0 ? added : old;
    }

    public void RegisterInternalXrefSpecBookmark(string uid, string bookmark)
    {
        ArgumentNullException.ThrowIfNull(uid);

        if (uid.Length == 0)
        {
            throw new ArgumentException("Uid cannot be empty", nameof(uid));
        }

        ArgumentNullException.ThrowIfNull(bookmark);
        if (bookmark.Length == 0)
        {
            return;
        }

        if (XRefSpecMap.TryGetValue(uid, out XRefSpec xref))
        {
            xref.Href = UriUtility.GetNonFragment(xref.Href) + "#" + bookmark;
        }
        else
        {
            throw new DocfxException($"Xref spec with uid {uid} not found. Can't register bookmark {bookmark} to it.");
        }
    }

    /// <summary>
    /// Registers the bookmark of a uid a page of the group defines, on the spec of its own
    /// group, or of the default group.
    /// </summary>
    internal void RegisterXrefSpecBookmark(string uid, string bookmark, string group)
    {
        if (XRefSpecMapsByGroup == null)
        {
            RegisterInternalXrefSpecBookmark(uid, bookmark);
            return;
        }

        ArgumentNullException.ThrowIfNull(uid);
        if (uid.Length == 0)
        {
            throw new ArgumentException("Uid cannot be empty", nameof(uid));
        }

        if (XRefSpecMapsByGroup[group ?? string.Empty].TryGetValue(uid, out var xref)
            || (DefaultGroupName != null && XRefSpecMapsByGroup[DefaultGroupName].TryGetValue(uid, out xref)))
        {
            xref.Href = UriUtility.GetNonFragment(xref.Href) + "#" + bookmark;
        }
        else
        {
            throw new DocfxException($"Xref spec with uid {uid} not found. Can't register bookmark {bookmark} to it.");
        }
    }

    public XRefSpec GetXrefSpec(string uid)
    {
        ArgumentNullException.ThrowIfNull(uid);

        if (string.IsNullOrWhiteSpace(uid))
        {
            return null;
        }

        if (XRefSpecMap.TryGetValue(uid, out XRefSpec xref))
        {
            return xref;
        }

        // The uids of a one-round build live in the map of their group: the default group
        // first, then the others in the order of the groups of the config
        if (XRefSpecMapsByGroup != null)
        {
            foreach (var map in XRefSpecMapsInFallbackOrder())
            {
                if (map.TryGetValue(uid, out xref))
                {
                    return xref;
                }
            }
        }

        // A uid that no page of this group defines resolves from the default group, the
        // source the closest to this documentation set, before the external xref maps
        if (FallbackXRefSpecs != null && FallbackXRefSpecs.TryGetValue(uid, out xref))
        {
            return xref;
        }

        if (ExternalXRefSpec.TryGetValue(uid, out xref))
        {
            return xref;
        }

        if (UnknownUids.ContainsKey(uid))
        {
            return null;
        }

        if (_reader != null)
        {
            xref = _reader.Result.Find(uid);
            if (xref != null)
            {
                return ExternalXRefSpec.AddOrUpdate(uid, xref, (_, old) => old + xref);
            }
        }

        if (ExternalReferencePackages.Length > 0)
        {
            using (var externalReferences = new ExternalReferencePackageCollection(ExternalReferencePackages, MaxParallelism, CancellationToken))
            {
                xref = GetExternalReference(externalReferences, uid);
            }
            if (xref != null)
            {
                return ExternalXRefSpec.AddOrUpdate(uid, xref, (_, old) => old + xref);
            }
        }

        UnknownUids.TryAdd(uid, null);
        return null;
    }

    /// <summary>
    /// The uid a page of the group references: the one its own group defines, then the one
    /// the default group defines — the same chain a build that runs one round per group
    /// resolves through.
    /// </summary>
    internal XRefSpec GetXrefSpec(string uid, string group)
    {
        if (XRefSpecMapsByGroup == null || string.IsNullOrWhiteSpace(uid))
        {
            return GetXrefSpec(uid);
        }

        if (XRefSpecMapsByGroup[group ?? string.Empty].TryGetValue(uid, out var xref))
        {
            return xref;
        }

        if (DefaultGroupName != null && XRefSpecMapsByGroup[DefaultGroupName].TryGetValue(uid, out xref))
        {
            return xref;
        }

        return GetXrefSpec(uid);
    }

    private IEnumerable<ConcurrentDictionary<string, XRefSpec>> XRefSpecMapsInFallbackOrder()
    {
        return XRefSpecMapsByGroup
            .OrderBy(pair => pair.Key == DefaultGroupName ? 0 : 1)
            .Select(pair => pair.Value);
    }

    /// <summary>
    /// All the uid specs of the build: the ones of every group of a one-round build, and
    /// the ones of the round otherwise.
    /// </summary>
    internal IEnumerable<XRefSpec> AllXRefSpecs()
    {
        if (XRefSpecMapsByGroup == null)
        {
            return XRefSpecMap.Values;
        }

        return XRefSpecMap.Values.Concat(XRefSpecMapsByGroup.Values.SelectMany(map => map.Values));
    }

    /// <summary>
    /// The uid specs the groups of a later round resolve through: the ones of the default
    /// group of a one-round build, and the ones of the round otherwise.
    /// </summary>
    internal ConcurrentDictionary<string, XRefSpec> DefaultXRefSpecs()
    {
        if (XRefSpecMapsByGroup == null)
        {
            return XRefSpecMap;
        }

        return XRefSpecMapsByGroup.TryGetValue(DefaultGroupName ?? string.Empty, out var map) ? map : XRefSpecMap;
    }

    public IImmutableList<string> GetTocFileKeySet(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        if (TocMap.TryGetValue(key, out HashSet<string> sets))
        {
            return sets.ToImmutableArray();
        }

        return null;
    }

    public void RegisterToc(string tocFileKey, string fileKey)
    {
        ArgumentException.ThrowIfNullOrEmpty(fileKey);
        ArgumentException.ThrowIfNullOrEmpty(tocFileKey);

        TocMap.AddOrUpdate(
            fileKey,
            new HashSet<string>(FilePathComparer.OSPlatformSensitiveRelativePathComparer) { tocFileKey },
            (k, v) =>
            {
                lock (v)
                {
                    v.Add(tocFileKey);
                }
                return v;
            });
    }

    public void RegisterTocInfo(TocInfo toc)
    {
        _tableOfContents[toc.TocFileKey] = toc;
    }

    public IImmutableList<TocInfo> GetTocInfo()
    {
        return _tableOfContents.Values.ToImmutableList();
    }

    private static ImmutableDictionary<string, FileAndType> GetAllSourceFiles(IEnumerable<FileAndType> allSourceFiles, IEnumerable<string> fallbackSourceFolders)
    {
        var dict = new Dictionary<string, FileAndType>(FilePathComparer.OSPlatformSensitiveStringComparer);
        foreach (var item in allSourceFiles)
        {
            var path = (string)((RelativePath)item.File).GetPathFromWorkingFolder();
            if (dict.TryGetValue(path, out FileAndType ft))
            {
                if (FilePathComparer.OSPlatformSensitiveStringComparer.Equals(ft.BaseDir, item.BaseDir) &&
                    FilePathComparer.OSPlatformSensitiveStringComparer.Equals(ft.File, item.File))
                {
                    if (ft.Type >= item.Type)
                    {
                        Logger.LogWarning($"Ignored duplicate file {Path.Combine(item.BaseDir, item.File)}.");
                        continue;
                    }
                    else
                    {
                        Logger.LogWarning($"Ignored duplicate file {Path.Combine(ft.BaseDir, ft.File)}.");
                    }
                }
                else
                {
                    if (ft.Type >= item.Type)
                    {
                        Logger.LogWarning($"Ignored conflict file {Path.Combine(item.BaseDir, item.File)} for {path} by {Path.Combine(ft.BaseDir, ft.File)}.");
                        continue;
                    }
                    else
                    {
                        Logger.LogWarning($"Ignored conflict file {Path.Combine(ft.BaseDir, ft.File)} for {path} by {Path.Combine(item.BaseDir, item.File)}.");
                    }
                }
            }
            dict[path] = item;
        }
        AddFilesFromOtherFolders(dict, fallbackSourceFolders);
        return dict.ToImmutableDictionary(FilePathComparer.OSPlatformSensitiveStringComparer);
    }

    /// <summary>
    /// Registers the files of the fallback folders of a destination also under the path they would
    /// have in the other source folders of the destination, and the files of these folders under
    /// their path in a fallback folder, as long as no file has that path. A link is resolved from
    /// the folder of the file that contains it, so this makes the pages that a locale doesn't
    /// translate reachable from its own pages, and its translated pages from the folder of the
    /// default locale. Source folders that only share a destination are left alone.
    /// </summary>
    private static void AddFilesFromOtherFolders(Dictionary<string, FileAndType> sourceFiles, IEnumerable<string> fallbackSourceFolders)
    {
        if (!fallbackSourceFolders.Any())
        {
            return;
        }

        var files = sourceFiles.Values.Where(f => f.Type != DocumentType.Overwrite).ToArray();

        // The source folders that each destination is mapped from
        var sources = files
            .GroupBy(f => (RelativePath)f.DestinationDir)
            .ToDictionary(group => group.Key, group => group.Select(f => f.SourceDir).Distinct().ToArray());
        if (sources.Values.All(folders => folders.Length <= 1))
        {
            return;
        }

        var fallbackFolders = new HashSet<string>(
            fallbackSourceFolders.Select(FolderKey),
            FilePathComparer.OSPlatformSensitiveStringComparer);

        // Whether the files of each source folder come from a fallback mapping
        var fromFallback = files
            .GroupBy(f => f.SourceDir)
            .ToDictionary(
                group => group.Key,
                group => fallbackFolders.Contains(FolderKey(Path.Combine(group.First().BaseDir, group.Key))));

        foreach (var file in files)
        {
            // The path of the file from its source folder is also its path from the destination
            var pathFromDestination = (RelativePath)file.File - (RelativePath)file.SourceDir;
            foreach (var source in sources[(RelativePath)file.DestinationDir])
            {
                // A file is found from another folder only through a fallback mapping: that of
                // the file or that of the other folder
                if (source != file.SourceDir && fromFallback[source] != fromFallback[file.SourceDir])
                {
                    sourceFiles.TryAdd(((RelativePath)source + pathFromDestination).GetPathFromWorkingFolder(), file);
                }
            }
        }
    }

    /// <summary>
    /// A folder as a full path without its ending separator, to tell folders apart.
    /// </summary>
    private static string FolderKey(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

    private static XRefSpec GetExternalReference(ExternalReferencePackageCollection externalReferences, string uid)
    {
        if (!externalReferences.TryGetReference(uid, out ReferenceViewModel vm))
        {
            return null;
        }
        return YamlUtility.ConvertTo<XRefSpec>(vm);
    }
}
