// <copyright file="CashShopCompletePostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.CashShop;
using HNMO.GameServer.MessageHandler.CashShop;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Persistence;
using HNMO.Persistence.Initialization.Updates;

/// <summary>
/// Buys everything which the game shows in the cash shop, with the messages of the web game, and uses it. The values of
/// the messages come from the files which the game reads, so a difference to the server's catalog is found here.
/// </summary>
/// <remarks>Needs <c>HNMO_TEST_POSTGRES</c>.</remarks>
[TestFixture]
[NonParallelizable]
internal class CashShopCompletePostgreSqlTests : PlayerPostgreSqlTestBase
{
    private const int PackageCount = 197;
    private const int WaitingBoosts = 4;
    private const int HiddenPackage = 122;

    private readonly CashShopItemBuyRequestHandlerPlugIn _buyHandler = new();
    private readonly CashShopStorageItemConsumeRequestHandlerPlugIn _useHandler = new();
    private readonly CashShopActions _actions = new();

    /// <summary>Every package and price option can be bought, and each bought product can be used.</summary>
    /// <param name="isUpdated">Whether the server had the version before the time-limited products.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task EverythingShownCanBeBoughtAndUsedAsync(bool isUpdated)
    {
        using var configurationContext = this.ContextProvider.CreateNewContext(this.Configuration);
        if (isUpdated)
        {
            await new KeepTimeLimitedPackagesOffUpdatePlugIn().ApplyUpdateAsync(configurationContext, this.Configuration).ConfigureAwait(false);
            await new SellTimeLimitedPackagesUpdatePlugIn().ApplyUpdateAsync(configurationContext, this.Configuration).ConfigureAwait(false);
        }

        var (player, _, offered) = await this.OpenShopAsync("test1").ConfigureAwait(false);
        var requests = ReadRequestsOfTheGame();
        Assert.That(offered().Select(price => price.PackageSequence).Distinct(), Is.EquivalentTo(requests.Select(request => request.Package).Distinct()));
        Assert.That(requests.Select(request => request.Package).Distinct().Count(), Is.EqualTo(PackageCount));

        var view = Mock.Get(player.ViewPlugIns.GetPlugIn<ICashShopViewPlugIn>()!);
        CashShopBuyResult? bought = null;
        CashShopUseResult? used = null;
        view.Setup(v => v.ShowBuyResultAsync(It.IsAny<CashShopBuyResult>())).Callback((CashShopBuyResult result) => bought = result).Returns(ValueTask.CompletedTask);
        view.Setup(v => v.ShowUseResultAsync(It.IsAny<CashShopUseResult>())).Callback((CashShopUseResult result) => used = result).Returns(ValueTask.CompletedTask);
        var refused = new List<string>();
        var waiting = new List<string>();
        foreach (var request in requests)
        {
            await PrepareAsync(player).ConfigureAwait(false);
            bought = null;
            await this._buyHandler.HandlePacketAsync(player, request.ToPacket()).ConfigureAwait(false);
            if (bought != CashShopBuyResult.Success)
            {
                refused.Add($"{request}: {bought}");
                continue;
            }

            var index = 0;
            while (true)
            {
                var stored = await player.PersistenceContext.GetCashShopStorageItemsAsync(player.Account!.GetId()).ConfigureAwait(false);
                if (index >= stored.Count)
                {
                    break;
                }

                // A seal is for one kind of experience: a character at the master levels uses what the other one can't, and the other way around.
                used = null;
                foreach (var earnsMasterExperience in (bool[])[false, true])
                {
                    SetExperienceKind(player, earnsMasterExperience);
                    await this._useHandler.HandlePacketAsync(player, UsePacket(index, stored[index].PriceSequence)).ConfigureAwait(false);
                    if (used == CashShopUseResult.Success)
                    {
                        break;
                    }
                }

                if (used != CashShopUseResult.Success)
                {
                    waiting.Add($"{request} product {stored[index].ProductSequence}: {used}");
                    index++;
                }
            }

            foreach (var left in await player.PersistenceContext.GetCashShopStorageItemsAsync(player.Account!.GetId()).ConfigureAwait(false))
            {
                await player.PersistenceContext.DeleteAsync(left).ConfigureAwait(false);
            }

            Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        }

        Assert.That(refused, Is.Empty);

        // Four bundles hold two boosts of the same kind. Only one can work at a time, so the second one waits in the storage.
        Assert.That(waiting, Has.Count.EqualTo(WaitingBoosts), string.Join(Environment.NewLine, waiting));
        Assert.That(waiting, Has.All.Contains(nameof(CashShopUseResult.CannotUse)));
    }

