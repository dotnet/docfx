// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Diagnostics;
using System.Text;
using System.Xml;
using System.Xml.Linq;

#nullable enable

namespace Docfx.Dotnet;

internal partial class XmlComment
{
    /// <summary>
    /// Gets markdown text from XElement.
    /// </summary>
    private static string GetMarkdownText(XElement elem)
    {
        // Gets HTML block tags from tree.
        var nodes = elem.GetBlockTags();

        // Insert HTML/Markdown separator lines.
        foreach (var node in nodes)
        {
            if (node.NeedEmptyLineBefore())
                node.EnsureEmptyLineBefore(node.Parent != elem);

            if (node.NeedEmptyLineAfter())
                node.EnsureEmptyLineAfter(node.Parent != elem);
        }

        return elem.GetInnerXml();
    }

    private static string GetInnerXml(XElement elem)
        => elem.GetInnerXml();
}

// Define file scoped extension methods for GetInnerXml.
static file class GetInnerXmlExtensions
{
    public static string GetInnerXml(this XElement elem)
    {
        using var sw = new StringWriter();
        using var writer = XmlWriter.Create(sw, new XmlWriterSettings
        {
            OmitXmlDeclaration = true,
            ConformanceLevel = ConformanceLevel.Fragment, // Required to write XML partial fragment
            Indent = false,                               // Preserve original indents
            NewLineChars = "\n",                          // Use LF
        });

        var nodes = elem.Nodes().ToArray();
        foreach (var node in nodes)
        {
            node.WriteTo(writer);
        }
        writer.Flush();

        var xml = sw.ToString();

        // Remove shared indents.
        xml = RemoveCommonIndent(xml);

        // Trim beginning spaces/lines if text starts with HTML tag.
        // It is necessary to avoid it being handled as a markdown code block.
        var firstNode = nodes.FirstOrDefault(x => !x.IsWhitespaceNode());
        if (firstNode != null && firstNode.NodeType == XmlNodeType.Element)
            xml = xml.TrimStart();

        // Trim ending spaces/lines if text ends with HTML tag.
        var lastNode = nodes.LastOrDefault(x => !x.IsWhitespaceNode());
        if (lastNode != null && lastNode.NodeType == XmlNodeType.Element)
            xml = xml.TrimEnd();

        return xml;
    }

    private static string RemoveCommonIndent(string text)
    {
        ReadOnlySpan<char> span = text.AsSpan();

        // 1st pass: Compute minimum indent (excluding <pre> blocks)
        // Note: The first line is excluded because it starts right after the opening tag.
        // Its indent reflects tag placement, not content indentation.
        bool inPre = false;
        int minIndent = int.MaxValue;

        int pos = 0;
        bool isFirstLine = true;
        while (pos < span.Length)
        {
            var line = ReadLine(span, ref pos);

            if (!inPre && !isFirstLine && !IsWhitespaceLine(line))
            {
                int indent = CountIndent(line);
                if (indent < minIndent)
                    minIndent = indent;
            }
            isFirstLine = false;

            inPre = UpdatePreFlag(inPre, line);
        }

        if (minIndent == int.MaxValue)
            minIndent = 0;

        // 2nd pass: build result
        var sb = new StringBuilder(text.Length);

        inPre = false;
        pos = 0;

        while (pos < span.Length)
        {
            var line = ReadLine(span, ref pos);

            if (!inPre && line.Length != 0)
            {
                int remove = Math.Min(minIndent, CountIndent(line));
                sb.Append(line.Slice(remove));
            }
            else
            {
                sb.Append(line);
            }

            sb.Append('\n');

            inPre = UpdatePreFlag(inPre, line);
        }

        // Ensure trailing newline
        sb.Append('\n');

        return sb.ToString();
    }

    private static int CountIndent(ReadOnlySpan<char> line)
    {
        int i = 0;
        while (i < line.Length && HelperMethods.IsIndentChar(line[i]))
            i++;
        return i;
    }

    private static bool UpdatePreFlag(bool inPre, ReadOnlySpan<char> line)
    {
        var trimmed = line.Trim();

        // Check start tag (It might contains attribute）
        if (!inPre && trimmed.StartsWith("<pre", StringComparison.OrdinalIgnoreCase))
            inPre = true;

        // Check tag end exits.
        if (inPre && trimmed.EndsWith("</pre>", StringComparison.OrdinalIgnoreCase))
            inPre = false;

        return inPre;
    }

    private static bool IsWhitespaceLine(ReadOnlySpan<char> line)
    {
        foreach (var c in line)
        {
            if (!char.IsWhiteSpace(c))
                return false;
        }
        return true;
    }

    private static ReadOnlySpan<char> ReadLine(ReadOnlySpan<char> text, ref int pos)
    {
        int start = pos;
        while (pos < text.Length && text[pos] != '\n')
            ++pos;

        int length = pos - start;

        // skip '\n'
        if (pos < text.Length && text[pos] == '\n')
            ++pos;

        return text.Slice(start, length);
    }
}

