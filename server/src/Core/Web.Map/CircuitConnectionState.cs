// <copyright file="CircuitConnectionState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Map;

using System.Threading;
using Microsoft.AspNetCore.Components.Server.Circuits;

/// <summary>Tracks Blazor Server circuit connectivity and notifies on reconnect (§4.1).</summary>
public sealed class CircuitConnectionState : CircuitHandler
{
    /// <summary>Occurs when <see cref="IsConnected"/> transitions from <c>false</c> to <c>true</c>.</summary>
    public event EventHandler? ConnectionRestored;

    /// <summary>Gets a value indicating whether the circuit is currently connected.</summary>
    public bool IsConnected { get; private set; } = true;

    /// <inheritdoc />
    public override Task OnConnectionDownAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        this.IsConnected = false;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public override Task OnConnectionUpAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        var wasDisconnected = !this.IsConnected;
        this.IsConnected = true;
        if (wasDisconnected)
        {
            this.ConnectionRestored?.Invoke(this, EventArgs.Empty);
        }

        return Task.CompletedTask;
    }
}
