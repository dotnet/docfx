// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokens;

#nullable enable

namespace Docfx.Pdf;

/// <summary>
/// Merges the TrueType font subsets that Chromium embeds in each PDF it prints.
/// </summary>
/// <remarks>
/// Each subset contains the glyphs used by one PDF, and the tables shared by all glyphs, which are most of its size.
/// Glyphs keep their number from the original font, and text refers to glyphs by number, so subsets can be merged
/// without changing the text. Fonts that are embedded in any other way are not changed.
/// </remarks>
internal static partial class PdfFontMerger
{
    private static readonly NameToken s_length1 = NameToken.Create("Length1");

    // Tables that a TrueType font needs in a PDF. The cmap table is not needed, because the PDF maps characters to glyphs.
    // The gasp table is optional, but Windows smooths text differently without it.
    private static readonly string[] s_sharedTables = ["cvt ", "fpgm", "gasp", "prep"];
    private static readonly string[] s_requiredTables = ["glyf", "head", "hhea", "hmtx", "loca", "maxp"];

    private record struct Glyph(byte[] Outline, ushort Advance, short LeftSideBearing);

    /// <summary>
    /// Represents a font subset embedded in one PDF, or multiple merged subsets.
    /// </summary>
    private class Font
    {
        public required Dictionary<string, byte[]> Tables { get; init; }
        public required DictionaryToken Descendant { get; init; }
        public required DictionaryToken Descriptor { get; init; }
        public required SortedDictionary<int, Glyph> Glyphs { get; init; }
        public required SortedDictionary<int, double> Widths { get; init; }
        public required SortedDictionary<int, string> Unicode { get; init; }
    }

    private class MergedFont(Font font)
    {
        public Font Font { get; } = font;

        /// <summary>
        /// Gets the references to the merged fonts, grouped by glyph to text mapping.
        /// Fonts that map the same glyph to different text are in different groups.
        /// </summary>
        public List<(SortedDictionary<int, string> Unicode, List<IndirectReference> References)> Encodings { get; } = [];
    }

