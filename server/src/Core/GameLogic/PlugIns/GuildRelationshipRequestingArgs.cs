// <copyright file="GuildRelationshipRequestingArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel;
using HNMO.GameLogic.Views.Guild;

/// <summary>A guild master who is about to ask another one for a relation of their guilds.</summary>
/// <param name="requester">The guild master who asks.</param>
/// <param name="target">The guild master who is asked.</param>
/// <param name="relationshipType">The kind of relation.</param>
/// <param name="requestType">Whether it begins or ends.</param>
public class GuildRelationshipRequestingArgs(Player requester, Player target, GuildRelationshipType relationshipType, GuildRelationshipRequestType requestType) : CancelEventArgs
{
    /// <summary>Gets the guild master who asks.</summary>
    public Player Requester { get; } = requester;

    /// <summary>Gets the guild master who is asked.</summary>
    public Player Target { get; } = target;

    /// <summary>Gets the kind of relation.</summary>
    public GuildRelationshipType RelationshipType { get; } = relationshipType;

    /// <summary>Gets whether it begins or ends.</summary>
    public GuildRelationshipRequestType RequestType { get; } = requestType;
}
