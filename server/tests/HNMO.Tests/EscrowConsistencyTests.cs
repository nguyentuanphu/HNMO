// <copyright file="EscrowConsistencyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.Json;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.Views;
using HNMO.Persistence;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Escrow keeps its contracts in a store of its own, apart from the player's bag and Zen in the database:
/// a contract whose seller couldn't be saved is withdrawn and everything goes back, and the Zen and items of an owed
/// delivery are given once, with a receipt saved together with the bag.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class EscrowConsistencyTests
{
    private readonly List<string> _states = [];

    private string _file = null!;

    /// <summary>Uses a store file of its own.</summary>
    [SetUp]
    public void SetUp()
    {
        this._states.Clear();
        this._file = Path.Combine(Path.GetTempPath(), $"hnmo-escrow-consistency-{Guid.NewGuid():N}.json");
    }

    /// <summary>Deletes the store file.</summary>
    [TearDown]
    public void TearDown()
    {
        if (File.Exists(this._file))
        {
            File.Delete(this._file);
        }
    }

    /// <summary>
    /// The seller's save after creating a contract fails: the contract is withdrawn and the Zen comes back, so the
    /// database (which still has the Zen) and the escrow store never both hold it.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AContractWhoseSellerCouldNotBeSavedIsWithdrawnAsync()
    {
        var (plugIn, player) = await this.CreateAsync("escrow-seller").ConfigureAwait(false);
        player.Money = 5_000;
        var saveFails = true;
        CashShopActionsTest.SaveFailingContext.Install(player, () => saveFails);

        var request = JsonSerializer.Serialize(new { escrowedZen = 1_000, priceCurrency = "WCoinC", priceAmount = 10, deadlineHours = 24 });
        await plugIn.HandlePacketAsync(player, 1, request).ConfigureAwait(false);
        saveFails = false;

        Assert.That(this._states, Has.Some.Contains("nothing was placed in escrow"), "the seller is told");
        Assert.That(player.Money, Is.EqualTo(5_000), "the Zen is back in the bag");
        var contracts = plugIn.GetEngine().Store.Read(d => d.Contracts.Count(c => c.SellerLogin == "escrow-seller"));
        Assert.That(contracts, Is.Zero, "no contract holds the Zen");
    }

    /// <summary>A contract whose seller was saved stays, and the Zen stays in it.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AContractWhoseSellerWasSavedStaysAsync()
    {
        var (plugIn, player) = await this.CreateAsync("escrow-seller-ok").ConfigureAwait(false);
        player.Money = 5_000;

        var request = JsonSerializer.Serialize(new { escrowedZen = 1_000, priceCurrency = "WCoinC", priceAmount = 10, deadlineHours = 24 });
        await plugIn.HandlePacketAsync(player, 1, request).ConfigureAwait(false);

        Assert.That(player.Money, Is.EqualTo(4_000), string.Join(" | ", this._states));
        Assert.That(plugIn.GetEngine().Store.Read(d => d.Contracts.Count(c => c.SellerLogin == "escrow-seller-ok" && c.EscrowedZen == 1_000)), Is.EqualTo(1));
    }

    /// <summary>
    /// An owed delivery is claimed, and the escrow store still has it afterwards (a stop came before it was taken out, or
    /// the claim ran twice): the second claim gives no Zen again, because the receipt of the first one was saved with it.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnOwedDeliveryIsGivenOnceAsync()
    {
        var (plugIn, player) = await this.CreateAsync("escrow-buyer").ConfigureAwait(false);
        player.Money = 0;
        var delivery = new EscrowOwedDelivery { RecipientLogin = "escrow-buyer", ContractId = "C-TEST", ReasonEn = "test", ReasonVi = "thử", Zen = 1_000 };
        string Snapshot() => JsonSerializer.Serialize(delivery);
        var stored = Snapshot();
        void PutBack() => plugIn.GetEngine().Store.Mutate(d =>
        {
            d.OwedDeliveries.RemoveAll(o => o.DeliveryId == delivery.DeliveryId);
            d.OwedDeliveries.Add(JsonSerializer.Deserialize<EscrowOwedDelivery>(stored)!);
            return (true, true);
        });

        PutBack();
        await plugIn.HandlePacketAsync(player, 4, "{}").ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(1_000), "the first claim gives the Zen");

        PutBack();
        await plugIn.HandlePacketAsync(player, 4, "{}").ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(1_000), "the same delivery gives nothing again");
        Assert.That(plugIn.GetEngine().PeekOwedDeliveries("escrow-buyer"), Is.Empty, "and leaves the escrow store");

        var receipts = (await player.PersistenceContext.GetPendingAssetOperationsAsync(player.Account!.GetId()).ConfigureAwait(false)).Count;
        Assert.That(receipts, Is.Zero, "the receipt isn't a waiting row");
    }

    /// <summary>The save of a claim fails: the Zen leaves the bag again and the delivery keeps waiting.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AClaimWhichCouldNotBeSavedKeepsTheDeliveryAsync()
    {
        var (plugIn, player) = await this.CreateAsync("escrow-buyer-fail").ConfigureAwait(false);
        player.Money = 0;
        plugIn.GetEngine().Store.Mutate(d =>
        {
            d.OwedDeliveries.Add(new EscrowOwedDelivery { RecipientLogin = "escrow-buyer-fail", ContractId = "C-FAIL", ReasonEn = "test", ReasonVi = "thử", Zen = 1_000 });
            return (true, true);
        });
        var saveFails = true;
        CashShopActionsTest.SaveFailingContext.Install(player, () => saveFails);

        await plugIn.HandlePacketAsync(player, 4, "{}").ConfigureAwait(false);
        saveFails = false;

        Assert.That(player.Money, Is.Zero, "nothing is kept which wasn't saved");
        Assert.That(plugIn.GetEngine().PeekOwedDeliveries("escrow-buyer-fail"), Has.Count.EqualTo(1), "the delivery keeps waiting");
    }

    private async Task<(EscrowContractsPlugIn PlugIn, Player Player)> CreateAsync(string login)
    {
        var context = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.SelectedCharacter!.Name = login + "-char";
        player.Account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = login, RegistrationDate = DateTime.UtcNow.AddYears(-1) };
        Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoEscrowViewPlugIn>()!)
            .Setup(v => v.ShowEscrowAsync(It.IsAny<string>(), It.IsAny<bool>()))
            .Callback<string, bool>((json, _) => this._states.Add(json))
            .Returns(ValueTask.CompletedTask);
        var plugIn = new EscrowContractsPlugIn
        {
            Configuration = new EscrowConfiguration
            {
                Enabled = true,
                FileName = this._file,
                MinAccountAgeDays = 0,
                RequireSecondPassword = false,
            },
        };
        return (plugIn, player);
    }
}
