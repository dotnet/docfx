// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Docfx.Common;
using Docfx.Plugins;

namespace Docfx.Build.Engine;

/// <summary>
/// Writes the page list of every version and locale site of a build, and reports the pages
/// missing from a version or locale. Both work on the pages of the groups of one build:
/// builds that run separately per version or locale each write the page lists of their own
/// groups, next to the pages of those groups, so the lists of all builds combine.
/// </summary>
static class PageListGenerator
{
    private const string PageListFileName = "pages.json";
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

        var destinations = ManifestPages.GetGroupDestinations(manifest);
        var pagesByGroup = ManifestPages.GetPagesByGroup(manifest, destinations);

        // The pages of each output folder: the union of the pages of the groups built into
        // it, and the groups built into each of them
        var pagesByDestination = ManifestPages.GetPagesByDestination(destinations, pagesByGroup);
        var groupsByDestination = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (group, _) in pagesByGroup)
        {
            var destination = destinations[group];
            groupsByDestination.TryAdd(destination, []);
            groupsByDestination[destination].Add(group);
        }

        WritePageLists(pagesByDestination);
        SuggestMissingPages(parameters, destinations, pagesByDestination, groupsByDestination);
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
        foreach (var file in manifest.Files ?? [])
        {
            var group = file.Group ?? string.Empty;
            if (!fallbackFoldersByGroup.TryGetValue(group, out var fallbackFolders) || !destinations.TryGetValue(group, out var destination))
            {
                continue;
            }

            var untranslated = IsFromFallbackFolder(file, fallbackFolders, manifest.SourceBasePath);
            if (!untranslated)
            {
                continue;
            }

            foreach (var output in file.Output.Values)
            {
                var page = ManifestPages.GetPage(output?.RelativePath, destination);
                if (page != null)
                {
                    if (!result.TryGetValue(destination, out var pages))
                    {
                        pages = result[destination] = new(StringComparer.OrdinalIgnoreCase);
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

    private static void WritePageLists(Dictionary<string, HashSet<string>> pagesByDestination)
    {
        var pageListFolders = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase)
        {
            // The files that belong to no group are written to the output root
            [string.Empty] = new(pagesByDestination.GetValueOrDefault(string.Empty) ?? [], StringComparer.OrdinalIgnoreCase),
        };
        foreach (var (destination, pages) in pagesByDestination)
        {
            AddPages(destination, prefix: string.Empty, pages);

            // A selector entry can point at a folder that holds several groups, e.g. the
            // version folder of a combined version and locale site: such a folder gets the
            // union of the pages of the groups below it, relative to the folder. The
            // output root is never written as such a folder, so that a build of the files
            // of the site root keeps the page list another build wrote there.
            for (var folder = destination; folder != string.Empty;)
            {
                var slash = folder.LastIndexOf('/');
                var parent = slash < 0 ? string.Empty : folder[..slash];
                if (parent == string.Empty)
                {
                    break;
                }
                AddPages(parent, folder[(slash + 1)..] + "/", pages);
                folder = parent;
            }
        }

        foreach (var (folder, pages) in pageListFolders)
        {
            if (pages.Count == 0)
            {
                continue;
            }

            var model = new PageListModel { Pages = [.. pages.Order(StringComparer.OrdinalIgnoreCase)] };
            JsonUtility.Serialize(folder.Length == 0 ? PageListFileName : $"{folder}/{PageListFileName}", model, indented: true);
            Logger.LogVerbose($"Page list of {(folder.Length == 0 ? "." : folder)} is written to {PageListFileName} ({model.Pages.Count} pages).");
        }

        void AddPages(string folder, string prefix, HashSet<string> pages)
        {
            if (!pageListFolders.TryGetValue(folder, out var folderPages))
            {
                folderPages = pageListFolders[folder] = new(StringComparer.OrdinalIgnoreCase);
            }
            foreach (var page in pages)
            {
                folderPages.Add(prefix + page);
            }
        }
    }

    private static void SuggestMissingPages(
        IList<DocumentBuildParameters> parameters,
        Dictionary<string, string> destinations,
        Dictionary<string, HashSet<string>> pagesByDestination,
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
        var defaultPages = pagesByDestination.GetValueOrDefault(defaultDestination) ?? [];

        foreach (var (destination, pages) in pagesByDestination)
        {
            if (string.Equals(destination, defaultDestination, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var missing = defaultPages.Where(page => !pages.Contains(page)).Order(StringComparer.OrdinalIgnoreCase).ToList();
            if (missing.Count == 0)
            {
                continue;
            }

            Logger.LogSuggestion(
                $"{Plural(missing.Count, "page", "pages")} of the default group '{defaultGroup}' {(missing.Count == 1 ? "is" : "are")} missing from {DestinationDescription(destination, groupsByDestination[destination])}: {JoinPages(missing)}.",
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
