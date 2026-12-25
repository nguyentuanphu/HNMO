// <copyright file="LoginTimeoutPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;
using Microsoft.Extensions.Logging;

/// <summary>Disconnects clients which are connected for a long time and do not log in.</summary>
/// <remarks>Unconfirmed: the time begins with the first second of the connection, not with the last try to log in.</remarks>
[Guid("7CCAB352-EB98-48E4-A6D1-751F3E45EBFD")]
[PlugIn]
[Display(Name = nameof(PlugInResources.LoginTimeoutPlugIn_Name), Description = nameof(PlugInResources.LoginTimeoutPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class LoginTimeoutPlugIn : PlayerTaskPlugInBase, ISupportCustomConfiguration<LoginTimeoutPlugInConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    private readonly PlayerTimes _times = new();

    /// <inheritdoc />
    public LoginTimeoutPlugInConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new LoginTimeoutPlugInConfiguration();

    /// <inheritdoc />
    protected override async ValueTask UpdateAsync(Player player)
    {
        if (!player.PlayerState.CurrentState.IsWaitingForLogin())
        {
            this._times.Forget(player);
        }
        else if (this._times.IsOver(player, (this.Configuration ??= new LoginTimeoutPlugInConfiguration()).Timeout))
        {
            player.Logger.LogInformation("A client is disconnected, because it did not log in.");
            await player.DisconnectAsync().ConfigureAwait(false);
        }
    }
}
