// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using Newtonsoft.Json;

namespace Docfx.MarkdigEngine.Extensions;

/// <summary>
/// The definition of the monikers a documentation set covers, used to evaluate
/// <c>::: moniker range="..."</c> at build time. Declared with the <c>monikerDefinition</c>
/// build option, either inline or as a JSON file:
///
/// <code>
/// {
///   "monikers": [
///     { "moniker_name": "net-8.0", "product_name": ".NET", "order": 80 },
///     { "moniker_name": "net-9.0", "product_name": ".NET", "order": 90 }
///   ]
/// }
/// </code>
/// </summary>
public class MonikerDefinition
{
    /// <summary>
    /// The monikers of the definition. Each must have a unique <c>moniker_name</c>.
    /// </summary>
    [JsonProperty("monikers")]
    [JsonPropertyName("monikers")]
    public List<Moniker> Monikers { get; set; } = [];

    private MonikerDefinitionIndex _index;
    private Moniker[] _indexedMonikers = [];

    /// <summary>
    /// The lookup structures of the monikers, built at the first evaluation and rebuilt
    /// whenever the monikers changed since, however they changed: assigned, or added to,
    /// removed from or replaced in the list.
    /// </summary>
    internal MonikerDefinitionIndex Index
    {
        get
        {
            var monikers = Monikers ?? [];
            if (_index == null || !AreSameMonikers(_indexedMonikers, monikers))
            {
                _index = new MonikerDefinitionIndex(this);
                _indexedMonikers = [.. monikers];
            }

            return _index;
        }
    }

    /// <summary>
    /// Evaluates a moniker range, e.g. <c>&gt;= net-8.0 &lt; net-10.0</c>, to the monikers
    /// it covers, in the order of the definition, and the errors found in the range:
    /// unknown monikers and ranges that don't parse. A range that resolves to no moniker
    /// evaluates to an empty list.
    /// </summary>
    public (IReadOnlyList<string> Monikers, IReadOnlyList<MonikerRangeError> Errors) Evaluate(string monikerRange)
    {
        var errors = new List<MonikerRangeError>();
        var expression = MonikerRangeExpression.Parse(monikerRange, errors);
        var result = expression?.Evaluate(Index, errors) ?? [];
        return (Index.Order(result), errors);
    }

    private static bool AreSameMonikers(Moniker[] indexed, List<Moniker> monikers)
    {
        return indexed.Length == monikers.Count
            && indexed.AsSpan().SequenceEqual(CollectionsMarshal.AsSpan(monikers), ReferenceEqualityComparer.Instance);
    }
}

/// <summary>
/// An error found while evaluating a moniker range. The code is either
/// <c>invalid-moniker-range</c> for a range that doesn't parse, or <c>undefined-moniker</c>
/// for a moniker that the definition doesn't contain.
/// </summary>
public record MonikerRangeError(string Code, string Message);
