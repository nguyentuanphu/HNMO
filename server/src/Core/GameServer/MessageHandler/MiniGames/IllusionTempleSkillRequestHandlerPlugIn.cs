// <copyright file="IllusionTempleSkillRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.GameServer.MessageHandler.MuHelper;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Uses a skill of the Illusion Temple.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.IllusionTempleSkillRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.IllusionTempleSkillRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3E9B2F7D-6C1A-4E3D-9A2E-5D8B1C7F0A6E")]
[BelongsToGroup(MuHelperGroupHandler.GroupKey)]
public class IllusionTempleSkillRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => IllusionTempleSkillRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => IllusionTempleSkillRequest.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        IllusionTempleSkillRequest message = packet;
        var (skill, target) = (message.SkillNumber, message.TargetObjectIndex);
        if (player.CurrentMiniGame is IllusionTempleGame game)
        {
            await game.UseSkillAsync(player, (short)skill, target).ConfigureAwait(false);
        }
    }
}
