// <copyright file="CharacterStatsViewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Character;
using HNMO.GameServer.RemoteView;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Pathfinding;
using CharacterStatus = HNMO.Network.Packets.ServerToClient.CharacterStatus;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the views of the values of characters.</summary>
[TestFixture]
internal class CharacterStatsViewTests : ViewTestBase
{
    private static readonly byte[] Keys = [0xC1, 5, 0xF3, 0x30, 77];

    private int Fruits => this.Character.GetMaximumFruitPoints(50);

    /// <summary>Gives the character values which all differ.</summary>
    [SetUp]
    public void SetValues()
    {
        var values = new[]
        {
            (Stats.Level, 50f), (Stats.BaseStrength, 101), (Stats.BaseAgility, 102), (Stats.BaseVitality, 103), (Stats.BaseEnergy, 104), (Stats.BaseLeadership, 105),
            (Stats.CurrentHealth, 201), (Stats.CurrentMana, 203), (Stats.CurrentShield, 205), (Stats.CurrentAbility, 207), (Stats.Resets, 9), (Stats.MasterLevel, 3),
        };
        foreach (var (stat, value) in values)
        {
            this.SetStat(stat, value);
        }

        foreach (var (attribute, value) in new[] { (Stats.MaximumHealth, 70000f), (Stats.MaximumMana, 204), (Stats.MaximumShield, 206), (Stats.MaximumAbility, 208), (Stats.AttackSpeed, 31), (Stats.MagicSpeed, 32), (Stats.MasterPointsPerLevelUp, 1) })
        {
            this.SetBase(attribute, value);
        }

        var character = this.Character;
        (character.Experience, character.MasterExperience, character.LevelUpPoints, character.MasterLevelUpPoints) = (1234567, 7654321, 12, 13);
        (character.UsedFruitPoints, character.UsedNegFruitPoints, character.State, character.InventoryExtensions) = (14, 15, HeroState.Hero, 2);
        character.CharacterStatus = DataModel.Entities.CharacterStatus.GameMaster;
        character.Inventory!.Money = 999;
        character.KeyConfiguration = [77];
        character.CurrentMap!.Discriminator = 5;
    }

