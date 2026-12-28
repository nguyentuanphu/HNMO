// <copyright file="MarriageChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Handles <c>/marry</c> for proposals, ceremonies, divorces, titles, and spouse teleports.</summary>
[Guid("8d5a4c1f-9b02-4e63-8f25-19c4a7e2d608")]
[PlugIn]
[Display(Name = nameof(PlugInResources.MarriageChatCommandPlugIn_Name), Description = nameof(PlugInResources.MarriageChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(MarriageChatCommandArgs))]
public class MarriageChatCommandPlugIn : ChatCommandPlugInBase<MarriageChatCommandArgs>
{
    private const string Command = "/marry";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, MarriageChatCommandArgs arguments)
    {
        if (MarriagePlugIn.Find(player.GameContext) is not { } plugIn)
        {
            player.ShowMessage(() => player.GetText("Marriage feature is disabled.", "Tính năng kết hôn đang tắt."));
            return;
        }

        var action = arguments.Action?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(action) || string.Equals(action, "status", StringComparison.OrdinalIgnoreCase))
        {
            await plugIn.SendStateAsync(player, requested: true).ConfigureAwait(false);
            var spouse = player.SelectedCharacter is { Name: { } name } ? plugIn.GetSpouseName(name) : null;
            player.ShowMessage(() => spouse is null
                ? player.GetText("You are not married. Usage: /marry <player> | accept | decline | divorce | tp | title <text>", "Bạn chưa kết hôn. Dùng: /marry <tên> | accept | decline | divorce | tp | title <danh hiệu>")
                : player.GetText($"Married to {spouse}. Options: /marry tp | /marry title <text> | /marry divorce", $"Đang kết hôn với {spouse}. Lệnh: /marry tp | /marry title <tên> | /marry divorce"));
            return;
        }

        var (_, message) = action.ToLowerInvariant() switch
        {
            "propose" => await plugIn.ProposeAsync(player, arguments.Target).ConfigureAwait(false),
            "accept" => await plugIn.AcceptAsync(player).ConfigureAwait(false),
            "decline" or "cancel" => await plugIn.DeclineAsync(player).ConfigureAwait(false),
            "divorce" => await plugIn.DivorceAsync(player).ConfigureAwait(false),
            "tp" or "warp" or "go" => await plugIn.TeleportToSpouseAsync(player).ConfigureAwait(false),
            "title" => await plugIn.SetTitleAsync(player, arguments.Target).ConfigureAwait(false),
            _ when string.IsNullOrWhiteSpace(arguments.Target) => await plugIn.ProposeAsync(player, action).ConfigureAwait(false),
            _ => (false, player.GetText("Usage: /marry <player> | accept | decline | divorce | tp | title <text>", "Dùng: /marry <tên> | accept | decline | divorce | tp | title <danh hiệu>")),
        };

        player.ShowMessage(() => message);
    }
}
