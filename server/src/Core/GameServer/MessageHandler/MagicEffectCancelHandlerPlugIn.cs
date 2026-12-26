// <copyright file="MagicEffectCancelHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Ends an effect which the player gave to the own character.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.MagicEffectCancelHandlerPlugIn_Name), Description = nameof(PlugInResources.MagicEffectCancelHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3F25C9A1-4B8D-4E7F-9A2B-1C3D4E5F6A7B")]
[MinimumClient(1, 0, ClientLanguage.Invariant)]
public class MagicEffectCancelHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private const int NeededLength = 5;

    /// <summary>The infinite arrow with its improvements, and the expansion of wizardry with its ones.</summary>
    private static readonly ushort[] Cancelable = [77, 233, 380, 383, 441];

    /// <inheritdoc />
    public override byte Key => MagicEffectCancelRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => NeededLength;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        var number = ((MagicEffectCancelRequest)packet).SkillId;
        if (Cancelable.Contains(number) && player.SkillList?.GetSkill(number)?.Skill?.MagicEffectDef is { } effect)
        {
            await player.MagicEffectList.RemoveEffectAsync(effect.Number).ConfigureAwait(false);
        }
    }
}
