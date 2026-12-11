// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Docfx.Exceptions;
using Docfx.MarkdigEngine.Extensions;

namespace Docfx;

/// <summary>
/// The <c>monikerDefinition</c> build option: the monikers a documentation set covers, either
/// the path of a JSON definition file or the definition inline.
/// </summary>
[Newtonsoft.Json.JsonConverter(typeof(MonikerDefinitionConfigConverter.NewtonsoftJsonConverter))]
[System.Text.Json.Serialization.JsonConverter(typeof(MonikerDefinitionConfigConverter.SystemTextJsonConverter))]
internal class MonikerDefinitionConfig
{
    /// <summary>
    /// The path of a JSON moniker definition file, relative to the docfx.json file.
    /// </summary>
    public string FilePath { get; set; }

    /// <summary>
    /// The moniker definition declared inline.
    /// </summary>
    public MonikerDefinition Inline { get; set; }

    /// <summary>
    /// Loads the moniker definition the build uses: the inline definition, or the one of the
    /// definition file. Returns null when no definition is configured.
    /// </summary>
    public MonikerDefinition Load(string baseDirectory)
    {
        if (Inline != null)
        {
            return Inline;
        }

        if (FilePath == null)
        {
            return null;
        }

        var path = Path.GetFullPath(Path.Combine(baseDirectory, FilePath));
        if (!File.Exists(path))
        {
            throw new DocfxException($"The moniker definition file '{FilePath}' does not exist.");
        }

        try
        {
            return Decode(Newtonsoft.Json.Linq.JToken.Parse(File.ReadAllText(path)));
        }
        catch (Exception e)
        {
            throw new DocfxException($"Failed to load the moniker definition file '{FilePath}': {e.Message}");
        }
    }

    /// <summary>
    /// Decodes a moniker definition from a JSON token: the moniker list itself, or the
    /// object that holds it as <c>monikers</c>.
    /// </summary>
    internal static MonikerDefinition Decode(Newtonsoft.Json.Linq.JToken token, Newtonsoft.Json.JsonSerializer serializer = null)
    {
        serializer ??= Newtonsoft.Json.JsonSerializer.CreateDefault();
        return token.Type == Newtonsoft.Json.Linq.JTokenType.Array
            ? new MonikerDefinition { Monikers = token.ToObject<List<Moniker>>(serializer) }
            : token.ToObject<MonikerDefinition>(serializer);
    }
}
