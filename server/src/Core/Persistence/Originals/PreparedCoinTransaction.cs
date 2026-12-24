// <copyright file="PreparedCoinTransaction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>A change of shared coins which is checked and locked, but doesn't count yet.</summary>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
/// <param name="Gid">The name of the change.</param>
/// <param name="Before">The balances before it.</param>
/// <param name="After">The balances after it.</param>
/// <param name="OperationLock">Keeps others away from the change until it's disposed.</param>
public sealed record PreparedCoinTransaction(string Gid, CoinBalances Before, CoinBalances After, IAsyncDisposable OperationLock) : IAsyncDisposable
{
    /// <inheritdoc />
    public ValueTask DisposeAsync() => this.OperationLock.DisposeAsync();
}
