// <copyright file="ServerState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>The state of a server.</summary>
public enum ServerState
{
    /// <summary>It isn't running.</summary>
    Stopped = 0,

    /// <summary>It is starting.</summary>
    Starting = 1,

    /// <summary>It is running.</summary>
    Started = 2,

    /// <summary>It is stopping.</summary>
    Stopping = 3,

    /// <summary>It didn't answer in time.</summary>
    Timeout = 4,
}
