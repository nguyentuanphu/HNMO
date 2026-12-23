// <copyright file="IGuildRelationshipChangeResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

/// <summary>
/// Shows the result of changing a relation between two guilds.
/// </summary>
public interface IGuildRelationshipChangeResultPlugIn : IViewPlugIn
{
    /// <summary>Shows the result.</summary>
    /// <param name="relationshipType">The kind of the relation.</param>
    /// <param name="requestType">What was wanted.</param>
    /// <param name="resultType">The result.</param>
    /// <param name="guildMasterId">The object number of the other guild master, if there is one.</param>
    /// <returns>The task.</returns>
    ValueTask ShowResultAsync(GuildRelationshipType relationshipType, GuildRelationshipRequestType requestType, GuildRelationshipChangeResultType resultType, ushort? guildMasterId);

    /// <summary>Shows whether a guild has left an alliance.</summary>
    /// <param name="result"><c>true</c> if it worked.</param>
    /// <param name="relationshipType">The kind of the relation.</param>
    /// <param name="requestType">What was wanted.</param>
    /// <returns>The task.</returns>
    ValueTask ShowRemoveResultAsync(bool result, GuildRelationshipType relationshipType = GuildRelationshipType.Alliance, GuildRelationshipRequestType requestType = GuildRelationshipRequestType.Leave);
}
