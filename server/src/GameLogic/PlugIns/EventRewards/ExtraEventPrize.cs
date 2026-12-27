// <copyright file="ExtraEventPrize.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.EventRewards;

using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Who receives an event's optional extra prize.
/// </summary>
public enum ExtraEventPrizeRecipients
{
    /// <summary>
    /// Only the winner (or winning team / party) of the event.
    /// </summary>
    Winners = 0,

    /// <summary>
    /// Everybody who finished the event.
    /// </summary>
    AllFinishers = 1,
}

/// <summary>
/// Optional extra prize (Zen and/or items with individual chance) configurable per event.
/// Disabled by default across every event and every season.
/// </summary>
public sealed class ExtraEventPrize
{
    /// <summary>
    /// Gets or sets a value indicating whether this extra prize is active.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Gets or sets who receives this extra prize when the event has a winner.
    /// </summary>
    public ExtraEventPrizeRecipients Recipients { get; set; } = ExtraEventPrizeRecipients.Winners;

    /// <summary>
    /// Gets or sets the optional guaranteed Zen amount (<c>0</c> to <c>2,000,000,000</c>).
    /// </summary>
    [Range(0, 2_000_000_000)]
    public int Zen { get; set; }

    /// <summary>
    /// Gets or sets the configured item entries, each rolled independently by its chance in per cent.
    /// </summary>
    [JsonConverter(typeof(ExtraEventPrizeItemListJsonConverter))]
    public List<ExtraEventPrizeItem> Items { get; set; } = [];
}

/// <summary>
/// Reads <see cref="ExtraEventPrize.Items"/> whether serialized as a plain JSON array or as a
/// <c>{ "$id": ..., "$values": [...] }</c> reference-preserving wrapper, regardless of whether the
/// caller configured a <see cref="ReferenceHandler"/>.
/// </summary>
public sealed class ExtraEventPrizeItemListJsonConverter : JsonConverter<List<ExtraEventPrizeItem>>
{
    private static readonly JsonSerializerOptions ItemOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <inheritdoc />
    public override List<ExtraEventPrizeItem>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return [];
        }

        var items = new List<ExtraEventPrizeItem>();
        if (reader.TokenType == JsonTokenType.StartArray)
        {
            ReadArray(ref reader, items);
            return items;
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException($"Expected array or '$values' object for ExtraEventPrize.Items, got {reader.TokenType}.");
        }

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                continue;
            }

            var name = reader.GetString();
            reader.Read();
            if (string.Equals(name, "$values", StringComparison.Ordinal) && reader.TokenType == JsonTokenType.StartArray)
            {
                ReadArray(ref reader, items);
            }
            else
            {
                reader.Skip();
            }
        }

        return items;
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, List<ExtraEventPrizeItem> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var item in value)
        {
            JsonSerializer.Serialize(writer, item, ItemOptions);
        }

        writer.WriteEndArray();
    }

    private static void ReadArray(ref Utf8JsonReader reader, List<ExtraEventPrizeItem> items)
    {
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (JsonSerializer.Deserialize<ExtraEventPrizeItem>(ref reader, ItemOptions) is { } item)
            {
                items.Add(item);
            }
        }
    }
}

/// <summary>
/// One item entry in an <see cref="ExtraEventPrize"/>.
/// </summary>
public sealed class ExtraEventPrizeItem
{
    /// <summary>
    /// Gets or sets the item group (<c>-1</c> when unset).
    /// </summary>
    public int Group { get; set; } = -1;

    /// <summary>
    /// Gets or sets the item number within <see cref="Group"/>.
    /// </summary>
    public int Number { get; set; }

    /// <summary>
    /// Gets or sets how many pieces to grant (<c>1</c> to <c>20</c>).
    /// </summary>
    [Range(1, 20)]
    public int Count { get; set; } = 1;

    /// <summary>
    /// Gets or sets the item upgrade level (<c>0</c> to <c>15</c>, clamped at delivery to the item definition's maximum).
    /// </summary>
    [Range(0, 15)]
    public byte Level { get; set; }

    /// <summary>
    /// Gets or sets the drop chance in per cent (<c>0</c> to <c>100</c>; <c>&lt;= 0</c> never rolls).
    /// </summary>
    [Range(0, 100)]
    public double ChancePercent { get; set; } = 100;
}
