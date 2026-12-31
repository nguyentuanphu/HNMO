// <copyright file="ShowCashShopPricesExtendedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CashShop;

using System.Runtime.InteropServices;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Views.CashShop;
using HNMO.GameServer.MessageHandler.CashShop;
using HNMO.Network;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// The extended implementation of the <see cref="IShowCashShopPricesPlugIn"/> which is forwarding everything to the game client with specific data packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowCashShopPricesExtendedPlugIn_Name), Description = nameof(PlugInResources.ShowCashShopPricesExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("A94F27E1-58CB-4D36-8B7E-13C60E9D2F75")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class ShowCashShopPricesExtendedPlugIn : IShowCashShopPricesPlugIn
{
    /// <summary>
    /// The number of prices in one message. More are sent in several messages.
    /// </summary>
    internal const int PricesPerMessage = 200;

    private readonly RemotePlayer _player;

    /// <summary>
    /// Initializes a new instance of the <see cref="ShowCashShopPricesExtendedPlugIn"/> class.
    /// </summary>
    /// <param name="player">The player.</param>
    public ShowCashShopPricesExtendedPlugIn(RemotePlayer player) => this._player = player;

    /// <inheritdoc />
    public async ValueTask ShowPricesAsync(uint listNumber, IReadOnlyList<CashShopPrice> prices)
    {
        // A list which can't be counted in the message isn't sent: the client keeps the prices of its script.
        if (this._player.Connection is not { } connection || prices.Count > ushort.MaxValue)
        {
            return;
        }

        // An empty list is sent too: it tells the game that nothing is for sale.
        for (var first = 0; first == 0 || first < prices.Count; first += PricesPerMessage)
        {
            var firstIndex = first;
            var count = Math.Min(PricesPerMessage, prices.Count - firstIndex);

            int Write()
            {
                var size = CashShopPricesExtendedRef.GetRequiredSize(count);
                var packet = new CashShopPricesExtendedRef(connection.Output.GetSpan(size)[..size])
                {
                    ListNumber = listNumber,
                    TotalCount = (ushort)prices.Count,
                    FirstIndex = (ushort)firstIndex,
                    Count = (ushort)count,
                };

                for (var i = 0; i < count; i++)
                {
                    var price = prices[firstIndex + i];
                    var entry = packet[i];
                    entry.PackageSequence = (uint)price.PackageSequence;
                    entry.PriceSequence = (uint)price.PriceSequence;
                    entry.Price = (uint)price.Price;
                    entry.CoinIndex = price.CoinType.ToScriptCashType();
                }

                return size;
            }

            await connection.SendAsync(Write).ConfigureAwait(false);
        }
    }
}
