// <copyright file="RankingChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Handles <c>/rank</c> to print the top character rankings and refresh the client panel.</summary>
[Guid("5F1E9A30-4C6B-4D12-9A7E-8C2F4E1B3D01")]
[PlugIn]
[Display(Name = nameof(PlugInResources.RankingChatCommandPlugIn_Name), Description = nameof(PlugInResources.RankingChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class RankingChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/rank";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        if (PlayerRankingPlugIn.Find(player.GameContext) is not { } plugIn || !(plugIn.Configuration ??= new()).EnableRankings)
        {
            player.ShowMessage(() => player.GetText("Rankings are disabled.", "Bảng xếp hạng đang tắt."));
            return;
        }

        var entries = await plugIn.GetTopCharactersAsync(player.GameContext).ConfigureAwait(false);
        await plugIn.SendStateAsync(player, requested: true).ConfigureAwait(false);

        if (entries.Count == 0)
        {
            player.ShowMessage(() => player.GetText("No ranked characters found.", "Chưa có nhân vật trong bảng xếp hạng."));
            return;
        }

        player.ShowMessage(() => player.GetText("=== Top Character Rankings ===", "=== Bảng Xếp Hạng Nhân Vật ==="));
        var limit = Math.Min(entries.Count, 10);
        for (var i = 0; i < limit; i++)
        {
            var e = entries[i];
            player.ShowMessage(() => $"#{i + 1} {e.Name} - RR {e.Resets}, Lv {e.Level}, ML {e.MasterLevel}");
        }
    }
}
