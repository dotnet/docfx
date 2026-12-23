// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Docfx.Common;
using Docfx.Plugins;

namespace Docfx.Build.Engine;

/// <summary>
/// Writes the page list of every version and locale site of a build, reports the pages
/// missing from a version or locale, and reports the pages that are served untranslated
/// from a fallback folder. All work on the pages of the groups of one build: builds that
/// run separately per version or locale each write the page lists of their own groups,
/// next to the pages of those groups. The page list of a folder that holds the output
/// folders of several groups keeps the pages the other builds wrote into it, so the lists
/// of all builds combine.
/// </summary>
static class PageListGenerator
{
    private const string PageListFileName = "pages.json";
    private const string HtmlExtension = ".html";
    private const int MaxPagesInMessage = 5;

    /// <summary>
    /// Writes <c>pages.json</c> next to the pages of every group, suggests the pages of the
    /// default group that are missing from the other output folders, and suggests the pages
    /// that are served untranslated from a fallback folder. The page list of a group holds
    /// the <c>.html</c> pages of the group relative to its own output folder.
    /// </summary>
    public static void Generate(IList<DocumentBuildParameters> parameters, Manifest manifest)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(manifest);

        var destinations = GetGroupDestinations(manifest);
        var pagesByGroup = GetPagesByGroup(manifest, destinations);
        AddGroupsWithoutPages(parameters, destinations, pagesByGroup);

