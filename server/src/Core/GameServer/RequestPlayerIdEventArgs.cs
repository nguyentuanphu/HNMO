// <copyright file="RequestPlayerIdEventArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using System.ComponentModel;

/// <summary>Asks for the number of a new player. It's refused until somebody gives one.</summary>
public class RequestPlayerIdEventArgs : CancelEventArgs
{
    /// <summary>Initializes a new instance of the <see cref="RequestPlayerIdEventArgs"/> class.</summary>
    public RequestPlayerIdEventArgs()
        : base(true)
    {
    }

    /// <summary>Gets or sets the number.</summary>
    public ushort PlayerId { get; set; }
}
