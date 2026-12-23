// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Docfx.Common;
using Docfx.Exceptions;

namespace Docfx.Build.Engine;

/// <summary>
/// The <c>routes</c> build option, a map of source folders to output folders: where a file
/// is published, by where it comes from. A file under a source folder is published under
/// the output folder, at the path it has below the source one — the route wins over the
/// <c>src</c>/<c>dest</c> mapping of the <c>files</c> option that collected the file. The
/// most specific source folder wins: the longest one, and among equally long ones the
/// first declared.
/// </summary>
internal sealed class Routes
{
    private readonly List<KeyValuePair<RelativePath, RelativePath>> _entries;

    private Routes(List<KeyValuePair<RelativePath, RelativePath>> entries)
    {
        _entries = entries;
    }

    /// <summary>
    /// Creates the routes of the build. Returns null when no route is configured.
    /// </summary>
    public static Routes Create(IEnumerable<KeyValuePair<string, string>> routes)
    {
        var rules = routes?.ToList();
        if (rules is not { Count: > 0 })
        {
            return null;
        }

        var entries = new List<KeyValuePair<RelativePath, RelativePath>>();
        foreach (var (source, destination) in rules)
        {
            if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(destination))
            {
                throw new DocfxException(
                    $"Invalid routes entry '{source}': the source folder and the destination folder are both required.");
            }

            entries.Add(new(ToFolder(source), ToFolder(destination)));
        }

        // The longest source folder first; a stable sort keeps the declaration order among
        // equally long ones, so the first declared wins
        return new(entries.OrderByDescending(entry => entry.Key.ToString().Length).ToList());
    }

    /// <summary>
    /// The path the file is published at, or null when no route matches it: the output
    /// folder of the route, with the path the file has below its source folder.
    /// </summary>
    public RelativePath Route(RelativePath file)
    {
        foreach (var entry in _entries)
        {
            if (file.InDirectory(entry.Key))
            {
                return entry.Value + (file - entry.Key);
            }
        }

        return null;
    }

    /// <summary>
    /// Parses a folder of a route entry: a relative path, with the <c>~</c> prefix of the
    /// working folder accepted, and the trailing separator added.
    /// </summary>
    private static RelativePath ToFolder(string folder)
    {
        var normalized = folder.Replace('\\', '/');
        if (!normalized.EndsWith('/'))
        {
            normalized += "/";
        }

        try
        {
            return ((RelativePath)normalized).RemoveWorkingFolder();
        }
        catch (ArgumentException e)
        {
            throw new DocfxException($"Invalid routes entry '{folder}': {e.Message}");
        }
    }
}
