// <copyright file="GensViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Gens;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.Views.Gens;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;
using GensType = HNMO.DataModel.Entities.GensType;

/// <summary>Shows the own gens, and the results of what the player does there.</summary>
/// <remarks>The results have the same numbers as in the packets, where some of them have other names. Who belongs to no gens gets zeros.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.GensViewPlugIn_Name), Description = nameof(PlugInResources.GensViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B6E3F1A9-2D47-4C85-9E06-5A8C1D7B4F23")]
[MinimumClient(6, 0, ClientLanguage.Invariant)]
public class GensViewPlugIn(RemotePlayer player) : IGensViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowJoinResultAsync(GensJoinResult result, GensType gens)
        => player.Connection.SendGensJoinResponseAsync((GensJoinResponse.GensJoinResult)result, gens.ToClient());

    /// <inheritdoc />
    public ValueTask ShowLeaveResultAsync(GensLeaveResult result)
        => player.Connection.SendGensLeaveResponseAsync((GensLeaveResponse.GensLeaveResult)result);

    /// <inheritdoc />
    public ValueTask ShowRewardResultAsync(GensRewardResult result)
        => player.Connection.SendGensRewardResponseAsync((GensRewardResponse.GensRewardResult)result);

    /// <inheritdoc />
    public ValueTask ShowGensInfoAsync()
        => player.GensMember is { Gens: not GensType.None } member
            ? player.Connection.SendGensInfoAsync(
                member.Gens.ToClient(),
                member.RankingPosition.ToInteger(),
                member.Rank,
                member.Contribution.ToInteger(),
                (GensRegister.GetSettings(player.GameContext)?.GetMissingContributionForNextRank(member.Contribution, member.Rank) ?? 0).ToInteger())
            : player.Connection.SendGensInfoAsync(GensType.None.ToClient(), 0, 0, 0, 0);
}
