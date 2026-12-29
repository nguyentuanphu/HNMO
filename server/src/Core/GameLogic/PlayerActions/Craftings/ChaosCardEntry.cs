// <copyright file="ChaosCardEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

/// <summary>Identifies a candidate reward item inside a <see cref="ChaosCardSection"/>.</summary>
/// <param name="Group">The item group.</param>
/// <param name="Number">The item number.</param>
public sealed record ChaosCardEntry(byte Group, short Number);
