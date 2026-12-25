// <copyright file="RealmServerSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

/// <summary>What the host sets for the servers of a realm, as long as nobody chose something else.</summary>
/// <param name="PortOffset">The distance of the ports of this realm to the ones of the first realm.</param>
/// <param name="ShouldStartGameServers">Whether the game servers and the chat server run.</param>
public sealed record RealmServerSettings(int PortOffset, bool ShouldStartGameServers = true) : IServerHostSettings;
