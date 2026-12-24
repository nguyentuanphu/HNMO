// <copyright file="GensAndMuHelperViewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using System.Reflection;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Gens;
using HNMO.GameLogic.Views.MuHelper;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.RemoteView.MuHelper;

/// <summary>Tests what the client gets to know about the gens and its helper.</summary>
[TestFixture]
internal class GensAndMuHelperViewTests : ViewTestBase
{
    /// <summary>The example of the specification.</summary>
    [Test]
    public async Task GensInfoAsync()
    {
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, GensFeaturePlugIn>();
        this.Player.GensMember = new() { Gens = GensType.Duprian, RankingPosition = 300, Rank = 9, Contribution = 10_000 };
        Assert.That(await ShowAsync().ConfigureAwait(false), Is.EqualTo(Hex("C1 18 F8 07 01 000000 2C010000 09000000 10270000 00000000")));
        this.Player.GensMember = new() { Gens = GensType.Vanert, Rank = 13, Contribution = 1_200 };
        Assert.That(await ShowAsync().ConfigureAwait(false), Is.EqualTo(Hex("C1 18 F8 07 02 000000 00000000 0D000000 B0040000 2C010000")));
        this.Player.GensMember.Gens = GensType.None;
        Assert.That(await ShowAsync().ConfigureAwait(false), Is.EqualTo(Hex($"C1 18 F8 07 {new string('0', 40)}")));
        this.Player.GensMember = null;
        Assert.That(await ShowAsync().ConfigureAwait(false), Is.EqualTo(Hex($"C1 18 F8 07 {new string('0', 40)}")));

        Task<byte[]> ShowAsync() => this.ShowOneAsync<IGensViewPlugIn>(x => x.ShowGensInfoAsync());
    }

