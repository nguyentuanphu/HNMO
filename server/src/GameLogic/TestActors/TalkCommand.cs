// <copyright file="TalkCommand.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.TestActors;

/// <summary>
/// Talks to a non-player character in view.
/// </summary>
/// <param name="Target">The map object id or designation of the NPC.</param>
public sealed record TalkCommand(string Target) : ActorCommand("talk");