    /// <summary>The whole state for Season 6.</summary>
    [Test]
    public async Task SeasonSixAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        CharacterInformationRef x = await this.ShowOneAsync<IUpdateCharacterStatsPlugIn>(v => v.UpdateCharacterStatsAsync()).ConfigureAwait(false);
        Assert.That((x.Header.Type, x.Header.Length, x.X, x.Y, x.MapId), Is.EqualTo(((byte)0xC3, (byte)72, (byte)100, (byte)110, (byte)0)));
        Assert.That((x.CurrentExperience, x.ExperienceForNextLevel, x.LevelUpPoints), Is.EqualTo((1234567ul, this.NextExperience(51), (ushort)12)));
        Assert.That(new[] { x.Strength, x.Agility, x.Vitality, x.Energy, x.Leadership }, Is.EqualTo(new[] { 101, 102, 103, 104, 105 }));
        Assert.That(new[] { x.CurrentHealth, x.MaximumHealth, x.CurrentMana, x.MaximumMana, x.CurrentShield, x.MaximumShield, x.CurrentAbility, x.MaximumAbility }, Is.EqualTo(new[] { 201, 65535, 203, 204, 205, 206, 207, 208 }));
        Assert.That((x.Money, x.HeroState, x.Status, x.InventoryExtensions), Is.EqualTo((999u, CharacterHeroState.Hero, CharacterStatus.GameMaster, (byte)2)));
        Assert.That(new[] { x.UsedFruitPoints, x.MaxFruitPoints, x.UsedNegativeFruitPoints, x.MaxNegativeFruitPoints }, Is.EqualTo(new[] { 14, this.Fruits, 15, this.Fruits }));
        Assert.That(x.Direction, Is.EqualTo(this.Player.Rotation.ToPacketByte()));
    }

    /// <summary>The whole state for extended clients.</summary>
    /// <param name="discriminator">What distinguishes maps with the same number.</param>
    /// <param name="expected">What the client gets of it.</param>
    [TestCase(0, 0)]
    [TestCase(5, 5)]
    [TestCase(255, 255)]
    [TestCase(256, 0)]
    [TestCase(-1, 0)]
    public async Task ExtendedAsync(int discriminator, int expected)
    {
        this.Character.CurrentMap!.Discriminator = discriminator;
        await this.EnterAsync(Extended).ConfigureAwait(false);
        CharacterInformationExtendedRef x = await this.ShowOneAsync<IUpdateCharacterStatsPlugIn>(v => v.UpdateCharacterStatsAsync()).ConfigureAwait(false);
        Assert.That((x.Header.Type, x.Header.Length, x.X, x.Y, x.MapId), Is.EqualTo(((byte)0xC3, (byte)93, (byte)100, (byte)110, (ushort)0)));
        Assert.That((x.CurrentExperience, x.ExperienceForNextLevel, x.LevelUpPoints), Is.EqualTo((1234567ul, this.NextExperience(51), (ushort)12)));
        Assert.That(new[] { x.Strength, x.Agility, x.Vitality, x.Energy, x.Leadership }, Is.EqualTo(new[] { 101, 102, 103, 104, 105 }));
        Assert.That(new[] { x.CurrentHealth, x.MaximumHealth, x.CurrentMana, x.MaximumMana, x.CurrentShield, x.MaximumShield, x.CurrentAbility, x.MaximumAbility }, Is.EqualTo(new[] { 201, 70000, 203, 204, 205, 206, 207, 208 }));
        Assert.That((x.Money, x.HeroState, x.Status, x.InventoryExtensions), Is.EqualTo((999u, CharacterHeroState.Hero, CharacterStatus.GameMaster, (byte)2)));
        Assert.That(new[] { x.UsedFruitPoints, x.MaxFruitPoints, x.UsedNegativeFruitPoints, x.MaxNegativeFruitPoints }, Is.EqualTo(new[] { 14, this.Fruits, 15, this.Fruits }));
        Assert.That(new[] { x.AttackSpeed, x.MagicSpeed, x.MaximumAttackSpeed, x.Resets }, Is.EqualTo(new[] { 31, 32, 200, 9 }));
        Assert.That(x.MapDiscriminator, Is.EqualTo(expected));
    }

    /// <summary>The whole state for classic clients, and their keys.</summary>
    [Test]
    public async Task ClassicAsync()
    {
        await this.EnterAsync(Classic).ConfigureAwait(false);
        var packets = await this.ShowAsync<IUpdateCharacterStatsPlugIn>(v => v.UpdateCharacterStatsAsync()).ConfigureAwait(false);
        Assert.That(packets, Has.Count.EqualTo(2));
        Assert.That(packets[1], Is.EqualTo(Keys));
        CharacterInformation097Ref x = packets[0];
        Assert.That((x.Header.Type, x.Header.Length, x.X, x.Y, x.MapId), Is.EqualTo(((byte)0xC3, (byte)52, (byte)100, (byte)110, (byte)0)));
        Assert.That((x.CurrentExperience, x.ExperienceForNextLevel, x.LevelUpPoints), Is.EqualTo((1234567u, (uint)this.NextExperience(51), (ushort)12)));
        Assert.That(new[] { x.Strength, x.Agility, x.Vitality, x.Energy, x.Leadership }, Is.EqualTo(new[] { 101, 102, 103, 104, 105 }));
        Assert.That(new[] { x.CurrentHealth, x.MaximumHealth, x.CurrentMana, x.MaximumMana, x.CurrentAbility, x.MaximumAbility }, Is.EqualTo(new[] { 201, 65535, 203, 204, 207, 208 }));
        Assert.That((x.Money, x.HeroState, x.Status), Is.EqualTo((999u, CharacterHeroState.Hero, CharacterStatus.GameMaster)));
        Assert.That(new[] { x.UsedFruitPoints, x.MaxFruitPoints }, Is.EqualTo(new[] { 14, this.Fruits }));
        Assert.That(x.Direction, Is.EqualTo(this.Player.Rotation.ToPacketByte()));
    }

    /// <summary>The whole state for the oldest clients, and their keys.</summary>
    [Test]
    public async Task OldestAsync()
    {
        await this.EnterAsync(Oldest).ConfigureAwait(false);
        var packets = await this.ShowAsync<IUpdateCharacterStatsPlugIn>(v => v.UpdateCharacterStatsAsync()).ConfigureAwait(false);
        Assert.That(packets, Has.Count.EqualTo(2));
        Assert.That(packets[1], Is.EqualTo(Keys));
        CharacterInformation075Ref x = packets[0];
        Assert.That((x.Header.Type, x.Header.Length, x.X, x.Y, x.MapId), Is.EqualTo(((byte)0xC3, (byte)42, (byte)100, (byte)110, (byte)0)));
        Assert.That((x.CurrentExperience, x.ExperienceForNextLevel, x.LevelUpPoints), Is.EqualTo((1234567u, (uint)this.NextExperience(51), (ushort)12)));
        Assert.That(new[] { x.Strength, x.Agility, x.Vitality, x.Energy }, Is.EqualTo(new[] { 101, 102, 103, 104 }));
        Assert.That(new[] { x.CurrentHealth, x.MaximumHealth, x.CurrentMana, x.MaximumMana }, Is.EqualTo(new[] { 201, 65535, 203, 204 }));
        Assert.That((x.Money, x.HeroState, x.Status), Is.EqualTo((999u, CharacterHeroState.Hero, CharacterStatus.GameMaster)));
    }

    /// <summary>Every client gets the number of the stored map. Without a map it's 0.</summary>
    /// <param name="version">The number of the client in this test.</param>
    /// <param name="hasMap">Whether the character has a map.</param>
    [Test]
    public async Task MapAsync([Range(0, 3)] int version, [Values] bool hasMap)
    {
        await this.EnterAsync(new[] { SeasonSix, Extended, Classic, Oldest }[version]).ConfigureAwait(false);
        this.Character.CurrentMap = hasMap ? this.World.SecondMap.Definition : null;
        var packets = await this.ShowAsync<IUpdateCharacterStatsPlugIn>(v => v.UpdateCharacterStatsAsync()).ConfigureAwait(false);
        Assert.That(packets[0][4..7], Is.EqualTo(new byte[] { 100, 110, hasMap ? (byte)1 : (byte)0 }));
    }

    /// <summary>Masters also get their master level and their master skills.</summary>
    /// <param name="isExtended">Whether the client is an extended one.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task MasterAsync(bool isExtended)
    {
        this.World.Class.IsMasterClass = true;
        this.Learn(300, 2, "level * 3");
        this.Learn(17, 0, null);
        await this.EnterAsync(isExtended ? Extended : SeasonSix).ConfigureAwait(false);
        var packets = await this.ShowAsync<IUpdateCharacterStatsPlugIn>(v => v.UpdateCharacterStatsAsync()).ConfigureAwait(false);
        Assert.That(packets, Has.Count.EqualTo(3));
        var next = (ulong)this.World.Leveling.GetMasterExperienceOfNextLevel(3);
        Assert.That(next, Is.EqualTo((ulong)ExperienceTables.CreateMaster(200)[4]));
        if (isExtended)
        {
            MasterStatsUpdateExtendedRef x = packets[1];
            Assert.That((x.Header.Length, x.MasterLevel, x.MasterExperience, x.MasterExperienceOfNextLevel, x.MasterLevelUpPoints), Is.EqualTo(((byte)40, (ushort)3, 7654321ul, next, (ushort)13)));
            Assert.That(new[] { x.MaximumHealth, x.MaximumMana, x.MaximumShield, x.MaximumAbility }, Is.EqualTo(new[] { 70000, 204, 206, 208 }));
        }
        else
        {
            MasterStatsUpdateRef x = packets[1];
            Assert.That((x.Header.Length, x.MasterLevel, x.MasterExperience, x.MasterExperienceOfNextLevel, x.MasterLevelUpPoints), Is.EqualTo(((byte)32, (ushort)3, 7654321ul, next, (ushort)13)));
            Assert.That(new[] { x.MaximumHealth, x.MaximumMana, x.MaximumShield, x.MaximumAbility }, Is.EqualTo(new[] { 65535, 204, 206, 208 }));
        }

        MasterSkillListRef skills = packets[2];
        Assert.That((skills.MasterSkillCount, packets[2].Length), Is.EqualTo((1u, 24)));
        Assert.That((skills[0].MasterSkillIndex, skills[0].Level, skills[0].DisplayValue, skills[0].DisplayValueOfNextLevel), Is.EqualTo(((byte)0, (byte)2, 6f, 9f)));
    }

    /// <summary>A new level brings new limits.</summary>
    /// <param name="isExtended">Whether the client is an extended one.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task LevelAsync(bool isExtended)
    {
        await this.EnterAsync(isExtended ? Extended : SeasonSix).ConfigureAwait(false);
        var level = await this.ShowOneAsync<IUpdateLevelPlugIn>(v => v.UpdateLevelAsync()).ConfigureAwait(false);
        var master = await this.ShowOneAsync<IUpdateLevelPlugIn>(v => v.UpdateMasterLevelAsync()).ConfigureAwait(false);
        if (isExtended)
        {
            CharacterLevelUpdateExtendedRef x = level;
            Assert.That(new[] { x.Header.Length, x.Level, x.LevelUpPoints, x.MaximumHealth, x.MaximumMana, x.MaximumShield, x.MaximumAbility }, Is.EqualTo(new[] { 32, 50, 12, 70000, 204, 206, 208 }));
            Assert.That(new[] { x.FruitPoints, x.MaximumFruitPoints, x.NegativeFruitPoints, x.MaximumNegativeFruitPoints }, Is.EqualTo(new[] { 14, this.Fruits, 15, this.Fruits }));
            MasterCharacterLevelUpdateExtendedRef y = master;
            Assert.That(new[] { y.Header.Length, y.MasterLevel, y.GainedMasterPoints, y.CurrentMasterPoints, y.MaximumMasterPoints }, Is.EqualTo(new[] { 28, 3, 1, 13, 200 }));
            Assert.That(new[] { y.MaximumHealth, y.MaximumMana, y.MaximumShield, y.MaximumAbility }, Is.EqualTo(new[] { 70000, 204, 206, 208 }));
        }
        else
        {
            CharacterLevelUpdateRef x = level;
            Assert.That(new[] { x.Header.Length, x.Level, x.LevelUpPoints, x.MaximumHealth, x.MaximumMana, x.MaximumShield, x.MaximumAbility }, Is.EqualTo(new[] { 24, 50, 12, 65535, 204, 206, 208 }));
            Assert.That(new[] { x.FruitPoints, x.MaximumFruitPoints, x.NegativeFruitPoints, x.MaximumNegativeFruitPoints }, Is.EqualTo(new[] { 14, this.Fruits, 15, this.Fruits }));
            MasterCharacterLevelUpdateRef y = master;
            Assert.That(new[] { y.Header.Length, y.MasterLevel, y.GainedMasterPoints, y.CurrentMasterPoints, y.MaximumMasterPoints }, Is.EqualTo(new[] { 20, 3, 1, 13, 200 }));
            Assert.That(new[] { y.MaximumHealth, y.MaximumMana, y.MaximumShield, y.MaximumAbility }, Is.EqualTo(new[] { 65535, 204, 206, 208 }));
        }
    }

    /// <summary>Without a character there is nothing to show.</summary>
    [Test]
    public async Task WithoutCharacterAsync()
    {
        foreach (var version in new[] { SeasonSix, Extended, Classic, Oldest })
        {
            this.Player.ClientVersion = version;
            Assert.That(await this.ShowAsync<IUpdateCharacterStatsPlugIn>(v => v.UpdateCharacterStatsAsync()).ConfigureAwait(false), Is.Empty);
            Assert.That(await this.ShowAsync<IUpdateMasterStatsPlugIn>(v => v.SendMasterStatsAsync()).ConfigureAwait(false), Is.Empty);
            Assert.That(await this.ShowAsync<IUpdateMasterSkillsPlugIn>(v => v.UpdateMasterSkillsAsync()).ConfigureAwait(false), Is.Empty);
            Assert.That(await this.ShowAsync<IUpdateLevelPlugIn>(v => v.UpdateLevelAsync()).ConfigureAwait(false), Is.Empty);
            Assert.That(await this.ShowAsync<IUpdateLevelPlugIn>(v => v.UpdateMasterLevelAsync()).ConfigureAwait(false), Is.Empty);
            Assert.That(await this.ShowAsync<IStatIncreaseResultPlugIn>(v => v.StatIncreaseResultAsync(Stats.BaseEnergy, 1)).ConfigureAwait(false), Is.Empty);
        }

        this.Player.ClientVersion = Extended;
        Assert.That(await this.ShowAsync<IUpdateCharacterBaseStatsPlugIn>(v => v.UpdateCharacterBaseStatsAsync()).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>Extended clients get the stats without what items add.</summary>
    [Test]
    public async Task BaseStatsAsync()
    {
        await this.EnterAsync(Extended).ConfigureAwait(false);
        BaseStatsExtendedRef x = await this.ShowOneAsync<IUpdateCharacterBaseStatsPlugIn>(v => v.UpdateCharacterBaseStatsAsync()).ConfigureAwait(false);
        Assert.That(new[] { x.Header.Length, x.Strength, x.Agility, x.Vitality, x.Energy, x.Command }, Is.EqualTo(new[] { 24, 101, 102, 103, 104, 105 }));
    }

    /// <summary>The places of master skills depend on the class.</summary>
    /// <param name="classNumber">The number of the class.</param>
    /// <param name="count">How many of its skills have a place.</param>
    /// <param name="examples">Some skills with their places.</param>
    [TestCase(3, 70, "300:1 362:92 334:51 374:29 495:66 497:70 366:96")]
    [TestCase(7, 71, "300:1 321:29 345:65 346:70 372:103")]
    [TestCase(11, 72, "300:1 334:52 371:106 409:29 432:68 443:94")]
    [TestCase(13, 72, "300:1 334:52 344:66 478:34 497:71 407:93")]
    [TestCase(17, 72, "300:1 361:91 371:107 505:30 520:59 539:101")]
    [TestCase(23, 64, "300:1 372:103 446:30 473:94")]
    [TestCase(25, 63, "325:37 599:37 578:1 616:103 548:29 300:0")]
    [TestCase(2, 0, "300:0")]
    public void MasterSkillPlaces(int classNumber, int count, string examples)
    {
        var characterClass = new Model.CharacterClass { Id = Guid.NewGuid(), Number = (byte)classNumber };
        byte Place(int number, bool isMaster = true) => new Model.Skill { Id = Guid.NewGuid(), Number = (short)number, MasterDefinition = isMaster ? new Model.MasterSkillDefinition { Id = Guid.NewGuid() } : null }.GetMasterSkillIndex(characterClass);
        Assert.That(string.Join(' ', examples.Split(' ').Select(x => $"{x.Split(':')[0]}:{Place(int.Parse(x.Split(':')[0], null))}")), Is.EqualTo(examples));
        var places = Enumerable.Range(0, 1000).Select(x => Place(x)).Where(x => x != 0).ToList();
        Assert.That(places, Has.Count.EqualTo(count).And.All.InRange(1, 108));
        Assert.That(places.Distinct().Count(), Is.EqualTo(classNumber == 25 ? count - 1 : count));
        Assert.That(Place(300, false), Is.Zero);
    }

    /// <summary>The client gets the limit which depends on the stat.</summary>
    /// <param name="number">The number of the stat.</param>
    /// <param name="expected">The expected limit.</param>
    [TestCase(0, 0)]
    [TestCase(1, 0)]
    [TestCase(2, 65535)]
    [TestCase(3, 204)]
    [TestCase(4, 0)]
    public async Task StatIncreaseAsync(int number, int expected)
    {
        var stat = HNMO.GameServer.RemoteView.CharacterStatTypeExtensions.GetAttributeDefinition((Network.Packets.CharacterStatAttribute)number);
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        CharacterStatIncreaseResponseRef x = await this.ShowOneAsync<IStatIncreaseResultPlugIn>(v => v.StatIncreaseResultAsync(stat, 1)).ConfigureAwait(false);
        Assert.That((x.Success, (int)x.Attribute, (int)x.UpdatedDependentMaximumStat, (int)x.UpdatedMaximumShield, (int)x.UpdatedMaximumAbility), Is.EqualTo((true, number, expected, 206, 208)));
        x = await this.ShowOneAsync<IStatIncreaseResultPlugIn>(v => v.StatIncreaseResultAsync(stat, 0)).ConfigureAwait(false);
        Assert.That(x.Success, Is.False);

        var packets = await this.ShowAsync<IStatIncreaseResultPlugIn>(v => v.StatIncreaseResultAsync(stat, 2)).ConfigureAwait(false);
        Assert.That(packets[0], Is.EqualTo(Hex("C1 06 14 01 02 00")), "The old character disappears first.");
        Assert.That(packets[1][..4], Is.EqualTo(Hex("C3 48 F3 03")));
        Assert.That(packets[2], Is.EqualTo(Hex("C4 00 06 F3 10 00")));
        Assert.That(packets[^1], Is.EqualTo(Hex("C3 0F 1C 0F 01 00 00 64 6E 00 00 00 00 00 00")));
        Assert.That((this.Player.PlayerState.CurrentState, this.Player.CurrentMap), Is.EqualTo((PlayerState.ChangingMap, default(GameMap))));
        await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((this.Player.CurrentMap, this.Player.Position), Is.EqualTo((this.World.FirstMap, new Point(100, 110))));
        await this.WaitAsync().ConfigureAwait(false);
        this.Connection.TakePackets();

        this.Player.ClientVersion = Extended;
        CharacterStatIncreaseResponseExtendedRef y = await this.ShowOneAsync<IStatIncreaseResultPlugIn>(v => v.StatIncreaseResultAsync(stat, 2)).ConfigureAwait(false);
        Assert.That(new long[] { (int)y.Attribute, y.AddedAmount, y.UpdatedMaximumHealth, y.UpdatedMaximumMana, y.UpdatedMaximumShield, y.UpdatedMaximumAbility }, Is.EqualTo(new[] { number, 2, 70000, 204, 206, 208 }));
    }

    /// <summary>Changes within a short time come together, and only values which the client shows are sent.</summary>
    [Test]
    public async Task ChangesAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var view = this.Player.ViewPlugIns.GetPlugIn<IUpdateStatsPlugIn>()!;
        await view.UpdateStatsAsync(Stats.CurrentHealth, 1).ConfigureAwait(false);
        await view.UpdateStatsAsync(Stats.CurrentMana, 1).ConfigureAwait(false);
        await view.UpdateStatsAsync(Stats.AttackSpeed, 1).ConfigureAwait(false);
        this.World.Clock.Advance(15);
        await Task.Delay(20).ConfigureAwait(false);
        Assert.That(this.Connection.TakePackets(), Is.Empty);
        await this.WaitAsync().ConfigureAwait(false);
        Assert.That(this.Connection.TakePackets(), Is.EqualTo(new[] { Hex("C1 09 26 FF 00 C9 00 00 CD"), Hex("C1 08 27 FF 00 CB 00 CF") }));

        await view.UpdateStatsAsync(Stats.MaximumShield, 1).ConfigureAwait(false);
        await this.WaitAsync().ConfigureAwait(false);
        Assert.That(this.Connection.TakePackets(), Is.EqualTo(new[] { Hex("C1 09 26 FE FF FF 00 00 CE"), Hex("C1 08 27 FE 00 CC 00 D0") }));

        await view.UpdateStatsAsync(Stats.AttackSpeed, 1).ConfigureAwait(false);
        await view.UpdateStatsAsync(Stats.Level, 1).ConfigureAwait(false);
        await this.WaitAsync().ConfigureAwait(false);
        Assert.That(this.Connection.TakePackets(), Is.Empty);
    }

    /// <summary>Extended clients also get the speeds.</summary>
    [Test]
    public async Task ExtendedChangesAsync()
    {
        await this.EnterAsync(Extended).ConfigureAwait(false);
        foreach (var attribute in new[] { Stats.CurrentHealth, Stats.CurrentShield, Stats.CurrentMana, Stats.CurrentAbility, Stats.AttackSpeed, Stats.MagicSpeed })
        {
            var x = await this.ChangeAsync(attribute).ConfigureAwait(false);
            Assert.That(x[..4], Is.EqualTo(Hex("C1 18 26 FF")));
            CurrentStatsExtendedRef packet = x;
            Assert.That(new[] { packet.Health, packet.Shield, packet.Mana, packet.Ability, packet.AttackSpeed, packet.MagicSpeed }, Is.EqualTo(new[] { 201, 205, 203, 207, 31, 32 }));
        }

        foreach (var attribute in new[] { Stats.MaximumHealth, Stats.MaximumShield, Stats.MaximumMana, Stats.MaximumAbility })
        {
            var x = await this.ChangeAsync(attribute).ConfigureAwait(false);
            Assert.That(x[..4], Is.EqualTo(Hex("C1 14 26 FE")));
            MaximumStatsExtendedRef packet = x;
            Assert.That(new[] { packet.Health, packet.Shield, packet.Mana, packet.Ability }, Is.EqualTo(new[] { 70000, 206, 204, 208 }));
        }
    }

    /// <summary>The client learns by itself when a limit or a speed changes.</summary>
    [Test]
    public async Task ChangedLimitAsync()
    {
        await this.EnterAsync(Extended).ConfigureAwait(false);
        var element = new SimpleElement(5, AggregateType.AddRaw);
        this.Player.Attributes!.AddElement(element, Stats.MaximumMana);
        this.Player.Attributes.AddElement(element, Stats.MagicSpeed);
        await this.WaitAsync().ConfigureAwait(false);
        var packets = this.Connection.TakePackets().OrderBy(x => x[3]).ToList();
        Assert.That(packets, Has.Count.EqualTo(2));
        Assert.That((((MaximumStatsExtendedRef)packets[0]).Mana, ((CurrentStatsExtendedRef)packets[1]).MagicSpeed), Is.EqualTo((209u, (ushort)37)));
    }

    /// <summary>Nothing is sent to a client which isn't in the world any more.</summary>
    /// <param name="isGone">Whether the connection has ended; otherwise only the state is another one.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task LateChangeAsync(bool isGone)
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var view = this.Player.ViewPlugIns.GetPlugIn<IUpdateStatsPlugIn>()!;
        await view.UpdateStatsAsync(Stats.CurrentHealth, 1).ConfigureAwait(false);
        if (isGone)
        {
            await this.Connection.DisconnectAsync().ConfigureAwait(false);
        }
        else
        {
            await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false);
            this.Connection.TakePackets();
        }

        await this.WaitAsync().ConfigureAwait(false);
        Assert.That(this.Connection.TakePackets(), Is.Empty);
    }

    /// <summary>The client knows skills by their place. A free place is used again.</summary>
    [Test]
    public async Task SkillsAsync()
    {
        this.Learn(17, 0, null);
        this.Learn(300, 1, "level");
        this.Learn(260, 0, null);
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        Assert.That(await this.ShowOneAsync<ISkillListViewPlugIn>(v => v.UpdateSkillListAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 0E F3 11 02 00 00 11 00 00 01 04 01 00")));
        var skills = new[] { 30, 31, 32 }.Select(x => new Model.Skill { Id = Guid.NewGuid(), Number = (short)x }).ToList();
        await this.CheckAsync(v => v.AddSkillAsync(skills[0]), "C1 0A F3 11 FE 00 02 1E 00 00").ConfigureAwait(false);
        await this.CheckAsync(v => v.RemoveSkillAsync(this.Character.LearnedSkills.First().Skill!), "C1 0A F3 11 FF 00 00 11 00 00").ConfigureAwait(false);
        await this.CheckAsync(v => v.RemoveSkillAsync(this.Character.LearnedSkills.First().Skill!), null).ConfigureAwait(false);
        await this.CheckAsync(v => v.RemoveSkillAsync(skills[0]), "C1 0A F3 11 FF 00 02 1E 00 00").ConfigureAwait(false);
        await this.CheckAsync(v => v.AddSkillAsync(skills[1]), "C1 0A F3 11 FE 00 00 1F 00 00").ConfigureAwait(false);
        await this.CheckAsync(v => v.AddSkillAsync(skills[2]), "C1 0A F3 11 FE 00 02 20 00 00").ConfigureAwait(false);
        await this.CheckAsync(v => v.AddSkillAsync(skills[0]), "C1 0A F3 11 FE 00 03 1E 00 00").ConfigureAwait(false);
    }

    /// <summary>A free place is only used again when its number is below 255. After that, new skills come at the end.</summary>
    [Test]
    public async Task ManySkillsAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var skills = Enumerable.Range(0, 258).Select(x => new Model.Skill { Id = Guid.NewGuid(), Number = (short)x }).ToArray();
        foreach (var skill in skills[..256])
        {
            _ = await this.ShowOneAsync<ISkillListViewPlugIn>(v => v.AddSkillAsync(skill)).ConfigureAwait(false);
        }

        await this.CheckAsync(v => v.RemoveSkillAsync(skills[255]), "C1 0A F3 11 FF 00 FF FF 00 00").ConfigureAwait(false);
        await this.CheckAsync(v => v.AddSkillAsync(skills[256]), "C1 0A F3 11 FE 00 00 00 01 00").ConfigureAwait(false);
        await this.CheckAsync(v => v.RemoveSkillAsync(skills[254]), "C1 0A F3 11 FF 00 FE FE 00 00").ConfigureAwait(false);
        await this.CheckAsync(v => v.AddSkillAsync(skills[257]), "C1 0A F3 11 FE 00 FE 01 01 00").ConfigureAwait(false);
    }

    /// <summary>Nothing comes any more once the view has ended.</summary>
    /// <param name="isExtended">Whether it's an extended client.</param>
    [Test]
    public async Task ChangesAfterTheEndAsync([Values] bool isExtended)
    {
        await this.EnterAsync(isExtended ? Extended : SeasonSix).ConfigureAwait(false);
        var view = this.Player.ViewPlugIns.GetPlugIn<IUpdateStatsPlugIn>()!;
        await view.UpdateStatsAsync(Stats.CurrentHealth, 1).ConfigureAwait(false);
        await view.UpdateStatsAsync(Stats.MaximumHealth, 1).ConfigureAwait(false);
        ((IDisposable)view).Dispose();
        await this.WaitAsync().ConfigureAwait(false);
        Assert.That(this.Connection.TakePackets(), Is.Empty);
    }

    /// <summary>Older clients get the number of a skill in one byte.</summary>
    /// <param name="episode">The episode of the client.</param>
    [TestCase(75)]
    [TestCase(97)]
    public async Task ClassicSkillsAsync(int episode)
    {
        this.Learn(17, 0, null);
        this.Learn(18, 0, null);
        await this.EnterAsync(new(0, (byte)episode, ClientLanguage.English)).ConfigureAwait(false);
        Assert.That(await this.ShowOneAsync<ISkillListViewPlugIn>(v => v.UpdateSkillListAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 0B F3 11 02 00 11 00 01 12 00")));
        var skill = new Model.Skill { Id = Guid.NewGuid(), Number = 30 };
        var added = await this.ShowOneAsync<ISkillListViewPlugIn>(v => v.AddSkillAsync(skill)).ConfigureAwait(false);
        Assert.That((added.Length, added[5], added[6]), Is.EqualTo((8, (byte)2, (byte)30)));
        var removed = await this.ShowOneAsync<ISkillListViewPlugIn>(v => v.RemoveSkillAsync(skill)).ConfigureAwait(false);
        Assert.That((removed[5], removed[6]), Is.EqualTo(((byte)2, (byte)30)));
    }

    /// <summary>The new level of a master skill, with the present and the next value.</summary>
    [Test]
    public async Task MasterSkillLevelAsync()
    {
        this.Learn(300, 2, "level * 3");
        var entry = this.Character.LearnedSkills.Single();
        Assert.That(await this.ShowAsync<IMasterSkillLevelChangedPlugIn>(v => v.MasterSkillLevelChangedAsync(entry)).ConfigureAwait(false), Is.Empty);
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        MasterSkillLevelUpdateRef x = await this.ShowOneAsync<IMasterSkillLevelChangedPlugIn>(v => v.MasterSkillLevelChangedAsync(entry)).ConfigureAwait(false);
        Assert.That((x.Header.Length, x.Success, x.MasterLevelUpPoints, x.MasterSkillIndex, x.MasterSkillNumber), Is.EqualTo(((byte)28, true, (ushort)13, (byte)0, (ushort)300)));
        Assert.That((x.Level, x.DisplayValue, x.DisplayValueOfNextLevel), Is.EqualTo(((byte)2, 6f, 9f)));
    }

    private ulong NextExperience(int level) => (ulong)ExperienceTables.CreateNormal(400)[level];

    private async Task<byte[]> ChangeAsync(AttributeDefinition attribute)
    {
        await this.Player.ViewPlugIns.GetPlugIn<IUpdateStatsPlugIn>()!.UpdateStatsAsync(attribute, 1).ConfigureAwait(false);
        await this.WaitAsync().ConfigureAwait(false);
        return this.Connection.TakePackets().Single();
    }

    private async Task CheckAsync(Func<ISkillListViewPlugIn, ValueTask> action, string? expected)
        => Assert.That(await this.ShowAsync(action).ConfigureAwait(false), Is.EqualTo(expected is null ? [] : new[] { Hex(expected) }));

    private void Learn(int number, int level, string? formula)
    {
        var skill = new Model.Skill { Id = Guid.NewGuid(), Number = (short)number };
        if (formula is not null)
        {
            skill.MasterDefinition = new Model.MasterSkillDefinition { Id = Guid.NewGuid(), ValueFormula = formula, DisplayValueFormula = formula, MaximumLevel = 20 };
        }

        this.Character.LearnedSkills.Add(new Model.SkillEntry { Id = Guid.NewGuid(), Skill = skill, Level = level });
    }
}
