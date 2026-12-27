// <copyright file="AccountLastLogin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Globalization;
using System.IO;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence;

/// <summary>
/// The last time an account signed in to the game, in the shared (Season 6.3) database: whichever season the player
/// signs in to, the newest time counts.
/// </summary>
public static class AccountLastLogin
{
    /// <summary>The key of the rows in <c>hnmo.player_feature_state</c>.</summary>
    public const string FeatureKey = "accounts.lastLogin";

    /// <summary>Remembers that an account signed in.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="utcNow">The current time (UTC).</param>
    public static void Record(string loginName, DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return;
        }

        var backend = SharedAccountStore.Current is ISharedPersistenceContextProvider { RowBackend: { } shared }
            ? shared
            : HnmoPlayerStateRowStoreRegistry.GetBackend(
                HnmoStateStore.ResolveStateFilePath(HnmoStateStore.StateFileName) ?? Path.GetFullPath(HnmoStateStore.StateFileName));
        backend.EnsureSchema();
        backend.UpsertBatch(
            [new HnmoFeatureRow(FeatureKey, loginName.Trim().ToLowerInvariant(), $"{{\"lastLoginUtc\":\"{utcNow.ToString("O", CultureInfo.InvariantCulture)}\"}}", utcNow, null)],
            []);
    }
}