    /// <summary>
    /// A seal for the other kind of experience isn't wasted: the player reads why, it stays in the storage, also after the
    /// next sign-in, and works when the character earns that kind of experience.
    /// </summary>
    /// <param name="login">The account.</param>
    /// <param name="itemNumber">The number of the seal in group 13.</param>
    /// <param name="isMasterSeal">Whether the seal raises the master experience.</param>
    [TestCase("test3", 93, true)]
    [TestCase("test4", 43, false)]
    public async Task ASealForTheOtherExperienceWaitsInTheStorageAsync(string login, int itemNumber, bool isMasterSeal)
    {
        var (player, _, _) = await this.OpenShopAsync(login).ConfigureAwait(false);
        await PrepareAsync(player).ConfigureAwait(false);
        var package = this.Configuration.CashShopConfiguration!.Packages.First(p => p is { IsBundle: false, IsForSale: true }
            && p.Products.All(product => product.ItemDefinition is { Group: 13 } definition && definition.Number == itemNumber && product.IsTimedBoost()));
        await this._buyHandler.HandlePacketAsync(player, ReadRequestsOfTheGame().First(request => request.Package == package.PackageSequence).ToPacket()).ConfigureAwait(false);
        Assert.That(await this.CountStoredAsync(player).ConfigureAwait(false), Is.EqualTo(1), "bought");

        SetExperienceKind(player, !isMasterSeal);
        var (refused, reason) = await this.UseFirstAsync(player).ConfigureAwait(false);

        Assert.That(refused, Is.EqualTo(CashShopUseResult.CannotUse));
        Assert.That(reason, Is.EqualTo(isMasterSeal ? PlayerMessage.BoostOnlyForMasterExperience : PlayerMessage.BoostOnlyForNormalExperience));
        Assert.That(player.MagicEffectList.GetActiveEffectsSnapshot(), Is.Empty);
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);

        var (later, _, _) = await this.OpenShopAsync(login).ConfigureAwait(false);
        Assert.That(await this.CountStoredAsync(later).ConfigureAwait(false), Is.EqualTo(1), "after the next sign-in");
        SetExperienceKind(later, isMasterSeal);
        var rate = isMasterSeal ? Stats.MasterExperienceRate : Stats.ExperienceRate;
        var rateBefore = later.Attributes![rate];
        var (used, _) = await this.UseFirstAsync(later).ConfigureAwait(false);

