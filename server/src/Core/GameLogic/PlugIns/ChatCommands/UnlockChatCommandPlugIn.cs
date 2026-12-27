// <copyright file="UnlockChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.Properties;

/// <summary>Handles <c>/unlock &lt;pin&gt;</c> to unlock the account safety session.</summary>
[Guid("4A1B2C3D-5E6F-4789-A012-3B4C5D6E7F02")]
[PlugIn]
[Display(Name = nameof(PlugInResources.UnlockChatCommandPlugIn_Name), Description = nameof(PlugInResources.UnlockChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(LockPinChatCommandArgs))]
public class UnlockChatCommandPlugIn : ChatCommandPlugInBase<LockPinChatCommandArgs>
{
    private const string Command = "/unlock";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, LockPinChatCommandArgs arguments)
    {
        if (AccountSafetyPlugIn.Find(player.GameContext) is not { } plugIn)
        {
            player.ShowMessage(() => player.GetText("Account safety is not available.", "Bảo vệ tài khoản hiện không khả dụng."));
            return;
        }

        plugIn.TryUnlockSession(player, arguments.Pin?.Trim() ?? string.Empty, out var msg);
        player.ShowMessage(() => msg);
        await plugIn.SendStateAsync(player, requested: true).ConfigureAwait(false);
    }
}
