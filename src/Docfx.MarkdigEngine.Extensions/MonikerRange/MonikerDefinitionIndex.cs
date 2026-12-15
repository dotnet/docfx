// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Docfx.MarkdigEngine.Extensions;

/// <summary>
/// The lookup structures of a <see cref="MonikerDefinition"/>: the monikers of each product
/// ordered for comparison, and a global order to present evaluated monikers in.
/// </summary>
internal sealed class MonikerDefinitionIndex
{
    private readonly Dictionary<string, List<Moniker>> _productMonikers;
    private readonly Dictionary<string, (string productName, int orderInProduct)> _order;
    private readonly Dictionary<string, int> _globalOrder;

    public MonikerDefinitionIndex(MonikerDefinition definition)
    {
        var monikers = definition.Monikers ?? [];

        // Monikers are ordered by `order` (default 0); the sort is stable so monikers of the
        // same order keep the order of the definition. Monikers without a product are
        // compared as one sequence.
        _productMonikers = monikers
            .GroupBy(m => m.ProductName ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderBy(m => m.Order ?? 0).ToList(), StringComparer.OrdinalIgnoreCase);

        _order = new(StringComparer.OrdinalIgnoreCase);
        foreach (var (productName, productMonikers) in _productMonikers)
        {
            for (var i = 0; i < productMonikers.Count; i++)
            {
                _order[productMonikers[i].MonikerName] = (productName, i);
            }
        }

        var global = monikers.Select((m, i) => (m, i)).OrderBy(p => p.m.Order ?? 0).ThenBy(p => p.i).ToArray();
        _globalOrder = new(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < global.Length; i++)
        {
            // A duplicated moniker name keeps the position of its first definition
            _globalOrder.TryAdd(global[i].m.MonikerName, i);
        }
    }

    /// <summary>
    /// Whether the definition contains a moniker of that name.
    /// </summary>
    public bool Contains(string monikerName) => _order.ContainsKey(monikerName);

    /// <summary>
    /// The monikers of the product of <paramref name="monikerName"/>, ordered for comparison.
    /// </summary>
    public List<Moniker> ProductMonikers(string monikerName) => _productMonikers[_order[monikerName].productName];

    /// <summary>
    /// The position of <paramref name="monikerName"/> within its product, or -1 when the
    /// definition doesn't contain it.
    /// </summary>
    public int OrderInProduct(string monikerName) => _order.TryGetValue(monikerName, out var order) ? order.orderInProduct : -1;

    /// <summary>
    /// Orders moniker names by the order of the definition, dropping duplicates.
    /// </summary>
    public IReadOnlyList<string> Order(IEnumerable<string> monikerNames)
    {
        return monikerNames
            .Where(name => _globalOrder.ContainsKey(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => _globalOrder[name])
            .ToArray();
    }
}
