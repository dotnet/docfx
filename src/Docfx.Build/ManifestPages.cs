// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Docfx.Common;
using Docfx.Plugins;

namespace Docfx.Build.Engine;

/// <summary>
/// The pages of the groups of a build, from the manifest: the <c>.html</c> pages each group
/// writes, relative to the group's own output folder. The single source for the page lists,
/// the reports of the missing and the untranslated pages, and the alternates of a page in
/// the other locales.
/// </summary>
internal static class ManifestPages
{
    private const string HtmlExtension = ".html";

    /// <summary>
    /// The output folder of every group of the build, relative to the output folder of the
    /// build, as a normalized path: the groups whose destinations name the same folder,
    /// e.g. <c>.</c> and an omitted destination, get the same one. The files of the group
    /// are written below that folder.
    /// </summary>
    public static Dictionary<string, string> GetGroupDestinations(Manifest manifest)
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
    /// The pages of every group, relative to the group's own output folder.
    /// </summary>
    public static Dictionary<string, HashSet<string>> GetPagesByGroup(Manifest manifest, Dictionary<string, string> destinations)
    {
        var result = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in manifest.Files ?? [])
        {
            var group = file.Group ?? string.Empty;
            if (!destinations.TryGetValue(group, out var destination))
            {
                continue;
            }

            foreach (var output in file.Output.Values)
            {
                var page = GetPage(output?.RelativePath, destination);
                if (page != null)
                {
                    if (!result.TryGetValue(group, out var pages))
                    {
                        pages = result[group] = [];
                    }
                    pages.Add(page);
                }
            }
        }

        return result;
    }

    /// <summary>
    /// The pages of each output folder: the union of the pages of the groups built into it.
    /// Groups that share an output folder — e.g. a fallback folder that maps the pages of
    /// the default locale — form one documentation set.
    /// </summary>
    public static Dictionary<string, HashSet<string>> GetPagesByDestination(Dictionary<string, string> destinations, Dictionary<string, HashSet<string>> pagesByGroup)
    {
        var result = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var (group, pages) in pagesByGroup)
        {
            var destination = destinations[group];
            if (!result.TryGetValue(destination, out var destinationPages))
            {
                destinationPages = result[destination] = new(StringComparer.OrdinalIgnoreCase);
            }
            destinationPages.UnionWith(pages);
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
    public static string GetPage(string relativePath, string destination)
    {
        relativePath = NormalizePath(relativePath);
        destination = NormalizePath(destination);
        if (string.IsNullOrEmpty(relativePath) || !relativePath.EndsWith(HtmlExtension, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (destination.Length == 0)
        {
            return relativePath;
        }

        return relativePath.Length > destination.Length + 1 && relativePath.StartsWith(destination + "/", StringComparison.OrdinalIgnoreCase)
            ? relativePath[(destination.Length + 1)..]
            : null;
    }

    /// <summary>
    /// A path the way the build names the same folder one way: <c>.</c>, <c>./</c> and an
    /// empty path are the output folder of the build, and <c>.\fr</c>, <c>./fr/</c> and
    /// <c>fr</c> are the same folder below it. A path that is not a relative one is kept as
    /// it is.
    /// </summary>
    public static string NormalizePath(string path)
    {
        var normalized = (path ?? string.Empty).Replace('\\', '/').TrimEnd('/');
        return RelativePath.TryParse(normalized)?.ToString() ?? normalized;
    }
}
