// <copyright file="ItemExchangeField.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations.ItemExchange;

using System.Text.Json.Serialization;

/// <summary>Represents an exported item entry in <see cref="ItemExchangeExport"/> (§3.6).</summary>
public sealed class ItemExchangeField
{
    /// <summary>Gets or sets the item group.</summary>
    [JsonPropertyName("group")]
    public byte Group { get; set; }

    /// <summary>Gets or sets the item number.</summary>
    [JsonPropertyName("number")]
    public short Number { get; set; }

    /// <summary>Gets or sets the item name.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the item width, omitted when 0.</summary>
    [JsonPropertyName("width")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public byte Width { get; set; }

    /// <summary>Gets or sets the item height, omitted when 0.</summary>
    [JsonPropertyName("height")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public byte Height { get; set; }
}
