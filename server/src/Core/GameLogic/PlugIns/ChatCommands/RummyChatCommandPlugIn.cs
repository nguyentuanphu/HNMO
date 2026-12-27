// <copyright file="RummyChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.Properties;

/// <summary>Handles <c>/rummy</c> to open or query Season 9 Mu Rummy.</summary>
[Guid("7A1D9F44-3C52-4F81-8E62-9A3B4C5D6E33")]
[PlugIn]
[Display(Name = nameof(PlugInResources.RummyChatCommandPlugIn_Name), Description = nameof(PlugInResources.RummyChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class RummyChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/rummy";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        if (S6EventsPlugIn.Find(player.GameContext) is not { Configuration.MuRummyEnabled: true } plugIn)
        {
            player.ShowMessage(() => player.GetText("Mu Rummy is disabled.", "Mu Rummy đang tắt."));
            return;
        }

        await plugIn.HandleMuRummyAsync(player, "{\"action\":\"status\"}").ConfigureAwait(false);
    }
}
