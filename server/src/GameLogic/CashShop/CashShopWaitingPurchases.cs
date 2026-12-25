// <copyright file="CashShopWaitingPurchases.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Threading;
using HNMO.Persistence;

/// <summary>
/// Saves the content of purchases which were made before the content was saved with every purchase, and which
/// still wait in the storage of a player.
/// </summary>
public static class CashShopWaitingPurchases
{
    /// <summary>
    /// Saves the current content of the products with all waiting storage items which don't have one yet. Items
    /// whose product isn't in the catalog stay as they are.
    /// </summary>
    /// <remarks>It never throws because of a failure, so it can't keep a server from starting.</remarks>
    /// <param name="contextProvider">The persistence context provider.</param>
    /// <param name="gameConfiguration">The game configuration.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of storage items which were changed.</returns>
    public static async ValueTask<int> SaveContentsAsync(IPersistenceContextProvider contextProvider, GameConfiguration gameConfiguration, ILogger logger, CancellationToken cancellationToken = default)
    {
        if (gameConfiguration.CashShopConfiguration is not { } configuration)
        {
            return 0;
        }

        try
        {
            using var context = contextProvider.CreateNewTypedContext(typeof(CashShopStorageItem), false, gameConfiguration);
            var count = 0;
            var missing = 0;
            foreach (var storageItem in await context.GetAsync<CashShopStorageItem>(cancellationToken).ConfigureAwait(false))
            {
                if (CashShopBoughtProduct.Read(storageItem) is not null)
                {
                    continue;
                }

                if (CashShopBoughtProduct.FindInCatalog(storageItem, configuration) is not { ItemDefinition: not null } product)
                {
                    missing++;
                    continue;
                }

                CashShopBoughtProduct.Attach(storageItem, product);
                count++;
            }

            if (count > 0)
            {
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                logger.LogInformation("Cash shop: saved the content of {count} earlier purchases which still wait in a storage.", count);
            }

            if (missing > 0)
            {
                logger.LogWarning("Cash shop: {missing} waiting purchases have no product in the catalog, so players can't use them.", missing);
            }

            return count;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Cash shop: couldn't save the content of earlier purchases. They follow the current catalog until the next start.");
            return 0;
        }
    }
}
