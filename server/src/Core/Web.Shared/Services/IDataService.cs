// <copyright file="IDataService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

/// <summary>Paged data source for <c>DataTable&lt;TItem&gt;</c> (§2.1.4).</summary>
/// <typeparam name="TData">The row item type.</typeparam>
public interface IDataService<TData>
{
    /// <summary>Gets a page of items starting at <paramref name="offset"/>.</summary>
    /// <param name="offset">Zero-based item offset.</param>
    /// <param name="count">Maximum items to return.</param>
    /// <returns>The page of items.</returns>
    Task<List<TData>> GetAsync(int offset, int count);
}
