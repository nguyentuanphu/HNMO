// <copyright file="CashShopPriceState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

/// <summary>
/// Which prices the game of a player shows.
/// </summary>
/// <remarks>
/// The game confirms each list of prices when it shows it. Only then a purchase is made for these prices. A purchase
/// which was sent before that is still compared with the list which was shown at that time.
/// </remarks>
internal sealed class CashShopPriceState
{
    /// <summary>
    /// The number of lists which may be on their way to the game at the same time.
    /// </summary>
    private const int MaximumSentLists = 4;

    private readonly List<(uint Number, CashShopShownCatalog Catalog)> _sentLists = [];
    private CashShopShownCatalog _opened;
    private CashShopShownCatalog? _shown;
    private uint _lastNumber;

    /// <summary>
    /// Initializes a new instance of the <see cref="CashShopPriceState"/> class.
    /// </summary>
    /// <param name="configuration">The catalog when the player opened the shop.</param>
    public CashShopPriceState(CashShopConfiguration configuration)
    {
        this._opened = new CashShopShownCatalog(configuration);
    }

    /// <summary>
    /// Gets a value indicating whether the game shows the prices of the server. Otherwise, it shows the ones of its script.
    /// </summary>
    public bool ShowsServerPrices => this._shown is not null;

    /// <summary>
    /// Remembers the catalog when the player opens the shop again.
    /// </summary>
    /// <param name="configuration">The catalog.</param>
    public void Open(CashShopConfiguration configuration) => this._opened = new CashShopShownCatalog(configuration);

    /// <summary>
    /// Determines whether the package is still the same as the one which the game shows.
    /// </summary>
    /// <param name="package">The package.</param>
    /// <returns><c>true</c>, if it's unchanged.</returns>
    public bool IsUnchanged(CashShopPackage package) => (this._shown ?? this._opened).IsUnchanged(package);

    /// <summary>
    /// Begins to send the current prices, if the game doesn't show them yet.
    /// </summary>
    /// <param name="configuration">The catalog.</param>
    /// <param name="listNumber">The number of the new list.</param>
    /// <returns><c>true</c>, if the prices must be sent.</returns>
    public bool TryBeginList(CashShopConfiguration configuration, out uint listNumber)
    {
        listNumber = 0;
        var catalog = new CashShopShownCatalog(configuration);
        if (this._sentLists.Count >= MaximumSentLists
            || (this._sentLists.Count == 0 && this._shown is { } shown && shown.IsSameAs(catalog)))
        {
            return false;
        }

        listNumber = ++this._lastNumber;
        this._sentLists.Add((listNumber, catalog));
        return true;
    }

    /// <summary>
    /// The game shows the prices of a list.
    /// </summary>
    /// <param name="listNumber">The number of the list.</param>
    public void Confirm(uint listNumber)
    {
        var index = this._sentLists.FindIndex(list => list.Number == listNumber);
        if (index < 0)
        {
            return;
        }

        this._shown = this._sentLists[index].Catalog;
        this._sentLists.RemoveRange(0, index + 1);
    }
}
