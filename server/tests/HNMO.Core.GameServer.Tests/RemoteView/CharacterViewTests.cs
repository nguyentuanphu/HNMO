// <copyright file="CharacterViewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Character;
using HNMO.GameServer.RemoteView;
using HNMO.GameServer.RemoteView.Character;
using HNMO.Interfaces;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Pathfinding;
using CharacterStatus = HNMO.DataModel.Entities.CharacterStatus;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the views of characters without their stats.</summary>
[TestFixture]
internal class CharacterViewTests : ViewTestBase
{
    /// <summary>A client which knows only two bytes gets much experience in parts.</summary>
    /// <param name="gained">The experience.</param>
    /// <param name="expected">The expected parts.</param>
    [TestCase(0)]
    [TestCase(-5)]
    [TestCase(1, 1)]
    [TestCase(65535, 65535)]
    [TestCase(65536, 65535, 1)]
    [TestCase(150000, 65535, 65535, 18930)]
    public async Task ExperienceAsync(int gained, params int[] expected)
    {
        var killed = Killed(0x0102, 70000, 5, this.Player);
        var packets = await this.ShowAsync<IAddExperiencePlugIn>(x => x.AddExperienceAsync(gained, killed, ExperienceType.Normal)).ConfigureAwait(false);
        Assert.That(packets.Select(x => ((ExperienceGainedRef)x).AddedExperience), Is.EqualTo(expected));
        Assert.That(packets, Is.All.Matches<byte[]>(x => x is [0xC3, 9, 0x16, 0x81, 0x02, _, _, 0xFF, 0xFF]));
    }

    /// <summary>Without a killed object only the mark is sent.</summary>
    [Test]
    public async Task ExperienceForNothingAsync()
        => Assert.That(await this.ShowOneAsync<IAddExperiencePlugIn>(x => x.AddExperienceAsync(258, null, ExperienceType.Normal)).ConfigureAwait(false), Is.EqualTo(Hex("C3 09 16 80 00 01 02 00 00")));

    /// <summary>Extended clients get everything at once, and why there is none.</summary>
    /// <param name="type">The kind.</param>
    /// <param name="expected">The expected number.</param>
    [TestCase(ExperienceType.Normal, 1)]
    [TestCase(ExperienceType.Master, 2)]
    [TestCase(ExperienceType.MaxLevelReached, 16)]
    [TestCase(ExperienceType.MaxMasterLevelReached, 32)]
    [TestCase(ExperienceType.MonsterLevelTooLowForMasterExperience, 33)]
    [TestCase(ExperienceType.Undefined, 0)]
    public async Task ExtendedExperienceAsync(ExperienceType type, int expected)
    {
        this.Player.ClientVersion = Extended;
        var killed = Killed(0x0102, 70000, 5, this.Player);
        ExperienceGainedExtendedRef packet = await this.ShowOneAsync<IAddExperiencePlugIn>(x => x.AddExperienceAsync(150000, killed, type)).ConfigureAwait(false);
        Assert.That(((int)packet.Type, packet.AddedExperience, packet.DamageOfLastHit), Is.EqualTo((expected, 150000u, 70005u)));
        Assert.That((packet.KilledObjectId, packet.KillerObjectId), Is.EqualTo(((ushort)0x8102, (ushort)0x0200)));
        packet = await this.ShowOneAsync<IAddExperiencePlugIn>(x => x.AddExperienceAsync(-1, null, type)).ConfigureAwait(false);
        Assert.That((packet.AddedExperience, packet.DamageOfLastHit, packet.KilledObjectId, packet.KillerObjectId), Is.EqualTo((0u, 0u, (ushort)0, (ushort)0)));
    }