// Define file scoped extension methods for XNode/XElement.
static file class XNodeExtensions
{
    /// <summary>
    /// The whole spacing rule is defined ONLY here.
    /// Key = (left, right)
    /// Value = need empty line between them
    /// </summary>
    private static readonly Dictionary<(NodeKind prev, NodeKind next), bool> NeedEmptyLineRules = new()
    {
        //Block -> *
        [(NodeKind.Block, NodeKind.Other)] = false,
        [(NodeKind.Block, NodeKind.Block)] = false,
        [(NodeKind.Block, NodeKind.Pre)] = true,
        [(NodeKind.Block, NodeKind.Text)] = true,

        // Pre -> *
        [(NodeKind.Pre, NodeKind.Other)] = true,
        [(NodeKind.Pre, NodeKind.Block)] = true,
        [(NodeKind.Pre, NodeKind.Pre)] = false,
        [(NodeKind.Pre, NodeKind.Text)] = true,

        // Other -> *
        [(NodeKind.Other, NodeKind.Block)] = false,
        [(NodeKind.Other, NodeKind.Pre)] = true,
        [(NodeKind.Other, NodeKind.Other)] = false,
        [(NodeKind.Other, NodeKind.Text)] = true,

        // Text -> *
        [(NodeKind.Text, NodeKind.Block)] = true,
        [(NodeKind.Text, NodeKind.Pre)] = true,
        [(NodeKind.Text, NodeKind.Other)] = true,
        [(NodeKind.Text, NodeKind.Text)] = false,
    };

    private static readonly HashSet<string> BlockTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "ol",
        "p",
        "table",
        "ul",

        // Recommended XML tags for C# documentation comments
        // https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/xmldoc/recommended-tags
        // Note: Some XML tags(e.g. `<para>`/`<list>`) are pre-processed and converted to HTML tags.
        "example",
        
        // Other tags
        "pre",
    };

    private enum NodeKind
    {
        // XElement
        Block, // HTML element that requires empty line before/after tag.
        Pre,   // <pre> tag. It's handled same as block type. It require additional rules.
        Other, // Other HTML tags

        // XText
        Text,
    }

    private enum Direction
    {
        Before,
        After,
    }

    public static XElement[] GetBlockTags(this XElement elem)
    {
        return elem.Descendants()
                   .Where(e => BlockTags.Contains(e.Name.LocalName))
                   .ToArray();
    }

    public static bool NeedEmptyLineBefore(this XElement node)
        => NeedEmptyLine(node, Direction.Before);

    public static void EnsureEmptyLineBefore(this XElement node, bool nested)
        => EnsureEmptyLine(node, Direction.Before, nested);

    public static bool NeedEmptyLineAfter(this XElement node)
        => NeedEmptyLine(node, Direction.After);

    public static void EnsureEmptyLineAfter(this XElement node, bool nested)
        => EnsureEmptyLine(node, Direction.After, nested);

    private static bool NeedEmptyLine(this XElement node, Direction direction)
    {
        // Check whitespace text node.
        XNode? neighborNode = FindNonWhitespaceNeighbor(node, direction);

        if (neighborNode == null)
            return false;

        NodeKind leftKind;
        NodeKind rightKind;

        if (direction == Direction.Before)
        {
            leftKind = GetNodeKind(neighborNode);
            rightKind = GetNodeKind(node);
        }
        else
        {
            leftKind = GetNodeKind(node);
            rightKind = GetNodeKind(neighborNode);
        }

        return NeedEmptyLineRules.TryGetValue((leftKind, rightKind), out var result) && result;
    }

    private static void EnsureEmptyLine(this XElement node, Direction direction, bool nested = false)
    {
        var adjacentNode = node.GetAdjacentNode(direction);

        switch (adjacentNode)
        {
            case null:
            case XElement:
                var separator = $"\n\n{GetIndentToInsert(node, direction)}";
                if (direction == Direction.Before)
                    node.AddBeforeSelf(new XText(separator));
                else
                    node.AddAfterSelf(new XText(separator));
                return;

            case XText textNode:
                int count = textNode.CountConsecutiveNewLines(direction, out var insertIndex);
                var newLineChars = count switch
                {
                    0 => "\n\n",
                    1 => "\n",
                    _ => "",
                };

                if (newLineChars == "")
                {
                    // It's not expected to be called. Because it's skipped by NeedEmptyLine check.
                    Debug.Assert(textNode.HasEmptyLine(direction));
                    return;
                }

                // Align the nested tag and adjacent texts with their container,
                // so the new blank line does not turn them into a code block.
                if (nested && !textNode.IsWhitespaceNode())
                {
                    var parentIndent = GetLineIndent(node.Parent!);
                    switch (direction)
                    {
                        case Direction.Before:
                            AlignPrecedingTextToParentIndent(textNode, insertIndex, newLineChars, parentIndent);
                            return;
                        case Direction.After:
                            if (TryGetSingleTrailingParagraphContentStart(textNode, insertIndex, out var contentStart))
                            {
                                AlignFollowingTextToParentIndent(textNode, insertIndex, contentStart, newLineChars, parentIndent);
                                return;
                            }
                            break;
                        default:
                            break;
                    }
                }

                var indent = GetIndentToInsert(node, direction);
                textNode.Value = textNode.Value.Insert(insertIndex, $"{newLineChars}{indent}");
                return;

            default:
                return;
        }
    }

    private static NodeKind GetNodeKind(XNode node)
    {
        if (node is not XElement elem)
            return NodeKind.Text;

        if (elem.IsPreTag())
            return NodeKind.Pre;

        if (elem.IsBlockTag())
            return NodeKind.Block;

        return NodeKind.Other;
    }

    private static XNode? GetAdjacentNode(this XNode node, Direction direction)
    {
        return direction == Direction.Before
            ? node.PreviousNode
            : node.NextNode;
    }

    private static XNode? FindNonWhitespaceNeighbor(this XNode node, Direction direction)
    {
        var current = node.GetAdjacentNode(direction);

        while (current != null && current.IsWhitespaceNode())
            current = current.GetAdjacentNode(direction);

        // If node is not found. Use parent instead.
        current ??= node.Parent;

        return current;
    }

    private static T? FindNeighbor<T>(this XNode node, Direction direction)
        where T : XNode
    {
        var current = node.GetAdjacentNode(direction);

        while (current != null && current is not T)
            current = current.GetAdjacentNode(direction);

        return (T?)current;
    }

    private static bool HasEmptyLine(this XText node, Direction direction)
      => node.CountConsecutiveNewLines(direction, out _) >= 2;

    private static bool HasBlankLine(this ReadOnlySpan<char> text, int startIndex = 0)
    {
        var index = startIndex;
        while (true)
        {
            var relativeLineEnd = text.Slice(index).IndexOf('\n');
            if (relativeLineEnd < 0)
                return false; // Blank line not found

            var lineEnd = index + relativeLineEnd;
            var nextLineStart = lineEnd + 1;
            while (nextLineStart < text.Length && HelperMethods.IsIndentChar(text[nextLineStart]))
                nextLineStart++;

            if (nextLineStart < text.Length && text[nextLineStart] == '\n')
                return true;

            index = lineEnd + 1;
        }
    }

    private static void AlignPrecedingTextToParentIndent(XText textNode, int insertIndex, string newLineChars, string parentIndent)
    {
        var prefix = textNode.Value.Substring(0, insertIndex);
        var lineEnd = prefix.Length;
        if (lineEnd > 0 && prefix[lineEnd - 1] == '\n')
            lineEnd--;

        var lineStart = lineEnd == 0 ? 0 : prefix.LastIndexOf('\n', lineEnd - 1) + 1;
        var contentStart = lineStart;
        while (contentStart < lineEnd && prefix[contentStart].IsIndentChar())
            contentStart++;

        textNode.Value =
            prefix.Substring(0, lineStart) + parentIndent +
            prefix.Substring(contentStart) + newLineChars + parentIndent;
    }

    private static void AlignFollowingTextToParentIndent(XText textNode, int insertIndex, int contentStart, string newLineChars, string parentIndent)
    {
        var value = textNode.Value;
        var lineStart = contentStart;
        while (lineStart > insertIndex && value[lineStart - 1] != '\n')
            lineStart--;

        textNode.Value =
            value.Substring(0, insertIndex) + newLineChars +
            value.Substring(insertIndex, lineStart - insertIndex) + parentIndent +
            value.Substring(contentStart);
    }

    private static bool TryGetSingleTrailingParagraphContentStart(XText textNode, int insertIndex, out int contentStart)
    {
        var text = textNode.Value;
        contentStart = insertIndex;
        while (contentStart < text.Length && (text[contentStart] == '\n' || text[contentStart].IsIndentChar()))
            contentStart++;

        if (text.HasBlankLine(contentStart))
            return false;

        // Check sibling nodes after the text node.
        // If there is a block tag, it means the text node is not a single paragraph.
        for (var sibling = textNode.NextNode; sibling != null; sibling = sibling.NextNode)
        {
            if (sibling is XElement element && element.IsBlockTag())
                return false;

            if (sibling is XText followingText && followingText.Value.HasBlankLine())
                return false;
        }

        return true;
    }

    /// <summary>
    /// Counts consecutive '\n' characters that exist before/after
    /// </summary>
    /// <param name="direction">
    /// Direction.Before scans from the end
    /// Direction.After scans from the beginning.
    /// </param>
    /// <param name="insertIndex">
    /// The position where new content should be inserted.
    /// It's determined from the first newline found.
    /// </param>
    /// <returns>
    /// The number of consecutive newline characters found.
    /// </returns>
    private static int CountConsecutiveNewLines(this XText node, Direction direction, out int insertIndex)
    {
        var span = node.Value.AsSpan();
        int count = 0;

        switch (direction)
        {
            case Direction.Before:
                insertIndex = span.Length;
                for (int i = span.Length - 1; i >= 0; --i)
                {
                    char c = span[i];

                    if (c.IsIndentChar())
                        continue;

                    if (c != '\n')
                        break;

                    if (count == 0)
                        insertIndex = i + 1;

                    count++;
                }
                return count;

            case Direction.After:
                insertIndex = 0;
                for (int i = 0; i < span.Length; ++i)
                {
                    char c = span[i];

                    if (c.IsIndentChar())
                        continue;

                    if (c != '\n')
                        break;

                    if (count == 0)
                        insertIndex = i;

                    count++;
                }
                return count;

            default:
                throw new UnreachableException();
        }
    }

    private static string GetIndentToInsert(XElement node, Direction direction)
    {
        // Check whether there is an existing indent.
        if (node.TryGetCurrentIndent(direction, out _))
            return "";

        return GetLineIndent(node);
    }

    private static string GetLineIndent(XElement node)
    {
        // Inline children inherit the indentation of the line containing their parent.
        for (XElement? current = node; current != null; current = current.Parent)
        {
            var beforeTextNode = current.FindNeighbor<XText>(Direction.Before);
            if (beforeTextNode != null && beforeTextNode.Value.Contains('\n'))
                return beforeTextNode.GetIndentFromLastLine();
        }

        return "";
    }

    private static bool TryGetCurrentIndent(this XElement node, Direction direction, out string indent)
    {
        indent = "";

        var adjacentNode = node.GetAdjacentNode(direction);
        if (adjacentNode == null || adjacentNode is not XText textNode)
            return false;

        ReadOnlySpan<char> result = direction switch
        {
            Direction.Before => GetIndentBefore(textNode.Value),
            Direction.After => GetIndentAfter(textNode.Value),
            _ => throw new UnreachableException()
        };

        if (result.IsEmpty)
            return false;

        indent = result.ToString();
        return true;
    }

    private static string GetIndentBefore(ReadOnlySpan<char> span)
    {
        int lastNewLine = span.LastIndexOf('\n');
        if (lastNewLine < 0)
            return "";

        var lastLineSpan = span[(lastNewLine + 1)..];
        if (lastLineSpan.Length == 0)
            return "";

        if (lastLineSpan.ContainsAnyExcept([' ', '\t']))
            return "";

        return lastLineSpan.ToString();
    }

    private static string GetIndentAfter(ReadOnlySpan<char> span)
    {
        int i = 0;

        while (i < span.Length)
        {
            int lineStart = i;

            int indentLength = span[i..].IndexOfAnyExcept([' ', '\t']);
            if (indentLength < 0)
                return "";

            i += indentLength;
            int indentEnd = i;

            // Skip empty line
            if (span[i] == '\n')
            {
                i++;
                continue;
            }

            // Return indent
            return span.Slice(lineStart, indentEnd - lineStart).ToString();
        }

        return "";
    }

    private static string GetIndentFromLastLine(this XText textNode)
    {
        ReadOnlySpan<char> text = textNode.Value;

        int lastNewLineIndex = text.LastIndexOf('\n');
        if (lastNewLineIndex < 0)
            return "";

        var line = text.Slice(lastNewLineIndex + 1);

        if (line.IsEmpty)
            return "";

        if (!line.ContainsAnyExcept([' ', '\t']))
            return line.ToString();

        int index = line.IndexOfAnyExcept([' ', '\t']);
        if (index <= 0)
            return "";

        return line.Slice(0, index).ToString();
    }

    private static bool IsPreTag(this XElement elem)
        => elem.Name.LocalName == "pre";

    private static bool IsBlockTag(this XElement elem)
        => BlockTags.Contains(elem.Name.LocalName);
}

// Define helper methods that are shared between extensions.
static file class HelperMethods
{
    public static bool IsIndentChar(this char c)
        => c == ' ' || c == '\t';

    public static bool IsWhitespaceNode(this XNode node)
    {
        if (node is not XText textNode)
            return false;

        return textNode.Value.All(char.IsWhiteSpace);
    }
}
