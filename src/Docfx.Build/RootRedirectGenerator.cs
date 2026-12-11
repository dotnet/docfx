// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text;
using Docfx.Common;
using Docfx.Plugins;

namespace Docfx.Build.Engine;

/// <summary>
/// Writes the root page of a multi-locale site: a small page that redirects the reader to
/// the locale of their browser, falling back to the default group. It is written when two
/// or more output folders declare a locale and the site root has no index page of its own,
/// so a root page provided by the files of the build is never overwritten.
/// </summary>
static class RootRedirectGenerator
{
    private const string RootPageName = "index.html";

    /// <summary>
    /// Writes the root redirect page, with the locales from the groups of the manifest.
    /// </summary>
    public static void Generate(Manifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        var destinations = ManifestPages.GetGroupDestinations(manifest);
        var pagesByGroup = ManifestPages.GetPagesByGroup(manifest, destinations);
        var rootPages = ManifestPages.GetPagesByDestination(destinations, pagesByGroup).GetValueOrDefault(string.Empty) ?? [];

        // The locale of each output folder, from the groups built into it
        var localizedFolders = new List<(string Locale, string Url, bool Default)>();
        foreach (var group in manifest.Groups ?? [])
        {
            if (group?.Name == null || string.IsNullOrEmpty(group.Locale) || !destinations.TryGetValue(group.Name, out var destination))
            {
                continue;
            }

            if (localizedFolders.Any(folder => string.Equals(folder.Url, UrlOf(destination), StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            localizedFolders.Add((group.Locale, UrlOf(destination), group.Default == true));
        }

        if (localizedFolders.Count < 2)
        {
            return;
        }

        // A root page of the build, or one copied next to its output, is never overwritten
        if (rootPages.Contains(RootPageName) || EnvironmentContext.FileAbstractLayer.Exists(RootPageName))
        {
            return;
        }

        // The default locale is the one a reader lands on when their language matches none
        var fallback = localizedFolders.FirstOrDefault(folder => folder.Default);
        if (fallback.Url == null)
        {
            fallback = localizedFolders[0];
        }

        WriteRootPage(localizedFolders, fallback);
        Logger.LogVerbose($"The root redirect page is written to {RootPageName} for {localizedFolders.Count} locales.");
    }

    private static void WriteRootPage(IReadOnlyList<(string Locale, string Url, bool Default)> folders, (string Locale, string Url, bool Default) fallback)
    {
        // The longest locale first, so that a browser language like `en-GB` matches the
        // locale `en-GB` before the locale `en`
        var matches = folders
            .OrderByDescending(folder => folder.Locale.Length)
            .Select(folder => $"""["{folder.Locale}", "{folder.Url}"]""");

        var html = $$"""
            <!DOCTYPE html>
            <html>
            <head>
              <meta charset="utf-8">
              <title>Redirecting…</title>
              <script>
                var locales = [{{string.Join(", ", matches)}}];
                var language = (navigator.language || navigator.userLanguage || "").toLowerCase();
                var match = null;
                for (var i = 0; i < locales.length; i++) {
                  var locale = locales[i][0].toLowerCase();
                  if (language === locale || language.substring(0, locale.length + 1) === locale + "-") {
                    match = locales[i][1];
                    break;
                  }
                }
                window.location.replace(match || "{{fallback.Url}}");
              </script>
              <meta http-equiv="refresh" content="0;URL='{{fallback.Url}}'">
            </head>
            <body>
              <noscript><a href="{{fallback.Url}}">Continue</a></noscript>
            </body>
            </html>
            """;

        using var stream = EnvironmentContext.FileAbstractLayer.Create(RootPageName);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(html);
    }

    private static string UrlOf(string destination)
    {
        return destination.Length == 0 ? "./" : $"./{destination}/";
    }
}