    public static void Merge(Dictionary<IndirectReference, IToken> objects)
    {
        var mergedFonts = new Dictionary<string, List<MergedFont>>();

        foreach (var (reference, token) in objects)
        {
            if (token is not DictionaryToken type0 || TryRead(type0) is not { } font)
                continue;

            var key = GetKey(type0, font);
            if (!mergedFonts.TryGetValue(key, out var candidates))
                mergedFonts[key] = candidates = [];

            var merged = candidates.Find(candidate => TryAdd(candidate.Font, font));
            if (merged is null)
                candidates.Add(merged = new(font));

            var encoding = merged.Encodings.Find(e => !HasConflict(e.Unicode, font.Unicode));
            if (encoding.References is null)
                merged.Encodings.Add(encoding = (new(font.Unicode), []));
            foreach (var (glyph, text) in font.Unicode)
                encoding.Unicode[glyph] = text;
            encoding.References.Add(reference);
        }

        var nextNumber = objects.Count is 0 ? 1 : objects.Keys.Max(r => r.ObjectNumber) + 1;
        var index = 0;
        foreach (var merged in mergedFonts.Values.SelectMany(fonts => fonts))
        {
            var font = merged.Font;
            var name = NameToken.Create($"{GetSubsetTag(index++)}+{GetFontName(font.Descendant)}");
            var file = WriteTrueType(font);

            var fileReference = Add(new StreamToken(
                new DictionaryToken(new Dictionary<NameToken, IToken> { [s_length1] = new NumericToken(file.Length) }), file));
            var descriptorReference = Add(font.Descriptor
                .With(NameToken.FontName, name)
                .With(NameToken.FontFile2, fileReference));
            var descendantReference = Add(font.Descendant
                .With(NameToken.BaseFont, name)
                .With(NameToken.FontDescriptor, descriptorReference)
                .With(NameToken.Dw, NumericToken.Zero)
                .With(NameToken.W, WriteWidths(font.Widths)));

            foreach (var (unicode, references) in merged.Encodings)
            {
                var unicodeReference = Add(new StreamToken(DictionaryToken.Empty, WriteUnicode(unicode)));
                foreach (var reference in references)
                {
                    objects[reference] = ((DictionaryToken)objects[reference])
                        .With(NameToken.BaseFont, name)
                        .With(NameToken.DescendantFonts, new ArrayToken([descendantReference]))
                        .With(NameToken.ToUnicode, unicodeReference);
                }
            }
        }

        IndirectReferenceToken Add(IToken token)
        {
            var reference = new IndirectReference(nextNumber++, 0);
            objects.Add(reference, token);
            return new(reference);
        }

        IToken? Get(DictionaryToken dictionary, NameToken name)
            => dictionary.TryGet(name, out var value) ? Resolve(value) : null;

        IToken? Resolve(IToken token)
            => token is IndirectReferenceToken reference ? objects.GetValueOrDefault(reference.Data) : token;

        Font? TryRead(DictionaryToken type0)
        {
            if (Get(type0, NameToken.Type) is not NameToken { Data: "Font" } ||
                Get(type0, NameToken.Subtype) is not NameToken { Data: "Type0" } ||
                Get(type0, NameToken.Encoding) is not NameToken { Data: "Identity-H" or "Identity-V" } ||
                Get(type0, NameToken.DescendantFonts) is not ArrayToken { Length: 1 } descendants ||
                Resolve(descendants[0]) is not DictionaryToken descendant ||
                Get(descendant, NameToken.Subtype) is not NameToken { Data: "CIDFontType2" } ||
                Get(descendant, NameToken.CidToGidMap) is not NameToken { Data: "Identity" } ||
                Get(descendant, NameToken.BaseFont) is not NameToken ||
                Get(descendant, NameToken.FontDescriptor) is not DictionaryToken descriptor ||
                Get(descriptor, NameToken.FontFile2) is not StreamToken fileStream ||
                PdfCompactWriter.TryDecode(fileStream) is not { } file ||
                Get(type0, NameToken.ToUnicode) is not StreamToken unicodeStream ||
                PdfCompactWriter.TryDecode(unicodeStream) is not { } unicodeData ||
                TryReadUnicode(unicodeData) is not { } unicode ||
                TryReadWidths(Get(descendant, NameToken.W) as ArrayToken) is not { } widths ||
                TryReadTables(file) is not { } tables)
            {
                return null;
            }

            if (TryReadGlyphs(tables, unicode) is not { } glyphs)
                return null;

            // Chromium writes widths as ranges that also cover glyphs missing from the subset. Keep widths of existing glyphs only.
            var defaultWidth = Get(descendant, NameToken.Dw) is NumericToken number ? number.Double : 1000;
            widths = new(glyphs.Keys.ToDictionary(id => id, id => widths.GetValueOrDefault(id, defaultWidth)));

            return new()
            {
                Tables = tables,
                Descendant = descendant,
                Descriptor = descriptor,
                Glyphs = glyphs,
                Widths = widths,
                Unicode = unicode,
            };
        }
    }

    /// <summary>
    /// Gets a key that is the same for all subsets of a font.
    /// </summary>
    private static string GetKey(DictionaryToken type0, Font font)
    {
        var tables = s_sharedTables.Select(name => font.Tables.TryGetValue(name, out var table) ? Hash(table) : "");
        return string.Join('\n', [
            GetFontName(font.Descendant),
            type0.Without(NameToken.BaseFont).Without(NameToken.DescendantFonts).Without(NameToken.ToUnicode).ToString(),
            font.Descendant.Without(NameToken.BaseFont).Without(NameToken.FontDescriptor).Without(NameToken.Dw).Without(NameToken.W).ToString(),
            font.Descriptor.Without(NameToken.FontName).Without(NameToken.FontFile2).ToString(),
            Hash(font.Tables["head"].AsSpan(16, 4)), // Flags and units per em.
            .. tables]);

        static string Hash(ReadOnlySpan<byte> data) => Convert.ToHexString(SHA256.HashData(data));
    }

    private static string GetFontName(DictionaryToken descendant)
    {
        var name = descendant.TryGet<NameToken>(NameToken.BaseFont, out var baseFont) ? baseFont.Data : "";
        return name.Length > 7 && name[6] == '+' ? name[7..] : name;
    }

    private static string GetSubsetTag(int index)
    {
        var tag = new char[6];
        for (var i = tag.Length - 1; i >= 0; i--, index /= 26)
            tag[i] = (char)('A' + index % 26);
        return new(tag);
    }

