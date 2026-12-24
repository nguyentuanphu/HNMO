// <copyright file="FakeListener.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests;

using HNMO.Core.PlugIns;
using HNMO.GameLogic;

/// <summary>A listener without a network.</summary>
/// <param name="log">Gets what happens.</param>
internal sealed class FakeListener(List<string> log) : IGameServerListener
{
    /// <inheritdoc />
    public event AsyncEventHandler<PlayerConnectedEventArgs>? PlayerConnected;

    /// <summary>Gets or sets the error at the start.</summary>
    public Exception? Error { get; set; }

    /// <summary>Gets or sets the error at the stop.</summary>
    public Exception? StopError { get; set; }

    /// <summary>Lets a player connect.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public ValueTask ConnectAsync(Player player) => this.PlayerConnected.SafeInvokeAsync(new(player));

    /// <inheritdoc />
    public ValueTask StartAsync()
    {
        log.Add("start");
        return this.Error is null ? default : ValueTask.FromException(this.Error);
    }

    /// <inheritdoc />
    public void Stop()
    {
        log.Add("stop");
        if (this.StopError is not null)
        {
            throw this.StopError;
        }
    }
}
