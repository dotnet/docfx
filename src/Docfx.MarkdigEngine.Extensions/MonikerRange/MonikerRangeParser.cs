// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Renderers.Html;
using Markdig.Syntax;

namespace Docfx.MarkdigEngine.Extensions;

public class MonikerRangeParser : BlockParser
{
    // private const string StartString = "moniker";
    private const string EndString = "moniker-end";
    private const char Colon = ':';

    private readonly MarkdownContext _context;

    /// <summary>
    /// The moniker definition the ranges are evaluated against. Without a definition, a range
    /// is only split on <c>||</c> to fill the <c>data-moniker</c> attribute, and operators
    /// like <c>&gt;=</c> are not evaluated.
    /// </summary>
    private readonly MonikerDefinition _monikerDefinition;

    private readonly ConcurrentDictionary<string, (IReadOnlyList<string> monikers, IReadOnlyList<MonikerRangeError> errors)> _evaluationCache = new(StringComparer.OrdinalIgnoreCase);

    public MonikerRangeParser(MarkdownContext context, MonikerDefinition monikerDefinition = null)
    {
        OpeningCharacters = [':'];
        _context = context;
        _monikerDefinition = monikerDefinition;
    }

    public override BlockState TryOpen(BlockProcessor processor)
    {
        if (processor.IsCodeIndent)
        {
            return BlockState.None;
        }

        var slice = processor.Line;
        var column = processor.Column;
        var sourcePosition = processor.Start;
        var colonCount = 0;

        var c = slice.CurrentChar;
        while (c == Colon)
        {
            c = slice.NextChar();
            colonCount++;
        }

        if (colonCount < 3) return BlockState.None;

        ExtensionsHelper.SkipSpaces(ref slice);

        if (!ExtensionsHelper.MatchStart(ref slice, "moniker", false))
        {
            return BlockState.None;
        }

        ExtensionsHelper.SkipSpaces(ref slice);

        if (!ExtensionsHelper.MatchStart(ref slice, "range=\"", false))
        {
            return BlockState.None;
        }

        var range = StringBuilderCache.Local();
        c = slice.CurrentChar;

        while (c != '\0' && c != '"')
        {
            range.Append(c);
            c = slice.NextChar();
        }

        if (c != '"')
        {
            _context.LogWarning("invalid-moniker-range", "MonikerRange does not have ending character (\").", null, line: processor.LineIndex);
            return BlockState.None;
        }

        c = slice.NextChar();
        while (c.IsSpace())
        {
            c = slice.NextChar();
        }

        if (!c.IsZero())
        {
            _context.LogWarning("invalid-moniker-range", "MonikerRange have some invalid chars in the starting.", null, line: processor.LineIndex);
        }

        var monikerRange = new MonikerRangeBlock(this)
        {
            Closed = false,
            MonikerRange = range.ToString(),
            ColonCount = colonCount,
            Line = processor.LineIndex,
            Column = column,
            Span = new SourceSpan(sourcePosition, slice.End),
        };

        monikerRange.GetAttributes().AddClass("monikerRange");
        monikerRange.GetAttributes().AddPropertyIfNotExist("range", monikerRange.MonikerRange);
        monikerRange.GetAttributes().AddPropertyIfNotExist("data-moniker", GetMonikerNames(monikerRange));

        processor.NewBlocks.Push(monikerRange);

        return BlockState.ContinueDiscard;
    }

    public override BlockState TryContinue(BlockProcessor processor, Block block)
    {
        if (processor.IsBlankLine)
        {
            return BlockState.Continue;
        }

        var slice = processor.Line;
        var monikerRange = (MonikerRangeBlock)block;

        ExtensionsHelper.SkipSpaces(ref slice);

        if (!ExtensionsHelper.MatchStart(ref slice, new string(':', monikerRange.ColonCount)))
        {
            ExtensionsHelper.ResetLineIndent(processor);
            return BlockState.Continue;
        }

        ExtensionsHelper.SkipSpaces(ref slice);

        if (!ExtensionsHelper.MatchStart(ref slice, "moniker-end", false))
        {
            ExtensionsHelper.ResetLineIndent(processor);
            return BlockState.Continue;
        }

        var c = ExtensionsHelper.SkipSpaces(ref slice);

        if (!c.IsZero())
        {
            _context.LogWarning("invalid-moniker-range", "MonikerRange have some invalid chars in the ending.", block);
        }

        block.UpdateSpanEnd(slice.End);
        monikerRange.Closed = true;

        return BlockState.BreakDiscard;
    }

    public override bool Close(BlockProcessor processor, Block block)
    {
        var monikerRange = (MonikerRangeBlock)block;
        if (monikerRange is { Closed: false })
        {
            _context.LogWarning("invalid-moniker-range", $"No \"::: {EndString}\" found for \"{monikerRange.MonikerRange}\", MonikerRange does not end explicitly.", block);
        }
        return true;
    }

    /// <summary>
    /// Evaluates the range of a moniker zone against the moniker definition, when one is
    /// configured, and stores the result on the block: the <c>data-moniker</c> attribute is
    /// filled with the evaluated monikers, and a zone that resolves to no moniker is dropped
    /// from the rendered page. Unknown monikers and invalid ranges are reported as warnings.
    /// </summary>
    private string GetMonikerNames(MonikerRangeBlock monikerRange)
    {
        if (_monikerDefinition is null)
        {
            // Without a definition, the range is only split on `||`: operators are not evaluated
            return string.Join(' ', monikerRange.MonikerRange.Split("||").Select(name => name.Trim()).Where(name => name.Length > 0));
        }

        var (monikers, errors) = _evaluationCache.GetOrAdd(monikerRange.MonikerRange, EvaluateRange);

        foreach (var error in errors)
        {
            _context.LogWarning(error.Code, $"Invalid moniker range: {error.Message}", monikerRange, line: monikerRange.Line);
        }

        if (monikers.Count == 0 && errors.Count == 0)
        {
            _context.LogWarning(
                "empty-moniker-zone",
                $"Moniker range '{monikerRange.MonikerRange}' evaluates to no moniker, the content of the zone is dropped.",
                monikerRange,
                line: monikerRange.Line);
        }

        monikerRange.Monikers = monikers;
        return string.Join(' ', monikers);

        (IReadOnlyList<string>, IReadOnlyList<MonikerRangeError>) EvaluateRange(string range)
        {
            _monikerDefinition.TryEvaluate(range, out var monikers, out var errors);
            return (monikers, errors);
        }
    }
}
