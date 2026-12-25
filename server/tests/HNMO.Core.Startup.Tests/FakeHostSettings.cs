// <copyright file="FakeHostSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.Network;

/// <summary>The settings of the host.</summary>
internal sealed class FakeHostSettings : IServerHostSettings
{
    /// <inheritdoc />
    public bool ShouldStartGameServers { get; set; } = true;

    /// <inheritdoc />
    public int PortOffset { get; set; }

    /// <inheritdoc />
    public int? ConnectServerPort { get; set; }

    /// <inheritdoc />
    public TimeSpan? ConnectionIdleTimeout { get; set; }

    /// <inheritdoc />
    public int? PlayerLimit { get; set; }

    /// <inheritdoc />
    public PreAuthGateOptions PreAuthGate { get; set; } = new();
}
