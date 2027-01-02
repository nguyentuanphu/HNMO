// <copyright file="CashShopPackageExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

/// <summary>
/// Sale window state of a <see cref="CashShopPackage"/> at a given UTC instant.
/// </summary>
public enum CashShopSaleWindowState
{
    /// <summary>Both start and end are empty: always on sale when <see cref="CashShopPackage.IsForSale"/> is enabled.</summary>
    Always,

    /// <summary>Start is in the future.</summary>
    NotStarted,

    /// <summary>At least one bound is set and the current time is inside <c>[SaleStartUtc, SaleEndUtc)</c>.</summary>
    Active,

    /// <summary>End is at or before the current time.</summary>
    Ended,

    /// <summary>Both bounds are set and <see cref="CashShopPackage.SaleEndUtc"/> is at or before <see cref="CashShopPackage.SaleStartUtc"/>.</summary>
    Invalid,
}

/// <summary>
/// Helper methods for timed cash shop package sale windows.
/// </summary>
public static class CashShopPackageExtensions
{
    /// <summary>
    /// Determines whether the sale window is valid (empty bounds are valid; when both are set, end must be strictly after start).
    /// </summary>
    /// <param name="package">The package.</param>
    /// <returns><c>true</c> if valid; otherwise, <c>false</c>.</returns>
    public static bool HasValidSaleWindow(this CashShopPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        if (package.SaleStartUtc is { } start && package.SaleEndUtc is { } end)
        {
            return end > start;
        }

        return true;
    }

    /// <summary>
    /// Gets the state of the package's timed sale window at <paramref name="utcNow"/>.
    /// </summary>
    /// <param name="package">The package.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns>The <see cref="CashShopSaleWindowState"/>.</returns>
    public static CashShopSaleWindowState GetSaleWindowState(this CashShopPackage package, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(package);
        if (!package.HasValidSaleWindow())
        {
            return CashShopSaleWindowState.Invalid;
        }

        var hasStart = package.SaleStartUtc.HasValue;
        var hasEnd = package.SaleEndUtc.HasValue;
        if (!hasStart && !hasEnd)
        {
            return CashShopSaleWindowState.Always;
        }

        var now = EnsureUtc(utcNow);
        if (package.SaleStartUtc is { } start && now < EnsureUtc(start))
        {
            return CashShopSaleWindowState.NotStarted;
        }

        if (package.SaleEndUtc is { } end && now >= EnsureUtc(end))
        {
            return CashShopSaleWindowState.Ended;
        }

        return CashShopSaleWindowState.Active;
    }

    /// <summary>
    /// Determines whether the package is inside its timed sale window at <paramref name="utcNow"/>.
    /// </summary>
    /// <param name="package">The package.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns><c>true</c> if currently allowed by the schedule; otherwise, <c>false</c>.</returns>
    public static bool IsWithinSaleWindow(this CashShopPackage package, DateTime utcNow)
    {
        var state = package.GetSaleWindowState(utcNow);
        return state is CashShopSaleWindowState.Always or CashShopSaleWindowState.Active;
    }

    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };
}
