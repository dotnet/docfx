// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

namespace Docfx.Build;

internal static class SiteUrl
{
    /// <summary>
    /// Compares the scheme, normalized host and effective port of two absolute HTTP(S) URLs.
    /// </summary>
    public static bool IsSameOrigin(Uri first, Uri second) =>
        first.IsAbsoluteUri && second.IsAbsoluteUri
        && (first.Scheme == Uri.UriSchemeHttp || first.Scheme == Uri.UriSchemeHttps)
        && first.Scheme == second.Scheme
        && string.Equals(first.IdnHost, second.IdnHost, StringComparison.OrdinalIgnoreCase)
        && first.Port == second.Port;

    /// <summary>
    /// Resolves a non-empty path from the root of a trusted site, keeping its scheme, host and port.
    /// Returns null for URLs with a host, file URLs, network paths and paths that cannot be resolved.
    /// </summary>
    public static Uri? ResolveFromRoot(Uri site, string path)
    {
        // Accept one leading slash without converting a network path into a local path.
        if (path.StartsWith('/'))
            path = path[1..];

        if (path.Length == 0 || path[0] is '/' or '\\')
            return null;

        // A colon in a file name (e.g. cover:2026.html) can look like a URI scheme.
        if (Uri.TryCreate(path, UriKind.Absolute, out var absolute) && (absolute.IsFile || absolute.Host.Length > 0))
            return null;

        if (!Uri.TryCreate(site, $"/{path}", out var url))
            return null;

        return IsSameOrigin(site, url) ? url : null;
    }
}
