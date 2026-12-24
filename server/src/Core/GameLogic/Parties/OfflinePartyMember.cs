// <copyright file="OfflinePartyMember.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Gens;
using HNMO.Pathfinding;

/// <summary>Keeps the place of a player who has disconnected.</summary>
public sealed class OfflinePartyMember : IPartyMember
{
    /// <summary>Initializes a new instance of the <see cref="OfflinePartyMember"/> class.</summary>
    /// <param name="player">The player whose place it is.</param>
    /// <param name="characterId">The stored id of the character.</param>
    public OfflinePartyMember(IPartyMember player, Guid characterId)
    {
        this.Id = player.Id;
        this.Name = player.Name;
        this.Position = player.Position;
        this.MaximumHealth = player.MaximumHealth;
        this.MaximumMana = player.MaximumMana;
        this.CharacterId = characterId;
        this.Gens = GensRegister.GetGens(player);
    }

    /// <summary>Gets the stored id of the character.</summary>
    public Guid CharacterId { get; }

    /// <summary>Gets the gens to which the character belonged when the connection was lost.</summary>
    public GensType Gens { get; }

    /// <summary>Gets the last number on the map.</summary>
    public ushort Id { get; }

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public bool IsConnected => false;

    /// <inheritdoc />
    public GameMap? CurrentMap => null;

    /// <summary>Gets the last place.</summary>
    public Point Position { get; }

    /// <inheritdoc />
    public uint CurrentHealth => 0;

    /// <inheritdoc />
    public uint MaximumHealth { get; }

    /// <inheritdoc />
    public uint CurrentMana => 0;

    /// <inheritdoc />
    public uint MaximumMana { get; }
}
