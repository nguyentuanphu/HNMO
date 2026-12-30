// <copyright file="ArenaShopItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Arena;

using System.Text.Json.Serialization;

/// <summary>An item sold in the Arena Honor Points shop.</summary>
public sealed class ArenaShopItem
{
    private int _pricePoints;
    private int? _legacyPrice;

    public string Key { get; set; } = string.Empty;
    public byte Group { get; set; }
    public short Number { get; set; }
    public byte Level { get; set; }

    public int PricePoints
    {
        get => this._pricePoints > 0 ? this._pricePoints : Math.Max(0, this._legacyPrice ?? 0);
        set
        {
            this._pricePoints = value;
            if (value > 0)
            {
                this._legacyPrice = null;
            }
        }
    }

    /// <summary>Gets or sets the legacy price field used in older saved configs when <see cref="PricePoints"/> is 0; also emitted on serialize for 1.0.9 rollback compatibility.</summary>
    public int? Price
    {
        get => this.PricePoints;
        set => this._legacyPrice = value;
    }

    /// <summary>Gets the effective price in Arena Honor Points (<see cref="PricePoints"/>).</summary>
    [JsonIgnore]
    public int EffectivePrice => this.PricePoints;

    public string Category { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string NameVi { get; set; } = string.Empty;
}
