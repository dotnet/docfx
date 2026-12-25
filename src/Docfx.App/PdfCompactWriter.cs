// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokens;
using UglyToad.PdfPig.Writer;

#nullable enable

namespace Docfx.Pdf;

/// <summary>
/// Token writer that reduces the size of the PDF without changing its appearance.
/// </summary>
/// <remarks>
/// The PDF is merged from many PDFs that each embed their own copy of fonts and other resources.
/// To store these only once, objects are kept in memory until the document is complete. Then fonts are merged by
/// <see cref="PdfFontMerger"/>, equal objects are shared, and all objects are compressed. It requires PDF 1.5 or later.
/// </remarks>
internal class PdfCompactWriter : ITokenWriter
{
    private const int ObjectsPerObjectStream = 200;

    private static readonly NameToken s_columns = NameToken.Create("Columns");
    private static readonly NameToken s_colors = NameToken.Create("Colors");

    private readonly TokenWriter _tokenWriter = new();
    private Dictionary<IndirectReference, IToken> _objects = [];

    public bool WritingPageContents
    {
        get => _tokenWriter.WritingPageContents;
        set => _tokenWriter.WritingPageContents = value;
    }

    public void WriteToken(IToken token, Stream outputStream)
    {
        if (token is ObjectToken obj)
            _objects.Add(obj.Number, obj.Data);
        else
            _tokenWriter.WriteToken(token, outputStream);
    }

    public void WriteObject(long objectNumber, int generation, byte[] data, Stream outputStream)
        => throw new NotSupportedException();

    public void WriteCrossReferenceTable(
        IReadOnlyDictionary<IndirectReference, long> objectOffsets, IndirectReference catalogToken, Stream outputStream,
        IndirectReference? documentInformationReference, long? prevTableLocation)
    {
        PdfFontMerger.Merge(_objects);
        ShareEqualObjects();
        WriteDocument(catalogToken, documentInformationReference, outputStream);
        _objects = [];
    }

    private void ShareEqualObjects()
    {
        var streamHashes = new Dictionary<IndirectReference, byte[]>();

        // Repeat until nothing is shared, because sharing objects can make the objects that refer to them equal.
        while (true)
        {
            var shared = new Dictionary<IndirectReference, IndirectReference>();
            var seen = new Dictionary<string, IndirectReference>();
            foreach (var (reference, token) in _objects)
            {
                if (HasIdentity(token))
                    continue;

                var stream = token as StreamToken;
                var hash = SHA256.HashData(Serialize(stream?.StreamDictionary ?? token));
                if (stream != null)
                {
                    if (!streamHashes.TryGetValue(reference, out var streamHash))
                        streamHashes[reference] = streamHash = SHA256.HashData(stream.Data.Span);
                    hash = [.. hash, .. streamHash];
                }

                var key = Convert.ToBase64String(hash);
                if (!seen.TryAdd(key, reference))
                    shared[reference] = seen[key];
            }

            if (shared.Count is 0)
                return;

            _objects = _objects.Where(o => !shared.ContainsKey(o.Key)).ToDictionary(
                o => o.Key,
                o => MapReferences(o.Value, r => shared.GetValueOrDefault(r, r)));
        }

        // Pages must be unique even if they are equal, and an annotation must belong to a single page.
        static bool HasIdentity(IToken token)
            => token is DictionaryToken dictionary
            && dictionary.TryGet<NameToken>(NameToken.Type, out var type)
            && type.Data is "Page" or "Pages" or "Catalog" or "Annot";
    }

