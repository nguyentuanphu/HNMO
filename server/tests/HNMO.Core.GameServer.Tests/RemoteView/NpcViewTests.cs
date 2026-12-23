// <copyright file="NpcViewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Items.ItemRegistration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ItemRegistration;
using HNMO.GameLogic.Views.NPC;
using HNMO.Network.Packets.ServerToClient;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the views of NPCs.</summary>
[TestFixture]
internal class NpcViewTests : ItemViewTestBase
{
    /// <summary>The windows have other numbers in the packet, and some are no windows there.</summary>
    /// <param name="window">The window.</param>
    /// <param name="expected">The expected number; <c>null</c> if nothing is sent.</param>
    [TestCase(NpcWindow.Undefined, null)]
    [TestCase(NpcWindow.Merchant, 0)]
    [TestCase(NpcWindow.Merchant1, 1)]
    [TestCase(NpcWindow.Storage, null)]
    [TestCase(NpcWindow.VaultStorage, 2)]
    [TestCase(NpcWindow.ChaosMachine, 3)]
    [TestCase(NpcWindow.DevilSquare, 4)]
    [TestCase(NpcWindow.BloodCastle, 6)]
    [TestCase(NpcWindow.PetTrainer, 7)]
    [TestCase(NpcWindow.Lahap, 9)]
    [TestCase(NpcWindow.CastleSeniorNPC, 12)]
    [TestCase(NpcWindow.CastleSiegeGuardsman, 13)]
    [TestCase(NpcWindow.ElphisRefinery, 17)]
    [TestCase(NpcWindow.RefineStoneMaking, 18)]
    [TestCase(NpcWindow.RemoveJohOption, 19)]
    [TestCase(NpcWindow.IllusionTemple, 20)]
    [TestCase(NpcWindow.ChaosCardCombination, 21)]
    [TestCase(NpcWindow.CherryBlossomBranchesAssembly, 22)]
    [TestCase(NpcWindow.SeedMaster, 23)]
    [TestCase(NpcWindow.SeedResearcher, 24)]
    [TestCase(NpcWindow.StatReInitializer, 25)]
    [TestCase(NpcWindow.DelgadoLuckyCoinRegistration, 32)]
    [TestCase(NpcWindow.DoorkeeperTitusDuelWatch, 33)]
    [TestCase(NpcWindow.LugardDoppelgangerEntry, 35)]
    [TestCase(NpcWindow.JerintGaionEvententry, 36)]
    [TestCase(NpcWindow.JuliaWarpMarketServer, 37)]
    [TestCase(NpcWindow.CombineLuckyItem, 38)]
    [TestCase(NpcWindow.GuildMaster, null)]
    [TestCase(NpcWindow.LegacyQuest, null)]
    [TestCase(NpcWindow.CastleSiegeGateNpc, null)]
    [TestCase(NpcWindow.CastleSiegeLeverNpc, null)]
    public async Task WindowAsync(NpcWindow window, int? expected)
    {
        var packets = await this.ShowAsync<IOpenNpcWindowPlugIn>(x => x.OpenNpcWindowAsync(window)).ConfigureAwait(false);
        Assert.That(packets, Is.EqualTo(expected is { } number ? new[] { new byte[] { 0xC3, 11, 0x30, (byte)number, 0, 0, 0, 0, 0, 0, 0 } } : []));
    }

