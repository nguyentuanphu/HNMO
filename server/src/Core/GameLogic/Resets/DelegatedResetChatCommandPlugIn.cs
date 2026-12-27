// <copyright file="DelegatedResetChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Resets;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Toggles or queries delegated offline auto-reset (<c>/autoreset [on|off]</c>).</summary>
[Guid("E2A47C91-3D58-4B60-A7F4-91C3D2E85B06")]
[PlugIn]
[Display(Name = nameof(PlugInResources.DelegatedResetChatCommandPlugIn_Name), Description = nameof(PlugInResources.DelegatedResetChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(DelegatedResetChatCommandArgs))]
public class DelegatedResetChatCommandPlugIn : ChatCommandPlugInBase<DelegatedResetChatCommandArgs>
{
    private const string Command = "/autoreset";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <summary>Shared toggle/query implementation for <c>/autoreset</c> and <c>/uythac</c>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="mode">Optional mode keyword.</param>
    /// <returns>The task.</returns>
    internal static async ValueTask HandleToggleAsync(Player player, string? mode)
    {
        if (ResetOptionsPlugIn.Find(player.GameContext) is not { } options)
        {
            player.ShowMessage(() => player.GetText("Reset options plug-in is inactive.", "Hệ thống tùy chọn reset chưa được bật."));
            return;
        }

        var normalized = mode?.Trim().ToLowerInvariant();
        switch (normalized)
        {
            case null or "":
                var current = options.IsDelegatedEnabled(player);
                player.ShowMessage(() => current
                    ? player.GetText("Delegated auto-reset is ON. Usage: /autoreset on|off", "Ủy thác tự reset đang BẬT. Cách dùng: /uythac on|off")
                    : player.GetText("Delegated auto-reset is OFF. Usage: /autoreset on|off", "Ủy thác tự reset đang TẮT. Cách dùng: /uythac on|off"));
                break;
            case "on" or "bat":
                var onResult = await options.SetDelegatedAsync(player, true).ConfigureAwait(false);
                player.ShowMessage(() => onResult.Message);
                break;
            case "off" or "tat":
                var offResult = await options.SetDelegatedAsync(player, false).ConfigureAwait(false);
                player.ShowMessage(() => offResult.Message);
                break;
            default:
                player.ShowMessage(() => player.GetText(
                    "Usage: /autoreset on|off",
                    "Cách dùng: /uythac on|off (hoặc bat|tat)"));
                break;
        }
    }

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, DelegatedResetChatCommandArgs arguments)
        => HandleToggleAsync(player, arguments.Mode);
}