    private static bool HasConflict<T>(SortedDictionary<int, T> x, SortedDictionary<int, T> y)
        => y.Any(item => x.TryGetValue(item.Key, out var value) && !EqualityComparer<T>.Default.Equals(value, item.Value));

    private static bool TryAdd(Font target, Font font)
    {
        // Fonts can't be merged when the same glyph number is used for different glyphs.
        if (HasConflict(target.Widths, font.Widths))
            return false;
        foreach (var (id, glyph) in font.Glyphs)
        {
            if (target.Glyphs.TryGetValue(id, out var other) &&
                !(glyph.Advance == other.Advance && glyph.LeftSideBearing == other.LeftSideBearing && glyph.Outline.AsSpan().SequenceEqual(other.Outline)))
            {
                return false;
            }
        }

        foreach (var (id, glyph) in font.Glyphs)
            target.Glyphs.TryAdd(id, glyph);
        foreach (var (id, width) in font.Widths)
            target.Widths.TryAdd(id, width);

        // Use the larger value of all limits. These are unsigned, and stored after the version and number of glyphs.
        byte[] maxp = target.Tables["maxp"], otherMaxp = font.Tables["maxp"];
        for (var i = 6; i + 2 <= Math.Min(maxp.Length, otherMaxp.Length); i += 2)
            WriteUInt16(maxp, i, Math.Max(ReadUInt16(maxp, i), ReadUInt16(otherMaxp, i)));

        // Merge the bounding box, which is stored as xMin, yMin, xMax, yMax.
        byte[] head = target.Tables["head"], otherHead = font.Tables["head"];
        for (var i = 36; i < 44; i += 2)
        {
            short x = ReadInt16(head, i), y = ReadInt16(otherHead, i);
            WriteUInt16(head, i, (ushort)(i < 40 ? Math.Min(x, y) : Math.Max(x, y)));
        }

        return true;
    }

    private static Dictionary<string, byte[]>? TryReadTables(byte[] file)
    {
        if (file.Length < 12 || BinaryPrimitives.ReadUInt32BigEndian(file) != 0x00010000)
            return null;

        var tables = new Dictionary<string, byte[]>();
        for (var i = 0; i < ReadUInt16(file, 4); i++)
        {
            var record = 12 + i * 16;
            if (record + 16 > file.Length)
                return null;

            var offset = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(record + 8));
            var length = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(record + 12));
            if ((long)offset + length > file.Length)
                return null;

