// <copyright file="ArenaPendingPurchase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>
/// An Arena shop purchase whose points have been taken in the shared database, waiting for the character database
/// commit proof to finish or refund.
/// </summary>
/// <param name="Reference">The unique purchase reference.</param>
/// <param name="Login">The account login name.</param>
/// <param name="CharacterId">The buying character's id.</param>
/// <param name="Points">The arena points taken.</param>
/// <param name="CreatedUtc">When the purchase started.</param>
public sealed record ArenaPendingPurchase(string Reference, string Login, Guid CharacterId, int Points, DateTime CreatedUtc);
