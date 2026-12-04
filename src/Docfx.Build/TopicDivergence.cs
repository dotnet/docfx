// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text;
using Docfx.Common;
using HtmlAgilityPack;

namespace Docfx.Build.Engine;

/// <summary>
/// The one-shot topic divergence: the files the <c>routes</c> publish at one path, whose
/// monikers are exclusive — several versions of one page, each written as the file of its
/// version folder — merge into one page. The content of each file becomes a moniker zone
/// of the page, covering the union of their monikers, and the links, TOC entries and uids
/// of every merged file resolve to it, as they all resolve to the one path the routes
/// publish them at.
/// </summary>
internal static class TopicDivergence
{
    public static void Merge(List<ManifestItemWithContext> manifestWithContext, DocumentBuildContext context)
    {
        foreach (var group in manifestWithContext
            .GroupBy(m => m.Item.FileWithoutExtension, FilePathComparer.OSPlatformSensitiveStringComparer)
            .Where(g => g.Count() > 1)
            .ToList())
        {
            var pages = group.ToList();
            var monikers = pages.Select(page => context.GetFileMonikers(page.Item.Key)?.ToList()).ToList();

            // Only pages that cover monikers, and only exclusive ones: a page that covers
            // no moniker applies to every version, and pages that share a moniker would
            // both apply to it — those are reported as duplicate outputs, as files
            // collected into the same dest are
            if (monikers.Any(list => list is not { Count: > 0 }) || !AreExclusive(monikers))
            {
                continue;
            }

            MergePages(pages, monikers, context);

            // The merged files vanish from the manifest: the page is the one whose model
            // carries their content
            foreach (var page in pages.Skip(1))
            {
                manifestWithContext.Remove(page);
            }
        }
    }

    private static bool AreExclusive(IReadOnlyList<List<string>> monikerLists)
    {
        for (var i = 0; i < monikerLists.Count; i++)
        {
            for (var j = i + 1; j < monikerLists.Count; j++)
            {
                if (monikerLists[i].Intersect(monikerLists[j], StringComparer.OrdinalIgnoreCase).Any())
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static void MergePages(IReadOnlyList<ManifestItemWithContext> pages, IReadOnlyList<List<string>> monikers, DocumentBuildContext context)
    {
        // The page is the first of the merged files in the order of the build: its model
        // carries the title and the metadata of the merged page
        var survivor = pages[0];

        var conceptual = new StringBuilder();
        for (var i = 0; i < pages.Count; i++)
        {
            var model = (IDictionary<string, object>)pages[i].Item.Content;
            if (model.TryGetValue(DataContracts.Common.Constants.PropertyName.Conceptual, out var content) && content is string html)
            {
                // The content of each version becomes the moniker zone of the monikers it
                // covers, as a `::: moniker` zone of its range renders
                conceptual.AppendLine($"""<div class="monikerRange" data-moniker="{string.Join(' ', monikers[i])}">""");
                conceptual.AppendLine(RebaseLinks(html, pages[i].Item.LocalPathFromRoot, survivor.Item.LocalPathFromRoot));
                conceptual.AppendLine("</div>");
            }
        }

        // The merged content is set on the model of the page, on both its views: the
        // manifest item's, and the file model the item is reset from after the hrefs
        // update
        var merged = conceptual.ToString();
        SetConceptual(survivor.Item.Content, merged);
        SetConceptual(survivor.FileModel.Content, merged);

        // The merged page covers the union of the monikers, and every merged file reports
        // it: the model and the manifest entry of the page, and the TOC entries that link
        // the merged files
        var union = monikers
            .SelectMany(list => list)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var page in pages)
        {
            context.FileMonikers[page.Item.Key] = union;
        }
    }

    private static void SetConceptual(object model, string conceptual)
    {
        if (model is IDictionary<string, object> dictionary)
        {
            dictionary[DataContracts.Common.Constants.PropertyName.Conceptual] = conceptual;
        }
    }

    /// <summary>
    /// Rebases the file links of merged content: a link was written relative to the file
    /// it was written in, and resolves from the file whose model carries the merged page —
    /// the path it points at doesn't change, only the way it is written.
    /// </summary>
    private static string RebaseLinks(string html, string fromSource, string toSource)
    {
        var document = new HtmlDocument();
        document.LoadHtml(html);

        foreach (var attributeName in new[] { "src", "href" })
        {
            foreach (var link in document.DocumentNode.SelectNodes($"//*/@{attributeName}") ?? Enumerable.Empty<HtmlNode>())
            {
                var original = link.GetAttributeValue(attributeName, null);
                var path = UriUtility.GetPath(original);
                if (string.IsNullOrEmpty(path) || RelativePath.TryParse(path) == null)
                {
                    continue;
                }

                var rebased = (RelativePath)((RelativePath)fromSource + (RelativePath)path) - (RelativePath)toSource;
                link.SetAttributeValue(attributeName, rebased.ToString() + UriUtility.GetQueryStringAndFragment(original));
            }
        }

        return document.DocumentNode.InnerHtml;
    }
}
