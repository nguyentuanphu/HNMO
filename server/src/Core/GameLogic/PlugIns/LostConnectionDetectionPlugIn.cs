// <copyright file="LostConnectionDetectionPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;
using Microsoft.Extensions.Logging;

/// <summary>Disconnects players whose client does not report any more.</summary>
/// <remarks>Unconfirmed: it is only for players who are logged in, and neither for bots nor for those who play on without a client.</remarks>
[Guid("18632228-3E40-4C75-839D-AF7843089E82")]
[PlugIn]
[Display(Name = nameof(PlugInResources.LostConnectionDetectionPlugIn_Name), Description = nameof(PlugInResources.LostConnectionDetectionPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class LostConnectionDetectionPlugIn : PlayerTaskPlugInBase, ISupportCustomConfiguration<LostConnectionDetectionConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public LostConnectionDetectionConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new LostConnectionDetectionConfiguration();

    /// <inheritdoc />
    protected override async ValueTask UpdateAsync(Player player)
    {
        if (!player.PlayerState.CurrentState.IsLoggedIn())
        {
            // The time begins with the login.
            player.ReportAlive();
            return;
        }

        var timeout = (this.Configuration ??= new LostConnectionDetectionConfiguration()).Timeout;
        if (timeout > TimeSpan.Zero
            && player.Account?.IsBot is not true
            && !player.GameContext.DuelRules.IsUnattended(player)
            && player.GameContext.Clock.UtcNow - player.LastSignOfLife > timeout)
        {
            player.Logger.LogWarning("Player {Player} is disconnected, because its client is silent.", player.Name);
            await player.DisconnectAsync().ConfigureAwait(false);
        }
    }
}
