// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Docfx.Common;
using Docfx.Plugins;
using HtmlAgilityPack;

namespace Docfx.Build.Engine;

/// <summary>
/// Tells search engines where the translations of a page are: every page that exists in
/// more than one locale gets a <c>&lt;link rel="alternate" hreflang="..." href="..."&gt;</c>
/// element for each locale that serves it, including its own. The locales come from the
/// <c>locale</c> of the groups, and the URLs from the base URL of the
/// <see cref="SitemapOptions"/> and the output folder of each group, so the alternates of a
/// page are the URLs the locale selector would navigate to.
/// </summary>
class HreflangHandler : HtmlDocumentHandler
{
    private Dictionary<string, List<(string Locale, string Href)>> _alternatesByOutputFile;

    protected override Manifest PreHandleCore(Manifest manifest)
    {
        _alternatesByOutputFile = GetAlternates(manifest);
        return manifest;
    }

    protected override void HandleCore(HtmlDocument document, ManifestItem manifestItem, string inputFile, string outputFile)
    {
        if (_alternatesByOutputFile == null ||
            !_alternatesByOutputFile.TryGetValue(Normalize(outputFile), out var alternates))
        {
            return;
        }

        var head = document.DocumentNode.SelectSingleNode("/html/head");
        if (head == null)
        {
            return;
        }

        foreach (var (locale, href) in alternates)
        {
            var link = document.CreateElement("link");
            link.SetAttributeValue("rel", "alternate");
            link.SetAttributeValue("hreflang", locale);
            link.SetAttributeValue("href", href);
            head.AppendChild(link);
        }
    }

    /// <summary>
    /// The alternates of every page that exists in more than one locale, keyed by the path
    /// of its output file, relative to the output root and with `/` separators.
    /// </summary>
    internal static Dictionary<string, List<(string Locale, string Href)>> GetAlternates(Manifest manifest)
    {
        var baseUrl = manifest.Sitemap?.BaseUrl?.TrimEnd('/');
        if (string.IsNullOrEmpty(baseUrl))
        {
            return [];
        }

        var destinations = ManifestPages.GetGroupDestinations(manifest);
        var pagesByGroup = ManifestPages.GetPagesByGroup(manifest, destinations);
        var pagesByDestination = ManifestPages.GetPagesByDestination(destinations, pagesByGroup);

        // The locale of each output folder, from the groups built into it
        var localeByDestination = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in manifest.Groups ?? [])
        {
            if (group?.Name == null || string.IsNullOrEmpty(group.Locale) || !destinations.TryGetValue(group.Name, out var destination))
            {
                continue;
            }

            if (localeByDestination.TryGetValue(destination, out var locale) && !string.Equals(locale, group.Locale, StringComparison.OrdinalIgnoreCase))
            {
                Logger.LogWarning($"The output folder '{destination}' serves the locales '{locale}' and '{group.Locale}': the folder gets one of them for hreflang alternates.", code: WarningCodes.Build.ConflictingLocales);
                continue;
            }

            localeByDestination[destination] = group.Locale;
        }

        var localizedDestinations = pagesByDestination.Keys.Where(localeByDestination.ContainsKey).ToList();
        if (localizedDestinations.Count < 2)
        {
            Logger.LogVerbose("Hreflang alternates are skipped: fewer than two output folders declare a locale.");
            return [];
        }

        var result = new Dictionary<string, List<(string Locale, string Href)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var destination in localizedDestinations)
        {
            foreach (var page in pagesByDestination[destination])
            {
                // The alternates of the page: every localized output folder that serves it,
                // including the folder of the page itself
                var alternates = new List<(string Locale, string Href)>();
                foreach (var other in localizedDestinations)
                {
                    if (pagesByDestination[other].Contains(page))
                    {
                        alternates.Add((localeByDestination[other], CombineUrl(baseUrl, other, page)));
                    }
                }

                if (alternates.Count < 2)
                {
                    continue;
                }

                result[CombinePath(destination, page)] = alternates;
            }
        }

        return result;
    }

    private static string CombineUrl(string baseUrl, string destination, string page)
    {
        return destination.Length == 0 ? $"{baseUrl}/{page}" : $"{baseUrl}/{destination}/{page}";
    }

    private static string CombinePath(string destination, string page)
    {
        return destination.Length == 0 ? page : $"{destination}/{page}";
    }

    private static string Normalize(string path) => path?.Replace('\\', '/');
}
