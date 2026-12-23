// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json.Serialization;
using Docfx.Common;
using Docfx.Plugins;
using Newtonsoft.Json;

namespace Docfx.Build.Engine;

/// <summary>
/// Writes the manifests the version and locale selectors read, from the groups of the
/// build: <c>locales.json</c> for the groups that declare a <c>locale</c>, with one entry
/// per group — its label and the folder it is built into —, and <c>versions.json</c> for
/// the groups that don't. A manifest the files of the build provide is never overwritten,
/// and a manifest of a single group is not written, so that builds that run separately per
/// version or locale don't overwrite each other's manifest: hand-written manifests keep
/// working.
/// </summary>
static class SelectorManifestGenerator
{
    private const string LocaleManifestName = "locales.json";
    private const string VersionManifestName = "versions.json";

    /// <summary>
    /// Writes <c>locales.json</c> and <c>versions.json</c> next to the output of the build,
    /// with an entry per group. The site root must not serve pages of its own: an entry
    /// for it can't be derived from the groups, so the manifest of such a site is written
    /// by hand.
    /// </summary>
    public static void Generate(Manifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        var destinations = ManifestPages.GetGroupDestinations(manifest);
        var pagesByGroup = ManifestPages.GetPagesByGroup(manifest, destinations);
        var rootPages = ManifestPages.GetPagesByDestination(destinations, pagesByGroup).GetValueOrDefault(string.Empty) ?? [];

        // The site root serves pages that no group describes: the manifests would miss
        // their entry
        if (rootPages.Count > 0)
        {
            return;
        }

        var groups = (manifest.Groups ?? []).Where(g => g?.Name != null).Select(g => g!).ToList();

        WriteManifest(LocaleManifestName, groups.Where(g => !string.IsNullOrEmpty(g.Locale)).ToList(), g => g.Label ?? g.Locale);
        WriteManifest(VersionManifestName, groups.Where(g => string.IsNullOrEmpty(g.Locale)).ToList(), g => g.Label ?? g.Name);
    }

    private static void WriteManifest(string fileName, List<ManifestGroupInfo> groups, Func<ManifestGroupInfo, string> label)
    {
        // A manifest of a single group is not written: a build that runs per version or
        // locale would overwrite the manifest of the other builds with its own entry
        if (groups.Count < 2)
        {
            return;
        }

        // A manifest the files of the build provide is never overwritten
        if (EnvironmentContext.FileAbstractLayer.Exists(fileName))
        {
            return;
        }

        var entries = groups.Select(g => new SelectorEntryModel
        {
            Label = label(g),
            Url = UrlOf(g.Destination),
            Default = g.Default == true ? true : null,
        }).ToList();

        JsonUtility.Serialize(fileName, entries, indented: true);
        Logger.LogVerbose($"The manifest of {groups.Count} groups is written to {fileName} for the selectors.");
    }

    /// <summary>
    /// The URL of a group's site, relative to the site root: the selectors resolve the
    /// URLs of the entries against the URL of the manifest, which sits at the root. The
    /// destination is normalized first, so that <c>ja</c>, <c>ja/</c> and <c>./ja</c> name
    /// the same site.
    /// </summary>
    private static string UrlOf(string destination)
    {
        var folder = ManifestPages.NormalizePath(destination);
        return folder.Length == 0 ? "./" : $"./{folder}/";
    }
}

/// <summary>
/// One entry of a generated selector manifest: the label shown in the selector, the URL of
/// the site of a group, and whether the group is the default one, which the selector falls
/// back to when a page has no translation.
/// </summary>
internal class SelectorEntryModel
{
    [JsonProperty("label")]
    [JsonPropertyName("label")]
    public string Label { get; set; }

    [JsonProperty("url")]
    [JsonPropertyName("url")]
    public string Url { get; set; }

    [JsonProperty("default")]
    [JsonPropertyName("default")]
    public bool? Default { get; set; }
}
