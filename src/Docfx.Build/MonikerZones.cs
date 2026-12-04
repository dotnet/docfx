// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;

namespace Docfx.Build.Engine;

/// <summary>
/// The monikers a page covers, from the moniker zones of its content: the union of the
/// monikers its zones evaluate to, in the order they first appear. Each zone carries the
/// monikers it covers in its <c>data-moniker</c> attribute, evaluated against the moniker
/// definition of the build.
/// </summary>
internal static class MonikerZones
{
    /// <summary>The key of the monikers of a page in its model.</summary>
    public const string MonikersKey = "monikers";

    private static readonly Regex s_monikerAttribute = new(@"data-moniker\s*=\s*""([^""]+)""", RegexOptions.Compiled);

    private static readonly Regex s_monikerZone = new(@":::\s*moniker\s+range\s*=", RegexOptions.Compiled);

    /// <summary>
    /// Whether a markdown source contains moniker zones, dropped or not: the zones that
    /// survive are the <c>data-moniker</c> attributes of the rendered content, so a page
    /// whose zones are all dropped is indistinguishable from a page without zones in the
    /// rendered content alone.
    /// </summary>
    public static bool HasZones(string source)
    {
        return !string.IsNullOrEmpty(source) && s_monikerZone.IsMatch(source);
    }

    /// <summary>
    /// The monikers the zones of a content cover, or an empty list when it has no evaluated
    /// zones.
    /// </summary>
    public static List<string> GetMonikers(string content)
    {
        var result = new List<string>();

        if (string.IsNullOrEmpty(content))
        {
            return result;
        }

        foreach (Match match in s_monikerAttribute.Matches(content))
        {
            foreach (var name in match.Groups[1].Value.Split(' '))
            {
                if (name.Length > 0 && !result.Contains(name))
                {
                    result.Add(name);
                }
            }
        }

        return result;
    }
}
