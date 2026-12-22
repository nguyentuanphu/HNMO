// <copyright file="OnlyWriteBelowRootConverter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Json;

using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

/// <summary>Writes an object whole only at the outside of the JSON. Further inside, there is only its identifier.</summary>
/// <typeparam name="T">The type of the object.</typeparam>
/// <remarks>
/// It writes the properties itself, so that objects of the same type inside of the object come to this converter, too.
/// Unconfirmed: an object which was written before is only a reference, also at the outside.
/// </remarks>
public class OnlyWriteBelowRootConverter<T> : JsonConverter<T>
    where T : class, IIdentifiable
{
    private const int MaximumDepth = 3;

    private static readonly JsonTypeInfo Description = new DefaultJsonTypeInfoResolver().GetTypeInfo(typeof(T), new JsonSerializerOptions());

    /// <inheritdoc />
    /// <remarks>Nothing is read with this converter.</remarks>
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotImplementedException();

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        if (writer.CurrentDepth - 1 > MaximumDepth)
        {
            writer.WriteString("$id"u8, value.Id.ToString());
        }
        else
        {
            var isKnown = false;
            var reference = options.ReferenceHandler?.CreateResolver().GetReference(value, out isKnown) ?? value.Id.ToString();
            writer.WriteString(isKnown ? "$ref"u8 : "$id"u8, reference);
            if (!isKnown)
            {
                WriteProperties(writer, value, options);
            }
        }

        writer.WriteEndObject();
    }

    private static void WriteProperties(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        foreach (var property in Description.Properties.Where(x => x.Get is not null))
        {
            writer.WritePropertyName(property.Name);
            JsonSerializer.Serialize(writer, property.Get!(value), property.PropertyType, options);
        }
    }
}
