// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Docfx.Common;
using Docfx.Glob;
using Docfx.MarkdigEngine.Extensions;

namespace Docfx.Build.Engine;

/// <summary>
/// The <c>monikerRange</c> build option, a map of glob patterns to moniker ranges: the
/// monikers a file covers, by its path. Each range is evaluated against the moniker
/// definition of the build once, when the map is created, and a file takes the union of
/// the monikers of the patterns that match it, in the order the map declares them.
/// </summary>
internal sealed class MonikerRangeMap
{
    private readonly List<(GlobMatcher Pattern, IReadOnlyList<string> Monikers)> _entries;

    private MonikerRangeMap(List<(GlobMatcher, IReadOnlyList<string>)> entries)
    {
        _entries = entries;
    }

    /// <summary>
    /// Evaluates the ranges of the map against the moniker definition of the build. Returns
    /// null when the map has no entry, and when no definition is configured — the ranges
    /// cannot be evaluated without one, which is reported with a warning.
    /// </summary>
    public static MonikerRangeMap Create(IEnumerable<KeyValuePair<string, string>> monikerRange, MonikerDefinition definition)
    {
        var rules = monikerRange?.ToList();
        if (rules is not { Count: > 0 })
        {
            return null;
        }

        if (definition == null)
        {
            Logger.LogWarning(
                "The monikerRange map is ignored: it needs a moniker definition to evaluate its ranges against.",
                code: WarningCodes.Build.MonikerRangeWithoutDefinition);
            return null;
        }

        var entries = new List<(GlobMatcher, IReadOnlyList<string>)>();
        foreach (var (pattern, range) in rules)
        {
            definition.TryEvaluate(range, out var monikers, out var errors);
            foreach (var error in errors)
            {
                Logger.LogWarning(
                    $"Invalid moniker range of the monikerRange entry '{pattern}': {error.Message}",
                    code: error.Code);
            }

            if (monikers.Count == 0 && errors.Count == 0)
            {
                Logger.LogWarning(
                    $"The moniker range '{range}' of the monikerRange entry '{pattern}' evaluates to no moniker.",
                    code: WarningCodes.Build.EmptyMonikerRange);
            }

            if (monikers.Count > 0)
            {
                entries.Add((new GlobMatcher(pattern), monikers));
            }
        }

        return new MonikerRangeMap(entries);
    }

    /// <summary>
    /// The monikers the file covers, by the patterns of the map that match its path: their
    /// union, in the order the map declares them. Null when no pattern matches the file.
    /// </summary>
    public List<string> GetMonikers(string file)
    {
        if (string.IsNullOrEmpty(file))
        {
            return null;
        }

        List<string> result = null;
        foreach (var (pattern, monikers) in _entries)
        {
            if (pattern.Match(file))
            {
                result ??= [];
                foreach (var name in monikers)
                {
                    if (!result.Contains(name))
                    {
                        result.Add(name);
                    }
                }
            }
        }

        return result;
    }
}
