// <copyright file="FightViewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using System.Reflection;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Views.Pet;
using HNMO.GameLogic.Views.World;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.Packets.ServerToClient;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests what the client gets to know about hits, skills, effects and pets.</summary>
[TestFixture]
internal class FightViewTests : ViewTestBase
{
    private static readonly ClientVersion ExtendedVietnamese = new(106, 3, ClientLanguage.Vietnamese);

    private static readonly ClientVersion Classic095 = new(0, 95, ClientLanguage.English);

    /// <summary>The code of a hit depends on the season and the language.</summary>
    /// <param name="season">The season.</param>
    /// <param name="language">The language.</param>
    /// <param name="code">The expected code.</param>
    [TestCase(0, ClientLanguage.English, 0x15)]
    [TestCase(0, ClientLanguage.Vietnamese, 0x15)]
    [TestCase(1, ClientLanguage.English, 0x11)]
    [TestCase(6, ClientLanguage.Invariant, 0x11)]
    [TestCase(6, ClientLanguage.Japanese, 0xD6)]
    [TestCase(6, ClientLanguage.Vietnamese, 0xDC)]
    [TestCase(6, ClientLanguage.Chinese, 0xD0)]
    [TestCase(6, ClientLanguage.Filipino, 0xDF)]
    [TestCase(6, ClientLanguage.Korean, 0xDF)]
    [TestCase(6, ClientLanguage.Thai, 0xD2)]
    public async Task HitCodeAsync(int season, ClientLanguage language, int code)
    {
        this.Player.ClientVersion = new((byte)season, 3, language);
        var packet = await this.ShowOneAsync<IShowHitPlugIn>(x => x.ShowHitAsync(Target(0x0102), new(0x0304, 0x0506, default))).ConfigureAwait(false);
        Assert.That(packet, Is.EqualTo(Hex($"C1 0A {code:X2} 01 02 03 04 00 05 06")));
    }

    /// <summary>Large damage comes in several packets, and a miss in one.</summary>
    /// <param name="health">The damage to the health.</param>
    /// <param name="shield">The damage to the shield.</param>
    /// <param name="expected">The expected parts.</param>
    [TestCase(0u, 0u, "0/0")]
    [TestCase(65535u, 0u, "65535/0")]
    [TestCase(65536u, 5u, "65535/5 1/0")]
    [TestCase(1u, 131071u, "1/65535 0/65535 0/1")]
    public async Task LargeHitAsync(uint health, uint shield, string expected)
    {
        foreach (var version in new[] { SeasonSix, Classic, Oldest, ExtendedVietnamese })
        {
            this.Player.ClientVersion = version;
            var packets = await this.ShowAsync<IShowHitPlugIn>(x => x.ShowHitAsync(this.Player, new(health, shield, DamageAttributes.Critical))).ConfigureAwait(false);
            Assert.That(string.Join(' ', packets.Select(Read)), Is.EqualTo(expected));
        }

        static string Read(byte[] packet)
        {
            ObjectHitRef hit = packet.AsSpan();
            Assert.That((hit.ObjectId, hit.Kind), Is.EqualTo(((ushort)0x0200, DamageKind.CriticalBlue)));
            return $"{hit.HealthDamage}/{hit.ShieldDamage}";
        }
    }

    /// <summary>Only the English extended client gets the packet with large numbers.</summary>
    [Test]
    public async Task ExtendedHitAsync()
    {
        this.Player.ClientVersion = Extended;
        var packet = await this.ShowOneAsync<IShowHitPlugIn>(x => x.ShowHitAsync(Target(0x0102, 50, 200, 30, 40), new(0x01020304, 0x05060708, DamageAttributes.Excellent | DamageAttributes.Double) { CausesHitShock = true })).ConfigureAwait(false);
        Assert.That(packet, Is.EqualTo(Hex("C1 10 11 42 02 81 3F BC 04 03 02 01 08 07 06 05")));
    }

