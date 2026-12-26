// <copyright file="AnimationHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Shows an animation of a player to the others. A resting character gets its health back faster.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.AnimationHandlerPlugIn_Name), Description = nameof(PlugInResources.AnimationHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5CF7FA95-5CA2-4E14-BB08-4B64250A8EE8")]
public class AnimationHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => AnimationRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => AnimationRequest.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        if (player is not { SelectedCharacter: { } character, Attributes: { } attributes })
        {
            return;
        }

        AnimationRequest message = packet;
        var animation = message.AnimationNumber;
        player.Rotation = message.Rotation.ParseAsDirection();
        character.Pose = animation switch
        {
            0x80 or 0x6C => CharacterPose.Sitting,
            0x81 or 0x6D => CharacterPose.Leaning,
            0x82 or 0x6E => CharacterPose.Hanging,
            _ => CharacterPose.Standing,
        };
        attributes[Stats.IsResting] = character.Pose > CharacterPose.Standing ? 1 : 0;
        await player.ForEachWorldObserverAsync<IShowAnimationPlugIn>(x => x.ShowAnimationAsync(player, animation, null, player.Rotation), false).ConfigureAwait(false);
    }
}
