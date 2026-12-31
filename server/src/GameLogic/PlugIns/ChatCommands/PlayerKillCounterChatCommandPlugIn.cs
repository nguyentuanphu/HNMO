// <copyright file="PlayerKillCounterChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.GameLogic.GameplayQoL;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;
using HNMO.PlugIns;

/// <summary>
/// Shows the player's persistent PvP kill counter (<c>/pkcount</c>) across all 4 realms.
/// </summary>
[Guid("2D18C7E5-4B3A-4E6D-9C2F-1A2B3C4D5E6F")]
[PlugIn]
[Display(Name = nameof(PlugInResources.PlayerKillCounterChatCommandPlugIn_Name), Description = nameof(PlugInResources.PlayerKillCounterChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs), CharacterStatus.Normal)]
public sealed class PlayerKillCounterChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/pkcount";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        if (player.SelectedCharacter is not { } ch)
        {
            return;
        }

        var stats = PlayerKillCounterService.Shared.GetStats(ch.Id);
        await player.ShowLocalizedBlueMessageAsync(
            $"PvP Kill Counter — Total: {stats.TotalKills}, Current Streak: {stats.CurrentStreak}, Best Streak: {stats.BestStreak}.",
            $"Thống kê PvP — Tổng hạ gục: {stats.TotalKills}, Chuỗi hiện tại: {stats.CurrentStreak}, Chuỗi cao nhất: {stats.BestStreak}.").ConfigureAwait(false);
    }
}
