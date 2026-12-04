// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Docfx.Plugins;

public class GroupInfo
{
    public string Name { get; set; }

    public string Destination { get; set; }

    /// <summary>
    /// The locale of the group, as a language tag like `en` or `zh-CN`: the locale of every
    /// page the group builds.
    /// </summary>
    public string Locale { get; set; }

    /// <summary>
    /// The label of the group, shown for it in the version or locale selector.
    /// </summary>
    public string Label { get; set; }

    /// <summary>
    /// Whether this group is the default group: the page list of every other group is
    /// compared against it, and pages missing from a group are suggested while building.
    /// </summary>
    public bool? Default { get; set; }

    public Dictionary<string, object> Metadata { get; set; } = [];
}
