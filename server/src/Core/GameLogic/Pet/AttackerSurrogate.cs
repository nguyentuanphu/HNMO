// <copyright file="AttackerSurrogate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Pet;

using HNMO.GameLogic.Combat;
using HNMO.Pathfinding;

/// <summary>The dark raven of a player in a fight. It's where its owner is, and has its own strength.</summary>
/// <param name="owner">The player.</param>
/// <param name="attributes">The strength of the raven.</param>
public sealed class AttackerSurrogate(Player owner, ICombatAttributes attributes) : IAttacker, IPlayerSurrogate
{
    /// <inheritdoc />
    public Player Owner => owner;

    /// <inheritdoc />
    ICombatant? ICombatant.Owner => owner;

    /// <inheritdoc />
    public CombatantKind Kind => CombatantKind.Pet;

    /// <inheritdoc />
    public ICombatAttributes Attributes => attributes;

    /// <inheritdoc />
    public ushort Id => owner.Id;

    /// <inheritdoc />
    public GameMap? CurrentMap => owner.CurrentMap;

    /// <inheritdoc />
    public Point Position
    {
        get => owner.Position;
        set => throw new NotSupportedException("The raven goes where its owner goes.");
    }

    /// <inheritdoc />
    public bool HasEffect(short number) => owner.HasEffect(number);
}
