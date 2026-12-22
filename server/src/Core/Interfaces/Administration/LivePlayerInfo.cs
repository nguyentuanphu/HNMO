// <copyright file="LivePlayerInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>A player who is in the game.</summary>
/// <param name="CharacterId">The identifier of the character.</param>
/// <param name="Account">The login name.</param>
/// <param name="Character">The name of the character.</param>
/// <param name="Map">The number of the map.</param>
/// <param name="X">The horizontal position.</param>
/// <param name="Y">The vertical position.</param>
/// <param name="Level">The level.</param>
/// <param name="MasterLevel">The master level.</param>
/// <param name="GuildId">The identifier of the guild.</param>
/// <param name="Privileged">If set to <c>true</c>, the player has special rights.</param>
public sealed record LivePlayerInfo(Guid CharacterId, string Account, string Character, ushort? Map, byte X, byte Y, int Level, int MasterLevel, uint? GuildId, bool Privileged);
