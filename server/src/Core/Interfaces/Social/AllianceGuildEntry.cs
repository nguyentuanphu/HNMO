// <copyright file="AllianceGuildEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>A guild of an alliance.</summary>
/// <param name="Id">The identifier.</param>
/// <param name="GuildName">The name.</param>
/// <param name="MemberCount">The number of members.</param>
/// <param name="Logo">The logo.</param>
public sealed record AllianceGuildEntry(uint Id, string GuildName, int MemberCount, Memory<byte> Logo);
