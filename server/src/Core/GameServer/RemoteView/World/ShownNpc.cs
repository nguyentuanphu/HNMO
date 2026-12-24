// <copyright file="ShownNpc.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views;
using HNMO.Pathfinding;

/// <summary>What a player sees of a monster or another character of the game at one moment.</summary>
/// <param name="npc">The character.</param>
/// <param name="id">The number for the client.</param>
/// <param name="observer">The player who sees it.</param>
internal sealed class ShownNpc(NonPlayerCharacter npc, ushort id, Player observer)
{
    private const ushort FriendMark = 0x8000;
    private const int BuildTimeShift = 12;

    /// <summary>Gets the number for the client.</summary>
    public ushort Id { get; } = id;

    /// <summary>Gets the number of the kind. A life stone has marks for how far it's built and whether it's on the side of the player.</summary>
    public short TypeNumber { get; } = npc is CastleSiegeLifeStone stone
        ? unchecked((short)((ushort)npc.Definition.Number | ((stone.BuildTime & 7) << BuildTimeShift) | (stone.IsOnSideOf(observer) ? FriendMark : 0)))
        : npc.Definition.Number;

    /// <summary>Gets the position.</summary>
    public Point Position { get; } = npc.Position;

    /// <summary>Gets the target of the walk, or the position.</summary>
    public Point Target { get; } = npc.GetTarget();

    /// <summary>Gets the rotation.</summary>
    public byte Rotation { get; } = npc.Rotation.ToPacketByte();

    /// <summary>Gets a value indicating whether somebody summoned it.</summary>
    public bool IsSummoned { get; } = npc is Monster { SummonedBy: not null };

    /// <summary>Gets the name of the player who summoned it.</summary>
    public string Owner { get; } = ((npc as Monster)?.SummonedBy as Player)?.Name ?? string.Empty;

    /// <summary>Gets the numbers of the visible effects.</summary>
    public byte[] Effects { get; } = (npc as IAttackable)?.MagicEffectList.GetVisibleNumbers() ?? [];
}
