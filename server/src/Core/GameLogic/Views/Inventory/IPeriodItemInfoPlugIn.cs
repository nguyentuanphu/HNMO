// <copyright file="IPeriodItemInfoPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Inventory;

/// <summary>
/// Shows the expiration timestamp of a time-limited item in the inventory.
/// </summary>
public interface IPeriodItemInfoPlugIn : IViewPlugIn
{
    /// <summary>Sends the expiration time for a period-limited item slot.</summary>
    /// <param name="itemSlot">The inventory slot of the item.</param>
    /// <param name="expirationUnixSeconds">The expiration time as a Unix timestamp in seconds.</param>
    /// <returns>The task.</returns>
    ValueTask SendPeriodItemInfoAsync(ushort itemSlot, uint expirationUnixSeconds);
}