    private void WriteDocument(IndirectReference catalog, IndirectReference? information, Stream output)
    {
        // Assign new object numbers. Objects that are no longer referenced are skipped.
        var numbers = new Dictionary<IndirectReference, IndirectReference>();
        var pending = new Queue<IndirectReference>();
        Use(catalog);
        if (information is { } info)
            Use(info);

        var tokens = new List<IToken>();
        while (pending.TryDequeue(out var reference))
            tokens.Add(MapReferences(_objects.TryGetValue(reference, out var token) ? token : NullToken.Instance, Use));

        Parallel.For(0, tokens.Count, i =>
        {
            if (tokens[i] is StreamToken stream)
                tokens[i] = Compress(stream);
        });

        // Cross-reference entries. The first entry is always the head of the free object list.
        var entries = new List<(byte Type, long Field2, int Field3)> { (0, 0, ushort.MaxValue) };
        entries.AddRange(new (byte, long, int)[tokens.Count]);

        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i] is StreamToken stream)
            {
                entries[i + 1] = (1, output.Position, 0);
                WriteObjectToken(i + 1, stream);
            }
        }

        foreach (var chunk in Enumerable.Range(0, tokens.Count).Where(i => tokens[i] is not StreamToken).Chunk(ObjectsPerObjectStream))
        {
            var header = new StringBuilder();
            using var body = new MemoryStream();
            for (var i = 0; i < chunk.Length; i++)
            {
                header.Append($"{chunk[i] + 1} {body.Length} ");
                _tokenWriter.WriteToken(tokens[chunk[i]], body);
                body.WriteByte((byte)'\n');
                entries[chunk[i] + 1] = (2, entries.Count, i);
            }

            var objectStream = Compress(new StreamToken(
                new DictionaryToken(new Dictionary<NameToken, IToken>
                {
                    [NameToken.Type] = NameToken.ObjStm,
                    [NameToken.N] = new NumericToken(chunk.Length),
                    [NameToken.First] = new NumericToken(header.Length),
                }),
                [.. Encoding.ASCII.GetBytes(header.ToString()), .. body.ToArray()]));

            entries.Add((1, output.Position, 0));
            WriteObjectToken(entries.Count - 1, objectStream);
        }

        var crossReferenceOffset = output.Position;
        entries.Add((1, crossReferenceOffset, 0));

        const int EntrySize = 1 + 8 + 2;
        var table = new byte[entries.Count * EntrySize];
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = table.AsSpan(i * EntrySize, EntrySize);
            entry[0] = entries[i].Type;
            BinaryPrimitives.WriteInt64BigEndian(entry[1..], entries[i].Field2);
            BinaryPrimitives.WriteUInt16BigEndian(entry[9..], (ushort)entries[i].Field3);
        }

        var trailer = new Dictionary<NameToken, IToken>
        {
            [NameToken.Type] = NameToken.Xref,
            [NameToken.Size] = new NumericToken(entries.Count),
            [NameToken.W] = new ArrayToken([new NumericToken(1), new NumericToken(8), new NumericToken(2)]),
            [NameToken.Root] = new IndirectReferenceToken(numbers[catalog]),
        };
        if (information is { } informationReference)
            trailer[NameToken.Info] = new IndirectReferenceToken(numbers[informationReference]);
        WriteObjectToken(entries.Count - 1, Compress(new StreamToken(new DictionaryToken(trailer), table)));

        output.Write(Encoding.ASCII.GetBytes($"startxref\n{crossReferenceOffset}\n%%EOF"));

        IndirectReference Use(IndirectReference reference)
        {
            if (!numbers.TryGetValue(reference, out var number))
            {
                numbers[reference] = number = new(numbers.Count + 1, 0);
                pending.Enqueue(reference);
            }
            return number;
        }

        void WriteObjectToken(int number, IToken token)
            => _tokenWriter.WriteToken(new ObjectToken(XrefLocation.File(output.Position), new(number, 0), token), output);
    }

    private byte[] Serialize(IToken token)
    {
        using var stream = new MemoryStream();
        _tokenWriter.WriteToken(token, stream);
        return stream.ToArray();
    }

    private static IToken MapReferences(IToken token, Func<IndirectReference, IndirectReference> map) => token switch
    {
        IndirectReferenceToken reference => new IndirectReferenceToken(map(reference.Data)),
        ArrayToken array => new ArrayToken(array.Data.Select(item => MapReferences(item, map)).ToArray()),
        DictionaryToken dictionary => MapDictionary(dictionary, map),
        StreamToken stream => new StreamToken(MapDictionary(stream.StreamDictionary, map), stream.Data),
        _ => token,
    };

    private static DictionaryToken MapDictionary(DictionaryToken dictionary, Func<IndirectReference, IndirectReference> map)
        => new(dictionary.Data.ToDictionary(item => NameToken.Create(item.Key), item => MapReferences(item.Value, map)));

    internal static StreamToken Compress(StreamToken stream)
    {
        var dictionary = stream.StreamDictionary;
        var best = stream.Data;

        // Keep streams that use other filters, e.g. JPEG images.
        if (TryDecode(stream) is { } data)
        {
            if (Deflate(data) is var deflated && deflated.Length < best.Length)
            {
                best = deflated;
                dictionary = dictionary.With(NameToken.Filter, NameToken.FlateDecode);
            }

            if (TryPredict(dictionary, data) is var (predicted, parameters) &&
                Deflate(predicted) is var deflatedImage && deflatedImage.Length < best.Length)
            {
                best = deflatedImage;
                dictionary = dictionary.With(NameToken.Filter, NameToken.FlateDecode).With(NameToken.DecodeParms, parameters);
            }
        }

        return new(dictionary.With(NameToken.Length, new NumericToken(best.Length)), best);
    }

    /// <summary>
    /// Gets the decoded data of an uncompressed or deflated stream. Returns <c>null</c> for other filters.
    /// </summary>
    internal static byte[]? TryDecode(StreamToken stream)
    {
        if (stream.StreamDictionary.ContainsKey(NameToken.DecodeParms))
            return null;
        if (!stream.StreamDictionary.TryGet(NameToken.Filter, out var filter))
            return stream.Data.ToArray();
        if (filter is not NameToken { Data: "FlateDecode" })
            return null;

        try
        {
            using var inflate = new ZLibStream(new MemoryStream(stream.Data.ToArray()), CompressionMode.Decompress);
            using var data = new MemoryStream();
            inflate.CopyTo(data);
            return data.ToArray();
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static byte[] Deflate(byte[] data)
    {
        using var output = new MemoryStream();
        using (var deflate = new ZLibStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
            deflate.Write(data);
        return output.ToArray();
    }

    /// <summary>
    /// Applies PNG filters to image data, so that it can be compressed better. Chromium does not use these filters.
    /// </summary>
    private static (byte[] Data, DictionaryToken Parameters)? TryPredict(DictionaryToken dictionary, byte[] data)
    {
        if (!dictionary.TryGet<NameToken>(NameToken.Subtype, out var subtype) || subtype.Data != "Image" ||
            !dictionary.TryGet<NumericToken>(NameToken.BitsPerComponent, out var bits) || bits.Int != 8 ||
            !dictionary.TryGet<NumericToken>(NameToken.Width, out var width) || width.Int <= 0 ||
            !dictionary.TryGet<NumericToken>(NameToken.Height, out var height) || height.Int <= 0)
        {
            return null;
        }

        var colors = (int)(data.Length / ((long)width.Int * height.Int));
        if (colors is not (1 or 3 or 4) || data.Length != (long)width.Int * height.Int * colors)
            return null;

        var rowSize = width.Int * colors;
        var result = new byte[data.Length + height.Int];
        var candidate = new byte[rowSize];
        var previous = new byte[rowSize];

        for (var y = 0; y < height.Int; y++)
        {
            var row = data.AsSpan(y * rowSize, rowSize);
            var output = result.AsSpan(y * (rowSize + 1), rowSize + 1);
            var bestCost = long.MaxValue;

            // Choose the filter with the minimum sum of absolute differences, as recommended by the PNG specification.
            for (byte filter = 0; filter <= 4; filter++)
            {
                var cost = 0L;
                for (var x = 0; x < rowSize; x++)
                {
                    int left = x >= colors ? row[x - colors] : 0, up = previous[x], upLeft = x >= colors ? previous[x - colors] : 0;
                    candidate[x] = (byte)(row[x] - filter switch
                    {
                        1 => left,
                        2 => up,
                        3 => (left + up) / 2,
                        4 => Paeth(left, up, upLeft),
                        _ => 0,
                    });
                    cost += Math.Abs((int)(sbyte)candidate[x]);
                }

                if (cost < bestCost)
                {
                    bestCost = cost;
                    output[0] = filter;
                    candidate.CopyTo(output[1..]);
                }
            }

            row.CopyTo(previous);
        }

        return (result, new DictionaryToken(new Dictionary<NameToken, IToken>
        {
            [NameToken.Predictor] = new NumericToken(15),
            [s_colors] = new NumericToken(colors),
            [NameToken.BitsPerComponent] = new NumericToken(8),
            [s_columns] = new NumericToken(width.Int),
        }));

        static int Paeth(int left, int up, int upLeft)
        {
            var estimate = left + up - upLeft;
            int toLeft = Math.Abs(estimate - left), toUp = Math.Abs(estimate - up), toUpLeft = Math.Abs(estimate - upLeft);
            return toLeft <= toUp && toLeft <= toUpLeft ? left : toUp <= toUpLeft ? up : upLeft;
        }
    }
}
