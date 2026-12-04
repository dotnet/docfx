// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json.Serialization;
using Newtonsoft.Json;

namespace Docfx.Plugins;

public class ManifestGroupInfo
{
    [JsonProperty("name")]
    [JsonPropertyName("name")]
    public string Name { get; set; }

    [JsonProperty("dest")]
    [JsonPropertyName("dest")]
    public string Destination { get; set; }

    /// <summary>
    /// The locale of the group, as a language tag like `en` or `zh-CN`.
    /// </summary>
    [JsonProperty("locale")]
    [JsonPropertyName("locale")]
    public string Locale { get; set; }

    /// <summary>
    /// The label of the group, shown for it in the version or locale selector.
    /// </summary>
    [JsonProperty("label")]
    [JsonPropertyName("label")]
    public string Label { get; set; }

    /// <summary>
    /// Whether this group is the default group, the one a reader lands on when their
    /// language doesn't match any locale of the site.
    /// </summary>
    [JsonProperty("default")]
    [JsonPropertyName("default")]
    public bool? Default { get; set; }

    [JsonProperty("xrefmap")]
    [JsonPropertyName("xrefmap")]
    public string XRefmap { get; set; }

    [Newtonsoft.Json.JsonExtensionData]
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, object> Metadata { get; set; } = [];

    // Default constructor for System.Text.Json deserialization
    public ManifestGroupInfo() { }

    public ManifestGroupInfo(GroupInfo groupInfo)
    {
        if (groupInfo == null)
        {
            return;
        }

        Name = groupInfo.Name;
        Destination = groupInfo.Destination;
        Locale = groupInfo.Locale;
        Label = groupInfo.Label;
        Default = groupInfo.Default;
        Metadata = groupInfo.Metadata;
    }
}
