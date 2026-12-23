// <copyright file="CastleSiegeTaxes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>The taxes which a player has to pay.</summary>
/// <param name="Store">The tax on the prices of merchants in percent.</param>
/// <param name="Chaos">The tax on the work on items in percent.</param>
/// <param name="AddTribute">Gives the tax to the owner of the castle.</param>
public sealed record CastleSiegeTaxes(int Store, int Chaos, Action<long> AddTribute);
