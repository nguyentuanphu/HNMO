// <copyright file="IntervalAsTimeSpanJsonConverter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Json;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Reads the time spans of the database, for example <c>2 mons 3 days 00:00:10</c>.</summary>
/// <remarks>
/// A year has 365 days and a month 30. The settings of the plugins have the usual form of .NET, for example <c>1.02:03:04</c>.
/// Unconfirmed: this converter writes the usual form of .NET, too.
/// </remarks>
public class IntervalAsTimeSpanJsonConverter : JsonConverter<TimeSpan>
{
    /// <inheritdoc />
    public override TimeSpan Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.TokenType is JsonTokenType.String ? reader.GetString()! : throw new JsonException($"A time span was expected, but there is {reader.TokenType}.");
        try
        {
            return TimeSpan.TryParseExact(text, "c", CultureInfo.InvariantCulture, out var result) ? result : Parse(text);
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentOutOfRangeException)
        {
            throw new JsonException($"'{text}' isn't a time span.", ex);
        }
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, TimeSpan value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ToString("c", CultureInfo.InvariantCulture));
    }

    private static TimeSpan Parse(string text)
    {
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            throw new FormatException("There is nothing.");
        }

        var result = TimeSpan.Zero;
        for (var i = 0; i < parts.Length; i++)
        {
            result += parts[i].Contains(':', StringComparison.Ordinal)
                ? ParseTime(parts[i])
                : TimeSpan.FromDays(checked(int.Parse(parts[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture) * GetDays(++i < parts.Length ? parts[i] : string.Empty)));
        }

        return result;
    }

    private static int GetDays(string unit) => unit switch
    {
        "year" or "years" => 365,
        "mon" or "mons" => 30,
        "day" or "days" => 1,
        _ => throw new FormatException($"The unit '{unit}' isn't known."),
    };

    /// <summary>Reads hours, minutes and seconds. The database can give more than 24 hours.</summary>
    private static TimeSpan ParseTime(string text)
    {
        var values = text.TrimStart('-', '+').Split(':');
        if (values.Length != 3)
        {
            throw new FormatException("A time has three parts.");
        }

        var seconds = decimal.Parse(values[2], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        var time = new TimeSpan(int.Parse(values[0], NumberStyles.None, CultureInfo.InvariantCulture), int.Parse(values[1], NumberStyles.None, CultureInfo.InvariantCulture), 0)
                   + TimeSpan.FromTicks((long)(seconds * TimeSpan.TicksPerSecond));
        return text[0] == '-' ? -time : time;
    }
}