        Assert.That(used, Is.EqualTo(CashShopUseResult.Success));
        Assert.That(later.Attributes[rate], Is.GreaterThan(rateBefore));
        Assert.That(await this.CountStoredAsync(later).ConfigureAwait(false), Is.Zero);
    }

    /// <summary>The game isn't told about a package which the host took off sale, also while the shop is open.</summary>
    [Test]
    public async Task PackageWhichIsOffIsNotOfferedAsync()
    {
        var (player, confirm, offered) = await this.OpenShopAsync("test2").ConfigureAwait(false);
        var package = this.Configuration.CashShopConfiguration!.Packages.Single(p => p.PackageSequence == HiddenPackage);
        Assert.That(offered().Select(price => price.PackageSequence), Does.Contain(HiddenPackage));
        try
        {
            package.IsForSale = false;
            var request = ReadRequestsOfTheGame().First(r => r.Package == HiddenPackage);
            var coins = player.Account!.WCoinC;

            await this._buyHandler.HandlePacketAsync(player, request.ToPacket()).ConfigureAwait(false);

            Assert.That(player.Account.WCoinC, Is.EqualTo(coins));
            Assert.That(offered().Select(price => price.PackageSequence), Does.Not.Contain(HiddenPackage));

            confirm();
            package.IsForSale = true;
            await this._actions.OpenAsync(player).ConfigureAwait(false);
            Assert.That(offered().Select(price => price.PackageSequence), Does.Contain(HiddenPackage));
        }
        finally
        {
            package.IsForSale = true;
        }
    }

    /// <inheritdoc />
    protected override async Task CreateInitialDataAsync()
    {
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(this.ContextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
    }

    private static async Task PrepareAsync(Player player)
    {
        var account = player.Account!;
        account.WCoinC = account.WCoinP = account.GoblinPoints = 1_000_000;
        account.IsVaultExtended = false;
        account.UnlockedCharacterClasses.Clear();
        player.SelectedCharacter!.InventoryExtensions = 0;
        await player.MagicEffectList.ClearAllEffectsAsync().ConfigureAwait(false);
        foreach (var item in player.Inventory!.Items.ToList())
        {
            await player.Inventory.RemoveItemAsync(item).ConfigureAwait(false);
            await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
        }
    }

    /// <summary>Puts the character at the master levels of a master class, or below them.</summary>
    private static void SetExperienceKind(Player player, bool earnsMasterExperience)
    {
        var configuration = player.GameContext.Configuration;
        player.SelectedCharacter!.CharacterClass = configuration.CharacterClasses.First(c => c.IsMasterClass == earnsMasterExperience);
        player.Attributes![Stats.Level] = earnsMasterExperience ? configuration.MaximumLevel : 1;
        Assert.That(player.TryGetExperienceKind(out var isMaster) && isMaster == earnsMasterExperience, Is.True);
    }

    private static Memory<byte> UsePacket(int index, int priceSequence)
    {
        var packet = new byte[CashShopStorageItemConsumeRequest.Length];
        _ = new CashShopStorageItemConsumeRequest(packet) { BaseItemCode = (uint)index, MainItemCode = (uint)priceSequence };
        return packet;
    }

    /// <summary>What the web game sends for each package and option (cashShop.ts: singleOption, buyOptions, confirmBuy).</summary>
    private static List<Request> ReadRequestsOfTheGame()
    {
        static int Number(string text) => int.Parse(text, CultureInfo.InvariantCulture);
        var products = ReadScript("IBSProduct.txt").ToList();
        var requests = new List<Request>();
        foreach (var package in ReadScript("IBSPackage.txt").DistinctBy(fields => fields[2]))
        {
            var sequence = Number(package[2]);
            var coin = (uint)Number(package[25]);
            if (Number(package[22]) == 1)
            {
                requests.Add(new(sequence, 0, (ushort)Number(package[20]), coin));
                continue;
            }

            var product = package[19].Split('|')[0];
            foreach (var price in package[23].Split('|', StringSplitOptions.RemoveEmptyEntries))
            {
                requests.Add(new(sequence, Number(price), (ushort)Number(products.First(row => row[0] == product && row[6] == price)[13]), coin));
            }
        }

        return requests;
    }

    private static IEnumerable<string[]> ReadScript(string fileName)
    {
        using var stream = typeof(CashShopProductDelivery).Assembly.GetManifestResourceStream($"HNMO.GameLogic.CashShop.{fileName}")!;
        using var reader = new StreamReader(stream, Encoding.Latin1);
        return reader.ReadToEnd().Split('\n').Where(line => !string.IsNullOrWhiteSpace(line)).Select(line => line.Split('@')).ToList();
    }

    private async Task<int> CountStoredAsync(Player player)
        => (await player.PersistenceContext.GetCashShopStorageItemsAsync(player.Account!.GetId()).ConfigureAwait(false)).Count;

    private async Task<(CashShopUseResult? Result, string? Message)> UseFirstAsync(Player player)
    {
        CashShopUseResult? result = null;
        string? message = null;
        Mock.Get(player.ViewPlugIns.GetPlugIn<ICashShopViewPlugIn>()!)
            .Setup(v => v.ShowUseResultAsync(It.IsAny<CashShopUseResult>())).Callback((CashShopUseResult shown) => result = shown).Returns(ValueTask.CompletedTask);
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Setup(v => v.ShowMessageAsync(It.IsAny<string>(), It.IsAny<MessageType>())).Callback((string text, MessageType _) => message = text).Returns(ValueTask.CompletedTask);
        var stored = await player.PersistenceContext.GetCashShopStorageItemsAsync(player.Account!.GetId()).ConfigureAwait(false);
        await this._useHandler.HandlePacketAsync(player, UsePacket(0, stored[0].PriceSequence)).ConfigureAwait(false);
        return (result, message);
    }

    private async Task<(Player Player, Action Confirm, Func<IReadOnlyList<CashShopPrice>> Offered)> OpenShopAsync(string login)
    {
        var player = await this.LoadAsync(login).ConfigureAwait(false);
        player.GameContext.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn { Configuration = new CashShopSettings() }, true);
        player.CurrentMap ??= await player.GameContext.GetMapAsync((ushort)player.SelectedCharacter!.CurrentMap!.Number).ConfigureAwait(false);
        player.CurrentMap!.Terrain.SafezoneMap[player.Position.X, player.Position.Y] = true;
        player.IsAlive = true;
        var lists = new List<(uint Number, IReadOnlyList<CashShopPrice> Prices)>();
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowCashShopPricesPlugIn>()!)
            .Setup(v => v.ShowPricesAsync(It.IsAny<uint>(), It.IsAny<IReadOnlyList<CashShopPrice>>()))
            .Callback((uint number, IReadOnlyList<CashShopPrice> prices) => lists.Add((number, prices)))
            .Returns(ValueTask.CompletedTask);
        await this._actions.OpenAsync(player).ConfigureAwait(false);
        this._actions.ConfirmPrices(player, lists[^1].Number);
        return (player, () => this._actions.ConfirmPrices(player, lists[^1].Number), () => lists[^1].Prices);
    }

    private sealed record Request(int Package, int Price, ushort Item, uint Coin)
    {
        public Memory<byte> ToPacket()
        {
            var packet = new byte[CashShopItemBuyRequest.Length];
            _ = new CashShopItemBuyRequest(packet)
            {
                PackageMainIndex = (uint)this.Package,
                ProductMainIndex = (uint)this.Price,
                ItemIndex = this.Item,
                CoinIndex = this.Coin,
            };
            return packet;
        }
    }
}
