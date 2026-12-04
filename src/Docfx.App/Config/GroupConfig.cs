// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json.Serialization;
using Newtonsoft.Json;

namespace Docfx;

/// <summary>
/// Group configuration.
/// </summary>
internal class GroupConfig
{
    /// <summary>
    /// Defines the output folder of the generated build files.
    /// </summary>
    [JsonProperty("dest")]
    [JsonPropertyName("dest")]
    public string Destination { get; set; }

    /// <summary>
    /// The locale of the group, as a language tag like `en` or `zh-CN`: the locale of every
    /// page the group builds. The source of the locale of a version or locale site for the
    /// features that need one — the language of the site for search engines, and the
    /// selector manifests.
    /// </summary>
    [JsonProperty("locale")]
    [JsonPropertyName("locale")]
    public string Locale { get; set; }

    /// <summary>
    /// The label of the group, shown for it in the version or locale selector: the label of
    /// the entry the build generates for the group. Without it, the label is the locale of
    /// the group, or its name.
    /// </summary>
    [JsonProperty("label")]
    [JsonPropertyName("label")]
    public string Label { get; set; }

    /// <summary>
    /// Marks the default group: the page list of every other group is compared against it,
    /// and pages missing from a group are suggested while building.
    /// </summary>
    [JsonProperty("default")]
    [JsonPropertyName("default")]
    public bool? Default { get; set; }

    /// <summary>
    /// Extension metadata.
    /// </summary>
    [Newtonsoft.Json.JsonExtensionData]
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, object> Metadata { get; set; } = [];
}