            tables[Encoding.ASCII.GetString(file, record, 4)] = file.AsSpan((int)offset, (int)length).ToArray();
        }

        return s_requiredTables.All(tables.ContainsKey)
            && tables["head"].Length >= 54 && tables["hhea"].Length >= 36 && tables["maxp"].Length >= 6 ? tables : null;
    }

    /// <summary>
    /// Reads the glyphs that exist in the subset.
    /// Glyphs that are not in the subset have no outline and no advance. Existing glyphs may have no outline, e.g. space.
    /// </summary>
    private static SortedDictionary<int, Glyph>? TryReadGlyphs(Dictionary<string, byte[]> tables, SortedDictionary<int, string> unicode)
    {
        byte[] glyf = tables["glyf"], loca = tables["loca"], hmtx = tables["hmtx"];
        var count = ReadUInt16(tables["maxp"], 4);
        var metricCount = ReadUInt16(tables["hhea"], 34);
        var isLong = ReadUInt16(tables["head"], 50) is not 0;

        if (metricCount is 0 || metricCount > count || loca.Length < (count + 1) * (isLong ? 4 : 2) ||
            hmtx.Length < metricCount * 4 + (count - metricCount) * 2)
        {
            return null;
        }

        if (unicode.Keys.Any(id => id >= count))
            return null;

        var glyphs = new SortedDictionary<int, Glyph>();
        for (var id = 0; id < count; id++)
        {
            long start = GetOffset(id), end = GetOffset(id + 1);
            if (start > end || end > glyf.Length)
                return null;

            var advance = ReadUInt16(hmtx, Math.Min(id, metricCount - 1) * 4);
            if (start == end && advance is 0 && !unicode.ContainsKey(id))
                continue;

            glyphs[id] = new(
                glyf.AsSpan((int)start, (int)(end - start)).ToArray(),
                advance,
                ReadInt16(hmtx, id < metricCount ? id * 4 + 2 : metricCount * 4 + (id - metricCount) * 2));
        }
        return glyphs;

        long GetOffset(int id) => isLong ? BinaryPrimitives.ReadUInt32BigEndian(loca.AsSpan(id * 4)) : ReadUInt16(loca, id * 2) * 2;
    }

    private static byte[] WriteTrueType(Font font)
    {
        var count = font.Glyphs.Count is 0 ? 1 : font.Glyphs.Keys.Max() + 1;
        var glyf = new MemoryStream();
        var offsets = new int[count + 1];
        var hmtx = new byte[count * 4];
        for (var id = 0; id < count; id++)
        {
            offsets[id] = (int)glyf.Length;
            if (font.Glyphs.TryGetValue(id, out var glyph))
            {
                glyf.Write(glyph.Outline);
                if (glyf.Length % 2 is 1)
                    glyf.WriteByte(0);
                WriteUInt16(hmtx, id * 4, glyph.Advance);
                WriteUInt16(hmtx, id * 4 + 2, (ushort)glyph.LeftSideBearing);
            }
        }
        offsets[count] = (int)glyf.Length;

        var isLong = glyf.Length > ushort.MaxValue * 2;
        var loca = new byte[offsets.Length * (isLong ? 4 : 2)];
        for (var i = 0; i < offsets.Length; i++)
        {
            if (isLong)
                BinaryPrimitives.WriteInt32BigEndian(loca.AsSpan(i * 4), offsets[i]);
            else
                WriteUInt16(loca, i * 2, (ushort)(offsets[i] / 2));
        }

        byte[] head = [.. font.Tables["head"]], hhea = [.. font.Tables["hhea"]], maxp = [.. font.Tables["maxp"]];
        head.AsSpan(8, 4).Clear(); // The file checksum must be calculated with this field set to zero.
        WriteUInt16(head, 50, (ushort)(isLong ? 1 : 0));
        WriteUInt16(hhea, 34, (ushort)count);
        WriteUInt16(maxp, 4, (ushort)count);

        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["glyf"] = glyf.ToArray(),
            ["head"] = head,
            ["hhea"] = hhea,
            ["hmtx"] = hmtx,
            ["loca"] = loca,
            ["maxp"] = maxp,
        };
        foreach (var name in s_sharedTables)
        {
            if (font.Tables.TryGetValue(name, out var table))
                tables[name] = table;
        }

        var file = new byte[12 + tables.Count * 16 + tables.Values.Sum(table => Align(table.Length))];
        var log = (int)Math.Log2(tables.Count);
        BinaryPrimitives.WriteUInt32BigEndian(file, 0x00010000);
        WriteUInt16(file, 4, (ushort)tables.Count);
        WriteUInt16(file, 6, (ushort)(16 << log));
        WriteUInt16(file, 8, (ushort)log);
        WriteUInt16(file, 10, (ushort)(tables.Count * 16 - (16 << log)));

        int record = 12, offset = 12 + tables.Count * 16, headOffset = 0;
        foreach (var (name, table) in tables)
        {
            table.CopyTo(file, offset);
            Encoding.ASCII.GetBytes(name, file.AsSpan(record));
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(record + 4), Checksum(file.AsSpan(offset, Align(table.Length))));
            BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(record + 8), offset);
            BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(record + 12), table.Length);
            if (name is "head")
                headOffset = offset;
            record += 16;
            offset += Align(table.Length);
        }
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(headOffset + 8), unchecked(0xB1B0AFBA - Checksum(file)));
        return file;

        static int Align(int length) => (length + 3) & ~3;

        static uint Checksum(ReadOnlySpan<byte> data)
        {
            var sum = 0u;
            for (; data.Length >= 4; data = data[4..])
                sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(data));
            return sum;
        }
    }

    private static SortedDictionary<int, double>? TryReadWidths(ArrayToken? array)
    {
        var widths = new SortedDictionary<int, double>();
        for (var i = 0; i < (array?.Length ?? 0);)
        {
            // Widths are written as `first [width ...]` or `first last width`.
            if (array![i] is not NumericToken first || i + 1 >= array.Length)
                return null;

            if (array[i + 1] is ArrayToken list)
            {
                for (var j = 0; j < list.Length; j++)
                {
                    if (list[j] is not NumericToken width)
                        return null;
                    widths[first.Int + j] = width.Double;
                }
                i += 2;
            }
            else if (i + 2 < array.Length && array[i + 1] is NumericToken last && array[i + 2] is NumericToken width)
            {
                if (last.Int > ushort.MaxValue)
                    return null;
                for (var id = first.Int; id <= last.Int; id++)
                    widths[id] = width.Double;
                i += 3;
            }
            else
            {
                return null;
            }
        }
        return widths;
    }

    private static ArrayToken WriteWidths(SortedDictionary<int, double> widths)
    {
        var result = new List<IToken>();
        var run = new List<IToken>();
        var next = -1;
        foreach (var (id, width) in widths)
        {
            if (id != next)
            {
                Flush();
                result.Add(new NumericToken(id));
            }
            run.Add(new NumericToken(width));
            next = id + 1;
        }
        Flush();
        return new(result);

        void Flush()
        {
            if (run.Count > 0)
                result.Add(new ArrayToken(run.ToArray()));
            run.Clear();
        }
    }

    [GeneratedRegex(@"begin(?<kind>bfchar|bfrange)(?<items>.*?)end\k<kind>", RegexOptions.Singleline)]
    private static partial Regex UnicodeSection();

    [GeneratedRegex(@"\G\s*<(?<first>[0-9A-Fa-f]{4})>\s*<(?<text>(?:[0-9A-Fa-f]{4})+)>\s*")]
    private static partial Regex UnicodeCharacter();

    [GeneratedRegex(@"\G\s*<(?<first>[0-9A-Fa-f]{4})>\s*<(?<last>[0-9A-Fa-f]{4})>\s*<(?<text>(?:[0-9A-Fa-f]{4})+)>\s*")]
    private static partial Regex UnicodeRange();

    /// <summary>
    /// Reads the text of each glyph as hexadecimal UTF-16. Returns <c>null</c> if the format is not the one Chromium writes.
    /// </summary>
    private static SortedDictionary<int, string>? TryReadUnicode(byte[] data)
    {
        var result = new SortedDictionary<int, string>();
        foreach (Match section in UnicodeSection().Matches(Encoding.Latin1.GetString(data)))
        {
            var items = section.Groups["items"].Value;
            var isRange = section.Groups["kind"].Value is "bfrange";
            var position = 0;
            while (position < items.Length && !string.IsNullOrWhiteSpace(items[position..]))
            {
                var match = (isRange ? UnicodeRange() : UnicodeCharacter()).Match(items, position);
                if (!match.Success)
                    return null;

                var first = Parse(match.Groups["first"].Value);
                var last = isRange ? Parse(match.Groups["last"].Value) : first;
                var text = match.Groups["text"].Value.ToUpperInvariant();
                for (var id = first; id <= last; id++)
                    result[id] = $"{text[..^4]}{(Parse(text[^4..]) + id - first) & 0xFFFF:X4}";
                position += match.Length;
            }
        }
        return result;

        static int Parse(string text) => int.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }

    private static byte[] WriteUnicode(SortedDictionary<int, string> unicode)
    {
        var result = new StringBuilder(
            """
            /CIDInit /ProcSet findresource begin
            12 dict begin
            begincmap
            /CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def
            /CMapName /Adobe-Identity-UCS def
            /CMapType 2 def
            1 begincodespacerange
            <0000> <FFFF>
            endcodespacerange

            """);
        foreach (var chunk in unicode.Chunk(100)) // A section can have at most 100 items.
        {
            result.Append($"{chunk.Length} beginbfchar\n");
            foreach (var (id, text) in chunk)
                result.Append($"<{id:X4}> <{text}>\n");
            result.Append("endbfchar\n");
        }
        result.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend");
        return Encoding.ASCII.GetBytes(result.ToString());
    }

    private static ushort ReadUInt16(byte[] data, int offset) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset));

    private static short ReadInt16(byte[] data, int offset) => BinaryPrimitives.ReadInt16BigEndian(data.AsSpan(offset));

    private static void WriteUInt16(byte[] data, int offset, ushort value) => BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset), value);
}
