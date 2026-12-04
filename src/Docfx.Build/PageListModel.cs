// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json.Serialization;
using Newtonsoft.Json;

namespace Docfx.Build.Engine;

/// <summary>
/// The page list docfx writes next to the pages of each version or locale site, read by the
/// version and locale selectors to resolve a page of another version or locale without
/// probing for it, and falling back to the same page in the default locale when a
/// translation is missing.
/// </summary>
internal class PageListModel
{
    /// <summary>
    /// The pages of the site, relative to its root and sorted, e.g. `index.html`.
    /// </summary>
    [JsonProperty("pages")]
    [JsonPropertyName("pages")]
    public List<string> Pages { get; set; } = [];
}
