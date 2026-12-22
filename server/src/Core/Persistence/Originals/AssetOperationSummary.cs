// <copyright file="AssetOperationSummary.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>An operation which was done.</summary>
/// <param name="OperationId">The identifier of the operation.</param>
/// <param name="Kind">The kind.</param>
/// <param name="Source">The origin.</param>
/// <param name="Detail">More information.</param>
/// <param name="PendingKey">The key of what waits for its delivery.</param>
/// <param name="PendingCount">The number which waits for its delivery.</param>
/// <param name="CreatedAt">The time.</param>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public sealed record AssetOperationSummary(Guid OperationId, string Kind, string Source, string? Detail, string? PendingKey, int PendingCount, DateTime CreatedAt);
