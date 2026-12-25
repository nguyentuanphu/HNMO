// <copyright file="CashShopItemCodeExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CashShop;

/// <summary>
/// Extensions to read the item code of the cash shop script, which the client sends.
/// </summary>
internal static class CashShopItemCodeExtensions
{
    /// <summary>
    /// Gets the code of the item which the client showed for a package or a price option.
    /// </summary>
    /// <param name="itemIndex">The item index of the message.</param>
    /// <returns>The code; <c>null</c>, if the script of the client names no item (0 or 65535).</returns>
    public static int? ToShownItemCode(this ushort itemIndex)
    {
        return itemIndex is 0 or ushort.MaxValue ? null : itemIndex;
    }
}
