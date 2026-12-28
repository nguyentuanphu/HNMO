// <copyright file="OfflineAccountService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

/// <summary>Paged <see cref="IDataService{TData}"/> for <see cref="OfflineAccount"/> lists (§1.1.1).</summary>
public sealed class OfflineAccountService(IReadOnlyList<OfflineAccount>? items = null) : IDataService<OfflineAccount>
{
    private readonly IReadOnlyList<OfflineAccount> _items = items ?? [];

    /// <inheritdoc />
    public Task<List<OfflineAccount>> GetAsync(int offset, int count)
        => Task.FromResult(this._items.Skip(Math.Max(0, offset)).Take(Math.Max(0, count)).ToList());
}
