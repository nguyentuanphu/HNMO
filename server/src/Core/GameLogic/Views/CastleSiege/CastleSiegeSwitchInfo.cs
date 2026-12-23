// <copyright file="CastleSiegeSwitchInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

using HNMO.DataModel.Configuration;

/// <summary>A switch of the crown.</summary>
/// <param name="ObjectId">The number of the switch on the map.</param>
/// <param name="IsOccupied">Whether a player stands on it.</param>
/// <param name="Side">The side of this player.</param>
/// <param name="GuildName">The guild of this player; empty if there is none.</param>
/// <param name="CharacterName">The name of this player; empty if nobody is there.</param>
public sealed record CastleSiegeSwitchInfo(ushort ObjectId, bool IsOccupied, CastleSiegeJoinSide Side, string GuildName, string CharacterName);
