// <copyright file="EventRankingChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;
using HNMO.PlugIns;

/// <summary>
/// Arguments for <c>/eventrank</c>.
/// </summary>
public class EventRankingChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the event filter (<c>cc</c> or <c>arca</c>).</summary>
    [Argument("event", false)]
    public string? Event { get; set; }
}

/// <summary>
/// Displays the lasting leaderboard for Chaos Castle and Arca Battle (<c>/eventrank [cc|arca]</c>).
/// </summary>
[Guid("9E4F2A1B-6C3D-4E8F-B1A2-7D8E9F0A1B2C")]
[PlugIn]
[Display(Name = nameof(PlugInResources.EventRankingChatCommandPlugIn_Name), Description = nameof(PlugInResources.EventRankingChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EventRankingChatCommandArgs), CharacterStatus.Normal)]
public sealed class EventRankingChatCommandPlugIn : ChatCommandPlugInBase<EventRankingChatCommandArgs>
{
    private const string Command = "/eventrank";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, EventRankingChatCommandArgs arguments)
    {
        if (ClassicRules.Active)
        {
            await player.ShowLocalizedBlueMessageAsync(
                "Event rankings are not available in Classic 0.97d.",
                "Bảng xếp hạng sự kiện không có trong bản Classic 0.97d.").ConfigureAwait(false);
            return;
        }

        var raw = arguments.Event?.Trim().ToLowerInvariant();
        var isArca = raw is "arca" or "arcabattle" or "ab";
        if (isArca && !HnmoSeasonInstance.IsSeasonNine)
        {
            await player.ShowLocalizedBlueMessageAsync(
                "Arca Battle rankings are only available in Season 9.",
                "Bảng xếp hạng Chiến Trường Arca chỉ có ở Season 9.").ConfigureAwait(false);
            return;
        }

        var key = isArca ? EventEntryAndRankingService.ArcaBattleEventKey : EventEntryAndRankingService.ChaosCastleEventKey;
        var labelEn = isArca ? "Arca Battle" : "Chaos Castle";
        var labelVi = isArca ? "Chiến Trường Arca" : "Hỗn Nguyên Lâu";

        var top = EventEntryAndRankingService.Shared.GetTopRankings(key, 10);
        if (top.Count == 0)
        {
            await player.ShowLocalizedBlueMessageAsync(
                $"No lasting ranking records yet for {labelEn}.",
                $"Chưa có bảng xếp hạng lưu trữ cho {labelVi}.").ConfigureAwait(false);
            return;
        }

        await player.ShowLocalizedBlueMessageAsync(
            $"Top {labelEn} Lasting Rankings:",
            $"Top Bảng Xếp Hạng {labelVi}:").ConfigureAwait(false);
        for (var i = 0; i < top.Count; i++)
        {
            var e = top[i];
            await player.ShowLocalizedBlueMessageAsync(
                $"#{i + 1} {e.DisplayName} — {e.Wins}W / {e.MatchesPlayed}M (Score: {e.TotalScore})",
                $"#{i + 1} {e.DisplayName} — {e.Wins} Thắng / {e.MatchesPlayed} Trận (Điểm: {e.TotalScore})").ConfigureAwait(false);
        }
    }
}
