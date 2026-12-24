// <copyright file="CrywolfChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Lets the event of Crywolf go on.</summary>
/// <remarks>It begins when it doesn't run. During the fight Balgass comes first; else the current state ends.</remarks>
[Guid("2A7D4F95-8C31-4E6B-9A05-6F2E1B8D3C47")]
[PlugIn]
[Display(Name = nameof(PlugInResources.CrywolfChatCommandPlugIn_Name), Description = nameof(PlugInResources.CrywolfChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class CrywolfChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/crywolf";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        var context = player.GameContext;
        if (context.Realm == RealmKind.Classic
            || context.PlugInManager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<CrywolfPlugIn>().FirstOrDefault() is not { } plugIn
            || CrywolfPlugIn.GetContext(context) is not { } crywolf)
        {
            Show(player, () => PlayerMessage.MiniGameForceStartUnavailableFormat, "Crywolf");
        }
        else if (!crywolf.IsEventServer)
        {
            Show(player, () => PlayerMessage.CrywolfRunsOnOtherServer, crywolf.EventServerId);
        }
        else
        {
            var state = crywolf.State;
            plugIn.ForceStart();
            Show(player, () => PlayerMessage.CrywolfProceeds, state);
        }

        return default;
    }
}
