// <copyright file="JewelBankBalance.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

/// <summary>
/// The balance of a kind of jewel of an account.
/// </summary>
[AggregateRoot]
public class JewelBankBalance
{
    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the id of the account.</summary>
    public Guid AccountId { get; set; }

    /// <summary>Gets or sets the key of the jewel.</summary>
    public string JewelKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the number of jewels.</summary>
    public int Count { get; set; }
}
