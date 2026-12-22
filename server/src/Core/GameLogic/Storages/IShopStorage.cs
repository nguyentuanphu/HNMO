// <copyright file="IShopStorage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;

/// <summary>
/// The items which a character offers in its own store.
/// </summary>
public interface IShopStorage : IStorage
{
    /// <summary>Gets the lock which a sale holds, so that only one buyer is served at a time.</summary>
    SemaphoreSlim StoreLock { get; }

    /// <summary>Gets or sets a value indicating whether others can buy.</summary>
    bool StoreOpen { get; set; }
}
