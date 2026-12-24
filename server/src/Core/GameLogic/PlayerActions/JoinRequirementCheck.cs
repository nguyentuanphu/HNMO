// <copyright file="JoinRequirementCheck.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.Login;

/// <summary>Checks whether an account has everything which it needs on a server, for example a VIP status.</summary>
internal static class JoinRequirementCheck
{
    /// <summary>Checks an account.</summary>
    /// <param name="player">The player who logs in.</param>
    /// <param name="account">The account.</param>
    /// <returns>The answer to the client; <c>null</c> if nothing is missing. Game masters are never refused.</returns>
    /// <remarks>
    /// Unconfirmed: of several grants the highest one counts, a grant which is too low counts as if there was none, and the first missing
    /// requirement decides about the answer.
    /// </remarks>
    public static LoginResult? Refuse(Player player, Account account)
    {
        if (player.GameContext is not IGameServerContext server || account.State is AccountState.GameMaster or AccountState.GameMasterInvisible)
        {
            return null;
        }

        var now = server.Clock.UtcNow;
        foreach (var requirement in server.JoinRequirements.Where(x => x.Attribute is not null))
        {
            var grants = account.AttributeGrants.Where(x => x.Attribute == requirement.Attribute).ToList();
            if (!grants.Any(x => x.IsValidAt(now) && x.Value >= requirement.MinimumValue))
            {
                return grants.Any(x => !x.IsValidAt(now)) ? LoginResult.SubscriptionTermOver : LoginResult.NoChargeInfo;
            }
        }

        return null;
    }
}
