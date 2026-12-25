// <copyright file="BinaryAsHexJsonConverter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Json;

using System.Buffers;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Reads and writes bytes as the database does, for example <c>\x01ff</c>.</summary>
/// <remarks>A single character at the end is left out, as before. A text without the prefix is an error of the JSON (BUG-EF-07).</remarks>
public class BinaryAsHexJsonConverter : JsonConverter<byte[]?>
{
    private const string Prefix = "\\x";
    private const int LargestStackBuffer = 1024;

    /// <inheritdoc />
    public override byte[]? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType is JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType is not JsonTokenType.String)
        {
            throw new JsonException($"Bytes were expected, but there is {reader.TokenType}.");
        }

        var length = reader.HasValueSequence ? checked((int)reader.ValueSequence.Length) : reader.ValueSpan.Length;
        var rented = length > LargestStackBuffer ? ArrayPool<char>.Shared.Rent(length) : null;
        try
        {
            var buffer = rented ?? stackalloc char[LargestStackBuffer];
            var text = buffer[..reader.CopyString(buffer)];
            if (!text.StartsWith(Prefix, StringComparison.Ordinal))
            {
                throw new JsonException("The bytes don't begin with \\x.");
            }

            var digits = text[Prefix.Length..];
            return Convert.FromHexString(digits[..(digits.Length / 2 * 2)]);
        }
        catch (FormatException ex)
        {
            throw new JsonException("The bytes have other characters than hexadecimal digits.", ex);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<char>.Shared.Return(rented);
            }
        }
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, byte[]? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteStringValue(Prefix + Convert.ToHexStringLower(value));
        }
    }
}
