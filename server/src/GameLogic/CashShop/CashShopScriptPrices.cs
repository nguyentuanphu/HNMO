// <copyright file="CashShopScriptPrices.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Globalization;
using System.IO;
using System.Text;

/// <summary>
/// The prices of the script file of the game (IBSPackage.txt and IBSProduct.txt). A game which didn't get the prices
/// of the server shows these.
/// </summary>
internal static class CashShopScriptPrices
{
    private const short SaleZone = 512;
    private const short Year = 2012;
    private const short YearId = 84;

    private static readonly Lazy<Dictionary<(int PackageSequence, int PriceSequence), int>> Prices = new(Load);

    /// <summary>
    /// Tries to get the price which the script shows.
    /// </summary>
    /// <param name="configuration">The configuration, which tells the version of the script.</param>
    /// <param name="packageSequence">The package sequence number.</param>
    /// <param name="priceSequence">The price sequence number which the game sent; 0, if the package has only one price.</param>
    /// <param name="price">The price of the script.</param>
    /// <returns><c>true</c>, if the price is known. It isn't for the host's own version of the script.</returns>
    public static bool TryGet(CashShopConfiguration configuration, int packageSequence, int priceSequence, out int price)
    {
        price = 0;
        return configuration is { ScriptSaleZone: SaleZone, ScriptYear: Year, ScriptYearId: YearId }
               && Prices.Value.TryGetValue((packageSequence, priceSequence), out price);
    }

    private static Dictionary<(int PackageSequence, int PriceSequence), int> Load()
    {
        var options = new Dictionary<(string Product, string PriceSequence), int>();
        foreach (var fields in ReadLines("IBSProduct.txt"))
        {
            options.TryAdd((fields[0], fields[6]), Number(fields[5]));
        }

        var result = new Dictionary<(int, int), int>();
        foreach (var fields in ReadLines("IBSPackage.txt"))
        {
            // Of several lines with the same number, the games take the first one.
            var package = Number(fields[2]);
            if (!result.TryAdd((package, 0), Number(fields[5])))
            {
                continue;
            }

            var product = fields[19].Split('|')[0];
            foreach (var priceSequence in fields[23].Split('|', StringSplitOptions.RemoveEmptyEntries))
            {
                if (options.TryGetValue((product, priceSequence), out var price))
                {
                    result.TryAdd((package, Number(priceSequence)), price);
                }
            }
        }

        return result;
    }

    private static int Number(string text) => int.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture);

    private static IEnumerable<string[]> ReadLines(string fileName)
    {
        using var stream = typeof(CashShopScriptPrices).Assembly.GetManifestResourceStream($"HNMO.GameLogic.CashShop.{fileName}")
                           ?? throw new InvalidOperationException($"The resource {fileName} is missing.");
        using var reader = new StreamReader(stream, Encoding.Latin1);
        while (reader.ReadLine() is { } line)
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                yield return line.Split('@');
            }
        }
    }
}