    /// <summary>The extended client learns how much of the health and the shield is left.</summary>
    /// <param name="current">What is left.</param>
    /// <param name="maximum">The highest value.</param>
    /// <param name="expected">The byte in the packet.</param>
    [TestCase(100, 100, 250)]
    [TestCase(1, 500, 1)]
    [TestCase(0.9f, 500, 0)]
    [TestCase(3, 500, 2)]
    [TestCase(0, 100, 0)]
    [TestCase(-1, 100, 0)]
    [TestCase(0, 0, 255)]
    [TestCase(5, 0, 255)]
    [TestCase(5, float.NaN, 255)]
    [TestCase(float.NaN, 100, 0)]
    [TestCase(200, 100, 250)]
    public async Task StatusAsync(float current, float maximum, int expected)
    {
        this.Player.ClientVersion = Extended;
        var health = await this.ShowOneAsync<IShowHitPlugIn>(x => x.ShowHitAsync(Target(1, current, maximum, 40, 100), new(1, 0, default))).ConfigureAwait(false);
        Assert.That((health[6], health[7]), Is.EqualTo(((byte)expected, (byte)100)));
        var shield = await this.ShowOneAsync<IShowHitPlugIn>(x => x.ShowHitAsync(Target(1, 40, 100, current, maximum), new(1, 0, default))).ConfigureAwait(false);
        Assert.That((shield[6], shield[7]), Is.EqualTo(((byte)100, (byte)expected)));
    }

    /// <summary>A hit shock is a mark in the number of the target, in each packet of the hit.</summary>
    [Test]
    public async Task HitShockAsync()
    {
        var packets = await this.ShowAsync<IShowHitPlugIn>(x => x.ShowHitAsync(Target(0x0102), new(65536, 0, default) { CausesHitShock = true })).ConfigureAwait(false);
        Assert.That(packets.Select(x => x[3]), Is.EqualTo((byte[])[0x81, 0x81]));
        Assert.That(packets[0][4], Is.EqualTo(2));
    }

    /// <summary>The kind of the damage follows from the attributes of the hit.</summary>
    /// <param name="attributes">The attributes.</param>
    /// <param name="expected">The byte in the packet.</param>
    [TestCase(DamageAttributes.Undefined, 0)]
    [TestCase(DamageAttributes.IgnoreDefense | DamageAttributes.Excellent, 1)]
    [TestCase(DamageAttributes.Excellent | DamageAttributes.Critical, 2)]
    [TestCase(DamageAttributes.Critical | DamageAttributes.Reflected, 3)]
    [TestCase(DamageAttributes.Reflected | DamageAttributes.Poison, 4)]
    [TestCase(DamageAttributes.Poison, 5)]
    [TestCase(DamageAttributes.Double, 0x40)]
    [TestCase(DamageAttributes.Triple, 0x80)]
    [TestCase(DamageAttributes.Combo, 0x80)]
    [TestCase(DamageAttributes.Combo | DamageAttributes.Triple | DamageAttributes.Double | DamageAttributes.Poison, 0xC5)]
    [TestCase(DamageAttributes.StreakHit, 0x10)]
    [TestCase(DamageAttributes.StreakFinalHit | DamageAttributes.Critical, 0x23)]
    public async Task HitKindAsync(DamageAttributes attributes, int expected)
    {
        this.Player.ClientVersion = Extended;
        Assert.That((await this.ShowOneAsync<IShowHitPlugIn>(x => x.ShowHitAsync(Target(1, 1, 1, 1, 1), new(1, 0, attributes))).ConfigureAwait(false))[3], Is.EqualTo(expected));
        this.Player.ClientVersion = SeasonSix;
        var packet = await this.ShowOneAsync<IShowHitPlugIn>(x => x.ShowHitAsync(Target(1), new(1, 0, attributes))).ConfigureAwait(false);
        Assert.That(packet[7], Is.EqualTo(expected));
    }

    /// <summary>A death shows who died and who did it.</summary>
    [Test]
    public async Task DeathAsync()
    {
        Assert.That(await this.ShowOneAsync<IObjectGotKilledPlugIn>(x => x.ObjectGotKilledAsync(Target(0x0102), this.Player)).ConfigureAwait(false), Is.EqualTo(Hex("C1 09 17 01 02 00 00 02 00")));
        Assert.That(await this.ShowOneAsync<IObjectGotKilledPlugIn>(x => x.ObjectGotKilledAsync(this.Player, null)).ConfigureAwait(false), Is.EqualTo(Hex("C1 09 17 02 00 00 00 00 00")));
    }

