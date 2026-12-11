// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Markdig.Parsers;
using Markdig.Syntax;

namespace Docfx.MarkdigEngine.Extensions;

public class MonikerRangeBlock : ContainerBlock
{
    public string MonikerRange { get; set; }
    public int ColonCount { get; set; }
    public bool Closed { get; set; }

    /// <summary>
    /// The monikers the range evaluates to against a moniker definition, in the order of the
    /// definition. Null when no moniker definition is configured: the range is then split on
    /// <c>||</c> for the <c>data-moniker</c> attribute. A zone that evaluates to no moniker
    /// is dropped from the rendered page.
    /// </summary>
    public IReadOnlyList<string> Monikers { get; set; }

    public MonikerRangeBlock(BlockParser parser) : base(parser)
    {
    }
}