    /// <summary>The keys are sent as they were saved, and only if there are any.</summary>
    [Test]
    public async Task KeysAsync()
    {
        this.Character.KeyConfiguration = [7, 8, 9];
        Assert.That(await this.ShowAsync<IApplyKeyConfigurationPlugIn>(x => x.ApplyKeyConfigurationAsync()).ConfigureAwait(false), Is.Empty);
        var expected = Hex("C1 07 F3 30 07 08 09");
        Assert.That((await this.EnterAsync(SeasonSix).ConfigureAwait(false)).Count(x => x.SequenceEqual(expected)), Is.EqualTo(1));
        Assert.That(await this.ShowOneAsync<IApplyKeyConfigurationPlugIn>(x => x.ApplyKeyConfigurationAsync()).ConfigureAwait(false), Is.EqualTo(expected));
        this.Character.KeyConfiguration = [];
        Assert.That(await this.ShowAsync<IApplyKeyConfigurationPlugIn>(x => x.ApplyKeyConfigurationAsync()).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>Small packets of the list of characters.</summary>
    [Test]
    public async Task SelectionAsync()
    {
        Assert.That(await this.ShowOneAsync<ICharacterFocusedPlugIn>(x => x.CharacterFocusedAsync(this.Character)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC1, 15, 0xF3, 0x15, .. "Tester"u8, 0, 0, 0, 0, 0]));
        Assert.That(await this.ShowOneAsync<IShowCharacterCreationFailedPlugIn>(x => x.ShowCharacterCreationFailedAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 F3 01 00")));
        foreach (var (result, number) in new[] { (CharacterDeleteResult.Unsuccessful, 0), (CharacterDeleteResult.Successful, 1), (CharacterDeleteResult.WrongSecurityCode, 2) })
        {
            Assert.That(await this.ShowOneAsync<IShowCharacterDeleteResponsePlugIn>(x => x.ShowCharacterDeleteResponseAsync(result)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC1, 5, 0xF3, 2, (byte)number]));
        }
    }

    /// <summary>The client knows the numbers of the results of fruits.</summary>
    /// <param name="result">The result.</param>
    /// <param name="expected">The expected number.</param>
    [TestCase(FruitConsumptionResult.PlusSuccess, 0)]
    [TestCase(FruitConsumptionResult.PlusFailed, 1)]
    [TestCase(FruitConsumptionResult.PlusPrevented, 2)]
    [TestCase(FruitConsumptionResult.MinusSuccess, 3)]
    [TestCase(FruitConsumptionResult.MinusFailed, 4)]
    [TestCase(FruitConsumptionResult.MinusPrevented, 5)]
    [TestCase(FruitConsumptionResult.MinusSuccessCashShopFruit, 6)]
    [TestCase(FruitConsumptionResult.PreventedByEquippedItems, 16)]
    [TestCase(FruitConsumptionResult.PlusPreventedByMaximum, 33)]
    [TestCase(FruitConsumptionResult.MinusPreventedByMaximum, 37)]
    [TestCase(FruitConsumptionResult.MinusPreventedByDefault, 38)]
    public async Task FruitResultAsync(FruitConsumptionResult result, int expected)
        => Assert.That((await this.ShowOneAsync<IFruitConsumptionResponsePlugIn>(x => x.ShowResponseAsync(result, 3, Stats.BaseStrength)).ConfigureAwait(false))[3], Is.EqualTo(expected));

    /// <summary>Fruits have their own numbers for the stats, and points use other ones.</summary>
    [Test]
    public async Task StatNumbersAsync()
    {
        var stats = new[] { (Stats.BaseStrength, 3), (Stats.BaseAgility, 2), (Stats.BaseVitality, 1), (Stats.BaseEnergy, 0), (Stats.BaseLeadership, 4) };
        for (var i = 0; i < stats.Length; i++)
        {
            var (stat, number) = stats[i];
            var packet = await this.ShowOneAsync<IFruitConsumptionResponsePlugIn>(x => x.ShowResponseAsync(FruitConsumptionResult.PlusSuccess, 3, stat)).ConfigureAwait(false);
            Assert.That(packet, Is.EqualTo((byte[])[0xC1, 7, 0x2C, 0, 3, 0, (byte)number]));
            Assert.That((stat.GetCharacterStatAttribute(), ((CharacterStatAttribute)i).GetAttributeDefinition()), Is.EqualTo(((CharacterStatAttribute)i, stat)));
        }

        Assert.That(() => ((CharacterStatAttribute)5).GetAttributeDefinition(), Throws.InstanceOf<ArgumentOutOfRangeException>());
        Assert.That(() => Stats.MaximumHealth.GetCharacterStatAttribute(), Throws.InstanceOf<ArgumentOutOfRangeException>());
    }

    /// <summary>Commands and effects with their numbers.</summary>
    [Test]
    public async Task EffectsAsync()
    {
        Assert.That(await this.ShowOneAsync<IShowDialogPlugIn>(x => x.ShowDialogAsync(1, 7)).ConfigureAwait(false), Is.EqualTo(Hex("C1 07 F3 40 01 07 00")));
        foreach (var (effect, number) in new[] { (EffectType.ShieldPotion, 3), (EffectType.LevelUp, 16), (EffectType.ShieldBurst, 17) })
        {
            Assert.That(await this.ShowOneAsync<IShowEffectPlugIn>(x => x.ShowEffectAsync(this.Player, effect)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC1, 6, 0x48, 2, 0, (byte)number]));
        }

        var target = Killed(0x0102, 1, 1, this.Player);
        Assert.That(await this.ShowOneAsync<IShowEffectPlugIn>(x => x.ShowEffectAsync(target, EffectType.Swirl)).ConfigureAwait(false), Is.EqualTo(Hex("C1 07 F3 40 3A 01 02")));
        Assert.That(await this.ShowAsync<IShowEffectPlugIn>(x => x.ShowEffectAsync(target, EffectType.Undefined)).ConfigureAwait(false), Is.Empty);
        foreach (var (effect, number) in new[] { (ItemDropEffect.Fireworks, 0), (ItemDropEffect.ChristmasFireworks, 59), (ItemDropEffect.FanfareSound, 2) })
        {
            Assert.That(await this.ShowOneAsync<IShowItemDropEffectPlugIn>(x => x.ShowEffectAsync(effect, new Point(5, 6))).ConfigureAwait(false), Is.EqualTo((byte[])[0xC1, 7, 0xF3, 0x40, (byte)number, 5, 6]));
        }

        Assert.That(await this.ShowAsync<IShowItemDropEffectPlugIn>(x => x.ShowEffectAsync(ItemDropEffect.Swirl, new Point(5, 6))).ConfigureAwait(false), Is.Empty);
        Assert.That(await this.ShowAsync<IShowItemDropEffectPlugIn>(x => x.ShowEffectAsync(ItemDropEffect.Undefined, new Point(5, 6))).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>The client sees the own character and others with their numbers.</summary>
    [Test]
    public async Task HeroStateAsync()
    {
        Assert.That(await this.ShowAsync<IUpdateCharacterHeroStatePlugIn>(x => x.UpdateCharacterHeroStateAsync(this.Player)).ConfigureAwait(false), Is.Empty);
        this.Character.State = HeroState.PlayerKiller1stStage;
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        Assert.That(await this.ShowOneAsync<IUpdateCharacterHeroStatePlugIn>(x => x.UpdateCharacterHeroStateAsync(this.Player)).ConfigureAwait(false), Is.EqualTo(Hex("C1 07 F3 08 02 00 05")));
        var (other, _) = await this.World.EnterAsync().ConfigureAwait(false);
        var id = ((IIdentifiable)other).Id;
        var packet = await this.ShowAsync<IUpdateCharacterHeroStatePlugIn>(x => x.UpdateCharacterHeroStateAsync(other)).ConfigureAwait(false);
        Assert.That(packet[^1][4..6], Is.EqualTo(new[] { (byte)(id >> 8), (byte)id }));
    }

    /// <summary>A new character appears with its class and its place.</summary>
    [Test]
    public async Task CreatedCharacterAsync()
    {
        (this.Character.CharacterSlot, this.Character.CharacterStatus, this.World.Class.Number) = (3, CharacterStatus.GameMaster, 4);
        this.SetStat(Stats.Level, 220);
        CharacterCreationSuccessfulRef packet = await this.ShowOneAsync<IShowCreatedCharacterPlugIn>(x => x.ShowCreatedCharacterAsync(this.Character)).ConfigureAwait(false);
        Assert.That((packet.Header.Length, packet.Success, packet.CharacterName, packet.CharacterSlot), Is.EqualTo(((byte)42, true, "Tester", (byte)3)));
        Assert.That((packet.Level, (int)packet.Class, packet.CharacterStatus), Is.EqualTo(((ushort)220, 4, (byte)32)));
    }

    /// <summary>Season clients see which classes they can choose, and their characters in the order of the places.</summary>
    /// <param name="isExtended">Whether the client is an extended one.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task CharacterListAsync(bool isExtended)
    {
        this.Player.ClientVersion = isExtended ? Extended : SeasonSix;
        this.PrepareList();
        var packets = await this.ShowAsync<IShowCharacterListPlugIn>(x => x.ShowCharacterListAsync()).ConfigureAwait(false);
        Assert.That(packets, Has.Count.EqualTo(2));
        Assert.That(packets[0], Is.EqualTo(Hex("C1 05 DE 00 05")));
        Assert.That(packets[1][..8], Is.EqualTo((byte[])[0xC1, (byte)(isExtended ? 96 : 76), 0xF3, 0, 5, 0, 2, 1]));
        if (isExtended)
        {
            CharacterListExtendedRef list = packets[1];
            Assert.That((list[0].SlotIndex, list[0].Name, list[0].Level, list[0].Status, list[0].GuildPosition), Is.EqualTo(((byte)1, "Other", (ushort)400, Network.Packets.ServerToClient.CharacterStatus.Banned, GuildMemberRole.BattleMaster)));
            Assert.That((list[1].SlotIndex, list[1].Name, list[1].Level, list[1].GuildPosition), Is.EqualTo(((byte)4, "Tester", (ushort)1, GuildMemberRole.Undefined)));
            Assert.That(list[0].Appearance.ToArray(), Is.EqualTo(this.Appearance(27)));
        }
        else
        {
            CharacterListRef list = packets[1];
            Assert.That((list[0].SlotIndex, list[0].Name, list[0].Level, list[0].Status, list[0].GuildPosition), Is.EqualTo(((byte)1, "Other", (ushort)400, Network.Packets.ServerToClient.CharacterStatus.Banned, GuildMemberRole.BattleMaster)));
            Assert.That((list[1].SlotIndex, list[1].Name, list[1].Level, list[1].GuildPosition), Is.EqualTo(((byte)4, "Tester", (ushort)1, GuildMemberRole.Undefined)));
            Assert.That(list[0].Appearance.ToArray(), Is.EqualTo(this.Appearance(18)));
        }
    }

    /// <summary>Older clients get only the characters.</summary>
    /// <param name="isOldest">Whether the client is one of the oldest version.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ClassicCharacterListAsync(bool isOldest)
    {
        this.Player.ClientVersion = isOldest ? Oldest : Classic;
        this.PrepareList();
        var packet = await this.ShowOneAsync<IShowCharacterListPlugIn>(x => x.ShowCharacterListAsync()).ConfigureAwait(false);
        Assert.That(packet[..5], Is.EqualTo((byte[])[0xC1, (byte)(isOldest ? 53 : 57), 0xF3, 0, 2]));
        if (isOldest)
        {
            CharacterList075Ref list = packet;
            Assert.That((list[0].SlotIndex, list[0].Name, list[0].Level, list[0].Status), Is.EqualTo(((byte)1, "Other", (ushort)400, Network.Packets.ServerToClient.CharacterStatus.Banned)));
            Assert.That((list[1].Name, list[0].Appearance.ToArray()), Is.EqualTo(("Tester", this.Appearance(list[0].Appearance.Length))));
        }
        else
        {
            CharacterList095Ref list = packet;
            Assert.That((list[0].SlotIndex, list[0].Name, list[0].Level, list[0].Status), Is.EqualTo(((byte)1, "Other", (ushort)400, Network.Packets.ServerToClient.CharacterStatus.Banned)));
            Assert.That((list[1].Name, list[0].Appearance.ToArray()), Is.EqualTo(("Tester", this.Appearance(list[0].Appearance.Length))));
        }
    }

    /// <summary>Nobody is logged in, so there is no list.</summary>
    [Test]
    public async Task ListWithoutAccountAsync()
    {
        foreach (var version in new[] { SeasonSix, Extended, Classic, Oldest })
        {
            this.Player.ClientVersion = version;
            this.Player.Account = null;
            Assert.That(await this.ShowAsync<IShowCharacterListPlugIn>(x => x.ShowCharacterListAsync()).ConfigureAwait(false), Is.Empty);
        }
    }

    /// <summary>The numbers of the positions in a guild differ from those of the server.</summary>
    /// <param name="position">The position.</param>
    /// <param name="expected">The expected number.</param>
    [TestCase(null, 255)]
    [TestCase(GuildPosition.Undefined, 255)]
    [TestCase(GuildPosition.NormalMember, 0)]
    [TestCase(GuildPosition.GuildMaster, 128)]
    [TestCase(GuildPosition.BattleMaster, 32)]
    [TestCase(GuildPosition.AssistantMaster, 64)]
    public async Task GuildPositionAsync(GuildPosition? position, int expected)
    {
        this.World.Servers.Answers[nameof(IGuildServer.GetGuildPositionAsync)] = _ => position;
        var packets = await this.ShowAsync<IShowCharacterListPlugIn>(x => x.ShowCharacterListAsync()).ConfigureAwait(false);
        CharacterListRef list = packets[1];
        Assert.That((int)list[0].GuildPosition, Is.EqualTo(expected));
    }

    /// <summary>The client knows three kinds of status.</summary>
    [Test]
    public void Status()
    {
        Assert.That(Enum.GetValues<CharacterStatus>().Select(x => (int)x.Convert()), Is.EqualTo(new[] { 0, 1, 32 }));
        Assert.That(() => ((CharacterStatus)7).Convert(), Throws.InstanceOf<ArgumentOutOfRangeException>());
    }

    /// <summary>A character shows only what it wears, and only options which others can see.</summary>
    [Test]
    public void AppearanceOfCharacter()
    {
        var visible = new Model.ItemOptionType { Id = Guid.NewGuid(), IsVisible = true };
        var hidden = new Model.ItemOptionType { Id = Guid.NewGuid() };
        var item = ModelBuilder.Item(ModelBuilder.Definition(2), 7, (Option(visible), 0), (Option(visible), 0), (Option(hidden), 0));
        item.ItemSlot = 2;
        var stored = ModelBuilder.Item(ModelBuilder.Definition(2));
        stored.ItemSlot = 12;
        this.Character.Inventory!.Items.Add(item);
        this.Character.Inventory.Items.Add(stored);
        this.Character.Pose = CharacterPose.Sitting;
        this.Character.CharacterStatus = CharacterStatus.GameMaster;
        var look = new CharacterAppearanceDataAdapter(this.Character);
        var worn = look.EquippedItems.Single();
        Assert.That((worn.ItemSlot, worn.Level, worn.Definition), Is.EqualTo(((byte)2, (byte)7, item.Definition)));
        Assert.That(worn.VisibleOptions.Single() == visible, Is.True);
        Assert.That((look.Pose, look.CharacterStatus, look.CharacterClass, look.FullAncientSetEquipped), Is.EqualTo((CharacterPose.Sitting, CharacterStatus.GameMaster, this.World.Class, false)));
        this.Character.Inventory = null;
        Assert.That(new CharacterAppearanceDataAdapter(this.Character).EquippedItems, Is.Empty);

        static Model.IncreasableItemOption Option(ItemOptionType type) => new() { Id = Guid.NewGuid(), OptionType = type };
    }

    /// <summary>The space in the list has only four bits, so that a game master looks like everybody there.</summary>
    [Test]
    public async Task GameMasterInListAsync()
    {
        this.Character.CharacterStatus = CharacterStatus.GameMaster;
        CharacterListRef list = (await this.ShowAsync<IShowCharacterListPlugIn>(x => x.ShowCharacterListAsync()).ConfigureAwait(false))[1];
        Assert.That((list[0].Status, list[0].IsItemBlockActive), Is.EqualTo((Network.Packets.ServerToClient.CharacterStatus.Normal, false)));
    }

    /// <summary>Who wears a whole ancient set is shown with it.</summary>
    /// <param name="isWorn">Whether it's worn.</param>
    [Test]
    public void AncientSet([Values] bool isWorn)
    {
        var item = ModelBuilder.Item(new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 7, Number = 1, Width = 2, Height = 2 }, 0);
        var piece = new Model.ItemOfItemSet { Id = Guid.NewGuid(), AncientSetDiscriminator = 1, ItemDefinition = item.Definition, ItemSetGroup = new Model.ItemSetGroup { Id = Guid.NewGuid() } };
        piece.ItemSetGroup.Items.Add(piece);
        item.ItemSetGroups.Add(piece);
        item.ItemSlot = isWorn ? (byte)2 : (byte)12;
        this.Character.Inventory!.Items.Add(item);
        Assert.That(new CharacterAppearanceDataAdapter(this.Character).FullAncientSetEquipped, Is.EqualTo(isWorn));
    }

    private byte[] Appearance(int length)
    {
        var result = new byte[length];
        this.Player.ViewPlugIns.GetPlugIn<IAppearanceSerializer>()!.WriteAppearanceData(result, new CharacterAppearanceDataAdapter(this.Account.Characters.First(x => x.CharacterSlot == 1)), false);
        Assert.That(result, Has.Some.Not.Zero);
        return result;
    }

    /// <summary>Makes two characters, and classes of which one is unlocked and one is reached.</summary>
    private void PrepareList()
    {
        var other = this.World.Character();
        (other.Name, other.CharacterSlot, other.CharacterStatus, other.Pose) = ("Other", 1, CharacterStatus.Banned, CharacterPose.Sitting);
        other.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.Level), 400) { Id = Guid.NewGuid() });
        this.Character.CharacterSlot = 4;
        this.Account.Characters.Add(other);
        this.Account.IsVaultExtended = true;
        this.World.Servers.Answers[nameof(IGuildServer.GetGuildPositionAsync)] = x => x[0] is Guid id && id == other.Id ? GuildPosition.BattleMaster : null;
        this.World.Class.Number = 4;
        foreach (var (flag, level, canGetCreated) in new[] { (1, 220, true), (2, 401, true), (4, 401, true), (8, 0, false) })
        {
            var characterClass = new Model.CharacterClass { Id = Guid.NewGuid(), CreationAllowedFlag = (byte)flag, LevelRequirementByCreation = (short)level, CanGetCreated = canGetCreated };
            this.World.Configuration.CharacterClasses.Add(characterClass);
            if (flag == 4)
            {
                this.Account.UnlockedCharacterClasses.Add(characterClass);
            }
        }
    }

    /// <summary>The level in the list is at least 1, also if none was stored.</summary>
    /// <param name="level">The stored level.</param>
    /// <param name="expected">The expected level.</param>
    [TestCase(null, 1)]
    [TestCase(0, 1)]
    [TestCase(1, 1)]
    [TestCase(400, 400)]
    [TestCase(70000, 65535)]
    public async Task LevelAsync(int? level, int expected)
    {
        this.Character.Attributes.Remove(this.Character.Attributes.First(x => x.Definition == Stats.Level));
        if (level is { } value)
        {
            this.SetStat(Stats.Level, value);
        }

        CharacterCreationSuccessfulRef packet = await this.ShowOneAsync<IShowCreatedCharacterPlugIn>(x => x.ShowCreatedCharacterAsync(this.Character)).ConfigureAwait(false);
        Assert.That(packet.Level, Is.EqualTo(expected));
    }

    /// <summary>More points than the packet can hold are shown as the largest number.</summary>
    [Test]
    public async Task ManyPointsAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        this.Character.LevelUpPoints = 70000;
        CharacterLevelUpdateRef packet = await this.ShowOneAsync<IUpdateLevelPlugIn>(x => x.UpdateLevelAsync()).ConfigureAwait(false);
        Assert.That(packet.LevelUpPoints, Is.EqualTo(65535));
    }
}
