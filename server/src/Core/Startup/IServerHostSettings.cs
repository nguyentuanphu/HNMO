// <copyright file="IServerHostSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using HNMO.GameLogic.PlugIns;
using HNMO.Network;

/// <summary>What the host decides about the servers of this realm. It's asked at each start of a server.</summary>
public interface IServerHostSettings
{
    /// <summary>Gets a value indicating whether the game servers and the chat server of this realm should run.</summary>
    bool ShouldStartGameServers => true;

    /// <summary>Gets the distance of the ports of this realm to the ones of the first realm.</summary>
    int PortOffset => 0;

    /// <summary>Gets the port which the host chose for the connect server of the first realm.</summary>
    int? ConnectServerPort => null;

    /// <summary>Gets the time after which a silent connection ends. Less than five seconds count as not set; then it's two minutes.</summary>
    TimeSpan? ConnectionIdleTimeout => null;

    /// <summary>Gets the most players which the licence allows; without a positive value, there's no such limit.</summary>
    int? PlayerLimit => null;

    /// <summary>Gets the most bots which the host allows; without a value, bots are only bounded by server capacity.</summary>
    int? BotLimit => null;

    /// <summary>Gets optional host plan/license feature switches; <c>null</c> keeps all features enabled.</summary>
    IPlanFeatureSwitches? PlanFeatureSwitches => null;

    /// <summary>Gets the limits for clients before their login; the environment can change each of them.</summary>
    PreAuthGateOptions PreAuthGate => new();

    /// <summary>Gets a value indicating whether the same account may be logged in across different seasons simultaneously. Defaults to <c>true</c>.</summary>
    bool AllowSameAccountAcrossSeasons => true;
}
