// <copyright file="IGuildRelationshipChangingPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Guild;

/// <summary>Is called before a guild master is asked to begin or end a relation.</summary>
[Guid("C61E8A4F-5D30-4B92-B7E5-1A9D4C2F8E06")]
[PlugInPoint("Guild relationship changing", "Is called before a guild master is asked for an alliance or hostility, which can be prevented.")]
public interface IGuildRelationshipChangingPlugIn
{
    /// <summary>Is called after all other checks. To prevent the question, set <see cref="CancelEventArgs.Cancel"/>, and show the player why.</summary>
    /// <param name="requester">The guild master who asks.</param>
    /// <param name="target">The guild master who is asked.</param>
    /// <param name="relationshipType">The kind of relation.</param>
    /// <param name="requestType">Whether it begins or ends.</param>
    /// <param name="args">With it, the question can be prevented.</param>
    /// <returns>The task.</returns>
    ValueTask GuildRelationshipChangingAsync(Player requester, Player target, GuildRelationshipType relationshipType, GuildRelationshipRequestType requestType, CancelEventArgs args);
}
