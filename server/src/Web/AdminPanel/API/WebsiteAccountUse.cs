// <copyright file="WebsiteAccountUse.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using HNMO.GameLogic;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;

/// <summary>Finds out whether an account is in use, before the website changes one of its characters.</summary>
internal static class WebsiteAccountUse
{
    /// <summary>
    /// Whether the account is busy: "online" (in the game) or "offlineLeveling"; <c>null</c> when it's offline.
    /// </summary>
    /// <param name="login">The login name.</param>
    /// <param name="loginServer">The login server.</param>
    /// <param name="serverProvider">The provider of the game servers.</param>
    /// <param name="logger">The logger.</param>
    /// <returns>How the account is used, or <c>null</c>.</returns>
    public static async Task<string?> FindAsync(string login, ILoginServer loginServer, IServerProvider serverProvider, ILogger logger)
    {
        try
        {
            var snapshot = await loginServer.GetSnapshotAsync().ConfigureAwait(false);
            if (snapshot.Keys.Any(k => string.Equals(k, login, StringComparison.OrdinalIgnoreCase)))
            {
                return "online";
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "The login server's snapshot wasn't read.");
        }

        foreach (var context in serverProvider.Servers.OfType<IGameServerContextProvider>().Select(s => s.Context).Concat(ResetOptionsPlugIn.KnownContexts()).Distinct())
        {
            if (context.OfflinePlayerManager.IsActive(login))
            {
                return "offlineLeveling";
            }

            var players = await context.GetPlayersAsync().ConfigureAwait(false);
            if (players.Any(p => p is not OfflinePlayer && !p.IsTemplatePlayer && string.Equals(p.Account?.LoginName, login, StringComparison.OrdinalIgnoreCase)))
            {
                return "online";
            }
        }

        return null;
    }
}
