// <copyright file="CastleSiegeGuildParticipant.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

using HNMO.DataModel.Configuration;

/// <summary>A guild which takes part in the siege.</summary>
/// <remarks>Unconfirmed: what it consists of. It has what the list of the client needs.</remarks>
/// <param name="GuildName">The name.</param>
/// <param name="Side">The side.</param>
/// <param name="IsAllianceMaster">Whether it leads the alliance which takes part.</param>
/// <param name="Score">The score with which it was chosen.</param>
public sealed record CastleSiegeGuildParticipant(string GuildName, CastleSiegeJoinSide Side, bool IsAllianceMaster, int Score);
