// <copyright file="ReferenceResolvingConverterBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Json;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Reads a stored class. Each object starts with <c>$id</c> or <c>$ref</c>, which mean the same.</summary>
/// <typeparam name="T">The class.</typeparam>
/// <remarks>
/// If the object is known already, the other properties are written into it. If not, it is made, so that an object can be mentioned
/// before its own description comes.
/// </remarks>
public abstract class ReferenceResolvingConverterBase<T> : JsonConverter<T>
    where T : class, IIdentifiable, new()
{
    private readonly Dictionary<string, int> _indexes = new(StringComparer.InvariantCultureIgnoreCase);

    /// <summary>Initializes a new instance of the <see cref="ReferenceResolvingConverterBase{T}"/> class.</summary>
    /// <param name="properties">The properties. Their place is the index in the methods which read them.</param>
    /// <param name="ignoredTypes">The types of the properties which are left out.</param>
    protected ReferenceResolvingConverterBase(ReferenceResolvingProperty[] properties, Type[] ignoredTypes)
    {
        this.Properties = properties;
        for (var i = 0; i < properties.Length; i++)
        {
            if (!ignoredTypes.Contains(properties[i].ValueType))
            {
                this._indexes[properties[i].JsonName] = i;
            }
        }
    }

    /// <summary>Gets the properties, including the ones which are left out.</summary>
    public IReadOnlyList<ReferenceResolvingProperty> Properties { get; }

    /// <inheritdoc />
    /// <remarks>Unconfirmed: an object without any property is an error, too. And one whose identifier is <c>null</c> is no object.</remarks>
    public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException($"An object of {typeof(T).Name} was expected, but there is {reader.TokenType}.");
        }

        reader.Read();
        if (reader.TokenType != JsonTokenType.PropertyName || !(reader.ValueTextEquals("$id"u8) || reader.ValueTextEquals("$ref"u8)))
        {
            throw new InvalidOperationException($"The first property of {typeof(T).Name} must be $id or $ref.");
        }

        reader.Read();
        if (reader.TokenType == JsonTokenType.Null)
        {
            // The database writes the reference to an owner also when there is none.
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                Skip(ref reader);
            }

            return null;
        }

        var target = GetTarget(ref reader, options);
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var isKnown = this._indexes.TryGetValue(reader.GetString()!, out var index);
            reader.Read();
            if (!isKnown)
            {
                Skip(ref reader);
            }
            else if (this.Properties[index].IsCollection)
            {
                this.ReadCollection(index, ref reader, target, options);
            }
            else
            {
                this.ReadPropertyValue(index, ref reader, target, options);
            }
        }

        return target;
    }

    /// <inheritdoc />
    /// <remarks>Unconfirmed: this converter doesn't write.</remarks>
    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => throw new NotSupportedException();

    /// <summary>Reads a value.</summary>
    /// <typeparam name="TValue">The type of the value.</typeparam>
    /// <param name="reader">The reader, which stands at the value.</param>
    /// <param name="options">The options.</param>
    /// <returns>The value.</returns>
    protected TValue? ReadValue<TValue>(ref Utf8JsonReader reader, JsonSerializerOptions options)
        => reader.TokenType == JsonTokenType.Null
            ? default
            : ((JsonConverter<TValue>)options.GetConverter(typeof(TValue))).Read(ref reader, typeof(TValue), options);

    /// <summary>Reads the value of a property into an object.</summary>
    /// <param name="index">The index of the property.</param>
    /// <param name="reader">The reader, which stands at the value.</param>
    /// <param name="target">The object.</param>
    /// <param name="options">The options.</param>
    protected abstract void ReadPropertyValue(int index, ref Utf8JsonReader reader, T target, JsonSerializerOptions options);

    /// <summary>Reads one object of a collection and adds it.</summary>
    /// <param name="index">The index of the property.</param>
    /// <param name="reader">The reader, which stands at the object.</param>
    /// <param name="target">The object which has the collection.</param>
    /// <param name="options">The options.</param>
    protected abstract void ReadCollectionItem(int index, ref Utf8JsonReader reader, T target, JsonSerializerOptions options);

    private static T GetTarget(ref Utf8JsonReader reader, JsonSerializerOptions options)
    {
        var reference = reader.TokenType == JsonTokenType.String ? reader.GetString()! : throw new JsonException("The identifier must be a text.");
        var resolver = options.ReferenceHandler?.CreateResolver();
        if (resolver?.ResolveReference(reference) is T known)
        {
            return known;
        }

        var target = new T { Id = Guid.TryParse(reference, out var id) ? id : throw new JsonException($"The identifier '{reference}' of {typeof(T).Name} isn't valid.") };
        resolver?.AddReference(reference, target);
        return target;
    }

    private static void Skip(ref Utf8JsonReader reader)
    {
        if (!reader.TrySkip())
        {
            throw new JsonException("The JSON ends too early.");
        }
    }

    private void ReadCollection(int index, ref Utf8JsonReader reader, T target, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.StartArray)
        {
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                this.ReadCollectionItem(index, ref reader, target, options);
            }
        }
        else if (reader.TokenType == JsonTokenType.StartObject)
        {
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var areValues = reader.ValueTextEquals("$values"u8);
                reader.Read();
                if (areValues)
                {
                    this.ReadCollection(index, ref reader, target, options);
                }
                else
                {
                    Skip(ref reader);
                }
            }
        }
        else if (reader.TokenType != JsonTokenType.Null)
        {
            throw new JsonException($"A collection was expected for {this.Properties[index].JsonName}, but there is {reader.TokenType}.");
        }
    }
}
