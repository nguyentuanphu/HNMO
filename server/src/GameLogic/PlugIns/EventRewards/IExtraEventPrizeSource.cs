// <copyright file="IExtraEventPrizeSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.EventRewards;

/// <summary>
/// Internal marker allowing a mini-game context to resolve the configured <see cref="ExtraEventPrize"/>
/// from its start plug-in without coupling to generic type arguments.
/// </summary>
internal interface IExtraEventPrizeSource
{
    /// <summary>
    /// Gets the configured extra prize, if any.
    /// </summary>
    ExtraEventPrize? ExtraPrize { get; }
}
