// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Docfx.Plugins;

public class GroupInfo
{
    public string Name { get; set; }

    public string Destination { get; set; }

    /// <summary>
    /// Whether this group is the default group: the page list of every other group is
    /// compared against it, and pages missing from a group are suggested while building.
    /// </summary>
    public bool? Default { get; set; }

    public Dictionary<string, object> Metadata { get; set; } = [];
}
