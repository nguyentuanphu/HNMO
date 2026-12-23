// <copyright file="KeepTimeLimitedPackagesOffUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.PlugIns;

/// <summary>
/// The cash shop can deliver time-limited products now. This update makes sure that an existing server sells exactly
/// what it sold before: time-limited products which were marked for sale, but refused until now, are taken off sale.
/// The host turns them on in the admin panel (cash shop catalog).
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("6B1E0C7A-52D4-4F0B-9C3E-7A8D15F2E946")]
public class KeepTimeLimitedPackagesOffUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Time-limited cash shop products stay off";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Time-limited cash shop products can be sold now. On an existing server they stay off until the host turns them on in the cash shop catalog.";

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 22, 4, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.CashShopConfiguration is not { } configuration)
        {
            return ValueTask.CompletedTask;
        }

        foreach (var package in configuration.Packages.Where(p => p.IsForSale).ToList())
        {
            var timeLimited = package.Products.Where(p => p.Duration > TimeSpan.Zero).ToList();
            if (timeLimited.Count == 0)
            {
                continue;
            }

            if (package.IsBundle || timeLimited.Count == package.Products.Count)
            {
                // Nothing of it could be bought.
                package.IsForSale = false;
                continue;
            }

            // Only possible after the host edited it: some price options were sold, the time-limited ones refused.
            // These go into an own package which is off, so that the other options stay on sale.
            var offPackage = context.CreateNew<CashShopPackage>();
            offPackage.PackageSequence = configuration.Packages.Max(p => p.PackageSequence) + 1;
            offPackage.Name = package.Name;
            offPackage.Price = package.Price;
            offPackage.CoinType = package.CoinType;
            offPackage.IsGiftable = package.IsGiftable;
            offPackage.IsForSale = false;
            foreach (var product in timeLimited)
            {
                package.Products.Remove(product);
                offPackage.Products.Add(product);
            }

            configuration.Packages.Add(offPackage);
        }

        return ValueTask.CompletedTask;
    }
}
