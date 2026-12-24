// <copyright file="ISelupanEvent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Raklion;

/// <summary>What Selupan needs from its event.</summary>
public interface ISelupanEvent
{
    /// <summary>Gets a value indicating whether at least one of its helpers isn't there.</summary>
    bool IsHelperMissing { get; }

    /// <summary>Brings the missing helpers back.</summary>
    /// <returns>The task.</returns>
    ValueTask SummonAsync();

    /// <summary>Shows how Selupan fights from now on.</summary>
    /// <param name="pattern">The pattern.</param>
    /// <returns>The task.</returns>
    ValueTask ShowPatternAsync(int pattern);
}
