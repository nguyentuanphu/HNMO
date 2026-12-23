// <copyright file="IDeathObserver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>Is told about every death in an event.</summary>
internal interface IDeathObserver
{
    /// <summary>Is called once for each death, before what follows from it.</summary>
    /// <param name="killed">Who was killed.</param>
    /// <param name="death">How it happened.</param>
    /// <returns>The task.</returns>
    ValueTask OnDeathAsync(IAttackable killed, DeathInformation death);
}
