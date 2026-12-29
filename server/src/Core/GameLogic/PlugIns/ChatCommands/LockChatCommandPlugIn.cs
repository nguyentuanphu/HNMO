// <copyright file="LockChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Handles <c>/lock</c> to set or inspect the 4-digit account safety PIN.</summary>
[Guid("4A1B2C3D-5E6F-4789-A012-3B4C5D6E7F01")]
[PlugIn]
[Display(Name = nameof(PlugInResources.LockChatCommandPlugIn_Name), Description = nameof(PlugInResources.LockChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(LockPinChatCommandArgs))]
public class LockChatCommandPlugIn : ChatCommandPlugInBase<LockPinChatCommandArgs>
{
    private const string Command = "/lock";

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

        if (string.IsNullOrWhiteSpace(arguments.Pin))
        {
            if (!string.IsNullOrEmpty(player.Account?.VaultPassword))
            {
                plugIn.LockSession(player);
                player.ShowMessage(() => player.GetText("Account locked.", "Đã khóa tài khoản."));
            }

            await plugIn.SendStateAsync(player, requested: true).ConfigureAwait(false);
            return;
        }

        if (!string.IsNullOrEmpty(player.Account?.VaultPassword))
        {
            player.ShowMessage(() => player.GetText("A PIN is already set. /lock only re-locks your session.", "Đã có mã PIN. Lệnh /lock chỉ khóa lại phiên."));
            await plugIn.SendStateAsync(player, requested: true).ConfigureAwait(false);
            return;
        }

        plugIn.SetPin(player, arguments.Pin.Trim(), out var msg);
        player.ShowMessage(() => msg);
        await plugIn.SendStateAsync(player, requested: true).ConfigureAwait(false);
    }
}
