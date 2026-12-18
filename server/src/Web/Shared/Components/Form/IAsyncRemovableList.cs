// <copyright file="IAsyncRemovableList.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

/// <summary>
/// Allows Blazor multi-selection controls to remove items asynchronously without blocking UI threads.
/// </summary>
/// <typeparam name="T">The element type.</typeparam>
public interface IAsyncRemovableList<in T>
{
    /// <summary>
    /// Removes the specified item asynchronously.
    /// </summary>
    /// <param name="item">The item to remove.</param>
    /// <returns><c>true</c> when the item was found and removed; otherwise <c>false</c>.</returns>
    Task<bool> RemoveAsync(T item);
}
