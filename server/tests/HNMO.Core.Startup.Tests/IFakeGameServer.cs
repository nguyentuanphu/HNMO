// <copyright file="IFakeGameServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.GameServer;
using HNMO.Interfaces;

/// <summary>A game server with offline players.</summary>
internal interface IFakeGameServer : IGameServer, IOfflineSessionHost;
