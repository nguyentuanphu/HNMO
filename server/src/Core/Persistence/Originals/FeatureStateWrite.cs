// <copyright file="FeatureStateWrite.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>The state of a feature of a player, which is saved together with an operation.</summary>
/// <param name="StateKey">The key of the state.</param>
/// <param name="RowKey">The key of the row.</param>
/// <param name="Json">The content.</param>
/// <remarks>HNMO has its own type for this, in the file of another one. It stands in for it, so that the project can be built and tested alone.</remarks>
public sealed record FeatureStateWrite(string StateKey, string RowKey, string Json);
