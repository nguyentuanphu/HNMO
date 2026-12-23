// <copyright file="IShowGuildRelationshipRequestPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

/// <summary>
/// Asks a guild master about a relation to another guild.
/// </summary>
public interface IShowGuildRelationshipRequestPlugIn : IViewPlugIn
{
    /// <summary>Shows the question.</summary>
    /// <param name="requestingGuildMaster">Who asks.</param>
    /// <param name="relationshipType">The kind of the relation.</param>
    /// <param name="requestType">What was wanted.</param>
    /// <returns>The task.</returns>
    ValueTask ShowRequestAsync(Player requestingGuildMaster, GuildRelationshipType relationshipType, GuildRelationshipRequestType requestType);
}