        // The groups built into each output folder: groups that share an output folder —
        // e.g. a fallback folder that maps the pages of the default locale — form one
        // documentation set
        var groupsByDestination = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (group, _) in pagesByGroup)
        {
            var destination = destinations[group];
            if (!groupsByDestination.TryGetValue(destination, out var groups))
            {
                groups = groupsByDestination[destination] = [];
            }
            groups.Add(group);
        }

        var pageLists = CollectPageLists(destinations, pagesByGroup);
        WritePageLists(destinations, pageLists);
        SuggestMissingPages(parameters, destinations, pageLists, groupsByDestination);
        SuggestUntranslatedPages(GetUntranslatedByDestination(parameters, destinations, manifest), groupsByDestination);
    }

    /// <summary>
    /// The pages of each output folder that are served untranslated: the pages of the
    /// fallback mappings of the groups built into the folder.
    /// </summary>
    private static Dictionary<string, HashSet<string>> GetUntranslatedByDestination(
        IList<DocumentBuildParameters> parameters,
        Dictionary<string, string> destinations,
        Manifest manifest)
    {
        // The source folders of the fallback mappings of each group: pages built from them
        // are served untranslated from the default locale
        var fallbackFoldersByGroup = parameters
            .Where(p => p.FallbackSourceFolders is { Count: > 0 })
            .ToDictionary(
                p => p.GroupInfo?.Name ?? string.Empty,
                p => p.FallbackSourceFolders.Select(Path.GetFullPath).ToList(),
                StringComparer.OrdinalIgnoreCase);

        if (fallbackFoldersByGroup.Count == 0)
        {
            return [];
        }

        var result = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in manifest.Files)
        {
            var group = file.Group ?? string.Empty;
            if (!fallbackFoldersByGroup.TryGetValue(group, out var fallbackFolders) || !destinations.TryGetValue(group, out var destination))
            {
                continue;
            }

            if (!IsFromFallbackFolder(file, fallbackFolders, manifest.SourceBasePath))
            {
                continue;
            }

            foreach (var output in file.Output.Values)
            {
                var page = GetPage(output?.RelativePath, destination);
                if (page != null)
                {
                    if (!result.TryGetValue(destination, out var pages))
                    {
                        pages = result[destination] = [];
                    }
                    pages.Add(page);
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Whether a file is built from one of the fallback folders of its group.
    /// </summary>
    private static bool IsFromFallbackFolder(ManifestItem file, List<string> fallbackFolders, string sourceBasePath)
    {
        if (string.IsNullOrEmpty(file.SourceRelativePath) || string.IsNullOrEmpty(sourceBasePath))
        {
            return false;
        }

        var sourcePath = Path.GetFullPath(Path.Combine(sourceBasePath, file.SourceRelativePath));
        return fallbackFolders.Any(folder => IsUnderFolder(sourcePath, folder));
    }

    private static bool IsUnderFolder(string path, string folder)
    {
        var separator = Path.DirectorySeparatorChar;
        var comparison = PathUtility.IsPathCaseInsensitive() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return path.StartsWith(folder.TrimEnd(separator, Path.AltDirectorySeparatorChar) + separator, comparison);
    }

    /// <summary>
    /// Adds the groups of the build that generated no page at all, e.g. a locale without any
    /// translated page, with the output folder of their destination and no page: they take
    /// part in the report like the other groups, and get a page list.
    /// </summary>
    private static void AddGroupsWithoutPages(
        IList<DocumentBuildParameters> parameters,
        Dictionary<string, string> destinations,
        Dictionary<string, HashSet<string>> pagesByGroup)
    {
        foreach (var group in parameters.Select(parameter => parameter.GroupInfo).Where(group => !string.IsNullOrEmpty(group?.Name)))
        {
            destinations.TryAdd(group.Name, NormalizePath(group.Destination));
            pagesByGroup.TryAdd(group.Name, []);
        }
    }

    /// <summary>
    /// The output folder of every group of the build, relative to the output folder of the
    /// build, as a normalized path: the groups whose destinations name the same folder,
    /// e.g. <c>.</c> and an omitted destination, get the same one. The files of the group
    /// are written below that folder.
    /// </summary>
    private static Dictionary<string, string> GetGroupDestinations(Manifest manifest)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // The files of the build that belong to no group are written to the output root
            [string.Empty] = string.Empty,
        };

        foreach (var group in manifest.Groups ?? [])
        {
            if (group?.Name != null)
            {
                result[group.Name] = NormalizePath(group.Destination);
            }
        }

        return result;
    }

    /// <summary>
    /// The pages of every group that has any: the <c>.html</c> pages of the group relative
    /// to its own output folder.
    /// </summary>
    private static Dictionary<string, HashSet<string>> GetPagesByGroup(Manifest manifest, IReadOnlyDictionary<string, string> destinations)
    {
        var result = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in manifest.Files)
        {
            var group = file.Group ?? string.Empty;
            if (!destinations.TryGetValue(group, out var destination))
            {
                continue;
            }

            foreach (var output in file.Output.Values)
            {
                // A page of the group, relative to the group's own output folder
                var page = GetPage(output?.RelativePath, destination);
                if (page == null)
                {
                    continue;
                }

                if (!result.TryGetValue(group, out var pages))
                {
                    pages = result[group] = [];
                }
                pages.Add(page);
            }
        }

        return result;
    }

    /// <summary>
    /// The page an output file writes into an output folder, relative to that folder, or
    /// null when the file is not an <c>.html</c> page of the folder. Both paths are
    /// normalized first: the output files of a group declared with <c>dest: "."</c> are
    /// written as <c>./index.html</c>, the ones of a group declared with <c>dest: "./fr"</c>
    /// as <c>./fr/index.html</c>.
    /// </summary>
    private static string GetPage(string relativePath, string destination)
    {
        relativePath = NormalizePath(relativePath);
        destination = NormalizePath(destination);
        if (string.IsNullOrEmpty(relativePath) || !relativePath.EndsWith(HtmlExtension, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return destination.Length == 0 || (relativePath.Length > destination.Length + 1 && relativePath.StartsWith(destination + "/", StringComparison.OrdinalIgnoreCase))
            ? relativePath[(destination.Length == 0 ? 0 : destination.Length + 1)..]
            : null;
    }

    /// <summary>
    /// A path the way the build names the same folder one way: <c>.</c>, <c>./</c> and an
    /// empty path are the output folder of the build, and <c>.\fr</c>, <c>./fr/</c> and
    /// <c>fr</c> are the same folder below it. A path that is not a relative one is kept as
    /// it is.
    /// </summary>
    private static string NormalizePath(string path)
    {
        var normalized = (path ?? string.Empty).Replace('\\', '/').TrimEnd('/');
        return RelativePath.TryParse(normalized)?.ToString() ?? normalized;
    }

    /// <summary>
    /// The page list of every output folder the build writes pages below, relative to that
    /// folder: the output folder of each group, with the pages of the groups built into it
    /// — groups that share an output folder share their page list —, and each folder above
    /// the output folder of a group, with the pages of the groups built below it. A selector
    /// entry can point at such a folder, e.g. the version folder of a combined version and
    /// locale site. The output root is never a folder above: the page list of the root
    /// holds the pages of the files that belong to no group.
    /// </summary>
    internal static Dictionary<string, HashSet<string>> CollectPageLists(
        IReadOnlyDictionary<string, string> destinations,
        IReadOnlyDictionary<string, HashSet<string>> pagesByGroup)
    {
        var pageListFolders = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (group, pages) in pagesByGroup)
        {
            var destination = destinations[group];

            // A group that generated no page gives the output root no page list: a build
            // without pages outside its groups keeps the page list another build wrote there
            if (destination.Length > 0 || pages.Count > 0)
            {
                GetPages(pageListFolders, destination).UnionWith(pages);
            }
        }

        // The groups built without pages take part too: the page lists of the folders above
        // their output folder drop the pages they used to have
        foreach (var destination in destinations.Values.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            for (var folder = destination; ;)
            {
                var slash = folder.LastIndexOf('/');
                if (slash < 0)
                {
                    // The output folder is directly below the output root
                    break;
                }

                var parent = folder[..slash];
                GetPages(pageListFolders, parent).UnionWith(pageListFolders.GetValueOrDefault(destination)?.Select(page => Rebase(page, destination, parent)) ?? []);
                folder = parent;
            }
        }

        return pageListFolders;

        static HashSet<string> GetPages(Dictionary<string, HashSet<string>> pageListFolders, string folder)
        {
            if (!pageListFolders.TryGetValue(folder, out var pages))
            {
                pages = pageListFolders[folder] = [];
            }
            return pages;
        }
    }

    /// <summary>
    /// The path of a page of the <paramref name="from"/> folder, relative to a folder above
    /// it: the page rebased from the output folder of its group to each folder above, e.g.
    /// <c>guide.html</c> of <c>docs/v1/en</c> is <c>en/guide.html</c> to <c>docs/v1</c> and
    /// <c>v1/en/guide.html</c> to <c>docs</c>.
    /// </summary>
    private static string Rebase(string page, string from, string to)
    {
        var path = RelativePath.TryParse(page);
        return path is null ? from[(to.Length + 1)..] + "/" + page : path.Rebase((RelativePath)(from + "/"), (RelativePath)(to + "/"));
    }

    /// <summary>
    /// Writes the page list of each output folder and of each folder above them. The build
    /// owns the page list of the output folder of its groups: the list is the one of this
    /// build, written even when it is empty, so that the list of the previous build doesn't
    /// keep serving pages that no longer exist. A folder above the output folders of
    /// several groups — one another build can add groups to —, keeps the pages the other
    /// builds wrote into it: only the pages of the groups of this build below the folder
    /// are replaced, and an empty list is written only where a list already exists.
    /// </summary>
    private static void WritePageLists(IReadOnlyDictionary<string, string> destinations, Dictionary<string, HashSet<string>> pageListFolders)
    {
        var outputFolders = destinations.Values.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (folder, pages) in pageListFolders)
        {
            if (outputFolders.Contains(folder))
            {
                WritePageList(folder, pages);
                continue;
            }

            var existing = ReadPageList(folder);
            var list = MergeSharedPages(existing ?? [], [.. GetOwnedPrefixes(folder, destinations)], pages);
            if (list.Count > 0 || existing is not null)
            {
                WritePageList(folder, list);
            }
        }
    }

    private static void WritePageList(string folder, HashSet<string> pages)
    {
        var model = new PageListModel { Pages = [.. pages.Order(StringComparer.OrdinalIgnoreCase)] };
        JsonUtility.Serialize(GetPageListFile(folder), model, indented: true);
        Logger.LogVerbose($"Page list of {(folder.Length == 0 ? "." : folder)} is written to {PageListFileName} ({model.Pages.Count} pages).");
    }

    /// <summary>
    /// The page list of a folder that holds the output folders of several groups: the pages
    /// the other builds wrote into the folder, without the pages below the owned path
    /// prefixes — the output folders of the groups of this build —, and the pages of the
    /// groups of this build.
    /// </summary>
    internal static HashSet<string> MergeSharedPages(IEnumerable<string> existing, IReadOnlyCollection<string> ownedPrefixes, IEnumerable<string> pages)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var page in existing)
        {
            if (!ownedPrefixes.Any(prefix => page.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            {
                result.Add(page);
            }
        }

        result.UnionWith(pages);
        return result;
    }

    /// <summary>
    /// The path prefixes, relative to a folder, of the output folders of the groups of the
    /// build below it, each ending with `/`: the pages of these groups in the page list of
    /// the folder are the ones this build writes.
    /// </summary>
    private static IEnumerable<string> GetOwnedPrefixes(string folder, IReadOnlyDictionary<string, string> destinations)
    {
        return destinations.Values
            .Where(destination => destination.Length > folder.Length + 1 && destination.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase))
            .Select(destination => destination[(folder.Length + 1)..] + "/");
    }

    /// <summary>
    /// The page list another build wrote into the folder, or null when the folder has none.
    /// A page list that can't be read counts as an empty one, which the list of this build
    /// replaces.
    /// </summary>
    private static HashSet<string> ReadPageList(string folder)
    {
        var file = GetPageListFile(folder);
        if (!EnvironmentContext.FileAbstractLayer.Exists(file))
        {
            return null;
        }

        try
        {
            return [.. JsonUtility.Deserialize<PageListModel>(file)?.Pages ?? []];
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or IOException)
        {
            return [];
        }
    }

    private static string GetPageListFile(string folder)
    {
        return folder.Length == 0 ? PageListFileName : $"{folder}/{PageListFileName}";
    }

    /// <summary>
    /// Suggests the pages of the default group that are missing from the other output
    /// folders: the report compares output folders, so groups that share one — e.g. a
    /// fallback folder that maps the pages of the default locale — are compared as one
    /// documentation set.
    /// </summary>
    private static void SuggestMissingPages(
        IList<DocumentBuildParameters> parameters,
        Dictionary<string, string> destinations,
        IReadOnlyDictionary<string, HashSet<string>> pageLists,
        Dictionary<string, List<string>> groupsByDestination)
    {
        var defaultGroups = parameters
            .Where(p => p.GroupInfo?.Default == true && !string.IsNullOrEmpty(p.GroupInfo?.Name))
            .Select(p => p.GroupInfo.Name)
            .ToList();

        if (defaultGroups.Count == 0)
        {
            return;
        }

        if (defaultGroups.Count > 1)
        {
            Logger.LogWarning(
                $"More than one group is marked as the default: {string.Join(", ", defaultGroups)}. Comparing the pages of the other output folders with the first one: {defaultGroups[0]}.",
                code: WarningCodes.Build.DuplicateDefaultGroups);
        }

        var defaultGroup = defaultGroups[0];
        var defaultDestination = destinations[defaultGroup];
        var defaultPages = pageLists.GetValueOrDefault(defaultDestination) ?? [];

        foreach (var (destination, groups) in groupsByDestination)
        {
            if (string.Equals(destination, defaultDestination, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // A group that generated no page in the output root gives it no page list
            var pages = pageLists.GetValueOrDefault(destination) ?? [];
            var missing = defaultPages.Where(page => !pages.Contains(page)).Order(StringComparer.OrdinalIgnoreCase).ToList();
            if (missing.Count == 0)
            {
                continue;
            }

            Logger.LogSuggestion(
                $"{Plural(missing.Count, "page", "pages")} of the default group '{defaultGroup}' {(missing.Count == 1 ? "is" : "are")} missing from {DestinationDescription(destination, groups)}: {JoinPages(missing)}.",
                code: SuggestionCodes.Versioning.MissingPages);
        }
    }

    private static void SuggestUntranslatedPages(
        Dictionary<string, HashSet<string>> untranslatedByDestination,
        Dictionary<string, List<string>> groupsByDestination)
    {
        foreach (var (destination, pages) in untranslatedByDestination)
        {
            if (pages.Count == 0 || !groupsByDestination.TryGetValue(destination, out var groups))
            {
                continue;
            }

            var untranslated = pages.Order(StringComparer.OrdinalIgnoreCase).ToList();
            Logger.LogSuggestion(
                $"{Plural(untranslated.Count, "page", "pages")} of {DestinationDescription(destination, groups)} {(untranslated.Count == 1 ? "is" : "are")} served untranslated from a fallback folder: {JoinPages(untranslated)}.",
                code: SuggestionCodes.Versioning.UntranslatedPages);
        }
    }

    /// <summary>
    /// Describes an output folder for the report: by the group that is built into it, or by
    /// the folder itself when several groups share it.
    /// </summary>
    private static string DestinationDescription(string destination, List<string> groups)
    {
        return groups.Count == 1 ? GroupDescription(groups[0]) :
            destination.Length == 0 ? "the site root" : $"the pages written to '{destination}'";
    }

    private static string GroupDescription(string group)
    {
        return string.IsNullOrEmpty(group) ? "the site root" : $"group '{group}'";
    }

    private static string JoinPages(IReadOnlyList<string> pages)
    {
        return pages.Count <= MaxPagesInMessage
            ? string.Join(", ", pages)
            : $"{string.Join(", ", pages.Take(MaxPagesInMessage))} and {pages.Count - MaxPagesInMessage} more";
    }

    private static string Plural(int count, string singular, string plural) => count == 1 ? singular : plural;
}
