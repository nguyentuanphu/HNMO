// <copyright file="SirLesnarTalkPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.NPC;

/// <summary>Handles Sir Lesnar (#584) NPC talk for Arca Battle status, registration, and entry.</summary>
[Guid("2d8b6f17-e4c3-4a95-9f20-6b71d5e8a3c4")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SirLesnarTalkPlugIn_Name), Description = nameof(PlugInResources.SirLesnarTalkPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class SirLesnarTalkPlugIn : IPlayerTalkToNpcPlugIn
{
    private const short SirLesnarNpcNumber = 584;

    /// <summary>Gets or sets the active <see cref="ArcaBattleSession"/> for NPC registration when enabled.</summary>
    public ArcaBattleSession? ActiveSession { get; set; }

    /// <inheritdoc />
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (eventArgs.HasBeenHandled || npc.Definition.Number != SirLesnarNpcNumber)
        {
            return;
        }

        eventArgs.HasBeenHandled = true;
        if (this.ActiveSession is { Phase: ArcaBattlePhase.Registration } session
            && player.GuildStatus?.GuildId is { } guildId
            && guildId != 0)
        {
            var registered = session.TryRegisterPlayer(player, guildId.ToString());
            var status = registered
                ? "Registered for Arca Battle."
                : "Already registered or Arca Battle is full.";
            player.Show<IShowMessageOfObjectPlugIn>(x => x.ShowMessageOfObjectAsync(status, npc));
            return;
        }

        var msg = await player.GameContext.EventRules.HandleEventCommandAsync(player, "arcabattle").ConfigureAwait(false);
        player.Show<IShowMessageOfObjectPlugIn>(x => x.ShowMessageOfObjectAsync(msg, npc));
    }
}
