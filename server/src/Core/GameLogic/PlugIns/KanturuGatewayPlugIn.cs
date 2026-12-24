// <copyright file="KanturuGatewayPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.Properties;

/// <summary>Lets the gateway to the Kanturu event answer.</summary>
[Guid("B7E4D2A3-1F85-4DAB-9074-19B4708389D5")]
[PlugIn]
[Display(Name = nameof(PlugInResources.KanturuGatewayPlugIn_Name), Description = nameof(PlugInResources.KanturuGatewayPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class KanturuGatewayPlugIn : NpcTalkPlugInBase
{
    private static readonly ConditionalWeakTable<NonPlayerCharacter, object> Gateways = [];

    /// <inheritdoc />
    protected override short? DefaultNpcNumber => 367;

    /// <summary>Finds out whether an NPC has answered as the gateway.</summary>
    /// <param name="npc">The NPC.</param>
    /// <returns><c>true</c> if it's a gateway to which somebody has talked.</returns>
    internal static bool IsGateway(NonPlayerCharacter npc) => Gateways.TryGetValue(npc, out _);

    /// <inheritdoc />
    protected override async ValueTask AnswerAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        eventArgs.HasBeenHandled = true;
        if (KanturuGatewayAction.IsInTalkRange(player, npc))
        {
            Gateways.AddOrUpdate(npc, npc);
            eventArgs.LeavesDialogOpen = true;
            await KanturuGatewayAction.AnswerAsync(player).ConfigureAwait(false);
        }
    }
}
