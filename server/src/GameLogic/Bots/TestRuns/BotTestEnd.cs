// <copyright file="BotTestEnd.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

/// <summary>
/// Why a test run ended.
/// </summary>
public enum BotTestEnd
{
    /// <summary>It goes on.</summary>
    None,

    /// <summary>Its time was over.</summary>
    TimeOver,

    /// <summary>Everything it had to do is done.</summary>
    Done,

    /// <summary>The host stopped it, or may not use it any more.</summary>
    Stopped,

    /// <summary>It needed more of the processor than it may.</summary>
    ProcessorLimit,

    /// <summary>The server answered late, so the players would have noticed the run.</summary>
    ServerSlow,

    /// <summary>It failed.</summary>
    Failed,
}
