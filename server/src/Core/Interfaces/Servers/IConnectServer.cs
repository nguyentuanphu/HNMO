// <copyright file="IConnectServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>A server which shows the list of game servers.</summary>
public interface IConnectServer : IManageableServer, IGameServerStateObserver;
