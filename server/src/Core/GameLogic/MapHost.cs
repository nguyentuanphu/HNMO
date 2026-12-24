// <copyright file="MapHost.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>A map of another server to which players can go.</summary>
/// <param name="ServerId">The number of the server which has the map.</param>
/// <param name="Map">The map; <c>null</c> if it's on a server of another program, to which players can't change yet.</param>
public sealed record MapHost(byte ServerId, GameMap? Map);
