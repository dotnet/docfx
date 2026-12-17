// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Markdig;
using Markdig.Extensions.CustomContainers;
using Markdig.Renderers;

namespace Docfx.MarkdigEngine.Extensions;

public class MonikerRangeExtension : IMarkdownExtension
{
    private readonly MarkdownContext _context;
    private readonly MonikerDefinition _monikerDefinition;

    public MonikerRangeExtension(MarkdownContext context, MonikerDefinition monikerDefinition = null)
    {
        _context = context;
        _monikerDefinition = monikerDefinition;
    }

    public void Setup(MarkdownPipelineBuilder pipeline)
    {
        if (pipeline.BlockParsers.Contains<CustomContainerParser>())
        {
            pipeline.BlockParsers.InsertBefore<CustomContainerParser>(new MonikerRangeParser(_context, _monikerDefinition));
        }
        else
        {
            pipeline.BlockParsers.AddIfNotAlready(new MonikerRangeParser(_context, _monikerDefinition));
        }
    }

    public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer)
    {
        if (renderer is HtmlRenderer htmlRenderer && !htmlRenderer.ObjectRenderers.Contains<MonikerRangeRender>())
        {
            htmlRenderer.ObjectRenderers.Insert(0, new MonikerRangeRender());
        }
    }
}
