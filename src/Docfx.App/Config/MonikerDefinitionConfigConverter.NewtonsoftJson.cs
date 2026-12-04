// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Docfx.MarkdigEngine.Extensions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Docfx;

internal partial class MonikerDefinitionConfigConverter
{
    /// <summary>
    /// JsonConverter for <see cref="MonikerDefinitionConfig"/>.
    /// </summary>
    internal class NewtonsoftJsonConverter : JsonConverter
    {
        /// <inheritdoc/>
        public override bool CanConvert(Type objectType)
        {
            return objectType == typeof(MonikerDefinitionConfig);
        }

        /// <inheritdoc/>
        public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            var token = JToken.Load(reader);
            return ReadToken(token, serializer);
        }

        /// <inheritdoc/>
        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            var config = (MonikerDefinitionConfig)value;
            if (config?.FilePath != null)
            {
                writer.WriteValue(config.FilePath);
            }
            else
            {
                serializer.Serialize(writer, config?.Inline);
            }
        }

        internal static MonikerDefinitionConfig ReadToken(JToken token, JsonSerializer serializer)
        {
            return token.Type switch
            {
                JTokenType.String => new MonikerDefinitionConfig { FilePath = (string)token },
                JTokenType.Array => new MonikerDefinitionConfig { Inline = new MonikerDefinition { Monikers = token.ToObject<List<Moniker>>(serializer) } },
                JTokenType.Object => new MonikerDefinitionConfig { Inline = token.ToObject<MonikerDefinition>(serializer) },
                _ => throw new JsonSerializationException($"{token.Type} is not a valid moniker definition. Expect the path of a moniker definition file, or the moniker definition itself."),
            };
        }
    }
}
