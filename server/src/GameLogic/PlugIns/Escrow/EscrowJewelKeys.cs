// <copyright file="EscrowJewelKeys.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

using HNMO.GameLogic.PlugIns.JewelBank;

/// <summary>
/// Maps the jewels escrow deals in to the Jewel Bank balance they are paid from and into. The escrow window and the
/// contracts name them by currency (<c>JewelBless</c>…); the bank keeps them under the keys of its configuration
/// (<c>bless</c>… by default), found by the jewel's item group and number, so a host who renames a bank key keeps
/// escrow working. Before this mapping escrow read and wrote balances the bank never filled. Anything else, the bound
/// balances (<c>bound:…</c>, K3) included, is no escrow jewel.
/// </summary>
public static class EscrowJewelKeys
{
    /// <summary>Gets the Jewel Bank key of an escrow jewel, or <c>null</c> when escrow can't deal in it.</summary>
    /// <param name="key">The escrow currency name (<c>JewelBless</c>) or default bank key (<c>bless</c>), from a client or a record.</param>
    /// <param name="bank">The Jewel Bank configuration; <c>null</c> for the default jewels.</param>
    /// <returns>The bank key, or <c>null</c>.</returns>
    public static string? ToBankKey(string? key, JewelBankConfiguration? bank = null) => ToCurrency(key) is { } currency ? ToBankKey(currency, bank) : null;

    /// <summary>Gets the Jewel Bank key of a jewel price currency, or <c>null</c> for another currency.</summary>
    /// <param name="currency">The currency.</param>
    /// <param name="bank">The Jewel Bank configuration; <c>null</c> for the default jewels.</param>
    /// <returns>The bank key, or <c>null</c>.</returns>
    public static string? ToBankKey(EscrowCurrency currency, JewelBankConfiguration? bank = null)
    {
        if (ItemOf(currency) is not { } item)
        {
            return null;
        }

        var jewels = bank?.Jewels is { Count: > 0 } configured ? configured : JewelBankConfiguration.DefaultJewels();
        return jewels.FirstOrDefault(j => j.Group == item.Group && j.Number == item.Number && !string.IsNullOrWhiteSpace(j.Key))?.Key;
    }

    private static EscrowCurrency? ToCurrency(string? key) => key?.Trim().ToLowerInvariant() switch
    {
        "jewelbless" or "bless" => EscrowCurrency.JewelBless,
        "jewelsoul" or "soul" => EscrowCurrency.JewelSoul,
        "jewelchaos" or "chaos" => EscrowCurrency.JewelChaos,
        "jewelcreation" or "creation" => EscrowCurrency.JewelCreation,
        "jewellife" or "life" => EscrowCurrency.JewelLife,
        _ => null,
    };

    private static (byte Group, short Number)? ItemOf(EscrowCurrency currency) => currency switch
    {
        EscrowCurrency.JewelBless => (14, 13),
        EscrowCurrency.JewelSoul => (14, 14),
        EscrowCurrency.JewelChaos => (12, 15),
        EscrowCurrency.JewelCreation => (14, 22),
        EscrowCurrency.JewelLife => (14, 16),
        _ => null,
    };
}
