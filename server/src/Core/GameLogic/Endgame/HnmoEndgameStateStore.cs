// <copyright file="HnmoEndgameStateStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Endgame;

using HNMO.GameLogic.PlugIns;

/// <summary>Adapts <see cref="IHnmoStateStore"/> to typed endgame state documents without altering EF schema migrations.</summary>
/// <param name="stateStore">The backing state store.</param>
/// <param name="fileName">The state file path (or <c>null</c>/empty for in-memory only).</param>
public sealed class HnmoEndgameStateStore(IHnmoStateStore stateStore, string? fileName) : IEndgameStateStore
{
    private readonly IHnmoStateStore _stateStore = stateStore ?? throw new ArgumentNullException(nameof(stateStore));

    /// <inheritdoc />
    public string GetSectionKey(EndgameSystem system) => EndgameFeatureGate.GetSectionKey(system);

    /// <inheritdoc />
    public TDocument Load<TDocument>(EndgameSystem system)
        where TDocument : class, new()
        => this._stateStore.Read<TDocument>(fileName, this.GetSectionKey(system)) ?? new TDocument();

    /// <inheritdoc />
    public TDocument Update<TDocument>(EndgameSystem system, Func<TDocument, TDocument> update)
        where TDocument : class, new()
    {
        ArgumentNullException.ThrowIfNull(update);
        return this._stateStore.Update<TDocument>(fileName, this.GetSectionKey(system), existing => update(existing ?? new TDocument()));
    }
}
