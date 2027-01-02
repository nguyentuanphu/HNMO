// <copyright file="DefeatCountChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.PlayerRanking;
using HNMO.PlugIns;

/// <summary>
/// A chat command which shows the players whom the own character defeated, as the rankings count them.
/// </summary>
[Guid("2D18C7E5-4B3A-4E6D-9C2F-1A2B3C4D5E6F")]
[PlugIn]
[Display(Name = nameof(PlugInResources.DefeatCountChatCommandPlugIn_Name), Description = nameof(PlugInResources.DefeatCountChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs), CharacterStatus.Normal)]
public sealed class DefeatCountChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/pkcount";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        if (player.SelectedCharacter is not { } character)
        {
            return;
        }

        var isVi = string.Equals(player.Culture?.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
        if (!PlayerRulesPlugIn.For(player.GameContext).DefeatCountCommandEnabled
            || PlayerRankingPlugIn.Get(player.GameContext) is not { } rankings)
        {
            await player.ShowBlueMessageAsync(isVi
                ? "Lệnh này đang tắt trên server này."
                : "This command is switched off on this server.").ConfigureAwait(false);
            return;
        }

        var stats = rankings.GetStatsStore().GetCharacter(character.Name);
        var (total, current, best) = (stats?.DefeatedPlayers ?? 0, stats?.CurrentStreak ?? 0, stats?.BestStreak ?? 0);
        await player.ShowBlueMessageAsync(isVi
            ? $"Đã hạ {total:N0} người chơi, liên tiếp {current:N0}, nhiều nhất {best:N0}."
            : $"Players defeated: {total:N0}, in a row: {current:N0}, best row: {best:N0}.").ConfigureAwait(false);
    }
}
