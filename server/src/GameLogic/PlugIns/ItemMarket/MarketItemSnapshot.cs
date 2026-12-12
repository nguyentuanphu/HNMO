// <copyright file="MarketItemSnapshot.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

using System.IO;
using System.Text.Json;

/// <summary>
/// Full serializable snapshot of an escrowed item.
/// </summary>
public sealed class MarketItemSnapshot
{
    /// <summary>Gets or sets the item group.</summary>
    public byte Group { get; set; }

    /// <summary>Gets or sets the item number.</summary>
    public short Number { get; set; }

    /// <summary>Gets or sets upgrade level (+0..+15).</summary>
    public byte Level { get; set; }

    /// <summary>Gets or sets durability/stack count.</summary>
    public byte Durability { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has skill.</summary>
    public bool Skill { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has luck.</summary>
    public bool Luck { get; set; }

    /// <summary>Gets or sets the additional option level (0..7).</summary>
    public byte OptionLevel { get; set; }

    /// <summary>Gets or sets the excellent bitmask (bits 0..5).</summary>
    public byte ExcellentOptions { get; set; }

    /// <summary>Gets or sets the English item display name.</summary>
    public string NameEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese item display name.</summary>
    public string NameVi { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the item storage which holds the real item while the market has it (<see cref="HeldItems"/>);
    /// empty for listings made before, whose item is made again from this record.
    /// </summary>
    public Guid StorageId { get; set; }

    /// <summary>
    /// Gets or sets the account which put the item in (K3): a held item that became bound meanwhile goes back only to
    /// this account (see <see cref="HeldItems.GiveAsync(Player, Guid, Guid)"/>). Empty for entries made before.
    /// </summary>
    public Guid HeldByAccountId { get; set; }

    /// <summary>
    /// Gets or sets the login of the account which put the item in (K3): a held item that became bound meanwhile is
    /// returned to it. Empty for entries made before.
    /// </summary>
    public string HeldByLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the serial of the real item (K4 trace); empty for listings made before.</summary>
    public Guid? Serial { get; set; }

    /// <summary>Gets or sets a value indicating whether the item was valuable when listed (K4: its market moves are traced).</summary>
    public bool Valuable { get; set; }
}
