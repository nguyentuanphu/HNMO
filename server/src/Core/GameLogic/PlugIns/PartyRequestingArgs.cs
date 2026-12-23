// <copyright file="PartyRequestingArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel;

/// <summary>Somebody asks another player to join the party.</summary>
/// <param name="requester">The one who asks.</param>
/// <param name="receiver">The one who is asked.</param>
public class PartyRequestingArgs(Player requester, Player receiver) : CancelEventArgs
{
    /// <summary>Gets the one who asks.</summary>
    public Player Requester { get; } = requester;

    /// <summary>Gets the one who is asked.</summary>
    public Player Receiver { get; } = receiver;
}
