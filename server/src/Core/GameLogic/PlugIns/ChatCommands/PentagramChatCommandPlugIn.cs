// <copyright file="PentagramChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Handles <c>/pentagram</c> to open and inspect Season 9 Pentagram and Errtel status.</summary>
[Guid("7c2e9d14-5b08-4f61-8a32-1e9b4c7d8e07")]
[PlugIn]
[Display(Name = nameof(PlugInResources.PentagramChatCommandPlugIn_Name), Description = nameof(PlugInResources.PentagramChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class PentagramChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/pentagram";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        if (SeasonNineSystemsPlugIn.Find(player.GameContext) is not { } plugIn || !plugIn.IsActiveFor(player) || !(plugIn.Configuration ??= new()).PentagramEnabled)
        {
            player.ShowMessage(() => player.GetText("Pentagram system is not active on this server.", "Hệ thống Pentagram không hoạt động trên máy chủ này."));
            return;
        }

        var settings = plugIn.Configuration!;
        await plugIn.SendPentagramStateAsync(player).ConfigureAwait(false);
        player.ShowMessage(() => player.GetText(
            $"Pentagram active (element advantage +{settings.PentagramElementalAdvantageBonusPct}%, Errtel rank-up rate {settings.ErrtelRankUpRatePct}%).",
            $"Pentagram đang bật (lợi thế hệ +{settings.PentagramElementalAdvantageBonusPct}%, tỉ lệ thăng hạng Errtel {settings.ErrtelRankUpRatePct}%)."));
    }
}
