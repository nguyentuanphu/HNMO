// <copyright file="IEndgameStateStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Endgame;

/// <summary>Typed persistence contract for optional endgame system state backed by <see cref="PlugIns.IHnmoStateStore"/>.</summary>
public interface IEndgameStateStore
{
    /// <summary>Gets the canonical section key for <paramref name="system"/>.</summary>
    /// <param name="system">The endgame system.</param>
    /// <returns>The section key.</returns>
    string GetSectionKey(EndgameSystem system);

    /// <summary>Loads the state document for <paramref name="system"/>, returning a new empty document when absent.</summary>
    /// <typeparam name="TDocument">The state document type.</typeparam>
    /// <param name="system">The endgame system.</param>
    /// <returns>The loaded or newly created document.</returns>
    TDocument Load<TDocument>(EndgameSystem system)
        where TDocument : class, new();

    /// <summary>Atomically updates and persists the state document for <paramref name="system"/>.</summary>
    /// <typeparam name="TDocument">The state document type.</typeparam>
    /// <param name="system">The endgame system.</param>
    /// <param name="update">Transforms the current document into the next document.</param>
    /// <returns>The persisted document.</returns>
    TDocument Update<TDocument>(EndgameSystem system, Func<TDocument, TDocument> update)
        where TDocument : class, new();
}
