// <copyright file="CastleSiegeGuild.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

using HNMO.DataModel.Configuration;

/// <summary>
/// A guild in the castle siege.
/// </summary>
public class CastleSiegeGuild
{
    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the id of the guild.</summary>
    public Guid GuildId { get; set; }

    /// <summary>Gets or sets the name of the guild.</summary>
    public string GuildName { get; set; } = string.Empty;

    /// <summary>Gets or sets the side.</summary>
    public CastleSiegeJoinSide Side { get; set; }

    /// <summary>Gets or sets the score.</summary>
    public int Score { get; set; }

    /// <summary>Gets or sets a value indicating whether the guild is the master of the alliance.</summary>
    public bool IsAllianceMaster { get; set; }
}
