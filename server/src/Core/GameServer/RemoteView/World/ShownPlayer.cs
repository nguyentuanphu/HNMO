// <copyright file="ShownPlayer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameServer.RemoteView.Character;
using HNMO.Network.Packets;
using HNMO.Pathfinding;

/// <summary>What others see of a player at one moment.</summary>
/// <param name="player">The player with a character in the world.</param>
/// <param name="id">The number for the client.</param>
/// <param name="serializer">Writes the appearance.</param>
internal sealed class ShownPlayer(Player player, ushort id, IAppearanceSerializer serializer)
{
    /// <summary>Gets the number for the client.</summary>
    public ushort Id { get; } = id;

    /// <summary>Gets the name.</summary>
    public string Name { get; } = player.Name;

    /// <summary>Gets the position.</summary>
    public Point Position { get; } = player.Position;

    /// <summary>Gets the target of the walk, or the position.</summary>
    public Point Target { get; } = player.GetTarget();

    /// <summary>Gets the rotation.</summary>
    public byte Rotation { get; } = player.Rotation.ToPacketByte();

    /// <summary>Gets the state.</summary>
    public CharacterHeroState State { get; } = (CharacterHeroState)(player.SelectedCharacter?.State ?? default);

    /// <summary>Gets the monster whose shape the player has; 0 without a transformation.</summary>
    public ushort Skin { get; } = (ushort)(player.Attributes?[Stats.TransformationSkin] ?? 0);

    /// <summary>Gets the attack speed.</summary>
    public ushort AttackSpeed { get; } = player.Attributes?.GetShort(Stats.AttackSpeed) ?? 0;

    /// <summary>Gets the magic speed.</summary>
    public ushort MagicSpeed { get; } = player.Attributes?.GetShort(Stats.MagicSpeed) ?? 0;

    /// <summary>Gets the appearance.</summary>
    public byte[] Appearance { get; } = GetAppearance(player, serializer);

    /// <summary>Gets the numbers of the visible effects.</summary>
    public byte[] Effects { get; } = player.MagicEffectList.GetVisibleNumbers();

    private static byte[] GetAppearance(Player player, IAppearanceSerializer serializer)
    {
        var result = new byte[serializer.NeededSpace];
        if (player.SelectedCharacter is { } character)
        {
            serializer.WriteAppearanceData(result, new CharacterAppearanceDataAdapter(character), false);
        }

        return result;
    }
}
