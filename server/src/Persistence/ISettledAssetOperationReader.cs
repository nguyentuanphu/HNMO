// <copyright file="ISettledAssetOperationReader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;
using HNMO.DataModel.Entities;

/// <summary>
/// A context that can say for certain whether an asset operation was committed. A plain read can't: a commit whose
/// answer was lost may still be finishing in the database, and its row isn't visible until it has finished.
/// </summary>
public interface ISettledAssetOperationReader
{
    /// <summary>
    /// Reads the receipt of an operation after every open database transaction that is writing it has ended.
    /// </summary>
    /// <param name="operationId">The operation identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The receipt, or <c>null</c> when the operation was certainly not committed.</returns>
    /// <remarks>Throws when the outcome isn't certain within a few seconds; the caller must then leave it open.</remarks>
    ValueTask<AssetOperation?> GetSettledAssetOperationAsync(Guid operationId, CancellationToken cancellationToken = default);
}
