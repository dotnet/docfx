// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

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

    private readonly Lazy<MonikerDefinitionIndex> _index;

    /// <summary>
    /// Initializes a new instance of the <see cref="MonikerDefinition"/> class.
    /// </summary>
    public MonikerDefinition()
    {
        _index = new(() => new MonikerDefinitionIndex(this), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    internal MonikerDefinitionIndex Index => _index.Value;

    /// <summary>
    /// Evaluates a moniker range, e.g. <c>&gt;= net-8.0 &lt; net-10.0</c>, to the list of
    /// monikers it covers, in the order of the definition. Returns the errors found in the
    /// range: unknown monikers and ranges that don't parse. A range that resolves to no
    /// moniker evaluates to an empty list.
    /// </summary>
    public bool TryEvaluate(string monikerRange, out IReadOnlyList<string> monikers, out IReadOnlyList<MonikerRangeError> errors)
    {
        var errorList = new List<MonikerRangeError>();
        var expression = MonikerRangeExpression.Parse(monikerRange, errorList);
        var result = expression?.Evaluate(Index, errorList) ?? [];
        monikers = Index.Order(result);
        errors = errorList;
        return monikers.Count > 0;
    }
}

/// <summary>
/// An error found while evaluating a moniker range. The code is either
/// <c>invalid-moniker-range</c> for a range that doesn't parse, or <c>undefined-moniker</c>
/// for a moniker that the definition doesn't contain.
/// </summary>
public record MonikerRangeError(string Code, string Message);
