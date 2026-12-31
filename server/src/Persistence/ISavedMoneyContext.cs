// <copyright file="ISavedMoneyContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using HNMO.DataModel.Entities;

/// <summary>
/// A context which knows the Zen of a storage as it is in the database, next to the Zen in the game. A handover between two
/// players writes their Zen with a context of its own, so it needs both: the difference which is really missing in the
/// database, and afterwards the owner's context has to know what was written.
/// </summary>
public interface ISavedMoneyContext
{
    /// <summary>Gets the Zen of a storage as this context last read or wrote it.</summary>
    /// <param name="storage">The storage.</param>
    /// <returns>The saved Zen; <c>null</c>, if the context doesn't track the storage or never saved it.</returns>
    ValueTask<int?> ReadSavedMoneyAsync(ItemStorage storage);

    /// <summary>
    /// Tells the context that the Zen of a storage was written by another context. Nothing happens if this context wrote it
    /// itself in the meantime.
    /// </summary>
    /// <param name="storage">The storage.</param>
    /// <param name="before">The saved Zen before, see <see cref="ReadSavedMoneyAsync"/>.</param>
    /// <param name="after">The saved Zen now.</param>
    /// <returns>A task.</returns>
    ValueTask SetSavedMoneyAsync(ItemStorage storage, int before, int after);
}