    /// <summary>All versions get animations in the same way.</summary>
    [Test]
    public async Task AnimationAsync()
    {
        foreach (var version in new[] { SeasonSix, Extended, Classic, new(0, 90, ClientLanguage.English), new(0, 89, ClientLanguage.English), Oldest })
        {
            this.Player.ClientVersion = version;
            Assert.That(await this.ShowOneAsync<IShowAnimationPlugIn>(x => x.ShowAnimationAsync(this.Player, 0x78, Target(0x0304), Direction.South)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 09 18 02 00 {(int)Direction.South - 1:X2} 78 03 04")));
            Assert.That(await this.ShowOneAsync<IShowAnimationPlugIn>(x => x.ShowAnimationAsync(this.Player, 1, null, Direction.Undefined)).ConfigureAwait(false), Is.EqualTo(Hex("C1 09 18 02 00 00 01 00 00")));
            Assert.That(await this.ShowOneAsync<IShowAnimationPlugIn>(x => x.ShowMonsterAttackAnimationAsync(Target(0x0102), this.Player, Direction.West)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 09 18 01 02 00 {(version is { Season: 0, Episode: < 90 } ? 100 : 120):X2} 02 00")));
            Assert.That((await this.ShowOneAsync<IShowAnimationPlugIn>(x => x.ShowMonsterAttackAnimationAsync(Target(0x0102), null, Direction.West)).ConfigureAwait(false))[7..], Is.EqualTo(Hex("00 00")));
            Assert.That(this.Player.ViewPlugIns.GetPlugIn<IShowAnimationPlugIn>()!.GetType().Name, Is.EqualTo(version is { Season: 0, Episode: < 90 } ? "ShowAnimationPlugIn075" : "ShowAnimationPlugIn"));
        }
    }

    /// <summary>A skill on somebody is shown in the way of each version.</summary>
    [Test]
    public async Task SkillAsync()
    {
        var skill = new Model.Skill { Id = Guid.NewGuid(), Number = 0x0123 };
        foreach (var (version, start) in new[] { (SeasonSix, "C3 09 19 01 23"), (Extended, "C3 09 19 01 23"), (new(3, 0, ClientLanguage.English), "C3 09 19 01 23"), (Classic, "C3 08 19 23"), (Classic095, "C3 08 19 23"), (Oldest, "C1 08 19 23") })
        {
            this.Player.ClientVersion = version;
            Assert.That(await this.ShowOneAsync<IShowSkillAnimationPlugIn>(x => x.ShowSkillAnimationAsync(this.Player, Target(0x0102), skill, true)).ConfigureAwait(false), Is.EqualTo(Hex(start + "02 00 81 02")));
            Assert.That(await this.ShowOneAsync<IShowSkillAnimationPlugIn>(x => x.ShowSkillAnimationAsync(Attacker(0x0304), this.Player, 0x0123, false)).ConfigureAwait(false), Is.EqualTo(Hex(start + "03 04 02 00")));
            if (version == Oldest)
            {
                Assert.That(await this.ShowAsync<IShowSkillAnimationPlugIn>(x => x.ShowNovaStartAsync(this.Player)).ConfigureAwait(false), Is.Empty);
                Assert.That(await this.ShowAsync<IShowSkillAnimationPlugIn>(x => x.ShowComboAnimationAsync(this.Player, Target(0x0102))).ConfigureAwait(false), Is.Empty);
                continue;
            }

            Assert.That(await this.ShowOneAsync<IShowSkillAnimationPlugIn>(x => x.ShowNovaStartAsync(this.Player)).ConfigureAwait(false), Is.EqualTo(Hex(Start("3A") + "02 00 00 00")));
            Assert.That(await this.ShowOneAsync<IShowSkillAnimationPlugIn>(x => x.ShowComboAnimationAsync(this.Player, Target(0x0102))).ConfigureAwait(false), Is.EqualTo(Hex(Start("3B") + "02 00 01 02")));
            Assert.That(await this.ShowOneAsync<IShowSkillAnimationPlugIn>(x => x.ShowComboAnimationAsync(Attacker(0x0304), null)).ConfigureAwait(false), Is.EqualTo(Hex(Start("3B") + "03 04 03 04")));

            string Start(string number) => start.Replace("01 23", "00 23", StringComparison.Ordinal).Replace("23", number, StringComparison.Ordinal);
        }
    }

    /// <summary>A skill on a place is shown in the way of each version.</summary>
    [Test]
    public async Task AreaSkillAsync()
    {
        var skill = new Model.Skill { Id = Guid.NewGuid(), Number = 0x0123 };
        foreach (var (version, start) in new[] { (SeasonSix, "C3 0A 1E 01 23"), (Extended, "C3 0A 1E 01 23"), (new(3, 0, ClientLanguage.English), "C3 0A 1E 01 23"), (Classic, "C3 09 1E 23"), (Classic095, "C3 09 1E 23"), (Oldest, "C1 09 1E 23") })
        {
            this.Player.ClientVersion = version;
            Assert.That(await this.ShowOneAsync<IShowAreaSkillAnimationPlugIn>(x => x.ShowAreaSkillAnimationAsync(this.Player, skill, new(7, 8), 9)).ConfigureAwait(false), Is.EqualTo(Hex(start + "02 00 07 08 09")));
        }
    }

    /// <summary>The stage of a skill, the lightning and the attacks of a Rage Fighter.</summary>
    [Test]
    public async Task OtherSkillsAsync()
    {
        var skill = new Model.Skill { Id = Guid.NewGuid(), Number = 0x0123 };
        Assert.That(await this.ShowOneAsync<IShowSkillStageUpdatePlugIn>(x => x.UpdateSkillStageAsync(this.Player, 41, 12)).ConfigureAwait(false), Is.EqualTo(Hex("C1 07 BA 02 00 29 0C")));
        Assert.That(await this.ShowOneAsync<IShowChainLightningPlugIn>(x => x.ShowLightningChainAnimationAsync(this.Player, skill, [Target(0x0102), this.Player, Target(0x0304)])).ConfigureAwait(false), Is.EqualTo(Hex("C1 10 BF 0A 01 23 00 02 03 00 02 01 00 02 04 03")));
        Assert.That(await this.ShowOneAsync<IShowChainLightningPlugIn>(x => x.ShowLightningChainAnimationAsync(this.Player, skill, [])).ConfigureAwait(false), Is.EqualTo(Hex("C1 0A BF 0A 01 23 00 02 00 00")));
        Assert.That(await this.ShowOneAsync<IShowRageAttackPlugIn>(x => x.ShowAttackAsync(this.Player, Target(0x0102), 0x0104)).ConfigureAwait(false), Is.EqualTo(Hex("C3 09 4A 01 04 02 00 01 02")));
        Assert.That(await this.ShowOneAsync<IShowRageAttackPlugIn>(x => x.ShowAttackAsync(Target(0x0102), null, 0x0104)).ConfigureAwait(false), Is.EqualTo(Hex("C3 09 4A 01 04 01 02 00 00")));
    }

    /// <summary>There are places for five targets in range, and more of them fail as they always did.</summary>
    [Test]
    public async Task TargetsInRangeAsync()
    {
        Assert.That(await this.ShowOneAsync<IShowRageAttackRangePlugIn>(x => x.ShowRageAttackRangeAsync(0x0104, [Target(0x0102), Target(0x0304)])).ConfigureAwait(false), Is.EqualTo(Hex("C1 10 4B 00 04 01 02 01 04 03 00 00 00 00 00 00")));
        var targets = Enumerable.Range(1, 5).Select(x => Target((ushort)x)).ToList();
        Assert.That(await this.ShowOneAsync<IShowRageAttackRangePlugIn>(x => x.ShowRageAttackRangeAsync(0x0104, targets)).ConfigureAwait(false), Is.EqualTo(Hex("C1 10 4B 00 04 01 01 00 02 00 03 00 04 00 05 00")));
        targets.Add(Target(6));
        Assert.That(async () => await this.ShowAsync<IShowRageAttackRangePlugIn>(x => x.ShowRageAttackRangeAsync(0x0104, targets)).ConfigureAwait(false), Throws.InstanceOf<ArgumentOutOfRangeException>());
    }

    /// <summary>Old clients only get to know the end of an effect.</summary>
    [Test]
    public async Task EffectAsync()
    {
        var effect = new MagicEffect(new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = 0x37 }, TimeSpan.FromSeconds(1), []);
        foreach (var version in new[] { SeasonSix, Extended, Classic, new(0, 90, ClientLanguage.English) })
        {
            this.Player.ClientVersion = version;
            Assert.That(await this.ShowOneAsync<IActivateMagicEffectPlugIn>(x => x.ActivateMagicEffectAsync(effect, Target(0x0102))).ConfigureAwait(false), Is.EqualTo(Hex("C1 07 07 01 01 02 37")));
            Assert.That(await this.ShowOneAsync<IDeactivateMagicEffectPlugIn>(x => x.DeactivateMagicEffectAsync(effect, this.Player)).ConfigureAwait(false), Is.EqualTo(Hex("C1 07 07 00 02 00 37")));
        }

        foreach (var version in new[] { new(0, 89, ClientLanguage.English), Oldest })
        {
            this.Player.ClientVersion = version;
            Assert.That(this.Player.ViewPlugIns.GetPlugIn<IActivateMagicEffectPlugIn>(), Is.Null);
            Assert.That(await this.ShowOneAsync<IDeactivateMagicEffectPlugIn>(x => x.DeactivateMagicEffectAsync(effect, Target(0x0102))).ConfigureAwait(false), Is.EqualTo(Hex("C1 06 1B 37 01 02")));
        }
    }

    /// <summary>The own client learns which of its values an effect raises, but only when it begins.</summary>
    [Test]
    public async Task EffectOnValuesAsync()
    {
        var types = new[] { (Stats.AttackSpeedAny, 1), (Stats.BaseDamageBonus, 2), (Stats.DefenseBase, 3), (Stats.MaximumHealth, 4), (Stats.MaximumMana, 5) };
        foreach (var version in new[] { SeasonSix, Extended, Classic })
        {
            this.Player.ClientVersion = version;
            foreach (var (attribute, type) in types)
            {
                var effect = Effect(0x37, true, Stats.TransformationSkin, attribute, attribute);
                Assert.That(await this.ShowOneAsync<IActivateMagicEffectPlugIn>(x => x.ActivateMagicEffectAsync(effect, this.Player)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 11 2D 00 01 00 {type:X2} 00 00 00 00 00 2D 01 00 00 37")));
                Assert.That(await this.ShowOneAsync<IActivateMagicEffectPlugIn>(x => x.ActivateMagicEffectAsync(effect, Target(0x0102))).ConfigureAwait(false), Is.EqualTo(Hex("C1 07 07 01 01 02 37")));
                Assert.That(await this.ShowOneAsync<IDeactivateMagicEffectPlugIn>(x => x.DeactivateMagicEffectAsync(effect, this.Player)).ConfigureAwait(false), Is.EqualTo(Hex("C1 07 07 00 02 00 37")));
            }

            var packets = await this.ShowAsync<IActivateMagicEffectPlugIn>(x => x.ActivateMagicEffectAsync(Effect(0x38, false, Stats.MaximumMana, Stats.DefenseBase), this.Player)).ConfigureAwait(false);
            Assert.That(packets, Is.EqualTo(new[] { Hex("C1 11 2D 00 01 00 05 00 00 00 00 00 00 00 00 00 38"), Hex("C1 11 2D 00 01 00 03 00 00 00 00 00 00 00 00 00 38") }));
            Assert.That(await this.ShowOneAsync<IActivateMagicEffectPlugIn>(x => x.ActivateMagicEffectAsync(Effect(0x37, true, Stats.TransformationSkin), this.Player)).ConfigureAwait(false), Is.EqualTo(Hex("C1 07 07 01 02 00 37")));
        }
    }

    /// <summary>An effect without a positive number is never shown.</summary>
    /// <param name="number">The number.</param>
    [TestCase(0)]
    [TestCase(-1)]
    public async Task HiddenEffectAsync(short number)
    {
        var effect = Effect(number, true, Stats.MaximumHealth);
        Assert.That(await this.ShowAsync<IActivateMagicEffectPlugIn>(x => x.ActivateMagicEffectAsync(effect, this.Player)).ConfigureAwait(false), Is.Empty);
        foreach (var version in new[] { SeasonSix, Oldest })
        {
            this.Player.ClientVersion = version;
            Assert.That(await this.ShowAsync<IDeactivateMagicEffectPlugIn>(x => x.DeactivateMagicEffectAsync(effect, this.Player)).ConfigureAwait(false), Is.Empty);
        }
    }

    /// <summary>What a pet does, and its attacks.</summary>
    [Test]
    public async Task PetAsync()
    {
        var (raven, horse) = (Pet(5), Pet(4));
        foreach (var (behaviour, mode) in new[] { (PetBehaviour.Idle, 0), (PetBehaviour.AttackRandom, 1), (PetBehaviour.AttackWithOwner, 2), (PetBehaviour.AttackTarget, 3) })
        {
            Assert.That(await this.ShowOneAsync<IPetBehaviourChangedViewPlugIn>(x => x.PetBehaviourChangedAsync(raven, behaviour, Target(0x0102))).ConfigureAwait(false), Is.EqualTo(Hex($"C1 07 A7 00 {mode:X2} 01 02")));
        }

        Assert.That(await this.ShowOneAsync<IPetBehaviourChangedViewPlugIn>(x => x.PetBehaviourChangedAsync(horse, PetBehaviour.Idle, null)).ConfigureAwait(false), Is.EqualTo(Hex("C1 07 A7 01 00 FF FF")));
        Assert.That(await this.ShowOneAsync<IPetAttackViewPlugIn>(x => x.ShowPetAttackAnimationAsync(this.Player, raven, Target(0x0102), PetAttackType.SingleTarget)).ConfigureAwait(false), Is.EqualTo(Hex("C1 09 A8 00 00 02 00 01 02")));
        Assert.That(await this.ShowOneAsync<IPetAttackViewPlugIn>(x => x.ShowPetAttackAnimationAsync(Target(0x0304), horse, this.Player, PetAttackType.RangeAttack)).ConfigureAwait(false), Is.EqualTo(Hex("C1 09 A8 01 01 03 04 02 00")));
    }

    /// <summary>The client gets the storage by its own numbers.</summary>
    /// <param name="location">Where the pet is.</param>
    [Test]
    public async Task PetInfoAsync([Values] PetStorageLocation location)
    {
        var pet = Pet(4);
        (pet.Level, pet.PetExperience, pet.Durability) = (50, 0x01020304, 200.5);
        var storage = (byte)Enum.Parse<StorageType>(location.ToString());
        Assert.That(await this.ShowOneAsync<IPetInfoViewPlugIn>(x => x.ShowPetInfoAsync(pet, 9, location)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 0D A9 01 {storage:X2} 09 32 00 04 03 02 01 C9")));
    }

    private static Model.Item Pet(short number) => ModelBuilder.Item(new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 13, Number = number });

    private static MagicEffect Effect(short number, bool sendsDuration, params AttributeDefinition[] raised)
        => new(new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = number, SendDuration = sendsDuration }, TimeSpan.FromSeconds(301.9), [.. raised.Select(x => new EffectPowerUp(ModelBuilder.Stored(x), new SimpleElement(1, AggregateType.AddRaw)))]);

    private static IAttackable Target(ushort id) => Killed(id, 0, 0, null!);

    private static IAttackable Target(ushort id, float health, float maximumHealth, float shield, float maximumShield)
    {
        var result = Target(id);
        ((KilledObject)(object)result).Attributes = new Values(new()
        {
            [CombatAttribute.CurrentHealth] = health,
            [CombatAttribute.MaximumHealth] = maximumHealth,
            [CombatAttribute.CurrentShield] = shield,
            [CombatAttribute.MaximumShield] = maximumShield,
        });
        return result;
    }

    private static IAttacker Attacker(ushort id)
    {
        var result = DispatchProxy.Create<IAttacker, KilledObject>();
        ((KilledObject)(object)result).Id = id;
        return result;
    }

    private sealed class Values(Dictionary<CombatAttribute, float> values) : ICombatAttributes
    {
        public float this[CombatAttribute attribute] => values[attribute];
    }
}
