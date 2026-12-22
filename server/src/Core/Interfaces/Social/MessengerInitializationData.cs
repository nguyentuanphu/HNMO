// <copyright file="MessengerInitializationData.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Collections.Immutable;

/// <summary>What a player needs to know about friends after entering the game.</summary>
/// <param name="PlayerName">The name of the character.</param>
/// <param name="Friends">The names of the friends.</param>
/// <param name="OpenFriendRequests">The names of characters who wait for an answer.</param>
public sealed record MessengerInitializationData(string PlayerName, IImmutableList<string> Friends, IImmutableList<string> OpenFriendRequests);
