// <copyright file="GuildRelationshipQuestion.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Guild;

using HNMO.GameLogic.Views.Guild;

/// <summary>A question of another guild master, which waits for its answer.</summary>
/// <param name="Requester">Who has asked.</param>
/// <param name="RelationshipType">The kind of relation.</param>
/// <param name="RequestType">Whether it should begin or end.</param>
internal sealed record GuildRelationshipQuestion(Player Requester, GuildRelationshipType RelationshipType, GuildRelationshipRequestType RequestType)
{
    /// <summary>Gets a value indicating whether an answer still makes sense. It doesn't after the other one has left the game or its guild.</summary>
    public bool IsOpen => this.Requester.IsGuildMaster;
}
