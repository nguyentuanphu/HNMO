// <copyright file="SellTimeLimitedPackagesUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CashShop;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.PlugIns;

/// <summary>
/// This update puts the time-limited packages of the cash shop on sale, which <see cref="KeepTimeLimitedPackagesOffUpdatePlugIn"/>
/// kept off on an existing server, so that it sells the same packages as a new one.
/// </summary>
/// <remarks>
/// A host who put one of them on sale since then has chosen what to sell, so nothing is changed there.
/// </remarks>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("3D7A91C5-0E4B-4F62-8B1D-C6F25E9A7083")]
public class SellTimeLimitedPackagesUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Time-limited cash shop products on sale";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Puts the seals, scrolls, pets, rings and other time-limited packages of the cash shop on sale, as on a new server. If you already put one of them on sale, your choice stays as it is.";

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public override IEnumerable<UpdateDependency> DependsOn =>
    [
        typeof(KeepTimeLimitedPackagesOffUpdatePlugIn).GUID,
        typeof(AddCashShopCharmsUpdatePlugIn).GUID,
        typeof(RemoveGoldChannelPackagesUpdatePlugIn).GUID,
        typeof(AddGladiatorsHonorUpdatePlugIn).GUID,
    ];

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.CashShopConfiguration is not { } configuration
            || !CashShopInitializer.UsesClientScript(configuration))
        {
            return ValueTask.CompletedTask;
        }

        var timeLimited = configuration.Packages.Where(package => package.Products.Any(product => product.Duration > TimeSpan.Zero)).ToList();
        if (timeLimited.Any(package => package.IsForSale))
        {
            return ValueTask.CompletedTask;
        }

        foreach (var package in timeLimited.Where(package => package.Products.All(product => product.CanBeDelivered()) && HasPrice(package)))
        {
            package.IsForSale = true;
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>A price of 0 may be a host's preparation, so such a package isn't given away.</summary>
    private static bool HasPrice(CashShopPackage package) =>
        package.IsBundle ? package.Price > 0 : package.Products.All(product => product.Price > 0);
}
