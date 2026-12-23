// <copyright file="CastleSiegeViewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.CastleSiege;

/// <summary>Tests what the client gets to know about the siege of the castle.</summary>
[TestFixture]
internal class CastleSiegeViewTests : ViewTestBase
{
    /// <summary>All clients get the same.</summary>
    /// <param name="season">The season.</param>
    /// <param name="episode">The episode.</param>
    [TestCase(0, 97)]
    [TestCase(6, 3)]
    [TestCase(106, 3)]
    public async Task StatusAsync(int season, int episode)
    {
        this.Player.ClientVersion = new((byte)season, (byte)episode, HNMO.Core.PlugIns.ClientLanguage.English);
        Assert.That(await this.ShowOneAsync<ICastleSiegeStatusPlugIn>(x => x.ShowStatusAsync(null)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 2E B2 00 {Text(string.Empty, 42)}")));
        var status = new CastleSiegeStatus(CastleSiegeState.Start, new(2026, 12, 24, 18, 5, 59), DateTime.MaxValue, new(2027, 1, 2, 3, 4, 0), "Owner", "Master", TimeSpan.FromSeconds(300.1));
        Assert.That(await ShowAsync(status).ConfigureAwait(false), Is.EqualTo(Hex($"C1 2E B2 00 01 07 07EA 0C 18 12 05 0001 01 01 00 00 07EB 01 02 03 04 {Text("Owner", 8)} {Text("Master", 10)} 0000012D")));
        Assert.That((await ShowAsync(status with { RemainingTime = TimeSpan.FromSeconds(-1) }).ConfigureAwait(false))[42..], Is.EqualTo(Hex("00000000")));
        Assert.That((await ShowAsync(status with { RemainingTime = TimeSpan.MaxValue }).ConfigureAwait(false))[42..], Is.EqualTo(Hex("FFFFFFFF")));

        Task<byte[]> ShowAsync(CastleSiegeStatus shown) => this.ShowOneAsync<ICastleSiegeStatusPlugIn>(x => x.ShowStatusAsync(shown));
    }

    /// <summary>Everything about registering.</summary>
    [Test]
    public async Task RegistrationAsync()
    {
        var name = Text("Guild", 8);
        Assert.That(await this.ShowOneAsync<ICastleSiegeRegistrationResultPlugIn>(x => x.ShowRegistrationResultAsync(CastleSiegeRegistrationResult.NotEnoughMembers, "Guild")).ConfigureAwait(false), Is.EqualTo(Hex($"C1 0D B2 01 08 {name}")));
        Assert.That(await this.ShowOneAsync<ICastleSiegeRegistrationResultPlugIn>(x => x.ShowUnregistrationResultAsync(CastleSiegeUnregistrationResult.WrongState, true, "Guild")).ConfigureAwait(false), Is.EqualTo(Hex($"C1 0E B2 02 03 01 {name}")));
        Assert.That(await this.ShowOneAsync<ICastleSiegeRegistrationStatePlugIn>(x => x.ShowRegistrationStateAsync(CastleSiegeRegistrationStateResult.Registered, "Guild", 258, true, 7)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 13 B2 03 01 {name} 00000102 01 07")));
        Assert.That(await this.ShowOneAsync<ICastleSiegeMarkRegistrationResultPlugIn>(x => x.ShowMarkRegistrationResultAsync(CastleSiegeMarkRegistrationResult.IncorrectItem, "Guild", 258)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 11 B2 04 03 {name} 00000102")));
        Assert.That((await this.ShowOneAsync<ICastleSiegeMarkRegistrationResultPlugIn>(x => x.ShowMarkRegistrationResultAsync(CastleSiegeMarkRegistrationResult.Success, "Guild", -1)).ConfigureAwait(false))[13..], Is.EqualTo(Hex("00000000")));
    }

    /// <summary>The lists of guilds.</summary>
    [Test]
    public async Task GuildListsAsync()
    {
        CastleSiegeGuildRegistration[] registrations = [new() { GuildName = "First", Marks = 258, RegistrationOrder = 1 }, new() { GuildName = "Second", Marks = 3, RegistrationOrder = 300 }];
        Assert.That(await this.ShowOneAsync<ICastleSiegeRegisteredGuildListPlugIn>(x => x.ShowRegisteredGuildListAsync(registrations)).ConfigureAwait(false), Is.EqualTo(Hex($"C2 0028 B4 01 000000 02000000 {Text("First", 8)} 00000102 00 01 {Text("Second", 8)} 00000003 00 FF")));
        Assert.That(await this.ShowOneAsync<ICastleSiegeRegisteredGuildListPlugIn>(x => x.ShowRegisteredGuildListAsync([])).ConfigureAwait(false), Is.EqualTo(Hex("C2 000C B4 01 000000 00000000")));
        CastleSiegeGuildParticipant[] guilds = [new("Owner", CastleSiegeJoinSide.Defense, true, 258), new("Other", CastleSiegeJoinSide.Attack3, false, -5)];
        Assert.That(await this.ShowOneAsync<ICastleSiegeGuildListPlugIn>(x => x.ShowGuildListAsync(1, guilds)).ConfigureAwait(false), Is.EqualTo(Hex($"C2 002C B5 01 000000 02000000 01 01 {Text("Owner", 8)} 0000 02010000 04 00 {Text("Other", 8)} 0000 00000000")));
        Assert.That(await this.ShowOneAsync<ICastleSiegeGuildListPlugIn>(x => x.ShowGuildListAsync(2, [])).ConfigureAwait(false), Is.EqualTo(Hex("C2 000C B5 02 000000 00000000")));
    }

    /// <summary>Gates and statues.</summary>
    [Test]
    public async Task StructuresAsync()
    {
        CastleSiegeNpcInfo[] npcs = [new(277, 3, 1, 2, 258, 257, 93, 204, true), new(283, 1, 0, 0, -1, -1, 94, 227, false)];
        Assert.That(await this.ShowOneAsync<ICastleSiegeNpcListPlugIn>(x => x.ShowNpcListAsync(npcs)).ConfigureAwait(false), Is.EqualTo(Hex(
            "C2 0044 B3 01 000000 02000000 15010000 03000000 01000000 02000000 02010000 01010000 5D CC 01 00 1B010000 01000000 00000000 00000000 00000000 00000000 5E E3 00 00")));
        Assert.That(await this.ShowOneAsync<ICastleSiegeNpcListPlugIn>(x => x.ShowNpcListAsync([])).ConfigureAwait(false), Is.EqualTo(Hex("C2 000C B3 00 000000 00000000")));
        Assert.That(await ShowAsync(x => x.ShowBuyResultAsync(CastleSiegeNpcOperationResult.NpcNotFound, 277, 3)).ConfigureAwait(false), Is.EqualTo(Hex("C1 10 B2 05 07 000000 15010000 03000000")));
        Assert.That(await ShowAsync(x => x.ShowRepairResultAsync(CastleSiegeNpcOperationResult.Success, 277, 3, 257, 258)).ConfigureAwait(false), Is.EqualTo(Hex("C1 18 B2 06 01 000000 15010000 03000000 01010000 02010000")));
        Assert.That(await ShowAsync(x => x.ShowUpgradeResultAsync(CastleSiegeNpcOperationResult.InsufficientMoney, 277, 3, CastleSiegeUpgradeType.Life, 2)).ConfigureAwait(false), Is.EqualTo(Hex("C1 18 B2 07 03 000000 15010000 03000000 03000000 02000000")));
        Assert.That(await ShowAsync(x => x.ShowGateInterfaceAsync(CastleSiegeNpcOperationResult.RequirementNotMet, 0x0102)).ConfigureAwait(false), Is.EqualTo(Hex("C1 07 B2 11 04 0102")));
        Assert.That(await ShowAsync(x => x.ShowGateOperationResultAsync(CastleSiegeNpcOperationResult.NotAuthorized, true, 0x0102)).ConfigureAwait(false), Is.EqualTo(Hex("C1 08 B2 12 02 01 0102")));
        Assert.That(await ShowAsync(x => x.ShowGateStateAsync(true, 0x0102)).ConfigureAwait(false), Is.EqualTo(Hex("C1 07 B2 13 01 0102")));

        Task<byte[]> ShowAsync(Func<ICastleSiegeNpcOperationResultPlugIn, ValueTask> action) => this.ShowOneAsync(action);
    }

    /// <summary>Taxes, the collected money and the hunting zone.</summary>
    [Test]
    public async Task MoneyAsync()
    {
        Assert.That(await this.ShowOneAsync<ICastleSiegeTaxInfoPlugIn>(x => x.ShowTaxInfoAsync(CastleSiegeRequestResult.Success, 3, 2, 0x0102030405)).ConfigureAwait(false), Is.EqualTo(Hex("C1 0F B2 08 01 03 02 0000000102030405")));
        Assert.That((await this.ShowOneAsync<ICastleSiegeTaxInfoPlugIn>(x => x.ShowTaxInfoAsync(CastleSiegeRequestResult.Success, 3, 2, -1)).ConfigureAwait(false))[7..], Is.EqualTo(new byte[8]));
        Assert.That(await this.ShowOneAsync<ICastleSiegeTaxChangeResultPlugIn>(x => x.ShowTaxChangeResultAsync(CastleSiegeRequestResult.NotAuthorized, CastleSiegeTaxType.HuntingZoneEntranceFee, 300_000)).ConfigureAwait(false), Is.EqualTo(Hex("C1 0A B2 09 02 03 000493E0")));
        Assert.That(await this.ShowOneAsync<ICastleSiegeTaxChangeResultPlugIn>(x => x.ShowTaxRateUpdateAsync(CastleSiegeTaxType.Store, 3)).ConfigureAwait(false), Is.EqualTo(Hex("C1 06 B2 1A 02 03")));
        Assert.That(await this.ShowOneAsync<ICastleSiegeTributeWithdrawResultPlugIn>(x => x.ShowTributeWithdrawResultAsync(CastleSiegeRequestResult.Success, 0x0102030405)).ConfigureAwait(false), Is.EqualTo(Hex("C1 0D B2 10 01 0000000102030405")));
        Assert.That((await this.ShowOneAsync<ICastleSiegeTributeWithdrawResultPlugIn>(x => x.ShowTributeWithdrawResultAsync(CastleSiegeRequestResult.Failed, -1)).ConfigureAwait(false))[4..], Is.EqualTo(new byte[9]));
        Assert.That(await this.ShowOneAsync<ICastleSiegeHuntZoneGuardInfoPlugIn>(x => x.ShowHuntZoneGuardInfoAsync(CastleSiegeHuntZoneAccessType.OwnerGuildMaster, true, 50_000, 300_000, 10_000)).ConfigureAwait(false), Is.EqualTo(Hex("C1 14 B9 03 03 01 0000 50C30000 E0930400 10270000")));
        Assert.That(await this.ShowOneAsync<ICastleSiegeHuntZoneResultPlugIn>(x => x.ShowEntranceSettingResultAsync(CastleSiegeRequestResult.NotAuthorized, true)).ConfigureAwait(false), Is.EqualTo(Hex("C1 06 B2 1F 02 01")));
        Assert.That(await this.ShowOneAsync<ICastleSiegeHuntZoneResultPlugIn>(x => x.ShowEnterResultAsync(true)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 B9 05 01")));
        Assert.That(await this.ShowOneAsync<ICastleSiegeHuntZoneResultPlugIn>(x => x.ShowEnterResultAsync(false)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 B9 05 00")));
    }

    /// <summary>The crown, its switches and who gets the castle.</summary>
    [Test]
    public async Task CrownAsync()
    {
        foreach (var (state, expected) in new[] { (CastleSiegeCrownAccessState.Attempt, 0), (CastleSiegeCrownAccessState.Success, 1), (CastleSiegeCrownAccessState.Fail, 2) })
        {
            Assert.That(await this.ShowOneAsync<ICastleSiegeCrownAccessStatePlugIn>(x => x.ShowCrownAccessStateAsync(state, TimeSpan.FromSeconds(30))).ConfigureAwait(false), Is.EqualTo(Hex($"C1 0C B2 15 {expected:X2} 000000 30750000")));
        }

        Assert.That(await this.ShowOneAsync<ICastleSiegeCrownStatePlugIn>(x => x.ShowCrownStateAsync(true)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 B2 16 00")));
        Assert.That(await this.ShowOneAsync<ICastleSiegeCrownStatePlugIn>(x => x.ShowCrownStateAsync(false)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 B2 16 01")));
        Assert.That(await this.ShowOneAsync<ICastleSiegeSwitchInfoPlugIn>(x => x.ShowSwitchInfoAsync(new(0x0102, true, CastleSiegeJoinSide.Attack1, "Guild", "Somebody12"))).ConfigureAwait(false), Is.EqualTo(Hex($"C1 1B B2 20 0102 01 02 {Text("Guild", 8)} {Text("Somebody12", 11)}")));
        Assert.That(await this.ShowOneAsync<ICastleSiegeSwitchInfoPlugIn>(x => x.ShowSwitchInfoAsync(new(0x0102, false, CastleSiegeJoinSide.None, string.Empty, string.Empty))).ConfigureAwait(false), Is.EqualTo(Hex($"C1 1B B2 20 0102 {Text(string.Empty, 21)}")));
        Assert.That(await this.ShowOneAsync<ICastleSiegeOwnershipChangePlugIn>(x => x.ShowOwnershipChangeAsync("Guild")).ConfigureAwait(false), Is.EqualTo(Hex($"C1 0D B2 18 01 {Text("Guild", 8)}")));
        byte[] logo = [.. Enumerable.Range(1, 32).Select(x => (byte)x)];
        Assert.That(await this.ShowOneAsync<ICastleSiegeOwnerLogoPlugIn>(x => x.ShowOwnerLogoAsync(logo)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 24 B9 02 {Convert.ToHexString(logo)}")));
        Assert.That(await this.ShowOneAsync<ICastleSiegeOwnerLogoPlugIn>(x => x.ShowOwnerLogoAsync(default)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 24 B9 02 {Text(string.Empty, 32)}")));
    }

    /// <summary>The fight on the map.</summary>
    [Test]
    public async Task BattleAsync()
    {
        foreach (var (side, expected) in Enum.GetValues<CastleSiegeJoinSide>().Select((x, i) => (x, i)))
        {
            Assert.That(await this.ShowOneAsync<ICastleSiegeJoinSidePlugIn>(x => x.ShowJoinSideAsync(side)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 05 B2 19 {expected:X2}")));
        }

        Assert.That(await this.ShowOneAsync<ICastleSiegeCommandPlugIn>(x => x.ShowGuildCommandAsync(200, 10, 20, CastleSiegeCommandType.Wait)).ConfigureAwait(false), Is.EqualTo(Hex("C1 08 B2 1D C8 0A 14 02")));
        Assert.That(await this.ShowOneAsync<ICastleSiegeLifeStoneStatePlugIn>(x => x.ShowLifeStoneBuildTimeAsync(0x0102, 5)).ConfigureAwait(false), Is.EqualTo(Hex("C1 07 B9 01 0102 05")));
        Assert.That(await this.ShowOneAsync<ICastleSiegeMachineInterfacePlugIn>(x => x.ShowMachineInterfaceAsync(true, CastleSiegeMachineType.Defense, 0x0102)).ConfigureAwait(false), Is.EqualTo(Hex("C1 08 B7 00 01 02 0102")));
        Assert.That(await this.ShowOneAsync<ICastleSiegeMachineInterfacePlugIn>(x => x.ShowMachineInterfaceAsync(false, CastleSiegeMachineType.Attack, 0x0102)).ConfigureAwait(false), Is.EqualTo(Hex("C1 08 B7 00 00 01 0102")));
        Assert.That(await this.ShowOneAsync<ICastleSiegeMachineUseResultPlugIn>(x => x.ShowMachineUseResultAsync(true, 0x0102, CastleSiegeMachineType.Attack, new(10, 20))).ConfigureAwait(false), Is.EqualTo(Hex("C1 0A B7 01 01 0102 01 0A 14")));
        Assert.That(await this.ShowOneAsync<ICastleSiegeMachineUseResultPlugIn>(x => x.ShowMachineUseResultAsync(false, 0x0102, CastleSiegeMachineType.Defense, new(10, 20))).ConfigureAwait(false), Is.EqualTo(Hex("C1 0A B7 01 00 0102 02 0A 14")));
        Assert.That(await this.ShowOneAsync<ICastleSiegeMachineRegionNotifyPlugIn>(x => x.ShowMachineRegionAsync(CastleSiegeMachineType.Defense, new(10, 20))).ConfigureAwait(false), Is.EqualTo(Hex("C1 07 B7 02 02 0A 14")));
    }

    /// <summary>The small map is shown without players too. It has room for 255 gates and statues.</summary>
    [Test]
    public async Task MiniMapAsync()
    {
        Assert.That(await this.ShowOneAsync<ICastleSiegeMiniMapPlugIn>(x => x.ShowPlayerPositionsAsync([])).ConfigureAwait(false), Is.EqualTo(Hex("C2 00 08 B6 00 00 00 00")));
        Assert.That(await this.ShowOneAsync<ICastleSiegeMiniMapPlugIn>(x => x.ShowPlayerPositionsAsync([new(1, 2), new(3, 4)])).ConfigureAwait(false), Is.EqualTo(Hex("C2 000C B6 02000000 01 02 03 04")));
        Assert.That(await this.ShowOneAsync<ICastleSiegeMiniMapPlugIn>(x => x.ShowNpcPositionsAsync([new(true, 1, 2), new(false, 3, 4)])).ConfigureAwait(false), Is.EqualTo(Hex("C2 000B BB 02 00 01 02 01 03 04")));
        var many = await this.ShowOneAsync<ICastleSiegeMiniMapPlugIn>(x => x.ShowNpcPositionsAsync([.. Enumerable.Repeat(new CastleSiegeMiniMapNpcInfo(true, 1, 2), 256)])).ConfigureAwait(false);
        Assert.That((many.Length, many[4]), Is.EqualTo((770, 255)));
    }

    private static string Text(string text, int length) => Convert.ToHexString([.. System.Text.Encoding.UTF8.GetBytes(text), .. new byte[length - text.Length]]);
}
