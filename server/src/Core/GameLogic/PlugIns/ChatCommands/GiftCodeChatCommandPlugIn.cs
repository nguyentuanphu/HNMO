// <copyright file="GiftCodeChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Handles <c>/code</c> for redeeming promotional gift codes.</summary>
[Guid("A3D84E26-71B9-4F0C-9E52-C68B1D07F3A4")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GiftCodeChatCommandPlugIn_Name), Description = nameof(PlugInResources.GiftCodeChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(GiftCodeChatCommandArgs))]
public class GiftCodeChatCommandPlugIn : ChatCommandPlugInBase<GiftCodeChatCommandArgs>
{
    private const string Command = "/code";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, GiftCodeChatCommandArgs arguments)
    {
        if (GiftCodesPlugIn.Find(player.GameContext) is not { } plugIn)
        {
            player.ShowMessage(() => player.GetText("Gift code feature is disabled.", "Tính năng gift code đang tắt."));
            return;
        }

        if (string.IsNullOrWhiteSpace(arguments.Code))
        {
            await plugIn.SendStateAsync(player, requested: true).ConfigureAwait(false);
            player.ShowMessage(() => player.GetText("Usage: /code CODE", "Cách dùng: /code MÃ"));
            return;
        }

        var (_, message) = await plugIn.TryRedeemAsync(player, arguments.Code, "ingame").ConfigureAwait(false);
        player.ShowMessage(() => message);
    }
}
