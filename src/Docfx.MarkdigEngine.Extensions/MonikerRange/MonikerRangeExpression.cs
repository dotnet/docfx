// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;

namespace Docfx.MarkdigEngine.Extensions;

/// <summary>
/// A parsed moniker range, e.g. <c>&gt;= net-8.0 &lt; net-10.0 || net-6.0</c>: comparators
/// combined with <c>and</c> (a space), and comparator sets combined with <c>||</c>.
/// </summary>
internal abstract class MonikerRangeExpression
{
    private const string InvalidMonikerRange = "invalid-moniker-range";
    private const string UndefinedMoniker = "undefined-moniker";

    private static readonly Regex s_orSymbolRegex = new(@"^\s*(?<or>\|\|)", RegexOptions.Compiled);
    private static readonly Regex s_operatorSymbolRegex = new(@"^\s*(?<operator>\=|[\>\<]\=?)", RegexOptions.Compiled);
    private static readonly Regex s_monikerSymbolRegex = new(@"^\s*(?<moniker>[\w\-\.]+)", RegexOptions.Compiled);

    private static readonly Dictionary<string, ComparatorOperator> s_operatorMap = new()
    {
        { "=", ComparatorOperator.EqualTo },
        { ">", ComparatorOperator.GreaterThan },
        { "<", ComparatorOperator.LessThan },
        { ">=", ComparatorOperator.GreaterThanOrEqualTo },
        { "<=", ComparatorOperator.LessThanOrEqualTo },
    };

    /// <summary>
    /// Evaluates the expression against a moniker definition, adding an error for every
    /// unknown moniker to <paramref name="errors"/>.
    /// </summary>
    public abstract IEnumerable<string> Evaluate(MonikerDefinitionIndex index, List<MonikerRangeError> errors);

    /// <summary>
    /// Parses a moniker range. Adds an error to <paramref name="errors"/> for every part of
    /// the range that doesn't parse, and returns null when no part of it does.
    /// </summary>
    public static MonikerRangeExpression Parse(string rangeString, List<MonikerRangeError> errors)
    {
        if (string.IsNullOrWhiteSpace(rangeString))
        {
            errors.Add(new(InvalidMonikerRange, $"Expect a moniker range, but got '{rangeString}'."));
            return null;
        }

        var result = ParseComparatorSet(ref rangeString, errors);
        while (AcceptSymbol(ref rangeString, s_orSymbolRegex, out _))
        {
            var comparatorSet = ParseComparatorSet(ref rangeString, errors);
            if (comparatorSet is null)
            {
                break;
            }
            result = result is null ? comparatorSet : new MonikerLogicExpression(result, LogicOperator.Or, comparatorSet);
        }

        if (!string.IsNullOrWhiteSpace(rangeString))
        {
            errors.Add(new(InvalidMonikerRange, $"Parse ends before reaching end of string, unrecognized string: '{rangeString}'."));
        }

        return result;
    }

    private static MonikerRangeExpression ParseComparatorSet(ref string rangeString, List<MonikerRangeError> errors)
    {
        MonikerRangeExpression result = null;
        while (true)
        {
            if (!TryParseComparator(ref rangeString, out var comparator, out var error))
            {
                if (error != null)
                {
                    errors.Add(error);
                }
                break;
            }
            result = result != null ? new MonikerLogicExpression(result, LogicOperator.And, comparator) : comparator;
        }

        if (result is null)
        {
            errors.Add(new(InvalidMonikerRange, $"Expect a comparator set, but got '{rangeString}'."));
        }
        return result;
    }

    private static bool TryParseComparator(ref string rangeString, out MonikerRangeExpression comparator, out MonikerRangeError error)
    {
        error = null;
        comparator = null;

        var hasOperator = AcceptSymbol(ref rangeString, s_operatorSymbolRegex, out var @operator);
        if (!hasOperator)
        {
            @operator = "=";
        }

        if (AcceptSymbol(ref rangeString, s_monikerSymbolRegex, out var moniker))
        {
            comparator = new MonikerComparatorExpression(s_operatorMap[@operator], moniker);
            return true;
        }

        if (!hasOperator)
        {
            // The end of a comparator set, or of the range
            return false;
        }

        error = new(InvalidMonikerRange, $"Expect a moniker string, but got '{rangeString}'.");
        return false;
    }

    private static bool AcceptSymbol(ref string rangeString, Regex regex, out string value)
    {
        value = null;
        if (string.IsNullOrEmpty(rangeString))
        {
            return false;
        }

        var match = regex.Match(rangeString);
        if (match.Length <= 0)
        {
            return false;
        }

        value = match.Groups[1].Value;
        rangeString = rangeString[match.Length..];
        return true;
    }
}

internal enum ComparatorOperator
{
    EqualTo,
    GreaterThan,
    LessThan,
    GreaterThanOrEqualTo,
    LessThanOrEqualTo,
}

internal enum LogicOperator
{
    And,
    Or,
}

internal sealed class MonikerComparatorExpression(ComparatorOperator @operator, string operand) : MonikerRangeExpression
{
    internal ComparatorOperator Operator { get; } = @operator;

    internal string Operand { get; } = operand;

    public override IEnumerable<string> Evaluate(MonikerDefinitionIndex index, List<MonikerRangeError> errors)
    {
        if (!index.Contains(Operand))
        {
            errors.Add(new("undefined-moniker", $"Moniker '{Operand}' is not defined."));
            return [];
        }

        var monikers = index.ProductMonikers(Operand);
        var order = index.OrderInProduct(Operand);

        return Operator switch
        {
            ComparatorOperator.EqualTo => [monikers[order].MonikerName],
            ComparatorOperator.GreaterThan => monikers.Skip(order + 1).Select(m => m.MonikerName),
            ComparatorOperator.GreaterThanOrEqualTo => monikers.Skip(order).Select(m => m.MonikerName),
            ComparatorOperator.LessThan => monikers.Take(order).Select(m => m.MonikerName),
            ComparatorOperator.LessThanOrEqualTo => monikers.Take(order + 1).Select(m => m.MonikerName),
            _ => [],
        };
    }
}

internal sealed class MonikerLogicExpression(MonikerRangeExpression left, LogicOperator operatorType, MonikerRangeExpression right) : MonikerRangeExpression
{
    internal MonikerRangeExpression Left { get; } = left;

    internal LogicOperator OperatorType { get; } = operatorType;

    internal MonikerRangeExpression Right { get; } = right;

    public override IEnumerable<string> Evaluate(MonikerDefinitionIndex index, List<MonikerRangeError> errors)
    {
        var left = Left.Evaluate(index, errors);
        var right = Right.Evaluate(index, errors);
        return OperatorType switch
        {
            LogicOperator.And => left.Intersect(right, StringComparer.OrdinalIgnoreCase),
            LogicOperator.Or => left.Union(right, StringComparer.OrdinalIgnoreCase),
            _ => [],
        };
    }
}
