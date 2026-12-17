// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json.Serialization;
using Newtonsoft.Json;

namespace Docfx.MarkdigEngine.Extensions;

/// <summary>
/// One moniker of a <see cref="MonikerDefinition"/>: a version of a product, e.g. `net-8.0`.
/// </summary>
public class Moniker
{
    /// <summary>
    /// The name of the moniker as it is used in `::: moniker range="..."`, e.g. `net-8.0`.
    /// </summary>
    [JsonProperty("moniker_name")]
    [JsonPropertyName("moniker_name")]
    public string MonikerName { get; set; }

    /// <summary>
    /// The product the moniker belongs to. Moniker ranges compare the monikers of the same
    /// product only, so a range such as `&gt;= net-8.0` covers the later monikers of the
    /// same product. Monikers without a product are all compared as one sequence.
    /// </summary>
    [JsonProperty("product_name")]
    [JsonPropertyName("product_name")]
    public string ProductName { get; set; }

    /// <summary>
    /// The position of the moniker within its product. Monikers are ordered by `order`
    /// (default 0) and monikers of the same order keep the order of the definition.
    /// </summary>
    [JsonProperty("order")]
    [JsonPropertyName("order")]
    public int? Order { get; set; }
}