    /// <summary>A dialog tells the number of the NPC.</summary>
    [Test]
    public async Task DialogAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        Assert.That(await this.TalkAsync(NpcWindow.NpcDialog, 0x0102).ConfigureAwait(false), Is.EqualTo(new[] { Hex("C3 0C F9 01 02 01 00 00 00 00 00 00") }));
    }

    /// <summary>Only old clients are told that the chaos machine is closed.</summary>
    /// <param name="version">The version of the client.</param>
    /// <param name="isKnown">Whether it's told.</param>
    [TestCase("0.75", true)]
    [TestCase("0.97", true)]
    [TestCase("6.3", false)]
    [TestCase("106.3", false)]
    public async Task ClosedAsync(string version, bool isKnown)
    {
        this.Player.ClientVersion = Version(version);
        Assert.That(this.Player.ViewPlugIns.GetPlugIn<INpcDialogClosedPlugIn>(), isKnown ? Is.Not.Null : Is.Null);
        if (isKnown)
        {
            Assert.That(await this.ShowOneAsync<INpcDialogClosedPlugIn>(x => x.DialogClosedAsync(new Model.MonsterDefinition { NpcWindow = NpcWindow.ChaosMachine })).ConfigureAwait(false), Is.EqualTo(Hex("C1 03 87")));
            Assert.That(await this.ShowAsync<INpcDialogClosedPlugIn>(x => x.DialogClosedAsync(new Model.MonsterDefinition { NpcWindow = NpcWindow.Merchant })).ConfigureAwait(false), Is.Empty);
        }
    }

    /// <summary>Extended clients see what a craft would be.</summary>
    [Test]
    public async Task PreviewAsync()
    {
        Assert.That(this.Player.ViewPlugIns.GetPlugIn<IShowItemCraftingPreviewPlugIn>(), Is.Null);
        this.Player.ClientVersion = Extended;
        var crafting = new Model.ItemCrafting { Number = 7 };
        ItemCraftingPreviewExtendedRef packet = await this.ShowOneAsync<IShowItemCraftingPreviewPlugIn>(x => x.ShowCraftingPreviewAsync(crafting, 60, 0x01020304)).ConfigureAwait(false);
        Assert.That((packet.Header.Code, packet.Header.Length, packet.MixType, packet.SuccessRate, packet.Price), Is.EqualTo(((byte)0x88, (byte)12, (byte)7, (byte)60, 0x01020304u)));
        Assert.That(await this.ShowOneAsync<IShowItemCraftingPreviewPlugIn>(x => x.ShowCraftingPreviewAsync(null, 0, -1)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC1, 12, 0x88, .. new byte[9]]));
    }

    /// <summary>The results of crafts have other numbers in the packet.</summary>
    /// <param name="result">The result.</param>
    /// <param name="expected">The expected number.</param>
    [TestCase(CraftingResult.Failed, 0)]
    [TestCase(CraftingResult.Success, 1)]
    [TestCase(CraftingResult.NotEnoughMoney, 2)]
    [TestCase(CraftingResult.TooManyItems, 3)]
    [TestCase(CraftingResult.CharacterLevelTooLow, 4)]
    [TestCase(CraftingResult.LackingMixItems, 6)]
    [TestCase(CraftingResult.IncorrectMixItems, 7)]
    [TestCase(CraftingResult.InvalidItemLevel, 8)]
    [TestCase(CraftingResult.CharacterClassTooLow, 9)]
    [TestCase(CraftingResult.IncorrectBloodCastleItems, 10)]
    [TestCase(CraftingResult.NotEnoughMoneyForBloodCastle, 11)]
    public async Task CraftWithoutItemAsync(CraftingResult result, int expected)
        => Assert.That(await this.ShowOneAsync<IShowItemCraftingResultPlugIn>(x => x.ShowResultAsync(result, null)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC1, 16, 0x86, (byte)expected, .. new byte[12]]));

    /// <summary>PARITY-QUIRK-01: an extended client always gets 15 bytes for the item.</summary>
    /// <param name="version">The version of the client.</param>
    /// <param name="item">The bytes of the item.</param>
    /// <param name="zeros">The number of zeros behind it.</param>
    [TestCase("6.3", SmallJewel, 0)]
    [TestCase("106.3", ExtendedJewel, 10)]
    public async Task CraftedItemAsync(string version, string item, int zeros)
    {
        this.Player.ClientVersion = Version(version);
        var data = Hex(item).Concat(new byte[zeros]).ToArray();
        Assert.That(await this.ShowOneAsync<IShowItemCraftingResultPlugIn>(x => x.ShowResultAsync(CraftingResult.Success, this.Jewel(0))).ConfigureAwait(false), Is.EqualTo((byte[])[0xC1, (byte)(data.Length + 4), 0x86, 1, .. data]));
    }

    /// <summary>The items of a merchant or of the chaos machine keep their order.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="expected">The expected number.</param>
    [TestCase(StoreKind.Normal, 0)]
    [TestCase(StoreKind.ChaosMachine, 3)]
    [TestCase(StoreKind.ResurrectionFailed, 5)]
    public async Task StoreAsync(StoreKind kind, int expected)
    {
        this.Player.ClientVersion = Extended;
        Assert.That(await this.ShowOneAsync<IShowMerchantStoreItemListPlugIn>(x => x.ShowMerchantStoreItemListAsync([this.Jewel(8), this.Sword(2)], kind)).ConfigureAwait(false), Is.EqualTo(Hex($"C2 00 12 31 {expected:X2} 02 08 {ExtendedJewel} 02 {ExtendedSword}")));
        Assert.That(await this.ShowOneAsync<IShowMerchantStoreItemListPlugIn>(x => x.ShowMerchantStoreItemListAsync([], kind)).ConfigureAwait(false), Is.EqualTo(Hex($"C2 00 06 31 {expected:X2} 00")));
    }

    /// <summary>Somebody says something.</summary>
    [Test]
    public async Task MessageAsync()
    {
        Assert.That(await this.ShowOneAsync<IShowMessageOfObjectPlugIn>(x => x.ShowMessageOfObjectAsync("Hi", Killed(0x0102, 0, 0, this.Player))).ConfigureAwait(false), Is.EqualTo(Hex("C1 08 01 01 02 48 69 00")));
        Assert.That(await this.ShowOneAsync<IShowMessageOfObjectPlugIn>(x => x.ShowMessageOfObjectAsync("Hi", this.Player)).ConfigureAwait(false), Is.EqualTo(Hex("C1 08 01 02 00 48 69 00")));
        Assert.That(await this.ShowOneAsync<IShowMessageOfObjectPlugIn>(x => x.ShowMessageOfObjectAsync(new string('a', 249), this.Player)).ConfigureAwait(false), Has.Length.EqualTo(255));
    }

    /// <summary>The archer counts the given items and the ones which are left.</summary>
    [Test]
    public async Task RegistrationAsync()
    {
        var before = await this.ShowOneAsync<IItemRegistrationResultPlugIn>(x => x.RegistrationResultAsync(236, ItemRegistrationOperation.OpenRegistrationDialog)).ConfigureAwait(false);
        Assert.That(before, Is.EqualTo(Hex("C1 0E 94 00 00 00 00 00 00 00 FF FF FF FF")));
        var plugIns = this.World.PlugInManager;
        plugIns.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new ItemRegistrationFeaturePlugIn());
        plugIns.RegisterPlugInAtPlugInPoint<IItemRegistrationStrategy>(new GoldenArcherRegistrationStrategy());
        this.SetStat(Stats.RegisteredRenas, 0x0102);
        this.SetStat(Stats.TotalRegisteredRenas, 9999);
        var storage = this.Character.Inventory!;
        this.Make(20, 14, 21, 1, storage);
        this.Make(21, 14, 21, 200, storage).Definition!.Durability = 200;
        this.Make(22, 14, 20, 1, storage);
        this.Make(23, 13, 21, 1, storage);
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        Assert.That(await this.ShowOneAsync<IItemRegistrationResultPlugIn>(x => x.RegistrationResultAsync(236, ItemRegistrationOperation.RegistrationCompleted)).ConfigureAwait(false), Is.EqualTo(Hex("C1 0E 94 02 02 01 00 00 C9 00 FF FF FF FF")));
        Assert.That(await this.ShowOneAsync<IItemRegistrationResultPlugIn>(x => x.RegistrationResultAsync(5, ItemRegistrationOperation.MissingItem)).ConfigureAwait(false), Is.EqualTo(Hex("C1 0E 94 01 00 00 00 00 00 00 FF FF FF FF")));
    }
}
