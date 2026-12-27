// <copyright file="MuunChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Handles <c>/muun</c> to open and inspect Season 9 Muun status.</summary>
[Guid("7c2e9d14-5b08-4f61-8a32-1e9b4c7d8e06")]
[PlugIn]
[Display(Name = nameof(PlugInResources.MuunChatCommandPlugIn_Name), Description = nameof(PlugInResources.MuunChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class MuunChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/muun";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        if (SeasonNineSystemsPlugIn.Find(player.GameContext) is not { } plugIn || !plugIn.IsActiveFor(player) || !(plugIn.Configuration ??= new()).MuunEnabled)
        {
            player.ShowMessage(() => player.GetText("Muun system is not active on this server.", "Hệ thống Muun không hoạt động trên máy chủ này."));
            return;
        }

        var settings = plugIn.Configuration!;
        await plugIn.SendMuunStateAsync(player, requested: true).ConfigureAwait(false);
        player.ShowMessage(() => player.GetText(
            $"Muun system active (energy cost/lv: {settings.MuunLevelUpEnergyCost}, drop rate: {settings.MuunDropRatePermille} permille).",
            $"Hệ thống Muun đang bật (năng lượng/cấp: {settings.MuunLevelUpEnergyCost}, tỉ lệ rơi: {settings.MuunDropRatePermille}/1000)."));
    }
}
