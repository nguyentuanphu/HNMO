// <copyright file="MoneyHandover.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.Persistence;

/// <summary>
/// The Zen of one player in a handover which is written with a context of its own (a trade, a personal store sale).
/// The difference which is written is the one between the database and the Zen after the handover, so it doesn't matter
/// whether the player was saved while the Zen was already taken or given in the game. The Zen is read from the storage and
/// not from the player: a player who leaves meanwhile has no character anymore, and then the player's Zen reads as zero.
/// </summary>
/// <param name="owner">The context of the player.</param>
/// <param name="storage">The stored inventory of the player.</param>
/// <param name="change">What the player gets (or gives, when negative) in the handover.</param>
/// <param name="pending">What the storage gets in the game only after the handover is written.</param>
internal sealed class MoneyHandover(IContext owner, ItemStorage storage, int change, int pending)
{
    private (int Before, int After)? _written;

    /// <summary>Gets the change of the database.</summary>
    /// <param name="isExact">Whether the database must hold what the player's context knows; otherwise, only the difference counts.</param>
    /// <returns>The change.</returns>
    public async ValueTask<TradeMoneyDelta> ReadChangeAsync(bool isExact)
    {
        this._written = null;
        if (owner is not ISavedMoneyContext context || await context.ReadSavedMoneyAsync(storage).ConfigureAwait(false) is not { } saved)
        {
            return new(storage.GetId(), change);
        }

        var after = storage.Money + pending;
        if (!isExact)
        {
            return new(storage.GetId(), after - saved);
        }

        this._written = (saved, after);
        return new(storage.GetId(), after - saved, saved);
    }

    /// <summary>Tells the player's context what was written, so that its next save compares with it.</summary>
    /// <returns>A task.</returns>
    public async ValueTask ConfirmAsync()
    {
        if (this._written is { } written && owner is ISavedMoneyContext context)
        {
            await context.SetSavedMoneyAsync(storage, written.Before, written.After).ConfigureAwait(false);
        }
    }
}
