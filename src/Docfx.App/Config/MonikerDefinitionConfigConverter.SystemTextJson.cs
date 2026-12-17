// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json;
using System.Text.Json.Serialization;
using Docfx.MarkdigEngine.Extensions;

namespace Docfx;

internal partial class MonikerDefinitionConfigConverter
{
    /// <summary>
    /// JsonConverter for <see cref="MonikerDefinitionConfig"/>.
    /// </summary>
    internal class SystemTextJsonConverter : JsonConverter<MonikerDefinitionConfig>
    {
        public override MonikerDefinitionConfig Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            var root = document.RootElement;
            switch (root.ValueKind)
            {
                case JsonValueKind.String:
                    return new MonikerDefinitionConfig { FilePath = root.GetString() };
                case JsonValueKind.Array:
                    return new MonikerDefinitionConfig { Inline = new MonikerDefinition { Monikers = root.Deserialize<List<Moniker>>(options) } };
                case JsonValueKind.Object:
                    return new MonikerDefinitionConfig { Inline = root.Deserialize<MonikerDefinition>(options) };
                default:
                    throw new JsonException($"{root.ValueKind} is not a valid moniker definition. Expect the path of a moniker definition file, or the moniker definition itself.");
            }
        }

        public override void Write(Utf8JsonWriter writer, MonikerDefinitionConfig value, JsonSerializerOptions options)
        {
            if (value?.FilePath != null)
            {
                writer.WriteStringValue(value.FilePath);
            }
            else
            {
                JsonSerializer.Serialize(writer, value?.Inline, options);
            }
        }
    }
}
