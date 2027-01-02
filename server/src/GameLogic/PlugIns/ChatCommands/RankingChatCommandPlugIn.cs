// <copyright file="RankingChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.PlugIns.PlayerRanking;
using HNMO.PlugIns;

/// <summary>
/// Handles the <c>/rank</c> chat command, pushing the live ranking panel and printing top 5 players in chat.
/// </summary>
[Guid("5F1E9A30-4C6B-4D12-9A7E-8C2F4E1B3D01")]
[PlugIn]
[Display(Name = nameof(PlugInResources.RankingChatCommandPlugIn_Name), Description = nameof(PlugInResources.RankingChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, CharacterStatus.Normal)]
public sealed class RankingChatCommandPlugIn : IChatCommandPlugIn
{
    private const string Command = "/rank";

    /// <inheritdoc />
    public string Key => Command;

    /// <inheritdoc />
    public CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    public async ValueTask HandleCommandAsync(Player player, string command)
    {
        var plugIn = PlayerRankingPlugIn.Get(player.GameContext);
        if (plugIn is null)
        {
            return;
        }

        await plugIn.SendStateAsync(player, requested: false).ConfigureAwait(false);

        var isVi = player.Culture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
        var showBots = BotFairnessRules.ShouldShowBotsOnRankings(player.GameContext);
        using var context = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        var top5 = await context.GetCharacterRankingAsync(Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id, 5, showBots).ConfigureAwait(false);
        if (top5.Count == 0)
        {
            await player.ShowBlueMessageAsync(isVi
                ? "Chưa có dữ liệu xếp hạng nhân vật."
                : "No character ranking entries found yet.").ConfigureAwait(false);
            return;
        }

        var header = isVi ? "--- TOP 5 Bảng Xếp Hạng (Nhấn Shift+H để mở bảng đầy đủ) ---" : "--- TOP 5 Rankings (Press Shift+H for full panel) ---";
        await player.ShowBlueMessageAsync(header).ConfigureAwait(false);
        for (var i = 0; i < top5.Count; i++)
        {
            var e = top5[i];
            var line = isVi
                ? $"#{i + 1} {e.Name} — Reset {e.Resets} | Cấp {e.Level} (+Master {e.MasterLevel})"
                : $"#{i + 1} {e.Name} — Reset {e.Resets} | Level {e.Level} (+Master {e.MasterLevel})";
            await player.ShowBlueMessageAsync(line).ConfigureAwait(false);
        }
    }
}