    /// <summary>The results have the numbers of the packets.</summary>
    [Test]
    public async Task GensResultsAsync()
    {
        foreach (var (result, i) in new[] { GensJoinResult.Success, GensJoinResult.AlreadyJoined, GensJoinResult.LeftRecently, GensJoinResult.LevelTooLow, GensJoinResult.GuildMember, GensJoinResult.GuildMaster, GensJoinResult.InParty }.Select((x, i) => (x, i)))
        {
            Assert.That(await this.ShowOneAsync<IGensViewPlugIn>(x => x.ShowJoinResultAsync(result, GensType.Vanert)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 06 F8 02 {i:X2} 02")));
        }

        foreach (var (result, i) in new[] { GensLeaveResult.Success, GensLeaveResult.NotJoined, GensLeaveResult.GuildMaster, GensLeaveResult.DifferentGensNpc }.Select((x, i) => (x, i)))
        {
            Assert.That(await this.ShowOneAsync<IGensViewPlugIn>(x => x.ShowLeaveResultAsync(result)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 05 F8 04 {i:X2}")));
        }

        foreach (var (result, i) in new[] { GensRewardResult.Success, GensRewardResult.OutsideRewardPeriod, GensRewardResult.NotEligible, GensRewardResult.InventoryFull, GensRewardResult.AlreadyClaimed, GensRewardResult.DifferentGensNpc, GensRewardResult.NotJoined }.Select((x, i) => (x, i)))
        {
            Assert.That(await this.ShowOneAsync<IGensViewPlugIn>(x => x.ShowRewardResultAsync(result)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 05 F8 0A {i:X2}")));
        }
    }

    /// <summary>Who belongs to no gens gets zeros. The contribution ends at 255.</summary>
    [Test]
    public async Task GensOfOthersAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var (vanert, former, never) = (await this.EnterOtherAsync("Vanert", 0x1234).ConfigureAwait(false), await this.EnterOtherAsync("Former", 0x0102).ConfigureAwait(false), await this.EnterOtherAsync("Never", 0x0103).ConfigureAwait(false));
        vanert.GensMember = new() { Gens = GensType.Vanert, RankingPosition = 5, Rank = 2, Contribution = 300 };
        former.GensMember = new() { RankingPosition = 5, Rank = 2, Contribution = 3 };
        var packet = await this.ShowOneAsync<IAssignPlayersToGensPlugIn>(x => x.AssignPlayersToGensAsync([vanert, never, former])).ConfigureAwait(false);
        Assert.That(packet, Is.EqualTo(Hex("C2 0036 F8 05 03 02 1234 00 05000000 02000000 FF000000 00 0103 00 00000000 00000000 00000000 00 0102 00 00000000 00000000 00000000")));
        Assert.That(await this.ShowAsync<IAssignPlayersToGensPlugIn>(x => x.AssignPlayersToGensAsync([])).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>The gens of players who come into sight are shown last. Old clients don't know them.</summary>
    [Test]
    public async Task GensInScopeAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var (other, never) = (await this.EnterOtherAsync("Other", 0x0102).ConfigureAwait(false), await this.EnterOtherAsync("Never", 0x0103).ConfigureAwait(false));
        other.GensMember = new() { Gens = GensType.Duprian };
        other.GuildStatus = new(3, HNMO.Interfaces.GuildPosition.NormalMember);
        foreach (var version in new[] { SeasonSix, Extended })
        {
            this.Player.ClientVersion = version;
            Assert.That((await ShowAsync(other).ConfigureAwait(false)).Select(CodeOf), Is.EqualTo((string[])["12", "65", "F8"]));
            Assert.That((await ShowAsync(never).ConfigureAwait(false)).Select(CodeOf), Is.EqualTo((string[])["12"]));
        }

        this.Player.ClientVersion = Classic;
        Assert.That((await ShowAsync(other).ConfigureAwait(false)).Select(CodeOf), Is.EqualTo((string[])["12", "65"]));
        Assert.That((this.Player.ViewPlugIns.GetPlugIn<IGensViewPlugIn>(), this.Player.ViewPlugIns.GetPlugIn<IAssignPlayersToGensPlugIn>()), Is.EqualTo(((IGensViewPlugIn?)null, (IAssignPlayersToGensPlugIn?)null)));

        Task<List<byte[]>> ShowAsync(Player shown) => this.ShowAsync<INewPlayersInScopePlugIn>(x => x.NewPlayersInScopeAsync([shown]));
    }

    /// <summary>The state of the helper.</summary>
    [Test]
    public async Task HelperStatusAsync()
    {
        typeof(MuHelper).GetProperty(nameof(MuHelper.LastPayment))!.SetValue(this.Player.MuHelper, 258);
        Assert.That(await this.ShowOneAsync<IMuHelperStatusUpdatePlugIn>(x => x.StartAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 10 BF 51 00 000000 02010000 00 000000")));
        Assert.That(await this.ShowOneAsync<IMuHelperStatusUpdatePlugIn>(x => x.ConsumeMoneyAsync(258)).ConfigureAwait(false), Is.EqualTo(Hex("C1 10 BF 51 01 000000 02010000 00 000000")));
        Assert.That(await this.ShowOneAsync<IMuHelperStatusUpdatePlugIn>(x => x.StopAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 10 BF 51 00 000000 00000000 01 000000")));
    }

    /// <summary>The settings are filled up with zeros. Empty and too long ones aren't sent.</summary>
    /// <param name="length">How long they are.</param>
    /// <param name="isSent">Whether the client gets them.</param>
    [TestCase(0, false)]
    [TestCase(1, true)]
    [TestCase(257, true)]
    [TestCase(258, false)]
    public async Task HelperSettingsAsync(int length, bool isSent)
    {
        byte[] data = [.. Enumerable.Repeat((byte)7, length)];
        var packets = await this.ShowAsync<IMuHelperConfigurationUpdatePlugIn>(x => x.UpdateMuHelperConfigurationAsync(data)).ConfigureAwait(false);
        Assert.That(packets, Is.EqualTo(isSent ? (byte[][])[[.. Hex("C2 01 05 AE"), .. data, .. new byte[257 - length]]] : []));
    }

    /// <summary>The settings are read and sent when the character comes into the world, but not after a change of the map or a dialog.</summary>
    [Test]
    public async Task HelperSettingsAtEntryAsync()
    {
        this.World.PlugInManager.RegisterPlugIn<IPlayerStateChangedPlugIn, MuHelperSettingsInitializationPlugIn>();
        this.Character.MuHelperConfiguration = new byte[69];
        this.Character.MuHelperConfiguration[2] = 0x86;
        this.Player.MuHelperSettings = new MuHelperSettings();
        var packets = await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        Assert.That(packets.Where(x => CodeOf(x) == "AE").ToList(), Is.EqualTo(new[] { Hex("C2 01 05 AE 00 00 86").Concat(new byte[254]).ToArray() }));
        Assert.That(this.Player.MuHelperSettings!.HuntingRange, Is.EqualTo(6));

        this.Character.MuHelperConfiguration = null;
        await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false);
        await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(this.Player.MuHelperSettings, Is.Not.Null);
        Assert.That(this.Connection.TakePackets().Where(x => CodeOf(x) == "AE"), Is.Empty);
    }

    /// <summary>A character without settings doesn't keep those of the one before.</summary>
    [Test]
    public async Task HelperSettingsOfTheFormerCharacterAsync()
    {
        this.World.PlugInManager.RegisterPlugIn<IPlayerStateChangedPlugIn, MuHelperSettingsInitializationPlugIn>();
        this.Player.MuHelperSettings = new MuHelperSettings();
        var packets = await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        Assert.That(this.Player.MuHelperSettings, Is.Null);
        Assert.That(packets.Where(x => CodeOf(x) == "AE"), Is.Empty);
    }

    /// <summary>A character which goes on without its player keeps the settings which it got.</summary>
    [Test]
    public async Task HelperSettingsOfOfflinePlayerAsync()
    {
        var player = new OfflinePlayer(this.World) { MuHelperSettings = new MuHelperSettings() };
        await using var gone = player.ConfigureAwait(false);
        await new MuHelperSettingsInitializationPlugIn().PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(player.MuHelperSettings, Is.Not.Null);
    }

    /// <summary>The examples MUHELPER-01 to MUHELPER-03 of the specification.</summary>
    [Test]
    public void ReadSettings()
    {
        Assert.That(MuHelperSettingsSerializer.TryDeserialize(null), Is.Null);
        Assert.That(MuHelperSettingsSerializer.TryDeserialize(new byte[68]), Is.Null);
        var data = new byte[69];
        Hex("00 F8 86 0A 00 29 00 2A 00 05 00 00 00 00 00 00 00 00 00 00 00 00 00 57 00 21 00 A0 00 0B 00 00").CopyTo(data, 0);
        Assert.That(Describe(MuHelperSettingsSerializer.TryDeserialize(data)!), Is.EquivalentTo((string[])
        [
            "BasicSkillId=41", "ActivationSkill1Id=42", "DelayMinSkill1=5", "HuntingRange=6", "ObtainRange=8", "MaxSecondsAway=10", "PotionThresholdPercent=70", "HealThresholdPercent=50",
            "UseHealPotion", "UseCombo", "RepairItem", "PickSelectItems", "PickJewel", "PickAncient", "PickExcellent", "PickZen", "PickExtraItems", "UseSelfDefense", "AutoAcceptFriend", "FallbackBasicAttack",
        ]));

        data = new byte[245];
        "Box of Luck"u8.CopyTo(data.AsSpan(65));
        "Lochs Feather"u8.CopyTo(data.AsSpan(95));
        Assert.That(MuHelperSettingsSerializer.TryDeserialize(data)!.ExtraItemNames, Is.EqualTo((string[])["Box of Luck", "Lochs Feather"]));
        Assert.That(MuHelperSettingsSerializer.TryDeserialize(data[..244])!.ExtraItemNames, Is.Empty);
        "ABCDEFGHIJKLMNO"u8.CopyTo(data.AsSpan(230));
        " x "u8.CopyTo(data.AsSpan(215));
        Assert.That(MuHelperSettingsSerializer.TryDeserialize(data)!.ExtraItemNames, Is.EqualTo((string[])["Box of Luck", "Lochs Feather", " x ", "ABCDEFGHIJKLMNO"]));
    }

    /// <summary>Each byte alone.</summary>
    /// <param name="offset">Its place.</param>
    /// <param name="value">Its value.</param>
    /// <param name="expected">What it changes.</param>
    [TestCase(0, 0xFF, "")]
    [TestCase(1, 0x07, "")]
    [TestCase(1, 0x08, "PickJewel")]
    [TestCase(1, 0x10, "PickAncient")]
    [TestCase(1, 0x20, "PickExcellent")]
    [TestCase(1, 0x40, "PickZen")]
    [TestCase(1, 0x80, "PickExtraItems")]
    [TestCase(2, 0xF1, "HuntingRange=1 ObtainRange=15")]
    [TestCase(4, 1, "MaxSecondsAway=256")]
    [TestCase(6, 1, "BasicSkillId=256")]
    [TestCase(8, 1, "ActivationSkill1Id=256")]
    [TestCase(10, 1, "DelayMinSkill1=256")]
    [TestCase(12, 1, "ActivationSkill2Id=256")]
    [TestCase(14, 1, "DelayMinSkill2=256")]
    [TestCase(16, 1, "BuffCastIntervalSeconds=256")]
    [TestCase(18, 1, "BuffSkill0Id=256")]
    [TestCase(20, 1, "BuffSkill1Id=256")]
    [TestCase(22, 1, "BuffSkill2Id=256")]
    [TestCase(23, 0xF2, "HealThresholdPercent=150 PotionThresholdPercent=20")]
    [TestCase(24, 0xF3, "HealPartyThresholdPercent=30")]
    [TestCase(25, 0x01, "UseHealPotion")]
    [TestCase(25, 0x02, "AutoHeal")]
    [TestCase(25, 0x04, "UseDrainLife")]
    [TestCase(25, 0x08, "LongRangeCounterAttack")]
    [TestCase(25, 0x10, "ReturnToOriginalPosition")]
    [TestCase(25, 0x20, "UseCombo")]
    [TestCase(25, 0x40, "SupportParty")]
    [TestCase(25, 0x80, "AutoHealParty")]
    [TestCase(26, 0x01, "BuffDurationForParty")]
    [TestCase(26, 0x02, "UseDarkRaven")]
    [TestCase(26, 0x04, "BuffOnDuration")]
    [TestCase(26, 0x08, "Skill1UseTimer")]
    [TestCase(26, 0x10, "Skill1UseCondition")]
    [TestCase(26, 0x20, "Skill1ConditionAttacking")]
    [TestCase(26, 0xC0, "Skill1SubCondition=3")]
    [TestCase(27, 0x01, "Skill2UseTimer")]
    [TestCase(27, 0x02, "Skill2UseCondition")]
    [TestCase(27, 0x04, "Skill2ConditionAttacking")]
    [TestCase(27, 0x18, "Skill2SubCondition=3")]
    [TestCase(27, 0x20, "RepairItem")]
    [TestCase(27, 0x40, "PickAllItems")]
    [TestCase(27, 0x80, "PickSelectItems")]
    [TestCase(28, 2, "DarkRavenMode=2")]
    [TestCase(29, 0x01, "UseSelfDefense")]
    [TestCase(29, 0x02, "AutoAcceptFriend")]
    [TestCase(29, 0x04, "AutoAcceptGuild")]
    [TestCase(29, 0x08, "FallbackBasicAttack")]
    [TestCase(29, 0xF0, "")]
    [TestCase(30, 0xFF, "")]
    public void ReadSetting(int offset, int value, string expected)
    {
        var data = new byte[257];
        data[offset] = (byte)value;
        Assert.That(string.Join(' ', Describe(MuHelperSettingsSerializer.TryDeserialize(data)!).Order()), Is.EqualTo(expected));
    }

    /// <summary>Lists what differs from settings with zeros only.</summary>
    private static IEnumerable<string> Describe(IMuHelperSettings settings) => typeof(IMuHelperSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Select(x => (x.Name, Value: x.GetValue(settings)))
        .Where(x => x.Value is true or (int and not 0) or IReadOnlyList<string> { Count: > 0 })
        .Select(x => x.Value is true ? x.Name : $"{x.Name}={x.Value}");

    private async Task<Player> EnterOtherAsync(string name, ushort id)
    {
        var character = this.World.Character(130, 140);
        character.Name = name;
        var (other, _) = await this.World.EnterAsync(character).ConfigureAwait(false);
        other.Id = id;
        return other;
    }
}
