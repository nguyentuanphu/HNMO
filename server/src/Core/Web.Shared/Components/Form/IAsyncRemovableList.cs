// <copyright file="IAsyncRemovableList.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

/// <summary>Supports asynchronous removal notifications on bound collection fields (§2.1.3).</summary>
/// <typeparam name="TItem">The item type.</typeparam>
public interface IAsyncRemovableList<in TItem>
{
    /// <summary>Asynchronously removes <paramref name="item"/> from the underlying collection.</summary>
    /// <param name="item">The item to remove.</param>
    /// <returns>A <see cref="ValueTask{Boolean}"/> indicating whether removal succeeded.</returns>
    ValueTask<bool> RemoveAsync(TItem item);
}
