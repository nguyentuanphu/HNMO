// <copyright file="EscrowJewelKeys.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

/// <summary>
/// Maps the jewels escrow deals in to the Jewel Bank balance they are paid from and into. The escrow window and the
/// contracts name them by currency (<c>JewelBless</c>…); the bank keeps them under its jewel keys (<c>bless</c>…), so
/// before this mapping escrow read and wrote balances the bank never filled. Anything else, the bound balances
/// (<c>bound:…</c>, K3) included, is no escrow jewel.
/// </summary>
public static class EscrowJewelKeys
{
    /// <summary>Gets the Jewel Bank key of an escrow jewel, or <c>null</c> when escrow can't deal in it.</summary>
    /// <param name="key">The escrow currency name (<c>JewelBless</c>) or bank key (<c>bless</c>), from a client or a record.</param>
    /// <returns>The bank key, or <c>null</c>.</returns>
    public static string? ToBankKey(string? key) => key?.Trim().ToLowerInvariant() switch
    {
        "jewelbless" or "bless" => "bless",
        "jewelsoul" or "soul" => "soul",
        "jewelchaos" or "chaos" => "chaos",
        "jewelcreation" or "creation" => "creation",
        "jewellife" or "life" => "life",
        _ => null,
    };

    /// <summary>Gets the Jewel Bank key of a jewel price currency, or <c>null</c> for another currency.</summary>
    /// <param name="currency">The currency.</param>
    /// <returns>The bank key, or <c>null</c>.</returns>
    public static string? ToBankKey(EscrowCurrency currency) => ToBankKey(currency.ToString());
}
